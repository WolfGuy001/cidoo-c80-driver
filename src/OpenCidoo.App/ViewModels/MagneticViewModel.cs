using System.Collections.ObjectModel;
using System.Globalization;
using OpenCidoo.App.Infrastructure;
using OpenCidoo.App.Services;
using OpenCidoo.Core.Commands;
using OpenCidoo.Core.Model;
using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.App.ViewModels;

public sealed class MagneticViewModel : PageViewModel
{
    public MagneticViewModel(DeviceService device) : base(device)
    {
        TriggerTargets = new ObservableCollection<Choice<int>> { new Choice<int>(-1, Localization.T("magnetic.all_slots")) };
        foreach (KeyLayoutEntry key in C80KeyLayout.Keys)
            TriggerTargets.Add(new Choice<int>(key.Index, Localization.F("magnetic.key_slot", key.Name, key.Index)));
        _selectedTriggerTarget = TriggerTargets[0];

        KeyChoices = C80KeyLayout.BindableKeys;
        _deadBandKey = KeyChoices.FirstOrDefault(k => k.Index == 68) ?? KeyChoices[0];
        _axisKey = KeyChoices.FirstOrDefault(k => k.Index == 68) ?? KeyChoices[0];
        _socdKey1 = KeyChoices.FirstOrDefault(k => k.Index == 68) ?? KeyChoices[0];
        _socdKey2 = KeyChoices.FirstOrDefault(k => k.Index == 69) ?? KeyChoices[0];

        TriggerApplyCommand = new AsyncRelayCommand(() => RunAsync(ApplyTriggersAsync));
        TriggerResetCommand = new AsyncRelayCommand(() => RunAsync(ResetTriggersAsync));
        DeadBandSetCommand = new AsyncRelayCommand(() => RunAsync(SetDeadBandAsync));
        DeadBandResetCommand = new AsyncRelayCommand(() => RunAsync(ResetDeadBandAsync));
        AxisApplyCommand = new AsyncRelayCommand(() => RunAsync(ApplyAxisAsync));
        SocdPowerApplyCommand = new AsyncRelayCommand(() => RunAsync(ApplySocdPowerAsync));
        SocdSaveConfigCommand = new AsyncRelayCommand(() => RunAsync(SaveSocdConfigAsync));
        SocdClearCommand = new AsyncRelayCommand(() => RunAsync(ClearSocdAsync));
    }

    public override string Tag => "magnetic";
    public override string Title => Localization.T("nav.magnetic");
    public override string Subtitle => Localization.T("sub.magnetic");
    public override string Glyph => "\uE90F";

    public ObservableCollection<Choice<int>> TriggerTargets { get; }
    public IReadOnlyList<KeyLayoutEntry> KeyChoices { get; }

    public AsyncRelayCommand TriggerApplyCommand { get; }
    public AsyncRelayCommand TriggerResetCommand { get; }
    public AsyncRelayCommand DeadBandSetCommand { get; }
    public AsyncRelayCommand DeadBandResetCommand { get; }
    public AsyncRelayCommand AxisApplyCommand { get; }
    public AsyncRelayCommand SocdPowerApplyCommand { get; }
    public AsyncRelayCommand SocdSaveConfigCommand { get; }
    public AsyncRelayCommand SocdClearCommand { get; }

    private Choice<int>? _selectedTriggerTarget;
    public Choice<int>? SelectedTriggerTarget { get => _selectedTriggerTarget; set => SetProperty(ref _selectedTriggerTarget, value); }

    private string _triggerConfigSummary = string.Empty;
    public string TriggerConfigSummary { get => _triggerConfigSummary; private set => SetProperty(ref _triggerConfigSummary, value); }

    private string _triggerSummary = string.Empty;
    public string TriggerSummary { get => _triggerSummary; private set => SetProperty(ref _triggerSummary, value); }

    private string _triggerMode = "0";
    public string TriggerMode { get => _triggerMode; set => SetProperty(ref _triggerMode, value); }

    private string _triggerTravel = "170";
    public string TriggerTravel { get => _triggerTravel; set => SetProperty(ref _triggerTravel, value); }

