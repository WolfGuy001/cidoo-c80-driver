namespace Cidoo.Core.Protocol;

public sealed record MacroStep
{
    public required byte KeyCode { get; init; }
    public required byte Type { get; init; }
    public required byte State { get; init; }
    public required int Delay { get; init; }
}

/// <summary>One macro slot (0..9), reconstructed from the 5 pages of the 0x19 response.</summary>
public sealed record MacroSlotData
{
    public required int Slot { get; init; }

    /// <summary>True when the header has a plausible step length (4..248); empty slots are all 0xFF.</summary>
    public required bool IsAssigned { get; init; }

    public bool IsCopy { get; init; }
    public int Index { get; init; }
    public byte Type { get; init; }
    public int StepLength { get; init; }
    public int Count { get; init; }
    public required IReadOnlyList<MacroStep> Steps { get; init; }

    /// <summary>Page payloads concatenated at 58-byte page offsets (the vendor's "raw" view).</summary>
    public required byte[] RawData { get; init; }
}

public static class MacroParser
{
    public const int SlotCount = 10;
    public const int PagesPerSlot = 5;
    public const int BytesPerPage = 0x3A; // 58
    public const int RawSize = 0x100;

    /// <summary>
    /// Builds a macro slot from 0x19 pages (packet[1] = 0x80 + slot). Mirrors the vendor's
    /// <c>_processMacroSlot</c>: page 0 carries an 8-byte header, remaining pages are either
    /// "page" layout (each page repeats the header and starts its steps at payload[8]) or
    /// "flat" layout (payloads concatenate directly at page * 58 - 8).
    /// </summary>
    public static MacroSlotData Parse(int slot, IReadOnlyList<byte[]> pages)
    {
        var raw = new byte[RawSize];
        var stepBytes = new byte[RawSize];
        bool hasHeader = false;
        bool isCopy = false;
        int index = 0;
        byte type = 0;
        int stepLength = 0;
        int countField = 0;
        string layout = string.Empty;

        foreach (byte[] packet in pages)
        {
            if (packet.Length < 5 || packet[0] != (byte)CommandId.MacroData)
                continue;

            int page = (packet[2] << 8) | packet[3];
            if (page > PagesPerSlot - 1)
                continue;

            int count = Math.Min((int)packet[4], BytesPerPage);
            if (5 + count > packet.Length)
                count = packet.Length - 5;
            if (count < 0)
                count = 0;

            int flatOffset = page * BytesPerPage;
            int copy = Math.Min(count, RawSize - flatOffset);
            if (copy > 0)
                Buffer.BlockCopy(packet, 5, raw, flatOffset, copy);

            if (page == 0)
            {
                if (count >= 8)
                {
                    hasHeader = true;
                    index = raw[0] & 0x7F;
                    isCopy = (raw[0] & 0x80) != 0;
                    type = raw[1];
                    countField = (raw[4] << 8) | raw[5];
                    stepLength = raw[3];
                    if (count > 8)
                        Buffer.BlockCopy(packet, 13, stepBytes, 0, count - 8);
                }
            }
            else
            {
                if (layout.Length == 0)
                {
                    bool matchesHeader = hasHeader
                        && (packet[5] & 0x7F) == index
                        && packet[6] == type
                        && packet[8] == stepLength;
                    layout = matchesHeader ? "page" : "flat";
                }

                if (layout == "page")
                {
                    int n = count - 8;
                    int offset = page * 0x32; // 50
                    if (n > 0 && offset + n <= RawSize)
                        Buffer.BlockCopy(packet, 13, stepBytes, offset, n);
                }
                else
                {
                    int offset = flatOffset - 8;
                    if (offset >= 0 && offset + count <= RawSize)
                        Buffer.BlockCopy(packet, 5, stepBytes, offset, count);
                }
            }
        }

        bool assigned = hasHeader && stepLength >= 4 && stepLength <= 0xF8;
        var steps = new List<MacroStep>();
        if (assigned)
        {
            int stepCount = Math.Min(stepLength, 0xF8) / 4;
            for (int i = 0; i < stepCount; i++)
            {
                int o = i * 4;
                byte flags = stepBytes[o + 1];
                steps.Add(new MacroStep
                {
                    KeyCode = stepBytes[o],
                    Type = (byte)(flags & 0x0F),
                    State = (byte)((flags >> 4) & 0x0F),
                    Delay = (stepBytes[o + 2] << 8) | stepBytes[o + 3],
                });
            }
        }

        return new MacroSlotData
        {
            Slot = slot,
            IsAssigned = assigned,
            IsCopy = isCopy,
            Index = index,
            Type = type,
            StepLength = stepLength,
            Count = countField,
            Steps = steps,
            RawData = raw,
        };
    }
}
