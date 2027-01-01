using System.ComponentModel;
using System.Globalization;
using System.Text;
using Cidoo.Core.Protocol;
using Cidoo.Core.Session;
using Cidoo.Hid;

namespace Cidoo.Cli;

internal static class Program
{
    private const ushort DefaultVendorId = 0x2E3C;
    private const ushort DefaultProductId = 0xC368;
    private const ushort DefaultUsagePage = 0xFF1B;
    private const ushort DefaultUsage = 0x0091;

    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        try
        {
            return await RunAsync(args).ConfigureAwait(false);
        }
        catch (CliUsageException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            PrintUsage();
            return 1;
        }
        catch (Exception ex) when (ex is CidooException or Win32Exception or IOException or OperationCanceledException)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }

    private static async Task<int> RunAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }

        string command = args[0].ToLowerInvariant();
        var options = new Options(args.Skip(1));

        return command switch
        {
            "probe" => Probe(options),
            "info" => await InfoAsync(options).ConfigureAwait(false),
            "dump" => await DumpAsync(options).ConfigureAwait(false),
            _ => throw new CliUsageException($"Unknown command '{args[0]}'."),
        };
    }

    private static int Probe(Options options)
    {
        ushort? vendorId = ParseUshort(options.Get("vid")) ?? DefaultVendorId;
        ushort? productId = ParseUshort(options.Get("pid")) ?? DefaultProductId;
        if (options.Has("all"))
        {
            vendorId = null;
            productId = null;
        }

        IReadOnlyList<HidDeviceInfo> devices = vendorId is null
            ? HidDeviceEnumerator.Enumerate()
            : HidDeviceEnumerator.Enumerate(vendorId, productId);

        if (devices.Count == 0)
        {
            Console.WriteLine("No matching HID interfaces found.");
            return 1;
        }

        Console.WriteLine($"Found {devices.Count} HID interface(s):");
        foreach (HidDeviceInfo device in devices)
        {
            bool isConfig = device.UsagePage == DefaultUsagePage && device.Usage == DefaultUsage;
            Console.WriteLine();
            Console.WriteLine($"  {(isConfig ? "[config]" : "        ")} {device.DevicePath}");
            Console.WriteLine($"            device:    VID {device.VendorIdHex} PID {device.ProductIdHex} rev 0x{device.ReleaseNumber:X4}");
            Console.WriteLine($"            interface: usagePage=0x{device.UsagePage:X4} usage=0x{device.Usage:X4} in={device.InputReportLength} out={device.OutputReportLength} feature={device.FeatureReportLength}");
            Console.WriteLine($"            strings:   product='{device.ProductName}' manufacturer='{device.Manufacturer}' serial='{device.SerialNumber}'");
        }

        return 0;
    }

    private static async Task<int> InfoAsync(Options options)
    {
        HidDeviceInfo? target = FindTarget(options);
        if (target is null)
        {
            PrintTargetNotFound();
            return 1;
        }

        await using var device = new HidDevice(target);
        await using var session = new DeviceSession(device);
        await session.ConnectAsync().ConfigureAwait(false);

        DeviceStatus status = await session.GetDeviceStatusAsync().ConfigureAwait(false);
        ProductInfo productInfo = await session.GetProductInfoAsync().ConfigureAwait(false);
        string serial = await session.GetSerialNumberAsync().ConfigureAwait(false);

        PrintDevice(target, status, productInfo, serial);
        return 0;
    }

    private static async Task<int> DumpAsync(Options options)
    {
        HidDeviceInfo? target = FindTarget(options);
        if (target is null)
        {
            PrintTargetNotFound();
            return 1;
        }

        var consoleLock = new object();
        await using var device = new HidDevice(target);
        await using var session = new DeviceSession(device);
        session.Trace += entry =>
        {
            lock (consoleLock)
            {
                Console.WriteLine($"{(entry.Outgoing ? "TX" : "RX")} {Packet.ToHexSpaced(entry.Packet)}");
            }
        };

        await session.ConnectAsync().ConfigureAwait(false);

        lock (consoleLock) Console.WriteLine("--- handshake (0x01) ---");
        await session.GetDeviceStatusAsync().ConfigureAwait(false);

        lock (consoleLock) Console.WriteLine("--- product info (0x0D) ---");
        await session.GetProductInfoAsync().ConfigureAwait(false);

        lock (consoleLock) Console.WriteLine("--- serial number (0x15) ---");
        await session.GetSerialNumberAsync().ConfigureAwait(false);

        return 0;
    }

    private static HidDeviceInfo? FindTarget(Options options)
    {
        string? path = options.Get("path");
        if (!string.IsNullOrEmpty(path))
        {
            return HidDeviceEnumerator.Enumerate()
                .FirstOrDefault(d => string.Equals(d.DevicePath, path, StringComparison.OrdinalIgnoreCase))
                ?? throw new CidooException($"HID interface not found: {path}");
        }

        ushort vendorId = ParseUshort(options.Get("vid")) ?? DefaultVendorId;
        ushort productId = ParseUshort(options.Get("pid")) ?? DefaultProductId;
        return HidDeviceEnumerator.Find(vendorId, productId, DefaultUsagePage, DefaultUsage).FirstOrDefault();
    }

    private static void PrintDevice(HidDeviceInfo target, DeviceStatus status, ProductInfo productInfo, string serial)
    {
        DeviceCapabilities capabilities = status.Capabilities;
        IReadOnlyList<string> enabled = capabilities.EnabledNames();

        Console.WriteLine($"Device       : {target.ProductName} ({target.VendorIdHex}:{target.ProductIdHex})");
        Console.WriteLine($"Interface    : usagePage=0x{target.UsagePage:X4} usage=0x{target.Usage:X4} reports {target.InputReportLength}/{target.OutputReportLength}");
        Console.WriteLine($"Product      : {productInfo.Product}");
        Console.WriteLine($"Firmware     : {productInfo.Firmware}");
        Console.WriteLine($"Product raw  : {productInfo.Raw}");
        Console.WriteLine($"Serial       : {(serial.Length == 0 ? "(empty)" : serial)}");
        Console.WriteLine($"Mode         : {FormatMode(status)}");
        Console.WriteLine($"Battery      : {status.BatteryPercent}% (status 0x{status.BatteryStatus:X2})");
        Console.WriteLine($"Tri-mode     : 0x{status.TriMode:X2}");
        Console.WriteLine($"Capabilities : {(enabled.Count == 0 ? "(none)" : string.Join(", ", enabled))}");
        Console.WriteLine($"SupportData  : {Packet.ToHexSpaced(capabilities.SupportData)}");
    }

    private static string FormatMode(DeviceStatus status) => status.RawMode switch
    {
        (byte)DeviceMode.Usb => "USB",
        (byte)DeviceMode.Bluetooth => "Bluetooth",
        (byte)DeviceMode.Wireless24G => "2.4 GHz",
        _ => string.Create(CultureInfo.InvariantCulture, $"0x{status.RawMode:X2}"),
    };

    private static void PrintTargetNotFound()
    {
        Console.Error.WriteLine(
            $"error: config interface not found (VID 0x{DefaultVendorId:X4}, PID 0x{DefaultProductId:X4}, " +
            $"usagePage 0x{DefaultUsagePage:X4}, usage 0x{DefaultUsage:X4}).");
        Console.Error.WriteLine("Connect the keyboard over USB and run 'cidoo probe' to list interfaces.");
    }

    private static ushort? ParseUshort(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        string text = value.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (ushort.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort hex))
                return hex;
        }
        else if (ushort.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort dec))
        {
            return dec;
        }

        throw new CliUsageException($"Invalid 16-bit number: '{value}'.");
    }

    private static void PrintUsage()
    {
        Console.WriteLine(
            """
            cidoo - offline CLI for the CIDOO C80 keyboard

            Usage:
              cidoo probe [--vid 2E3C] [--pid C368] [--all]
                  List HID interfaces of the keyboard (--all lists every HID interface).

              cidoo info [--path <device-path>] [--vid 2E3C] [--pid C368]
                  Connect and print status, product info and capabilities.

              cidoo dump [--path <device-path>] [--vid 2E3C] [--pid C368]
                  Print raw TX/RX hex for handshake, product info and serial number.
            """);
    }

    private sealed class Options
    {
        private readonly Dictionary<string, string?> _values = new(StringComparer.OrdinalIgnoreCase);

        public Options(IEnumerable<string> args)
        {
            var list = args.ToList();
            for (int i = 0; i < list.Count; i++)
            {
                string token = list[i];
                if (!token.StartsWith("--", StringComparison.Ordinal))
                    throw new CliUsageException($"Unexpected argument '{token}'.");

                string name = token[2..];
                string? value = null;
                int equals = name.IndexOf('=');
                if (equals >= 0)
                {
                    value = name[(equals + 1)..];
                    name = name[..equals];
                }
                else if (i + 1 < list.Count && !list[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    value = list[++i];
                }

                _values[name] = value;
            }
        }

        public bool Has(string name) => _values.ContainsKey(name);

        public string? Get(string name) => _values.TryGetValue(name, out string? value) ? value : null;
    }

    private sealed class CliUsageException : Exception
    {
        public CliUsageException(string message) : base(message) { }
    }
}
