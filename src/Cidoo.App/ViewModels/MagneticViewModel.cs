using System.Collections.ObjectModel;
using System.Globalization;
using Cidoo.App.Infrastructure;
using Cidoo.App.Services;
using Cidoo.Core.Commands;
using Cidoo.Core.Model;
using Cidoo.Core.Protocol;
using Cidoo.Core.Session;

namespace Cidoo.App.ViewModels;

public sealed class MagneticViewModel : PageViewModel
{
    public MagneticViewModel(DeviceService device) : base(device)
    {
        TriggerTargets = new ObservableCollection<Choice<int>> { new Choice<int>(-1, "All 132 slots") };
        foreach (KeyLayoutEntry key in C80KeyLayout.Keys)
            TriggerTargets.Add(new Choice<int>(key.Index, $"{key.Name} (slot {key.Index})"));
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

    public override string Title => "Magnetic";
    public override string Subtitle => "Per-key actuation points, dead band, switch types and SOCD for the Hall-effect keys.";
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

    private string _triggerConfigSummary = "Load the keyboard to see the trigger configuration.";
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

    private string _deadBandSummary = "Dead band: not loaded.";
    public string DeadBandSummary { get => _deadBandSummary; private set => SetProperty(ref _deadBandSummary, value); }

    private KeyLayoutEntry? _axisKey;
    public KeyLayoutEntry? AxisKey { get => _axisKey; set => SetProperty(ref _axisKey, value); }

    private string _axisSwitch = "0x13";
    public string AxisSwitch { get => _axisSwitch; set => SetProperty(ref _axisSwitch, value); }

    private string _axisSummary = "Switch types: not loaded.";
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

    private string _socdSummary = "SOCD: not loaded.";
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
        TriggerConfigSummary = $"Trigger unit {config.TriggerUnit.ToString("0.###", CultureInfo.InvariantCulture)} mm · range {config.MinTravel.ToString("0.00", CultureInfo.InvariantCulture)}–{config.MaxTravel.ToString("0.00", CultureInfo.InvariantCulture)} mm (raw {config.MinTriggerTravelRaw}–{config.MaxTriggerTravelRaw})";

        TriggerReadResult triggers = await magnetic.ReadAllTriggersAsync();
        UpdateTriggerSummary(triggers.Keys);

        List<DeadBandEntry> deadBand = await magnetic.GetDeadBandAsync();
        DeadBandSummary = $"Dead band: {deadBand.Count} key(s), {deadBand.Count(e => e.Top != 0 || e.Bottom != 0)} non-zero.";
        DeadBandEntry? firstBand = deadBand.FirstOrDefault(e => e.Top != 0 || e.Bottom != 0);
        if (firstBand is not null && C80KeyLayout.TryGetByIndex(firstBand.Index, out KeyLayoutEntry? bandKey) && bandKey is not null)
        {
            DeadBandKey = KeyChoices.FirstOrDefault(k => k.Index == firstBand.Index) ?? DeadBandKey;
            DeadBandTop = firstBand.Top.ToString();
            DeadBandBottom = firstBand.Bottom.ToString();
        }

        List<AxisSwitch> axis = await magnetic.GetAxisAsync();
        AxisSummary = $"Switch types: {axis.Count} key(s) — {FormatSwitchCounts(axis)}";

        (List<SocdConfig> configs, SocdPowerInfo? power) = await magnetic.GetSocdAsync();
        SocdPower = power?.Power ?? false;
        UpdateSocdSummary(configs, power);
        SetStatus("Loaded magnetic settings.");
    }

    private void UpdateTriggerSummary(IEnumerable<TriggerKeyData> keys)
    {
        var list = keys.ToList();
        IEnumerable<string> groups = list
            .GroupBy(k => (k.Mode, k.Travel, k.Interval1, k.Interval2))
            .OrderByDescending(g => g.Count())
            .Select(g => $"{g.Count()}× mode {g.Key.Mode} / travel {g.Key.Travel} / {g.Key.Interval1} / {g.Key.Interval2}");
        TriggerSummary = $"Triggers: {list.Count} key(s) read — {string.Join(" · ", groups)}";
    }

    private static string FormatSwitchCounts(IEnumerable<AxisSwitch> entries)
    {
        string text = string.Join(", ", entries.GroupBy(e => e.Switch).OrderByDescending(g => g.Count()).Select(g => $"0x{g.Key:X2} ×{g.Count()}"));
        return text.Length == 0 ? "(none)" : text;
    }

    private void UpdateSocdSummary(List<SocdConfig> configs, SocdPowerInfo? power)
    {
        string powerText = power is null ? "n/a" : power.Power ? "on" : "off";
        string items = configs.Count == 0
            ? "no configs"
            : string.Join("; ", configs.Select(c => $"#{c.Index}: state {c.State}, model {c.Model}, keys 0x{c.KeyCode1:X2}/0x{c.KeyCode2:X2}"));
        SocdSummary = $"SOCD: power {powerText} · {items}";
    }

