namespace OpenCidoo.Core.Transport;

/// <summary>
/// Packet transport between the host and the keyboard. Packets are always 63-byte payloads
/// without the HID report ID; the transport owns framing (report ID 0x01).
/// </summary>
public interface IHidTransport : IAsyncDisposable
{
    bool IsOpen { get; }

    /// <summary>Raised for every incoming 63-byte packet. May be raised on a background thread.</summary>
    event Action<byte[]>? PacketReceived;

    /// <summary>Raised when the device disappears or the read loop stops unexpectedly.</summary>
    event Action? Closed;

    Task OpenAsync(CancellationToken cancellationToken = default);
    Task CloseAsync();
    Task WritePacketAsync(ReadOnlyMemory<byte> packet, CancellationToken cancellationToken = default);
}
