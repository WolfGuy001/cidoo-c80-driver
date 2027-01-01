using System.Diagnostics;
using Cidoo.Core.Protocol;
using Cidoo.Core.Session;
using Cidoo.Core.Transport;

namespace Cidoo.Core.Tests;

public class DeviceSessionTests
{
    private static readonly SessionOptions FastOptions = new()
    {
        DefaultTimeoutMs = 100,
        DefaultRetries = 0,
        WriteDelayMs = 0,
    };

    private static byte[] HandshakePacket() => Packet.FromHex(HandshakeParserTests.LiveHandshakeHex);

    private static byte[] ProductInfoPageOnePacket()
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.QueryProductInfo;
        packet[3] = 0x01;
        packet[4] = 0x32;
        "Aug 20 2026,14:41:39"u8.CopyTo(packet.AsSpan(5));
        return packet;
    }

    private static byte[] ProductInfoPacket()
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.QueryProductInfo;
        "A,B,C,D,TESTPRODUCT,V1.2.3"u8.CopyTo(packet.AsSpan(5));
        packet[4] = 26;
        return packet;
    }

    [Fact]
    public async Task GetDeviceStatusAsync_SendsHandshakeAndParsesResponse()
    {
        var transport = new FakeTransport(request => request[0] == (byte)CommandId.Handshake ? HandshakePacket() : null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();

        DeviceStatus status = await session.GetDeviceStatusAsync();

        Assert.Equal(DeviceMode.Usb, status.Mode);
        Assert.True(status.Capabilities.IsRKRT);
        Assert.Single(transport.Written);
        Assert.Equal(Packet.Length, transport.Written[0].Length);
        Assert.Equal((byte)CommandId.Handshake, transport.Written[0][0]);
    }

    [Fact]
    public async Task GetProductInfoAsync_ParsesCsvResponse()
    {
        var transport = new FakeTransport(request => request[0] == (byte)CommandId.QueryProductInfo ? ProductInfoPacket() : null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();

        ProductInfo info = await session.GetProductInfoAsync();

        Assert.Equal("A", info.Field(0));
        Assert.Equal("TESTPRODUCT", info.Product);
        Assert.Equal("V1.2.3", info.Firmware);
        Assert.Equal((byte)CommandId.QueryProductInfo, transport.Written[0][0]);
    }

    [Fact]
    public async Task GetProductInfoAsync_IgnoresPageOnePacketThatArrivesFirst()
    {
        FakeTransport? transport = null;
        transport = new FakeTransport(request =>
        {
            if (request[0] != (byte)CommandId.QueryProductInfo)
                return null;
            transport!.QueuedResponses.Enqueue(ProductInfoPacket()); // page 0 arrives second
            return ProductInfoPageOnePacket();                       // page 1 arrives first
        });
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();

        ProductInfo info = await session.GetProductInfoAsync();

        Assert.Equal("TESTPRODUCT", info.Product);
        Assert.Equal("V1.2.3", info.Firmware);
    }

    [Fact]
    public async Task ExecuteAsync_RetriesAfterTimeoutAndSucceeds()
    {
        int writes = 0;
        var transport = new FakeTransport(_ => ++writes == 2 ? HandshakePacket() : null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();

        byte[] response = await session.ExecuteAsync(new CommandRequest
        {
            Name = "handshake",
            Packets = new[] { Packet.Create(CommandId.Handshake) },
            TimeoutMs = 100,
            Retries = 1,
        });

        Assert.Equal((byte)CommandId.Handshake, response[0]);
        Assert.Equal(2, writes);
        Assert.Equal(2, transport.Written.Count);
    }

    [Fact]
    public async Task ExecuteAsync_ThrowsTimeoutAfterRetriesExhausted()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();

        CommandTimeoutException error = await Assert.ThrowsAsync<CommandTimeoutException>(() =>
            session.ExecuteAsync(new CommandRequest
            {
                Name = "handshake",
                Packets = new[] { Packet.Create(CommandId.Handshake) },
                TimeoutMs = 50,
                Retries = 1,
            }));

        Assert.Equal("handshake", error.CommandName);
        Assert.Equal(2, error.Attempts);
        Assert.Equal(50, error.TimeoutMs);
        Assert.Equal(2, transport.Written.Count);
    }

    [Fact]
    public async Task ExecuteAsync_FireAndForget_CompletesWithoutResponse()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();

        byte[] response = await session.ExecuteAsync(new CommandRequest
        {
            Name = "write",
            Packets = new[] { Packet.Create(CommandId.LightSet) },
            ExpectResponse = false,
            TimeoutMs = 50,
        });

        Assert.Empty(response);
        Assert.Single(transport.Written);
        Assert.Equal((byte)CommandId.LightSet, transport.Written[0][0]);
    }

    [Fact]
    public async Task ExecuteAsync_UnmatchedPacket_IsObservedButDoesNotCompleteRequest()
    {
        var transport = new FakeTransport(request =>
            request[0] == (byte)CommandId.Handshake ? Packet.Create(CommandId.KeyEvent) : null);
        await using var session = new DeviceSession(transport, FastOptions);
        var observed = new List<byte[]>();
        session.PacketObserved += observed.Add;
        await session.ConnectAsync();

        await Assert.ThrowsAsync<CommandTimeoutException>(() => session.ExecuteAsync(new CommandRequest
        {
            Name = "handshake",
            Packets = new[] { Packet.Create(CommandId.Handshake) },
            TimeoutMs = 50,
            Retries = 0,
        }));

        byte[] packet = Assert.Single(observed);
        Assert.Equal((byte)CommandId.KeyEvent, packet[0]);
    }

    [Fact]
    public async Task GetProductInfoAsync_InvalidResponse_ThrowsInvalidResponseException()
    {
        var transport = new FakeTransport(_ =>
        {
            var packet = new byte[Packet.Length];
            packet[0] = (byte)CommandId.QueryProductInfo;
            return packet; // length byte = 0 -> unparsable
        });
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();

        await Assert.ThrowsAsync<InvalidResponseException>(() => session.GetProductInfoAsync());
    }

    [Fact]
    public async Task ExecuteAsync_WithoutConnect_ThrowsDeviceNotConnected()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);

        await Assert.ThrowsAsync<DeviceNotConnectedException>(() => session.GetDeviceStatusAsync());
    }

    [Fact]
    public async Task Trace_RecordsOutgoingAndIncomingPackets()
    {
        var transport = new FakeTransport(request => request[0] == (byte)CommandId.Handshake ? HandshakePacket() : null);
        await using var session = new DeviceSession(transport, FastOptions);
        var trace = new List<TraceEntry>();
        session.Trace += trace.Add;
        await session.ConnectAsync();

        await session.GetDeviceStatusAsync();

        Assert.Equal(2, trace.Count);
        Assert.True(trace[0].Outgoing);
        Assert.False(trace[1].Outgoing);
        Assert.Equal((byte)CommandId.Handshake, trace[0].Packet[0]);
        Assert.Equal((byte)CommandId.Handshake, trace[1].Packet[0]);
    }

    private static byte[] LayoutPage(int page)
    {
        byte[] packet = Packet.Create(CommandId.KeyMap);
        packet[1] = 0x80;
        packet[3] = (byte)page;
        return packet;
    }

    [Fact]
    public async Task ExecuteCollectAsync_StopsAtLastPage()
    {
        FakeTransport? transport = null;
        transport = new FakeTransport(request =>
        {
            if (request[0] != (byte)CommandId.KeyMap)
                return null;
            transport!.QueuedResponses.Enqueue(LayoutPage(1));
            transport.QueuedResponses.Enqueue(LayoutPage(2));
            return LayoutPage(0);
        });
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();

        IReadOnlyList<byte[]> pages = await session.ExecuteCollectAsync(
            new CommandRequest { Name = "keymap", Packets = new[] { Packet.Create(CommandId.KeyMap) } },
            isLastPacket: p => ((p[2] << 8) | p[3]) == 2,
            idleTimeoutMs: 100);

        Assert.Equal(3, pages.Count);
        Assert.Equal(new[] { 0, 1, 2 }, pages.Select(p => (p[2] << 8) | p[3]));
        Assert.Single(transport.Written);
    }

    [Fact]
    public async Task ExecuteCollectAsync_CompletesAfterIdleTimeout()
    {
        var transport = new FakeTransport(request => request[0] == (byte)CommandId.KeyMap ? LayoutPage(0) : null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();

        var stopwatch = Stopwatch.StartNew();
        IReadOnlyList<byte[]> pages = await session.ExecuteCollectAsync(
            new CommandRequest { Name = "keymap", Packets = new[] { Packet.Create(CommandId.KeyMap) } },
            isLastPacket: p => ((p[2] << 8) | p[3]) == 9,
            idleTimeoutMs: 80);
        stopwatch.Stop();

        Assert.Single(pages);
        Assert.True(stopwatch.ElapsedMilliseconds >= 60, $"completed too early: {stopwatch.ElapsedMilliseconds} ms");
        Assert.Single(transport.Written);
    }

    [Fact]
    public async Task ExecuteCollectAsync_IgnoresUnmatchedPackets()
    {
        FakeTransport? transport = null;
        transport = new FakeTransport(request =>
        {
            if (request[0] != (byte)CommandId.KeyMap)
                return null;
            transport!.QueuedResponses.Enqueue(Packet.Create(CommandId.KeyEvent)); // foreign command
            transport.QueuedResponses.Enqueue(LayoutPage(1));
            transport.QueuedResponses.Enqueue(LayoutPage(2)); // last
            return LayoutPage(0);
        });
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();

        IReadOnlyList<byte[]> pages = await session.ExecuteCollectAsync(
            new CommandRequest { Name = "keymap", Packets = new[] { Packet.Create(CommandId.KeyMap) } },
            isLastPacket: p => ((p[2] << 8) | p[3]) == 2,
            idleTimeoutMs: 100);

        Assert.Equal(new[] { 0, 1, 2 }, pages.Select(p => (p[2] << 8) | p[3]));
    }

    [Fact]
    public async Task ExecuteCollectAsync_RetriesWhenNoPacketArrives()
    {
        int writes = 0;
        var transport = new FakeTransport(_ => ++writes == 2 ? LayoutPage(0) : null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();

        IReadOnlyList<byte[]> pages = await session.ExecuteCollectAsync(
            new CommandRequest
            {
                Name = "keymap",
                Packets = new[] { Packet.Create(CommandId.KeyMap) },
                TimeoutMs = 100,
                Retries = 1,
            },
            isLastPacket: _ => true,
            idleTimeoutMs: 60);

        Assert.Single(pages);
        Assert.Equal(2, transport.Written.Count);
    }

    [Fact]
    public async Task ExecuteCollectAsync_ThrowsTimeoutAfterRetriesExhausted()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();

        CommandTimeoutException error = await Assert.ThrowsAsync<CommandTimeoutException>(() =>
            session.ExecuteCollectAsync(
                new CommandRequest
                {
                    Name = "keymap",
                    Packets = new[] { Packet.Create(CommandId.KeyMap) },
                    TimeoutMs = 40,
                    Retries = 1,
                },
                isLastPacket: _ => true,
                idleTimeoutMs: 40));

        Assert.Equal(2, error.Attempts);
        Assert.Equal(2, transport.Written.Count);
    }

    private sealed class FakeTransport : IHidTransport
    {
        private readonly Func<byte[], byte[]?> _responder;

        public FakeTransport(Func<byte[], byte[]?> responder)
        {
            _responder = responder;
        }

        public List<byte[]> Written { get; } = new();

        public Queue<byte[]> QueuedResponses { get; } = new();

        public bool IsOpen { get; private set; }

        public event Action<byte[]>? PacketReceived;
        public event Action? Closed;

        public Task OpenAsync(CancellationToken cancellationToken = default)
        {
            IsOpen = true;
            return Task.CompletedTask;
        }

        public Task CloseAsync()
        {
            IsOpen = false;
            Closed?.Invoke();
            return Task.CompletedTask;
        }

        public Task WritePacketAsync(ReadOnlyMemory<byte> packet, CancellationToken cancellationToken = default)
        {
            byte[] copy = packet.ToArray();
            Written.Add(copy);
            byte[]? response = _responder(copy);
            if (response is not null)
                PacketReceived?.Invoke(response);
            while (QueuedResponses.Count > 0)
                PacketReceived?.Invoke(QueuedResponses.Dequeue());
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            IsOpen = false;
            return ValueTask.CompletedTask;
        }
    }
}
