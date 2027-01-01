using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using OpenCidoo.App.Infrastructure;
using OpenCidoo.App.Services;
using OpenCidoo.Core.Commands;
using OpenCidoo.Core.Model;
using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;
using Localization = OpenCidoo.App.Infrastructure.Localization;

namespace OpenCidoo.App.ViewModels;

public sealed class LightingViewModel : PageViewModel
{
    private readonly RgbColor[][] _layers = { new RgbColor[CustomLightLayerState.KeyCount], new RgbColor[CustomLightLayerState.KeyCount] };
    private readonly LightConfig?[] _configs = new LightConfig?[2];
    private readonly LightModes?[] _modes = new LightModes?[2];
    private bool _suppressFieldUpdates;
    private KeyCanvasItem? _selectedKey;

    public LightingViewModel(DeviceService device) : base(device)
    {
        Channels = new ObservableCollection<Choice<bool>>
        {
            new(false, Localization.T("channel.main")),
            new(true, Localization.T("channel.side")),
        };
        Layers = new ObservableCollection<Choice<int>>
        {
            new(0, Localization.T("layer.0")),
            new(1, Localization.T("layer.1")),
        };
        Palette = new ObservableCollection<string>
        {
            "#FF3B30", "#FF9500", "#FFCC00", "#34C759", "#00C7BE",
            "#32ADE6", "#007AFF", "#5856D6", "#AF52DE", "#FF2D55",
            "#FFFFFF", "#5A5A5A", "#000000",
        };
        foreach (KeyLayoutEntry entry in C80KeyLayout.Keys)
            Keys.Add(new KeyCanvasItem(entry));

        _selectedChannel = Channels[0];
        _selectedLayer = Layers[0];
        _selectedKeyText = Localization.T("lighting.selected_none");

        ApplyConfigCommand = new AsyncRelayCommand(() => RunAsync(ApplyConfigAsync));
        WriteLayerCommand = new AsyncRelayCommand(() => RunAsync(WriteLayerAsync));
        SelectKeyCommand = new RelayCommand(parameter =>
        {
            if (parameter is KeyCanvasItem key)
                SelectKey(key);
        });
        SelectPaletteCommand = new RelayCommand(parameter =>
        {
            if (parameter is string hex)
                ApplyColor(hex);
        });
        ApplyColorCommand = new RelayCommand(() => ApplyColor(ColorHexInput));
        FillAllCommand = new RelayCommand(FillAll);
        ClearColorsCommand = new RelayCommand(ClearColors);
        ThemeManager.ThemeChanged += () =>
        {
            if (SelectedLayer is not null)
                RefreshKeyBrushes();
        };
    }

    public override string Tag => "lighting";
    public override string Title => Localization.T("nav.lighting");
    public override string Subtitle => Localization.T("sub.lighting");
    public override string Glyph => "\uE790";

    public ObservableCollection<Choice<bool>> Channels { get; }
    public ObservableCollection<Choice<int>> Layers { get; }
    public ObservableCollection<string> Palette { get; }
    public ObservableCollection<Choice<byte>> Modes { get; } = new();
    public ObservableCollection<KeyCanvasItem> Keys { get; } = new();

    public AsyncRelayCommand ApplyConfigCommand { get; }
    public AsyncRelayCommand WriteLayerCommand { get; }
    public RelayCommand SelectKeyCommand { get; }
    public RelayCommand SelectPaletteCommand { get; }
    public RelayCommand ApplyColorCommand { get; }
    public RelayCommand FillAllCommand { get; }
    public RelayCommand ClearColorsCommand { get; }

    private Choice<bool>? _selectedChannel;
    public Choice<bool>? SelectedChannel
    {
        get => _selectedChannel;
        set
        {
            if (SetProperty(ref _selectedChannel, value) && !_suppressFieldUpdates)
                LoadChannelIntoFields();
        }
    }

