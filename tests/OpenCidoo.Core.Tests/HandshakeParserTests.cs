using OpenCidoo.Core.Protocol;

namespace OpenCidoo.Core.Tests;

public class HandshakeParserTests
{
    /// <summary>Packet captured from a CIDOO C80 (USB, firmware V3.22.00), report ID stripped.</summary>
    internal const string LiveHandshakeHex =
        "01000000110000000000000000000100007F1C0101000000000000000000000000000000000000000000000000000000000000000000000000000000000000";

    [Fact]
    public void TryParse_LiveC80Handshake_DecodesStatusAndCapabilities()
    {
        byte[] packet = Packet.FromHex(LiveHandshakeHex);
        Assert.Equal(Packet.Length, packet.Length);

        Assert.True(HandshakeParser.TryParse(packet, out DeviceStatus? status));
        Assert.NotNull(status);
        Assert.Equal(DeviceMode.Usb, status!.Mode);
        Assert.Equal(0x00, status.RawMode);
        Assert.Equal(0x11, status.StatusLength);
        Assert.Equal(0x00, status.BatteryStatus);
        Assert.Equal(0x00, status.BatteryPercent);
        Assert.Equal(0x00, status.TriMode);

        DeviceCapabilities caps = status.Capabilities;
        Assert.Equal("0000000000000000000100007F1C01010000", Packet.ToHex(caps.SupportData));

        Assert.False(caps.LockKeyEnable);
        Assert.True(caps.IsSocd);
        Assert.False(caps.IsSupportSuperPerformance);
        Assert.False(caps.IsSuperPerformanceMode);
        Assert.True(caps.IsAnyKeyCalibration);
        Assert.True(caps.IsCustomLight);
        Assert.True(caps.IsMoreSwitch);
        Assert.True(caps.IsPollRate);
        Assert.True(caps.IsDeadBand);
        Assert.True(caps.IsMusicRhythm);
        Assert.True(caps.IsReportKeySettings);
        Assert.False(caps.IsAllAnd6KeySwitch);
        Assert.False(caps.IsHighPrecision);
        Assert.False(caps.IsLightPositionSwitch);
        Assert.True(caps.IsGamePad);
        Assert.True(caps.IsRS);
        Assert.True(caps.IsRKRT);
        Assert.False(caps.IsDKSMouse);
        Assert.False(caps.IsMDS);
        Assert.False(caps.IsTravelPrecision);
        Assert.True(caps.IsCalibrated);
        Assert.True(caps.LockWin);
        Assert.False(caps.LockShiftTab);
        Assert.False(caps.LockAltF4);
        Assert.False(caps.LockAltTab);
        Assert.Equal(0x01, caps.PerformanceValue);
        Assert.False(caps.IsMusicRhythmOn);
        Assert.False(caps.Is6KeyMode);
        Assert.False(caps.IsStoringData);
    }

    [Fact]
    public void EnabledNames_LiveC80Handshake_MatchesCapabilityFlags()
    {
        Assert.True(HandshakeParser.TryParse(Packet.FromHex(LiveHandshakeHex), out DeviceStatus? status));

        Assert.Equal(
            new[]
            {
                "IsSocd", "IsAnyKeyCalibration", "IsCustomLight", "IsMoreSwitch", "IsPollRate",
                "IsDeadBand", "IsMusicRhythm", "IsReportKeySettings", "IsGamePad", "IsRS", "IsRKRT",
                "IsCalibrated", "LockWin",
            },
            status!.Capabilities.EnabledNames());
    }

    [Fact]
    public void TryParse_WrongCommand_ReturnsFalse()
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.KeyMap;

        Assert.False(HandshakeParser.TryParse(packet, out DeviceStatus? status));
        Assert.Null(status);
    }

    [Fact]
    public void TryParse_ShortPacket_ReturnsFalse()
    {
        var packet = new byte[HandshakeParser.MinimumPacketLength - 1];
        packet[0] = (byte)CommandId.Handshake;

        Assert.False(HandshakeParser.TryParse(packet, out _));
    }
}
