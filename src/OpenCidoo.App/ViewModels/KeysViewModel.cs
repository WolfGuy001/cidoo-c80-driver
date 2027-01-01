using System.Collections.ObjectModel;
using OpenCidoo.App.Infrastructure;
using OpenCidoo.App.Services;
using OpenCidoo.Core.Commands;
using OpenCidoo.Core.Model;
using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.App.ViewModels;

public sealed class KeysViewModel : PageViewModel
{
    private readonly Dictionary<int, KeyBinding> _bindings = new();
    private KeyCanvasItem? _selectedKey;

    public KeysViewModel(DeviceService device) : base(device)
    {
        Layers = new ObservableCollection<Choice<bool>>
        {
            new(false, Localization.T("keys.layer_default")),
            new(true, Localization.T("keys.layer_fn")),
        };
        foreach (KeyLayoutEntry entry in C80KeyLayout.Keys)
            Keys.Add(new KeyCanvasItem(entry));
        _selectedLayer = Layers[0];
        _selectedKeyText = Localization.T("keys.selected_none");
        _selectedBindingText = string.Empty;
        _layerSummary = string.Empty;

        SelectKeyCommand = new RelayCommand(parameter =>
        {
            if (parameter is KeyCanvasItem key)
                SelectKey(key);
        });
        AssignCommand = new AsyncRelayCommand(() => RunAsync(AssignAsync));
        ResetCommand = new AsyncRelayCommand(() => RunAsync(ResetAsync));
        AssignableKeys = C80KeyLayout.BindableKeys;
        _assignKey = AssignableKeys.FirstOrDefault(k => k.Index == 68) ?? AssignableKeys.FirstOrDefault();
    }

    public override string Tag => "keys";
    public override string Title => Localization.T("nav.keys");
    public override string Subtitle => Localization.T("sub.keys");
    public override string Glyph => "\uE765";

    public ObservableCollection<Choice<bool>> Layers { get; }
    public ObservableCollection<KeyCanvasItem> Keys { get; } = new();
    public IReadOnlyList<KeyLayoutEntry> AssignableKeys { get; }

    public RelayCommand SelectKeyCommand { get; }
    public AsyncRelayCommand AssignCommand { get; }
    public AsyncRelayCommand ResetCommand { get; }

    private Choice<bool>? _selectedLayer;
    public Choice<bool>? SelectedLayer
    {
        get => _selectedLayer;
        set
        {
            if (SetProperty(ref _selectedLayer, value))
                _ = RunAsync(LoadAsync);
        }
    }

    private KeyLayoutEntry? _assignKey;
    public KeyLayoutEntry? AssignKey { get => _assignKey; set => SetProperty(ref _assignKey, value); }

    private string _selectedKeyText;
    public string SelectedKeyText { get => _selectedKeyText; private set => SetProperty(ref _selectedKeyText, value); }

    private string _selectedBindingText;
    public string SelectedBindingText { get => _selectedBindingText; private set => SetProperty(ref _selectedBindingText, value); }

    private string _layerSummary;
    public string LayerSummary { get => _layerSummary; private set => SetProperty(ref _layerSummary, value); }

    public override Task OnActivatedAsync()
    {
        return RunAsync(LoadAsync);
    }

    private static string LayerName(bool fn) => Localization.T(fn ? "layer.fn" : "layer.default");

    private async Task LoadAsync(DeviceSession session)
    {
        bool fn = SelectedLayer?.Value ?? false;
        var keymap = new KeymapService(session);
        KeyLayerState state = await keymap.GetLayerAsync(fn);
        ApplyLayerData(state.GetBindings());
        UpdateSummary(fn, state.PageCount);
        SetStatus(Localization.F("keys.loaded", LayerName(fn)));
    }

    private void UpdateSummary(bool fn, int pageCount)
    {
        LayerSummary = Localization.F("keys.summary", LayerName(fn), pageCount, _bindings.Values.Count(b => !b.IsBlank), KeyLayerState.KeyCount);
    }

