using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Cidoo.App.Infrastructure;
using Cidoo.App.ViewModels;

namespace Cidoo.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        StateChanged += (_, _) => UpdateMaximizeGlyph();
        Loaded += async (_, _) => await InitializeAsync();
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private async Task InitializeAsync()
    {
        if (ViewModel is null)
            return;
        ViewModel.ThemeChanged += OnThemeChanged;
        await ViewModel.InitializeAsync(App.InitialPage);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowBackdrop.Apply(this, ThemeManager.IsDark);
        UpdateRootBackground();
    }

    private void OnThemeChanged()
    {
        bool dark = ViewModel?.IsDark ?? false;
        ThemeManager.Apply(dark);
        WindowBackdrop.SetDark(this, dark);
        UpdateRootBackground();
    }

    private void UpdateRootBackground()
    {
        RootGrid.Background = WindowBackdrop.MicaApplied
            ? Brushes.Transparent
            : (Brush)FindResource("WindowBgFallbackBrush");
    }

    private void UpdateMaximizeGlyph()
    {
        if (MaximizeGlyph is not null)
            MaximizeGlyph.Text = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        _ = ViewModel?.Device.DisconnectAsync();
        base.OnClosed(e);
    }
}
