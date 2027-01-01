namespace OpenCidoo.Core.Model;

/// <summary>
/// One physical key of the C80: slot index, display name, standard HID keyboard usage
/// (-1 for Fn, 0 for the rotary knob) and its rectangle in the 75% layout diagram
/// (coordinates in the same units as the vendor layout: x 15..623, y 15..250).
/// </summary>
public sealed record KeyLayoutEntry(int Index, string Name, int HidUsage, double X, double Y, double Width, double Height)
{
    public int Row => Index / C80KeyLayout.Columns;
    public int Col => Index % C80KeyLayout.Columns;
    public bool IsBindableStandardKey => HidUsage is >= 0x04 and <= 0xE7;
}

/// <summary>
/// Physical key layout of the CIDOO C80 (US, 75% with knob and Fn key, 82 physical keys).
/// Slot indices follow the device's 6-row x 22-column matrix (index = row * 22 + col);
/// only 132 slots exist in the keymap/custom-light matrix, 82 of them are populated.
/// </summary>
public static class C80KeyLayout
{
    public const int KeyCount = 132;
    public const int Columns = 22;
    public const int FnIndex = 121;
    public const int KnobIndex = 15;
    public const double CanvasWidth = 640;
    public const double CanvasHeight = 264;

    private static readonly KeyLayoutEntry[] Entries =
    {
        new(0, "Esc", 0x29, 15, 15, 35, 35),
        new(2, "F1", 0x3A, 62.5, 15, 35, 35),
        new(3, "F2", 0x3B, 100.5, 15, 35, 35),
        new(4, "F3", 0x3C, 138.5, 15, 35, 35),
        new(5, "F4", 0x3D, 176.5, 15, 35, 35),
        new(6, "F5", 0x3E, 224, 15, 35, 35),
        new(7, "F6", 0x3F, 262, 15, 35, 35),
        new(8, "F7", 0x40, 300, 15, 35, 35),
        new(9, "F8", 0x41, 338, 15, 35, 35),
        new(10, "F9", 0x42, 385.5, 15, 35, 35),
        new(11, "F10", 0x43, 423.5, 15, 35, 35),
        new(12, "F11", 0x44, 461.5, 15, 35, 35),
        new(13, "F12", 0x45, 499.5, 15, 35, 35),
        new(14, "Del", 0x4C, 547, 15, 35, 35),
        new(15, "Knob", 0x00, 588, 16, 28, 28),
        new(22, "`~", 0x35, 15, 62.5, 35, 35),
        new(23, "1!", 0x1E, 53, 62.5, 35, 35),
        new(24, "2@", 0x1F, 91, 62.5, 35, 35),
        new(25, "3#", 0x20, 129, 62.5, 35, 35),
        new(26, "4$", 0x21, 167, 62.5, 35, 35),
        new(27, "5%", 0x22, 205, 62.5, 35, 35),
        new(28, "6^", 0x23, 243, 62.5, 35, 35),
        new(29, "7&", 0x24, 281, 62.5, 35, 35),
        new(30, "8*", 0x25, 319, 62.5, 35, 35),
        new(31, "9(", 0x26, 357, 62.5, 35, 35),
        new(32, "0)", 0x27, 395, 62.5, 35, 35),
        new(33, "-_", 0x2D, 433, 62.5, 35, 35),
        new(34, "=+", 0x2E, 471, 62.5, 35, 35),
        new(36, "Back", 0x2A, 509, 62.5, 73, 35),
        new(37, "Home", 0x4A, 585, 62.5, 35, 35),
        new(44, "Tab", 0x2B, 15, 100.5, 54, 35),
        new(45, "Q", 0x14, 72, 100.5, 35, 35),
        new(46, "W", 0x1A, 110, 100.5, 35, 35),
        new(47, "E", 0x08, 148, 100.5, 35, 35),
        new(48, "R", 0x15, 186, 100.5, 35, 35),
        new(49, "T", 0x17, 224, 100.5, 35, 35),
        new(50, "Y", 0x1C, 262, 100.5, 35, 35),
        new(51, "U", 0x18, 300, 100.5, 35, 35),
        new(52, "I", 0x0C, 338, 100.5, 35, 35),
        new(53, "O", 0x12, 376, 100.5, 35, 35),
        new(54, "P", 0x13, 414, 100.5, 35, 35),
        new(55, "[{", 0x2F, 452, 100.5, 35, 35),
        new(56, "]}", 0x30, 490, 100.5, 35, 35),
        new(58, "\\|", 0x31, 528, 100.5, 54, 35),
        new(59, "End", 0x4D, 585, 100.5, 35, 35),
        new(66, "Caps", 0x39, 15, 138.5, 63, 35),
        new(68, "A", 0x04, 81, 138.5, 35, 35),
        new(69, "S", 0x16, 119, 138.5, 35, 35),
        new(70, "D", 0x07, 157, 138.5, 35, 35),
        new(71, "F", 0x09, 195, 138.5, 35, 35),
        new(72, "G", 0x0A, 233, 138.5, 35, 35),
        new(73, "H", 0x0B, 271, 138.5, 35, 35),
        new(74, "J", 0x0D, 309, 138.5, 35, 35),
        new(75, "K", 0x0E, 347, 138.5, 35, 35),
        new(76, "L", 0x0F, 385, 138.5, 35, 35),
        new(77, ";:", 0x33, 423, 138.5, 35, 35),
        new(78, "\"'", 0x34, 461, 138.5, 35, 35),
        new(80, "Enter", 0x28, 499, 138.5, 83, 35),
        new(81, "PgUp", 0x4B, 585, 138.5, 35, 35),
        new(88, "L-Shift", 0xE1, 15, 176.5, 83, 35),
        new(90, "Z", 0x1D, 101, 176.5, 35, 35),
        new(91, "X", 0x1B, 139, 176.5, 35, 35),
        new(92, "C", 0x06, 177, 176.5, 35, 35),
        new(93, "V", 0x19, 215, 176.5, 35, 35),
        new(94, "B", 0x05, 253, 176.5, 35, 35),
        new(95, "N", 0x11, 291, 176.5, 35, 35),
        new(96, "M", 0x10, 329, 176.5, 35, 35),
        new(97, ",<", 0x36, 367, 176.5, 35, 35),
        new(98, ".>", 0x37, 405, 176.5, 35, 35),
        new(99, "/?", 0x38, 443, 176.5, 35, 35),
        new(101, "R-Shift", 0xE5, 481, 176.5, 63, 35),
        new(102, "Up", 0x52, 547, 176.5, 35, 35),
        new(103, "PgDn", 0x4E, 585, 176.5, 35, 35),
        new(110, "L-Ctrl", 0xE0, 15, 214.5, 47, 35),
        new(111, "L-Win", 0xE3, 65, 214.5, 47, 35),
        new(112, "L-Alt", 0xE2, 115, 214.5, 47, 35),
        new(116, "Space", 0x2C, 165, 214.5, 224, 35),
        new(120, "R-Alt", 0xE6, 392, 214.5, 47, 35),
        new(121, "Fn", -1, 442, 214.5, 47, 35),
        new(123, "Left", 0x50, 509, 214.5, 35, 35),
        new(124, "Down", 0x51, 547, 214.5, 35, 35),
        new(125, "Right", 0x4F, 585, 214.5, 35, 35),
    };