    private void ApplyLayerData(IEnumerable<KeyBinding> bindings)
    {
        _bindings.Clear();
        foreach (KeyBinding binding in bindings)
            _bindings[binding.Index] = binding;
        foreach (KeyCanvasItem item in Keys)
        {
            KeyBinding binding = GetBinding(item.Index);
            item.IsOverridden = !binding.IsBlank;
            item.Badge = UiFormat.ShortBadge(binding);
        }
        UpdateSelectedText();
    }

    private KeyBinding GetBinding(int index) =>
        _bindings.TryGetValue(index, out KeyBinding? binding)
            ? binding
            : new KeyBinding { Index = index, Code1 = 0, HidCode = 0, Code3 = 0, Code4 = 0 };

    private void SelectKey(KeyCanvasItem item)
    {
        if (_selectedKey is not null)
            _selectedKey.IsSelected = false;
        _selectedKey = item;
        item.IsSelected = true;
        UpdateSelectedText();
    }

    private void UpdateSelectedText()
    {
        if (_selectedKey is null)
            return;
        KeyBinding binding = GetBinding(_selectedKey.Index);
        SelectedKeyText = Localization.F("keys.selected_slot", _selectedKey.Index, _selectedKey.Name);
        SelectedBindingText = Localization.F("keys.current_binding", UiFormat.DescribeBinding(binding));
    }

    private async Task AssignAsync(DeviceSession session)
    {
        if (_selectedKey is null)
        {
            SetStatus(Localization.T("keys.click_first"), error: true);
            return;
        }
        if (AssignKey is null || !AssignKey.IsBindableStandardKey)
        {
            SetStatus(Localization.T("keys.choose_key"), error: true);
            return;
        }
        var binding = new KeyBinding
        {
            Index = _selectedKey.Index,
            Code1 = 0x00,
            HidCode = (byte)AssignKey.HidUsage,
            Code3 = 0x00,
            Code4 = 0x00,
        };
        await WriteSlotAsync(session, binding, Localization.F("keys.assigned", AssignKey.Name, binding.Index, _selectedKey.Name));
    }

    private async Task ResetAsync(DeviceSession session)
    {
        if (_selectedKey is null)
        {
            SetStatus(Localization.T("keys.click_first"), error: true);
            return;
        }
        var binding = new KeyBinding { Index = _selectedKey.Index, Code1 = 0, HidCode = 0, Code3 = 0, Code4 = 0 };
        await WriteSlotAsync(session, binding, Localization.F("keys.reset_action", binding.Index, _selectedKey.Name));
    }

    private async Task WriteSlotAsync(DeviceSession session, KeyBinding binding, string action)
    {
        bool fn = SelectedLayer?.Value ?? false;
        var keymap = new KeymapService(session);
        KeyLayerState before = await keymap.GetLayerAsync(fn);
        var updated = (byte[])before.Data.Clone();
        int offset = binding.Index * 4;
        updated[offset] = binding.Code1;
        updated[offset + 1] = binding.HidCode;
        updated[offset + 2] = binding.Code3;
        updated[offset + 3] = binding.Code4;

        KeymapWriteResult result = await keymap.WriteLayerAsync(fn, updated, waitForStoring: true);
        await Task.Delay(100);
        KeyLayerState after = await keymap.GetLayerAsync(fn);
        bool verified = after.Data.SequenceEqual(updated);
        ApplyLayerData(after.GetBindings());
        UpdateSummary(fn, after.PageCount);

        string ack = Localization.T(result.Acked ? "ack.yes" : "ack.no");
        string storing = result.Storing is null
            ? Localization.T("keys.no_wait")
            : Localization.F(result.Storing.FlagSeen ? "keys.storing_seen" : "keys.storing_not_seen", result.Storing.WaitedMs);
        if (verified)
            SetStatus(Localization.F("keys.write_ok", action, ack, storing));
        else
            SetStatus(Localization.F("keys.write_differs", action), error: true);
    }
}
