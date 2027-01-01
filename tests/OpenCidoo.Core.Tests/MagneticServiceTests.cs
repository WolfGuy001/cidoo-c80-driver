using OpenCidoo.Core.Commands;
using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.Core.Tests;

public class MagneticPacketsTests
{
    [Fact]
    public void TriggerWritePacket_GroupsKeysByColumnBitmaskAndEncodes16BitValues()
    {
        byte[] packet = TriggerPackets.CreateTriggerWritePacket(
            mode: 2,
            keyIndices: new[] { 68, 123 }, // 68 = row 3 col 2; 123 = row 5 col 13
            travel: 0x0234,
            interval1: 0x0567,
            interval2: 0x089A);

        Assert.Equal(Packet.Length, packet.Length);
        Assert.Equal(0x21, packet[0]);
        Assert.Equal(0x18, packet[4]);
        Assert.Equal(0x02, packet[5]);           // mode
        Assert.Equal(0x08, packet[5 + 3]);       // column 2: bit 3
        Assert.Equal(0x20, packet[5 + 14]);      // column 13: bit 5
        // Only those two column bytes are non-zero in the mask area.
        for (int col = 0; col < 22; col++)
        {
            if (col != 2 && col != 13)
                Assert.Equal(0, packet[5 + 1 + col]);
        }
        Assert.Equal(0x34, packet[28]); // travel lo
        Assert.Equal(0x34, packet[29]); // travel lo (duplicate)
        Assert.Equal(0x67, packet[30]); // interval1 lo
        Assert.Equal(0x9A, packet[31]); // interval2 lo
        Assert.Equal(0x02, packet[32]); // travel hi
        Assert.Equal(0x02, packet[33]); // travel hi (duplicate)
        Assert.Equal(0x05, packet[34]); // interval1 hi
        Assert.Equal(0x08, packet[35]); // interval2 hi
        Assert.All(packet.Skip(36), b => Assert.Equal(0, b));
    }