    private Choice<int>? _selectedLayer;
    public Choice<int>? SelectedLayer
    {
        get => _selectedLayer;
        set
        {
            if (SetProperty(ref _selectedLayer, value) && !_suppressFieldUpdates)
            {
                RefreshKeyBrushes();
                if (_selectedKey is not null)
                    UpdateSelectedKeyText();
            }
        }
    }

    private Choice<byte>? _selectedMode;
    public Choice<byte>? SelectedMode { get => _selectedMode; set => SetProperty(ref _selectedMode, value); }

    private double _brightness;
    public double Brightness { get => _brightness; set => SetProperty(ref _brightness, value); }

    private double _speed;
    public double Speed { get => _speed; set => SetProperty(ref _speed, value); }

    private double _maxBrightness = 4;
    public double MaxBrightness { get => _maxBrightness; private set => SetProperty(ref _maxBrightness, value); }

    private double _maxSpeed = 4;
    public double MaxSpeed { get => _maxSpeed; private set => SetProperty(ref _maxSpeed, value); }

    private string _fgHex = "FFFFFF";
    public string FgHex { get => _fgHex; set => SetProperty(ref _fgHex, value); }

    private string _bgHex = "000000";
    public string BgHex { get => _bgHex; set => SetProperty(ref _bgHex, value); }

    private double _direction;
    public double Direction { get => _direction; set => SetProperty(ref _direction, value); }

    private bool _fullColor;
    public bool FullColor { get => _fullColor; set => SetProperty(ref _fullColor, value); }

    private bool _power;
    public bool Power { get => _power; set => SetProperty(ref _power, value); }

    private string _timerText = "0";
    public string TimerText { get => _timerText; set => SetProperty(ref _timerText, value); }

    private string _modesCapText = string.Empty;
    public string ModesCapText { get => _modesCapText; private set => SetProperty(ref _modesCapText, value); }

    private string _selectedKeyText;
    public string SelectedKeyText { get => _selectedKeyText; private set => SetProperty(ref _selectedKeyText, value); }

    private string _colorHexInput = "FFFFFF";
    public string ColorHexInput { get => _colorHexInput; set => SetProperty(ref _colorHexInput, value); }

    public override Task OnActivatedAsync()
    {
        return RunAsync(LoadAsync);
    }

    private async Task LoadAsync(DeviceSession session)
    {
        var lighting = new LightingService(session);
        for (int channel = 0; channel < 2; channel++)
        {
            bool side = channel == 1;
            _modes[channel] = await lighting.GetModesAsync(side);
            _configs[channel] = await lighting.GetConfigAsync(side);
        }
        for (int layer = 0; layer < 2; layer++)
        {
            CustomLightLayerState state = await lighting.GetCustomLightAsync(layer);
            Array.Copy(state.Colors, _layers[layer], CustomLightLayerState.KeyCount);
        }

        _suppressFieldUpdates = true;
        LoadChannelIntoFields();
        _suppressFieldUpdates = false;
        RefreshKeyBrushes();
        if (_selectedKey is not null)
            UpdateSelectedKeyText();
        SetStatus(Localization.T("lighting.loaded"));
    }

