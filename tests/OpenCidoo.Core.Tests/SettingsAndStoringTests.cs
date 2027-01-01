using System.Diagnostics;
using OpenCidoo.Core.Commands;
using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.Core.Tests;

public class StoringWaiterTests
{
    private static readonly SessionOptions FastOptions = new()
    {
        DefaultTimeoutMs = 150,
        DefaultRetries = 0,
        WriteDelayMs = 0,
    };

    private static byte[] StatusPacket(bool storing)
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.Handshake;
        packet[4] = 0x11;
        packet[5 + 0x11] = storing ? (byte)0x02 : (byte)0x00;
        return packet;
    }

    [Fact]
    public async Task WaitAsync_FlagSetThenCleared_ReportsSeenAndReturnsAfterClear()
    {
        int queries = 0;
        var transport = new FakeTransport(req =>
        {
            if (req[0] != (byte)CommandId.Handshake)
                return null;
            queries++;
            return StatusPacket(storing: queries <= 2); // true, true, false
        });
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var waiter = new StoringWaiter(session, timeoutMs: 500, intervalMs: 10, settleMs: 20);

        StoringWaitResult? result = await waiter.WaitAsync();

        Assert.NotNull(result);
        Assert.True(result!.FlagSeen);
        Assert.False(result.TimedOut);
        Assert.Equal(3, result.Probes);
        Assert.True(result.WaitedMs >= 15, $"waited {result.WaitedMs} ms");
    }

    [Fact]
    public async Task WaitAsync_FlagNeverSeen_WaitsSettleWindowThenStops()
    {
        var transport = new FakeTransport(req => req[0] == (byte)CommandId.Handshake ? StatusPacket(false) : null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var waiter = new StoringWaiter(session, timeoutMs: 500, intervalMs: 10, settleMs: 35);

        var stopwatch = Stopwatch.StartNew();
        StoringWaitResult? result = await waiter.WaitAsync();
        stopwatch.Stop();

        Assert.NotNull(result);
        Assert.False(result!.FlagSeen);
        Assert.False(result.TimedOut);
        Assert.True(result.Probes >= 2, $"probes={result.Probes}");
        Assert.True(stopwatch.ElapsedMilliseconds >= 30, $"elapsed {stopwatch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task WaitAsync_FlagStuckSet_TimesOut()
    {
        var transport = new FakeTransport(req => req[0] == (byte)CommandId.Handshake ? StatusPacket(true) : null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var waiter = new StoringWaiter(session, timeoutMs: 40, intervalMs: 10, settleMs: 20);

        StoringWaitResult? result = await waiter.WaitAsync();

        Assert.NotNull(result);
        Assert.True(result!.FlagSeen);
        Assert.True(result.TimedOut);
        Assert.True(result.WaitedMs >= 40, $"waited {result.WaitedMs} ms");
    }

    [Fact]
    public async Task WaitAsync_NoHandshakeResponse_ReturnsNull()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var waiter = new StoringWaiter(session, timeoutMs: 100, intervalMs: 10, settleMs: 10);

        // QueryFlagAsync uses a fixed 300 ms timeout, so allow for it here.
        StoringWaitResult? result = await waiter.WaitAsync();

        Assert.Null(result);
        Assert.Single(transport.Written);
        Assert.Equal((byte)CommandId.Handshake, transport.Written[0][0]);
    }
}

public class SettingsPacketsTests
{
    [Fact]
    public void CreateLockFlagsWritePacket_MapsAllFlagsToVendorOffsets()
    {
        var flags = new LockFlags
        {
            LockWin = true,
            LockShiftTab = false,
            LockAltF4 = true,
            LockAltTab = false,
            SuperPerformance = true,
            Is6Key = true,
        };

        byte[] packet = SettingsPackets.CreateLockFlagsWritePacket(flags);

        Assert.Equal(Packet.Length, packet.Length);
        Assert.Equal(0x14, packet[0]);
        Assert.Equal(0x00, packet[1]);
        Assert.Equal(0x01, packet[4]);
        Assert.Equal(1, packet[0x0C]); // lockWin
        Assert.Equal(0, packet[0x0D]); // lockShiftTab
        Assert.Equal(1, packet[0x0E]); // lockAltF4
        Assert.Equal(0, packet[0x0F]); // lockAltTab
        Assert.Equal(1, packet[0x11]); // superPerformance
        Assert.Equal(1, packet[0x12]); // is6Key
        Assert.Equal(0, packet[5]);
        Assert.Equal(0, packet[0x10]);
    }

    [Fact]
    public void CreateSleepTimerWritePacket_EncodesBigEndianSeconds()
    {
        byte[] packet = SettingsPackets.CreateSleepTimerWritePacket(300, 60);

        Assert.Equal(0x14, packet[0]);
        Assert.Equal(0x01, packet[1]);
        Assert.Equal(0x01, packet[8]);
        Assert.Equal(0x2C, packet[9]);
        Assert.Equal(0x00, packet[10]);
        Assert.Equal(0x3C, packet[11]);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 70000)]
    public void CreateSleepTimerWritePacket_OutOfRange_Throws(int sleep, int standby)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SettingsPackets.CreateSleepTimerWritePacket(sleep, standby));
    }

    [Fact]
    public void PollRatePackets_MatchVendorLayout()
    {
        byte[] read = SettingsPackets.CreatePollRateReadRequest();
        Assert.Equal(0x21, read[0]);
        Assert.Equal(0x01, read[4]);
        Assert.Equal(0x09, read[5]);

        byte[] write = SettingsPackets.CreatePollRateWritePacket(4);
        Assert.Equal(0x21, write[0]);
        Assert.Equal(0x09, write[5]);
        Assert.Equal(0x01, write[6]);
        Assert.Equal(4, write[7]);
    }
}