    private string _triggerInterval1 = "1";
    public string TriggerInterval1 { get => _triggerInterval1; set => SetProperty(ref _triggerInterval1, value); }

    private string _triggerInterval2 = "1";
    public string TriggerInterval2 { get => _triggerInterval2; set => SetProperty(ref _triggerInterval2, value); }

    private KeyLayoutEntry? _deadBandKey;
    public KeyLayoutEntry? DeadBandKey { get => _deadBandKey; set => SetProperty(ref _deadBandKey, value); }

    private string _deadBandTop = "0";
    public string DeadBandTop { get => _deadBandTop; set => SetProperty(ref _deadBandTop, value); }

    private string _deadBandBottom = "0";
    public string DeadBandBottom { get => _deadBandBottom; set => SetProperty(ref _deadBandBottom, value); }

    private string _deadBandSummary = string.Empty;
    public string DeadBandSummary { get => _deadBandSummary; private set => SetProperty(ref _deadBandSummary, value); }

    private KeyLayoutEntry? _axisKey;
    public KeyLayoutEntry? AxisKey { get => _axisKey; set => SetProperty(ref _axisKey, value); }

    private string _axisSwitch = "0x13";
    public string AxisSwitch { get => _axisSwitch; set => SetProperty(ref _axisSwitch, value); }

    private string _axisSummary = string.Empty;
    public string AxisSummary { get => _axisSummary; private set => SetProperty(ref _axisSummary, value); }

    private bool _socdPower;
    public bool SocdPower { get => _socdPower; set => SetProperty(ref _socdPower, value); }

    private string _socdIndex = "0";
    public string SocdIndex { get => _socdIndex; set => SetProperty(ref _socdIndex, value); }

    private string _socdState = "1";
    public string SocdState { get => _socdState; set => SetProperty(ref _socdState, value); }

    private string _socdModel = "0";
    public string SocdModel { get => _socdModel; set => SetProperty(ref _socdModel, value); }

    private KeyLayoutEntry? _socdKey1;
    public KeyLayoutEntry? SocdKey1 { get => _socdKey1; set => SetProperty(ref _socdKey1, value); }

    private KeyLayoutEntry? _socdKey2;
    public KeyLayoutEntry? SocdKey2 { get => _socdKey2; set => SetProperty(ref _socdKey2, value); }

    private string _socdSummary = string.Empty;
    public string SocdSummary { get => _socdSummary; private set => SetProperty(ref _socdSummary, value); }

    public override Task OnActivatedAsync()
    {
        return RunAsync(LoadAsync);
    }

    private async Task LoadAsync(DeviceSession session)
    {
        var magnetic = new MagneticService(session);
        DeviceStatus status = await session.GetDeviceStatusAsync();
        TriggerConfigData config = await magnetic.GetTriggerConfigAsync(status.Capabilities.IsHighPrecision);
        TriggerConfigSummary = Localization.F(
            "magnetic.trigger_config",
            config.TriggerUnit.ToString("0.###", CultureInfo.InvariantCulture),
            config.MinTravel.ToString("0.00", CultureInfo.InvariantCulture),
            config.MaxTravel.ToString("0.00", CultureInfo.InvariantCulture),
            config.MinTriggerTravelRaw,
            config.MaxTriggerTravelRaw);

        TriggerReadResult triggers = await magnetic.ReadAllTriggersAsync();
        UpdateTriggerSummary(triggers.Keys);

        List<DeadBandEntry> deadBand = await magnetic.GetDeadBandAsync();
        UpdateDeadBandSummary(deadBand);
        DeadBandEntry? firstBand = deadBand.FirstOrDefault(e => e.Top != 0 || e.Bottom != 0);
        if (firstBand is not null && C80KeyLayout.TryGetByIndex(firstBand.Index, out KeyLayoutEntry? bandKey) && bandKey is not null)
        {
            DeadBandKey = KeyChoices.FirstOrDefault(k => k.Index == firstBand.Index) ?? DeadBandKey;
            DeadBandTop = firstBand.Top.ToString();
            DeadBandBottom = firstBand.Bottom.ToString();
        }

        List<AxisSwitch> axis = await magnetic.GetAxisAsync();
        UpdateAxisSummary(axis);

        (List<SocdConfig> configs, SocdPowerInfo? power) = await magnetic.GetSocdAsync();
        SocdPower = power?.Power ?? false;
        UpdateSocdSummary(configs, power);
        SetStatus(Localization.T("magnetic.loaded"));
    }

