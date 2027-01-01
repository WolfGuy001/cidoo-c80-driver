using OpenCidoo.Core.Commands;
using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.Core.Tests;

public class MacroPacketsTests
{
    private static List<MacroStep> SampleSteps() => new()
    {
        new MacroStep { KeyCode = 0x05, Type = 1, State = 1, Delay = 30 },
        new MacroStep { KeyCode = 0x06, Type = 0, State = 0, Delay = 0x1234 },
    };

    [Fact]
    public void BuildSlotData_SetsHeaderAndStepFields()
    {
        byte[] data = MacroPackets.BuildSlotData(index: 3, type: 2, count: 0x0123, SampleSteps());

        Assert.Equal(256, data.Length);
        Assert.Equal(0x03, data[0]); // index, no copy flag
        Assert.Equal(0x02, data[1]); // type
        Assert.Equal(0x08, data[3]); // step length: 2 steps * 4
        Assert.Equal(0x01, data[4]); // count high
        Assert.Equal(0x23, data[5]); // count low
        // step 0 at offset 8: key 0x05, flags = state<<4 | type = 0x11, delay 30 (big-endian)
        Assert.Equal(0x05, data[8]);
        Assert.Equal(0x11, data[9]);
        Assert.Equal(0x00, data[10]);
        Assert.Equal(0x1E, data[11]);
        // step 1 at offset 12: key 0x06, flags 0x00, delay 0x1234
        Assert.Equal(0x06, data[12]);
        Assert.Equal(0x00, data[13]);
        Assert.Equal(0x12, data[14]);
        Assert.Equal(0x34, data[15]);
        Assert.All(data.Skip(16), b => Assert.Equal(0, b));
    }

    [Fact]
    public void BuildSlotData_IsCopySetsHighBitOfIndex()
    {
        byte[] data = MacroPackets.BuildSlotData(index: 5, type: 0, count: 1, SampleSteps(), isCopy: true);
        Assert.Equal(0x85, data[0]);
    }

    [Fact]
    public void BuildSlotData_RoundTripsThroughParser()
    {
        List<MacroStep> steps = SampleSteps();
        byte[] data = MacroPackets.BuildSlotData(index: 7, type: 3, count: 2, steps);

        // Split the 256-byte image into the five read pages and parse them like the device would answer.
        var pages = new List<byte[]>();
        for (int page = 0; page < MacroPackets.PageCount; page++)
        {
            var packet = new byte[Packet.Length];
            packet[0] = (byte)CommandId.MacroData;
            packet[1] = 0x87;
            packet[3] = (byte)page;
            int offset = page * MacroPackets.BytesPerPage;
            int count = Math.Min(MacroPackets.BytesPerPage, data.Length - offset);
            packet[4] = (byte)count;
            Buffer.BlockCopy(data, offset, packet, 5, count);
            pages.Add(packet);
        }

        MacroSlotData parsed = MacroParser.Parse(7, pages);

        Assert.True(parsed.IsAssigned);
        Assert.Equal(7, parsed.Index);
        Assert.Equal(3, parsed.Type);
        Assert.Equal(2, parsed.Count);
        Assert.False(parsed.IsCopy);
        Assert.Equal(8, parsed.StepLength);
        Assert.Equal(2, parsed.Steps.Count);
        Assert.Equal(steps[0], parsed.Steps[0]);
        Assert.Equal(steps[1], parsed.Steps[1]);
        Assert.Equal(data, parsed.RawData);
    }

    [Fact]
    public void BuildEmptySlotData_ParsesAsNotAssigned()
    {
        byte[] data = MacroPackets.BuildEmptySlotData();
        Assert.All(data, b => Assert.Equal(0, b));

        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.MacroData;
        packet[1] = 0x80;
        packet[4] = 0; // no more pages
        MacroSlotData parsed = MacroParser.Parse(0, new[] { packet });
        Assert.False(parsed.IsAssigned);
        Assert.Empty(parsed.Steps);
    }

