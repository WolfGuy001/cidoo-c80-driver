using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.Core.Commands;

public sealed record MacroWriteResult(bool Acked);

/// <summary>Reads and writes macro slots (command 0x19). Mirrors the vendor MacroController.</summary>
public sealed class MacroService
{
    public const int AckTimeoutMs = 100;

    private readonly DeviceSession _session;

    public MacroService(DeviceSession session)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public async Task<MacroSlotData> GetSlotAsync(int slot, CancellationToken cancellationToken = default)
    {
        ValidateSlot(slot);
        byte slotByte = (byte)(0x80 + slot);
        var request = new CommandRequest
        {
            Name = "macroSlot" + slot,
            Packets = new[] { MacroPackets.CreateSlotReadRequest(slot) },
            Matcher = packet => packet.Length > 4
                && packet[0] == (byte)CommandId.MacroData
                && packet[1] == slotByte,
        };
        IReadOnlyList<byte[]> pages = await _session.ExecuteCollectAsync(
            request,
            isLastPacket: packet => packet.Length > 4
                && packet[0] == (byte)CommandId.MacroData
                && (((packet[2] << 8) | packet[3]) == MacroParser.PagesPerSlot - 1 || packet[4] == 0),
            idleTimeoutMs: 250,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return MacroParser.Parse(slot, pages);
    }

    public async Task<List<MacroSlotData>> GetAllSlotsAsync(CancellationToken cancellationToken = default)
    {
        var slots = new List<MacroSlotData>(MacroPackets.SlotCount);
        for (int slot = 0; slot < MacroPackets.SlotCount; slot++)
            slots.Add(await GetSlotAsync(slot, cancellationToken).ConfigureAwait(false));
        return slots;
    }

    /// <summary>
    /// Writes the 256-byte slot image as 5 pages. The vendor app sends the pages fire-and-forget
    /// and optionally waits for a <c>macroWriteFinish</c> packet (<c>0x19</c> with byte 1 &lt; 0x80,
    /// i.e. the slot number) for up to 100 ms; after the first timeout it stops waiting. We do the
    /// same: the first page waits for an ACK matching <c>0x19 [1]=slot</c>, and on timeout the
    /// remaining pages are sent fire-and-forget.
    /// </summary>
    public async Task<MacroWriteResult> WriteSlotAsync(int slot, ReadOnlyMemory<byte> slotData, CancellationToken cancellationToken = default)
    {
        ValidateSlot(slot);
        if (slotData.Length != MacroPackets.SlotSize)
            throw new ArgumentException($"Expected {MacroPackets.SlotSize} bytes.", nameof(slotData));

        IReadOnlyList<byte[]> packets = MacroPackets.CreateSlotWritePackets(slot, slotData.Span);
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
                        Name = "writeMacroSlot_" + slot + "_" + i,
                        Packets = new[] { packet },
                        Matcher = response => response.Length > 1
                            && response[0] == (byte)CommandId.MacroData
                            && response[1] == (byte)slot,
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
                    Name = "writeMacroSlot_" + slot + "_" + i,
                    Packets = new[] { packet },
                    ExpectResponse = false,
                }, cancellationToken).ConfigureAwait(false);
            }

            if (i < packets.Count - 1)
                await Task.Delay(5, cancellationToken).ConfigureAwait(false);
        }

        return new MacroWriteResult(acked);
    }

    /// <summary>Vendor delMacroValue request (0x19 [1]=0x03 [4]=macro index), fire-and-forget.</summary>
    public Task DeleteSlotAsync(int macroIndex, CancellationToken cancellationToken = default)
    {
        return _session.ExecuteAsync(new CommandRequest
        {
            Name = "delMacroValue",
            Packets = new[] { MacroPackets.CreateDeleteRequest(macroIndex) },
            ExpectResponse = false,
        }, cancellationToken);
    }

    private static void ValidateSlot(int slot)
    {
        if (slot is < 0 or >= MacroPackets.SlotCount)
            throw new ArgumentOutOfRangeException(nameof(slot), $"Slot must be 0..{MacroPackets.SlotCount - 1}.");
    }
}
