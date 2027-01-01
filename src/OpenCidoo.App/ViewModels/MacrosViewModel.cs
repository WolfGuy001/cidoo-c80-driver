using System.Collections.ObjectModel;
using OpenCidoo.App.Infrastructure;
using OpenCidoo.App.Services;
using OpenCidoo.Core.Commands;
using OpenCidoo.Core.Model;
using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.App.ViewModels;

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
            new("down", Localization.T("macros.press")),
            new("up", Localization.T("macros.release")),
        };
        BindLayers = new ObservableCollection<Choice<bool>>
        {
            new(false, Localization.T("keys.layer_default")),
            new(true, Localization.T("keys.layer_fn")),
        };
        foreach (KeyLayoutEntry key in C80KeyLayout.BindableKeys)
        {
            StepKeys.Add(new KeyChoice(key.Name, key.HidUsage));
            BindKeys.Add(key);
        }
        _bindLayer = BindLayers[0];
        _bindKey = BindKeys.FirstOrDefault(k => k.Index == 68) ?? BindKeys[0];
        _macroSummary = string.Empty;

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

    public override string Tag => "macros";
    public override string Title => Localization.T("nav.macros");
    public override string Subtitle => Localization.T("sub.macros");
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

    private string _macroSummary;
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
        SetStatus(Localization.F("macros.loaded", _slots.Count(s => s.IsAssigned)));
    }

    private async Task LoadSlotAsync(DeviceSession session, int slot)
    {
        var service = new MacroService(session);
        MacroSlotData data = await service.GetSlotAsync(slot);
        if (_slots.Count == MacroPackets.SlotCount)
            _slots[slot] = data;
        UpdateSlotChoices(slot);
        LoadSteps(data);
        string status = data.IsAssigned
            ? Localization.F("macros.slot_assigned", data.Steps.Count, data.Index, data.Type)
            : Localization.T("macros.slot_unused_status");
        SetStatus(Localization.F("macros.slot_status", slot, status));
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
        slot.IsAssigned ? Localization.F("macros.slot_steps", slot.Slot, slot.Steps.Count) : Localization.F("macros.slot_unused", slot.Slot);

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
            ? Localization.F("macros.summary_assigned", data.Slot, data.Index, data.Type, data.Steps.Count, data.Count, data.StepLength)
            : Localization.F("macros.summary_unused", data.Slot);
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

    private static string AckText(bool acked) => Localization.T(acked ? "ack.yes" : "ack.no");

    private async Task SaveAsync(DeviceSession session)
    {
        int slot = SelectedSlot?.Value ?? 0;
        var steps = new List<MacroStep>();
        foreach (MacroStepEdit edit in Steps)
        {
            if (!int.TryParse(edit.DelayText, out int delay) || delay < 0 || delay > 65535)
            {
                SetStatus(Localization.T("macros.delay_error"), error: true);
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
            SetStatus(Localization.T("macros.empty_error"), error: true);
            return;
        }
        if (steps.Count > MacroPackets.MaxSteps)
        {
            SetStatus(Localization.F("macros.too_many", MacroPackets.MaxSteps), error: true);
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
            SetStatus(Localization.F("macros.saved", slot, MacroPackets.PageCount, AckText(result.Acked)));
        }
        else
        {
            SetStatus(Localization.T("macros.differs"), error: true);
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
            SetStatus(Localization.F("macros.cleared", slot, AckText(result.Acked)));
        }
        else
        {
            SetStatus(Localization.T("macros.clear_failed"), error: true);
        }
    }

    private async Task BindAsync(DeviceSession session)
    {
        int slot = SelectedSlot?.Value ?? 0;
        var service = new MacroService(session);
        MacroSlotData macro = await service.GetSlotAsync(slot);
        if (!macro.IsAssigned)
        {
            SetStatus(Localization.F("macros.slot_empty", slot), error: true);
            return;
        }
        if (BindKey is null || !BindKey.IsBindableStandardKey)
        {
            SetStatus(Localization.T("macros.choose_key"), error: true);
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
        {
            string layerName = Localization.T(fn ? "keys.layer_fn" : "keys.layer_default");
            SetStatus(Localization.F("macros.bound", slot, BindKey.Name, layerName, AckText(result.Acked)));
        }
        else
        {
            SetStatus(Localization.T("macros.bind_differs"), error: true);
        }
    }
}
