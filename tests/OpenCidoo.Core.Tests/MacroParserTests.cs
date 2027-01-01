using OpenCidoo.Core.Protocol;

namespace OpenCidoo.Core.Tests;

public class MacroParserTests
{
    private static byte[] Page(int slot, int page, byte[] payload, int count)
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.MacroData;
        packet[1] = (byte)(0x80 + slot);
        packet[2] = (byte)(page >> 8);
        packet[3] = (byte)page;
        packet[4] = (byte)count;
        Buffer.BlockCopy(payload, 0, packet, 5, count);
        return packet;
    }

    [Fact]
    public void Parse_EmptySlotAll0xFF_IsNotAssigned()
    {
        var pages = Enumerable.Range(0, MacroParser.PagesPerSlot)
            .Select(p => Page(0, p, Enumerable.Repeat((byte)0xFF, MacroParser.BytesPerPage).ToArray(), p == 4 ? 24 : MacroParser.BytesPerPage))
            .ToList();

        MacroSlotData data = MacroParser.Parse(0, pages);

        Assert.False(data.IsAssigned);
        Assert.Empty(data.Steps);
        Assert.Equal(255, data.StepLength);
    }

    [Fact]
    public void Parse_FlatLayout_DecodesHeaderAndSteps()
    {
        // 256-byte raw stream split into 5 pages at 58-byte offsets (flat layout).
        var raw = new byte[256];
        raw[0] = 0x05; // index 5, not a copy
        raw[1] = 0x02; // type
        raw[3] = 0x08; // step length: 8 bytes = 2 steps
        raw[4] = 0x00;
        raw[5] = 0x02; // count = 2
        // step 0: key 0x04, state 1 / type 0 -> flags 0x10, delay 100
        raw[8] = 0x04; raw[9] = 0x10; raw[10] = 0x00; raw[11] = 0x64;
        // step 1: key 0x05, state 0 / type 0 -> flags 0x00, delay 10
        raw[12] = 0x05; raw[13] = 0x00; raw[14] = 0x00; raw[15] = 0x0A;

        var pages = new List<byte[]>();
        for (int p = 0; p < 5; p++)
        {
            int count = p == 4 ? 24 : 58;
            var payload = new byte[count];
            Array.Copy(raw, p * 58, payload, 0, count);
            pages.Add(Page(2, p, payload, count));
        }

        MacroSlotData data = MacroParser.Parse(2, pages);

        Assert.True(data.IsAssigned);
        Assert.False(data.IsCopy);
        Assert.Equal(5, data.Index);
        Assert.Equal(0x02, data.Type);
        Assert.Equal(8, data.StepLength);
        Assert.Equal(2, data.Count);
        Assert.Equal(2, data.Steps.Count);
        Assert.Equal(0x04, data.Steps[0].KeyCode);
        Assert.Equal(0, data.Steps[0].Type);
        Assert.Equal(1, data.Steps[0].State);
        Assert.Equal(100, data.Steps[0].Delay);
        Assert.Equal(0x05, data.Steps[1].KeyCode);
        Assert.Equal(0, data.Steps[1].State);
        Assert.Equal(10, data.Steps[1].Delay);
    }

    [Fact]
    public void Parse_PageLayout_AssemblesStepsFromPerPageHeaderBlocks()
    {
        // 16 steps (64 bytes): page 0 carries header + first 50 bytes, page 1 repeats the header
        // and carries the remaining 14 bytes at step offset 1 * 50.
        var stepBytes = new byte[64];
        for (int i = 0; i < 16; i++)
        {
            stepBytes[i * 4] = (byte)(0x10 + i); // key code
            stepBytes[i * 4 + 1] = 0x00;         // type 0, state 0
            stepBytes[i * 4 + 2] = 0x00;
            stepBytes[i * 4 + 3] = (byte)(i + 1); // delay
        }

        byte[] Header() =>
        [
            0x07,             // index 7, copy flag 0
            0x03,             // type
            0x00,
            0x40,             // step length 64
            0x00,
            0x10,             // count 16
            0x00,
            0x00,
        ];

        var page0 = new byte[58];
        Header().CopyTo(page0, 0);
        Array.Copy(stepBytes, 0, page0, 8, 50);

        var page1 = new byte[58];
        Header().CopyTo(page1, 0);
        Array.Copy(stepBytes, 50, page1, 8, 14);

        var pages = new List<byte[]>
        {
            Page(5, 0, page0, 58),
            Page(5, 1, page1, 58),
        };

        MacroSlotData data = MacroParser.Parse(5, pages);

        Assert.True(data.IsAssigned);
        Assert.Equal(7, data.Index);
        Assert.Equal(0x03, data.Type);
        Assert.Equal(16, data.Steps.Count);
        for (int i = 0; i < 16; i++)
        {
            Assert.Equal(0x10 + i, data.Steps[i].KeyCode);
            Assert.Equal(i + 1, data.Steps[i].Delay);
        }
    }

    [Fact]
    public void Parse_StepLengthOutOfRange_IsNotAssigned()
    {
        var raw = new byte[256];
        raw[3] = 0x02; // < 4

        var pages = Enumerable.Range(0, 5)
            .Select(p =>
            {
                int count = p == 4 ? 24 : 58;
                var payload = new byte[count];
                Array.Copy(raw, p * 58, payload, 0, count);
                return Page(0, p, payload, count);
            })
            .ToList();

        Assert.False(MacroParser.Parse(0, pages).IsAssigned);
    }

    [Fact]
    public void Parse_IgnoresForeignPackets()
    {
        var raw = new byte[256];
        raw[0] = 0x01; raw[3] = 0x04;
        raw[8] = 0xAA; raw[9] = 0x00; raw[10] = 0x00; raw[11] = 0x05;
        var pages = new List<byte[]>
        {
            new byte[Packet.Length], // command 0x00 - ignored
            Page(0, 0, raw.AsSpan(0, 58).ToArray(), 58),
        };

        MacroSlotData data = MacroParser.Parse(0, pages);

        Assert.True(data.IsAssigned);
        Assert.Single(data.Steps);
        Assert.Equal(0xAA, data.Steps[0].KeyCode);
        Assert.Equal(5, data.Steps[0].Delay);
    }
}