    private static readonly Dictionary<string, KeyLayoutEntry> ByName = BuildByName();
    private static readonly Dictionary<int, KeyLayoutEntry> ByIndex = Entries.ToDictionary(e => e.Index);

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Backspace"] = "Back",
        ["CapsLock"] = "Caps",
        ["Ctrl"] = "L-Ctrl",
        ["Control"] = "L-Ctrl",
        ["Win"] = "L-Win",
        ["Meta"] = "L-Win",
        ["Alt"] = "L-Alt",
        ["Shift"] = "L-Shift",
        ["AltGr"] = "R-Alt",
        ["`"] = "`~",
        ["-"] = "-_",
        ["="] = "=+",
        ["["] = "[{",
        ["]"] = "]}",
        ["\\"] = "\\|",
        [";"] = ";:",
        ["'"] = "\"'",
        [","] = ",<",
        ["."] = ".>",
        ["/"] = "/?",
    };

    /// <summary>All 82 physical keys (including Fn and the rotary knob), ordered by slot index.</summary>
    public static IReadOnlyList<KeyLayoutEntry> Keys => Entries;

    /// <summary>Keys that can be emitted as a standard HID keyboard usage (80 keys).</summary>
    public static IReadOnlyList<KeyLayoutEntry> BindableKeys { get; } = Entries.Where(e => e.IsBindableStandardKey).ToList();

    public static bool TryGetByName(string name, out KeyLayoutEntry? entry)
    {
        entry = null;
        if (string.IsNullOrWhiteSpace(name))
            return false;
        string key = name.Trim();
        if (Aliases.TryGetValue(key, out string? mapped))
            key = mapped;
        return ByName.TryGetValue(key, out entry);
    }

    public static bool TryGetByIndex(int index, out KeyLayoutEntry? entry)
    {
        return ByIndex.TryGetValue(index, out entry);
    }

    public static string GetName(int index)
    {
        return ByIndex.TryGetValue(index, out KeyLayoutEntry? entry) ? entry.Name : "#" + index;
    }

    /// <summary>Resolves a physical key name to its slot index and the standard HID usage it emits.</summary>
    public static bool TryResolveKey(string name, out int index, out int hidUsage)
    {
        index = -1;
        hidUsage = 0;
        if (!TryGetByName(name, out KeyLayoutEntry? entry) || entry is null || !entry.IsBindableStandardKey)
            return false;
        index = entry.Index;
        hidUsage = entry.HidUsage;
        return true;
    }

    private static Dictionary<string, KeyLayoutEntry> BuildByName()
    {
        var map = new Dictionary<string, KeyLayoutEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyLayoutEntry entry in Entries)
            map[entry.Name] = entry;
        return map;
    }
}
