using System.Runtime.InteropServices;

namespace OpenCidoo.Core.Protocol;

/// <summary>
/// Wire format shared by both directions: HID report ID 0x01 followed by a 63-byte packet whose
/// first byte is the command.
/// </summary>
public static class Packet
{
    public const int Length = 63;
    public const byte ReportId = 0x01;
    public const int CommandIndex = 0;

    /// <summary>Creates a zero-filled 63-byte packet with the command in byte 0.</summary>
    public static byte[] Create(CommandId command)
    {
        var packet = new byte[Length];
        packet[CommandIndex] = (byte)command;
        return packet;
    }

    /// <summary>Upper-case hex without separators, e.g. <c>0100000011...</c>.</summary>
    public static string ToHex(ReadOnlySpan<byte> data) => Convert.ToHexString(data);

    /// <summary>Upper-case hex with spaces between bytes, e.g. <c>01 00 00 00 11 ...</c>.</summary>
    public static string ToHexSpaced(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return string.Empty;
        return string.Create(data.Length * 3 - 1, data.ToArray(), static (span, bytes) =>
        {
            const string hex = "0123456789ABCDEF";
            for (int i = 0; i < bytes.Length; i++)
            {
                if (i > 0) span[i * 3 - 1] = ' ';
                span[i * 3] = hex[bytes[i] >> 4];
                span[i * 3 + 1] = hex[bytes[i] & 0x0F];
            }
        });
    }

    /// <summary>Parses hex text (spaces allowed) into a packet buffer.</summary>
    public static byte[] FromHex(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        Span<char> buffer = hex.Length <= 512 ? stackalloc char[hex.Length] : new char[hex.Length];
        int length = 0;
        foreach (char c in hex)
        {
            if (char.IsWhiteSpace(c)) continue;
            buffer[length++] = c;
        }
        return Convert.FromHexString(buffer[..length]);
    }
}