    private void UpdateDeadBandSummary(List<DeadBandEntry> entries)
        => DeadBandSummary = Localization.F("magnetic.deadband_summary", entries.Count, entries.Count(e => e.Top != 0 || e.Bottom != 0));

    private void UpdateAxisSummary(List<AxisSwitch> entries)
        => AxisSummary = Localization.F("magnetic.axis_summary", entries.Count, FormatSwitchCounts(entries));

    private void UpdateTriggerSummary(IEnumerable<TriggerKeyData> keys)
    {
        var list = keys.ToList();
        IEnumerable<string> groups = list
            .GroupBy(k => (k.Mode, k.Travel, k.Interval1, k.Interval2))
            .OrderByDescending(g => g.Count())
            .Select(g => Localization.F("magnetic.trigger_variant", g.Count(), g.Key.Mode, g.Key.Travel, g.Key.Interval1, g.Key.Interval2));
        TriggerSummary = Localization.F("magnetic.trigger_summary", list.Count, string.Join(" · ", groups));
    }

    private static string FormatSwitchCounts(IEnumerable<AxisSwitch> entries)
    {
        string text = string.Join(", ", entries.GroupBy(e => e.Switch).OrderByDescending(g => g.Count()).Select(g => $"0x{g.Key:X2} ×{g.Count()}"));
        return text.Length == 0 ? Localization.T("label.none") : text;
    }

    private void UpdateSocdSummary(List<SocdConfig> configs, SocdPowerInfo? power)
    {
        string powerText = power is null ? "n/a" : Localization.T(power.Power ? "power.on" : "power.off");
        string items = configs.Count == 0
            ? Localization.T("magnetic.socd_no_configs")
            : string.Join("; ", configs.Select(c => $"#{c.Index}: state {c.State}, model {c.Model}, keys 0x{c.KeyCode1:X2}/0x{c.KeyCode2:X2}"));
        SocdSummary = Localization.F("magnetic.socd_summary", powerText, items);
    }

    private static string AckText(bool acked) => Localization.T(acked ? "ack.yes" : "ack.no");

    private async Task ApplyTriggersAsync(DeviceSession session)
    {
        if (!byte.TryParse(TriggerMode, out byte mode))
        {
            SetStatus(Localization.T("magnetic.bad_mode"), error: true);
            return;
        }
        if (!TryParseUShort(TriggerTravel, out int travel) || !TryParseUShort(TriggerInterval1, out int interval1) || !TryParseUShort(TriggerInterval2, out int interval2))
        {
            SetStatus(Localization.T("magnetic.bad_values"), error: true);
            return;
        }

        int target = SelectedTriggerTarget?.Value ?? -1;
        List<int> indices = target < 0
            ? Enumerable.Range(0, TriggerPackets.KeyCount).ToList()
            : new List<int> { target };
        var payload = indices.Select(i => new TriggerKeyData
        {
            Index = i,
            Row = i / TriggerPackets.Columns,
            Col = i % TriggerPackets.Columns,
            Mode = mode,
            Travel = travel,
            Interval1 = interval1,
            Interval2 = interval2,
        }).ToList();

        var magnetic = new MagneticService(session);
        await magnetic.SetTriggersAsync(payload);
        await Task.Delay(120);

        int mismatches = 0;
        foreach (int index in indices)
        {
            TriggerKeyData actual = await magnetic.GetTriggerKeyAsync(index);
            if (actual.Mode != mode || actual.Travel != travel || actual.Interval1 != interval1 || actual.Interval2 != interval2)
                mismatches++;
        }

        TriggerReadResult all = await magnetic.ReadAllTriggersAsync();
        UpdateTriggerSummary(all.Keys);
        if (mismatches == 0)
            SetStatus(Localization.F("magnetic.triggers_set", indices.Count, mode, travel, interval1, interval2));
        else
            SetStatus(Localization.F("magnetic.triggers_mismatch", mismatches, indices.Count), error: true);
    }

