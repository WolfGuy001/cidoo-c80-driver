namespace OpenCidoo.Core.Protocol;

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

/// <summary>Builders for macro slot reads (0x19, [1]=0x80+slot) and writes (5 pages, [1]=slot).</summary>
public static class MacroPackets
{
    public const int SlotCount = MacroParser.SlotCount;
    public const int SlotSize = MacroParser.RawSize;
    public const int BytesPerPage = MacroParser.BytesPerPage;
    public const int PageCount = 5; // ceil(256 / 58)
    public const int HeaderSize = 8;
    public const int MaxStepBytes = 0xF8; // 248 -> 62 steps max
    public const int MaxSteps = MaxStepBytes / 4;

    public static byte[] CreateSlotReadRequest(int slot)
    {
        ValidateSlot(slot);
        byte[] packet = Packet.Create(CommandId.MacroData);
        packet[1] = (byte)(0x80 + slot);
        return packet;
    }

    /// <summary>Vendor delMacroValue: 0x19 with [1]=0x03 and the macro index at [4]. Fire-and-forget.</summary>
    public static byte[] CreateDeleteRequest(int macroIndex)
    {
        if (macroIndex is < 0 or > 0x7F)
            throw new ArgumentOutOfRangeException(nameof(macroIndex), "Macro index must be 0..127.");
        byte[] packet = Packet.Create(CommandId.MacroData);
        packet[1] = 0x03;
        packet[4] = (byte)macroIndex;
        return packet;
    }

    /// <summary>
    /// 5 write pages: [0]=0x19, [1]=slot (0..9), [2..3]=page big-endian, [4]=byte count
    /// (58 for pages 0..3, 24 for page 4), [5..]=slot bytes of that page.
    /// </summary>
    public static IReadOnlyList<byte[]> CreateSlotWritePackets(int slot, ReadOnlySpan<byte> slotData)
    {
        ValidateSlot(slot);
        if (slotData.Length != SlotSize)
            throw new ArgumentException($"Expected {SlotSize} bytes.", nameof(slotData));

        var packets = new List<byte[]>(PageCount);
        for (int page = 0; page < PageCount; page++)
        {
            byte[] packet = Packet.Create(CommandId.MacroData);
            packet[1] = (byte)slot;
            packet[2] = (byte)(page >> 8);
            packet[3] = (byte)(page & 0xFF);
            int offset = page * BytesPerPage;
            int count = Math.Max(0, Math.Min(BytesPerPage, slotData.Length - offset));
            packet[4] = (byte)count;
            slotData.Slice(offset, count).CopyTo(packet.AsSpan(5));
            packets.Add(packet);
        }
        return packets;
    }

    /// <summary>
    /// Builds the 256-byte slot image: [0]=index | (isCopy ? 0x80 : 0), [1]=type, [3]=steps*4,
    /// [4..5]=count (big-endian), steps at offset 8 (4 bytes each: keyCode, flags, delay big-endian;
    /// flags = state &lt;&lt; 4 | type). The delay value is stored as given per step.
    /// </summary>
    public static byte[] BuildSlotData(int index, byte type, int count, IReadOnlyList<MacroStep> steps, bool isCopy = false)
    {
        if (index is < 0 or > 0x7F)
            throw new ArgumentOutOfRangeException(nameof(index), "Macro index must be 0..127.");
        if (count is < 0 or > 0xFFFF)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must be 0..65535.");
        ArgumentNullException.ThrowIfNull(steps);
        if (steps.Count > MaxSteps)
            throw new ArgumentException($"A macro can hold at most {MaxSteps} steps.", nameof(steps));

        var data = new byte[SlotSize];
        data[0] = (byte)((index & 0x7F) | (isCopy ? 0x80 : 0));
        data[1] = type;
        data[3] = (byte)(steps.Count * 4);
        data[4] = (byte)((count >> 8) & 0xFF);
        data[5] = (byte)(count & 0xFF);
        for (int i = 0; i < steps.Count; i++)
        {
            MacroStep step = steps[i];
            if (step.Delay is < 0 or > 0xFFFF)
                throw new ArgumentOutOfRangeException(nameof(steps), $"Step {i} delay must be 0..65535.");
            int offset = HeaderSize + i * 4;
            data[offset] = step.KeyCode;
            data[offset + 1] = (byte)(((step.State & 0x0F) << 4) | (step.Type & 0x0F));
            data[offset + 2] = (byte)((step.Delay >> 8) & 0xFF);
            data[offset + 3] = (byte)(step.Delay & 0xFF);
        }
        return data;
    }

    /// <summary>An unused slot is a zeroed 256-byte image (header step length 0 => not assigned).</summary>
    public static byte[] BuildEmptySlotData() => new byte[SlotSize];

    private static void ValidateSlot(int slot)
    {
        if (slot is < 0 or >= SlotCount)
            throw new ArgumentOutOfRangeException(nameof(slot), $"Slot must be 0..{SlotCount - 1}.");
    }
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
