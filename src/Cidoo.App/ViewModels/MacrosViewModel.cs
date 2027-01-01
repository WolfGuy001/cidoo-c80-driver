using System.Collections.ObjectModel;
using Cidoo.App.Infrastructure;
using Cidoo.App.Services;
using Cidoo.Core.Commands;
using Cidoo.Core.Model;
using Cidoo.Core.Protocol;
using Cidoo.Core.Session;

namespace Cidoo.App.ViewModels;

public sealed class MacroStepEdit : ObservableObject
{
    private KeyChoice _key = new("A", 0x04);
    public KeyChoice Key { get => _key; set => SetProperty(ref _key, value); }

    private Choice<string>? _state;
    public Choice<string>? State { get => _state; set => SetProperty(ref _state, value); }

    private string _delayText = "0";
    public string DelayText { get => _delayText; set => SetProperty(ref _delayText, value); }
}

public sealed class MacrosViewModel : PageViewModel
{
    private readonly List<MacroSlotData> _slots = new();
    private bool _suppressSlotLoad;

    public MacrosViewModel(DeviceService device) : base(device)
    {
        States = new ObservableCollection<Choice<string>>
        {
            new("down", "Press (down)"),
            new("up", "Release (up)"),
        };
        BindLayers = new ObservableCollection<Choice<bool>>
        {
            new(false, "Default layer"),
            new(true, "Fn layer"),
        };
        foreach (KeyLayoutEntry key in C80KeyLayout.BindableKeys)
        {
            StepKeys.Add(new KeyChoice(key.Name, key.HidUsage));
            BindKeys.Add(key);
        }
        _bindLayer = BindLayers[0];
        _bindKey = BindKeys.FirstOrDefault(k => k.Index == 68) ?? BindKeys[0];

        AddStepCommand = new RelayCommand(AddStep);
        RemoveStepCommand = new RelayCommand(parameter =>
        {
            if (parameter is MacroStepEdit step)
                Steps.Remove(step);
        });
        SaveCommand = new AsyncRelayCommand(() => RunAsync(SaveAsync));
        ClearCommand = new AsyncRelayCommand(() => RunAsync(ClearAsync));
        BindCommand = new AsyncRelayCommand(() => RunAsync(BindAsync));
    }

    public override string Title => "Macros";
    public override string Subtitle => "Edit macro slots (10 slots, up to 62 steps each) and bind them to keys.";
    public override string Glyph => "\uE945";

    public ObservableCollection<Choice<int>> Slots { get; } = new();
    public ObservableCollection<MacroStepEdit> Steps { get; } = new();
    public ObservableCollection<KeyChoice> StepKeys { get; } = new();
    public ObservableCollection<Choice<string>> States { get; }
    public ObservableCollection<Choice<bool>> BindLayers { get; }
    public ObservableCollection<KeyLayoutEntry> BindKeys { get; } = new();

