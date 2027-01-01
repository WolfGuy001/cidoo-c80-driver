using System.Collections.ObjectModel;
using OpenCidoo.App.Infrastructure;
using OpenCidoo.App.Services;
using OpenCidoo.Core.Commands;
using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.App.ViewModels;

public sealed class SettingsViewModel : PageViewModel
{
    private byte _currentGamepadMode;

    public SettingsViewModel(DeviceService device) : base(device)
    {
        GamepadModes = new ObservableCollection<Choice<byte>>
        {
            new(0, Localization.T("settings.gamepad_0")),
            new(1, Localization.T("settings.gamepad_1")),
            new(2, Localization.T("settings.gamepad_2")),
        };
        _selectedGamepadMode = GamepadModes[0];
        ApplyCommand = new AsyncRelayCommand(() => RunAsync(ApplyAsync));
    }

    public override string Tag => "settings";
    public override string Title => Localization.T("nav.settings");
    public override string Subtitle => Localization.T("sub.settings");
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

    public ObservableCollection<Choice<byte>> GamepadModes { get; }

    private Choice<int>? _selectedPollRate;
    public Choice<int>? SelectedPollRate { get => _selectedPollRate; set => SetProperty(ref _selectedPollRate, value); }

    private Choice<byte>? _selectedGamepadMode;
    public Choice<byte>? SelectedGamepadMode { get => _selectedGamepadMode; set => SetProperty(ref _selectedGamepadMode, value); }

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

        _currentGamepadMode = SettingsService.GamePadModeFromProductId(Device.Target?.ProductId ?? 0);
        SelectedGamepadMode = GamepadModes.FirstOrDefault(m => m.Value == _currentGamepadMode) ?? GamepadModes[0];

        SleepTimerInfo? timer = await service.GetSleepTimerAsync();
        SleepTimerText = timer is null
            ? Localization.T("settings.sleep_unavailable")
            : Localization.F("settings.sleep_value", timer.SleepSeconds, timer.StandbySeconds);
        SetStatus(Localization.T("settings.loaded"));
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
        SuperPerformanceNote = Localization.T(capabilities.IsSupportSuperPerformance ? "settings.super_supported" : "settings.super_unsupported");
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

        bool gamepadChanged = false;
        if (SelectedGamepadMode is not null && SelectedGamepadMode.Value != _currentGamepadMode)
        {
            await service.SetGamePadModeAsync(SelectedGamepadMode.Value);
            _currentGamepadMode = SelectedGamepadMode.Value;
            gamepadChanged = true;
        }

        int? wantedRate = SelectedPollRate?.Value;
        PollRateInfo rateBefore = await service.GetPollRateAsync();
        bool rateChanged = wantedRate is not null && wantedRate.Value != rateBefore.Rate;
        PollRateInfo rateAfter = rateBefore;
        bool rateOk = true;
        bool rateReconnecting = false;
        if (rateChanged)
        {
            await service.SetPollRateAsync((byte)wantedRate!.Value);
            await Task.Delay(250);
            try
            {
                rateAfter = await service.GetPollRateAsync();
                rateOk = rateAfter.Rate == wantedRate.Value;
            }
            catch (CidooException)
            {
                rateReconnecting = true; // the keyboard is re-enumerating; the watcher will reconnect
            }
        }

        ApplyCapabilities(statusAfterFlags.Capabilities);
        if (flagsOk && rateOk)
        {
            string extra = rateReconnecting
                ? Localization.T("settings.rate_reconnecting")
                : rateChanged ? Localization.T("settings.rate_changed_extra") : string.Empty;
            if (gamepadChanged)
                extra += Localization.T("settings.gamepad_sent");
            SetStatus(Localization.F("settings.applied", rateAfter.FrequencyHz, extra));
        }
        else
        {
            SetStatus(
                Localization.F(
                    "settings.mismatch",
                    Localization.T(flagsOk ? "settings.ok" : "settings.differ"),
                    Localization.T(rateOk ? "settings.ok" : "settings.differ"),
                    rateAfter.FrequencyHz),
                error: true);
        }
    }
}
