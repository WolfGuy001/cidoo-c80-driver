using System.Collections.ObjectModel;
using Cidoo.App.Infrastructure;
using Cidoo.App.Services;

namespace Cidoo.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    public DeviceService Device { get; } = new();
    public ObservableCollection<PageViewModel> Pages { get; }

    private PageViewModel? _selectedPage;
    public PageViewModel? SelectedPage
    {
        get => _selectedPage;
        set
        {
            if (SetProperty(ref _selectedPage, value) && value is not null)
                _ = value.OnActivatedAsync();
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
            new SettingsViewModel(Device),
            new AboutViewModel(Device),
        };
        _isDark = ThemeManager.IsDark;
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
    }

    public async Task InitializeAsync(string? initialPage)
    {
        await Device.ConnectAsync();
        PageViewModel page = Pages[0];
        if (!string.IsNullOrWhiteSpace(initialPage))
        {
            PageViewModel? match = Pages.FirstOrDefault(p =>
                string.Equals(p.GetType().Name.Replace("ViewModel", string.Empty), initialPage, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                page = match;
        }
        SelectedPage = page;
    }
}
