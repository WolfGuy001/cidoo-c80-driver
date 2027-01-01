namespace OpenCidoo.Core.Protocol;

using OpenCidoo.Core.Model;

/// <summary>Magnetic switch trigger packets (0x21 with byte 4 = 0x18).</summary>
public static class TriggerPackets
{
    public const int KeyCount = 132;
    public const int Columns = 22;
    public const int Rows = 6;
    public const int MaxValue = 0xFFFF;

    /// <summary>0x21 [4]=0x18 [5]=0x04: read global trigger config.</summary>
    public static byte[] CreateConfigReadPacket()
    {
        byte[] packet = Packet.Create(CommandId.Magnetic);
        packet[4] = 0x18;
        packet[5] = 0x04;
        return packet;
    }

    /// <summary>0x21 [4]=0x18 [5]=0x05 [6]=row [7]=col: read one key's trigger settings.</summary>
    public static byte[] CreateKeyReadPacket(int row, int col)
    {
        if (row is < 0 or >= Rows)
            throw new ArgumentOutOfRangeException(nameof(row), "Row must be 0..5.");
        if (col is < 0 or >= Columns)
            throw new ArgumentOutOfRangeException(nameof(col), "Column must be 0..21.");
        byte[] packet = Packet.Create(CommandId.Magnetic);
        packet[4] = 0x18;
        packet[5] = 0x05;
        packet[6] = (byte)row;
        packet[7] = (byte)col;
        return packet;
    }

    /// <summary>0x21 [4]=0x18 [5]=0x06: reset all trigger settings to defaults.</summary>
    public static byte[] CreateResetPacket()
    {
        byte[] packet = Packet.Create(CommandId.Magnetic);
        packet[4] = 0x18;
        packet[5] = 0x06;
        return packet;
    }

    /// <summary>
    /// 0x21 [4]=0x18 [5]=0x02: enter trigger-test mode. Bytes [6..27] are 22 column bitmasks
    /// (bit = row) selecting the physical keys to monitor; the keyboard then streams trigger
    /// events (0x21 [5]=0x01 row/col/travel) while keys move. Fire-and-forget.
    /// </summary>
    public static byte[] CreateTestOpenPacket()
    {
        byte[] packet = Packet.Create(CommandId.Magnetic);
        packet[4] = 0x18;
        packet[5] = 0x02;
        foreach (KeyLayoutEntry key in C80KeyLayout.Keys)
        {
            int row = key.Index / Columns;
            int col = key.Index % Columns;
            if (col >= 0 && col < Columns)
                packet[6 + col] |= (byte)(1 << row);
        }
        return packet;
    }

    /// <summary>0x21 [4]=0x18 [5]=0x03: leave trigger-test mode. Fire-and-forget.</summary>
    public static byte[] CreateTestClosePacket()
    {
        byte[] packet = Packet.Create(CommandId.Magnetic);
        packet[4] = 0x18;
        packet[5] = 0x03;
        return packet;
    }

    /// <summary>
    /// 0x21 [4]=0x18 with a 31-byte payload at [5..35]: [0]=mode, [1..22]=column bitmasks
    /// (bit row), [0x17..0x1E] = travel lo, travel lo, interval1 lo, interval2 lo,
    /// travel hi, travel hi, interval1 hi, interval2 hi. One packet per group of keys that
    /// share the same (mode, travel, interval1, interval2). Fire-and-forget.
    /// </summary>
    public static byte[] CreateTriggerWritePacket(byte mode, IReadOnlyList<int> keyIndices, int travel, int interval1, int interval2)
    {
        ArgumentNullException.ThrowIfNull(keyIndices);
        if (keyIndices.Count == 0)
            throw new ArgumentException("At least one key index is required.", nameof(keyIndices));
        Validate16(travel, nameof(travel));
        Validate16(interval1, nameof(interval1));
        Validate16(interval2, nameof(interval2));

        var payload = new byte[0x1F];
        payload[0] = mode;
        foreach (int index in keyIndices)
        {
            if (index is < 0 or >= KeyCount)
                throw new ArgumentOutOfRangeException(nameof(keyIndices), $"Key index {index} is outside 0..{KeyCount - 1}.");
            int row = index / Columns;
            int col = index % Columns;
            payload[col + 1] |= (byte)(1 << row);
        }
        payload[0x17] = (byte)(travel & 0xFF);
        payload[0x18] = (byte)(travel & 0xFF);
        payload[0x19] = (byte)(interval1 & 0xFF);
        payload[0x1A] = (byte)(interval2 & 0xFF);
        payload[0x1B] = (byte)((travel >> 8) & 0xFF);
        payload[0x1C] = (byte)((travel >> 8) & 0xFF);
        payload[0x1D] = (byte)((interval1 >> 8) & 0xFF);
        payload[0x1E] = (byte)((interval2 >> 8) & 0xFF);

        byte[] packet = Packet.Create(CommandId.Magnetic);
        packet[4] = 0x18;
        payload.CopyTo(packet, 5);
        return packet;
    }

    private static void Validate16(int value, string name)
    {
        if (value is < 0 or > MaxValue)
            throw new ArgumentOutOfRangeException(name, $"{name} must be 0..{MaxValue}.");
    }
}

/// <summary>Dead band packets (0x26): read [1]=0x00, write [1]=0x01, pages of 29 keys x 2 bytes.</summary>
public static class DeadBandPackets
{
    public const int KeyCount = 132;
    public const int BandSize = KeyCount * 2; // 264 bytes
    public const int PageSize = 0x3A;         // 58 bytes
    public const int PageCount = 5;           // 58,58,58,58,32