    [Fact]
    public void TriggerWritePacket_ValidatesInputs()
    {
        Assert.Throws<ArgumentException>(() => TriggerPackets.CreateTriggerWritePacket(0, Array.Empty<int>(), 1, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => TriggerPackets.CreateTriggerWritePacket(0, new[] { 132 }, 1, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => TriggerPackets.CreateTriggerWritePacket(0, new[] { 0 }, 70000, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => TriggerPackets.CreateTriggerWritePacket(0, new[] { 0 }, 1, -1, 1));
    }

    [Fact]
    public void TriggerReadAndResetPackets_MatchVendorLayout()
    {
        byte[] config = TriggerPackets.CreateConfigReadPacket();
        Assert.Equal(0x21, config[0]);
        Assert.Equal(0x18, config[4]);
        Assert.Equal(0x04, config[5]);

        byte[] key = TriggerPackets.CreateKeyReadPacket(5, 13);
        Assert.Equal(new byte[] { 0x21, 0x18, 0x05, 5, 13 }, new[] { key[0], key[4], key[5], key[6], key[7] });
        Assert.Throws<ArgumentOutOfRangeException>(() => TriggerPackets.CreateKeyReadPacket(6, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TriggerPackets.CreateKeyReadPacket(0, 22));

        byte[] reset = TriggerPackets.CreateResetPacket();
        Assert.Equal(new byte[] { 0x21, 0x18, 0x06 }, new[] { reset[0], reset[4], reset[5] });
    }

    [Fact]
    public void DeadBandWritePackets_BuildFivePages()
    {
        var data = new byte[DeadBandPackets.BandSize]; // 264
        for (int i = 0; i < data.Length; i++)
            data[i] = (byte)(i % 251);

        IReadOnlyList<byte[]> packets = DeadBandPackets.CreateWritePackets(data);

        Assert.Equal(5, packets.Count);
        for (int page = 0; page < 5; page++)
        {
            byte[] packet = packets[page];
            Assert.Equal(0x26, packet[0]);
            Assert.Equal(0x01, packet[1]);
            Assert.Equal(0, packet[2]);
            Assert.Equal(page, packet[3]);
            int expectedCount = page == 4 ? 32 : 58;
            Assert.Equal(expectedCount, packet[4]);
            int offset = page * 58;
            Assert.Equal(data.AsSpan(offset, expectedCount).ToArray(), packet[5..(5 + expectedCount)]);
        }
        Assert.Equal(0x00, DeadBandPackets.CreateReadRequest()[1]);
        Assert.Equal(0x26, DeadBandPackets.CreateReadRequest()[0]);
        Assert.Throws<ArgumentException>(() => DeadBandPackets.CreateWritePackets(new byte[263]));
    }

    [Fact]
    public void AxisWritePackets_BuildThreePages()
    {
        var data = new byte[AxisPackets.KeyCount]; // 132
        for (int i = 0; i < data.Length; i++)
            data[i] = (byte)(i % 251);

        IReadOnlyList<byte[]> packets = AxisPackets.CreateWritePackets(data);

        Assert.Equal(3, packets.Count);
        int[] expectedCounts = { 58, 58, 16 };
        for (int page = 0; page < 3; page++)
        {
            byte[] packet = packets[page];
            Assert.Equal(0x25, packet[0]);
            Assert.Equal(0x01, packet[1]);
            Assert.Equal(page, packet[3]);
            Assert.Equal(expectedCounts[page], packet[4]);
            int offset = page * 58;
            Assert.Equal(data.AsSpan(offset, expectedCounts[page]).ToArray(), packet[5..(5 + expectedCounts[page])]);
        }
        byte[] read = AxisPackets.CreateReadRequest();
        Assert.Equal(new byte[] { 0x25, 0x02 }, read[..2]);
        Assert.Throws<ArgumentException>(() => AxisPackets.CreateWritePackets(new byte[131]));
    }

    [Fact]
    public void SocdDataWritePackets_BuildTwoPagesWithEntries()
    {
        var configs = new[]
        {
            new SocdConfig { Index = 0, State = 1, Model = 2, KeyCode1 = 0x04, KeyCode2 = 0x05 },
            new SocdConfig { Index = 11, State = 3, Model = 4, KeyCode1 = 0x06, KeyCode2 = 0x07 },
        };

        IReadOnlyList<byte[]> packets = SocdPackets.CreateDataWritePackets(configs);

        Assert.Equal(2, packets.Count);
        Assert.Equal(0x24, packets[0][0]);
        Assert.Equal(0x00, packets[0][1]);
        Assert.Equal(0, packets[0][3]);
        Assert.Equal(0x28, packets[0][4]);
        Assert.Equal(new byte[] { 1, 2, 0x04, 0x05 }, packets[0][5..9]);
        Assert.All(packets[0][9..45], b => Assert.Equal(0, b));

        Assert.Equal(0x24, packets[1][0]);
        Assert.Equal(1, packets[1][3]);
        Assert.Equal(0x28, packets[1][4]);
        // index 11 = page 1, entry 1 -> offset 5 + 4
        Assert.Equal(new byte[] { 3, 4, 0x06, 0x07 }, packets[1][9..13]);
        Assert.All(packets[1][5..9], b => Assert.Equal(0, b));
    }

    [Fact]
    public void SocdReadAndPowerPackets_MatchVendorLayout()
    {
        Assert.Equal(new byte[] { 0x24, 0x01 }, SocdPackets.CreateDataReadRequest()[..2]);
        Assert.Equal(new byte[] { 0x24, 0x02 }, SocdPackets.CreatePowerReadRequest()[..2]);

        byte[] on = SocdPackets.CreatePowerWritePacket(true);
        Assert.Equal(0x24, on[0]);
        Assert.Equal(0x03, on[1]);
        Assert.Equal(0x01, on[4]);
        Assert.Equal(0x01, on[5]);
        Assert.Equal(0x00, SocdPackets.CreatePowerWritePacket(false)[5]);
    }
}

public class MagneticServiceTests
{
    private static readonly SessionOptions FastOptions = new()
    {
        DefaultTimeoutMs = 150,
        DefaultRetries = 0,
        WriteDelayMs = 0,
    };

    private static byte[] TriggerKeyResponse(byte mode, int travel, int interval1, int interval2, int row, int col)
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.Magnetic;
        packet[4] = 0x0C;
        packet[5] = 0x05;
        packet[6] = mode;
        packet[7] = (byte)(travel & 0xFF);
        packet[9] = (byte)(interval1 & 0xFF);
        packet[10] = (byte)(interval2 & 0xFF);
        packet[11] = (byte)((travel >> 8) & 0xFF);
        packet[13] = (byte)((interval1 >> 8) & 0xFF);
        packet[14] = (byte)((interval2 >> 8) & 0xFF);
        packet[15] = (byte)row;
        packet[16] = (byte)col;
        return packet;
    }

    [Fact]
    public async Task GetTriggerKeyAsync_ParsesEchoedValuesAndRequestedIndex()
    {
        var transport = new FakeTransport(req =>
            req[0] == (byte)CommandId.Magnetic && req[5] == 0x05
                ? TriggerKeyResponse(1, 200, 0x0122, 3, req[6], req[7])
                : null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new MagneticService(session);

        TriggerKeyData key = await service.GetTriggerKeyAsync(123);

        Assert.Equal(123, key.Index);
        Assert.Equal(5, key.Row);
        Assert.Equal(13, key.Col);
        Assert.Equal(1, key.Mode);
        Assert.Equal(200, key.Travel);
        Assert.Equal(0x0122, key.Interval1);
        Assert.Equal(3, key.Interval2);
        Assert.Equal(5, transport.Written[0][6]);
        Assert.Equal(13, transport.Written[0][7]);
    }

    [Fact]
    public async Task SetTriggersAsync_SendsOnePacketPerVariantGroup()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new MagneticService(session);

        var keys = new[]
        {
            new TriggerKeyData { Index = 0, Row = 0, Col = 0, Mode = 0, Travel = 170, Interval1 = 1, Interval2 = 1 },
            new TriggerKeyData { Index = 1, Row = 0, Col = 1, Mode = 0, Travel = 170, Interval1 = 1, Interval2 = 1 },
            new TriggerKeyData { Index = 22, Row = 1, Col = 0, Mode = 1, Travel = 200, Interval1 = 2, Interval2 = 3 },
        };

        await service.SetTriggersAsync(keys);

        Assert.Equal(2, transport.Written.Count);
        byte[] first = transport.Written[0];
        byte[] second = transport.Written[1];
        Assert.Equal(0x21, first[0]);
        Assert.Equal(0x18, first[4]);
        Assert.Equal(170, first[5 + 0x17]); // travel lo of the first group
        // Group 1: indices 0 and 1 -> cols 0 and 1, row 0 bit.
        Assert.Equal(0x01, first[5 + 1]);
        Assert.Equal(0x01, first[5 + 2]);
        // Group 2: index 22 -> row 1, col 0 -> bit 1.
        Assert.Equal(1, second[5]);
        Assert.Equal(0x02, second[5 + 1]);
        Assert.Equal(200, second[5 + 0x17]);
    }

    [Fact]
    public async Task ResetTriggersAsync_SendsSubCommand06()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new MagneticService(session);

        await service.ResetTriggersAsync();

        byte[] packet = Assert.Single(transport.Written);
        Assert.Equal(0x21, packet[0]);
        Assert.Equal(0x18, packet[4]);
        Assert.Equal(0x06, packet[5]);
    }

    private static byte[] DeadBandPage(int page)
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.DeadBand;
        packet[1] = 0x00;
        packet[3] = (byte)page;
        int offset = page * 58;
        int count = page == 4 ? 32 : 58;
        packet[4] = (byte)count;
        for (int i = 0; i < count; i++)
            packet[5 + i] = (byte)((offset + i) % 251);
        return packet;
    }

    [Fact]
    public async Task GetDeadBandAsync_CollectsFivePages()
    {
        FakeTransport? transport = null;
        transport = new FakeTransport(req =>
        {
            if (req[0] != (byte)CommandId.DeadBand)
                return null;
            for (int p = 1; p <= 4; p++)
                transport!.QueuedResponses.Enqueue(DeadBandPage(p));
            return DeadBandPage(0);
        });
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new MagneticService(session);

        List<DeadBandEntry> entries = await service.GetDeadBandAsync();

        Assert.Equal(132, entries.Count);
        Assert.Equal(Enumerable.Range(0, 132), entries.Select(e => e.Index));
        Assert.Equal(0, entries[0].Top);
        Assert.Equal(1, entries[0].Bottom);
        Assert.Equal((byte)((68 * 2) % 251), entries[68].Top);
        Assert.Equal((byte)((68 * 2 + 1) % 251), entries[68].Bottom);
    }

    [Fact]
    public async Task SetDeadBandAsync_WithAck_WritesFivePages()
    {
        var transport = new FakeTransport(req =>
        {
            if (req[0] != (byte)CommandId.DeadBand)
                return null;
            var ack = new byte[Packet.Length];
            ack[0] = (byte)CommandId.DeadBand;
            ack[1] = req[1];
            return ack;
        });
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new MagneticService(session);
        var bytes = new byte[DeadBandPackets.BandSize];
        bytes[68 * 2] = 5;
        bytes[68 * 2 + 1] = 7;

        bool acked = await service.SetDeadBandAsync(bytes);

        Assert.True(acked);
        Assert.Equal(5, transport.Written.Count);
        Assert.All(transport.Written, p => Assert.Equal(0x26, p[0]));
        Assert.All(transport.Written, p => Assert.Equal(0x01, p[1]));
        Assert.Equal(32, transport.Written[4][4]); // last page: 264 - 4*58 = 32 bytes
        Assert.Equal(5, transport.Written[2][5 + 68 * 2 - 116]); // key 68 top byte inside page 2
    }

    [Fact]
    public async Task GetAndSetAxisAsync_ParseAndWriteThreePages()
    {
        byte[] AxisPage(int page)
        {
            var packet = new byte[Packet.Length];
            packet[0] = (byte)CommandId.SwitchTypeSet;
            packet[1] = 0x02;
            packet[3] = (byte)page;
            int count = page == 2 ? 16 : 58;
            packet[4] = (byte)count;
            for (int i = 0; i < count; i++)
                packet[5 + i] = (byte)((page * 58 + i) % 250 + 1);
            return packet;
        }

        FakeTransport? readTransport = null;
        readTransport = new FakeTransport(req =>
        {
            if (req[0] != (byte)CommandId.SwitchTypeSet || req[1] != 0x02)
                return null;
            readTransport!.QueuedResponses.Enqueue(AxisPage(1));
            readTransport.QueuedResponses.Enqueue(AxisPage(2));
            return AxisPage(0);
        });
        await using var readSession = new DeviceSession(readTransport, FastOptions);
        await readSession.ConnectAsync();
        var readService = new MagneticService(readSession);

        List<AxisSwitch> entries = await readService.GetAxisAsync();

        Assert.Equal(132, entries.Count);
        Assert.Equal(1, entries[0].Switch);
        Assert.Equal(59, entries[58].Switch); // page 1, first entry: (58 % 250) + 1

        var writeTransport = new FakeTransport(req =>
        {
            if (req[0] != (byte)CommandId.SwitchTypeSet)
                return null;
            var ack = new byte[Packet.Length];
            ack[0] = (byte)CommandId.SwitchTypeSet;
            ack[1] = req[1];
            return ack;
        });
        await using var writeSession = new DeviceSession(writeTransport, FastOptions);
        await writeSession.ConnectAsync();
        var writeService = new MagneticService(writeSession);

        bool acked = await writeService.SetAxisAsync(new byte[AxisPackets.KeyCount]);

        Assert.True(acked);
        Assert.Equal(3, writeTransport.Written.Count);
        Assert.Equal(new[] { 58, 58, 16 }, writeTransport.Written.Select(p => (int)p[4]));
        Assert.All(writeTransport.Written, p => Assert.Equal(0x25, p[0]));
        Assert.All(writeTransport.Written, p => Assert.Equal(0x01, p[1]));
    }

    [Fact]
    public async Task GetSocdAsync_CollectsDataPagesAndPower()
    {
        byte[] dataPage(int page)
        {
            var packet = new byte[Packet.Length];
            packet[0] = (byte)CommandId.PrcsData;
            packet[1] = 0x01;
            packet[3] = (byte)page;
            packet[4] = 0x28;
            if (page == 0)
            {
                packet[5] = 1; packet[6] = 0; packet[7] = 0x04; packet[8] = 0x05;
            }
            return packet;
        }

        FakeTransport? transport = null;
        transport = new FakeTransport(req =>
        {
            if (req[0] != (byte)CommandId.PrcsData)
                return null;
            if (req[1] == 0x01)
            {
                transport!.QueuedResponses.Enqueue(dataPage(1));
                return dataPage(0);
            }
            if (req[1] == 0x02)
            {
                var power = new byte[Packet.Length];
                power[0] = (byte)CommandId.PrcsData;
                power[1] = 0x02;
                power[4] = 6;
                power[5] = 1; // power on
                power[9] = 0x10;
                power[10] = 0x11;
                return power;
            }
            return null;
        });
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new MagneticService(session);

        (List<SocdConfig> configs, SocdPowerInfo? power) = await service.GetSocdAsync();

        SocdConfig config = Assert.Single(configs);
        Assert.Equal(0, config.Index);
        Assert.Equal(1, config.State);
        Assert.Equal(4, config.KeyCode1);
        Assert.Equal(5, config.KeyCode2);
        Assert.NotNull(power);
        Assert.True(power!.Power);
        Assert.Equal(0x10, power.KeyCode1);
        Assert.Equal(0x11, power.KeyCode2);
    }

    [Fact]
    public async Task SetSocdDataAndPower_SendVendorPackets()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new MagneticService(session);

        bool acked = await service.SetSocdDataAsync(Array.Empty<SocdConfig>());
        await service.SetSocdPowerAsync(true);

        Assert.False(acked); // no ACK from the fake transport -> fire-and-forget fallback
        Assert.Equal(3, transport.Written.Count); // 2 data pages + 1 power packet
        Assert.Equal(0x24, transport.Written[0][0]);
        Assert.Equal(0x00, transport.Written[0][1]);
        Assert.Equal(0x28, transport.Written[1][4]);
        Assert.Equal(0x03, transport.Written[2][1]);
        Assert.Equal(0x01, transport.Written[2][4]);
        Assert.Equal(0x01, transport.Written[2][5]);
    }

    [Fact]
    public async Task GetTriggerConfigAsync_ParsesLiveResponse()
    {
        byte[] live = TestPackets.Pack("21 00 00 00 06 04 54 01 01 01 0A");
        var transport = new FakeTransport(req => req[0] == (byte)CommandId.Magnetic && req[5] == 0x04 ? live : null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new MagneticService(session);

        TriggerConfigData config = await service.GetTriggerConfigAsync(highPrecision: false);

        Assert.Equal(0.01, config.TriggerUnit);
        Assert.Equal(0.1, config.MinTravel, 6);
        Assert.Equal(3.4, config.MaxTravel, 6);
        Assert.Equal(340, config.MaxTriggerTravelRaw);
    }
}
