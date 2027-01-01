using System.Windows;
using OpenCidoo.App.Infrastructure;
using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;
using OpenCidoo.Hid;
using Localization = OpenCidoo.App.Infrastructure.Localization;

namespace OpenCidoo.App.Services;

/// <summary>
/// Owns the HID connection, serializes all page operations on one session and watches for
/// keyboard arrival/removal so the app reconnects automatically after a replug or a poll-rate
/// re-enumeration.
/// </summary>
public sealed class DeviceService : ObservableObject, IAsyncDisposable
{
    public const ushort VendorId = 0x2E3C;
    public const ushort ProductId = 0xC368;
    public const ushort UsagePage = 0xFF1B;
    public const ushort Usage = 0x0091;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _watchCts = new();
    private HidDevice? _device;
    private DeviceSession? _session;
    private volatile bool _disposed;

    public bool IsConnected { get; private set; }
    public string ConnectionText { get; private set; }
    public DeviceStatus? Status { get; private set; }
    public ProductInfo? Product { get; private set; }
    public HidDeviceInfo? Target { get; private set; }

    public event Action? ConnectionChanged;

    /// <summary>Raised on the UI thread when the background watcher (re)connects the keyboard.</summary>
    public event Action? Reconnected;

    public DeviceService()
    {
        ConnectionText = Localization.T("conn.not_connected");
        _ = Task.Run(WatchLoopAsync);
    }

    public async Task<bool> ConnectAsync()
    {
        bool connected = await ConnectInternalAsync(manual: true);
        OnUi(NotifyState);
        return connected;
    }

    public async Task DisconnectAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await DisposeSessionAsync();
            IsConnected = false;
            Status = null;
            Product = null;
        }
        finally
        {
            _gate.Release();
        }
        OnUi(NotifyState);
    }

    public async Task<T> RunExclusiveAsync<T>(Func<DeviceSession, Task<T>> action)
    {
        DeviceSession? session = _session;
        if (session is null || !IsConnected)
            throw new CidooException(Localization.T("device.disconnected"));

        await _gate.WaitAsync();
        try
        {
            return await action(session);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task RunExclusiveAsync(Func<DeviceSession, Task> action)
    {
        return RunExclusiveAsync(async session =>
        {
            await action(session);
            return true;
        });
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        try
        {
            _watchCts.Cancel();
        }
        catch
        {
            // Ignore cancellation races while shutting down.
        }
        await _gate.WaitAsync();
        try
        {
            await DisposeSessionAsync();
            IsConnected = false;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<bool> ConnectInternalAsync(bool manual)
    {
        await _gate.WaitAsync();
        try
        {
            if (_disposed)
                return false;

            await DisposeSessionAsync();

            HidDeviceInfo? target = HidDeviceEnumerator.Find(VendorId, ProductId, UsagePage, Usage).FirstOrDefault();
            if (target is null)
            {
                IsConnected = false;
                Status = null;
                Product = null;
                Target = null;
                if (manual || ConnectionText != Localization.T("conn.disconnected_wait"))
                    ConnectionText = Localization.T("conn.not_found");
                return false;
            }

            var device = new HidDevice(target);
            var session = new DeviceSession(device);
            try
            {
                await session.ConnectAsync();
                Status = await session.GetDeviceStatusAsync();
                Product = await session.GetProductInfoAsync();
            }
            catch (Exception ex)
            {
                try
                {
                    await session.DisposeAsync();
                }
                catch
                {
                    // Ignore close errors of the failed session.
                }
                IsConnected = false;
                if (manual)
                    ConnectionText = Localization.F("conn.failed", ex.Message);
                return false;
            }

            Target = target;
            _device = device;
            _session = session;
            IsConnected = true;
            ConnectionText = Localization.F("conn.connected", target.ProductName);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task WatchLoopAsync()
    {
        while (!_watchCts.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(1000, _watchCts.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (_disposed)
                break;

            try
            {
                DeviceSession? session = _session;
                if (session is not null && session.IsConnected)
                    continue;

                // The open session dropped (USB unplug, poll-rate re-enumeration, ...): drop it
                // cleanly and let the next iteration reconnect.
                if (session is not null)
                {
                    await _gate.WaitAsync();
                    try
                    {
                        if (ReferenceEquals(_session, session))
                        {
                            await DisposeSessionAsync();
                            IsConnected = false;
                            ConnectionText = Localization.T("conn.disconnected_wait");
                        }
                    }
                    finally
                    {
                        _gate.Release();
                    }
                    OnUi(NotifyState);
                }

                bool connected = await ConnectInternalAsync(manual: false);
                OnUi(() =>
                {
                    NotifyState();
                    if (connected)
                        Reconnected?.Invoke();
                });
            }
            catch
            {
                // Keep watching; transient enumeration errors must not stop the watcher.
            }
        }
    }

    private async Task DisposeSessionAsync()
    {
        DeviceSession? session = _session;
        _session = null;
        _device = null;
        if (session is null)
            return;
        try
        {
            await session.DisposeAsync();
        }
        catch
        {
            // Ignore errors while closing an old handle.
        }
    }

    private void NotifyState()
    {
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(ConnectionText));
        OnPropertyChanged(nameof(Target));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Product));
        ConnectionChanged?.Invoke();
    }

    private static void OnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
            action();
        else
            dispatcher.BeginInvoke(action);
    }
}
