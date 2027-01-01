using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace OpenCidoo.Core.Protocol;

/// <summary>Parsed response to command 0x0D: comma-separated product identification.</summary>
public sealed record ProductInfo
{
    public required string Raw { get; init; }
    public required IReadOnlyList<string> Fields { get; init; }

    /// <summary>Field 4 of the CSV, e.g. <c>QK75EHEARGB</c>.</summary>
    public string Product => Field(4);

    /// <summary>Field 5 of the CSV, e.g. <c>V3.22.00</c>.</summary>
    public string Firmware => Field(5);

    public string Field(int index) => index >= 0 && index < Fields.Count ? Fields[index] : string.Empty;

    public static bool TryParse(ReadOnlySpan<byte> packet, [NotNullWhen(true)] out ProductInfo? info)
    {
        info = null;
        if (packet.Length <= 5 || packet[0] != (byte)CommandId.QueryProductInfo)
            return false;

        // 0x0D is paged: page 0 carries the product CSV, page 1 the build timestamp.
        if (((packet[2] << 8) | packet[3]) != 0)
            return false;

        int length = Math.Min(packet[4], packet.Length - 5);
        if (length <= 0)
            return false;

        var text = Encoding.UTF8.GetString(packet.Slice(5, length)).TrimEnd('\0', ' ');
        info = new ProductInfo
        {
            Raw = text,
            Fields = text.Split(','),
        };
        return true;
    }
}

/// <summary>Generic 0x0D page decoding (page 0 = product CSV, page 1 = build timestamp).</summary>
public static class ProductInfoPageParser
{
    public static bool TryParsePage(ReadOnlySpan<byte> packet, out int page, [NotNullWhen(true)] out string? text)
    {
        page = -1;
        text = null;
        if (packet.Length <= 5 || packet[0] != (byte)CommandId.QueryProductInfo)
            return false;

        page = (packet[2] << 8) | packet[3];
        int length = Math.Min(packet[4], packet.Length - 5);
        text = Encoding.UTF8.GetString(packet.Slice(5, length)).TrimEnd('\0', ' ');
        return true;
    }

    public static bool TryParseBuildTimestamp(ReadOnlySpan<byte> packet, [NotNullWhen(true)] out string? timestamp)
    {
        timestamp = null;
        if (!TryParsePage(packet, out int page, out string? text) || page != 1)
            return false;
        timestamp = text;
        return true;
    }
}

public static class SerialNumberParser
{
    /// <summary>Parses response to command 0x15. The C80 returns an empty string over USB.</summary>
    public static bool TryParse(ReadOnlySpan<byte> packet, [NotNullWhen(true)] out string? serial)
    {
        serial = null;
        if (packet.Length <= 5 || packet[0] != (byte)CommandId.SerialNumber)
            return false;

        int length = Math.Min(packet[4], packet.Length - 5);
        serial = Encoding.UTF8.GetString(packet.Slice(5, length)).Trim('\0', ' ', '\t', '\r', '\n');
        return true;
    }
}
