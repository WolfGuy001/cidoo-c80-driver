using System.Windows;
using OpenCidoo.App.Infrastructure;
using Localization = OpenCidoo.App.Infrastructure.Localization;

namespace OpenCidoo.App;

public partial class App : Application
{
    public static string? InitialPage { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        // opencidoo.exe [page] [dark|light] [en|ru|zh]
        // Optional startup page and theme/language overrides (handy for shortcuts and screenshots).
        Localization.Current.LoadSavedLanguage();
        bool dark = ThemeManager.SystemPrefersDark();
        string? page = null;

        foreach (string arg in e.Args)
        {
            switch (arg.ToLowerInvariant())
            {
                case "dark":
                    dark = true;
                    break;
                case "light":
                    dark = false;
                    break;
                case "en":
                case "ru":
                case "zh":
                    Localization.Current.SetLanguage(arg.ToLowerInvariant(), persist: false);
                    break;
                default:
                    page ??= arg;
                    break;
            }
        }

        InitialPage = page;
        ThemeManager.Apply(dark);
        base.OnStartup(e);

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }
}
