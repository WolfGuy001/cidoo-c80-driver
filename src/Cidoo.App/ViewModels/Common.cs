using System.Windows.Media;
using Cidoo.App.Infrastructure;
using Cidoo.Core.Model;
using Cidoo.Core.Protocol;

namespace Cidoo.App.ViewModels;

public sealed record Choice<T>(T Value, string Label);

public sealed record KeyChoice(string Name, int Code);

/// <summary>One key on the visual keyboard canvas (shared by the Lighting and Keys pages).</summary>
public sealed class KeyCanvasItem : ObservableObject
{
    public KeyCanvasItem(KeyLayoutEntry entry)
    {
        Entry = entry;
    }

    public KeyLayoutEntry Entry { get; }
    public int Index => Entry.Index;
    public string Name => Entry.Name;
    public double X => Entry.X;
    public double Y => Entry.Y;
    public double Width => Entry.Width;
    public double Height => Entry.Height;

    private Brush _background = Brushes.Transparent;
    public Brush Background
    {
        get => _background;
        set => SetProperty(ref _background, value);
    }

    private Brush _foreground = Brushes.White;
    public Brush Foreground
    {
        get => _foreground;
        set => SetProperty(ref _foreground, value);
    }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    private bool _isOverridden;
    public bool IsOverridden
    {
        get => _isOverridden;
        set => SetProperty(ref _isOverridden, value);
    }

    private string _badge = string.Empty;
    public string Badge
    {
        get => _badge;
        set => SetProperty(ref _badge, value);
    }
}

public static class UiFormat
{
    public static string Hex(RgbColor color) => $"{color.R:X2}{color.G:X2}{color.B:X2}";

    public static bool TryParseColor(string? text, out RgbColor color)
    {
        color = default;
        string value = (text ?? string.Empty).Trim();
        if (value.StartsWith('#'))
            value = value[1..];
        if (value.Length != 6)
            return false;
        if (!byte.TryParse(value.AsSpan(0, 2), System.Globalization.NumberStyles.HexNumber, null, out byte r)
            || !byte.TryParse(value.AsSpan(2, 2), System.Globalization.NumberStyles.HexNumber, null, out byte g)
            || !byte.TryParse(value.AsSpan(4, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b))
            return false;
        color = new RgbColor(r, g, b);
        return true;
    }

    public static string KeyLabelForUsage(int usage)
    {
        KeyLayoutEntry? entry = C80KeyLayout.BindableKeys.FirstOrDefault(k => k.HidUsage == usage);
        return entry is not null ? entry.Name : $"0x{usage:X2}";
    }

    public static string DescribeBinding(KeyBinding binding)
    {
        if (binding.IsBlank)
            return "default (firmware default)";
        if (binding.Code1 == 0x10)
            return $"macro slot {binding.Code3} (hid 0x{binding.HidCode:X2})";
        if (binding.Code1 == 0x01)
            return "Fn";
        if (binding.Code1 == 0 && binding.HidCode is >= 0x04 and <= 0xE7)
        {
            string label = KeyLabelForUsage(binding.HidCode);
            return $"HID 0x{binding.HidCode:X2} ({label})";
        }
        return $"code1=0x{binding.Code1:X2} hid=0x{binding.HidCode:X2} code3=0x{binding.Code3:X2} code4=0x{binding.Code4:X2}";
    }

    public static string ShortBadge(KeyBinding binding)
    {
        if (binding.IsBlank)
            return string.Empty;
        if (binding.Code1 == 0x10)
            return $"M{binding.Code3}";
        if (binding.Code1 == 0x01)
            return "Fn";
        if (binding.Code1 == 0 && binding.HidCode is >= 0x04 and <= 0xE7)
            return KeyLabelForUsage(binding.HidCode);
        return $"#{binding.Code1:X2}";
    }
}
