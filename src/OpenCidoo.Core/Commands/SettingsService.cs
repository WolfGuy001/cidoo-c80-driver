using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.Core.Commands;

/// <summary>Device settings: lock flags (0x14 sub 0x01), sleep timer (0x14 sub 0x01/0x02), poll rate.</summary>
public sealed class SettingsService
{
    private readonly DeviceSession _session;

    public SettingsService(DeviceSession session)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public static LockFlags LockFlagsFromCapabilities(DeviceCapabilities capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        return new LockFlags
        {
            LockWin = capabilities.LockWin,
            LockShiftTab = capabilities.LockShiftTab,
            LockAltF4 = capabilities.LockAltF4,
            LockAltTab = capabilities.LockAltTab,
            SuperPerformance = capabilities.IsSuperPerformanceMode,
            Is6Key = capabilities.Is6KeyMode,
        };
    }

    /// <summary>Fire-and-forget; the result is visible in the next handshake (SupportData).</summary>
    public Task SetLockFlagsAsync(LockFlags flags, CancellationToken cancellationToken = default)
    {
        return _session.ExecuteAsync(new CommandRequest
        {
            Name = "setDeviceSettings",
            Packets = new[] { SettingsPackets.CreateLockFlagsWritePacket(flags) },
            ExpectResponse = false,
        }, cancellationToken);
    }

    /// <summary>Fire-and-forget. The C80 does not report sleep timers over USB (returns an empty packet).</summary>
    public Task SetSleepTimerAsync(int sleepSeconds, int standbySeconds, CancellationToken cancellationToken = default)
    {
        return _session.ExecuteAsync(new CommandRequest
        {
            Name = "setSleepTimer",
            Packets = new[] { SettingsPackets.CreateSleepTimerWritePacket(sleepSeconds, standbySeconds) },
            ExpectResponse = false,
        }, cancellationToken);
    }

    /// <summary>Returns null when the device does not report a sleep timer (e.g. wired USB on the C80).</summary>
    public async Task<SleepTimerInfo?> GetSleepTimerAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            byte[] response = await _session.ExecuteAsync(new CommandRequest
            {
                Name = "sleepTimer",
                Packets = new[] { SettingsPackets.CreateSleepTimerReadRequest() },
                Matcher = packet => packet.Length > 1 && packet[0] == (byte)CommandId.DeviceSettings,
                TimeoutMs = 300,
                Retries = 0,
            }, cancellationToken).ConfigureAwait(false);
            return SleepTimerParser.TryParse(response, out SleepTimerInfo? info) ? info : null;
        }
        catch (CommandTimeoutException)
        {
            return null;
        }
    }

    public async Task<PollRateInfo> GetPollRateAsync(CancellationToken cancellationToken = default)
    {
        byte[] response = await _session.ExecuteAsync(new CommandRequest
        {
            Name = "pollRate",
            Packets = new[] { SettingsPackets.CreatePollRateReadRequest() },
            Matcher = packet => packet.Length > 6
                && packet[0] == (byte)CommandId.Magnetic
                && packet[5] == 0x09,
        }, cancellationToken).ConfigureAwait(false);
        if (!PollRateParser.TryParse(response, out PollRateInfo? info))
            throw new InvalidResponseException("Device returned an invalid poll rate response.");
        return info;
    }

    /// <summary>Fire-and-forget poll rate write (rate code 1/2/4/8 = 1/2/4/8 kHz).</summary>
    public Task SetPollRateAsync(byte rate, CancellationToken cancellationToken = default)
    {
        return _session.ExecuteAsync(new CommandRequest
        {
            Name = "setPollRate",
            Packets = new[] { SettingsPackets.CreatePollRateWritePacket(rate) },
            ExpectResponse = false,
        }, cancellationToken);
    }

    /// <summary>Vendor getGamePadMode: the current mode is derived from the USB product id.</summary>
    public static byte GamePadModeFromProductId(ushort productId) => productId switch
    {
        0xC366 => 1,
        0xC367 => 2,
        _ => 0,
    };

    /// <summary>Fire-and-forget gamepad mode write (0 keyboard, 1/2 gamepad firmware modes).</summary>
    public Task SetGamePadModeAsync(byte mode, CancellationToken cancellationToken = default)
    {
        return _session.ExecuteAsync(new CommandRequest
        {
            Name = "setGamePadMode",
            Packets = new[] { SettingsPackets.CreateGamePadModeWritePacket(mode) },
            ExpectResponse = false,
        }, cancellationToken);
    }
}