    private async Task ResetTriggersAsync(DeviceSession session)
    {
        var magnetic = new MagneticService(session);
        await magnetic.ResetTriggersAsync();
        await Task.Delay(150);
        TriggerReadResult all = await magnetic.ReadAllTriggersAsync();
        UpdateTriggerSummary(all.Keys);
        SetStatus(Localization.T("magnetic.triggers_reset"));
    }

    private async Task SetDeadBandAsync(DeviceSession session)
    {
        if (DeadBandKey is null || !DeadBandKey.IsBindableStandardKey)
        {
            SetStatus(Localization.T("magnetic.choose_deadband_key"), error: true);
            return;
        }
        if (!byte.TryParse(DeadBandTop, out byte top) || !byte.TryParse(DeadBandBottom, out byte bottom))
        {
            SetStatus(Localization.T("magnetic.bad_bytes"), error: true);
            return;
        }

        var magnetic = new MagneticService(session);
        List<DeadBandEntry> before = await magnetic.GetDeadBandAsync();
        byte[] bytes = MagneticService.BuildDeadBandBytes(before);
        bytes[DeadBandKey.Index * 2] = top;
        bytes[DeadBandKey.Index * 2 + 1] = bottom;

        bool acked = await magnetic.SetDeadBandAsync(bytes);
        await Task.Delay(120);
        List<DeadBandEntry> after = await magnetic.GetDeadBandAsync();
        byte[] readBack = MagneticService.BuildDeadBandBytes(after);
        bool verified = readBack.AsSpan().SequenceEqual(bytes);
        UpdateDeadBandSummary(after);
        if (verified)
            SetStatus(Localization.F("magnetic.deadband_set", DeadBandKey.Name, DeadBandKey.Index, top, bottom, DeadBandPackets.PageCount, AckText(acked)));
        else
            SetStatus(Localization.T("magnetic.deadband_differs"), error: true);
    }

    private async Task ResetDeadBandAsync(DeviceSession session)
    {
        var magnetic = new MagneticService(session);
        var zeros = new byte[DeadBandPackets.BandSize];
        bool acked = await magnetic.SetDeadBandAsync(zeros);
        await Task.Delay(120);
        List<DeadBandEntry> after = await magnetic.GetDeadBandAsync();
        bool verified = MagneticService.BuildDeadBandBytes(after).AsSpan().SequenceEqual(zeros);
        UpdateDeadBandSummary(after);
        if (verified)
            SetStatus(Localization.F("magnetic.deadband_reset", DeadBandPackets.PageCount, AckText(acked)));
        else
            SetStatus(Localization.T("magnetic.deadband_reset_differs"), error: true);
    }

    private async Task ApplyAxisAsync(DeviceSession session)
    {
        if (AxisKey is null || !AxisKey.IsBindableStandardKey)
        {
            SetStatus(Localization.T("magnetic.choose_axis_key"), error: true);
            return;
        }
        if (!TryParseByte(AxisSwitch, out byte switchValue))
        {
            SetStatus(Localization.T("magnetic.bad_switch"), error: true);
            return;
        }

        var magnetic = new MagneticService(session);
        List<AxisSwitch> before = await magnetic.GetAxisAsync();
        var bytes = new byte[AxisPackets.KeyCount];
        foreach (AxisSwitch entry in before)
        {
            if (entry.Index >= 0 && entry.Index < bytes.Length)
                bytes[entry.Index] = entry.Switch;
        }
        bytes[AxisKey.Index] = switchValue;

        bool acked = await magnetic.SetAxisAsync(bytes);
        await Task.Delay(120);
        List<AxisSwitch> after = await magnetic.GetAxisAsync();
        var readBack = new byte[AxisPackets.KeyCount];
        foreach (AxisSwitch entry in after)
        {
            if (entry.Index >= 0 && entry.Index < readBack.Length)
                readBack[entry.Index] = entry.Switch;
        }
        UpdateAxisSummary(after);
        if (readBack.AsSpan().SequenceEqual(bytes))
            SetStatus(Localization.F("magnetic.axis_set", AxisKey.Name, switchValue, AxisPackets.PageCount, AckText(acked)));
        else
            SetStatus(Localization.F("magnetic.axis_normalised", switchValue, readBack[AxisKey.Index]), error: true);
    }