    private void LoadChannelIntoFields()
    {
        int channel = SelectedChannel?.Value == true ? 1 : 0;
        LightModes? modes = _modes[channel];
        LightConfig? config = _configs[channel];
        if (modes is null)
            return;

        MaxBrightness = Math.Max(1, (int)modes.MaxBrightness);
        MaxSpeed = Math.Max(1, (int)modes.MaxSpeed);
        Modes.Clear();
        foreach (byte mode in modes.Modes)
            Modes.Add(new Choice<byte>(mode, EffectLabel(mode)));
        if (channel == 0)
        {
            // The vendor app appends these two entries because isMusicRhythm and isCustomLight are set.
            if (Modes.All(m => m.Value != 0x0A))
                Modes.Add(new Choice<byte>(0x0A, EffectLabel(0x0A)));
            if (Modes.All(m => m.Value != 0x64))
                Modes.Add(new Choice<byte>(0x64, EffectLabel(0x64)));
        }
        ModesCapText = Localization.F(
            "lighting.modes_cap",
            modes.Modes.Count == 0 ? Localization.T("label.none") : string.Join(", ", modes.Modes),
            modes.MaxSpeed,
            modes.MaxBrightness);

        if (config is null)
            return;
        if (Modes.All(m => m.Value != config.Mode))
            Modes.Add(new Choice<byte>(config.Mode, EffectLabel(config.Mode)));
        SelectedMode = Modes.FirstOrDefault(m => m.Value == config.Mode);
        Brightness = config.Brightness;
        Speed = config.Speed;
        FgHex = UiFormat.Hex(config.Foreground);
        BgHex = UiFormat.Hex(config.Background);
        Direction = config.Direction;
        FullColor = config.FullColor != 0;
        Power = config.Power != 0;
        TimerText = config.Timer.ToString();
    }

    private static string EffectLabel(byte mode) => mode switch
    {
        0x0A => Localization.T("effect.custom"),
        0x64 => Localization.T("effect.music"),
        _ => Localization.F("effect.label", mode),
    };

    private async Task ApplyConfigAsync(DeviceSession session)
    {
        if (SelectedMode is null)
        {
            SetStatus(Localization.T("lighting.select_mode_first"), error: true);
            return;
        }
        if (!UiFormat.TryParseColor(FgHex, out RgbColor fg))
        {
            SetStatus(Localization.T("lighting.bad_fg"), error: true);
            return;
        }
        if (!UiFormat.TryParseColor(BgHex, out RgbColor bg))
        {
            SetStatus(Localization.T("lighting.bad_bg"), error: true);
            return;
        }
        if (!int.TryParse(TimerText, out int timer) || timer < 0 || timer > 255)
        {
            SetStatus(Localization.T("lighting.bad_timer"), error: true);
            return;
        }

        bool side = SelectedChannel?.Value == true;
        int channel = side ? 1 : 0;
        var config = new LightConfig
        {
            Mode = SelectedMode.Value,
            Brightness = (byte)Math.Round(Brightness),
            Speed = (byte)Math.Round(Speed),
            Foreground = fg,
            Background = bg,
            Direction = (byte)Math.Round(Direction),
            FullColor = (byte)(FullColor ? 1 : 0),
            Power = (byte)(Power ? 1 : 0),
            Timer = (byte)timer,
        };

        var lighting = new LightingService(session);
        await lighting.SetConfigAsync(config, side);
        await Task.Delay(80);
        LightConfig readBack = await lighting.GetConfigAsync(side);
        _configs[channel] = readBack;
        string channelName = Localization.T(side ? "channel.side" : "channel.main");
        if (readBack == config)
        {
            SetStatus(Localization.F("lighting.applied", channelName, ConfigText(readBack)));
        }
        else
        {
            _suppressFieldUpdates = true;
            LoadChannelIntoFields();
            _suppressFieldUpdates = false;
            SetStatus(Localization.F("lighting.readback_differs", ConfigText(config), ConfigText(readBack)), error: true);
        }
    }

    private static string ConfigText(LightConfig c) => Localization.F(
        "lighting.config_text",
        c.Mode,
        c.Brightness,
        c.Speed,
        UiFormat.Hex(c.Foreground),
        UiFormat.Hex(c.Background),
        c.Direction,
        c.FullColor,
        c.Power,
        c.Timer);

    private void SelectKey(KeyCanvasItem item)
    {
        if (_selectedKey is not null)
            _selectedKey.IsSelected = false;
        _selectedKey = item;
        item.IsSelected = true;
        UpdateSelectedKeyText();
        ColorHexInput = UiFormat.Hex(CurrentKeyColor(item.Index));
    }

    private void UpdateSelectedKeyText()
    {
        if (_selectedKey is null)
            return;
        int layer = SelectedLayer?.Value ?? 0;
        SelectedKeyText = Localization.F("lighting.selected", _selectedKey.Name, _selectedKey.Index, layer, UiFormat.Hex(CurrentKeyColor(_selectedKey.Index)));
    }

