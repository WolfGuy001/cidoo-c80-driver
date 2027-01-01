using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using OpenCidoo.App.Infrastructure;
using OpenCidoo.App.ViewModels;
using Localization = OpenCidoo.App.Infrastructure.Localization;

namespace OpenCidoo.App;

public partial class MainWindow : Window
{
    private bool _shutdownStarted;
    private bool _shutdownCompleted;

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
        ViewModel.LanguageChangeRequested += OnLanguageChangeRequested;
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

    private void OnLanguageChangeRequested()
    {
        _ = Dispatcher.BeginInvoke(new Action(async () => await RebuildForLanguageAsync()));
    }

    /// <summary>Rebuilds the whole view model so every page label and status is re-read in the new language.</summary>
    private async Task RebuildForLanguageAsync()
    {
        MainViewModel? old = ViewModel;
        string pageTag = old?.SelectedPage?.Tag ?? "device";

        var fresh = new MainViewModel();
        fresh.ThemeChanged += OnThemeChanged;
        fresh.LanguageChangeRequested += OnLanguageChangeRequested;
        DataContext = fresh;

        if (old is not null)
        {
            old.ThemeChanged -= OnThemeChanged;
            old.LanguageChangeRequested -= OnLanguageChangeRequested;
            await old.ShutdownAsync();
        }
        await fresh.InitializeAsync(pageTag);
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

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        MainViewModel? vm = ViewModel;
        if (vm is not null && !_shutdownCompleted)
        {
            // Let the current page finish its cleanup (e.g. leave trigger-test mode) and close the
            // HID session before the window goes away. Close() is deferred to the dispatcher so it
            // does not re-enter the closing event.
            e.Cancel = true;
            if (!_shutdownStarted)
            {
                _shutdownStarted = true;
                _ = Dispatcher.BeginInvoke(new Action(async () => await ShutdownAndCloseAsync(vm)));
            }
            return;
        }
        base.OnClosing(e);
    }

    private async Task ShutdownAndCloseAsync(MainViewModel vm)
    {
        try
        {
            await vm.ShutdownAsync();
        }
        catch
        {
            // Never block closing the window.
        }
        _shutdownCompleted = true;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        MainViewModel? vm = ViewModel;
        if (vm is not null)
        {
            vm.ThemeChanged -= OnThemeChanged;
            vm.LanguageChangeRequested -= OnLanguageChangeRequested;
        }
        base.OnClosed(e);
    }
}
