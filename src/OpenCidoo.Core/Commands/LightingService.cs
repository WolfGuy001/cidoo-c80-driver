using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.Core.Commands;

/// <summary>Custom per-key colour layer (L0 or L1) as read from the device.</summary>
public sealed class CustomLightLayerState
{
    public const int KeyCount = LightingPackets.CustomLightKeyCount;

    public required int Layer { get; init; }
    public required int PageCount { get; init; }
    public required bool Complete { get; init; }

    /// <summary>132 colours indexed by key index (missing keys stay black).</summary>
    public required RgbColor[] Colors { get; init; }

    public static byte[] SerializeColors(IReadOnlyList<RgbColor> colors)
    {
        ArgumentNullException.ThrowIfNull(colors);
        if (colors.Count != KeyCount)
            throw new ArgumentException($"Expected {KeyCount} colours.", nameof(colors));

        var bytes = new byte[KeyCount * 3];
        for (int i = 0; i < KeyCount; i++)
        {
            bytes[i * 3] = colors[i].R;
            bytes[i * 3 + 1] = colors[i].G;
            bytes[i * 3 + 2] = colors[i].B;
        }
        return bytes;
    }
}

/// <summary>High-level lighting operations with read-back verification helpers.</summary>
public sealed class LightingService
{
    private readonly DeviceSession _session;
    private readonly int _ackTimeoutMs;

    public LightingService(DeviceSession session, int ackTimeoutMs = 100)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _ackTimeoutMs = ackTimeoutMs;
    }

    public async Task<LightModes> GetModesAsync(bool side, CancellationToken cancellationToken = default)
    {
        CommandId command = side ? CommandId.QuerySideLightModes : CommandId.QueryLightModes;
        byte[] response = await _session.ExecuteAsync(new CommandRequest
        {
            Name = side ? "sideLightModes" : "lightModes",
            Packets = new[] { LightingPackets.CreateModesRequest(side) },
        }, cancellationToken).ConfigureAwait(false);

        if (!LightingParser.TryParseModes(response, command, out LightModes? modes))
            throw new InvalidResponseException("Device returned an invalid light modes response.");
        return modes;
    }

    public async Task<LightConfig> GetConfigAsync(bool side, CancellationToken cancellationToken = default)
    {
        CommandId command = side ? CommandId.SideLightSet : CommandId.LightSet;
        byte[] response = await _session.ExecuteAsync(new CommandRequest
        {
            Name = side ? "sideLightConfig" : "lightConfig",
            Packets = new[] { LightingPackets.CreateConfigReadRequest(side) },
        }, cancellationToken).ConfigureAwait(false);

        if (!LightingParser.TryParseConfig(response, command, out LightConfig? config))
            throw new InvalidResponseException("Device returned an invalid light config response.");
        return config;
    }

    /// <summary>Writes the full lighting config (fire-and-forget, as the vendor app does).</summary>
    public Task SetConfigAsync(LightConfig config, bool side, CancellationToken cancellationToken = default)
    {
        byte[] packet = LightingPackets.CreateConfigWritePacket(config, side);
        return _session.ExecuteAsync(new CommandRequest
        {
            Name = "setLightingConfig",
            Packets = new[] { packet },
            ExpectResponse = false,
        }, cancellationToken);
    }

    public async Task<CustomLightLayerState> GetCustomLightAsync(int layer, CancellationToken cancellationToken = default)
    {
        if (layer is not (0 or 1))
            throw new ArgumentOutOfRangeException(nameof(layer), "Layer must be 0 or 1.");

        byte layerByte = layer == 0 ? (byte)0x80 : (byte)0x81;
        var request = new CommandRequest
        {
            Name = "customLightLayer" + layer,
            Packets = new[] { LightingPackets.CreateCustomLightReadRequest(layer) },
            Matcher = packet => packet.Length > 3
                && packet[0] == (byte)CommandId.CustomStaticLight
                && packet[1] == layerByte,
        };
        IReadOnlyList<byte[]> pages = await _session.ExecuteCollectAsync(
            request,
            isLastPacket: packet => CustomLightParser.TryParsePage(packet, layerByte, out int page, out _)
                && page == CustomLightParser.LastPage,
            idleTimeoutMs: 250,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var colors = new RgbColor[CustomLightLayerState.KeyCount];
        foreach (byte[] page in pages)
        {
            if (!CustomLightParser.TryParsePage(page, layerByte, out _, out List<(int Index, RgbColor Color)> pageColors))
                continue;
            foreach ((int index, RgbColor color) in pageColors)
            {
                if (index >= 0 && index < colors.Length)
                    colors[index] = color;
            }
        }

        return new CustomLightLayerState
        {
            Layer = layer,
            PageCount = pages.Count,
            Complete = pages.Count >= CustomLightParser.LastPage + 1,
            Colors = colors,
        };
    }

    /// <summary>
    /// Writes all 8 pages of per-key colours. The first page is written with an acknowledgement
    /// wait (the vendor's writePacketWithAck); if the device does not acknowledge, remaining pages
    /// are sent fire-and-forget. Returns true when the device acknowledged at least one page.
    /// </summary>
    public async Task<bool> SetCustomLightAsync(int layer, ReadOnlyMemory<byte> rgbBytes, CancellationToken cancellationToken = default)
    {
        if (layer is not (0 or 1))
            throw new ArgumentOutOfRangeException(nameof(layer), "Layer must be 0 or 1.");

        IReadOnlyList<byte[]> packets = LightingPackets.CreateCustomLightWritePackets(layer, rgbBytes.Span);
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
                        Name = "setCustomLighting",
                        Packets = new[] { packet },
                        Matcher = response => response.Length > 1
                            && response[0] == (byte)CommandId.CustomStaticLight
                            && response[1] == (byte)layer,
                        TimeoutMs = _ackTimeoutMs,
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
                    Name = "setCustomLighting",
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
