using OpenCidoo.Core.Protocol;

namespace OpenCidoo.Core.Tests;

public class ProductInfoTests
{
    /// <summary>Response to 0x0D captured from a CIDOO C80, report ID stripped.</summary>
    private const string LiveProductInfoHex =
        "0D00000032573636392C33342C4B422C4D4C2C514B3735454845415247422C56332E32322E3030" +
        "000000000000000000000000000000000000000000000000";

    [Fact]
    public void TryParse_LiveC80ProductInfo_DecodesCsv()
    {
        byte[] packet = Packet.FromHex(LiveProductInfoHex);
        Assert.Equal(Packet.Length, packet.Length);

        Assert.True(ProductInfo.TryParse(packet, out ProductInfo? info));
        Assert.Equal("W669,34,KB,ML,QK75EHEARGB,V3.22.00", info!.Raw);
        Assert.Equal(new[] { "W669", "34", "KB", "ML", "QK75EHEARGB", "V3.22.00" }, info.Fields);
        Assert.Equal("QK75EHEARGB", info.Product);
        Assert.Equal("V3.22.00", info.Firmware);
        Assert.Equal("W669", info.Field(0));
        Assert.Equal(string.Empty, info.Field(99));
    }

    [Fact]
    public void TryParse_WrongCommand_ReturnsFalse()
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.Handshake;

        Assert.False(ProductInfo.TryParse(packet, out _));
    }

    [Fact]
    public void TryParse_PageOneBuildTimestamp_ReturnsFalse()
    {
        // Observed right after the page-0 answer: 0D 00 00 01 32 "Aug 20 2026,14:41:39"
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.QueryProductInfo;
        packet[3] = 0x01;
        packet[4] = 0x32;
        "Aug 20 2026,14:41:39"u8.CopyTo(packet.AsSpan(5));

        Assert.False(ProductInfo.TryParse(packet, out _));
    }

    [Fact]
    public void TryParse_ZeroLength_ReturnsFalse()
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.QueryProductInfo;

        Assert.False(ProductInfo.TryParse(packet, out _));
    }

    [Fact]
    public void TryParse_LengthBeyondPacket_IsClamped()
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.QueryProductInfo;
        packet[4] = 0xFF;
        "A,B,C,D,PRODUCT,FW"u8.CopyTo(packet.AsSpan(5));

        Assert.True(ProductInfo.TryParse(packet, out ProductInfo? info));
        Assert.Equal("PRODUCT", info!.Product);
        Assert.Equal("FW", info.Firmware);
    }
}

public class SerialNumberParserTests
{
    [Fact]
    public void TryParse_AllZeroPayload_ReturnsEmptyString()
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.SerialNumber;
        packet[4] = 0x20;

        Assert.True(SerialNumberParser.TryParse(packet, out string? serial));
        Assert.Equal(string.Empty, serial);
    }

    [Fact]
    public void TryParse_TextPayload_TrimsPadding()
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.SerialNumber;
        packet[4] = 8;
        "AB12\u0000\u0000\u0000\u0000"u8.CopyTo(packet.AsSpan(5));

        Assert.True(SerialNumberParser.TryParse(packet, out string? serial));
        Assert.Equal("AB12", serial);
    }

    [Fact]
    public void TryParse_WrongCommand_ReturnsFalse()
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.Handshake;

        Assert.False(SerialNumberParser.TryParse(packet, out _));
    }
}

public class PacketTests
{
    [Theory]
    [InlineData(CommandId.Handshake)]
    [InlineData(CommandId.QueryProductInfo)]
    [InlineData(CommandId.SerialNumber)]
    public void Create_ZeroFilledPacketWithCommandFirst(CommandId command)
    {
        byte[] packet = Packet.Create(command);

        Assert.Equal(Packet.Length, packet.Length);
        Assert.Equal((byte)command, packet[0]);
        Assert.All(packet.Skip(1), b => Assert.Equal(0, b));
    }

    [Fact]
    public void HexRoundTrip_PreservesBytes()
    {
        byte[] packet = Packet.Create(CommandId.Handshake);

        string spaced = Packet.ToHexSpaced(packet);
        Assert.StartsWith("01 00 00 00", spaced);
        Assert.Equal(Packet.Length * 3 - 1, spaced.Length);
        Assert.Equal(packet, Packet.FromHex(spaced));
        Assert.Equal(packet, Packet.FromHex(Packet.ToHex(packet)));
    }
}
