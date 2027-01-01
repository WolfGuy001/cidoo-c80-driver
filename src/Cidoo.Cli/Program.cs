using System.ComponentModel;
using System.Globalization;
using System.Text;
using Cidoo.Core.Backup;
using Cidoo.Core.Commands;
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
        if (command == "light")
            return await LightAsync(args.Skip(1).ToArray()).ConfigureAwait(false);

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
        Console.WriteLine("Per-key colours: 'cidoo light perkey get --layer 0|1' (shown when the main light mode is 10).");
        return 0;
    }

    private static async Task<int> LightSetAsync(string[] args)
    {
        if (args.Length == 0)
            throw new CliUsageException("Usage: cidoo light set <main|side> [--mode N] [--brightness N] [--speed N] [--fg RRGGBB] [--bg RRGGBB] [--direction N] [--full-color N] [--power N] [--timer N]");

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
            throw new CliUsageException("Usage: cidoo light perkey <get|set> --layer <0|1> ...");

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

    private static void PrintLightUsage()
    {
        Console.WriteLine(
            """
            cidoo light - lighting configuration

            Usage:
              cidoo light get [--path <device-path>]
                  Show main/side light configs and effect lists.

              cidoo light set <main|side> [--mode N] [--brightness N] [--speed N] [--fg RRGGBB]
                             [--bg RRGGBB] [--direction N] [--full-color N] [--power N] [--timer N]
                  Read-modify-write the light config; only the passed fields change.

              cidoo light perkey get --layer <0|1> [--all]
                  Show custom per-key colours of layer 0 or 1.

              cidoo light perkey set --layer <0|1> --fill RRGGBB [--activate]
              cidoo light perkey set --layer <0|1> --index N --color RRGGBB [--index N --color RRGGBB ...] [--activate]
                  Read-modify-write custom per-key colours (132 keys, 8 pages).
                  --activate also switches the main light mode to 10 (custom per-key mode).
            """);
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

              cidoo light ... (run 'cidoo light --help')
                  Read or write lighting: main/side effect config and custom per-key colours.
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
