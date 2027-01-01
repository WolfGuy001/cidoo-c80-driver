using Cidoo.App.Infrastructure;
using Cidoo.Core.Protocol;
using Cidoo.Core.Session;
using Cidoo.Hid;

namespace Cidoo.App.Services;

/// <summary>Owns the HID connection and serializes all page operations on one session.</summary>
public sealed class DeviceService : ObservableObject
{
    public const ushort VendorId = 0x2E3C;
    public const ushort ProductId = 0xC368;
    public const ushort UsagePage = 0xFF1B;
    public const ushort Usage = 0x0091;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private HidDevice? _device;
    private DeviceSession? _session;

    public bool IsConnected { get; private set; }
    public string ConnectionText { get; private set; } = "Not connected";
    public DeviceStatus? Status { get; private set; }
    public ProductInfo? Product { get; private set; }
    public HidDeviceInfo? Target { get; private set; }

    public event Action? ConnectionChanged;

    public async Task<bool> ConnectAsync()
    {
        await DisconnectAsync();

        await _gate.WaitAsync();
        try
        {
            Target = HidDeviceEnumerator.Find(VendorId, ProductId, UsagePage, Usage).FirstOrDefault();
            if (Target is null)
            {
                ConnectionText = "Keyboard not found — connect it over USB";
                return false;
            }

            var device = new HidDevice(Target);
            var session = new DeviceSession(device);
            await session.ConnectAsync();
            Status = await session.GetDeviceStatusAsync();
            Product = await session.GetProductInfoAsync();
            _device = device;
            _session = session;
            IsConnected = true;
            ConnectionText = $"{Target.ProductName} connected";
            return true;
        }
        catch (Exception ex)
        {
            IsConnected = false;
            ConnectionText = "Connection failed: " + ex.Message;
            return false;
        }
        finally
        {
            _gate.Release();
            NotifyState();
        }
    }

    public async Task DisconnectAsync()
    {
        await _gate.WaitAsync();
        try
        {
            IsConnected = false;
            var session = _session;
            _session = null;
            _device = null;
            Status = null;
            Product = null;
            if (session is not null)
            {
                try
                {
                    await session.DisposeAsync();
                }
                catch
                {
                    // Ignore errors while closing the old handle.
                }
            }
        }
        finally
        {
            _gate.Release();
            NotifyState();
        }
    }

    public async Task RefreshIdentityAsync()
    {
        await RunExclusiveAsync(async session =>
        {
            Status = await session.GetDeviceStatusAsync();
            Product = await session.GetProductInfoAsync();
            return true;
        });
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Product));
    }

    public async Task<T> RunExclusiveAsync<T>(Func<DeviceSession, Task<T>> action)
    {
        DeviceSession? session = _session;
        if (session is null || !IsConnected)
            throw new CidooException("Keyboard is not connected. Connect it over USB and press Reconnect.");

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

    private void NotifyState()
    {
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(ConnectionText));
        OnPropertyChanged(nameof(Target));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Product));
        ConnectionChanged?.Invoke();
    }
}
