using System.Collections.ObjectModel;
using System.IO;
using Cidoo.App.Infrastructure;
using Cidoo.App.Services;
using Cidoo.Core.Backup;
using Cidoo.Core.Protocol;
using Cidoo.Core.Session;
using Cidoo.Hid;
using Microsoft.Win32;

namespace Cidoo.App.ViewModels;

public sealed class DeviceViewModel : PageViewModel
{
    public DeviceViewModel(DeviceService device) : base(device)
    {
        RefreshCommand = new AsyncRelayCommand(async () =>
        {
            await Device.ConnectAsync();
            await OnActivatedAsync();
        });
        SaveBackupCommand = new AsyncRelayCommand(SaveBackupAsync);
    }

    public override string Title => "Device";
    public override string Subtitle => "Status, firmware and capabilities of the connected CIDOO C80.";
    public override string Glyph => "\uE7F8";

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand SaveBackupCommand { get; }

    public string ProductName { get; private set; } = "—";
    public string Product { get; private set; } = "—";
    public string Firmware { get; private set; } = "—";
    public string BuildTimestamp { get; private set; } = "—";
    public string SerialNumber { get; private set; } = "—";
    public string Mode { get; private set; } = "—";
    public string Battery { get; private set; } = "—";
    public string Interface { get; private set; } = "—";
    public string ProductRaw { get; private set; } = "—";
    public string SupportDataHex { get; private set; } = "—";

    public ObservableCollection<string> Capabilities { get; } = new();

    public override Task OnActivatedAsync()
    {
        return RunAsync(async session =>
        {
            await ReloadAsync(session);
        });
    }

    private async Task ReloadAsync(DeviceSession session)
    {
        DeviceStatus status = await session.GetDeviceStatusAsync();
        ProductInfo product = await session.GetProductInfoAsync();
        string serial = await session.GetSerialNumberAsync();
        string build = await ReadBuildTimestampAsync(session);

        if (Device.Target is { } target)
        {
            ProductName = target.ProductName;
            Interface = $"VID 0x{target.VendorId:X4} : PID 0x{target.ProductId:X4} · usage page 0x{target.UsagePage:X4} / usage 0x{target.Usage:X4} · reports {target.InputReportLength}/{target.OutputReportLength}";
        }
        Product = product.Product;
        Firmware = product.Firmware;
        BuildTimestamp = string.IsNullOrEmpty(build) ? "—" : build;
        SerialNumber = string.IsNullOrEmpty(serial) ? "(empty)" : serial;
        ProductRaw = product.Raw;
        Mode = status.RawMode switch
        {
            0x00 => "USB",
            0x01 => "Bluetooth",
            0x02 => "2.4 GHz",
            _ => $"0x{status.RawMode:X2}",
        };
        Battery = $"{status.BatteryPercent}% (status 0x{status.BatteryStatus:X2})";
        SupportDataHex = Packet.ToHexSpaced(status.Capabilities.SupportData);
        Capabilities.Clear();
        foreach (string capability in status.Capabilities.EnabledNames())
            Capabilities.Add(capability);

        OnPropertyChanged(string.Empty);
        SetStatus("Device information refreshed.");
    }

    private async Task SaveBackupAsync()
    {
        if (!Device.IsConnected)
        {
            SetStatus("Keyboard is not connected.", error: true);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Save CIDOO C80 backup",
            Filter = "JSON backup (*.json)|*.json",
            FileName = $"cidoo-c80-backup-{DateTime.Now:yyyyMMdd-HHmmss}.json",
        };
        if (dialog.ShowDialog() != true)
            return;

        string fileName = dialog.FileName;
        await RunAsync(async session =>
        {
            SetStatus("Reading configuration (132 trigger slots)…");
            HidDeviceInfo? target = Device.Target;
            if (target is null)
            {
                SetStatus("Keyboard is not connected.", error: true);
                return;
            }

            var reader = new ConfigReader(session, new BackupDeviceDescriptor(target.VendorId, target.ProductId, target.ProductName));
            DeviceBackup backup = await reader.ReadAllAsync();
            string json = BackupJson.Serialize(backup);
            await File.WriteAllTextAsync(fileName, json + Environment.NewLine);
            SetStatus($"Backup saved: {fileName} ({backup.Transactions.Count} raw packets, {backup.Triggers.KeyCount} trigger slots).");
        });
    }

    private static async Task<string> ReadBuildTimestampAsync(DeviceSession session)
    {
        try
        {
            var request = new CommandRequest
            {
                Name = "productInfoPages",
                Packets = new[] { Packet.Create(CommandId.QueryProductInfo) },
                Matcher = packet => packet.Length > 3 && packet[0] == (byte)CommandId.QueryProductInfo,
                TimeoutMs = 500,
                Retries = 0,
            };
            IReadOnlyList<byte[]> pages = await session.ExecuteCollectAsync(
                request,
                isLastPacket: packet => ProductInfoPageParser.TryParsePage(packet, out int page, out _) && page == 1,
                idleTimeoutMs: 200);
            foreach (byte[] page in pages)
            {
                if (ProductInfoPageParser.TryParseBuildTimestamp(page, out string? timestamp))
                    return timestamp;
            }
        }
        catch (CidooException)
        {
            // Build timestamp is informational only.
        }
        return string.Empty;
    }
}
