using System.ComponentModel;
using System.Globalization;
using System.Text;
using Cidoo.Core.Backup;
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
            "backup" => await BackupAsync(options).ConfigureAwait(false),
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

    private static async Task<int> BackupAsync(Options options)
    {
        HidDeviceInfo? target = FindTarget(options);
        if (target is null)
        {
            PrintTargetNotFound();
            return 1;
        }

        string output = options.Get("out") ?? $"cidoo-c80-backup-{DateTime.Now:yyyyMMdd-HHmmss}.json";
        var backupOptions = new BackupOptions
        {
            IncludeTriggers = !options.Has("no-triggers"),
            IncludeTransactions = !options.Has("no-trace"),
        };

        await using var device = new HidDevice(target);
        await using var session = new DeviceSession(device);
        await session.ConnectAsync().ConfigureAwait(false);

        var reader = new ConfigReader(
            session,
            new BackupDeviceDescriptor(target.VendorId, target.ProductId, target.ProductName),
            backupOptions);
        DeviceBackup backup = await reader.ReadAllAsync().ConfigureAwait(false);

        string json = BackupJson.Serialize(backup);
        string fullPath = Path.GetFullPath(output);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(fullPath, json + Environment.NewLine).ConfigureAwait(false);

        PrintBackupSummary(backup, fullPath, Encoding.UTF8.GetByteCount(json));
        return 0;
    }

    private static void PrintBackupSummary(DeviceBackup backup, string path, int jsonBytes)
    {
        DeviceIdentity id = backup.Identity;
        LightingBackup light = backup.Lighting;
        KeymapBackup keymap = backup.Keymap;
        int assignedMacros = backup.Macros.Count(m => m.IsAssigned);

        Console.WriteLine($"Backup written: {path} ({jsonBytes} bytes, {backup.Transactions.Count} raw packets)");
        Console.WriteLine($"  device     : {id.Product}, firmware {id.Firmware}{(id.BuildTimestamp.Length > 0 ? ", build " + id.BuildTimestamp : string.Empty)}");
        Console.WriteLine($"  lighting   : main {light.Main.Modes.Count} mode(s) maxSpeed={light.Main.MaxSpeed} maxBrightness={light.Main.MaxBrightness} config={(light.Main.ConfigReceived ? "yes" : "no")}; " +
                          $"side {light.Side.Modes.Count} mode(s) config={(light.Side.ConfigReceived ? "yes" : "no")}");
        Console.WriteLine($"  customLight: {string.Join(", ", light.CustomLight.Layers.Select(l => $"L{l.Layer} {l.PageCount} page(s) {(l.Complete ? "complete" : "incomplete")}"))}");
        Console.WriteLine($"  keymap     : default {keymap.Default.PageCount} page(s) / {keymap.Default.Keys.Count} keys, " +
                          $"fn {keymap.Fn.PageCount} page(s) / {keymap.Fn.Keys.Count} keys, fn-editable {keymap.FnEditable.Keys.Count} key(s)");
        Console.WriteLine($"  macros     : {assignedMacros} assigned of {backup.Macros.Count} slot(s)");
        Console.WriteLine($"  advanced   : {backup.AdvancedKeys.Entries.Count} entr(y/ies) over {backup.AdvancedKeys.PageCount} page(s)");
        Console.WriteLine($"  socd       : {backup.Socd.Configs.Count} config(s), power={(backup.Socd.Power is null ? "n/a" : backup.Socd.Power.Power ? "on" : "off")}");
        Console.WriteLine($"  axis       : {backup.Axis.Entries.Count} key(s) over {backup.Axis.PageCount} page(s)");
        Console.WriteLine($"  deadband   : {backup.DeadBand.Entries.Count} key(s) over {backup.DeadBand.PageCount} page(s)");
        Console.WriteLine($"  triggers   : {backup.Triggers.KeyCount} key(s) read, {backup.Triggers.FailedCount} failed" +
                          $"{(backup.Triggers.AbortedEarly ? " (aborted early)" : string.Empty)}, config={(backup.Triggers.Config is null ? "no" : "yes")}");
        Console.WriteLine($"  settings   : poll rate {(backup.Settings.PollRateHz is null ? "n/a" : backup.Settings.PollRateHz + " Hz")}, " +
                          $"sleep timer {(backup.Settings.SleepTimer is null ? "n/a" : backup.Settings.SleepTimer.SleepSeconds + "s/" + backup.Settings.SleepTimer.StandbySeconds + "s")}, " +
                          $"locks [{FormatLocks(backup.Settings.Locks)}]");
    }

    private static string FormatLocks(LockFlagsBackup locks)
    {
        var enabled = new List<string>();
        if (locks.LockWin) enabled.Add("win");
        if (locks.LockShiftTab) enabled.Add("shift+tab");
        if (locks.LockAltF4) enabled.Add("alt+f4");
        if (locks.LockAltTab) enabled.Add("alt+tab");
        if (locks.SuperPerformanceMode) enabled.Add("super-performance");
        if (locks.Is6KeyMode) enabled.Add("6-key");
        return enabled.Count == 0 ? "none" : string.Join(", ", enabled);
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

              cidoo backup [--out <file.json>] [--no-triggers] [--no-trace] [--path <device-path>]
                  Read the full configuration (read-only) into a JSON backup.
                  Default output: cidoo-c80-backup-<timestamp>.json in the current directory.
                  --no-triggers skips the 132 per-key trigger reads; --no-trace omits raw packets.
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
