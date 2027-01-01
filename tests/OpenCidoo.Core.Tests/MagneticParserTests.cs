using OpenCidoo.Core.Protocol;

namespace OpenCidoo.Core.Tests;

public class MagneticParserTests
{
    [Fact]
    public void SocdData_LiveEmptyPage_DecodesNoConfigs()
    {
        byte[] packet = TestPackets.Pack("24 01 00 00 28");

        Assert.True(SocdParser.TryParseDataPage(packet, out int page, out List<SocdConfig> configs));
        Assert.Equal(0, page);
        Assert.Empty(configs);
    }

    [Fact]
    public void SocdData_SyntheticPage_SkipsEmptyAndSentinelEntries()
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.PrcsData;
        packet[1] = 0x01;
        packet[3] = 0x01; // page 1
        packet[4] = 40;
        // entry 0: state=1, model=2, key1=3, key2=4 -> index 10
        packet[5] = 1; packet[6] = 2; packet[7] = 3; packet[8] = 4;
        // entry 1: all zero -> skipped
        // entry 2: sentinel 07 FF FF FF -> skipped
        packet[13] = 0x07; packet[14] = 0xFF; packet[15] = 0xFF; packet[16] = 0xFF;
        // entry 9: state=2, model=1, key1=0x12, key2=0x13 -> index 19
        packet[5 + 9 * 4] = 2; packet[6 + 9 * 4] = 1; packet[7 + 9 * 4] = 0x12; packet[8 + 9 * 4] = 0x13;

