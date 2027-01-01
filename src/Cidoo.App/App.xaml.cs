using System.Windows;
using Cidoo.App.Infrastructure;

namespace Cidoo.App;

public partial class App : Application
{
    public static string? InitialPage { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        // cidoo.exe [page] [dark|light] — optional page and theme override (handy for shortcuts/tests).
        bool dark = ThemeManager.SystemPrefersDark();
        foreach (string arg in e.Args)
        {
            if (string.Equals(arg, "dark", StringComparison.OrdinalIgnoreCase))
                dark = true;
            else if (string.Equals(arg, "light", StringComparison.OrdinalIgnoreCase))
                dark = false;
        }
        InitialPage = e.Args.FirstOrDefault(a => !string.Equals(a, "dark", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(a, "light", StringComparison.OrdinalIgnoreCase));
        ThemeManager.Apply(dark);
        base.OnStartup(e);

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }
}
