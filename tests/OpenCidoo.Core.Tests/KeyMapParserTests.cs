using OpenCidoo.Core.Protocol;

namespace OpenCidoo.Core.Tests;

public class KeyMapParserTests
{
    [Fact]
    public void TryParsePage_LiveDefaultLayoutPage_DecodesBlankKeys()
    {
        // Live C80 response to 0x18 [1]=0x80 page 0: 56 bytes = 14 keys, all zeroed (firmware defaults).
        byte[] packet = TestPackets.Pack("18 80 00 00 38");

        Assert.True(KeyMapParser.TryParsePage(packet, KeyMapParser.DefaultLayerByte, out int page, out List<KeyBinding> keys));
        Assert.Equal(0, page);
        Assert.Equal(14, keys.Count);
        Assert.All(keys, k => Assert.True(k.IsBlank));
        Assert.Equal(Enumerable.Range(0, 14), keys.Select(k => k.Index));
    }

    [Fact]
    public void TryParsePage_LiveLastLayoutPage_DecodesSixKeysAtPageOffset()
    {
        // Live C80 page 9: 24 bytes = 6 keys; 9 * 14 + i gives indices 126..131.
        byte[] packet = TestPackets.Pack("18 82 00 09 18");

        Assert.True(KeyMapParser.TryParsePage(packet, KeyMapParser.FnLayerByte, out int page, out List<KeyBinding> keys));
        Assert.Equal(9, page);
        Assert.Equal(6, keys.Count);
        Assert.Equal(126, keys[0].Index);
        Assert.Equal(131, keys[5].Index);
    }

    [Fact]
    public void TryParsePage_SyntheticMappings_DecodeAllFourBytes()
    {
        byte[] packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.KeyMap;
        packet[1] = KeyMapParser.FnLayerByte;
        packet[2] = 0;
        packet[3] = 3;
        packet[4] = 8;
        // key 0 of page 3 -> index 42: macro key (0x10) slot 2
        packet[5] = 0x10; packet[6] = 0x05; packet[7] = 0x02; packet[8] = 0x00;
        // key 1 -> index 43: single HID key
        packet[9] = 0x12; packet[10] = 0x04; packet[11] = 0x00; packet[12] = 0x00;

        Assert.True(KeyMapParser.TryParsePage(packet, KeyMapParser.FnLayerByte, out int page, out List<KeyBinding> keys));
        Assert.Equal(3, page);
        Assert.Equal(2, keys.Count);
        Assert.Equal(42, keys[0].Index);
        Assert.Equal(0x10, keys[0].Code1);
        Assert.Equal(0x05, keys[0].HidCode);
        Assert.Equal(0x02, keys[0].Code3);
        Assert.Equal(0x00, keys[0].Code4);
        Assert.Equal(43, keys[1].Index);
        Assert.Equal(0x12, keys[1].Code1);
        Assert.Equal(0x04, keys[1].HidCode);
    }

    [Fact]
    public void TryParsePage_WrongLayerOrBadCount_ReturnsFalse()
    {
        byte[] packet = TestPackets.Pack("18 80 00 00 38");
        Assert.False(KeyMapParser.TryParsePage(packet, KeyMapParser.FnLayerByte, out _, out _));

        byte[] badCount = TestPackets.Pack("18 80 00 00 06 01 02 03 04 05 06");
        Assert.False(KeyMapParser.TryParsePage(badCount, KeyMapParser.DefaultLayerByte, out _, out _));
    }

    [Fact]
    public void Flatten_SortsByKeyIndex()
    {
        var page1 = new List<KeyBinding> { new() { Index = 14, Code1 = 1, HidCode = 2, Code3 = 0, Code4 = 0 } };
        var page0 = new List<KeyBinding> { new() { Index = 0, Code1 = 3, HidCode = 4, Code3 = 0, Code4 = 0 } };
        var page3 = new List<KeyBinding> { new() { Index = 42, Code1 = 5, HidCode = 6, Code3 = 0, Code4 = 0 } };

        List<KeyBinding> flat = KeyMapParser.Flatten(new[] { page1, page3, page0 });

        Assert.Equal(new[] { 0, 14, 42 }, flat.Select(k => k.Index));
    }

    [Fact]
    public void TryParseFnEditable_LiveResponse_DecodesKeyIndex()
    {
        // Live C80 response to 0x0E: len=22 columns, byte at column 11 has bit 5 set -> 5*22+11 = 121.
        byte[] packet = TestPackets.Pack("0E 00 00 00 16 00 00 00 00 00 00 00 00 00 00 00 20");

        Assert.True(KeyMapParser.TryParseFnEditable(packet, out List<int> keys));
        Assert.Equal(new[] { 121 }, keys);
    }

    [Fact]
    public void TryParseFnEditable_WrongCommand_ReturnsFalse()
    {
        byte[] packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.KeyMap;
        Assert.False(KeyMapParser.TryParseFnEditable(packet, out _));
    }
}

public class CustomLightParserTests
{
    [Fact]
    public void TryParsePage_SyntheticColors_DecodesRgbAndIndex()
    {
        byte[] packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.CustomStaticLight;
        packet[1] = 0x81; // layer L1
        packet[2] = 0;
        packet[3] = 3;
        packet[4] = 6; // two keys
        packet[5] = 0xFF; packet[6] = 0x00; packet[7] = 0x00;
        packet[8] = 0x00; packet[9] = 0xFF; packet[10] = 0x80;

        Assert.True(CustomLightParser.TryParsePage(packet, 0x81, out int page, out List<(int Index, RgbColor Color)> colors));
        Assert.Equal(3, page);
        Assert.Equal(2, colors.Count);
        Assert.Equal(3 * 18, colors[0].Index);
        Assert.Equal(new RgbColor(0xFF, 0x00, 0x00), colors[0].Color);
        Assert.Equal(3 * 18 + 1, colors[1].Index);
        Assert.Equal(new RgbColor(0x00, 0xFF, 0x80), colors[1].Color);
    }

    [Fact]
    public void TryParsePage_LiveLastPage_DecodesSixKeys()
    {
        // Live C80 page 7: count 18 bytes = 6 keys, indices 126..131.
        byte[] packet = TestPackets.Pack("09 80 00 07 12 FF 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00");

        Assert.True(CustomLightParser.TryParsePage(packet, 0x80, out int page, out var colors));
        Assert.Equal(7, page);
        Assert.Equal(6, colors.Count);
        Assert.Equal(126, colors[0].Index);
        Assert.Equal(131, colors[5].Index);
    }

    [Fact]
    public void TryParsePage_WrongLayerOrBadCount_ReturnsFalse()
    {
        byte[] packet = TestPackets.Pack("09 80 00 00 36");
        Assert.False(CustomLightParser.TryParsePage(packet, 0x81, out _, out _));

        byte[] badCount = TestPackets.Pack("09 80 00 00 04 01 02 03 04");
        Assert.False(CustomLightParser.TryParsePage(packet: badCount, layerByte: 0x80, out _, out _));
    }
}