public class SettingsServiceTests
{
    private static readonly SessionOptions FastOptions = new()
    {
        DefaultTimeoutMs = 100,
        DefaultRetries = 0,
        WriteDelayMs = 0,
    };

    [Fact]
    public async Task SetLockFlagsAsync_Sends0x14PacketFireAndForget()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new SettingsService(session);

        await service.SetLockFlagsAsync(new LockFlags { LockWin = true, Is6Key = true });

        byte[] packet = Assert.Single(transport.Written);
        Assert.Equal(0x14, packet[0]);
        Assert.Equal(0x01, packet[4]);
        Assert.Equal(1, packet[0x0C]);
        Assert.Equal(1, packet[0x12]);
        Assert.Equal(0, packet[0x0E]);
    }

    [Fact]
    public async Task GetPollRateAsync_ParsesRate()
    {
        byte[] live = TestPackets.Pack("21 00 00 00 02 09 08");
        var transport = new FakeTransport(req => req[0] == (byte)CommandId.Magnetic ? live : null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new SettingsService(session);

        PollRateInfo info = await service.GetPollRateAsync();

        Assert.Equal(8, info.Rate);
        Assert.Equal(8000, info.FrequencyHz);
        Assert.Equal(0x01, transport.Written[0][4]);
        Assert.Equal(0x09, transport.Written[0][5]);
    }

    [Fact]
    public async Task SetPollRateAsync_Sends0x21Sub09WritePacket()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new SettingsService(session);

        await service.SetPollRateAsync(4);

        byte[] packet = Assert.Single(transport.Written);
        Assert.Equal(0x21, packet[0]);
        Assert.Equal(0x09, packet[5]);
        Assert.Equal(0x01, packet[6]);
        Assert.Equal(4, packet[7]);
    }

    [Fact]
    public async Task GetSleepTimerAsync_EmptyUsbResponse_ReturnsNull()
    {
        // Live C80 behaviour over USB: 0x14 [1]=0 with an empty payload.
        byte[] live = TestPackets.Pack("14 00 00 00 00");
        var transport = new FakeTransport(req => req[0] == (byte)CommandId.DeviceSettings ? live : null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new SettingsService(session);

        SleepTimerInfo? timer = await service.GetSleepTimerAsync();

        Assert.Null(timer);
        Assert.Equal(0x02, transport.Written[0][1]);
    }

    [Fact]
    public async Task GetSleepTimerAsync_ValidResponse_ParsesSeconds()
    {
        var live = new byte[Packet.Length];
        live[0] = (byte)CommandId.DeviceSettings;
        live[1] = 0x02;
        live[8] = 0x01; live[9] = 0x2C;
        live[10] = 0x00; live[11] = 0x3C;
        var transport = new FakeTransport(req => req[0] == (byte)CommandId.DeviceSettings ? live : null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new SettingsService(session);

        SleepTimerInfo? timer = await service.GetSleepTimerAsync();

        Assert.NotNull(timer);
        Assert.Equal(300, timer!.SleepSeconds);
        Assert.Equal(60, timer.StandbySeconds);
    }

    [Fact]
    public void LockFlagsFromCapabilities_LiveHandshake()
    {
        Assert.True(HandshakeParser.TryParse(Packet.FromHex(HandshakeParserTests.LiveHandshakeHex), out DeviceStatus? status));

        LockFlags flags = SettingsService.LockFlagsFromCapabilities(status!.Capabilities);

        Assert.Equal(new LockFlags { LockWin = true }, flags);
    }
}
