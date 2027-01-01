using System.Windows;
using Microsoft.Win32;

namespace OpenCidoo.App.Infrastructure;

/// <summary>Swaps the theme resource dictionary (index 0 of the merged dictionaries) at runtime.</summary>
public static class ThemeManager
{
    public static bool IsDark { get; private set; }

    public static event Action? ThemeChanged;

    public static bool SystemPrefersDark()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch
        {
            return false;
        }
    }

    public static void Apply(bool dark)
    {
        IsDark = dark;
        var dictionary = new ResourceDictionary
        {
            Source = new Uri(
                dark
                    ? "pack://application:,,,/OpenCidoo;component/Themes/Dark.xaml"
                    : "pack://application:,,,/OpenCidoo;component/Themes/Light.xaml",
                UriKind.Absolute),
        };
        var merged = Application.Current.Resources.MergedDictionaries;
        if (merged.Count > 0)
            merged[0] = dictionary;
        else
            merged.Add(dictionary);
        ThemeChanged?.Invoke();
    }
}
