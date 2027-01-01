using System.Collections.ObjectModel;
using Cidoo.App.Infrastructure;
using Cidoo.App.Services;
using Cidoo.Core.Commands;
using Cidoo.Core.Protocol;
using Cidoo.Core.Session;

namespace Cidoo.App.ViewModels;

public sealed class SettingsViewModel : PageViewModel
{
    public SettingsViewModel(DeviceService device) : base(device)
    {
        ApplyCommand = new AsyncRelayCommand(() => RunAsync(ApplyAsync));
    }

    public override string Title => "Settings";
    public override string Subtitle => "Lock flags, polling rate and sleep timer.";
    public override string Glyph => "\uE713";

    public AsyncRelayCommand ApplyCommand { get; }

    private bool _lockWin;
    public bool LockWin { get => _lockWin; set => SetProperty(ref _lockWin, value); }

    private bool _lockShiftTab;
    public bool LockShiftTab { get => _lockShiftTab; set => SetProperty(ref _lockShiftTab, value); }

    private bool _lockAltF4;
    public bool LockAltF4 { get => _lockAltF4; set => SetProperty(ref _lockAltF4, value); }

    private bool _lockAltTab;
    public bool LockAltTab { get => _lockAltTab; set => SetProperty(ref _lockAltTab, value); }

    private bool _is6Key;
    public bool Is6Key { get => _is6Key; set => SetProperty(ref _is6Key, value); }

    private bool _superPerformance;
    public bool SuperPerformance { get => _superPerformance; set => SetProperty(ref _superPerformance, value); }

    private bool _supportsSuperPerformance;
    public bool SupportsSuperPerformance { get => _supportsSuperPerformance; private set => SetProperty(ref _supportsSuperPerformance, value); }

    public ObservableCollection<Choice<int>> PollRates { get; } = new()
    {
        new Choice<int>(1, "1000 Hz"),
        new Choice<int>(2, "2000 Hz"),
        new Choice<int>(4, "4000 Hz"),
        new Choice<int>(8, "8000 Hz"),
    };

    private Choice<int>? _selectedPollRate;
    public Choice<int>? SelectedPollRate { get => _selectedPollRate; set => SetProperty(ref _selectedPollRate, value); }

    private string _sleepTimerText = "—";
    public string SleepTimerText { get => _sleepTimerText; private set => SetProperty(ref _sleepTimerText, value); }

    private string _superPerformanceNote = string.Empty;
    public string SuperPerformanceNote { get => _superPerformanceNote; private set => SetProperty(ref _superPerformanceNote, value); }

    public override Task OnActivatedAsync()
    {
        return RunAsync(LoadAsync);
    }

    private async Task LoadAsync(DeviceSession session)
    {
        DeviceStatus status = await session.GetDeviceStatusAsync();
        ApplyCapabilities(status.Capabilities);

        var service = new SettingsService(session);
        PollRateInfo poll = await service.GetPollRateAsync();
        SelectedPollRate = PollRates.FirstOrDefault(p => p.Value == poll.Rate) ?? PollRates[0];
        SleepTimerInfo? timer = await service.GetSleepTimerAsync();
        SleepTimerText = timer is null
            ? "Not reported over USB (the C80 exposes this only in wireless modes)."
            : $"{timer.SleepSeconds} s sleep / {timer.StandbySeconds} s standby";
        SetStatus("Loaded current settings.");
    }

    private void ApplyCapabilities(DeviceCapabilities capabilities)
    {
        LockWin = capabilities.LockWin;
        LockShiftTab = capabilities.LockShiftTab;
        LockAltF4 = capabilities.LockAltF4;
        LockAltTab = capabilities.LockAltTab;
        Is6Key = capabilities.Is6KeyMode;
        SuperPerformance = capabilities.IsSuperPerformanceMode;
        SupportsSuperPerformance = capabilities.IsSupportSuperPerformance;
        SuperPerformanceNote = capabilities.IsSupportSuperPerformance
            ? "Supported by this keyboard."
            : "Not supported by this keyboard.";
    }

    private async Task ApplyAsync(DeviceSession session)
    {
        var service = new SettingsService(session);
        var flags = new LockFlags
        {
            LockWin = LockWin,
            LockShiftTab = LockShiftTab,
            LockAltF4 = LockAltF4,
            LockAltTab = LockAltTab,
            Is6Key = Is6Key,
            SuperPerformance = SuperPerformance,
        };

        await service.SetLockFlagsAsync(flags);
        await Task.Delay(120);
        DeviceStatus statusAfterFlags = await session.GetDeviceStatusAsync();
        LockFlags readFlags = SettingsService.LockFlagsFromCapabilities(statusAfterFlags.Capabilities);
        bool flagsOk = readFlags == flags;

        int? wantedRate = SelectedPollRate?.Value;
        PollRateInfo rateBefore = await service.GetPollRateAsync();
        bool rateChanged = wantedRate is not null && wantedRate.Value != rateBefore.Rate;
        PollRateInfo rateAfter = rateBefore;
        if (rateChanged)
        {
            await service.SetPollRateAsync((byte)wantedRate!.Value);
            await Task.Delay(150);
            rateAfter = await service.GetPollRateAsync();
        }
        bool rateOk = wantedRate is null || rateAfter.Rate == wantedRate.Value;

        ApplyCapabilities(statusAfterFlags.Capabilities);
        if (flagsOk && rateOk)
        {
            string extra = rateChanged ? " Poll rate changed — the keyboard may re-enumerate briefly." : string.Empty;
            SetStatus($"Settings applied and verified by read-back: flags ok, poll rate {rateAfter.FrequencyHz} Hz.{extra}");
        }
        else
        {
            SetStatus($"Verification mismatch: flags {(flagsOk ? "ok" : "differ")}, poll rate {(rateOk ? "ok" : "differ")} (read {rateAfter.FrequencyHz} Hz).", error: true);
        }
    }
}
