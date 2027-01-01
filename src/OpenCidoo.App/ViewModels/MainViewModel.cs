using System.Collections.ObjectModel;
using OpenCidoo.App.Infrastructure;
using OpenCidoo.App.Services;

namespace OpenCidoo.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    public DeviceService Device { get; } = new();
    public ObservableCollection<PageViewModel> Pages { get; }
    public ObservableCollection<Choice<string>> Languages { get; } = new()
    {
        new Choice<string>("en", "English"),
        new Choice<string>("ru", "Русский"),
        new Choice<string>("zh", "中文"),
    };

    private PageViewModel? _selectedPage;
    public PageViewModel? SelectedPage
    {
        get => _selectedPage;
        set
        {
            PageViewModel? old = _selectedPage;
            if (SetProperty(ref _selectedPage, value))
            {
                if (old is not null)
                    _ = old.OnDeactivatedAsync();
                if (value is not null)
                    _ = value.OnActivatedAsync();
            }
        }
    }

    private Choice<string>? _selectedLanguage;
    public Choice<string>? SelectedLanguage
    {
        get => _selectedLanguage;
        set
        {
            if (SetProperty(ref _selectedLanguage, value) && value is not null && value.Value != Localization.Current.Language)
            {
                Localization.Current.SetLanguage(value.Value);
                LanguageChangeRequested?.Invoke();
            }
        }
    }

    private bool _isDark;
    public bool IsDark
    {
        get => _isDark;
        set
        {
            if (SetProperty(ref _isDark, value))
                ThemeChanged?.Invoke();
        }
    }

    public event Action? ThemeChanged;
    public event Action? LanguageChangeRequested;

    public string ConnectionText => Device.ConnectionText;
    public bool IsConnected => Device.IsConnected;

    public RelayCommand ToggleThemeCommand { get; }
    public AsyncRelayCommand ReconnectCommand { get; }

    public MainViewModel()
    {
        Pages = new ObservableCollection<PageViewModel>
        {
            new DeviceViewModel(Device),
            new LightingViewModel(Device),
            new KeysViewModel(Device),
            new MacrosViewModel(Device),
            new MagneticViewModel(Device),
            new KeyTestViewModel(Device),
            new SettingsViewModel(Device),
            new AboutViewModel(Device),
        };
        _isDark = ThemeManager.IsDark;
        _selectedLanguage = Languages.FirstOrDefault(l => l.Value == Localization.Current.Language) ?? Languages[0];
        ToggleThemeCommand = new RelayCommand(() => IsDark = !IsDark);
        ReconnectCommand = new AsyncRelayCommand(async () =>
        {
            await Device.ConnectAsync();
            if (SelectedPage is not null)
                await SelectedPage.OnActivatedAsync();
        });
        Device.ConnectionChanged += () =>
        {
            OnPropertyChanged(nameof(ConnectionText));
            OnPropertyChanged(nameof(IsConnected));
        };
        Device.Reconnected += () => _ = ReloadCurrentPageAsync();
    }

    public async Task InitializeAsync(string? initialPage)
    {
        await Device.ConnectAsync();
        PageViewModel page = Pages[0];
        if (!string.IsNullOrWhiteSpace(initialPage))
        {
            PageViewModel? match = Pages.FirstOrDefault(p =>
                string.Equals(p.Tag, initialPage, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                page = match;
        }
        SelectedPage = page;
    }

    public async Task ShutdownAsync()
    {
        PageViewModel? page = SelectedPage;
        if (page is not null)
        {
            try
            {
                await page.OnDeactivatedAsync();
            }
            catch
            {
                // Closing the page must not prevent shutdown.
            }
        }
        await Device.DisposeAsync();
    }

    private async Task ReloadCurrentPageAsync()
    {
        PageViewModel? page = SelectedPage;
        if (page is not null)
            await page.OnActivatedAsync();
    }
}
