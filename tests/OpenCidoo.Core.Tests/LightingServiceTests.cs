using System.Diagnostics;
using OpenCidoo.Core.Commands;
using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.Core.Tests;

public class LightingServiceTests
{
    private static readonly SessionOptions FastOptions = new()
    {
        DefaultTimeoutMs = 100,
        DefaultRetries = 0,
        WriteDelayMs = 0,
    };

    private static LightConfig SampleConfig() => new()
    {
        Mode = 3,
        Brightness = 4,
        Speed = 2,
        Foreground = new RgbColor(0x11, 0x22, 0x33),
        Background = new RgbColor(0x44, 0x55, 0x66),
        Direction = 1,
        FullColor = 1,
        Power = 0,
        Timer = 5,
    };

    private static byte[] ConfigResponse(CommandId command, LightConfig c)
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)command;
        packet[4] = 12;
        packet[5] = c.Mode;
        packet[6] = c.Brightness;
        packet[7] = c.Speed;
        packet[8] = c.Foreground.R;
        packet[9] = c.Foreground.G;
        packet[10] = c.Foreground.B;
        packet[11] = c.Background.R;
        packet[12] = c.Background.G;
        packet[13] = c.Background.B;
        packet[14] = c.Direction;
        packet[15] = c.FullColor;
        packet[16] = c.Power;
        packet[17] = c.Timer;
        return packet;
    }

    private static byte[] ModesResponse(CommandId command)
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)command;
        packet[4] = 6;
        packet[5] = 1;
        packet[6] = 2;
        packet[7] = 0;
        packet[8] = 0;
        packet[9] = 3; // max speed
        packet[10] = 4; // max brightness
        return packet;
    }

    [Fact]
    public async Task GetConfigAsync_SendsReadRequestAndParsesResponse()
    {
        LightConfig expected = SampleConfig();
        var transport = new FakeTransport(req =>
            req[0] == (byte)CommandId.LightSet ? ConfigResponse(CommandId.LightSet, expected) : null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new LightingService(session);

        LightConfig actual = await service.GetConfigAsync(side: false);

        Assert.Equal(expected, actual);
        Assert.Equal(0x07, transport.Written[0][0]);
        Assert.Equal(0x01, transport.Written[0][1]);
    }

    [Fact]
    public async Task GetModesAsync_ParsesListAndLimits()
    {
        var transport = new FakeTransport(req =>
            req[0] == (byte)CommandId.QuerySideLightModes ? ModesResponse(CommandId.QuerySideLightModes) : null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new LightingService(session);

        LightModes modes = await service.GetModesAsync(side: true);

        Assert.Equal(new byte[] { 1, 2 }, modes.Modes);
        Assert.Equal(3, modes.MaxSpeed);
        Assert.Equal(4, modes.MaxBrightness);
        Assert.Equal(0x02, transport.Written[0][0]);
        Assert.Equal(0x00, transport.Written[0][1]);
    }

    [Fact]
    public async Task SetConfigAsync_WritesFullPacketWithoutWaitingForResponse()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new LightingService(session);

        await service.SetConfigAsync(SampleConfig(), side: false);

        byte[] packet = Assert.Single(transport.Written);
        Assert.Equal(Packet.Length, packet.Length);
        Assert.Equal(0x07, packet[0]);
        Assert.Equal(0x00, packet[1]);
        Assert.Equal(0x00, packet[2]);
        Assert.Equal(0x00, packet[3]);
        Assert.Equal(0x0E, packet[4]);
        Assert.Equal(new byte[] { 3, 4, 2, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 1, 1, 0, 5 }, packet[5..18]);
        Assert.All(packet.Skip(18), b => Assert.Equal(0, b));
    }

    [Fact]
    public async Task SetConfigAsync_Side_Uses0x08Command()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new LightingService(session);

        await service.SetConfigAsync(SampleConfig(), side: true);

        byte[] packet = Assert.Single(transport.Written);
        Assert.Equal(0x08, packet[0]);
        Assert.Equal(0x0E, packet[4]);
        Assert.Equal(3, packet[5]);
    }

    [Fact]
    public async Task SetCustomLightAsync_WhenDeviceAcks_WritesAllPagesWithAck()
    {
        var transport = new FakeTransport(req =>
        {
            if (req[0] != (byte)CommandId.CustomStaticLight)
                return null;
            var ack = new byte[Packet.Length];
            ack[0] = (byte)CommandId.CustomStaticLight;
            ack[1] = req[1]; // layer index 0/1 echoed
            return ack;
        });
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new LightingService(session, ackTimeoutMs: 50);

        var rgb = new byte[CustomLightLayerState.KeyCount * 3];
        for (int i = 0; i < rgb.Length; i++)
            rgb[i] = (byte)(i % 251);

        bool acked = await service.SetCustomLightAsync(1, rgb);

        Assert.True(acked);
        Assert.Equal(8, transport.Written.Count);
        for (int page = 0; page < 8; page++)
        {
            byte[] packet = transport.Written[page];
            Assert.Equal((byte)CommandId.CustomStaticLight, packet[0]);
            Assert.Equal(1, packet[1]); // layer index in write packets
            Assert.Equal(page, (packet[2] << 8) | packet[3]);
            int expectedCount = page == 7 ? 18 : 54;
            Assert.Equal(expectedCount, packet[4]);
            int offset = page * 54;
            Assert.Equal(rgb.AsSpan(offset, expectedCount).ToArray(), packet[5..(5 + expectedCount)]);
        }
    }

    [Fact]
    public async Task SetCustomLightAsync_WithoutAck_FallsBackToFireAndForget()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new LightingService(session, ackTimeoutMs: 25);

        var stopwatch = Stopwatch.StartNew();
        bool acked = await service.SetCustomLightAsync(0, new byte[CustomLightLayerState.KeyCount * 3]);
        stopwatch.Stop();

        Assert.False(acked);
        Assert.Equal(8, transport.Written.Count);
        Assert.True(stopwatch.ElapsedMilliseconds < 1000, $"took {stopwatch.ElapsedMilliseconds} ms");
        Assert.All(transport.Written, p => Assert.Equal(0, p[1]));
    }

    [Fact]
    public async Task GetCustomLightAsync_CollectsPagesUntilPageSeven()
    {
        byte[] MakePage(int page)
        {
            var packet = new byte[Packet.Length];
            packet[0] = (byte)CommandId.CustomStaticLight;
            packet[1] = 0x81; // read layer 1
            packet[3] = (byte)page;
            int keys = page == 7 ? 6 : 18;
            packet[4] = (byte)(keys * 3);
            for (int i = 0; i < keys; i++)
            {
                int index = page * 18 + i;
                int offset = 5 + i * 3;
                packet[offset] = (byte)index;
                packet[offset + 1] = 0x10;
                packet[offset + 2] = 0x20;
            }
            return packet;
        }

        FakeTransport? transport = null;
        transport = new FakeTransport(req =>
        {
            if (req[0] != (byte)CommandId.CustomStaticLight || req[1] != 0x81)
                return null;
            for (int p = 1; p <= 7; p++)
                transport!.QueuedResponses.Enqueue(MakePage(p));
            return MakePage(0);
        });
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new LightingService(session);

        CustomLightLayerState state = await service.GetCustomLightAsync(1);

        Assert.True(state.Complete);
        Assert.Equal(8, state.PageCount);
        Assert.Equal(132, state.Colors.Length);
        Assert.Equal(new RgbColor(0, 0x10, 0x20), state.Colors[0]);
        Assert.Equal(new RgbColor(45, 0x10, 0x20), state.Colors[45]);
        Assert.Equal(new RgbColor(126, 0x10, 0x20), state.Colors[126]);
        Assert.Equal(new RgbColor(131, 0x10, 0x20), state.Colors[131]);
        Assert.Equal(0x81, transport.Written[0][1]);
    }

    [Fact]
    public void SerializeColors_ProducesRgbTriples()
    {
        var colors = new RgbColor[CustomLightLayerState.KeyCount];
        colors[0] = new RgbColor(0x12, 0x34, 0x56);
        colors[131] = new RgbColor(0xAA, 0xBB, 0xCC);

        byte[] bytes = CustomLightLayerState.SerializeColors(colors);

        Assert.Equal(396, bytes.Length);
        Assert.Equal(new byte[] { 0x12, 0x34, 0x56 }, bytes[..3]);
        Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC }, bytes[^3..]);
    }
}
