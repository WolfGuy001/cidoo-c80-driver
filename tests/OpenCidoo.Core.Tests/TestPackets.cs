using OpenCidoo.Core.Protocol;

namespace OpenCidoo.Core.Tests;

internal static class TestPackets
{
    /// <summary>Parses hex (spaces allowed) and zero-pads it to a full 63-byte packet.</summary>
    public static byte[] Pack(string hex)
    {
        byte[] bytes = Packet.FromHex(hex);
        if (bytes.Length > Packet.Length)
            throw new ArgumentException("Packet is longer than 63 bytes.", nameof(hex));
        var packet = new byte[Packet.Length];
        Buffer.BlockCopy(bytes, 0, packet, 0, bytes.Length);
        return packet;
    }
}
