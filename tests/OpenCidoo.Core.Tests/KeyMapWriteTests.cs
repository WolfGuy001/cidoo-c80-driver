using OpenCidoo.Core.Commands;
using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.Core.Tests;

public class KeyMapPacketsTests
{
    [Fact]
    public void SerializeParseLayer_RoundTrips()
    {
        var bindings = new KeyBinding[KeyMapPackets.KeyCount];
        for (int i = 0; i < KeyMapPackets.KeyCount; i++)
        {
            bindings[i] = new KeyBinding
            {
                Index = i,
                Code1 = (byte)(i == 68 ? 0x00 : i == 130 ? 0x10 : 0),
                HidCode = (byte)(i == 68 ? 0x05 : i == 130 ? 0x04 : 0),
                Code3 = (byte)(i == 130 ? 0x02 : 0),
                Code4 = (byte)(i == 131 ? 0x7F : 0),
            };
        }

        byte[] data = KeyMapPackets.SerializeLayer(bindings);
        Assert.Equal(528, data.Length);
        Assert.Equal(0x05, data[68 * 4 + 1]);
        Assert.Equal(0x10, data[130 * 4]);
        Assert.Equal(0x02, data[130 * 4 + 2]);

        KeyBinding[] parsed = KeyMapPackets.ParseLayer(data);
        Assert.Equal(132, parsed.Length);
        for (int i = 0; i < parsed.Length; i++)
            Assert.Equal(bindings[i], parsed[i]);
    }

    [Fact]
    public void SerializeLayer_OutOfRangeIndex_Throws()
    {
        var binding = new KeyBinding { Index = 132, Code1 = 1, HidCode = 2, Code3 = 0, Code4 = 0 };
        Assert.Throws<ArgumentOutOfRangeException>(() => KeyMapPackets.SerializeLayer(new[] { binding }));
    }

    [Fact]
    public void CreateLayerReadRequest_UsesReadLayerBytes()
    {
        Assert.Equal(new byte[] { 0x18, 0x80 }, KeyMapPackets.CreateLayerReadRequest(fnLayer: false)[..2]);
        Assert.Equal(new byte[] { 0x18, 0x82 }, KeyMapPackets.CreateLayerReadRequest(fnLayer: true)[..2]);
    }

    [Theory]
    [InlineData(false, 0x00)]
    [InlineData(true, 0x02)]
    public void CreateLayerWritePackets_DefaultAndFn_BuildTenPages(bool fnLayer, byte expectedLayerByte)
    {
        var data = new byte[KeyMapPackets.LayerDataSize];
        for (int i = 0; i < data.Length; i++)
            data[i] = (byte)(i % 251);

        IReadOnlyList<byte[]> packets = KeyMapPackets.CreateLayerWritePackets(fnLayer, data);

        Assert.Equal(10, packets.Count);
        for (int page = 0; page < 10; page++)
        {
            byte[] packet = packets[page];
            Assert.Equal(Packet.Length, packet.Length);
            Assert.Equal(0x18, packet[0]);
            Assert.Equal(expectedLayerByte, packet[1]);
            Assert.Equal(0, packet[2]);
            Assert.Equal(page, packet[3]);
            int expectedCount = page == 9 ? 24 : 56;
            Assert.Equal(expectedCount, packet[4]);
            int offset = page * 56;
            Assert.Equal(data.AsSpan(offset, expectedCount).ToArray(), packet[5..(5 + expectedCount)]);
            Assert.All(packet.Skip(5 + expectedCount), b => Assert.Equal(0, b));
        }
    }

    [Fact]
    public void CreateLayerWritePackets_WrongLength_Throws()
    {
        Assert.Throws<ArgumentException>(() => KeyMapPackets.CreateLayerWritePackets(false, new byte[527]));
    }

    [Fact]
    public void ParseLayer_WrongLength_Throws()
    {
        Assert.Throws<ArgumentException>(() => KeyMapPackets.ParseLayer(new byte[10]));
    }
}

public class KeymapServiceTests
{
    private static readonly SessionOptions FastOptions = new()
    {
        DefaultTimeoutMs = 150,
        DefaultRetries = 0,
        WriteDelayMs = 0,
    };

    private static byte[] ReadPagePacket(bool fnLayer, byte[] data, int page)
    {
        byte layerByte = fnLayer ? KeyMapParser.FnLayerByte : KeyMapParser.DefaultLayerByte;
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.KeyMap;
        packet[1] = layerByte;
        packet[3] = (byte)page;
        int offset = page * 56;
        int count = Math.Min(56, data.Length - offset);
        packet[4] = (byte)count;
        Buffer.BlockCopy(data, offset, packet, 5, count);
        return packet;
    }