    private async Task ApplySocdPowerAsync(DeviceSession session)
    {
        var magnetic = new MagneticService(session);
        await magnetic.SetSocdPowerAsync(SocdPower);
        await Task.Delay(120);
        (List<SocdConfig> configs, SocdPowerInfo? power) = await magnetic.GetSocdAsync();
        UpdateSocdSummary(configs, power);
        if (power is not null && power.Power == SocdPower)
            SetStatus(Localization.F("magnetic.socd_power_set", Localization.T(SocdPower ? "power.on" : "power.off")));
        else
            SetStatus(Localization.T("magnetic.socd_power_differs"), error: true);
    }

    private async Task SaveSocdConfigAsync(DeviceSession session)
    {
        if (!int.TryParse(SocdIndex, out int index) || index < 0 || index >= SocdPackets.Pages * SocdPackets.EntriesPerPage)
        {
            SetStatus(Localization.T("magnetic.bad_socd_index"), error: true);
            return;
        }
        if (!byte.TryParse(SocdState, out byte state) || !byte.TryParse(SocdModel, out byte model))
        {
            SetStatus(Localization.T("magnetic.bad_socd_bytes"), error: true);
            return;
        }
        if (SocdKey1 is null || SocdKey2 is null)
        {
            SetStatus(Localization.T("magnetic.choose_socd_keys"), error: true);
            return;
        }

        var magnetic = new MagneticService(session);
        (List<SocdConfig> before, _) = await magnetic.GetSocdAsync();
        var entry = new SocdConfig { Index = index, State = state, Model = model, KeyCode1 = (byte)SocdKey1.HidUsage, KeyCode2 = (byte)SocdKey2.HidUsage };
        before.RemoveAll(c => c.Index == index);
        before.Add(entry);
        before.Sort((a, b) => a.Index.CompareTo(b.Index));

        bool acked = await magnetic.SetSocdDataAsync(before);
        await Task.Delay(120);
        (List<SocdConfig> after, SocdPowerInfo? power) = await magnetic.GetSocdAsync();
        UpdateSocdSummary(after, power);
        SocdConfig? saved = after.FirstOrDefault(c => c.Index == index);
        bool verified = saved is not null && saved.State == state && saved.Model == model
            && saved.KeyCode1 == entry.KeyCode1 && saved.KeyCode2 == entry.KeyCode2
            && after.Count == before.Count;
        if (verified)
            SetStatus(Localization.F("magnetic.socd_saved", index, SocdKey1.Name, SocdKey2.Name, SocdPackets.Pages, AckText(acked)));
        else
            SetStatus(Localization.T("magnetic.socd_differs"), error: true);
    }

    private async Task ClearSocdAsync(DeviceSession session)
    {
        var magnetic = new MagneticService(session);
        bool acked = await magnetic.SetSocdDataAsync(Array.Empty<SocdConfig>());
        await Task.Delay(120);
        (List<SocdConfig> after, SocdPowerInfo? power) = await magnetic.GetSocdAsync();
        UpdateSocdSummary(after, power);
        if (after.Count == 0)
            SetStatus(Localization.F("magnetic.socd_cleared", SocdPackets.Pages, AckText(acked)));
        else
            SetStatus(Localization.F("magnetic.socd_still", after.Count), error: true);
    }

    private static bool TryParseUShort(string text, out int value)
    {
        if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            return value is >= 0 and <= 0xFFFF;
        value = 0;
        return false;
    }

    private static bool TryParseByte(string text, out byte value)
    {
        string trimmed = text.Trim();
        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return byte.TryParse(trimmed.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        return byte.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }
}
