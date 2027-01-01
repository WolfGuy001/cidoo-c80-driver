using System.Collections.ObjectModel;
using System.Globalization;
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

/// <summary>
/// Live key test ("прозвонка"): enters the firmware trigger-test mode (0x21 [4]=0x18 [5]=0x02),
/// listens to the unsolicited travel events (0x21 [5]=0x01) and shows them on the keyboard canvas.
/// Leaving the page (or pressing Stop) sends the close command (0x18 [5]=0x03).
/// </summary>
public sealed class KeyTestViewModel : PageViewModel
{
    private readonly Dictionary<int, KeyCanvasItem> _itemsByIndex = new();
    private readonly int[] _latched = new int[TriggerPackets.KeyCount];
    private readonly HashSet<int> _seen = new();
    private DeviceSession? _listeningSession;
    private bool _testActive;
    private int _events;
    private double _unit = 0.01;
    private int _actuationRaw;

    public KeyTestViewModel(DeviceService device) : base(device)
    {
        foreach (KeyLayoutEntry entry in C80KeyLayout.Keys)
        {
            var item = new KeyCanvasItem(entry);
            Keys.Add(item);
            _itemsByIndex[entry.Index] = item;
        }
        StartCommand = new AsyncRelayCommand(() => RunAsync(StartAsync));
        StopCommand = new AsyncRelayCommand(() => RunAsync(StopAsync));
        ResetCommand = new RelayCommand(ResetLatched);
        _configSummary = string.Empty;
        _eventsSummary = Localization.T("keytest.no_events");
    }

    public override string Tag => "keytest";
    public override string Title => Localization.T("nav.keytest");
    public override string Subtitle => Localization.T("sub.keytest");
    public override string Glyph => "\uE721";

    public ObservableCollection<KeyCanvasItem> Keys { get; } = new();
    public AsyncRelayCommand StartCommand { get; }
    public AsyncRelayCommand StopCommand { get; }
    public RelayCommand ResetCommand { get; }

    private bool _isTestActive;
    public bool IsTestActive
    {
        get => _isTestActive;
        private set
        {
            if (SetProperty(ref _isTestActive, value))
                OnPropertyChanged(nameof(CanStart));
        }
    }

    public bool CanStart => !IsTestActive && !IsBusy;

    private bool _latchMaxTravel = true;
    public bool LatchMaxTravel
    {
        get => _latchMaxTravel;
        set
        {
            if (SetProperty(ref _latchMaxTravel, value))
                RefreshAllItems();
        }
    }

    private string _configSummary;
    public string ConfigSummary { get => _configSummary; private set => SetProperty(ref _configSummary, value); }

    private string _eventsSummary;
    public string EventsSummary { get => _eventsSummary; private set => SetProperty(ref _eventsSummary, value); }

    public override Task OnActivatedAsync()
    {
        ResetLatched();
        return RunAsync(StartAsync);
    }

    public override async Task OnDeactivatedAsync()
    {
        await StopInternalAsync();
    }

    private async Task StartAsync(DeviceSession session)
    {
        if (_testActive)
        {
            SetStatus(Localization.T("keytest.started"));
            return;
        }

        ResetLatched();
        DeviceStatus status = await session.GetDeviceStatusAsync();
        TriggerConfigData config = await new MagneticService(session).GetTriggerConfigAsync(status.Capabilities.IsHighPrecision);
        _unit = config.TriggerUnit > 0 ? config.TriggerUnit : 0.01;
        try
        {
            TriggerKeyData key = await new MagneticService(session).GetTriggerKeyAsync(68);
            _actuationRaw = key.Travel;
        }
        catch (CidooException)
        {
            _actuationRaw = 0;
        }
        ConfigSummary = string.Format(
            CultureInfo.InvariantCulture,
            Localization.T("keytest.config"),
            _unit.ToString("0.###", CultureInfo.InvariantCulture),
            _actuationRaw,
            config.MaxTriggerTravelRaw);

        _events = 0;
        _seen.Clear();
        Array.Clear(_latched);
        _listeningSession = session;
        session.PacketObserved += OnPacketObserved;
        await new MagneticService(session).OpenTriggerTestAsync();
        await Task.Delay(60);
        IsTestActive = true;
        OnPropertyChanged(nameof(CanStart));
        RefreshAllItems();
        UpdateEventsSummary();
        SetStatus(Localization.T("keytest.started"));
    }

    private async Task StopAsync(DeviceSession session)
    {
        if (!_testActive && _listeningSession is null)
        {
            SetStatus(Localization.T("keytest.stopped"));
            return;
        }
        DetachListener();
        await new MagneticService(session).CloseTriggerTestAsync();
        await Task.Delay(60);
        IsTestActive = false;
        OnPropertyChanged(nameof(CanStart));
        foreach (KeyCanvasItem item in Keys)
            item.Background = Brushes.Transparent;
        UpdateEventsSummary();
        SetStatus(Localization.T("keytest.stopped"));
    }

    private async Task StopInternalAsync()
    {
        DetachListener();
        if (!_testActive)
            return;
        _testActive = false;
        IsTestActive = false;
        try
        {
            await Device.RunExclusiveAsync(async session =>
            {
                await new MagneticService(session).CloseTriggerTestAsync();
            });
        }
        catch
        {
            // The keyboard may already be gone; nothing else to close.
        }
    }

    private void DetachListener()
    {
        DeviceSession? session = _listeningSession;
        _listeningSession = null;
        if (session is not null)
            session.PacketObserved -= OnPacketObserved;
    }

    private void OnPacketObserved(byte[] packet)
    {
        if (!_testActive)
            return;
        if (!TriggerParser.TryParseTriggerEvent(packet, out TriggerKeyData? data) || data is null)
            return;
        Dispatch(() => ApplyEvent(data));
    }

    private void ApplyEvent(TriggerKeyData data)
    {
        _events++;
        _seen.Add(data.Index);
        if (data.Travel > _latched[data.Index])
            _latched[data.Index] = data.Travel;
        UpdateItem(data.Index, data.Travel);
        UpdateEventsSummary();
    }

    private void ResetLatched()
    {
        _events = 0;
        _seen.Clear();
        Array.Clear(_latched);
        RefreshAllItems();
        UpdateEventsSummary();
    }

    private void RefreshAllItems()
    {
        foreach (KeyCanvasItem item in Keys)
            UpdateItem(item.Index, 0);
    }

    private void UpdateItem(int index, int currentTravel)
    {
        if (!_itemsByIndex.TryGetValue(index, out KeyCanvasItem? item))
            return;

        int shown = currentTravel > 0 ? currentTravel : (_latchMaxTravel ? _latched[index] : 0);
        item.Badge = shown > 0 ? (shown * _unit).ToString("0.00", CultureInfo.InvariantCulture) : string.Empty;

        Brush active = Application.Current?.TryFindResource("AccentSoftBrush") as Brush ?? Brushes.Transparent;
        item.Background = currentTravel > 0 ? active : Brushes.Transparent;
    }

    private void UpdateEventsSummary()
    {
        EventsSummary = _events == 0
            ? Localization.T("keytest.no_events")
            : Localization.F("keytest.events", _events, _seen.Count);
    }

    private static void Dispatch(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
            action();
        else
            dispatcher.BeginInvoke(action);
    }
}