    private static byte[] StatusPacket(bool storing)
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.Handshake;
        packet[4] = 0x11;
        packet[5 + 0x11] = storing ? (byte)0x02 : (byte)0x00;
        return packet;
    }

    [Fact]
    public async Task GetLayerAsync_CollectsTenPagesIntoLayerImage()
    {
        var data = new byte[KeyMapPackets.LayerDataSize];
        data[68 * 4 + 1] = 0x05; // slot 68 -> B
        data[130 * 4] = 0x10; data[130 * 4 + 1] = 0x04; data[130 * 4 + 2] = 0x02;

        FakeTransport? transport = null;
        transport = new FakeTransport(req =>
        {
            if (req[0] != (byte)CommandId.KeyMap || req[1] != KeyMapParser.FnLayerByte)
                return null;
            for (int p = 1; p <= 9; p++)
                transport!.QueuedResponses.Enqueue(ReadPagePacket(true, data, p));
            return ReadPagePacket(true, data, 0);
        });
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new KeymapService(session);

        KeyLayerState state = await service.GetLayerAsync(fnLayer: true);

        Assert.True(state.FnLayer);
        Assert.True(state.Complete);
        Assert.Equal(10, state.PageCount);
        Assert.Equal(data, state.Data);
        KeyBinding[] bindings = state.GetBindings();
        Assert.Equal(0x05, bindings[68].HidCode);
        Assert.Equal(0x10, bindings[130].Code1);
        Assert.Equal(0x02, bindings[130].Code3);
        Assert.Equal(0x82, transport.Written[0][1]);
    }

    [Fact]
    public async Task WriteLayerAsync_WithAck_WritesTenPagesThenPollsStoringFlag()
    {
        var data = new byte[KeyMapPackets.LayerDataSize];
        data[68 * 4 + 1] = 0x05;

        var transport = new FakeTransport(req =>
        {
            if (req[0] == (byte)CommandId.KeyMap)
            {
                var ack = new byte[Packet.Length];
                ack[0] = (byte)CommandId.KeyMap;
                ack[1] = 0x00; // device acknowledges with layer byte 0x00
                return ack;
            }
            if (req[0] == (byte)CommandId.Handshake)
                return StatusPacket(storing: false);
            return null;
        });
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var storing = new StoringWaiter(session, timeoutMs: 200, intervalMs: 10, settleMs: 20);
        var service = new KeymapService(session, storing);

        KeymapWriteResult result = await service.WriteLayerAsync(fnLayer: false, data);

        Assert.True(result.Acked);
        Assert.NotNull(result.Storing);
        Assert.False(result.Storing!.FlagSeen);
        Assert.False(result.Storing.TimedOut);
        Assert.True(result.Storing.Probes >= 2, $"probes={result.Storing.Probes}");

        Assert.Equal(10, transport.Written.Count(p => p[0] == (byte)CommandId.KeyMap));
        for (int page = 0; page < 10; page++)
        {
            byte[] packet = transport.Written[page];
            Assert.Equal(0x00, packet[1]);
            Assert.Equal(page, packet[3]);
            Assert.Equal(page == 9 ? 24 : 56, packet[4]);
        }
        Assert.Contains(transport.Written, p => p[0] == (byte)CommandId.Handshake);
        // Slot 68 lives on page 4 (14 keys per page): key 12 of that page -> packet offset 5 + 12*4 + 1.
        Assert.Equal(0x05, transport.Written[4][5 + (68 - 4 * 14) * 4 + 1]);
    }

    [Fact]
    public async Task WriteLayerAsync_FnLayer_UsesLayerByte02AndAcceptsAck02()
    {
        var data = new byte[KeyMapPackets.LayerDataSize];
        var transport = new FakeTransport(req =>
        {
            if (req[0] == (byte)CommandId.KeyMap)
            {
                var ack = new byte[Packet.Length];
                ack[0] = (byte)CommandId.KeyMap;
                ack[1] = 0x02; // Fn layer ACK
                return ack;
            }
            return null;
        });
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new KeymapService(session);

        KeymapWriteResult result = await service.WriteLayerAsync(fnLayer: true, data, waitForStoring: false);

        Assert.True(result.Acked);
        Assert.Null(result.Storing);
        Assert.Equal(10, transport.Written.Count);
        Assert.All(transport.Written, p => Assert.Equal(0x02, p[1]));
    }

    [Fact]
    public async Task WriteLayerAsync_WithoutAck_FallsBackToFireAndForget()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new KeymapService(session);

        KeymapWriteResult result = await service.WriteLayerAsync(fnLayer: false, new byte[KeyMapPackets.LayerDataSize], waitForStoring: false);

        Assert.False(result.Acked);
        Assert.Null(result.Storing);
        Assert.Equal(10, transport.Written.Count);
    }

    [Fact]
    public async Task WriteLayerAsync_WrongLength_Throws()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new KeymapService(session);

        await Assert.ThrowsAsync<ArgumentException>(() => service.WriteLayerAsync(false, new byte[10]));
    }
}
