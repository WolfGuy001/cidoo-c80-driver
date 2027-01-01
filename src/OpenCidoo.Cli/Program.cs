using System.ComponentModel;
using System.Globalization;
using System.Text;
using OpenCidoo.Core.Backup;
using OpenCidoo.Core.Commands;
using OpenCidoo.Core.Model;
using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;
using OpenCidoo.Hid;

namespace OpenCidoo.Cli;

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
        if (command == "light")
            return await LightAsync(args.Skip(1).ToArray()).ConfigureAwait(false);
        if (command == "keys")
            return await KeysAsync(args.Skip(1).ToArray()).ConfigureAwait(false);
        if (command == "settings")
            return await SettingsAsync(args.Skip(1).ToArray()).ConfigureAwait(false);
        if (command == "macros")
            return await MacrosAsync(args.Skip(1).ToArray()).ConfigureAwait(false);
        if (command == "magnetic")
            return await MagneticAsync(args.Skip(1).ToArray()).ConfigureAwait(false);

        var options = new Options(args.Skip(1));

        return command switch
        {
            "probe" => Probe(options),
            "info" => await InfoAsync(options).ConfigureAwait(false),
            "dump" => await DumpAsync(options).ConfigureAwait(false),
            "backup" => await BackupAsync(options).ConfigureAwait(false),
            "restore" => await RestoreAsync(options).ConfigureAwait(false),
            _ => throw new CliUsageException($"Unknown command '{args[0]}'."),
        };
    }

    private static async Task<int> RestoreAsync(Options options)
    {
        string? input = options.Get("in");
        if (string.IsNullOrWhiteSpace(input))
            throw new CliUsageException("--in <backup.json> is required.");
        string fullPath = Path.GetFullPath(input);
        if (!File.Exists(fullPath))
            throw new CidooException($"Backup file not found: {fullPath}");

        string json = await File.ReadAllTextAsync(fullPath).ConfigureAwait(false);
        DeviceBackup? backup = BackupJson.Deserialize(json);
        if (backup is null)
            throw new CidooException("Backup file is not valid JSON.");
        if (backup.SchemaVersion != 1)
            throw new CidooException($"Unsupported backup schema version {backup.SchemaVersion} (expected 1).");

        var restoreOptions = new RestoreOptions
        {
            RestoreLighting = !options.Has("no-lighting"),
            RestoreKeymap = !options.Has("no-keymap"),
            RestoreMacros = !options.Has("no-macros"),
            RestoreTriggers = !options.Has("no-triggers"),
        };

        HidDeviceInfo? target = FindTarget(options);
        if (target is null)
        {
            PrintTargetNotFound();
            return 1;
        }

        await using var device = new HidDevice(target);
        await using var session = new DeviceSession(device);
        await session.ConnectAsync().ConfigureAwait(false);

        var restorer = new ConfigRestorer(session, restoreOptions);
        RestoreResult result = await restorer.RestoreAllAsync(backup).ConfigureAwait(false);

        Console.WriteLine($"Restore from {fullPath}");
        Console.WriteLine($"  backup: product {backup.Identity.Product}, firmware {backup.Identity.Firmware}, captured {backup.CapturedAt:yyyy-MM-dd HH:mm:ss}");
        foreach (RestoreSectionResult section in result.Sections)
            Console.WriteLine($"  {section.Section,-11}: {section.Status.ToString().ToLowerInvariant()} — {section.Detail}");
        Console.WriteLine(result.AllOk ? "Restore completed." : "Restore finished with mismatches (exit code 1).");
        return result.AllOk ? 0 : 1;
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

        string output = options.Get("out") ?? $"opencidoo-backup-{DateTime.Now:yyyyMMdd-HHmmss}.json";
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
        Console.Error.WriteLine("Connect the keyboard over USB and run 'opencidoo probe' to list interfaces.");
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

    private static async Task<int> LightAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintLightUsage();
            return 0;
        }

        string action = args[0].ToLowerInvariant();
        return action switch
        {
            "get" => await LightGetAsync(new Options(args.Skip(1))).ConfigureAwait(false),
            "set" => await LightSetAsync(args.Skip(1).ToArray()).ConfigureAwait(false),
            "perkey" => await LightPerKeyAsync(args.Skip(1).ToArray()).ConfigureAwait(false),
            _ => throw new CliUsageException($"Unknown light action '{args[0]}'."),
        };
    }

    private static async Task<int> LightGetAsync(Options options)
    {
        EnsureKnownOptions(options, "path", "vid", "pid");
        HidDeviceInfo? target = FindTarget(options);
        if (target is null)
        {
            PrintTargetNotFound();
            return 1;
        }

        await using var device = new HidDevice(target);
        await using var session = new DeviceSession(device);
        await session.ConnectAsync().ConfigureAwait(false);
        var lighting = new LightingService(session);

        foreach (bool side in new[] { false, true })
        {
            LightModes modes = await lighting.GetModesAsync(side).ConfigureAwait(false);
            LightConfig config = await lighting.GetConfigAsync(side).ConfigureAwait(false);
            Console.WriteLine($"{(side ? "Side" : "Main")} light:");
            Console.WriteLine($"  modes  : {(modes.Modes.Count == 0 ? "(none)" : string.Join(", ", modes.Modes))} (maxSpeed={modes.MaxSpeed}, maxBrightness={modes.MaxBrightness})");
            Console.WriteLine($"  config : {FormatLightConfig(config)}");
        }
        Console.WriteLine("Per-key colours: 'opencidoo light perkey get --layer 0|1' (shown when the main light mode is 10).");
        return 0;
    }

    private static async Task<int> LightSetAsync(string[] args)
    {
        if (args.Length == 0)
            throw new CliUsageException("Usage: opencidoo light set <main|side> [--mode N] [--brightness N] [--speed N] [--fg RRGGBB] [--bg RRGGBB] [--direction N] [--full-color N] [--power N] [--timer N]");

        bool side = args[0].ToLowerInvariant() switch
        {
            "main" => false,
            "side" => true,
            _ => throw new CliUsageException($"Expected 'main' or 'side', got '{args[0]}'."),
        };
        var options = new Options(args.Skip(1));
        EnsureKnownOptions(options, "path", "vid", "pid", "mode", "brightness", "speed", "fg", "bg", "direction", "full-color", "power", "timer");
        bool hasChange = options.Names.Any(n => n is "mode" or "brightness" or "speed" or "fg" or "bg" or "direction" or "full-color" or "power" or "timer");
        if (!hasChange)
            throw new CliUsageException("No fields to change (pass at least one of --mode --brightness --speed --fg --bg --direction --full-color --power --timer).");

        HidDeviceInfo? target = FindTarget(options);
        if (target is null)
        {
            PrintTargetNotFound();
            return 1;
        }

        await using var device = new HidDevice(target);
        await using var session = new DeviceSession(device);
        await session.ConnectAsync().ConfigureAwait(false);
        var lighting = new LightingService(session);

        LightConfig before = await lighting.GetConfigAsync(side).ConfigureAwait(false);
        LightConfig updated = before with
        {
            Mode = ApplyByteOption(options, "mode", before.Mode),
            Brightness = ApplyByteOption(options, "brightness", before.Brightness),
            Speed = ApplyByteOption(options, "speed", before.Speed),
            Foreground = options.Get("fg") is { } fg ? ParseColor(fg, "--fg") : before.Foreground,
            Background = options.Get("bg") is { } bg ? ParseColor(bg, "--bg") : before.Background,
            Direction = ApplyByteOption(options, "direction", before.Direction),
            FullColor = ApplyByteOption(options, "full-color", before.FullColor),
            Power = ApplyByteOption(options, "power", before.Power),
            Timer = ApplyByteOption(options, "timer", before.Timer),
        };

        await lighting.SetConfigAsync(updated, side).ConfigureAwait(false);
        await Task.Delay(80).ConfigureAwait(false);
        LightConfig readBack = await lighting.GetConfigAsync(side).ConfigureAwait(false);

        Console.WriteLine($"{(side ? "Side" : "Main")} light updated:");
        Console.WriteLine($"  before : {FormatLightConfig(before)}");
        Console.WriteLine($"  sent   : {FormatLightConfig(updated)}");
        Console.WriteLine($"  read   : {FormatLightConfig(readBack)}");
        bool verified = readBack == updated;
        Console.WriteLine(verified ? "  verified: read-back matches written config." : "  warning: read-back differs from written config.");
        return verified ? 0 : 1;
    }

    private static async Task<int> LightPerKeyAsync(string[] args)
    {
        if (args.Length == 0)
            throw new CliUsageException("Usage: opencidoo light perkey <get|set> --layer <0|1> ...");

        string action = args[0].ToLowerInvariant();
        var options = new Options(args.Skip(1));

        if (action == "get")
        {
            EnsureKnownOptions(options, "path", "vid", "pid", "layer", "all");
            int layer = ParseLayer(options.Get("layer"));
            HidDeviceInfo? target = FindTarget(options);
            if (target is null)
            {
                PrintTargetNotFound();
                return 1;
            }

            await using var device = new HidDevice(target);
            await using var session = new DeviceSession(device);
            await session.ConnectAsync().ConfigureAwait(false);
            var lighting = new LightingService(session);
            CustomLightLayerState state = await lighting.GetCustomLightAsync(layer).ConfigureAwait(false);
            PrintCustomLayer(state, options.Has("all"));
            return 0;
        }

        if (action == "set")
        {
            EnsureKnownOptions(options, "path", "vid", "pid", "layer", "fill", "index", "color", "activate");
            int layer = ParseLayer(options.Get("layer"));
            bool activate = options.Has("activate");
            string? fill = options.Get("fill");
            IReadOnlyList<string?> indexValues = options.GetAll("index");
            IReadOnlyList<string?> colorValues = options.GetAll("color");

            if (fill is null && indexValues.Count == 0)
                throw new CliUsageException("Pass either --fill RRGGBB or at least one --index N --color RRGGBB pair.");
            if (fill is not null && (indexValues.Count > 0 || colorValues.Count > 0))
                throw new CliUsageException("Use either --fill or --index/--color pairs, not both.");

            var updates = new List<(int Index, RgbColor Color)>();
            if (fill is not null)
            {
                RgbColor color = ParseColor(fill, "--fill");
                for (int i = 0; i < CustomLightLayerState.KeyCount; i++)
                    updates.Add((i, color));
            }
            else
            {
                if (indexValues.Count != colorValues.Count)
                    throw new CliUsageException("Each --index needs a matching --color.");
                for (int i = 0; i < indexValues.Count; i++)
                {
                    int index = ParseKeyIndex(indexValues[i]);
                    RgbColor color = ParseColor(colorValues[i] ?? string.Empty, "--color");
                    updates.Add((index, color));
                }
            }

            HidDeviceInfo? target = FindTarget(options);
            if (target is null)
            {
                PrintTargetNotFound();
                return 1;
            }

            await using var device = new HidDevice(target);
            await using var session = new DeviceSession(device);
            await session.ConnectAsync().ConfigureAwait(false);
            var lighting = new LightingService(session);

            CustomLightLayerState before = await lighting.GetCustomLightAsync(layer).ConfigureAwait(false);
            var colors = (RgbColor[])before.Colors.Clone();
            foreach ((int index, RgbColor color) in updates)
                colors[index] = color;

            byte[] bytes = CustomLightLayerState.SerializeColors(colors);
            bool acked = await lighting.SetCustomLightAsync(layer, bytes).ConfigureAwait(false);
            await Task.Delay(80).ConfigureAwait(false);
            CustomLightLayerState after = await lighting.GetCustomLightAsync(layer).ConfigureAwait(false);
            bool verified = after.Colors.SequenceEqual(colors);

            Console.WriteLine($"Custom light layer {layer}: wrote {LightingPackets.CustomLightPageCount} page(s), device ack: {(acked ? "yes" : "no (fire-and-forget)")}");
            foreach ((int index, RgbColor color) in updates.Take(16))
                Console.WriteLine($"  key {index,3}: {FormatColor(color)}");
            if (updates.Count > 16)
                Console.WriteLine($"  ... and {updates.Count - 16} more key(s)");
            Console.WriteLine($"  read-back: {after.PageCount} page(s), {after.Colors.Count(c => c != default)} non-zero key(s), matches written colours: {(verified ? "yes" : "no")}");

            if (activate)
            {
                LightConfig main = await lighting.GetConfigAsync(side: false).ConfigureAwait(false);
                if (main.Mode != 0x0A)
                {
                    await lighting.SetConfigAsync(main with { Mode = 0x0A }, side: false).ConfigureAwait(false);
                    await Task.Delay(80).ConfigureAwait(false);
                    LightConfig mainAfter = await lighting.GetConfigAsync(side: false).ConfigureAwait(false);
                    Console.WriteLine($"Main light mode: {main.Mode} -> {mainAfter.Mode} (custom per-key mode = 10), verified: {(mainAfter.Mode == 0x0A ? "yes" : "no")}");
                }
                else
                {
                    Console.WriteLine("Main light mode is already 10 (custom per-key mode).");
                }
            }

            return verified ? 0 : 1;
        }

        throw new CliUsageException($"Unknown perkey action '{args[0]}'.");
    }

    private static void PrintCustomLayer(CustomLightLayerState state, bool showAll)
    {
        int nonZero = state.Colors.Count(c => c != default);
        Console.WriteLine($"Custom light layer {state.Layer}: {state.PageCount} page(s){(state.Complete ? string.Empty : " (incomplete)")}, {nonZero} non-zero of {CustomLightLayerState.KeyCount} keys");
        bool any = false;
        for (int i = 0; i < state.Colors.Length; i++)
        {
            if (!showAll && state.Colors[i] == default)
                continue;
            Console.WriteLine($"  key {i,3}: {FormatColor(state.Colors[i])}");
            any = true;
        }
        if (!any)
            Console.WriteLine("  (all zero)");
    }

    private static void EnsureKnownOptions(Options options, params string[] allowed)
    {
        var set = new HashSet<string>(allowed, StringComparer.OrdinalIgnoreCase);
        foreach (string name in options.Names)
        {
            if (!set.Contains(name))
                throw new CliUsageException($"Unknown option '--{name}'.");
        }
    }

    private static byte ApplyByteOption(Options options, string name, byte current)
    {
        if (options.Names.Contains(name, StringComparer.OrdinalIgnoreCase) && options.Get(name) is { } value)
            return ParseByteValue(value, "--" + name);
        return current;
    }

    private static byte ParseByteValue(string value, string optionName)
    {
        string text = value.Trim();
        bool parsed;
        int result;
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            parsed = int.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out result);
        }
        else
        {
            parsed = int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
        }

        if (!parsed || result < 0 || result > 255)
            throw new CliUsageException($"{optionName} expects a byte (0..255), got '{value}'.");
        return (byte)result;
    }

    private static RgbColor ParseColor(string value, string optionName)
    {
        string text = value.Trim();
        if (text.StartsWith('#'))
            text = text[1..];
        if (text.Length == 6
            && byte.TryParse(text.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r)
            && byte.TryParse(text.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g)
            && byte.TryParse(text.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            return new RgbColor(r, g, b);
        }
        throw new CliUsageException($"{optionName} expects a colour as RRGGBB, got '{value}'.");
    }

    private static int ParseKeyIndex(string? value)
    {
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) && index >= 0 && index < CustomLightLayerState.KeyCount)
            return index;
        throw new CliUsageException($"--index expects a key index 0..{CustomLightLayerState.KeyCount - 1}, got '{value}'.");
    }

    private static int ParseLayer(string? value) => value switch
    {
        "0" => 0,
        "1" => 1,
        _ => throw new CliUsageException("--layer 0|1 is required."),
    };

    private static string FormatLightConfig(LightConfig config) =>
        $"mode={config.Mode} brightness={config.Brightness} speed={config.Speed} " +
        $"fg={FormatColor(config.Foreground)} bg={FormatColor(config.Background)} " +
        $"direction={config.Direction} fullColor={config.FullColor} power={config.Power} timer={config.Timer}";

    private static string FormatColor(RgbColor color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private static async Task<int> KeysAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintKeysUsage();
            return 0;
        }

        string action = args[0].ToLowerInvariant();
        var options = new Options(args.Skip(1));
        return action switch
        {
            "get" => await KeysGetAsync(options).ConfigureAwait(false),
            "set" => await KeysSetAsync(options).ConfigureAwait(false),
            "clear" => await KeysClearAsync(options).ConfigureAwait(false),
            _ => throw new CliUsageException($"Unknown keys action '{args[0]}'."),
        };
    }

    private static async Task<int> KeysGetAsync(Options options)
    {
        EnsureKnownOptions(options, "path", "vid", "pid", "layer", "all");
        bool fnLayer = ParseFnLayer(options);
        HidDeviceInfo? target = FindTarget(options);
        if (target is null)
        {
            PrintTargetNotFound();
            return 1;
        }

        await using var device = new HidDevice(target);
        await using var session = new DeviceSession(device);
        await session.ConnectAsync().ConfigureAwait(false);
        var service = new KeymapService(session);
        KeyLayerState state = await service.GetLayerAsync(fnLayer).ConfigureAwait(false);
        KeyBinding[] bindings = state.GetBindings();
        int bound = bindings.Count(b => !b.IsBlank);
        Console.WriteLine($"{(fnLayer ? "Fn" : "Default")} layer: {state.PageCount} page(s){(state.Complete ? string.Empty : " (incomplete)")}, {bound} bound slot(s) of {KeyLayerState.KeyCount}");
        bool any = false;
        for (int i = 0; i < bindings.Length; i++)
        {
            if (!options.Has("all") && bindings[i].IsBlank)
                continue;
            Console.WriteLine($"  slot {i,3} ({C80KeyLayout.GetName(i),-8}): {DescribeBinding(bindings[i])}");
            any = true;
        }
        if (!any)
            Console.WriteLine("  (no overrides — all slots at firmware defaults)");
        return 0;
    }

    private static async Task<int> KeysSetAsync(Options options)
    {
        EnsureKnownOptions(options, "path", "vid", "pid", "layer", "index", "key", "code1", "hid", "code3", "code4", "no-storing-wait");
        bool fnLayer = ParseFnLayer(options);
        int index = ParseRequiredKeyIndex(options);
        bool hasKey = options.Has("key");
        bool hasRaw = options.Names.Any(n => n is "code1" or "hid" or "code3" or "code4");
        if (hasKey == hasRaw)
            throw new CliUsageException("Pass either --key NAME or raw --code1/--hid/--code3/--code4 (not both, not none).");

        KeyBinding binding;
        if (hasKey)
        {
            string name = options.Get("key") ?? string.Empty;
            if (!C80KeyLayout.TryResolveKey(name, out _, out int usage))
                throw new CliUsageException($"Unknown key name '{name}'. Known names: {string.Join(", ", C80KeyLayout.Keys.Select(k => k.Name))}");
            binding = new KeyBinding { Index = index, Code1 = 0x00, HidCode = (byte)usage, Code3 = 0x00, Code4 = 0x00 };
        }
        else
        {
            binding = new KeyBinding
            {
                Index = index,
                Code1 = ParseByteValue(options.Get("code1") ?? "0", "--code1"),
                HidCode = ParseByteValue(options.Get("hid") ?? "0", "--hid"),
                Code3 = ParseByteValue(options.Get("code3") ?? "0", "--code3"),
                Code4 = ParseByteValue(options.Get("code4") ?? "0", "--code4"),
            };
        }

        HidDeviceInfo? target = FindTarget(options);
        if (target is null)
        {
            PrintTargetNotFound();
            return 1;
        }

        await using var device = new HidDevice(target);
        await using var session = new DeviceSession(device);
        await session.ConnectAsync().ConfigureAwait(false);
        var service = new KeymapService(session);
        KeyLayerState before = await service.GetLayerAsync(fnLayer).ConfigureAwait(false);
        var updated = (byte[])before.Data.Clone();
        int offset = index * 4;
        updated[offset] = binding.Code1;
        updated[offset + 1] = binding.HidCode;
        updated[offset + 2] = binding.Code3;
        updated[offset + 3] = binding.Code4;
        return await WriteLayerAndVerifyAsync(service, fnLayer, before, updated, binding, options).ConfigureAwait(false);
    }

    private static async Task<int> KeysClearAsync(Options options)
    {
        EnsureKnownOptions(options, "path", "vid", "pid", "layer", "index", "no-storing-wait");
        bool fnLayer = ParseFnLayer(options);
        int index = ParseRequiredKeyIndex(options);
        HidDeviceInfo? target = FindTarget(options);
        if (target is null)
        {
            PrintTargetNotFound();
            return 1;
        }

        await using var device = new HidDevice(target);
        await using var session = new DeviceSession(device);
        await session.ConnectAsync().ConfigureAwait(false);
        var service = new KeymapService(session);
        KeyLayerState before = await service.GetLayerAsync(fnLayer).ConfigureAwait(false);
        var updated = (byte[])before.Data.Clone();
        Array.Clear(updated, index * 4, 4);
        var cleared = new KeyBinding { Index = index, Code1 = 0, HidCode = 0, Code3 = 0, Code4 = 0 };
        return await WriteLayerAndVerifyAsync(service, fnLayer, before, updated, cleared, options).ConfigureAwait(false);
    }

    private static async Task<int> WriteLayerAndVerifyAsync(
        KeymapService service, bool fnLayer, KeyLayerState before, byte[] updated, KeyBinding changed, Options options)
    {
        bool waitForStoring = !options.Has("no-storing-wait");
        KeymapWriteResult result = await service.WriteLayerAsync(fnLayer, updated, waitForStoring).ConfigureAwait(false);
        await Task.Delay(100).ConfigureAwait(false);
        KeyLayerState after = await service.GetLayerAsync(fnLayer).ConfigureAwait(false);
        bool verified = after.Data.SequenceEqual(updated);

        Console.WriteLine($"{(fnLayer ? "Fn" : "Default")} layer: wrote {KeyMapPackets.PageCount} page(s) (layer byte 0x{(fnLayer ? 0x02 : 0x00):X2}), device ack: {(result.Acked ? "yes" : "no (fire-and-forget)")}");
        if (result.Storing is { } storing)
            Console.WriteLine($"  storing wait: flag seen: {(storing.FlagSeen ? "yes" : "no")}, timed out: {(storing.TimedOut ? "yes" : "no")}, waited {storing.WaitedMs} ms, probes {storing.Probes}");
        else if (!waitForStoring)
            Console.WriteLine("  storing wait: skipped (--no-storing-wait)");

        KeyBinding[] beforeBindings = before.GetBindings();
        KeyBinding[] afterBindings = after.GetBindings();
        Console.WriteLine($"  slot {changed.Index,3} ({C80KeyLayout.GetName(changed.Index)}): {DescribeBinding(beforeBindings[changed.Index])}  ->  {DescribeBinding(changed)}");
        Console.WriteLine($"  read-back: {after.PageCount} page(s), layer matches written data: {(verified ? "yes" : "no")}");
        if (!verified)
        {
            KeyBinding[] expectedBindings = KeyMapPackets.ParseLayer(updated);
            int shown = 0;
            for (int i = 0; i < afterBindings.Length && shown < 8; i++)
            {
                if (!BindingBytesEqual(afterBindings[i], updated.AsSpan(i * 4, 4)))
                {
                    Console.WriteLine($"    diff slot {i}: expected {DescribeBinding(expectedBindings[i])}, read {DescribeBinding(afterBindings[i])}");
                    shown++;
                }
            }
        }
        return verified ? 0 : 1;
    }

    private static bool BindingBytesEqual(KeyBinding binding, ReadOnlySpan<byte> bytes)
    {
        return binding.Code1 == bytes[0] && binding.HidCode == bytes[1] && binding.Code3 == bytes[2] && binding.Code4 == bytes[3];
    }

    private static string DescribeBinding(KeyBinding binding)
    {
        if (binding.IsBlank)
            return "default (empty slot)";
        if (binding.Code1 == 0x10)
            return $"macro slot {binding.Code3} (hid 0x{binding.HidCode:X2})";
        if (binding.Code1 == 0x01)
            return "Fn";
        if (binding.Code1 == 0 && binding.HidCode is >= 0x04 and <= 0xE7)
        {
            KeyLayoutEntry? named = C80KeyLayout.Keys.FirstOrDefault(e => e.HidUsage == binding.HidCode);
            return named is not null ? $"HID 0x{binding.HidCode:X2} ({named.Name})" : $"HID 0x{binding.HidCode:X2}";
        }
        return $"code1=0x{binding.Code1:X2} hid=0x{binding.HidCode:X2} code3=0x{binding.Code3:X2} code4=0x{binding.Code4:X2}";
    }

    private static bool ParseFnLayer(Options options)
    {
        string value = (options.Get("layer") ?? "default").ToLowerInvariant();
        return value switch
        {
            "default" => false,
            "fn" => true,
            _ => throw new CliUsageException("--layer expects 'default' or 'fn'."),
        };
    }

    private static int ParseRequiredKeyIndex(Options options)
    {
        string? value = options.Get("index");
        if (string.IsNullOrWhiteSpace(value))
            throw new CliUsageException($"--index 0..{KeyLayerState.KeyCount - 1} is required.");
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) && index >= 0 && index < KeyLayerState.KeyCount)
            return index;
        throw new CliUsageException($"--index expects a key index 0..{KeyLayerState.KeyCount - 1}, got '{value}'.");
    }

    private static void PrintKeysUsage()
    {
        Console.WriteLine(
            """
            opencidoo keys - keymap layers (0x18)

            Usage:
              opencidoo keys get [--layer default|fn] [--all] [--path <device-path>]
                  Show bound slots (default: only non-empty overrides; --all shows all 132 slots).

              opencidoo keys set --layer default|fn --index N --key NAME [--no-storing-wait]
              opencidoo keys set --layer default|fn --index N --code1 X --hid Y [--code3 Z] [--code4 W] [--no-storing-wait]
                  Read-modify-write one slot: full 528-byte layer, 10 pages with ACK, storing-flag wait,
                  then read-back verification. --key uses C80 key names (A, Esc, F5, Space, ...).

              opencidoo keys clear --layer default|fn --index N [--no-storing-wait]
                  Reset one slot to the firmware default (four zero bytes).
            """);
    }

    private static async Task<int> SettingsAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintSettingsUsage();
            return 0;
        }

        string action = args[0].ToLowerInvariant();
        var options = new Options(args.Skip(1));
        return action switch
        {
            "get" => await SettingsGetAsync(options).ConfigureAwait(false),
            "set" => await SettingsSetAsync(options).ConfigureAwait(false),
            _ => throw new CliUsageException($"Unknown settings action '{args[0]}'."),
        };
    }

    private static async Task<int> SettingsGetAsync(Options options)
    {
        EnsureKnownOptions(options, "path", "vid", "pid");
        HidDeviceInfo? target = FindTarget(options);
        if (target is null)
        {
            PrintTargetNotFound();
            return 1;
        }

        await using var device = new HidDevice(target);
        await using var session = new DeviceSession(device);
        await session.ConnectAsync().ConfigureAwait(false);
        var settings = new SettingsService(session);

        DeviceStatus status = await session.GetDeviceStatusAsync().ConfigureAwait(false);
        LockFlags flags = SettingsService.LockFlagsFromCapabilities(status.Capabilities);
        PollRateInfo poll = await settings.GetPollRateAsync().ConfigureAwait(false);
        SleepTimerInfo? timer = await settings.GetSleepTimerAsync().ConfigureAwait(false);

        Console.WriteLine("Device settings:");
        Console.WriteLine($"  locks      : {FormatLockFlags(flags)}");
        Console.WriteLine($"  poll rate  : {poll.FrequencyHz} Hz (code {poll.Rate})");
        Console.WriteLine($"  sleep timer: {(timer is null ? "n/a on this transport" : $"{timer.SleepSeconds}s sleep / {timer.StandbySeconds}s standby")}");
        return 0;
    }

    private static async Task<int> SettingsSetAsync(Options options)
    {
        EnsureKnownOptions(options, "path", "vid", "pid", "lock-win", "lock-shift-tab", "lock-alt-f4", "lock-alt-tab",
            "six-key", "super-performance", "poll-rate", "sleep-seconds", "standby-seconds");
        bool changesFlags = options.Names.Any(n => n is "lock-win" or "lock-shift-tab" or "lock-alt-f4" or "lock-alt-tab" or "six-key" or "super-performance");
        bool changePoll = options.Has("poll-rate");
        bool changeSleep = options.Has("sleep-seconds") || options.Has("standby-seconds");
        if (!changesFlags && !changePoll && !changeSleep)
            throw new CliUsageException("Nothing to change. Pass e.g. --lock-win 1, --poll-rate 4, --sleep-seconds 300, --standby-seconds 60.");

        HidDeviceInfo? target = FindTarget(options);
        if (target is null)
        {
            PrintTargetNotFound();
            return 1;
        }

        await using var device = new HidDevice(target);
        await using var session = new DeviceSession(device);
        await session.ConnectAsync().ConfigureAwait(false);
        var settings = new SettingsService(session);
        int exitCode = 0;

        if (changesFlags)
        {
            DeviceStatus status = await session.GetDeviceStatusAsync().ConfigureAwait(false);
            LockFlags before = SettingsService.LockFlagsFromCapabilities(status.Capabilities);
            LockFlags updated = before with
            {
                LockWin = ApplyBoolOption(options, "lock-win", before.LockWin),
                LockShiftTab = ApplyBoolOption(options, "lock-shift-tab", before.LockShiftTab),
                LockAltF4 = ApplyBoolOption(options, "lock-alt-f4", before.LockAltF4),
                LockAltTab = ApplyBoolOption(options, "lock-alt-tab", before.LockAltTab),
                Is6Key = ApplyBoolOption(options, "six-key", before.Is6Key),
                SuperPerformance = ApplyBoolOption(options, "super-performance", before.SuperPerformance),
            };
            await settings.SetLockFlagsAsync(updated).ConfigureAwait(false);
            await Task.Delay(120).ConfigureAwait(false);
            DeviceStatus afterStatus = await session.GetDeviceStatusAsync().ConfigureAwait(false);
            LockFlags readBack = SettingsService.LockFlagsFromCapabilities(afterStatus.Capabilities);
            bool verified = readBack == updated;
            Console.WriteLine("Lock flags updated:");
            Console.WriteLine($"  before : {FormatLockFlags(before)}");
            Console.WriteLine($"  sent   : {FormatLockFlags(updated)}");
            Console.WriteLine($"  read   : {FormatLockFlags(readBack)}");
            Console.WriteLine(verified ? "  verified: handshake flags match written values." : "  warning: handshake flags differ from written values.");
            if (!verified)
                exitCode = 1;
        }

        if (changePoll)
        {
            byte rate = ParseByteValue(options.Get("poll-rate") ?? string.Empty, "--poll-rate");
            if (rate is not (1 or 2 or 4 or 8))
                throw new CliUsageException("--poll-rate expects 1, 2, 4 or 8 (kHz).");
            PollRateInfo before = await settings.GetPollRateAsync().ConfigureAwait(false);
            await settings.SetPollRateAsync(rate).ConfigureAwait(false);
            await Task.Delay(120).ConfigureAwait(false);
            PollRateInfo after = await settings.GetPollRateAsync().ConfigureAwait(false);
            bool verified = after.Rate == rate;
            Console.WriteLine($"Poll rate: before {before.FrequencyHz} Hz (code {before.Rate}) -> sent code {rate} ({rate * 1000} Hz) -> read {after.FrequencyHz} Hz (code {after.Rate}); verified: {(verified ? "yes" : "no")}");
            if (!verified)
                exitCode = 1;
        }

        if (changeSleep)
        {
            int sleep = options.Get("sleep-seconds") is { } s ? ParseIntRange(s, "--sleep-seconds", 0, 65535) : 0;
            int standby = options.Get("standby-seconds") is { } st ? ParseIntRange(st, "--standby-seconds", 0, 65535) : 0;
            await settings.SetSleepTimerAsync(sleep, standby).ConfigureAwait(false);
            await Task.Delay(80).ConfigureAwait(false);
            SleepTimerInfo? readBack = await settings.GetSleepTimerAsync().ConfigureAwait(false);
            if (readBack is null)
            {
                Console.WriteLine($"Sleep timer: sent sleep={sleep}s standby={standby}s; read-back is not available on this transport (USB on the C80) — unverified.");
            }
            else
            {
                bool verified = readBack.SleepSeconds == sleep && readBack.StandbySeconds == standby;
                Console.WriteLine($"Sleep timer: sent sleep={sleep}s standby={standby}s; read back sleep={readBack.SleepSeconds}s standby={readBack.StandbySeconds}s; verified: {(verified ? "yes" : "no")}");
                if (!verified)
                    exitCode = 1;
            }
        }

        return exitCode;
    }

    private static bool ApplyBoolOption(Options options, string name, bool current)
    {
        if (!options.Has(name) || options.Get(name) is not { } value)
            return current;
        return value.Trim().ToLowerInvariant() switch
        {
            "1" or "true" or "on" or "yes" => true,
            "0" or "false" or "off" or "no" => false,
            _ => throw new CliUsageException($"--{name} expects 0 or 1, got '{value}'."),
        };
    }

    private static int ParseIntRange(string value, string optionName, int min, int max)
    {
        if (int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) && result >= min && result <= max)
            return result;
        throw new CliUsageException($"{optionName} expects an integer {min}..{max}, got '{value}'.");
    }

    private static string FormatLockFlags(LockFlags flags) =>
        $"lockWin={B(flags.LockWin)} lockShiftTab={B(flags.LockShiftTab)} lockAltF4={B(flags.LockAltF4)} lockAltTab={B(flags.LockAltTab)} superPerformance={B(flags.SuperPerformance)} is6Key={B(flags.Is6Key)}";

    private static int B(bool value) => value ? 1 : 0;

    private static void PrintSettingsUsage()
    {
        Console.WriteLine(
            """
            opencidoo settings - device settings (locks, poll rate, sleep timer)

            Usage:
              opencidoo settings get [--path <device-path>]
                  Show lock flags (from the handshake), poll rate and sleep timer.

              opencidoo settings set [--lock-win 0|1] [--lock-shift-tab 0|1] [--lock-alt-f4 0|1] [--lock-alt-tab 0|1]
                                 [--six-key 0|1] [--super-performance 0|1] [--poll-rate 1|2|4|8]
                                 [--sleep-seconds N] [--standby-seconds N]
                  Write only the passed settings and verify by reading back (lock flags via a fresh
                  handshake, poll rate via its read command). Sleep timer read-back is not available
                  over USB on the C80.
            """);
    }

    private static async Task<int> MacrosAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintMacrosUsage();
            return 0;
        }

        string action = args[0].ToLowerInvariant();
        var options = new Options(args.Skip(1));
        return action switch
        {
            "get" => await MacrosGetAsync(options).ConfigureAwait(false),
            "set" => await MacrosSetAsync(options).ConfigureAwait(false),
            "bind" => await MacrosBindAsync(options).ConfigureAwait(false),
            "clear" => await MacrosClearAsync(options).ConfigureAwait(false),
            _ => throw new CliUsageException($"Unknown macros action '{args[0]}'."),
        };
    }

    private static async Task<int> MacrosGetAsync(Options options)
    {
        EnsureKnownOptions(options, "path", "vid", "pid", "slot");
        int singleSlot = options.Has("slot") ? ParseMacroSlot(options.Get("slot")) : -1;
        HidDeviceInfo? target = FindTarget(options);
        if (target is null)
        {
            PrintTargetNotFound();
            return 1;
        }

        await using var device = new HidDevice(target);
        await using var session = new DeviceSession(device);
        await session.ConnectAsync().ConfigureAwait(false);
        var service = new MacroService(session);

        List<MacroSlotData> slots = singleSlot >= 0
            ? new List<MacroSlotData> { await service.GetSlotAsync(singleSlot).ConfigureAwait(false) }
            : await service.GetAllSlotsAsync().ConfigureAwait(false);
        Console.WriteLine($"Macros: {slots.Count(s => s.IsAssigned)} assigned");
        foreach (MacroSlotData macro in slots)
            PrintMacroSlot(macro);
        return 0;
    }

    private static async Task<int> MacrosSetAsync(Options options)
    {
        EnsureKnownOptions(options, "path", "vid", "pid", "slot", "steps", "count", "type");
        int slot = ParseMacroSlot(options.Get("slot"));
        string stepsText = options.Get("steps") ?? throw new CliUsageException("--steps \"KEY:down[:delay[:type]],...\" is required.");
        List<MacroStep> steps = ParseMacroSteps(stepsText);
        byte type = options.Get("type") is { } typeValue ? ParseByteValue(typeValue, "--type") : (byte)0;
        if (type > 0x0F)
            throw new CliUsageException("--type expects 0..15.");
        int count = options.Get("count") is { } countValue ? ParseIntRange(countValue, "--count", 0, 65535) : 1;
        byte[] data = MacroPackets.BuildSlotData(slot, type, count, steps);

        HidDeviceInfo? target = FindTarget(options);
        if (target is null)
        {
            PrintTargetNotFound();
            return 1;
        }

        await using var device = new HidDevice(target);
        await using var session = new DeviceSession(device);
        await session.ConnectAsync().ConfigureAwait(false);
        var service = new MacroService(session);

        MacroWriteResult result = await service.WriteSlotAsync(slot, data).ConfigureAwait(false);
        await Task.Delay(120).ConfigureAwait(false);
        MacroSlotData after = await service.GetSlotAsync(slot).ConfigureAwait(false);
        bool verified = after.IsAssigned
            && after.Index == slot
            && after.Type == type
            && after.Count == count
            && after.Steps.Count == steps.Count
            && StepsEqual(after.Steps, steps);

        Console.WriteLine($"Macro slot {slot}: wrote {MacroPackets.PageCount} page(s) ({MacroPackets.SlotSize} bytes), device ack: {(result.Acked ? "yes" : "no (fire-and-forget)")}");
        PrintMacroSlot(after);
        Console.WriteLine($"  read-back matches written macro: {(verified ? "yes" : "no")}");
        return verified ? 0 : 1;
    }

    private static async Task<int> MacrosBindAsync(Options options)
    {
        EnsureKnownOptions(options, "path", "vid", "pid", "slot", "layer", "index", "hid", "no-storing-wait");
        int slot = ParseMacroSlot(options.Get("slot"));
        bool fnLayer = ParseFnLayer(options);
        int keyIndex = ParseRequiredKeyIndex(options);
        HidDeviceInfo? target = FindTarget(options);
        if (target is null)
        {
            PrintTargetNotFound();
            return 1;
        }

        await using var device = new HidDevice(target);
        await using var session = new DeviceSession(device);
        await session.ConnectAsync().ConfigureAwait(false);
        var macroService = new MacroService(session);
        MacroSlotData macro = await macroService.GetSlotAsync(slot).ConfigureAwait(false);
        if (!macro.IsAssigned)
            throw new CidooException($"Macro slot {slot} is empty; write a macro with 'opencidoo macros set --slot {slot} --steps ...' first.");

        byte hidCode;
        if (options.Get("hid") is { } hidValue)
        {
            hidCode = ParseByteValue(hidValue, "--hid");
        }
        else
        {
            hidCode = C80KeyLayout.TryGetByIndex(keyIndex, out KeyLayoutEntry? physical) && physical is not null
                ? (byte)physical.HidUsage
                : (byte)0;
        }

        var keymap = new KeymapService(session);
        KeyLayerState before = await keymap.GetLayerAsync(fnLayer).ConfigureAwait(false);
        var updated = (byte[])before.Data.Clone();
        int offset = keyIndex * 4;
        updated[offset] = 0x10;
        updated[offset + 1] = hidCode;
        updated[offset + 2] = (byte)slot;
        updated[offset + 3] = 0;
        var binding = new KeyBinding { Index = keyIndex, Code1 = 0x10, HidCode = hidCode, Code3 = (byte)slot, Code4 = 0 };
        Console.WriteLine($"Binding macro slot {slot} to {(fnLayer ? "Fn" : "default")} key slot {keyIndex} ({C80KeyLayout.GetName(keyIndex)}): code1=0x10 hid=0x{hidCode:X2} code3={slot}");
        return await WriteLayerAndVerifyAsync(keymap, fnLayer, before, updated, binding, options).ConfigureAwait(false);
    }

    private static async Task<int> MacrosClearAsync(Options options)
    {
        EnsureKnownOptions(options, "path", "vid", "pid", "slot");
        int slot = ParseMacroSlot(options.Get("slot"));
        HidDeviceInfo? target = FindTarget(options);
        if (target is null)
        {
            PrintTargetNotFound();
            return 1;
        }

        await using var device = new HidDevice(target);
        await using var session = new DeviceSession(device);
        await session.ConnectAsync().ConfigureAwait(false);
        var service = new MacroService(session);

        await service.DeleteSlotAsync(slot).ConfigureAwait(false);
        await Task.Delay(40).ConfigureAwait(false);
        MacroWriteResult result = await service.WriteSlotAsync(slot, MacroPackets.BuildEmptySlotData()).ConfigureAwait(false);
        await Task.Delay(120).ConfigureAwait(false);
        MacroSlotData after = await service.GetSlotAsync(slot).ConfigureAwait(false);
        bool verified = !after.IsAssigned;
        Console.WriteLine($"Macro slot {slot}: cleared (delMacroValue + zeroed slot image), device ack: {(result.Acked ? "yes" : "no (fire-and-forget)")}, read-back unassigned: {(verified ? "yes" : "no")}");
        Console.WriteLine("  note: key bindings pointing at this macro are not changed; use 'opencidoo keys clear --layer ... --index N' to unbind.");
        return verified ? 0 : 1;
    }

    private static void PrintMacroSlot(MacroSlotData macro)
    {
        if (!macro.IsAssigned)
        {
            Console.WriteLine($"  slot {macro.Slot}: (unused)");
            return;
        }
        Console.WriteLine($"  slot {macro.Slot}: index={macro.Index} type={macro.Type} steps={macro.Steps.Count} count={macro.Count} stepLen={macro.StepLength} isCopy={macro.IsCopy}");
        for (int i = 0; i < macro.Steps.Count; i++)
        {
            MacroStep step = macro.Steps[i];
            string keyName = step.KeyCode is >= 0x04 and <= 0xE7
                ? C80KeyLayout.Keys.FirstOrDefault(e => e.HidUsage == step.KeyCode)?.Name ?? $"0x{step.KeyCode:X2}"
                : $"0x{step.KeyCode:X2}";
            string state = step.State == 1 ? "down" : step.State == 0 ? "up" : $"state={step.State}";
            Console.WriteLine($"    step {i,2}: key 0x{step.KeyCode:X2} ({keyName}) type={step.Type} {state} delay={step.Delay}");
        }
    }

    private static List<MacroStep> ParseMacroSteps(string text)
    {
        var steps = new List<MacroStep>();
        foreach (string rawToken in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            string token = rawToken.Trim();
            if (token.Length == 0)
                continue;
            string[] parts = token.Split(':');
            if (parts.Length < 2 || parts.Length > 4)
                throw new CliUsageException($"Invalid step '{token}'. Expected KEY:down|up[:delay[:type]].");
            string keyPart = parts[0].Trim();
            byte keyCode;
            if (C80KeyLayout.TryResolveKey(keyPart, out _, out int usage))
                keyCode = (byte)usage;
            else if (keyPart.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                keyCode = ParseByteValue(keyPart, "step key");
            else
                throw new CliUsageException($"Unknown key '{keyPart}' in step '{token}'. Use a C80 key name (e.g. A, F5) or a raw HID usage like 0x04.");

            byte state = parts[1].Trim().ToLowerInvariant() switch
            {
                "down" or "press" or "1" => 1,
                "up" or "release" or "0" => 0,
                _ => throw new CliUsageException($"Invalid state '{parts[1]}' in step '{token}'. Expected 'down' or 'up'."),
            };
            int delay = parts.Length >= 3 && parts[2].Length > 0 ? ParseIntRange(parts[2], "step delay", 0, 65535) : 0;
            byte type = parts.Length >= 4 && parts[3].Length > 0 ? ParseByteValue(parts[3], "step type") : (byte)0;
            if (type > 0x0F)
                throw new CliUsageException($"Invalid type '{parts[3]}' in step '{token}'. Expected 0..15.");
            steps.Add(new MacroStep { KeyCode = keyCode, Type = type, State = state, Delay = delay });
        }
        if (steps.Count == 0)
            throw new CliUsageException("--steps must contain at least one step.");
        if (steps.Count > MacroPackets.MaxSteps)
            throw new CliUsageException($"A macro can hold at most {MacroPackets.MaxSteps} steps.");
        return steps;
    }

    private static bool StepsEqual(IReadOnlyList<MacroStep> actual, IReadOnlyList<MacroStep> expected)
    {
        if (actual.Count != expected.Count)
            return false;
        for (int i = 0; i < actual.Count; i++)
        {
            if (actual[i].KeyCode != expected[i].KeyCode || actual[i].Type != expected[i].Type
                || actual[i].State != expected[i].State || actual[i].Delay != expected[i].Delay)
                return false;
        }
        return true;
    }

    private static int ParseMacroSlot(string? value)
    {
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot) && slot >= 0 && slot < MacroPackets.SlotCount)
            return slot;
        throw new CliUsageException($"--slot expects a macro slot 0..{MacroPackets.SlotCount - 1}, got '{value}'.");
    }

    private static void PrintMacrosUsage()
    {
        Console.WriteLine(
            """
            opencidoo macros - macro slots (0x19)

            Usage:
              opencidoo macros get [--slot N] [--path <device-path>]
                  Show macro slots (steps, delays) or one slot in detail.

              opencidoo macros set --slot N --steps "KEY:down[:delay[:type]],KEY:up[:delay[:type]],..." [--count 1] [--type 0]
                  Build a macro and write its 256-byte slot image (5 pages). KEY is a C80 key name
                  (A, B, F5, Space, ...) or raw HID usage 0xNN; delay is 0..65535 ms stored in the
                  step's delay field; type is 0..15 (default 0).
                  Example: --steps "B:down:30,B:up:0"  (press B, delay 30 ms, release B).

              opencidoo macros bind --slot N --layer default|fn --index KEYSLOT [--hid H] [--no-storing-wait]
                  Bind macro slot N to keymap slot KEYSLOT (writes code1=0x10, hidCode=physical
                  key's HID usage, code3=N): ACK, storing wait, read-back verification.

              opencidoo macros clear --slot N
                  Delete the macro (0x19 sub 0x03) and write a zeroed slot image. Key bindings
                  pointing at this macro are not changed; clear them with 'opencidoo keys clear'.
            """);
    }

    private static async Task<int> MagneticAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintMagneticUsage();
            return 0;
        }

        string group = args[0].ToLowerInvariant();
        string[] rest = args.Skip(1).ToArray();
        return group switch
        {
            "get" => await MagneticGetAsync(new Options(rest)).ConfigureAwait(false),
            "trigger" => await MagneticTriggerAsync(rest).ConfigureAwait(false),
            "deadband" => await MagneticDeadBandAsync(rest).ConfigureAwait(false),
            "axis" => await MagneticAxisAsync(rest).ConfigureAwait(false),
            "socd" => await MagneticSocdAsync(rest).ConfigureAwait(false),
            _ => throw new CliUsageException($"Unknown magnetic group '{args[0]}'."),
        };
    }

    private static async Task<int> MagneticGetAsync(Options options)
    {
        EnsureKnownOptions(options, "path", "vid", "pid");
        HidDeviceInfo? target = FindTarget(options);
        if (target is null)
        {
            PrintTargetNotFound();
            return 1;
        }

        await using var device = new HidDevice(target);
        await using var session = new DeviceSession(device);
        await session.ConnectAsync().ConfigureAwait(false);
        var magnetic = new MagneticService(session);

        DeviceStatus status = await session.GetDeviceStatusAsync().ConfigureAwait(false);
        TriggerConfigData config = await magnetic.GetTriggerConfigAsync(status.Capabilities.IsHighPrecision).ConfigureAwait(false);
        Console.WriteLine($"Trigger config: unit={config.TriggerUnit} mm, minTravel={config.MinTravel} mm, maxTravel={config.MaxTravel} mm (raw unit={config.TriggerUnitRaw}, max={config.MaxTriggerTravelRaw}, min={config.MinTriggerTravelRaw})");

        TriggerReadResult triggers = await magnetic.ReadAllTriggersAsync().ConfigureAwait(false);
        Console.WriteLine($"Triggers: {triggers.Keys.Count} key(s) read, {triggers.FailedCount} failed{(triggers.AbortedEarly ? ", aborted early" : string.Empty)}");
        foreach (var variant in GroupTriggers(triggers.Keys))
            Console.WriteLine($"  {variant.Count,3} x mode={variant.Mode} travel={variant.Travel} interval1={variant.Interval1} interval2={variant.Interval2}");

        List<DeadBandEntry> deadBand = await magnetic.GetDeadBandAsync().ConfigureAwait(false);
        Console.WriteLine($"Dead band: {deadBand.Count} key(s), {deadBand.Count(e => e.Top != 0 || e.Bottom != 0)} non-zero");

        List<AxisSwitch> axis = await magnetic.GetAxisAsync().ConfigureAwait(false);
        Console.WriteLine($"Switch types: {axis.Count} key(s), {FormatSwitchCounts(axis)}");

        (List<SocdConfig> configs, SocdPowerInfo? power) = await magnetic.GetSocdAsync().ConfigureAwait(false);
        Console.WriteLine($"SOCD: {configs.Count} config(s), power={(power is null ? "n/a" : power.Power ? "on" : "off")}");
        foreach (SocdConfig c in configs)
            Console.WriteLine($"  #{c.Index}: state={c.State} model={c.Model} key1=0x{c.KeyCode1:X2} key2=0x{c.KeyCode2:X2}");
        return 0;
    }

    private static async Task<int> MagneticTriggerAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintMagneticUsage();
            return 0;
        }

        string action = args[0].ToLowerInvariant();
        var options = new Options(args.Skip(1));
        switch (action)
        {
            case "get":
            {
                EnsureKnownOptions(options, "path", "vid", "pid", "index", "all");
                bool hasIndex = options.Has("index");
                int index = hasIndex ? ParseKeyIndex(options.Get("index")) : -1;
                HidDeviceInfo? target = FindTarget(options);
                if (target is null) { PrintTargetNotFound(); return 1; }
                await using var device = new HidDevice(target);
                await using var session = new DeviceSession(device);
                await session.ConnectAsync().ConfigureAwait(false);
                var magnetic = new MagneticService(session);
                if (hasIndex)
                {
                    TriggerKeyData key = await magnetic.GetTriggerKeyAsync(index).ConfigureAwait(false);
                    Console.WriteLine($"Trigger key {index} ({C80KeyLayout.GetName(index)}): mode={key.Mode} travel={key.Travel} interval1={key.Interval1} interval2={key.Interval2}");
                    return 0;
                }
                TriggerReadResult result = await magnetic.ReadAllTriggersAsync().ConfigureAwait(false);
                Console.WriteLine($"Triggers: {result.Keys.Count} key(s) read, {result.FailedCount} failed");
                if (options.Has("all"))
                {
                    foreach (TriggerKeyData k in result.Keys.OrderBy(k => k.Index))
                        Console.WriteLine($"  key {k.Index,3} ({C80KeyLayout.GetName(k.Index),-8}): mode={k.Mode} travel={k.Travel} interval1={k.Interval1} interval2={k.Interval2}");
                }
                else
                {
                    foreach (var variant in GroupTriggers(result.Keys))
                        Console.WriteLine($"  {variant.Count,3} x mode={variant.Mode} travel={variant.Travel} interval1={variant.Interval1} interval2={variant.Interval2}");
                }
                return 0;
            }
            case "set":
            {
                EnsureKnownOptions(options, "path", "vid", "pid", "index", "all", "mode", "travel", "interval1", "interval2");
                var indices = new List<int>();
                if (options.Has("all"))
                {
                    if (options.Has("index"))
                        throw new CliUsageException("Use either --all or --index, not both.");
                    for (int i = 0; i < TriggerPackets.KeyCount; i++)
                        indices.Add(i);
                }
                else
                {
                    IReadOnlyList<string?> indexValues = options.GetAll("index");
                    if (indexValues.Count == 0)
                        throw new CliUsageException("Pass --all or at least one --index N.");
                    foreach (string? value in indexValues)
                        indices.Add(ParseKeyIndex(value));
                }
                byte mode = ParseRequiredByte(options, "mode");
                int travel = ParseRequiredInt(options, "travel", 0, 65535);
                int interval1 = ParseRequiredInt(options, "interval1", 0, 65535);
                int interval2 = ParseRequiredInt(options, "interval2", 0, 65535);

                HidDeviceInfo? target = FindTarget(options);
                if (target is null) { PrintTargetNotFound(); return 1; }
                await using var device = new HidDevice(target);
                await using var session = new DeviceSession(device);
                await session.ConnectAsync().ConfigureAwait(false);
                var magnetic = new MagneticService(session);

                var payload = indices.Select(i => new TriggerKeyData
                {
                    Index = i,
                    Row = i / TriggerPackets.Columns,
                    Col = i % TriggerPackets.Columns,
                    Mode = mode,
                    Travel = travel,
                    Interval1 = interval1,
                    Interval2 = interval2,
                }).ToList();
                await magnetic.SetTriggersAsync(payload).ConfigureAwait(false);
                await Task.Delay(120).ConfigureAwait(false);

                bool ok = true;
                foreach (int i in indices)
                {
                    TriggerKeyData actual = await magnetic.GetTriggerKeyAsync(i).ConfigureAwait(false);
                    if (actual.Mode != mode || actual.Travel != travel || actual.Interval1 != interval1 || actual.Interval2 != interval2)
                    {
                        ok = false;
                        Console.WriteLine($"  MISMATCH key {i}: expected mode={mode} travel={travel} interval1={interval1} interval2={interval2}, read mode={actual.Mode} travel={actual.Travel} interval1={actual.Interval1} interval2={actual.Interval2}");
                    }
                }
                Console.WriteLine($"Trigger set: {indices.Count} key(s) -> mode={mode} travel={travel} interval1={interval1} interval2={interval2}; read-back verified: {(ok ? "yes" : "no")}");
                return ok ? 0 : 1;
            }
            case "reset":
            {
                EnsureKnownOptions(options, "path", "vid", "pid");
                HidDeviceInfo? target = FindTarget(options);
                if (target is null) { PrintTargetNotFound(); return 1; }
                await using var device = new HidDevice(target);
                await using var session = new DeviceSession(device);
                await session.ConnectAsync().ConfigureAwait(false);
                var magnetic = new MagneticService(session);
                await magnetic.ResetTriggersAsync().ConfigureAwait(false);
                await Task.Delay(150).ConfigureAwait(false);
                TriggerReadResult result = await magnetic.ReadAllTriggersAsync().ConfigureAwait(false);
                Console.WriteLine($"Triggers reset sent (0x21 [4]=0x18 [5]=0x06); read-back: {result.Keys.Count} key(s)");
                foreach (var variant in GroupTriggers(result.Keys))
                    Console.WriteLine($"  {variant.Count,3} x mode={variant.Mode} travel={variant.Travel} interval1={variant.Interval1} interval2={variant.Interval2}");
                return 0;
            }
            default:
                throw new CliUsageException($"Unknown magnetic trigger action '{args[0]}'.");
        }
    }

    private static async Task<int> MagneticDeadBandAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintMagneticUsage();
            return 0;
        }

        string action = args[0].ToLowerInvariant();
        var options = new Options(args.Skip(1));
        switch (action)
        {
            case "get":
            {
                EnsureKnownOptions(options, "path", "vid", "pid", "nonzero");
                HidDeviceInfo? target = FindTarget(options);
                if (target is null) { PrintTargetNotFound(); return 1; }
                await using var device = new HidDevice(target);
                await using var session = new DeviceSession(device);
                await session.ConnectAsync().ConfigureAwait(false);
                var magnetic = new MagneticService(session);
                List<DeadBandEntry> entries = await magnetic.GetDeadBandAsync().ConfigureAwait(false);
                Console.WriteLine($"Dead band: {entries.Count} key(s), {entries.Count(e => e.Top != 0 || e.Bottom != 0)} non-zero");
                foreach (DeadBandEntry e in entries)
                {
                    if (!options.Has("nonzero") || e.Top != 0 || e.Bottom != 0)
                    {
                        if (options.Has("nonzero"))
                            Console.WriteLine($"  key {e.Index,3} ({C80KeyLayout.GetName(e.Index),-8}): top={e.Top} bottom={e.Bottom}");
                    }
                }
                return 0;
            }
            case "set":
            {
                EnsureKnownOptions(options, "path", "vid", "pid", "index", "top", "bottom");
                int index = ParseKeyIndex(options.Get("index"));
                byte top = ParseRequiredByte(options, "top");
                byte bottom = ParseRequiredByte(options, "bottom");
                HidDeviceInfo? target = FindTarget(options);
                if (target is null) { PrintTargetNotFound(); return 1; }
                await using var device = new HidDevice(target);
                await using var session = new DeviceSession(device);
                await session.ConnectAsync().ConfigureAwait(false);
                var magnetic = new MagneticService(session);
                List<DeadBandEntry> before = await magnetic.GetDeadBandAsync().ConfigureAwait(false);
                byte[] bytes = MagneticService.BuildDeadBandBytes(before);
                bytes[index * 2] = top;
                bytes[index * 2 + 1] = bottom;
                bool acked = await magnetic.SetDeadBandAsync(bytes).ConfigureAwait(false);
                await Task.Delay(120).ConfigureAwait(false);
                List<DeadBandEntry> after = await magnetic.GetDeadBandAsync().ConfigureAwait(false);
                byte[] readBack = MagneticService.BuildDeadBandBytes(after);
                bool verified = readBack.AsSpan().SequenceEqual(bytes);
                DeadBandEntry? entry = after.FirstOrDefault(e => e.Index == index);
                Console.WriteLine($"Dead band: wrote {DeadBandPackets.PageCount} page(s), device ack: {(acked ? "yes" : "no (fire-and-forget)")}");
                Console.WriteLine($"  slot {index,3} ({C80KeyLayout.GetName(index)}): top={entry?.Top} bottom={entry?.Bottom}");
                Console.WriteLine($"  read-back matches written 264-byte image: {(verified ? "yes" : "no")}");
                return verified ? 0 : 1;
            }
            case "reset":
            {
                EnsureKnownOptions(options, "path", "vid", "pid");
                HidDeviceInfo? target = FindTarget(options);
                if (target is null) { PrintTargetNotFound(); return 1; }
                await using var device = new HidDevice(target);
                await using var session = new DeviceSession(device);
                await session.ConnectAsync().ConfigureAwait(false);
                var magnetic = new MagneticService(session);
                byte[] zeros = new byte[DeadBandPackets.BandSize];
                bool acked = await magnetic.SetDeadBandAsync(zeros).ConfigureAwait(false);
                await Task.Delay(120).ConfigureAwait(false);
                List<DeadBandEntry> after = await magnetic.GetDeadBandAsync().ConfigureAwait(false);
                bool verified = MagneticService.BuildDeadBandBytes(after).AsSpan().SequenceEqual(zeros);
                Console.WriteLine($"Dead band reset: wrote {DeadBandPackets.PageCount} zero page(s), device ack: {(acked ? "yes" : "no (fire-and-forget)")}, read-back all zero: {(verified ? "yes" : "no")}");
                return verified ? 0 : 1;
            }
            default:
                throw new CliUsageException($"Unknown magnetic deadband action '{args[0]}'.");
        }
    }

    private static async Task<int> MagneticAxisAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintMagneticUsage();
            return 0;
        }

        string action = args[0].ToLowerInvariant();
        var options = new Options(args.Skip(1));
        switch (action)
        {
            case "get":
            {
                EnsureKnownOptions(options, "path", "vid", "pid");
                HidDeviceInfo? target = FindTarget(options);
                if (target is null) { PrintTargetNotFound(); return 1; }
                await using var device = new HidDevice(target);
                await using var session = new DeviceSession(device);
                await session.ConnectAsync().ConfigureAwait(false);
                var magnetic = new MagneticService(session);
                List<AxisSwitch> entries = await magnetic.GetAxisAsync().ConfigureAwait(false);
                Console.WriteLine($"Switch types: {entries.Count} key(s), {FormatSwitchCounts(entries)}");
                return 0;
            }
            case "set":
            {
                EnsureKnownOptions(options, "path", "vid", "pid", "all", "index", "switch");
                var updates = new List<(int Index, byte Switch)>();
                if (options.Has("all"))
                {
                    if (options.Has("index"))
                        throw new CliUsageException("Use either --all or --index pairs, not both.");
                    byte allSwitch = ParseRequiredByte(options, "switch");
                    for (int i = 0; i < AxisPackets.KeyCount; i++)
                        updates.Add((i, allSwitch));
                }
                else
                {
                    IReadOnlyList<string?> indexValues = options.GetAll("index");
                    IReadOnlyList<string?> switchValues = options.GetAll("switch");
                    if (indexValues.Count == 0 || indexValues.Count != switchValues.Count)
                        throw new CliUsageException("Pass matching --index N --switch V pairs (or --all --switch V).");
                    for (int i = 0; i < indexValues.Count; i++)
                        updates.Add((ParseKeyIndex(indexValues[i]), ParseByteValue(switchValues[i] ?? string.Empty, "--switch")));
                }

                HidDeviceInfo? target = FindTarget(options);
                if (target is null) { PrintTargetNotFound(); return 1; }
                await using var device = new HidDevice(target);
                await using var session = new DeviceSession(device);
                await session.ConnectAsync().ConfigureAwait(false);
                var magnetic = new MagneticService(session);
                List<AxisSwitch> before = await magnetic.GetAxisAsync().ConfigureAwait(false);
                var bytes = new byte[AxisPackets.KeyCount];
                foreach (AxisSwitch entry in before)
                {
                    if (entry.Index >= 0 && entry.Index < bytes.Length)
                        bytes[entry.Index] = entry.Switch;
                }
                foreach ((int index, byte switchValue) in updates)
                    bytes[index] = switchValue;

                bool acked = await magnetic.SetAxisAsync(bytes).ConfigureAwait(false);
                await Task.Delay(120).ConfigureAwait(false);
                List<AxisSwitch> after = await magnetic.GetAxisAsync().ConfigureAwait(false);
                var readBack = new byte[AxisPackets.KeyCount];
                foreach (AxisSwitch entry in after)
                {
                    if (entry.Index >= 0 && entry.Index < readBack.Length)
                        readBack[entry.Index] = entry.Switch;
                }
                bool verified = readBack.AsSpan().SequenceEqual(bytes);
                Console.WriteLine($"Switch types: wrote {AxisPackets.PageCount} page(s), device ack: {(acked ? "yes" : "no (fire-and-forget)")}");
                foreach ((int index, byte switchValue) in updates.Take(16))
                    Console.WriteLine($"  key {index,3} ({C80KeyLayout.GetName(index)}): 0x{switchValue:X2}");
                if (updates.Count > 16)
                    Console.WriteLine($"  ... and {updates.Count - 16} more key(s)");
                Console.WriteLine($"  read-back: {FormatSwitchCounts(after)}, matches written image: {(verified ? "yes" : "no")}");
                return verified ? 0 : 1;
            }
            default:
                throw new CliUsageException($"Unknown magnetic axis action '{args[0]}'.");
        }
    }

    private static async Task<int> MagneticSocdAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintMagneticUsage();
            return 0;
        }

        string action = args[0].ToLowerInvariant();
        switch (action)
        {
            case "get":
            {
                var options = new Options(args.Skip(1));
                EnsureKnownOptions(options, "path", "vid", "pid");
                HidDeviceInfo? target = FindTarget(options);
                if (target is null) { PrintTargetNotFound(); return 1; }
                await using var device = new HidDevice(target);
                await using var session = new DeviceSession(device);
                await session.ConnectAsync().ConfigureAwait(false);
                var magnetic = new MagneticService(session);
                (List<SocdConfig> configs, SocdPowerInfo? power) = await magnetic.GetSocdAsync().ConfigureAwait(false);
                Console.WriteLine($"SOCD: {configs.Count} config(s), power={(power is null ? "n/a" : power.Power ? "on" : "off")}" +
                                  (power is null ? string.Empty : $" (keyCode1=0x{power.KeyCode1:X2}, keyCode2=0x{power.KeyCode2:X2})"));
                foreach (SocdConfig c in configs)
                    Console.WriteLine($"  #{c.Index}: state={c.State} model={c.Model} key1=0x{c.KeyCode1:X2} key2=0x{c.KeyCode2:X2}");
                return 0;
            }
            case "power":
            {
                if (args.Length < 2)
                    throw new CliUsageException("Usage: opencidoo magnetic socd power on|off");
                bool value = args[1].ToLowerInvariant() switch
                {
                    "on" or "1" or "true" => true,
                    "off" or "0" or "false" => false,
                    _ => throw new CliUsageException($"Expected 'on' or 'off', got '{args[1]}'."),
                };
                var options = new Options(args.Skip(2));
                EnsureKnownOptions(options, "path", "vid", "pid");
                HidDeviceInfo? target = FindTarget(options);
                if (target is null) { PrintTargetNotFound(); return 1; }
                await using var device = new HidDevice(target);
                await using var session = new DeviceSession(device);
                await session.ConnectAsync().ConfigureAwait(false);
                var magnetic = new MagneticService(session);
                await magnetic.SetSocdPowerAsync(value).ConfigureAwait(false);
                await Task.Delay(120).ConfigureAwait(false);
                (_, SocdPowerInfo? power) = await magnetic.GetSocdAsync().ConfigureAwait(false);
                bool verified = power is not null && power.Power == value;
                Console.WriteLine($"SOCD power: sent {(value ? "on" : "off")}; read-back {(power is null ? "n/a" : power.Power ? "on" : "off")}; verified: {(verified ? "yes" : "no")}");
                return verified ? 0 : 1;
            }
            case "set-config":
            {
                var options = new Options(args.Skip(1));
                EnsureKnownOptions(options, "path", "vid", "pid", "index", "state", "model", "key1", "key2");
                int index = ParseRequiredInt(options, "index", 0, SocdPackets.Pages * SocdPackets.EntriesPerPage - 1);
                byte state = ParseRequiredByte(options, "state");
                byte model = ParseRequiredByte(options, "model");
                byte key1 = ResolveKeyCode(options.Get("key1") ?? throw new CliUsageException("--key1 is required."), "--key1");
                byte key2 = ResolveKeyCode(options.Get("key2") ?? throw new CliUsageException("--key2 is required."), "--key2");
                HidDeviceInfo? target = FindTarget(options);
                if (target is null) { PrintTargetNotFound(); return 1; }
                await using var device = new HidDevice(target);
                await using var session = new DeviceSession(device);
                await session.ConnectAsync().ConfigureAwait(false);
                var magnetic = new MagneticService(session);
                (List<SocdConfig> before, _) = await magnetic.GetSocdAsync().ConfigureAwait(false);
                var entry = new SocdConfig { Index = index, State = state, Model = model, KeyCode1 = key1, KeyCode2 = key2 };
                before.RemoveAll(c => c.Index == index);
                before.Add(entry);
                before.Sort((a, b) => a.Index.CompareTo(b.Index));
                bool acked = await magnetic.SetSocdDataAsync(before).ConfigureAwait(false);
                await Task.Delay(120).ConfigureAwait(false);
                (List<SocdConfig> after, _) = await magnetic.GetSocdAsync().ConfigureAwait(false);
                SocdConfig? saved = after.FirstOrDefault(c => c.Index == index);
                bool verified = saved is not null && after.Count == before.Count
                    && saved.State == state && saved.Model == model && saved.KeyCode1 == key1 && saved.KeyCode2 == key2
                    && before.All(e => after.Any(a => a.Index == e.Index && a.State == e.State && a.Model == e.Model && a.KeyCode1 == e.KeyCode1 && a.KeyCode2 == e.KeyCode2));
                Console.WriteLine($"SOCD config #{index}: wrote {SocdPackets.Pages} page(s), device ack: {(acked ? "yes" : "no (fire-and-forget)")}");
                Console.WriteLine($"  sent: state={state} model={model} key1=0x{key1:X2} key2=0x{key2:X2}");
                Console.WriteLine($"  read: {(saved is null ? "(missing)" : $"state={saved.State} model={saved.Model} key1=0x{saved.KeyCode1:X2} key2=0x{saved.KeyCode2:X2}")}; matches: {(verified ? "yes" : "no")}");
                return verified ? 0 : 1;
            }
            case "clear-configs":
            {
                var options = new Options(args.Skip(1));
                EnsureKnownOptions(options, "path", "vid", "pid");
                HidDeviceInfo? target = FindTarget(options);
                if (target is null) { PrintTargetNotFound(); return 1; }
                await using var device = new HidDevice(target);
                await using var session = new DeviceSession(device);
                await session.ConnectAsync().ConfigureAwait(false);
                var magnetic = new MagneticService(session);
                bool acked = await magnetic.SetSocdDataAsync(Array.Empty<SocdConfig>()).ConfigureAwait(false);
                await Task.Delay(120).ConfigureAwait(false);
                (List<SocdConfig> after, _) = await magnetic.GetSocdAsync().ConfigureAwait(false);
                bool verified = after.Count == 0;
                Console.WriteLine($"SOCD configs cleared: wrote {SocdPackets.Pages} zero page(s), device ack: {(acked ? "yes" : "no (fire-and-forget)")}, read-back count={after.Count}; verified: {(verified ? "yes" : "no")}");
                return verified ? 0 : 1;
            }
            default:
                throw new CliUsageException($"Unknown magnetic socd action '{args[0]}'.");
        }
    }

    private static List<(int Count, byte Mode, int Travel, int Interval1, int Interval2)> GroupTriggers(IEnumerable<TriggerKeyData> keys)
    {
        return keys
            .GroupBy(k => (k.Mode, k.Travel, k.Interval1, k.Interval2))
            .Select(g => (g.Count(), g.Key.Mode, g.Key.Travel, g.Key.Interval1, g.Key.Interval2))
            .OrderByDescending(x => x.Item1)
            .ToList();
    }

    private static string FormatSwitchCounts(IEnumerable<AxisSwitch> entries)
    {
        var counts = entries.GroupBy(e => e.Switch).OrderByDescending(g => g.Count())
            .Select(g => $"0x{g.Key:X2} x{g.Count()}");
        string text = string.Join(", ", counts);
        return text.Length == 0 ? "(none)" : text;
    }

    private static byte ParseRequiredByte(Options options, string name)
    {
        string? value = options.Get(name);
        if (string.IsNullOrWhiteSpace(value))
            throw new CliUsageException($"--{name} is required.");
        return ParseByteValue(value, "--" + name);
    }

    private static int ParseRequiredInt(Options options, string name, int min, int max)
    {
        string? value = options.Get(name);
        if (string.IsNullOrWhiteSpace(value))
            throw new CliUsageException($"--{name} is required.");
        return ParseIntRange(value, "--" + name, min, max);
    }

    private static byte ResolveKeyCode(string value, string optionName)
    {
        string text = value.Trim();
        if (C80KeyLayout.TryResolveKey(text, out _, out int usage))
            return (byte)usage;
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return ParseByteValue(text, optionName);
        throw new CliUsageException($"{optionName} expects a C80 key name (e.g. A, F5) or a raw HID usage like 0x04, got '{value}'.");
    }

    private static void PrintMagneticUsage()
    {
        Console.WriteLine(
            """
            opencidoo magnetic - magnetic switch settings, dead band, switch types, SOCD

            Usage:
              opencidoo magnetic get
                  Summary: trigger config, trigger variants, dead band, switch types, SOCD.

              opencidoo magnetic trigger get [--index N] [--all]
              opencidoo magnetic trigger set (--all | --index N [--index N ...]) --mode M --travel T --interval1 I --interval2 J
              opencidoo magnetic trigger reset
                  Per-key trigger settings (0x21 [4]=0x18 sub 0x04/0x05/0x06). Values are raw 16-bit
                  units from the trigger config (unit 0.01 mm on the C80: travel 170 = 1.70 mm).
                  set sends one packet for the keys and verifies each key's read-back.

              opencidoo magnetic deadband get [--nonzero]
              opencidoo magnetic deadband set --index N --top T --bottom B
              opencidoo magnetic deadband reset
                  Dead band image (0x26, 264 bytes, 5 pages with ACK), read-back verified.

              opencidoo magnetic axis get
              opencidoo magnetic axis set (--all --switch V | --index N --switch V [--index N --switch V ...])
                  Switch type per key (0x25, 132 bytes, 3 pages with ACK), read-back verified.

              opencidoo magnetic socd get
              opencidoo magnetic socd power on|off
              opencidoo magnetic socd set-config --index N --state S --model M --key1 K1 --key2 K2
              opencidoo magnetic socd clear-configs
                  SOCD data (0x24, 2 pages of 10 entries) and power switch; key1/key2 accept C80 key
                  names or raw HID usages (0xNN).
            """);
    }

    private static void PrintLightUsage()
    {
        Console.WriteLine(
            """
            opencidoo light - lighting configuration

            Usage:
              opencidoo light get [--path <device-path>]
                  Show main/side light configs and effect lists.

              opencidoo light set <main|side> [--mode N] [--brightness N] [--speed N] [--fg RRGGBB]
                             [--bg RRGGBB] [--direction N] [--full-color N] [--power N] [--timer N]
                  Read-modify-write the light config; only the passed fields change.

              opencidoo light perkey get --layer <0|1> [--all]
                  Show custom per-key colours of layer 0 or 1.

              opencidoo light perkey set --layer <0|1> --fill RRGGBB [--activate]
              opencidoo light perkey set --layer <0|1> --index N --color RRGGBB [--index N --color RRGGBB ...] [--activate]
                  Read-modify-write custom per-key colours (132 keys, 8 pages).
                  --activate also switches the main light mode to 10 (custom per-key mode).
            """);
    }

    private static void PrintUsage()
    {
        Console.WriteLine(
            """
            opencidoo - offline CLI for the CIDOO C80 keyboard

            Usage:
              opencidoo probe [--vid 2E3C] [--pid C368] [--all]
                  List HID interfaces of the keyboard (--all lists every HID interface).

              opencidoo info [--path <device-path>] [--vid 2E3C] [--pid C368]
                  Connect and print status, product info and capabilities.

              opencidoo dump [--path <device-path>] [--vid 2E3C] [--pid C368]
                  Print raw TX/RX hex for handshake, product info and serial number.

              opencidoo backup [--out <file.json>] [--no-triggers] [--no-trace] [--path <device-path>]
                  Read the full configuration (read-only) into a JSON backup.
                  Default output: opencidoo-backup-<timestamp>.json in the current directory.
                  --no-triggers skips the 132 per-key trigger reads; --no-trace omits raw packets.

              opencidoo restore --in <file.json> [--no-lighting] [--no-keymap] [--no-macros] [--no-triggers] [--path <device-path>]
                  Write a JSON backup back to the keyboard section by section (lighting, keymap, macros,
                  SOCD, switch types, dead band, triggers, settings) and verify every section by reading it back.
                  The app version of OpenCidoo supports only the CIDOO C80 for now.

              opencidoo light ... (run 'opencidoo light --help')
                  Read or write lighting: main/side effect config and custom per-key colours.

              opencidoo keys ... (run 'opencidoo keys --help')
                  Read or write keymap layers: get / set / clear a slot (with storing-flag wait).

              opencidoo settings ... (run 'opencidoo settings --help')
                  Read or write lock flags, poll rate and sleep timer.

              opencidoo macros ... (run 'opencidoo macros --help')
                  Read or write macro slots: get / set / bind / clear.

              opencidoo magnetic ... (run 'opencidoo magnetic --help')
                  Trigger settings, dead band, switch types and SOCD.
            """);
    }

    private sealed class Options
    {
        private readonly Dictionary<string, string?> _values = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(string Name, string? Value)> _items = new();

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
                _items.Add((name, value));
            }
        }

        public IEnumerable<string> Names => _values.Keys;

        public bool Has(string name) => _values.ContainsKey(name);

        public string? Get(string name) => _values.TryGetValue(name, out string? value) ? value : null;

        public IReadOnlyList<string?> GetAll(string name) =>
            _items.Where(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase))
                  .Select(i => i.Value)
                  .ToList();
    }

    private sealed class CliUsageException : Exception
    {
        public CliUsageException(string message) : base(message) { }
    }
}
