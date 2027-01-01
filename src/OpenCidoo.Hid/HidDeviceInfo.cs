namespace OpenCidoo.Hid;

/// <summary>Describes one HID collection (interface) exposed by a device.</summary>
public sealed record HidDeviceInfo
{
    public required string DevicePath { get; init; }
    public required ushort VendorId { get; init; }
    public required ushort ProductId { get; init; }
    public required ushort ReleaseNumber { get; init; }
    public required ushort UsagePage { get; init; }
    public required ushort Usage { get; init; }
    public required int InputReportLength { get; init; }
    public required int OutputReportLength { get; init; }
    public required int FeatureReportLength { get; init; }
    public required string ProductName { get; init; }
    public required string Manufacturer { get; init; }
    public required string SerialNumber { get; init; }

    public string VendorIdHex => $"0x{VendorId:X4}";
    public string ProductIdHex => $"0x{ProductId:X4}";
}