    private RgbColor CurrentKeyColor(int index)
    {
        int layer = SelectedLayer?.Value ?? 0;
        return _layers[layer][index];
    }

    private void ApplyColor(string? hex)
    {
        if (!UiFormat.TryParseColor(hex, out RgbColor color))
        {
            SetStatus(Localization.T("lighting.bad_color"), error: true);
            return;
        }
        if (_selectedKey is null)
        {
            SetStatus(Localization.T("lighting.select_key_first"), error: true);
            return;
        }
        int layer = SelectedLayer?.Value ?? 0;
        _layers[layer][_selectedKey.Index] = color;
        RefreshKeyBrushes();
        ColorHexInput = UiFormat.Hex(color);
        UpdateSelectedKeyText();
        SetStatus(Localization.F("lighting.color_set", _selectedKey.Name, UiFormat.Hex(color), layer));
    }

    private void FillAll()
    {
        if (!UiFormat.TryParseColor(ColorHexInput, out RgbColor color))
        {
            SetStatus(Localization.T("lighting.bad_color"), error: true);
            return;
        }
        int layer = SelectedLayer?.Value ?? 0;
        for (int i = 0; i < CustomLightLayerState.KeyCount; i++)
            _layers[layer][i] = color;
        RefreshKeyBrushes();
        UpdateSelectedKeyText();
        SetStatus(Localization.F("lighting.filled", UiFormat.Hex(color), layer));
    }

    private void ClearColors()
    {
        int layer = SelectedLayer?.Value ?? 0;
        Array.Clear(_layers[layer]);
        RefreshKeyBrushes();
        UpdateSelectedKeyText();
        SetStatus(Localization.F("lighting.cleared", layer));
    }

    private void RefreshKeyBrushes()
    {
        int layer = SelectedLayer?.Value ?? 0;
        Brush emptyBackground = Application.Current?.TryFindResource("KeyEmptyBrush") as Brush ?? Brushes.Gray;
        Brush emptyForeground = Application.Current?.TryFindResource("TextPrimaryBrush") as Brush ?? Brushes.White;
        foreach (KeyCanvasItem item in Keys)
        {
            RgbColor color = _layers[layer][item.Index];
            if (color == default)
            {
                item.Background = emptyBackground;
                item.Foreground = emptyForeground;
            }
            else
            {
                item.Background = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
                double luminance = 0.299 * color.R + 0.587 * color.G + 0.114 * color.B;
                item.Foreground = luminance > 140 ? Brushes.Black : Brushes.White;
            }
        }
    }

    private static string AckText(bool acked) => Localization.T(acked ? "ack.yes" : "ack.no");

    private async Task WriteLayerAsync(DeviceSession session)
    {
        int layer = SelectedLayer?.Value ?? 0;
        byte[] bytes = CustomLightLayerState.SerializeColors(_layers[layer]);
        var lighting = new LightingService(session);
        bool acked = await lighting.SetCustomLightAsync(layer, bytes);
        await Task.Delay(80);
        CustomLightLayerState after = await lighting.GetCustomLightAsync(layer);
        bool ok = after.Colors.SequenceEqual(_layers[layer]);

        // Writing per-key colours switches the main light to mode 10; refresh cached configs.
        _configs[0] = await lighting.GetConfigAsync(side: false);
        _configs[1] = await lighting.GetConfigAsync(side: true);
        if (SelectedChannel?.Value != true)
        {
            _suppressFieldUpdates = true;
            LoadChannelIntoFields();
            _suppressFieldUpdates = false;
        }

        if (ok)
            SetStatus(Localization.F("lighting.written", layer, LightingPackets.CustomLightPageCount, AckText(acked), _configs[0]?.Mode));
        else
            SetStatus(Localization.T("lighting.write_differs"), error: true);
    }
}
