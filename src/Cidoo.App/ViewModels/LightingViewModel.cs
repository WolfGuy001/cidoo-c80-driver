using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using Cidoo.App.Infrastructure;
using Cidoo.App.Services;
using Cidoo.Core.Commands;
using Cidoo.Core.Model;
using Cidoo.Core.Protocol;
using Cidoo.Core.Session;

namespace Cidoo.App.ViewModels;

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
            new(false, "Main light"),
            new(true, "Side light"),
        };
        Layers = new ObservableCollection<Choice<int>>
        {
            new(0, "Layer 0"),
            new(1, "Layer 1"),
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

    public override string Title => "Lighting";
    public override string Subtitle => "Effect settings for the main and side lighting, plus custom per-key colours.";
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

    private string _selectedKeyText = "No key selected";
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
        SetStatus("Loaded lighting configuration from the keyboard.");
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
        ModesCapText = $"Device effect list: {(modes.Modes.Count == 0 ? "(none)" : string.Join(", ", modes.Modes))} · max speed {modes.MaxSpeed} · max brightness {modes.MaxBrightness}";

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
        0x0A => "Custom per-key (10)",
        0x64 => "Music rhythm (100)",
        _ => $"Effect {mode}",
    };

    private async Task ApplyConfigAsync(DeviceSession session)
    {
        if (SelectedMode is null)
        {
            SetStatus("Select an effect mode first.", error: true);
            return;
        }
        if (!UiFormat.TryParseColor(FgHex, out RgbColor fg))
        {
            SetStatus("Foreground colour must be RRGGBB, e.g. FF8800.", error: true);
            return;
        }
        if (!UiFormat.TryParseColor(BgHex, out RgbColor bg))
        {
            SetStatus("Background colour must be RRGGBB, e.g. 000000.", error: true);
            return;
        }
        if (!int.TryParse(TimerText, out int timer) || timer < 0 || timer > 255)
        {
            SetStatus("Timer must be a number 0..255.", error: true);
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
        if (readBack == config)
        {
            SetStatus($"{(side ? "Side" : "Main")} light applied: {ConfigText(readBack)} — verified by read-back.");
        }
        else
        {
            _suppressFieldUpdates = true;
            LoadChannelIntoFields();
            _suppressFieldUpdates = false;
            SetStatus($"Read-back differs. Sent: {ConfigText(config)}. Read: {ConfigText(readBack)}.", error: true);
        }
    }

    private static string ConfigText(LightConfig c) =>
        $"mode {c.Mode}, brightness {c.Brightness}, speed {c.Speed}, fg #{UiFormat.Hex(c.Foreground)}, bg #{UiFormat.Hex(c.Background)}, direction {c.Direction}, fullColor {c.FullColor}, power {c.Power}, timer {c.Timer}";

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
        SelectedKeyText = $"Selected: {_selectedKey.Name} (slot {_selectedKey.Index}) · layer {layer} · #{UiFormat.Hex(CurrentKeyColor(_selectedKey.Index))}";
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
            SetStatus("Colour must be RRGGBB, e.g. FF8800.", error: true);
            return;
        }
        if (_selectedKey is null)
        {
            SetStatus("Click a key on the layout first.", error: true);
            return;
        }
        int layer = SelectedLayer?.Value ?? 0;
        _layers[layer][_selectedKey.Index] = color;
        RefreshKeyBrushes();
        ColorHexInput = UiFormat.Hex(color);
        UpdateSelectedKeyText();
        SetStatus($"Key {_selectedKey.Name} set to #{UiFormat.Hex(color)} in the editor (layer {layer}). Press 'Write layer to keyboard' to apply.");
    }

    private void FillAll()
    {
        if (!UiFormat.TryParseColor(ColorHexInput, out RgbColor color))
        {
            SetStatus("Colour must be RRGGBB, e.g. FF8800.", error: true);
            return;
        }
        int layer = SelectedLayer?.Value ?? 0;
        for (int i = 0; i < CustomLightLayerState.KeyCount; i++)
            _layers[layer][i] = color;
        RefreshKeyBrushes();
        UpdateSelectedKeyText();
        SetStatus($"All 132 keys filled with #{UiFormat.Hex(color)} in the editor (layer {layer}). Press 'Write layer to keyboard' to apply.");
    }

    private void ClearColors()
    {
        int layer = SelectedLayer?.Value ?? 0;
        Array.Clear(_layers[layer]);
        RefreshKeyBrushes();
        UpdateSelectedKeyText();
        SetStatus($"Layer {layer} colours cleared in the editor. Press 'Write layer to keyboard' to apply.");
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
            SetStatus($"Layer {layer} written ({LightingPackets.CustomLightPageCount} pages, device ack: {(acked ? "yes" : "no (fire-and-forget)")}); read-back matches. Main light mode is now {_configs[0]?.Mode} (10 = custom per-key).");
        else
            SetStatus("Read-back differs from the colours written.", error: true);
    }
}
