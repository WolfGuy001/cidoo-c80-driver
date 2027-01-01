using OpenCidoo.Core.Transport;

namespace OpenCidoo.Core.Tests;

/// <summary>In-memory transport for session/service tests.</summary>
internal sealed class FakeTransport : IHidTransport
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
