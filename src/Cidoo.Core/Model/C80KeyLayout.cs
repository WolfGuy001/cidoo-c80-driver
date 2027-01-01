namespace Cidoo.Core.Model;

/// <summary>One physical key of the C80: slot index, display name, standard HID keyboard usage.</summary>
public sealed record KeyLayoutEntry(int Index, string Name, int HidUsage)
{
    public int Row => Index / C80KeyLayout.Columns;
    public int Col => Index % C80KeyLayout.Columns;
}

/// <summary>
/// Physical key layout of the CIDOO C80 (US, 75% with knob and Fn key, 82 physical keys).
/// The slot indices follow the device's 6-row x 22-column matrix (index = row * 22 + col);
/// only 132 slots exist in the keymap/custom-light matrix, 82 of them are populated.
/// </summary>
public static class C80KeyLayout
{
    public const int KeyCount = 132;
    public const int Columns = 22;
    public const int FnIndex = 121;
    public const int KnobIndex = 15;

    private static readonly KeyLayoutEntry[] Entries =
    {
        new(0, "Esc", 0x29),
        new(2, "F1", 0x3A),
        new(3, "F2", 0x3B),
        new(4, "F3", 0x3C),
        new(5, "F4", 0x3D),
        new(6, "F5", 0x3E),
        new(7, "F6", 0x3F),
        new(8, "F7", 0x40),
        new(9, "F8", 0x41),
        new(10, "F9", 0x42),
        new(11, "F10", 0x43),
        new(12, "F11", 0x44),
        new(13, "F12", 0x45),
        new(14, "Del", 0x4C),
        new(22, "`~", 0x35),
        new(23, "1!", 0x1E),
        new(24, "2@", 0x1F),
        new(25, "3#", 0x20),
        new(26, "4$", 0x21),
        new(27, "5%", 0x22),
        new(28, "6^", 0x23),
        new(29, "7&", 0x24),
        new(30, "8*", 0x25),
        new(31, "9(", 0x26),
        new(32, "0)", 0x27),
        new(33, "-_", 0x2D),
        new(34, "=+", 0x2E),
        new(36, "Back", 0x2A),
        new(37, "Home", 0x4A),
        new(44, "Tab", 0x2B),
        new(45, "Q", 0x14),
        new(46, "W", 0x1A),
        new(47, "E", 0x08),
        new(48, "R", 0x15),
        new(49, "T", 0x17),
        new(50, "Y", 0x1C),
        new(51, "U", 0x18),
        new(52, "I", 0x0C),
        new(53, "O", 0x12),
        new(54, "P", 0x13),
        new(55, "[{", 0x2F),
        new(56, "]}", 0x30),
        new(58, "\\|", 0x31),
        new(59, "End", 0x4D),
        new(66, "Caps", 0x39),
        new(68, "A", 0x04),
        new(69, "S", 0x16),
        new(70, "D", 0x07),
        new(71, "F", 0x09),
        new(72, "G", 0x0A),
        new(73, "H", 0x0B),
        new(74, "J", 0x0D),
        new(75, "K", 0x0E),
        new(76, "L", 0x0F),
        new(77, ";:", 0x33),
        new(78, "\"'", 0x34),
        new(80, "Enter", 0x28),
        new(81, "PgUp", 0x4B),
        new(88, "L-Shift", 0xE1),
        new(90, "Z", 0x1D),
        new(91, "X", 0x1B),
        new(92, "C", 0x06),
        new(93, "V", 0x19),
        new(94, "B", 0x05),
        new(95, "N", 0x11),
        new(96, "M", 0x10),
        new(97, ",<", 0x36),
        new(98, ".>", 0x37),
        new(99, "/?", 0x38),
        new(101, "R-Shift", 0xE5),
        new(102, "Up", 0x52),
        new(103, "PgDn", 0x4E),
        new(110, "L-Ctrl", 0xE0),
        new(111, "L-Win", 0xE3),
        new(112, "L-Alt", 0xE2),
        new(116, "Space", 0x2C),
        new(120, "R-Alt", 0xE6),
        new(123, "Left", 0x50),
        new(124, "Down", 0x51),
        new(125, "Right", 0x4F),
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

    public static IReadOnlyList<KeyLayoutEntry> Keys => Entries;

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
        if (index == FnIndex) return "Fn";
        if (index == KnobIndex) return "Knob";
        return ByIndex.TryGetValue(index, out KeyLayoutEntry? entry) ? entry.Name : "#" + index;
    }

    /// <summary>Resolves a physical key name to its slot index and the standard HID usage it emits.</summary>
    public static bool TryResolveKey(string name, out int index, out int hidUsage)
    {
        index = -1;
        hidUsage = 0;
        if (!TryGetByName(name, out KeyLayoutEntry? entry) || entry is null)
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