    [Fact]
    public void BuildSlotData_LimitsAreEnforced()
    {
        var maxSteps = Enumerable.Range(0, MacroPackets.MaxSteps)
            .Select(_ => new MacroStep { KeyCode = 0x04, Type = 0, State = 1, Delay = 0 })
            .ToList();
        byte[] data = MacroPackets.BuildSlotData(0, 0, 1, maxSteps);
        Assert.Equal(MacroPackets.MaxSteps * 4, data[3]); // 248

        var tooMany = maxSteps.Concat(new[] { new MacroStep { KeyCode = 0x04, Type = 0, State = 0, Delay = 0 } }).ToList();
        Assert.Throws<ArgumentException>(() => MacroPackets.BuildSlotData(0, 0, 1, tooMany));
        Assert.Throws<ArgumentOutOfRangeException>(() => MacroPackets.BuildSlotData(128, 0, 1, SampleSteps()));
        Assert.Throws<ArgumentOutOfRangeException>(() => MacroPackets.BuildSlotData(0, 0, 70000, SampleSteps()));
        var badDelay = new List<MacroStep> { new() { KeyCode = 4, Type = 0, State = 1, Delay = 65536 } };
        Assert.Throws<ArgumentOutOfRangeException>(() => MacroPackets.BuildSlotData(0, 0, 1, badDelay));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(9)]
    public void CreateSlotWritePackets_BuildsFivePages(int slot)
    {
        var data = new byte[MacroPackets.SlotSize];
        for (int i = 0; i < data.Length; i++)
            data[i] = (byte)(i % 251);

        IReadOnlyList<byte[]> packets = MacroPackets.CreateSlotWritePackets(slot, data);

        Assert.Equal(5, packets.Count);
        for (int page = 0; page < 5; page++)
        {
            byte[] packet = packets[page];
            Assert.Equal(Packet.Length, packet.Length);
            Assert.Equal(0x19, packet[0]);
            Assert.Equal(slot, packet[1]); // write uses the slot number, not 0x80 + slot
            Assert.Equal(0, packet[2]);
            Assert.Equal(page, packet[3]);
            int expectedCount = page == 4 ? 24 : 58;
            Assert.Equal(expectedCount, packet[4]);
            int offset = page * 58;
            Assert.Equal(data.AsSpan(offset, expectedCount).ToArray(), packet[5..(5 + expectedCount)]);
            Assert.All(packet.Skip(5 + expectedCount), b => Assert.Equal(0, b));
        }
    }

    [Fact]
    public void CreateSlotWritePackets_WrongLengthOrSlot_Throws()
    {
        Assert.Throws<ArgumentException>(() => MacroPackets.CreateSlotWritePackets(0, new byte[255]));
        Assert.Throws<ArgumentOutOfRangeException>(() => MacroPackets.CreateSlotWritePackets(10, new byte[256]));
        Assert.Throws<ArgumentOutOfRangeException>(() => MacroPackets.CreateSlotReadRequest(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => MacroPackets.CreateDeleteRequest(128));
    }

    [Fact]
    public void ReadAndDeleteRequests_MatchVendorLayout()
    {
        Assert.Equal(new byte[] { 0x19, 0x83 }, MacroPackets.CreateSlotReadRequest(3)[..2]);

        byte[] delete = MacroPackets.CreateDeleteRequest(4);
        Assert.Equal(0x19, delete[0]);
        Assert.Equal(0x03, delete[1]);
        Assert.Equal(4, delete[4]);
    }
}

public class MacroServiceTests
{
    private static readonly SessionOptions FastOptions = new()
    {
        DefaultTimeoutMs = 150,
        DefaultRetries = 0,
        WriteDelayMs = 0,
    };

    private static byte[] SlotReadPage(int slot, byte[] data, int page)
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.MacroData;
        packet[1] = (byte)(0x80 + slot);
        packet[3] = (byte)page;
        int offset = page * 58;
        int count = Math.Min(58, data.Length - offset);
        packet[4] = (byte)count;
        Buffer.BlockCopy(data, offset, packet, 5, count);
        return packet;
    }

