using System.Diagnostics.CodeAnalysis;

namespace Cidoo.Core.Protocol;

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
