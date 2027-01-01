namespace OpenCidoo.Core.Protocol;

public sealed record KeyBinding
{
    public required int Index { get; init; }
    public required byte Code1 { get; init; }
    public required byte HidCode { get; init; }
    public required byte Code3 { get; init; }
    public required byte Code4 { get; init; }

    public bool IsBlank => Code1 == 0 && HidCode == 0 && Code3 == 0 && Code4 == 0;
}

public static class KeyMapParser
{
    public const int KeysPerPage = 14;
    public const int LastPage = 9;
    public const int PageCount = 10;
    public const byte DefaultLayerByte = 0x80;
    public const byte FnLayerByte = 0x82;

    /// <summary>
    /// Response to 0x18: [0]=0x18, [1]=layer (0x80 default, 0x82 Fn), page at [2..3],
    /// [4]=byte count (N*4), then N entries of code1, hidCode, code3, code4.
    /// </summary>
    public static bool TryParsePage(
        ReadOnlySpan<byte> packet, byte layerByte, out int page, out List<KeyBinding> keys)
    {
        page = -1;
        keys = new List<KeyBinding>();
        if (packet.Length < 5 || packet[0] != (byte)CommandId.KeyMap || packet[1] != layerByte)
            return false;

        page = (packet[2] << 8) | packet[3];
        int count = packet[4];
        if (count % 4 != 0 || 5 + count > packet.Length)
            return false;

        int entries = count / 4;
        for (int i = 0; i < entries; i++)
        {
            int offset = 5 + i * 4;
            keys.Add(new KeyBinding
            {
                Index = page * KeysPerPage + i,
                Code1 = packet[offset],
                HidCode = packet[offset + 1],
                Code3 = packet[offset + 2],
                Code4 = packet[offset + 3],
            });
        }
        return true;
    }

    /// <summary>
    /// Response to 0x0E: [4]=number of columns (22 on the C80); byte packet[5+col] holds one bit
    /// per row (6 rows, 22 columns, index = row * 22 + col).
    /// </summary>
    public static bool TryParseFnEditable(ReadOnlySpan<byte> packet, out List<int> editableKeys)
    {
        editableKeys = new List<int>();
        if (packet.Length < 5 || packet[0] != (byte)CommandId.FnKeyState)
            return false;

        int length = packet[4];
        if (length <= 0 || 5 + length > packet.Length)
            return false;

        for (int col = 0; col < length; col++)
        {
            byte bits = packet[5 + col];
            for (int row = 0; row < 6; row++)
            {
                if ((bits & (1 << row)) != 0)
                    editableKeys.Add(row * 22 + col);
            }
        }
        editableKeys.Sort();
        return true;
    }

    /// <summary>Flattens parsed pages into a key list ordered by key index.</summary>
    public static List<KeyBinding> Flatten(IEnumerable<List<KeyBinding>> pages)
    {
        return pages.SelectMany(p => p).OrderBy(k => k.Index).ToList();
    }
}

/// <summary>Builders for keymap layer reads (0x18) and writes (10 pages of 56/24 bytes).</summary>
public static class KeyMapPackets
{
    public const int KeyCount = 132;
    public const int LayerDataSize = 0x210; // 528 = 132 keys * 4 bytes
    public const int PageSize = 0x38;       // 56 = 14 keys * 4 bytes
    public const int PageCount = 10;
    public const byte DefaultWriteLayerByte = 0x00;
    public const byte FnWriteLayerByte = 0x02;

    public static byte[] CreateLayerReadRequest(bool fnLayer)
    {
        byte[] packet = Packet.Create(CommandId.KeyMap);
        packet[1] = fnLayer ? KeyMapParser.FnLayerByte : KeyMapParser.DefaultLayerByte;
        return packet;
    }

    /// <summary>Packs bindings into the 528-byte layer image (slot i at byte offset i * 4).</summary>
    public static byte[] SerializeLayer(IReadOnlyList<KeyBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        var data = new byte[LayerDataSize];
        foreach (KeyBinding binding in bindings)
        {
            if (binding.Index < 0 || binding.Index >= KeyCount)
                throw new ArgumentOutOfRangeException(nameof(bindings), $"Key index {binding.Index} is outside 0..{KeyCount - 1}.");
            int offset = binding.Index * 4;
            data[offset] = binding.Code1;
            data[offset + 1] = binding.HidCode;
            data[offset + 2] = binding.Code3;
            data[offset + 3] = binding.Code4;
        }
        return data;
    }

    /// <summary>Unpacks the 528-byte layer image into 132 bindings ordered by key index.</summary>
    public static KeyBinding[] ParseLayer(ReadOnlySpan<byte> layerData)
    {
        if (layerData.Length != LayerDataSize)
            throw new ArgumentException($"Expected {LayerDataSize} bytes.", nameof(layerData));

        var result = new KeyBinding[KeyCount];
        for (int i = 0; i < KeyCount; i++)
        {
            int offset = i * 4;
            result[i] = new KeyBinding
            {
                Index = i,
                Code1 = layerData[offset],
                HidCode = layerData[offset + 1],
                Code3 = layerData[offset + 2],
                Code4 = layerData[offset + 3],
            };
        }
        return result;
    }

    /// <summary>
    /// 10 write pages: [0]=0x18, [1]=0x00 default / 0x02 Fn, [2..3]=page, [4]=byte count
    /// (56 for pages 0..8, 24 for page 9), [5..]=layer bytes of that page.
    /// </summary>
    public static IReadOnlyList<byte[]> CreateLayerWritePackets(bool fnLayer, ReadOnlySpan<byte> layerData)
    {
        if (layerData.Length != LayerDataSize)
            throw new ArgumentException($"Expected {LayerDataSize} bytes.", nameof(layerData));

        byte writeLayer = fnLayer ? FnWriteLayerByte : DefaultWriteLayerByte;
        var packets = new List<byte[]>(PageCount);
        for (int page = 0; page < PageCount; page++)
        {
            byte[] packet = Packet.Create(CommandId.KeyMap);
            packet[1] = writeLayer;
            packet[2] = (byte)(page >> 8);
            packet[3] = (byte)(page & 0xFF);
            int offset = page * PageSize;
            int count = Math.Max(0, Math.Min(PageSize, layerData.Length - offset));
            packet[4] = (byte)count;
            layerData.Slice(offset, count).CopyTo(packet.AsSpan(5));
            packets.Add(packet);
        }
        return packets;
    }
}

public static class CustomLightParser
{
    public const int KeysPerPage = 18;
    public const int LastPage = 7;

    /// <summary>
    /// Response to 0x09 with layer byte 0x80 (L0) / 0x81 (L1): page at [2..3], [4]=byte count,
    /// colors at [5..5+count), 3 bytes per key (R, G, B); index = page * 18 + i.
    /// </summary>
    public static bool TryParsePage(
        ReadOnlySpan<byte> packet, byte layerByte, out int page, out List<(int Index, RgbColor Color)> colors)
    {
        page = -1;
        colors = new List<(int, RgbColor)>();
        if (packet.Length < 5 || packet[0] != (byte)CommandId.CustomStaticLight || packet[1] != layerByte)
            return false;

        page = (packet[2] << 8) | packet[3];
        int count = packet[4];
        if (count % 3 != 0 || 5 + count > packet.Length)
            return false;

        int entries = count / 3;
        for (int i = 0; i < entries; i++)
        {
            int offset = 5 + i * 3;
            colors.Add((
                page * KeysPerPage + i,
                new RgbColor(packet[offset], packet[offset + 1], packet[offset + 2])));
        }
        return true;
    }
}
