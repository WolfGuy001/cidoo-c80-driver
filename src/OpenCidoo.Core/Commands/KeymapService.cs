using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.Core.Commands;

/// <summary>Keymap layer (default or Fn) as read from the device: 528 raw bytes for 132 slots.</summary>
public sealed class KeyLayerState
{
    public const int KeyCount = KeyMapPackets.KeyCount;

    public required bool FnLayer { get; init; }
    public required int PageCount { get; init; }
    public required bool Complete { get; init; }
    public required byte[] Data { get; init; }

    public KeyBinding[] GetBindings() => KeyMapPackets.ParseLayer(Data);
}

public sealed record KeymapWriteResult(bool Acked, StoringWaitResult? Storing);

/// <summary>Reads, writes and verifies keymap layers (command 0x18).</summary>
public sealed class KeymapService
{
    public const int AckTimeoutMs = 100;

    private readonly DeviceSession _session;
    private readonly StoringWaiter _storingWaiter;

    public KeymapService(DeviceSession session, StoringWaiter? storingWaiter = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _storingWaiter = storingWaiter ?? new StoringWaiter(session);
    }

    public async Task<KeyLayerState> GetLayerAsync(bool fnLayer, CancellationToken cancellationToken = default)
    {
        byte layerByte = fnLayer ? KeyMapParser.FnLayerByte : KeyMapParser.DefaultLayerByte;
        var request = new CommandRequest
        {
            Name = fnLayer ? "keymap_fn" : "keymap_default",
            Packets = new[] { KeyMapPackets.CreateLayerReadRequest(fnLayer) },
            Matcher = packet => packet.Length > 3
                && packet[0] == (byte)CommandId.KeyMap
                && packet[1] == layerByte,
        };
        IReadOnlyList<byte[]> pages = await _session.ExecuteCollectAsync(
            request,
            isLastPacket: packet => KeyMapParser.TryParsePage(packet, layerByte, out int page, out _)
                && page == KeyMapParser.LastPage,
            idleTimeoutMs: 250,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var data = new byte[KeyMapPackets.LayerDataSize];
        foreach (byte[] page in pages)
        {
            if (!KeyMapParser.TryParsePage(page, layerByte, out _, out List<KeyBinding> keys))
                continue;
            foreach (KeyBinding key in keys)
            {
                int offset = key.Index * 4;
                if (offset < 0 || offset + 3 >= data.Length)
                    continue;
                data[offset] = key.Code1;
                data[offset + 1] = key.HidCode;
                data[offset + 2] = key.Code3;
                data[offset + 3] = key.Code4;
            }
        }

        return new KeyLayerState
        {
            FnLayer = fnLayer,
            PageCount = pages.Count,
            Complete = pages.Count >= KeyMapParser.PageCount,
            Data = data,
        };
    }

    /// <summary>
    /// Writes the full 528-byte layer (10 pages). The first page is written with an ACK wait
    /// (matcher: 0x18 with layer byte 0x00 or the written layer); if the device does not ACK,
    /// remaining pages are sent fire-and-forget. Then waits for the storing flag to clear.
    /// </summary>
    public async Task<KeymapWriteResult> WriteLayerAsync(
        bool fnLayer, ReadOnlyMemory<byte> layerData, bool waitForStoring = true, CancellationToken cancellationToken = default)
    {
        if (layerData.Length != KeyMapPackets.LayerDataSize)
            throw new ArgumentException($"Expected {KeyMapPackets.LayerDataSize} bytes.", nameof(layerData));

        IReadOnlyList<byte[]> packets = KeyMapPackets.CreateLayerWritePackets(fnLayer, layerData.Span);
        byte writeLayer = fnLayer ? KeyMapPackets.FnWriteLayerByte : KeyMapPackets.DefaultWriteLayerByte;
        string name = fnLayer ? "setFnKeyMapping" : "setKeyMapping";
        bool waitForAck = true;
        bool acked = false;

        for (int i = 0; i < packets.Count; i++)
        {
            byte[] packet = packets[i];
            if (waitForAck)
            {
                try
                {
                    await _session.ExecuteAsync(new CommandRequest
                    {
                        Name = name,
                        Packets = new[] { packet },
                        Matcher = response => response.Length > 1
                            && response[0] == (byte)CommandId.KeyMap
                            && (response[1] == 0x00 || response[1] == writeLayer),
                        TimeoutMs = AckTimeoutMs,
                        Retries = 0,
                    }, cancellationToken).ConfigureAwait(false);
                    acked = true;
                }
                catch (CommandTimeoutException)
                {
                    waitForAck = false;
                }
            }
            else
            {
                await _session.ExecuteAsync(new CommandRequest
                {
                    Name = name,
                    Packets = new[] { packet },
                    ExpectResponse = false,
                }, cancellationToken).ConfigureAwait(false);
            }

            if (i < packets.Count - 1)
                await Task.Delay(5, cancellationToken).ConfigureAwait(false);
        }

        StoringWaitResult? storing = waitForStoring
            ? await _storingWaiter.WaitAsync(writeLayer, cancellationToken).ConfigureAwait(false)
            : null;
        return new KeymapWriteResult(acked, storing);
    }
}
