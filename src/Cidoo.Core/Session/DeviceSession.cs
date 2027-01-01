using Cidoo.Core.Protocol;
using Cidoo.Core.Transport;

namespace Cidoo.Core.Session;

/// <summary>
/// Serializes commands to the keyboard: one request in flight, response matching by command byte,
/// bounded retries on timeout. Mirrors the queue model of the official web driver.
/// </summary>
public sealed class DeviceSession : IAsyncDisposable
{
    private sealed record Waiter(Func<byte[], bool> Matcher, TaskCompletionSource<byte[]> Completion);

    private readonly IHidTransport _transport;
    private readonly SessionOptions _options;
    private readonly SemaphoreSlim _requestGate = new(1, 1);
    private readonly object _waiterLock = new();
    private Waiter? _waiter;
    private bool _connected;

    public DeviceSession(IHidTransport transport, SessionOptions? options = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _options = options ?? new SessionOptions();
    }

    public bool IsConnected => _connected && _transport.IsOpen;

    /// <summary>Every packet sent or received, in order (for logging and raw dumps).</summary>
    public event Action<TraceEntry>? Trace;

    /// <summary>Every incoming packet, including unsolicited events and unmatched responses.</summary>
    public event Action<byte[]>? PacketObserved;

    /// <summary>Device disappeared or the transport closed unexpectedly.</summary>
    public event Action? Disconnected;

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (_connected) return;

        _transport.PacketReceived += OnPacketReceived;
        _transport.Closed += OnTransportClosed;
        try
        {
            await _transport.OpenAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _transport.PacketReceived -= OnPacketReceived;
            _transport.Closed -= OnTransportClosed;
            throw;
        }
        _connected = true;
    }

    public async Task<byte[]> ExecuteAsync(CommandRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Packets.Count == 0)
            throw new ArgumentException("Request must contain at least one packet.", nameof(request));
        foreach (var packet in request.Packets)
        {
            if (packet.Length != Packet.Length)
                throw new ArgumentException($"Every packet must be {Packet.Length} bytes.", nameof(request));
        }

        if (!IsConnected)
            throw new DeviceNotConnectedException();

        await _requestGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsConnected)
                throw new DeviceNotConnectedException();

            if (!request.ExpectResponse)
            {
                await SendPacketsAsync(request.Packets, cancellationToken).ConfigureAwait(false);
                return Array.Empty<byte>();
            }

            int timeoutMs = request.TimeoutMs ?? _options.DefaultTimeoutMs;
            int retries = Math.Max(0, request.Retries ?? _options.DefaultRetries);
            int attempts = 1 + retries;
            var matcher = request.Matcher ?? DefaultMatcher(request.Packets[0][Packet.CommandIndex]);

            for (int attempt = 1; attempt <= attempts; attempt++)
            {
                var completion = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
                var waiter = new Waiter(matcher, completion);
                lock (_waiterLock)
                {
                    _waiter = waiter;
                }

                try
                {
                    await SendPacketsAsync(request.Packets, cancellationToken).ConfigureAwait(false);
                    try
                    {
                        return await completion.Task.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs), cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (TimeoutException)
                    {
                        // Timed out on this attempt; fall through to retry.
                    }
                }
                finally
                {
                    lock (_waiterLock)
                    {
                        if (ReferenceEquals(_waiter, waiter))
                            _waiter = null;
                    }
                }
            }

            throw new CommandTimeoutException(request.Name, attempts, timeoutMs);
        }
        finally
        {
            _requestGate.Release();
        }
    }

    public async Task<DeviceStatus> GetDeviceStatusAsync(CancellationToken cancellationToken = default)
    {
        var response = await ExecuteAsync(CommandRequest.Create("handshake", CommandId.Handshake), cancellationToken)
            .ConfigureAwait(false);
        if (!HandshakeParser.TryParse(response, out var status))
            throw new InvalidResponseException("Device returned an invalid handshake response.");
        return status;
    }

    public async Task<ProductInfo> GetProductInfoAsync(CancellationToken cancellationToken = default)
    {
        // 0x0D answers in pages; page 0 is the product CSV, a page-1 packet with the build
        // timestamp may arrive right after it and must not be mistaken for the answer.
        var request = CommandRequest.Create("productInfo", CommandId.QueryProductInfo) with
        {
            Matcher = packet => packet.Length > 3
                && packet[Packet.CommandIndex] == (byte)CommandId.QueryProductInfo
                && ((packet[2] << 8) | packet[3]) == 0,
        };
        var response = await ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
        if (!ProductInfo.TryParse(response, out var info))
            throw new InvalidResponseException("Device returned an invalid product info response.");
        return info;
    }

    public async Task<string> GetSerialNumberAsync(CancellationToken cancellationToken = default)
    {
        var response = await ExecuteAsync(CommandRequest.Create("serialNumber", CommandId.SerialNumber), cancellationToken)
            .ConfigureAwait(false);
        if (!SerialNumberParser.TryParse(response, out var serial))
            throw new InvalidResponseException("Device returned an invalid serial number response.");
        return serial;
    }

    public async ValueTask DisposeAsync()
    {
        _transport.PacketReceived -= OnPacketReceived;
        _transport.Closed -= OnTransportClosed;
        _connected = false;
        await _transport.DisposeAsync().ConfigureAwait(false);
    }

    private static Func<byte[], bool> DefaultMatcher(byte command) =>
        packet => packet.Length > 0 && packet[Packet.CommandIndex] == command;

    private async Task SendPacketsAsync(IReadOnlyList<byte[]> packets, CancellationToken cancellationToken)
    {
        for (int i = 0; i < packets.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EmitTrace(new TraceEntry(Outgoing: true, packets[i]));
            await _transport.WritePacketAsync(packets[i], cancellationToken).ConfigureAwait(false);
            if (i < packets.Count - 1 && _options.WriteDelayMs > 0)
                await Task.Delay(_options.WriteDelayMs, cancellationToken).ConfigureAwait(false);
        }
    }

    private void OnPacketReceived(byte[] packet)
    {
        EmitTrace(new TraceEntry(Outgoing: false, packet));

        Waiter? matched = null;
        lock (_waiterLock)
        {
            if (_waiter is not null && _waiter.Matcher(packet))
            {
                matched = _waiter;
                _waiter = null;
            }
        }

        matched?.Completion.TrySetResult(packet);
        EmitObserved(packet);
    }

    private void OnTransportClosed()
    {
        Waiter? waiter;
        lock (_waiterLock)
        {
            _connected = false;
            waiter = _waiter;
            _waiter = null;
        }
        waiter?.Completion.TrySetException(new DeviceNotConnectedException());
        try
        {
            Disconnected?.Invoke();
        }
        catch
        {
            // A faulty subscriber must not break the session.
        }
    }

    private void EmitTrace(TraceEntry entry)
    {
        try
        {
            Trace?.Invoke(entry);
        }
        catch
        {
            // Logging must never break communication.
        }
    }

    private void EmitObserved(byte[] packet)
    {
        try
        {
            PacketObserved?.Invoke(packet);
        }
        catch
        {
            // Event subscribers must never break communication.
        }
    }
}