    public RelayCommand AddStepCommand { get; }
    public RelayCommand RemoveStepCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }
    public AsyncRelayCommand ClearCommand { get; }
    public AsyncRelayCommand BindCommand { get; }

    private Choice<int>? _selectedSlot;
    public Choice<int>? SelectedSlot
    {
        get => _selectedSlot;
        set
        {
            if (SetProperty(ref _selectedSlot, value) && !_suppressSlotLoad && value is not null)
                _ = RunAsync(session => LoadSlotAsync(session, value.Value));
        }
    }

    private Choice<bool>? _bindLayer;
    public Choice<bool>? BindLayer { get => _bindLayer; set => SetProperty(ref _bindLayer, value); }

    private KeyLayoutEntry? _bindKey;
    public KeyLayoutEntry? BindKey { get => _bindKey; set => SetProperty(ref _bindKey, value); }

    private string _macroSummary = "Load the keyboard to see macro slots.";
    public string MacroSummary { get => _macroSummary; private set => SetProperty(ref _macroSummary, value); }

    public override Task OnActivatedAsync()
    {
        return RunAsync(ReloadAllAsync);
    }

    private async Task ReloadAllAsync(DeviceSession session)
    {
        int selected = SelectedSlot?.Value ?? 0;
        var service = new MacroService(session);
        List<MacroSlotData> slots = await service.GetAllSlotsAsync();
        _slots.Clear();
        _slots.AddRange(slots);
        UpdateSlotChoices(selected);
        LoadSteps(_slots[selected]);
        SetStatus($"Loaded {_slots.Count(s => s.IsAssigned)} assigned macro slot(s).");
    }

    private async Task LoadSlotAsync(DeviceSession session, int slot)
    {
        var service = new MacroService(session);
        MacroSlotData data = await service.GetSlotAsync(slot);
        if (_slots.Count == MacroPackets.SlotCount)
            _slots[slot] = data;
        UpdateSlotChoices(slot);
        LoadSteps(data);
        SetStatus($"Slot {slot}: {(data.IsAssigned ? $"{data.Steps.Count} step(s), index {data.Index}, type {data.Type}" : "unused")}.");
    }

    private void UpdateSlotChoices(int selectedSlot)
    {
        _suppressSlotLoad = true;
        Slots.Clear();
        foreach (MacroSlotData slot in _slots)
            Slots.Add(new Choice<int>(slot.Slot, SlotLabel(slot)));
        SelectedSlot = Slots.FirstOrDefault(s => s.Value == selectedSlot) ?? Slots.FirstOrDefault();
        _suppressSlotLoad = false;
    }

    private static string SlotLabel(MacroSlotData slot) =>
        slot.IsAssigned ? $"Slot {slot.Slot} — {slot.Steps.Count} step(s)" : $"Slot {slot.Slot} — unused";

    private void LoadSteps(MacroSlotData data)
    {
        Steps.Clear();
        foreach (MacroStep step in data.Steps)
        {
            Steps.Add(new MacroStepEdit
            {
                Key = EnsureStepKey(step.KeyCode),
                State = States[step.State == 1 ? 0 : 1],
                DelayText = step.Delay.ToString(),
            });
        }
        MacroSummary = data.IsAssigned
            ? $"Slot {data.Slot}: index {data.Index}, type {data.Type}, {data.Steps.Count} step(s), count {data.Count}, step length {data.StepLength}"
            : $"Slot {data.Slot}: unused. Add steps and press 'Save macro' to create it.";
    }

    private KeyChoice EnsureStepKey(int keyCode)
    {
        KeyChoice? existing = StepKeys.FirstOrDefault(k => k.Code == keyCode);
        if (existing is not null)
            return existing;
        var created = new KeyChoice(keyCode is >= 0x04 and <= 0xE7 ? UiFormat.KeyLabelForUsage(keyCode) : $"0x{keyCode:X2}", keyCode);
        StepKeys.Add(created);
        return created;
    }

    private void AddStep()
    {
        Steps.Add(new MacroStepEdit
        {
            Key = EnsureStepKey(0x04),
            State = States[Steps.Count % 2 == 0 ? 0 : 1],
            DelayText = Steps.Count % 2 == 0 ? "30" : "0",
        });
    }

    private async Task SaveAsync(DeviceSession session)
    {
        int slot = SelectedSlot?.Value ?? 0;
        var steps = new List<MacroStep>();
        foreach (MacroStepEdit edit in Steps)
        {
            if (!int.TryParse(edit.DelayText, out int delay) || delay < 0 || delay > 65535)
            {
                SetStatus("Every step delay must be a number 0..65535 ms.", error: true);
                return;
            }
            steps.Add(new MacroStep
            {
                KeyCode = (byte)edit.Key.Code,
                Type = 0,
                State = (byte)(edit.State?.Value == "down" ? 1 : 0),
                Delay = delay,
            });
        }
        if (steps.Count == 0)
        {
            SetStatus("Add at least one step, or use 'Clear slot' to erase the macro.", error: true);
            return;
        }
        if (steps.Count > MacroPackets.MaxSteps)
        {
            SetStatus($"A macro can hold at most {MacroPackets.MaxSteps} steps.", error: true);
            return;
        }

        byte[] data = MacroPackets.BuildSlotData(slot, 0, 1, steps);
        var service = new MacroService(session);
        MacroWriteResult result = await service.WriteSlotAsync(slot, data);
        await Task.Delay(120);
        MacroSlotData after = await service.GetSlotAsync(slot);
        bool verified = after.IsAssigned
            && after.Index == slot
            && after.Steps.Count == steps.Count
            && after.Steps.Select(s => (s.KeyCode, s.Type, s.State, s.Delay))
                .SequenceEqual(steps.Select(s => (s.KeyCode, s.Type, s.State, s.Delay)));
        if (verified)
        {
            _slots[slot] = after;
            UpdateSlotChoices(slot);
            LoadSteps(after);
            SetStatus($"Slot {slot} saved: {MacroPackets.PageCount} pages, device ack {(result.Acked ? "yes" : "no (fire-and-forget)")}; read-back matches.");
        }
        else
        {
            SetStatus("Read-back differs from the written macro.", error: true);
        }
    }

    private async Task ClearAsync(DeviceSession session)
    {
        int slot = SelectedSlot?.Value ?? 0;
        var service = new MacroService(session);
        await service.DeleteSlotAsync(slot);
        await Task.Delay(40);
        MacroWriteResult result = await service.WriteSlotAsync(slot, MacroPackets.BuildEmptySlotData());
        await Task.Delay(120);
        MacroSlotData after = await service.GetSlotAsync(slot);
        if (!after.IsAssigned)
        {
            _slots[slot] = after;
            UpdateSlotChoices(slot);
            LoadSteps(after);
            SetStatus($"Slot {slot} cleared (delMacroValue + zeroed image), device ack {(result.Acked ? "yes" : "no (fire-and-forget)")}; read-back unused. Key bindings are not removed.");
        }
        else
        {
            SetStatus("Slot still reads as assigned after clearing.", error: true);
        }
    }

    private async Task BindAsync(DeviceSession session)
    {
        int slot = SelectedSlot?.Value ?? 0;
        var service = new MacroService(session);
        MacroSlotData macro = await service.GetSlotAsync(slot);
        if (!macro.IsAssigned)
        {
            SetStatus($"Macro slot {slot} is empty — save a macro first.", error: true);
            return;
        }
        if (BindKey is null || !BindKey.IsBindableStandardKey)
        {
            SetStatus("Choose the key to bind the macro to.", error: true);
            return;
        }

        bool fn = BindLayer?.Value ?? false;
        var keymap = new KeymapService(session);
        KeyLayerState before = await keymap.GetLayerAsync(fn);
        var updated = (byte[])before.Data.Clone();
        int offset = BindKey.Index * 4;
        updated[offset] = 0x10;                 // macro key binding
        updated[offset + 1] = (byte)BindKey.HidUsage;
        updated[offset + 2] = (byte)slot;       // macro slot
        updated[offset + 3] = 0x00;

        KeymapWriteResult result = await keymap.WriteLayerAsync(fn, updated, waitForStoring: true);
        await Task.Delay(100);
        KeyLayerState after = await keymap.GetLayerAsync(fn);
        if (after.Data.SequenceEqual(updated))
            SetStatus($"Macro slot {slot} bound to {BindKey.Name} ({(fn ? "Fn" : "default")} layer): 10 pages, device ack {(result.Acked ? "yes" : "no (fire-and-forget)")}; read-back matches.");
        else
            SetStatus("Binding read-back differs from the written layer.", error: true);
    }
}
