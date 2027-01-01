using System.Diagnostics.CodeAnalysis;

namespace OpenCidoo.Core.Protocol;

public readonly record struct RgbColor(byte R, byte G, byte B);

/// <summary>Parsed response to light config read (0x07 main / 0x08 side, sub-command 0x01).</summary>
public sealed record LightConfig
{
    public required byte Mode { get; init; }
    public required byte Brightness { get; init; }
    public required byte Speed { get; init; }
    public required RgbColor Foreground { get; init; }
    public required RgbColor Background { get; init; }
    public required byte Direction { get; init; }
    public required byte FullColor { get; init; }
    public required byte Power { get; init; }
    public required byte Timer { get; init; }
}

/// <summary>Parsed response to effect list query (0x0A main / 0x02 side).</summary>
public sealed record LightModes
{
    public required IReadOnlyList<byte> Modes { get; init; }
    public required byte MaxSpeed { get; init; }
    public required byte MaxBrightness { get; init; }
}

/// <summary>Packet builders for lighting reads and writes (layouts verified on the C80).</summary>
public static class LightingPackets
{
    public const int CustomLightKeyCount = 132;
    public const int CustomLightPageSize = 54; // 18 keys * 3 bytes
    public const int CustomLightPageCount = 8;

    public static byte[] CreateModesRequest(bool side)
    {
        byte[] packet = Packet.Create(side ? CommandId.QuerySideLightModes : CommandId.QueryLightModes);
        packet[1] = 0x00;
        return packet;
    }

    public static byte[] CreateConfigReadRequest(bool side)
    {
        byte[] packet = Packet.Create(side ? CommandId.SideLightSet : CommandId.LightSet);
        packet[1] = 0x01;
        return packet;
    }

    /// <summary>0x07/0x08 with [1]=0, [4]=14 and the 13 config bytes at [5..17]. Fire-and-forget.</summary>
    public static byte[] CreateConfigWritePacket(LightConfig config, bool side)
    {
        byte[] packet = Packet.Create(side ? CommandId.SideLightSet : CommandId.LightSet);
        packet[1] = 0x00;
        packet[4] = 0x0E;
        packet[5] = config.Mode;
        packet[6] = config.Brightness;
        packet[7] = config.Speed;
        packet[8] = config.Foreground.R;
        packet[9] = config.Foreground.G;
        packet[10] = config.Foreground.B;
        packet[11] = config.Background.R;
        packet[12] = config.Background.G;
        packet[13] = config.Background.B;
        packet[14] = config.Direction;
        packet[15] = config.FullColor;
        packet[16] = config.Power;
        packet[17] = config.Timer;
        return packet;
    }

    /// <summary>Read request for custom per-key colours: [1]=0x80 for L0, 0x81 for L1.</summary>
    public static byte[] CreateCustomLightReadRequest(int layer)
    {
        if (layer is not (0 or 1))
            throw new ArgumentOutOfRangeException(nameof(layer), "Layer must be 0 or 1.");
        byte[] packet = Packet.Create(CommandId.CustomStaticLight);
        packet[1] = layer == 0 ? (byte)0x80 : (byte)0x81;
        return packet;
    }

    /// <summary>
    /// Custom per-key colour writes: 8 pages, [1]=layer index (0/1), [2..3]=page, [4]=byte count
    /// (54, last page 18), [5..]=RGB triples. 132 keys -> 396 bytes.
    /// </summary>
    public static IReadOnlyList<byte[]> CreateCustomLightWritePackets(int layer, ReadOnlySpan<byte> rgbBytes)
    {
        if (layer is not (0 or 1))
            throw new ArgumentOutOfRangeException(nameof(layer), "Layer must be 0 or 1.");
        if (rgbBytes.Length != CustomLightKeyCount * 3)
            throw new ArgumentException($"Expected {CustomLightKeyCount * 3} RGB bytes.", nameof(rgbBytes));

        var packets = new List<byte[]>(CustomLightPageCount);
        for (int page = 0; page < CustomLightPageCount; page++)
        {
            byte[] packet = Packet.Create(CommandId.CustomStaticLight);
            packet[1] = (byte)layer;
            packet[2] = (byte)(page >> 8);
            packet[3] = (byte)(page & 0xFF);
            int offset = page * CustomLightPageSize;
            int count = Math.Max(0, Math.Min(CustomLightPageSize, rgbBytes.Length - offset));
            packet[4] = (byte)count;
            rgbBytes.Slice(offset, count).CopyTo(packet.AsSpan(5));
            packets.Add(packet);
        }
        return packets;
    }
}

public static class LightingParser
{
    /// <summary>
    /// Response layout: [0]=command, [4]=len, [5..5+len) = list (len-4 bytes) + 2 unused bytes +
    /// maxSpeed + maxBrightness.
    /// </summary>
    public static bool TryParseModes(
        ReadOnlySpan<byte> packet, CommandId expectedCommand, [NotNullWhen(true)] out LightModes? modes)
    {
        modes = null;
        if (packet.Length < 5 || packet[0] != (byte)expectedCommand)
            return false;

        int length = packet[4];
        if (length < 4 || 5 + length > packet.Length)
            return false;

        ReadOnlySpan<byte> payload = packet.Slice(5, length);
        var list = new byte[length - 4];
        payload[..(length - 4)].CopyTo(list);
        modes = new LightModes
        {
            Modes = list,
            MaxSpeed = payload[length - 2],
            MaxBrightness = payload[length - 1],
        };
        return true;
    }

    /// <summary>
    /// Response layout: [0]=command, [4]=len, [5..] = mode, brightness, speed, fg RGB, bg RGB,
    /// direction, fullColor, power, timer. The device reports len = 12 but the timer byte follows it.
    /// </summary>
    public static bool TryParseConfig(
        ReadOnlySpan<byte> packet, CommandId expectedCommand, [NotNullWhen(true)] out LightConfig? config)
    {
        config = null;
        if (packet.Length < 18 || packet[0] != (byte)expectedCommand)
            return false;

        int length = packet[4];
        if (length < 12 || 5 + length > packet.Length)
            return false;

        ReadOnlySpan<byte> p = packet[5..];
        config = new LightConfig
        {
            Mode = p[0],
            Brightness = p[1],
            Speed = p[2],
            Foreground = new RgbColor(p[3], p[4], p[5]),
            Background = new RgbColor(p[6], p[7], p[8]),
            Direction = p[9],
            FullColor = p[10],
            Power = p[11],
            Timer = p[12],
        };
        return true;
    }
}