    public static byte[] CreateReadRequest()
    {
        byte[] packet = Packet.Create(CommandId.DeadBand);
        packet[1] = 0x00;
        return packet;
    }

    /// <summary>5 pages: [0]=0x26, [1]=0x01, [2..3]=page, [4]=count, [5..]=band bytes.</summary>
    public static IReadOnlyList<byte[]> CreateWritePackets(ReadOnlySpan<byte> bandBytes)
    {
        if (bandBytes.Length != BandSize)
            throw new ArgumentException($"Expected {BandSize} bytes.", nameof(bandBytes));

        var packets = new List<byte[]>(PageCount);
        for (int page = 0; page < PageCount; page++)
        {
            byte[] packet = Packet.Create(CommandId.DeadBand);
            packet[1] = 0x01;
            packet[2] = (byte)(page >> 8);
            packet[3] = (byte)(page & 0xFF);
            int offset = page * PageSize;
            int count = Math.Max(0, Math.Min(PageSize, bandBytes.Length - offset));
            packet[4] = (byte)count;
            bandBytes.Slice(offset, count).CopyTo(packet.AsSpan(5));
            packets.Add(packet);
        }
        return packets;
    }
}

/// <summary>Switch type (axis) packets (0x25): read [1]=0x02, write [1]=0x01, pages of 58 switch bytes.</summary>
public static class AxisPackets
{
    public const int KeyCount = 132;
    public const int PageSize = 0x3A; // 58
    public const int PageCount = 3;   // 58,58,16

    public static byte[] CreateReadRequest()
    {
        byte[] packet = Packet.Create(CommandId.SwitchTypeSet);
        packet[1] = 0x02;
        return packet;
    }

    /// <summary>3 pages: [0]=0x25, [1]=0x01, [2..3]=page, [4]=count, [5..]=switch byte per key.</summary>
    public static IReadOnlyList<byte[]> CreateWritePackets(ReadOnlySpan<byte> switchBytes)
    {
        if (switchBytes.Length != KeyCount)
            throw new ArgumentException($"Expected {KeyCount} bytes.", nameof(switchBytes));

        var packets = new List<byte[]>(PageCount);
        for (int page = 0; page < PageCount; page++)
        {
            byte[] packet = Packet.Create(CommandId.SwitchTypeSet);
            packet[1] = 0x01;
            packet[2] = (byte)(page >> 8);
            packet[3] = (byte)(page & 0xFF);
            int offset = page * PageSize;
            int count = Math.Max(0, Math.Min(PageSize, switchBytes.Length - offset));
            packet[4] = (byte)count;
            switchBytes.Slice(offset, count).CopyTo(packet.AsSpan(5));
            packets.Add(packet);
        }
        return packets;
    }
}

/// <summary>SOCD / PRCS packets (0x24).</summary>
public static class SocdPackets
{
    public const int Pages = 2;
    public const int EntriesPerPage = 10;
    public const int PagePayloadSize = 0x28; // 40 bytes = 10 entries x 4

    public static byte[] CreateDataReadRequest()
    {
        byte[] packet = Packet.Create(CommandId.PrcsData);
        packet[1] = 0x01;
        return packet;
    }

    public static byte[] CreatePowerReadRequest()
    {
        byte[] packet = Packet.Create(CommandId.PrcsData);
        packet[1] = 0x02;
        return packet;
    }

    /// <summary>0x24 [1]=0x03 [4]=0x01 [5]=power. Fire-and-forget.</summary>
    public static byte[] CreatePowerWritePacket(bool power)
    {
        byte[] packet = Packet.Create(CommandId.PrcsData);
        packet[1] = 0x03;
        packet[4] = 0x01;
        packet[5] = power ? (byte)1 : (byte)0;
        return packet;
    }

    /// <summary>
    /// 2 pages: [0]=0x24, [1]=0x00, [2..3]=page, [4]=0x28, 10 entries x 4 bytes at [5..]:
    /// state, model, keyCode1, keyCode2 for index = page * 10 + i; missing entries stay zero.
    /// </summary>
    public static IReadOnlyList<byte[]> CreateDataWritePackets(IReadOnlyList<SocdConfig> configs)
    {
        ArgumentNullException.ThrowIfNull(configs);
        var byIndex = new Dictionary<int, SocdConfig>();
        foreach (SocdConfig config in configs)
        {
            if (config.Index is < 0 or >= Pages * EntriesPerPage)
                throw new ArgumentOutOfRangeException(nameof(configs), $"SOCD index {config.Index} is outside 0..{Pages * EntriesPerPage - 1}.");
            byIndex[config.Index] = config;
        }

        var packets = new List<byte[]>(Pages);
        for (int page = 0; page < Pages; page++)
        {
            byte[] packet = Packet.Create(CommandId.PrcsData);
            packet[1] = 0x00;
            packet[2] = (byte)(page >> 8);
            packet[3] = (byte)(page & 0xFF);
            packet[4] = PagePayloadSize;
            for (int i = 0; i < EntriesPerPage; i++)
            {
                int index = page * EntriesPerPage + i;
                if (!byIndex.TryGetValue(index, out SocdConfig? config))
                    continue;
                int offset = 5 + i * 4;
                packet[offset] = config.State;
                packet[offset + 1] = config.Model;
                packet[offset + 2] = config.KeyCode1;
                packet[offset + 3] = config.KeyCode2;
            }
            packets.Add(packet);
        }
        return packets;
    }
}
