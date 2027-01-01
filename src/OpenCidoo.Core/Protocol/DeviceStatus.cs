using System.Diagnostics.CodeAnalysis;

namespace OpenCidoo.Core.Protocol;

public enum DeviceMode : byte
{
    Usb = 0x00,
    Bluetooth = 0x01,
    Wireless24G = 0x02,
}

/// <summary>Feature flags decoded from the 18-byte SupportData block of a handshake response.</summary>
public sealed record DeviceCapabilities
{
    public const int SupportDataLength = 18;

    public required byte[] SupportData { get; init; }
    public required bool LockKeyEnable { get; init; }
    public required bool IsSocd { get; init; }
    public required bool IsSupportSuperPerformance { get; init; }
    public required bool IsSuperPerformanceMode { get; init; }
    public required bool IsAnyKeyCalibration { get; init; }
    public required bool IsCustomLight { get; init; }
    public required bool IsMoreSwitch { get; init; }
    public required bool IsPollRate { get; init; }
    public required bool IsDeadBand { get; init; }
    public required bool IsMusicRhythm { get; init; }
    public required bool IsReportKeySettings { get; init; }
    public required bool IsAllAnd6KeySwitch { get; init; }
    public required bool IsHighPrecision { get; init; }
    public required bool IsLightPositionSwitch { get; init; }
    public required bool IsGamePad { get; init; }
    public required bool IsRS { get; init; }
    public required bool IsRKRT { get; init; }
    public required bool IsDKSMouse { get; init; }
    public required bool IsMDS { get; init; }
    public required bool IsTravelPrecision { get; init; }
    public required bool IsCalibrated { get; init; }
    public required bool LockWin { get; init; }
    public required bool LockShiftTab { get; init; }
    public required bool LockAltF4 { get; init; }
    public required bool LockAltTab { get; init; }
    public required byte PerformanceValue { get; init; }
    public required bool IsMusicRhythmOn { get; init; }
    public required bool Is6KeyMode { get; init; }
    public required bool IsStoringData { get; init; }

    /// <summary>Names of the capabilities that are enabled, in protocol order.</summary>
    public IReadOnlyList<string> EnabledNames()
    {
        var names = new List<string>();
        if (LockKeyEnable) names.Add(nameof(LockKeyEnable));
        if (IsSocd) names.Add(nameof(IsSocd));
        if (IsSupportSuperPerformance) names.Add(nameof(IsSupportSuperPerformance));
        if (IsSuperPerformanceMode) names.Add(nameof(IsSuperPerformanceMode));
        if (IsAnyKeyCalibration) names.Add(nameof(IsAnyKeyCalibration));
        if (IsCustomLight) names.Add(nameof(IsCustomLight));
        if (IsMoreSwitch) names.Add(nameof(IsMoreSwitch));
        if (IsPollRate) names.Add(nameof(IsPollRate));
        if (IsDeadBand) names.Add(nameof(IsDeadBand));
        if (IsMusicRhythm) names.Add(nameof(IsMusicRhythm));
        if (IsReportKeySettings) names.Add(nameof(IsReportKeySettings));
        if (IsAllAnd6KeySwitch) names.Add(nameof(IsAllAnd6KeySwitch));
        if (IsHighPrecision) names.Add(nameof(IsHighPrecision));
        if (IsLightPositionSwitch) names.Add(nameof(IsLightPositionSwitch));
        if (IsGamePad) names.Add(nameof(IsGamePad));
        if (IsRS) names.Add(nameof(IsRS));
        if (IsRKRT) names.Add(nameof(IsRKRT));
        if (IsDKSMouse) names.Add(nameof(IsDKSMouse));
        if (IsMDS) names.Add(nameof(IsMDS));
        if (IsTravelPrecision) names.Add(nameof(IsTravelPrecision));
        if (IsCalibrated) names.Add(nameof(IsCalibrated));
        if (LockWin) names.Add(nameof(LockWin));
        if (LockShiftTab) names.Add(nameof(LockShiftTab));
        if (LockAltF4) names.Add(nameof(LockAltF4));
        if (LockAltTab) names.Add(nameof(LockAltTab));
        if (IsMusicRhythmOn) names.Add(nameof(IsMusicRhythmOn));
        if (Is6KeyMode) names.Add(nameof(Is6KeyMode));
        if (IsStoringData) names.Add(nameof(IsStoringData));
        return names;
    }
}

