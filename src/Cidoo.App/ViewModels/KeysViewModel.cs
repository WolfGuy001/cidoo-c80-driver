using System.Collections.ObjectModel;
using Cidoo.App.Infrastructure;
using Cidoo.App.Services;
using Cidoo.Core.Commands;
using Cidoo.Core.Model;
using Cidoo.Core.Protocol;
using Cidoo.Core.Session;

namespace Cidoo.App.ViewModels;

public sealed class KeysViewModel : PageViewModel
{
    private readonly Dictionary<int, KeyBinding> _bindings = new();
    private KeyCanvasItem? _selectedKey;

    public KeysViewModel(DeviceService device) : base(device)
    {
        Layers = new ObservableCollection<Choice<bool>>
        {
            new(false, "Default layer"),
            new(true, "Fn layer"),
        };
        foreach (KeyLayoutEntry entry in C80KeyLayout.Keys)
            Keys.Add(new KeyCanvasItem(entry));
        _selectedLayer = Layers[0];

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

    public override string Title => "Keys";
    public override string Subtitle => "Remap keys on the default and Fn layers. Changes are written with ACK, flash wait and read-back verification.";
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

    private string _selectedKeyText = "Click a key on the layout";
    public string SelectedKeyText { get => _selectedKeyText; private set => SetProperty(ref _selectedKeyText, value); }

    private string _selectedBindingText = string.Empty;
    public string SelectedBindingText { get => _selectedBindingText; private set => SetProperty(ref _selectedBindingText, value); }

    private string _layerSummary = string.Empty;
    public string LayerSummary { get => _layerSummary; private set => SetProperty(ref _layerSummary, value); }

    public override Task OnActivatedAsync()
    {
        return RunAsync(LoadAsync);
    }

    private async Task LoadAsync(DeviceSession session)
    {
        bool fn = SelectedLayer?.Value ?? false;
        var keymap = new KeymapService(session);
        KeyLayerState state = await keymap.GetLayerAsync(fn);
        ApplyLayerData(state.GetBindings());
        LayerSummary = $"{(fn ? "Fn" : "Default")} layer: {state.PageCount} page(s), {_bindings.Values.Count(b => !b.IsBlank)} bound slot(s) of {KeyLayerState.KeyCount}.";
        SetStatus($"{(fn ? "Fn" : "Default")} layer loaded.");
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
        SelectedKeyText = $"Slot {_selectedKey.Index} — {_selectedKey.Name}";
        SelectedBindingText = $"Current binding: {UiFormat.DescribeBinding(binding)}";
    }

    private async Task AssignAsync(DeviceSession session)
    {
        if (_selectedKey is null)
        {
            SetStatus("Click a key on the layout first.", error: true);
            return;
        }
        if (AssignKey is null || !AssignKey.IsBindableStandardKey)
        {
            SetStatus("Choose the key to assign.", error: true);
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
        await WriteSlotAsync(session, binding, $"Assigned {AssignKey.Name} to slot {binding.Index} ({_selectedKey.Name})");
    }

    private async Task ResetAsync(DeviceSession session)
    {
        if (_selectedKey is null)
        {
            SetStatus("Click a key on the layout first.", error: true);
            return;
        }
        var binding = new KeyBinding { Index = _selectedKey.Index, Code1 = 0, HidCode = 0, Code3 = 0, Code4 = 0 };
        await WriteSlotAsync(session, binding, $"Reset slot {binding.Index} ({_selectedKey.Name}) to default");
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
        LayerSummary = $"{(fn ? "Fn" : "Default")} layer: {after.PageCount} page(s), {_bindings.Values.Count(b => !b.IsBlank)} bound slot(s) of {KeyLayerState.KeyCount}.";

        string storing = result.Storing is null
            ? "no wait"
            : $"storing flag {(result.Storing.FlagSeen ? "seen" : "not seen")}, waited {result.Storing.WaitedMs} ms";
        if (verified)
            SetStatus($"{action}: 10 pages, device ack {(result.Acked ? "yes" : "no (fire-and-forget)")}, {storing}; read-back matches.");
        else
            SetStatus($"{action}: read-back differs from the written layer.", error: true);
    }
}