        Assert.True(SocdParser.TryParseDataPage(packet, out int page, out List<SocdConfig> configs));
        Assert.Equal(1, page);
        Assert.Equal(2, configs.Count);
        Assert.Equal(10, configs[0].Index);
        Assert.Equal(1, configs[0].State);
        Assert.Equal(4, configs[0].KeyCode2);
        Assert.Equal(19, configs[1].Index);
        Assert.Equal(0x12, configs[1].KeyCode1);
        Assert.Equal(0x13, configs[1].KeyCode2);
    }

    [Fact]
    public void SocdPower_LiveResponse_DecodesPowerAndKeyCodes()
    {
        byte[] packet = TestPackets.Pack("24 02 00 00 06 00 00 00 00 FA E5");

        Assert.True(SocdParser.TryParsePower(packet, out SocdPowerInfo? power));
        Assert.False(power!.Power);
        Assert.Equal(0xFA, power.KeyCode1);
        Assert.Equal(0xE5, power.KeyCode2);
    }

    [Fact]
    public void SocdPower_PowerOn_DecodesTrue()
    {
        byte[] packet = TestPackets.Pack("24 02 00 00 06 01 00 00 00 04 05");

        Assert.True(SocdParser.TryParsePower(packet, out SocdPowerInfo? power));
        Assert.True(power!.Power);
        Assert.Equal(4, power.KeyCode1);
        Assert.Equal(5, power.KeyCode2);
    }

    [Fact]
    public void Axis_LiveFirstPage_Decodes58Switches()
    {
        // Live C80 page 0 of 0x25 [1]=2: count 58, every switch byte 0x13.
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.SwitchTypeSet;
        packet[1] = 0x02;
        packet[4] = 58;
        for (int i = 0; i < 58; i++) packet[5 + i] = 0x13;

        Assert.True(AxisParser.TryParsePage(packet, out int page, out List<AxisSwitch> entries));
        Assert.Equal(0, page);
        Assert.Equal(58, entries.Count);
        Assert.All(entries, e => Assert.Equal(0x13, e.Switch));
        Assert.Equal(Enumerable.Range(0, 58), entries.Select(e => e.Index));
    }

    [Fact]
    public void Axis_LiveLastPage_Decodes16SwitchesAtPageOffset()
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.SwitchTypeSet;
        packet[1] = 0x02;
        packet[3] = 0x02;
        packet[4] = 16;
        for (int i = 0; i < 16; i++) packet[5 + i] = (byte)(i + 1);

        Assert.True(AxisParser.TryParsePage(packet, out int page, out List<AxisSwitch> entries));
        Assert.Equal(2, page);
        Assert.Equal(16, entries.Count);
        Assert.Equal(2 * 58, entries[0].Index);
        Assert.Equal(1, entries[0].Switch);
        Assert.Equal(2 * 58 + 15, entries[15].Index);
    }

    [Fact]
    public void DeadBand_LiveLastPage_Decodes16Entries()
    {
        // Live C80 page 4: count 32 bytes = 16 entries; index = 4*29 + i = 116..131.
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.DeadBand;
        packet[1] = 0x00;
        packet[3] = 0x04;
        packet[4] = 32;
        packet[5] = 10; packet[6] = 20; // entry 116: top 10, bottom 20

        Assert.True(DeadBandParser.TryParsePage(packet, out int page, out List<DeadBandEntry> entries));
        Assert.Equal(4, page);
        Assert.Equal(16, entries.Count);
        Assert.Equal(116, entries[0].Index);
        Assert.Equal(10, entries[0].Top);
        Assert.Equal(20, entries[0].Bottom);
        Assert.Equal(131, entries[15].Index);

        byte[] live = TestPackets.Pack("26 00 00 04 20");
        Assert.True(DeadBandParser.TryParsePage(live, out page, out List<DeadBandEntry> liveEntries));
        Assert.Equal(16, liveEntries.Count);
    }

    [Fact]
    public void AdvancedKey_LiveEmptyPage_ReturnsNoEntry()
    {
        byte[] packet = TestPackets.Pack("22 80 00 00 28 00");

        Assert.True(AdvancedKeyParser.TryParsePage(packet, out int page, out AdvancedKeyEntry? entry));
        Assert.Equal(0, page);
        Assert.Null(entry);
    }

    [Fact]
    public void AdvancedKey_SyntheticType_DecodesIndexAndType()
    {
        byte[] packet = TestPackets.Pack("22 80 00 05 28 03");

        Assert.True(AdvancedKeyParser.TryParsePage(packet, out int page, out AdvancedKeyEntry? entry));
        Assert.Equal(5, page);
        Assert.NotNull(entry);
        Assert.Equal(5, entry!.Index);
        Assert.Equal(3, entry.TypeCode);
    }

    [Fact]
    public void TriggerConfig_LiveResponse_DecodesLimits()
    {
        // Live C80 response to 0x21 [4]=0x18 [5]=0x04.
        byte[] packet = TestPackets.Pack("21 00 00 00 06 04 54 01 01 01 0A 00");

        Assert.True(TriggerParser.TryParseConfig(packet, highPrecision: false, out TriggerConfigData? config));
        Assert.Equal(1, config!.TriggerUnitRaw);
        Assert.Equal(340, config.MaxTriggerTravelRaw);
        Assert.Equal(10, config.MinTriggerTravelRaw);
        Assert.Equal(0.01, config.TriggerUnit);
        Assert.Equal(0.1, config.MinTravel, 6);
        Assert.Equal(3.4, config.MaxTravel, 6);
    }

    [Fact]
    public void TriggerKey_LiveResponse_DecodesRowColAndValues()
    {
        // Live C80 response for row 5, col 13 (index 123).
        byte[] packet = TestPackets.Pack("21 00 00 00 0C 05 00 AA AA 01 01 00 00 00 00 05 0D");

        Assert.True(TriggerParser.TryParseKeyData(packet, out TriggerKeyData? data));
        Assert.Equal(123, data!.Index);
        Assert.Equal(5, data.Row);
        Assert.Equal(13, data.Col);
        Assert.Equal(0, data.Mode);
        Assert.Equal(170, data.Travel);
        Assert.Equal(1, data.Interval1);
        Assert.Equal(1, data.Interval2);
    }

    [Fact]
    public void PollRate_LiveResponse_Decodes8000Hz()
    {
        byte[] packet = TestPackets.Pack("21 00 00 00 02 09 08");

        Assert.True(PollRateParser.TryParse(packet, out PollRateInfo? info));
        Assert.Equal(8, info!.Rate);
        Assert.Equal(8000, info.FrequencyHz);
    }

    [Theory]
    [InlineData(1, 1000)]
    [InlineData(2, 2000)]
    [InlineData(4, 4000)]
    [InlineData(8, 8000)]
    public void PollRate_AllKnownRates_MapToFrequency(byte rate, int expectedHz)
    {
        byte[] packet = TestPackets.Pack("21 00 00 00 02 09 08");
        packet[6] = rate;

        Assert.True(PollRateParser.TryParse(packet, out PollRateInfo? info));
        Assert.Equal(expectedHz, info!.FrequencyHz);
    }

    [Fact]
    public void SleepTimer_ValidResponse_DecodesBigEndianSeconds()
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.DeviceSettings;
        packet[1] = 0x02;
        packet[8] = 0x01; packet[9] = 0x2C; // 300
        packet[10] = 0x00; packet[11] = 0x3C; // 60

        Assert.True(SleepTimerParser.TryParse(packet, out SleepTimerInfo? timer));
        Assert.Equal(300, timer!.SleepSeconds);
        Assert.Equal(60, timer.StandbySeconds);
    }

    [Fact]
    public void SleepTimer_LiveUsbResponse_ReturnsFalse()
    {
        // The C80 answers 0x14 [1]=0 with an empty packet over USB (not applicable).
        byte[] packet = TestPackets.Pack("14 00 00 00 00");

        Assert.False(SleepTimerParser.TryParse(packet, out _));
    }

    [Fact]
    public void CustomLightNumber_LiveResponse_ReturnsLayerZero()
    {
        byte[] packet = TestPackets.Pack("09 00 00 00 00");

        Assert.True(CustomLightNumberParser.TryParseLayer(packet, out int layer));
        Assert.Equal(0, layer);
    }

    [Fact]
    public void CustomLightNumber_PagePackets_ReturnFalse()
    {
        byte[] page = TestPackets.Pack("09 80 00 00 36");
        Assert.False(CustomLightNumberParser.TryParseLayer(page, out _));
    }

    [Fact]
    public void ProductInfoPageParser_LiveBuildTimestamp()
    {
        byte[] packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.QueryProductInfo;
        packet[3] = 0x01; // page 1
        packet[4] = 0x32;
        "Aug 20 2026,14:41:39"u8.CopyTo(packet.AsSpan(5));

        Assert.True(ProductInfoPageParser.TryParseBuildTimestamp(packet, out string? timestamp));
        Assert.Equal("Aug 20 2026,14:41:39", timestamp);
    }
}
