using System.Windows.Media;
using OpenCidoo.App.Infrastructure;
using OpenCidoo.Core.Model;
using OpenCidoo.Core.Protocol;

namespace OpenCidoo.App.ViewModels;

public sealed record Choice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

public sealed record KeyChoice(string Name, int Code);

/// <summary>One key on the visual keyboard canvas (shared by the Lighting, Keys and Key test pages).</summary>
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
            return Localization.T("binding.default");
        if (binding.Code1 == 0x10)
            return Localization.F("binding.macro", binding.Code3, binding.HidCode);
        if (binding.Code1 == 0x01)
            return Localization.T("binding.fn");
        if (binding.Code1 == 0 && binding.HidCode is >= 0x04 and <= 0xE7)
            return Localization.F("binding.hid", binding.HidCode, KeyLabelForUsage(binding.HidCode));
        return Localization.F("binding.raw", binding.Code1, binding.HidCode, binding.Code3, binding.Code4);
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
