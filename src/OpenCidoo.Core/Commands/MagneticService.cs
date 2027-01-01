using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.Core.Commands;

public sealed record TriggerReadResult
{
    public required List<TriggerKeyData> Keys { get; init; }
    public required int FailedCount { get; init; }
    public required bool AbortedEarly { get; init; }
}

/// <summary>Magnetic switch settings: per-key triggers, dead band, switch types and SOCD.</summary>
public sealed class MagneticService
{
    public const int AckTimeoutMs = 100;

    private readonly DeviceSession _session;

    public MagneticService(DeviceSession session)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    // ----- Triggers (0x21 [4]=0x18 sub 0x04/0x05/0x06) -----

    public async Task<TriggerConfigData> GetTriggerConfigAsync(bool highPrecision, CancellationToken cancellationToken = default)
    {
        byte[] response = await _session.ExecuteAsync(new CommandRequest
        {
            Name = "triggerConfig",
            Packets = new[] { TriggerPackets.CreateConfigReadPacket() },
            Matcher = packet => packet.Length > 5 && packet[0] == (byte)CommandId.Magnetic && packet[5] == 0x04,
        }, cancellationToken).ConfigureAwait(false);

        if (!TriggerParser.TryParseConfig(response, highPrecision, out TriggerConfigData? config))
            throw new InvalidResponseException("Device returned an invalid trigger config response.");
        return config;
    }

    public async Task<TriggerKeyData> GetTriggerKeyAsync(int index, int timeoutMs = 300, int retries = 1, CancellationToken cancellationToken = default)
    {
        if (index is < 0 or >= TriggerPackets.KeyCount)
            throw new ArgumentOutOfRangeException(nameof(index), $"Key index must be 0..{TriggerPackets.KeyCount - 1}.");
        int row = index / TriggerPackets.Columns;
        int col = index % TriggerPackets.Columns;

        byte[] response = await _session.ExecuteAsync(new CommandRequest
        {
            Name = "triggerKey_r" + row + "c" + col,
            Packets = new[] { TriggerPackets.CreateKeyReadPacket(row, col) },
            Matcher = packet => packet.Length > 5 && packet[0] == (byte)CommandId.Magnetic && packet[5] == 0x05,
            TimeoutMs = timeoutMs,
            Retries = retries,
        }, cancellationToken).ConfigureAwait(false);

        if (!TriggerParser.TryParseKeyData(response, out TriggerKeyData? data))
            throw new InvalidResponseException("Device returned an invalid trigger key response.");
        return data with { Index = index, Row = row, Col = col };
    }

    /// <summary>Reads all 132 slots, aborting after 3 consecutive failures if nothing succeeded.</summary>
    public async Task<TriggerReadResult> ReadAllTriggersAsync(CancellationToken cancellationToken = default, IProgress<int>? progress = null)
    {
        var keys = new List<TriggerKeyData>(TriggerPackets.KeyCount);
        int successes = 0;
        int failures = 0;
        bool abort = false;

        for (int index = 0; index < TriggerPackets.KeyCount && !abort; index++)
        {
            try
            {
                keys.Add(await GetTriggerKeyAsync(index, cancellationToken: cancellationToken).ConfigureAwait(false));
                successes++;
            }
            catch (CommandTimeoutException)
            {
                failures++;
                if (successes == 0 && failures >= 3)
                    abort = true;
            }
            progress?.Report(index + 1);
        }

        return new TriggerReadResult { Keys = keys, FailedCount = failures, AbortedEarly = abort };
    }

    /// <summary>Groups keys by (mode, travel, interval1, interval2) and sends one packet per group.</summary>
    public async Task SetTriggersAsync(IEnumerable<TriggerKeyData> keys, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var groups = keys.GroupBy(k => (k.Mode, k.Travel, k.Interval1, k.Interval2));
        foreach (var group in groups)
        {
            byte[] packet = TriggerPackets.CreateTriggerWritePacket(
                group.Key.Mode,
                group.Select(k => k.Index).Distinct().ToList(),
                group.Key.Travel,
                group.Key.Interval1,
                group.Key.Interval2);
            await _session.ExecuteAsync(new CommandRequest
            {
                Name = "setTrigger",
                Packets = new[] { packet },
                ExpectResponse = false,
            }, cancellationToken).ConfigureAwait(false);
        }
    }

