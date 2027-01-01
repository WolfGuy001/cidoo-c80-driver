namespace OpenCidoo.Core.Protocol;

/// <summary>Device settings written with command 0x14 sub-command 0x01 (byte 4 = 0x01).</summary>
public sealed record LockFlags
{
    public bool LockWin { get; init; }
    public bool LockShiftTab { get; init; }
    public bool LockAltF4 { get; init; }
    public bool LockAltTab { get; init; }
    public bool SuperPerformance { get; init; }
    public bool Is6Key { get; init; }
}

public static class SettingsPackets
{
    public const int MaxTimerSeconds = 0xFFFF;

    /// <summary>
    /// 0x14 with [4]=0x01 and flags at [0x0C] lockWin, [0x0D] lockShiftTab, [0x0E] lockAltF4,
    /// [0x0F] lockAltTab, [0x11] superPerformance, [0x12] is6Key. Fire-and-forget.
    /// </summary>
    public static byte[] CreateLockFlagsWritePacket(LockFlags flags)
    {
        ArgumentNullException.ThrowIfNull(flags);
        byte[] packet = Packet.Create(CommandId.DeviceSettings);
        packet[4] = 0x01;
        packet[0x0C] = flags.LockWin ? (byte)1 : (byte)0;
        packet[0x0D] = flags.LockShiftTab ? (byte)1 : (byte)0;
        packet[0x0E] = flags.LockAltF4 ? (byte)1 : (byte)0;
        packet[0x0F] = flags.LockAltTab ? (byte)1 : (byte)0;
        packet[0x11] = flags.SuperPerformance ? (byte)1 : (byte)0;
        packet[0x12] = flags.Is6Key ? (byte)1 : (byte)0;
        return packet;
    }

    public static byte[] CreateSleepTimerReadRequest()
    {
        byte[] packet = Packet.Create(CommandId.DeviceSettings);
        packet[1] = 0x02;
        return packet;
    }

    /// <summary>0x14 with [1]=0x01; sleep seconds at [8..9], standby seconds at [10..11] (big-endian).</summary>
    public static byte[] CreateSleepTimerWritePacket(int sleepSeconds, int standbySeconds)
    {
        if (sleepSeconds is < 0 or > MaxTimerSeconds)
            throw new ArgumentOutOfRangeException(nameof(sleepSeconds), "Sleep seconds must be 0..65535.");
        if (standbySeconds is < 0 or > MaxTimerSeconds)
            throw new ArgumentOutOfRangeException(nameof(standbySeconds), "Standby seconds must be 0..65535.");

        byte[] packet = Packet.Create(CommandId.DeviceSettings);
        packet[1] = 0x01;
        packet[8] = (byte)(sleepSeconds >> 8);
        packet[9] = (byte)(sleepSeconds & 0xFF);
        packet[10] = (byte)(standbySeconds >> 8);
        packet[11] = (byte)(standbySeconds & 0xFF);
        return packet;
    }

    /// <summary>0x21 with [4]=0x01, [5]=0x09 (read poll rate).</summary>
    public static byte[] CreatePollRateReadRequest()
    {
        byte[] packet = Packet.Create(CommandId.Magnetic);
        packet[4] = 0x01;
        packet[5] = 0x09;
        return packet;
    }

    /// <summary>0x21 with [5]=0x09, [6]=0x01, [7]=rate code (1/2/4/8 = 1/2/4/8 kHz).</summary>
    public static byte[] CreatePollRateWritePacket(byte rate)
    {
        byte[] packet = Packet.Create(CommandId.Magnetic);
        packet[5] = 0x09;
        packet[6] = 0x01;
        packet[7] = rate;
        return packet;
    }

    /// <summary>0x14 with [1]=0x03, [4]=0x01, [5]=mode (0 keyboard, 1/2 gamepad firmware modes).</summary>
    public static byte[] CreateGamePadModeWritePacket(byte mode)
    {
        byte[] packet = Packet.Create(CommandId.DeviceSettings);
        packet[1] = 0x03;
        packet[4] = 0x01;
        packet[5] = mode;
        return packet;
    }
}
