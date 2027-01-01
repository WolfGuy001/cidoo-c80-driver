using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using OpenCidoo.Hid.Native;
using Microsoft.Win32.SafeHandles;

namespace OpenCidoo.Hid;

/// <summary>Enumerates HID collections via SetupAPI (hid.dll + setupapi.dll).</summary>
public static class HidDeviceEnumerator
{
    /// <summary>All HID collections, optionally filtered by USB vendor/product id.</summary>
    public static IReadOnlyList<HidDeviceInfo> Enumerate(ushort? vendorId = null, ushort? productId = null)
    {
        var results = new List<HidDeviceInfo>();
        var guid = NativeMethods.HidInterfaceGuid;
        IntPtr set = NativeMethods.SetupDiGetClassDevs(
            ref guid, IntPtr.Zero, IntPtr.Zero, NativeMethods.DigcfPresent | NativeMethods.DigcfDeviceInterface);
        if (set == IntPtr.Zero || set == new IntPtr(-1))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "SetupDiGetClassDevs failed.");

        try
        {
            for (int index = 0; ; index++)
            {
                var data = new NativeMethods.SpDeviceInterfaceData
                {
                    Size = Marshal.SizeOf<NativeMethods.SpDeviceInterfaceData>(),
                };
                if (!NativeMethods.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, index, ref data))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == NativeMethods.ErrorNoMoreItems)
                        break;
                    throw new Win32Exception(error, "SetupDiEnumDeviceInterfaces failed.");
                }

                string? path = GetDevicePath(set, ref data);
                if (path is null)
                    continue;

                var info = Describe(path, vendorId, productId);
                if (info is not null)
                    results.Add(info);
            }
        }
        finally
        {
            NativeMethods.SetupDiDestroyDeviceInfoList(set);
        }

        return results;
    }

    /// <summary>HID collections of a specific device that match the given usage page and usage.</summary>
    public static IReadOnlyList<HidDeviceInfo> Find(ushort vendorId, ushort productId, ushort usagePage, ushort usage)
    {
        return Enumerate(vendorId, productId)
            .Where(d => d.UsagePage == usagePage && d.Usage == usage)
            .ToList();
    }

    private static string? GetDevicePath(IntPtr set, ref NativeMethods.SpDeviceInterfaceData data)
    {
        NativeMethods.SetupDiGetDeviceInterfaceDetail(
            set, ref data, IntPtr.Zero, 0, out int required, IntPtr.Zero);
        if (required <= 0)
            return null;

        IntPtr buffer = Marshal.AllocHGlobal(required);
        try
        {
            // SP_DEVICE_INTERFACE_DETAIL_DATA_W.cbSize: 8 on x64, 6 on x86.
            Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
            if (!NativeMethods.SetupDiGetDeviceInterfaceDetail(set, ref data, buffer, required, out _, IntPtr.Zero))
                return null;
            return Marshal.PtrToStringUni(IntPtr.Add(buffer, 4));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static HidDeviceInfo? Describe(string path, ushort? vendorId, ushort? productId)
    {
        // Metadata can be queried with desiredAccess = 0, which also works for collections that
        // are exclusively opened by the system (keyboard/mouse boot collections).
        using SafeFileHandle handle = NativeMethods.CreateFile(
            path, 0, NativeMethods.FileShareReadWrite, IntPtr.Zero, NativeMethods.OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
            return null;

        if (!NativeMethods.HidD_GetAttributes(handle, out var attributes))
            return null;
        if (vendorId is not null && attributes.VendorId != vendorId.Value)
            return null;
        if (productId is not null && attributes.ProductId != productId.Value)
            return null;

        if (!NativeMethods.HidD_GetPreparsedData(handle, out IntPtr preparsed))
            return null;
        NativeMethods.HidpCaps caps;
        try
        {
            if (NativeMethods.HidP_GetCaps(preparsed, out caps) != 0x00110000) // HIDP_STATUS_SUCCESS
                return null;
        }
        finally
        {
            NativeMethods.HidD_FreePreparsedData(preparsed);
        }

        return new HidDeviceInfo
        {
            DevicePath = path,
            VendorId = attributes.VendorId,
            ProductId = attributes.ProductId,
            ReleaseNumber = attributes.VersionNumber,
            UsagePage = caps.UsagePage,
            Usage = caps.Usage,
            InputReportLength = caps.InputReportByteLength,
            OutputReportLength = caps.OutputReportByteLength,
            FeatureReportLength = caps.FeatureReportByteLength,
            ProductName = ReadString(NativeMethods.HidD_GetProductString, handle),
            Manufacturer = ReadString(NativeMethods.HidD_GetManufacturerString, handle),
            SerialNumber = ReadString(NativeMethods.HidD_GetSerialNumberString, handle),
        };
    }

    private delegate bool StringReader(SafeFileHandle device, StringBuilder buffer, int bufferLength);

    private static string ReadString(StringReader reader, SafeFileHandle handle)
    {
        var buffer = new StringBuilder(256);
        return reader(handle, buffer, 512) ? buffer.ToString() : string.Empty;
    }
}