    public Task ResetTriggersAsync(CancellationToken cancellationToken = default)
    {
        return _session.ExecuteAsync(new CommandRequest
        {
            Name = "resetTrigger",
            Packets = new[] { TriggerPackets.CreateResetPacket() },
            ExpectResponse = false,
        }, cancellationToken);
    }

    /// <summary>Enters trigger-test mode: the keyboard streams 0x21 [5]=0x01 travel events.</summary>
    public Task OpenTriggerTestAsync(CancellationToken cancellationToken = default)
    {
        return _session.ExecuteAsync(new CommandRequest
        {
            Name = "openTriggerTest",
            Packets = new[] { TriggerPackets.CreateTestOpenPacket() },
            ExpectResponse = false,
        }, cancellationToken);
    }

    /// <summary>Leaves trigger-test mode and returns the keyboard to normal typing.</summary>
    public Task CloseTriggerTestAsync(CancellationToken cancellationToken = default)
    {
        return _session.ExecuteAsync(new CommandRequest
        {
            Name = "closeTriggerTest",
            Packets = new[] { TriggerPackets.CreateTestClosePacket() },
            ExpectResponse = false,
        }, cancellationToken);
    }

    // ----- Dead band (0x26) -----

    public async Task<List<DeadBandEntry>> GetDeadBandAsync(CancellationToken cancellationToken = default)
    {
        var request = new CommandRequest
        {
            Name = "deadBand",
            Packets = new[] { DeadBandPackets.CreateReadRequest() },
            Matcher = packet => packet.Length > 4 && packet[0] == (byte)CommandId.DeadBand && packet[1] == 0x00,
        };
        IReadOnlyList<byte[]> pages = await _session.ExecuteCollectAsync(
            request,
            isLastPacket: packet => packet.Length > 3
                && packet[0] == (byte)CommandId.DeadBand
                && packet[1] == 0x00
                && ((packet[2] << 8) | packet[3]) == DeadBandParser.LastPage,
            idleTimeoutMs: 250,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var entries = new List<DeadBandEntry>();
        foreach (byte[] page in pages)
        {
            if (DeadBandParser.TryParsePage(page, out _, out List<DeadBandEntry> list))
                entries.AddRange(list);
        }
        return entries.OrderBy(e => e.Index).ToList();
    }

    /// <summary>Packs entries into the 264-byte image (2 bytes per key: top, bottom).</summary>
    public static byte[] BuildDeadBandBytes(IReadOnlyList<DeadBandEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var bytes = new byte[DeadBandPackets.BandSize];
        foreach (DeadBandEntry entry in entries)
        {
            if (entry.Index is < 0 or >= DeadBandPackets.KeyCount)
                continue;
            bytes[entry.Index * 2] = entry.Top;
            bytes[entry.Index * 2 + 1] = entry.Bottom;
        }
        return bytes;
    }

    public Task<bool> SetDeadBandAsync(ReadOnlyMemory<byte> bandBytes, CancellationToken cancellationToken = default)
    {
        if (bandBytes.Length != DeadBandPackets.BandSize)
            throw new ArgumentException($"Expected {DeadBandPackets.BandSize} bytes.", nameof(bandBytes));
        return WriteWithAckAsync(
            "setDeadBand",
            DeadBandPackets.CreateWritePackets(bandBytes.Span),
            packet => packet.Length > 1 && packet[0] == (byte)CommandId.DeadBand && packet[1] == 0x01,
            cancellationToken);
    }

    // ----- Switch types / axis (0x25) -----

    public async Task<List<AxisSwitch>> GetAxisAsync(CancellationToken cancellationToken = default)
    {
        var request = new CommandRequest
        {
            Name = "axisSwitchTypes",
            Packets = new[] { AxisPackets.CreateReadRequest() },
            Matcher = packet => packet.Length > 4 && packet[0] == (byte)CommandId.SwitchTypeSet && packet[1] == 0x02,
        };
        IReadOnlyList<byte[]> pages = await _session.ExecuteCollectAsync(
            request,
            isLastPacket: packet => packet.Length > 3
                && packet[0] == (byte)CommandId.SwitchTypeSet
                && packet[1] == 0x02
                && ((packet[2] << 8) | packet[3]) == AxisParser.LastPage,
            idleTimeoutMs: 250,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var entries = new List<AxisSwitch>();
        foreach (byte[] page in pages)
        {
            if (AxisParser.TryParsePage(page, out _, out List<AxisSwitch> list))
                entries.AddRange(list);
        }
        return entries.OrderBy(e => e.Index).ToList();
    }

    public Task<bool> SetAxisAsync(ReadOnlyMemory<byte> switchBytes, CancellationToken cancellationToken = default)
    {
        if (switchBytes.Length != AxisPackets.KeyCount)
            throw new ArgumentException($"Expected {AxisPackets.KeyCount} bytes.", nameof(switchBytes));
        return WriteWithAckAsync(
            "setKeyAxis",
            AxisPackets.CreateWritePackets(switchBytes.Span),
            packet => packet.Length > 1 && packet[0] == (byte)CommandId.SwitchTypeSet && packet[1] == 0x01,
            cancellationToken);
    }

    // ----- SOCD (0x24) -----

    public async Task<(List<SocdConfig> Configs, SocdPowerInfo? Power)> GetSocdAsync(CancellationToken cancellationToken = default)
    {
        var dataRequest = new CommandRequest
        {
            Name = "socdData",
            Packets = new[] { SocdPackets.CreateDataReadRequest() },
            Matcher = packet => packet.Length > 4 && packet[0] == (byte)CommandId.PrcsData && packet[1] == 0x01,
        };
        IReadOnlyList<byte[]> dataPages = await _session.ExecuteCollectAsync(
            dataRequest,
            isLastPacket: packet => packet.Length > 3
                && packet[0] == (byte)CommandId.PrcsData
                && packet[1] == 0x01
                && ((packet[2] << 8) | packet[3]) == SocdParser.LastPage,
            idleTimeoutMs: 250,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var configs = new List<SocdConfig>();
        foreach (byte[] page in dataPages)
        {
            if (SocdParser.TryParseDataPage(page, out _, out List<SocdConfig> list))
                configs.AddRange(list);
        }

        SocdPowerInfo? power = null;
        try
        {
            byte[] powerResponse = await _session.ExecuteAsync(new CommandRequest
            {
                Name = "socdPower",
                Packets = new[] { SocdPackets.CreatePowerReadRequest() },
                Matcher = packet => packet.Length > 1 && packet[0] == (byte)CommandId.PrcsData && packet[1] == 0x02,
            }, cancellationToken).ConfigureAwait(false);
            if (SocdParser.TryParsePower(powerResponse, out SocdPowerInfo? parsed))
                power = parsed;
        }
        catch (CommandTimeoutException)
        {
            // Power read is optional.
        }

        return (configs.OrderBy(c => c.Index).ToList(), power);
    }

    public Task<bool> SetSocdDataAsync(IReadOnlyList<SocdConfig> configs, CancellationToken cancellationToken = default)
    {
        return WriteWithAckAsync(
            "sendSocdData",
            SocdPackets.CreateDataWritePackets(configs),
            packet => packet.Length > 1 && packet[0] == (byte)CommandId.PrcsData && packet[1] == 0x00,
            cancellationToken);
    }

    public Task SetSocdPowerAsync(bool power, CancellationToken cancellationToken = default)
    {
        return _session.ExecuteAsync(new CommandRequest
        {
            Name = "setSocdPower",
            Packets = new[] { SocdPackets.CreatePowerWritePacket(power) },
            ExpectResponse = false,
        }, cancellationToken);
    }

    /// <summary>
    /// Shared vendor pattern: wait up to 100 ms for an ACK per page (first page decides), and if
    /// it times out send the remaining pages fire-and-forget.
    /// </summary>
    private async Task<bool> WriteWithAckAsync(
        string name, IReadOnlyList<byte[]> packets, Func<byte[], bool> matcher, CancellationToken cancellationToken)
    {
        bool waitForAck = true;
        bool acked = false;
        for (int i = 0; i < packets.Count; i++)
        {
            byte[] packet = packets[i];
            if (waitForAck)
            {
                try
                {
                    await _session.ExecuteAsync(new CommandRequest
                    {
                        Name = name,
                        Packets = new[] { packet },
                        Matcher = matcher,
                        TimeoutMs = AckTimeoutMs,
                        Retries = 0,
                    }, cancellationToken).ConfigureAwait(false);
                    acked = true;
                }
                catch (CommandTimeoutException)
                {
                    waitForAck = false;
                }
            }
            else
            {
                await _session.ExecuteAsync(new CommandRequest
                {
                    Name = name,
                    Packets = new[] { packet },
                    ExpectResponse = false,
                }, cancellationToken).ConfigureAwait(false);
            }

            if (i < packets.Count - 1)
                await Task.Delay(5, cancellationToken).ConfigureAwait(false);
        }
        return acked;
    }
}
