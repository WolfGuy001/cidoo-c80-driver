using OpenCidoo.Core.Protocol;

namespace OpenCidoo.Core.Tests;

public class LightingParserTests
{
    [Fact]
    public void TryParseModes_LiveMainLightList_DecodesModesAndLimits()
    {
        // Live C80 response to 0x0A [1]=0.
        byte[] packet = TestPackets.Pack("0A 00 00 00 12 02 01 03 09 04 00 0E 0F 06 07 0B 0C 10 08 A5 5A 04 04");

        Assert.True(LightingParser.TryParseModes(packet, CommandId.QueryLightModes, out LightModes? modes));
        Assert.Equal(new byte[] { 2, 1, 3, 9, 4, 0, 14, 15, 6, 7, 11, 12, 16, 8 }, modes!.Modes);
        Assert.Equal(4, modes.MaxSpeed);
        Assert.Equal(4, modes.MaxBrightness);
    }

    [Fact]
    public void TryParseModes_LiveSideLightList_IsEmptyWithLimits()
    {
        // Live C80 response to 0x02 [1]=0: the C80 exposes no side-light effect modes.
        byte[] packet = TestPackets.Pack("02 00 00 00 04 A5 5A 04 04");

        Assert.True(LightingParser.TryParseModes(packet, CommandId.QuerySideLightModes, out LightModes? modes));
        Assert.Empty(modes!.Modes);
        Assert.Equal(4, modes.MaxSpeed);
        Assert.Equal(4, modes.MaxBrightness);
    }

    [Fact]
    public void TryParseModes_WrongCommandOrShortLength_ReturnsFalse()
    {
        byte[] main = TestPackets.Pack("0A 00 00 00 12 02 01 03 09 04 00 0E 0F 06 07 0B 0C 10 08 A5 5A 04 04");
        Assert.False(LightingParser.TryParseModes(main, CommandId.QuerySideLightModes, out _));

        byte[] tooShort = TestPackets.Pack("0A 00 00 00 03 02 01 03");
        Assert.False(LightingParser.TryParseModes(tooShort, CommandId.QueryLightModes, out _));
    }

    [Fact]
    public void TryParseConfig_LiveMainLight_DecodesFields()
    {
        // Live C80 response to 0x07 [1]=1.
        byte[] packet = TestPackets.Pack("07 00 00 00 0C 02 01 00 FF 00 FF 00 00 00 04 00 00 00");

        Assert.True(LightingParser.TryParseConfig(packet, CommandId.LightSet, out LightConfig? config));
        Assert.Equal(2, config!.Mode);
        Assert.Equal(1, config.Brightness);
        Assert.Equal(0, config.Speed);
        Assert.Equal(new RgbColor(255, 0, 255), config.Foreground);
        Assert.Equal(new RgbColor(0, 0, 0), config.Background);
        Assert.Equal(4, config.Direction);
        Assert.Equal(0, config.FullColor);
        Assert.Equal(0, config.Power);
        Assert.Equal(0, config.Timer);
    }

    [Fact]
    public void TryParseConfig_LiveSideLight_DecodesFields()
    {
        // Live C80 response to 0x08 [1]=1.
        byte[] packet = TestPackets.Pack("08 00 00 00 0C 02 04 03 FF 00 00 00 00 00 00 01 00 00");

        Assert.True(LightingParser.TryParseConfig(packet, CommandId.SideLightSet, out LightConfig? config));
        Assert.Equal(2, config!.Mode);
        Assert.Equal(4, config.Brightness);
        Assert.Equal(3, config.Speed);
        Assert.Equal(new RgbColor(255, 0, 0), config.Foreground);
        Assert.Equal(new RgbColor(0, 0, 0), config.Background);
        Assert.Equal(0, config.Direction);
        Assert.Equal(1, config.FullColor);
        Assert.Equal(0, config.Power);
        Assert.Equal(0, config.Timer);
    }

    [Fact]
    public void TryParseConfig_WrongCommandOrShortPacket_ReturnsFalse()
    {
        byte[] packet = TestPackets.Pack("07 00 00 00 0C 02 01 00 FF 00 FF 00 00 00 04 00 00 00");
        Assert.False(LightingParser.TryParseConfig(packet, CommandId.SideLightSet, out _));

        byte[] shortPacket = new byte[12];
        shortPacket[0] = (byte)CommandId.LightSet;
        Assert.False(LightingParser.TryParseConfig(shortPacket, CommandId.LightSet, out _));
    }
}