    [Fact]
    public async Task GetSlotAsync_CollectsFivePagesIntoSlotData()
    {
        var steps = new List<MacroStep>
        {
            new() { KeyCode = 0x05, Type = 0, State = 1, Delay = 30 },
            new() { KeyCode = 0x05, Type = 0, State = 0, Delay = 10 },
        };
        byte[] data = MacroPackets.BuildSlotData(index: 2, type: 0, count: 1, steps);

        FakeTransport? transport = null;
        transport = new FakeTransport(req =>
        {
            if (req[0] != (byte)CommandId.MacroData || req[1] != 0x82)
                return null;
            for (int p = 1; p <= 4; p++)
                transport!.QueuedResponses.Enqueue(SlotReadPage(2, data, p));
            return SlotReadPage(2, data, 0);
        });
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new MacroService(session);

        MacroSlotData macro = await service.GetSlotAsync(2);

        Assert.True(macro.IsAssigned);
        Assert.Equal(2, macro.Index);
        Assert.Equal(2, macro.Steps.Count);
        Assert.Equal(30, macro.Steps[0].Delay);
        Assert.Equal(10, macro.Steps[1].Delay);
        Assert.Equal(data, macro.RawData);
        Assert.Equal(0x82, transport.Written[0][1]);
    }

    [Fact]
    public async Task WriteSlotAsync_WithAck_WritesFivePages()
    {
        var transport = new FakeTransport(req =>
        {
            if (req[0] != (byte)CommandId.MacroData)
                return null;
            var ack = new byte[Packet.Length];
            ack[0] = (byte)CommandId.MacroData;
            ack[1] = req[1]; // macroWriteFinish echoes the slot number
            return ack;
        });
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new MacroService(session);
        byte[] data = MacroPackets.BuildSlotData(4, 0, 1, new[]
        {
            new MacroStep { KeyCode = 0x06, Type = 0, State = 1, Delay = 0 },
            new MacroStep { KeyCode = 0x06, Type = 0, State = 0, Delay = 0 },
        });

        MacroWriteResult result = await service.WriteSlotAsync(4, data);

        Assert.True(result.Acked);
        Assert.Equal(5, transport.Written.Count);
        for (int page = 0; page < 5; page++)
        {
            byte[] packet = transport.Written[page];
            Assert.Equal(0x19, packet[0]);
            Assert.Equal(4, packet[1]);
            Assert.Equal(page, packet[3]);
            Assert.Equal(page == 4 ? 24 : 58, packet[4]);
        }
        Assert.Equal(0x06, transport.Written[0][5 + 8]);
        Assert.Equal(0x10, transport.Written[0][5 + 9]); // flags: state 1, type 0
    }

    [Fact]
    public async Task WriteSlotAsync_WithoutAck_FallsBackToFireAndForget()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new MacroService(session);

        MacroWriteResult result = await service.WriteSlotAsync(0, MacroPackets.BuildEmptySlotData());

        Assert.False(result.Acked);
        Assert.Equal(5, transport.Written.Count);
    }

    [Fact]
    public async Task DeleteSlotAsync_SendsVendorDelMacroPacket()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new MacroService(session);

        await service.DeleteSlotAsync(6);

        byte[] packet = Assert.Single(transport.Written);
        Assert.Equal(0x19, packet[0]);
        Assert.Equal(0x03, packet[1]);
        Assert.Equal(6, packet[4]);
    }

    [Fact]
    public async Task SlotRangeAndDataLength_AreValidated()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new MacroService(session);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.GetSlotAsync(10));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.WriteSlotAsync(-1, new byte[256]));
        await Assert.ThrowsAsync<ArgumentException>(() => service.WriteSlotAsync(0, new byte[100]));
        Assert.Empty(transport.Written);
    }
}