/// <summary>Parsed response to command 0x01 (handshake / device status).</summary>
public sealed record DeviceStatus
{
    public required DeviceMode Mode { get; init; }
    public required byte RawMode { get; init; }
    public required byte StatusLength { get; init; }
    public required byte BatteryStatus { get; init; }
    public required byte BatteryPercent { get; init; }
    public required byte TriMode { get; init; }
    public required DeviceCapabilities Capabilities { get; init; }
}

public static class HandshakeParser
{
    /// <summary>Last packet index needed to decode all capabilities: packet[5 + 17].</summary>
    public const int MinimumPacketLength = 5 + DeviceCapabilities.SupportDataLength;

    public static bool TryParse(ReadOnlySpan<byte> packet, [NotNullWhen(true)] out DeviceStatus? status)
    {
        status = null;
        if (packet.Length < MinimumPacketLength || packet[0] != (byte)CommandId.Handshake)
            return false;

        var sd = packet.Slice(5, DeviceCapabilities.SupportDataLength).ToArray();
        var lockFlags = sd[0x0F];
        var capabilities = new DeviceCapabilities
        {
            SupportData = sd,
            LockKeyEnable = sd[0x00] == 1,
            IsSocd = sd[0x09] == 1,
            IsSupportSuperPerformance = sd[0x0A] == 1,
            IsSuperPerformanceMode = sd[0x0B] == 1,
            IsAnyKeyCalibration = (sd[0x0C] & 0x01) != 0,
            IsCustomLight = (sd[0x0C] & 0x02) != 0,
            IsMoreSwitch = (sd[0x0C] & 0x04) != 0,
            IsPollRate = (sd[0x0C] & 0x08) != 0,
            IsDeadBand = (sd[0x0C] & 0x10) != 0,
            IsMusicRhythm = (sd[0x0C] & 0x20) != 0,
            IsReportKeySettings = (sd[0x0C] & 0x40) != 0,
            IsAllAnd6KeySwitch = (sd[0x0C] & 0x80) != 0,
            IsHighPrecision = (sd[0x0D] & 0x01) != 0,
            IsLightPositionSwitch = (sd[0x0D] & 0x02) != 0,
            IsGamePad = (sd[0x0D] & 0x04) != 0,
            IsRS = (sd[0x0D] & 0x08) != 0,
            IsRKRT = (sd[0x0D] & 0x10) != 0,
            IsDKSMouse = (sd[0x0D] & 0x20) != 0,
            IsMDS = (sd[0x0D] & 0x40) != 0,
            IsTravelPrecision = (sd[0x0D] & 0x80) != 0,
            IsCalibrated = sd[0x0E] == 1,
            LockWin = (lockFlags & 0x01) != 0,
            LockShiftTab = (lockFlags & 0x02) != 0,
            LockAltF4 = (lockFlags & 0x04) != 0,
            LockAltTab = (lockFlags & 0x08) != 0,
            PerformanceValue = lockFlags,
            IsMusicRhythmOn = sd[0x10] == 1,
            Is6KeyMode = (sd[0x11] & 0x01) != 0,
            IsStoringData = (sd[0x11] & 0x02) != 0,
        };

        status = new DeviceStatus
        {
            RawMode = packet[1],
            Mode = (DeviceMode)packet[1],
            StatusLength = packet[4],
            BatteryStatus = packet[8],
            BatteryPercent = packet[9],
            TriMode = packet[10],
            Capabilities = capabilities,
        };
        return true;
    }
}