    private async Task ApplyTriggersAsync(DeviceSession session)
    {
        if (!byte.TryParse(TriggerMode, out byte mode))
        {
            SetStatus("Mode must be 0..255.", error: true);
            return;
        }
        if (!TryParseUShort(TriggerTravel, out int travel) || !TryParseUShort(TriggerInterval1, out int interval1) || !TryParseUShort(TriggerInterval2, out int interval2))
        {
            SetStatus("Travel and intervals must be 0..65535 (raw trigger units).", error: true);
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
            SetStatus($"Triggers updated for {indices.Count} slot(s) → mode {mode}, travel {travel}, intervals {interval1}/{interval2}; read-back verified.");
        else
            SetStatus($"Trigger read-back mismatch on {mismatches} of {indices.Count} slot(s).", error: true);
    }

    private async Task ResetTriggersAsync(DeviceSession session)
    {
        var magnetic = new MagneticService(session);
        await magnetic.ResetTriggersAsync();
        await Task.Delay(150);
        TriggerReadResult all = await magnetic.ReadAllTriggersAsync();
        UpdateTriggerSummary(all.Keys);
        SetStatus("Trigger reset sent (0x21 [4]=0x18 [5]=0x06); summary refreshed from read-back.");
    }

    private async Task SetDeadBandAsync(DeviceSession session)
    {
        if (DeadBandKey is null || !DeadBandKey.IsBindableStandardKey)
        {
            SetStatus("Choose a key for the dead band.", error: true);
            return;
        }
        if (!byte.TryParse(DeadBandTop, out byte top) || !byte.TryParse(DeadBandBottom, out byte bottom))
        {
            SetStatus("Top and bottom must be bytes 0..255.", error: true);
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
        DeadBandSummary = $"Dead band: {after.Count} key(s), {after.Count(e => e.Top != 0 || e.Bottom != 0)} non-zero.";
        if (verified)
            SetStatus($"Dead band for {DeadBandKey.Name} (slot {DeadBandKey.Index}) set to top {top}, bottom {bottom}: {DeadBandPackets.PageCount} pages, device ack {(acked ? "yes" : "no (fire-and-forget)")}; read-back matches.");
        else
            SetStatus("Dead band read-back differs from the written 264-byte image.", error: true);
    }

    private async Task ResetDeadBandAsync(DeviceSession session)
    {
        var magnetic = new MagneticService(session);
        var zeros = new byte[DeadBandPackets.BandSize];
        bool acked = await magnetic.SetDeadBandAsync(zeros);
        await Task.Delay(120);
        List<DeadBandEntry> after = await magnetic.GetDeadBandAsync();
        bool verified = MagneticService.BuildDeadBandBytes(after).AsSpan().SequenceEqual(zeros);
        DeadBandSummary = $"Dead band: {after.Count} key(s), {after.Count(e => e.Top != 0 || e.Bottom != 0)} non-zero.";
        if (verified)
            SetStatus($"Dead band reset to zero: {DeadBandPackets.PageCount} pages, device ack {(acked ? "yes" : "no (fire-and-forget)")}; read-back all zero.");
        else
            SetStatus("Dead band read-back is not all zero after reset.", error: true);
    }

    private async Task ApplyAxisAsync(DeviceSession session)
    {
        if (AxisKey is null || !AxisKey.IsBindableStandardKey)
        {
            SetStatus("Choose a key for the switch type.", error: true);
            return;
        }
        if (!TryParseByte(AxisSwitch, out byte switchValue))
        {
            SetStatus("Switch type must be a byte, e.g. 0x13.", error: true);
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
        AxisSummary = $"Switch types: {after.Count} key(s) — {FormatSwitchCounts(after)}";
        if (readBack.AsSpan().SequenceEqual(bytes))
            SetStatus($"Switch type for {AxisKey.Name} set to 0x{switchValue:X2}: {AxisPackets.PageCount} pages, device ack {(acked ? "yes" : "no (fire-and-forget)")}; read-back matches.");
        else
            SetStatus($"Switch type written as 0x{switchValue:X2} but read back as 0x{readBack[AxisKey.Index]:X2} — the firmware normalises switch codes.", error: true);
    }

    private async Task ApplySocdPowerAsync(DeviceSession session)
    {
        var magnetic = new MagneticService(session);
        await magnetic.SetSocdPowerAsync(SocdPower);
        await Task.Delay(120);
        (List<SocdConfig> configs, SocdPowerInfo? power) = await magnetic.GetSocdAsync();
        UpdateSocdSummary(configs, power);
        if (power is not null && power.Power == SocdPower)
            SetStatus($"SOCD power set to {(SocdPower ? "on" : "off")}; read-back verified.");
        else
            SetStatus("SOCD power read-back differs from the written value.", error: true);
    }

    private async Task SaveSocdConfigAsync(DeviceSession session)
    {
        if (!int.TryParse(SocdIndex, out int index) || index < 0 || index >= SocdPackets.Pages * SocdPackets.EntriesPerPage)
        {
            SetStatus("SOCD index must be 0..19.", error: true);
            return;
        }
        if (!byte.TryParse(SocdState, out byte state) || !byte.TryParse(SocdModel, out byte model))
        {
            SetStatus("State and model must be bytes 0..255.", error: true);
            return;
        }
        if (SocdKey1 is null || SocdKey2 is null)
        {
            SetStatus("Choose both SOCD keys.", error: true);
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
            SetStatus($"SOCD config #{index} saved ({SocdKey1.Name} + {SocdKey2.Name}): {SocdPackets.Pages} pages, device ack {(acked ? "yes" : "no (fire-and-forget)")}; read-back matches.");
        else
            SetStatus("SOCD config read-back differs from the written values.", error: true);
    }

    private async Task ClearSocdAsync(DeviceSession session)
    {
        var magnetic = new MagneticService(session);
        bool acked = await magnetic.SetSocdDataAsync(Array.Empty<SocdConfig>());
        await Task.Delay(120);
        (List<SocdConfig> after, SocdPowerInfo? power) = await magnetic.GetSocdAsync();
        UpdateSocdSummary(after, power);
        if (after.Count == 0)
            SetStatus($"SOCD configs cleared: {SocdPackets.Pages} zero pages, device ack {(acked ? "yes" : "no (fire-and-forget)")}; read-back has no configs.");
        else
            SetStatus($"SOCD configs still present after clearing ({after.Count}).", error: true);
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
