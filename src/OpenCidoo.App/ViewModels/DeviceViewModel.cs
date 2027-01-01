using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using OpenCidoo.App.Infrastructure;
using OpenCidoo.App.Services;
using OpenCidoo.Core.Backup;
using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;
using OpenCidoo.Hid;
using Microsoft.Win32;
using Localization = OpenCidoo.App.Infrastructure.Localization;

namespace OpenCidoo.App.ViewModels;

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
        RestoreCommand = new AsyncRelayCommand(RestoreAsync);
    }

    public override string Tag => "device";
    public override string Title => Localization.T("nav.device");
    public override string Subtitle => Localization.T("sub.device");
    public override string Glyph => "\uE7F8";

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand SaveBackupCommand { get; }
    public AsyncRelayCommand RestoreCommand { get; }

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
        return RunAsync(ReloadAsync);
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
        SerialNumber = string.IsNullOrEmpty(serial) ? "—" : serial;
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
        SetStatus(Localization.T("device.loaded"));
    }

    private async Task SaveBackupAsync()
    {
        if (!Device.IsConnected)
        {
            SetStatus(Localization.T("device.disconnected"), error: true);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = Localization.T("dialog.backup_save_title"),
            Filter = Localization.T("dialog.backup_filter"),
            FileName = $"opencidoo-backup-{DateTime.Now:yyyyMMdd-HHmmss}.json",
        };
        if (dialog.ShowDialog() != true)
            return;

        string fileName = dialog.FileName;
        await RunAsync(async session =>
        {
            SetStatus(Localization.T("device.backup_progress"));
            HidDeviceInfo? target = Device.Target;
            if (target is null)
            {
                SetStatus(Localization.T("device.disconnected"), error: true);
                return;
            }

            var reader = new ConfigReader(session, new BackupDeviceDescriptor(target.VendorId, target.ProductId, target.ProductName));
            DeviceBackup backup = await reader.ReadAllAsync();
            string json = BackupJson.Serialize(backup);
            await File.WriteAllTextAsync(fileName, json + Environment.NewLine);
            SetStatus(Localization.F("device.backup_saved", fileName, backup.Transactions.Count, backup.Triggers.KeyCount));
        });
    }

    private async Task RestoreAsync()
    {
        if (!Device.IsConnected)
        {
            SetStatus(Localization.T("device.disconnected"), error: true);
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = Localization.T("dialog.backup_open_title"),
            Filter = Localization.T("dialog.backup_filter"),
        };
        if (dialog.ShowDialog() != true)
            return;

        DeviceBackup? backup;
        try
        {
            backup = BackupJson.Deserialize(await File.ReadAllTextAsync(dialog.FileName).ConfigureAwait(true));
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, error: true);
            return;
        }
        if (backup is null)
        {
            SetStatus("Backup file is not valid JSON.", error: true);
            return;
        }
        if (backup.SchemaVersion != 1)
        {
            SetStatus($"Unsupported backup schema version {backup.SchemaVersion} (expected 1).", error: true);
            return;
        }

        string confirm = Localization.F("device.restore_confirm", dialog.FileName);
        if (MessageBox.Show(confirm, Localization.T("device.restore_title"), MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;

        await RunAsync(async session =>
        {
            SetStatus(Localization.T("device.restore_progress"));
            var restorer = new ConfigRestorer(session);
            RestoreResult result = await restorer.RestoreAllAsync(backup);
            string summary = string.Join(", ", result.Sections.Select(s =>
                $"{Localization.T("restore." + s.Section)} {RestoreStatusText(s.Status)}"));
            SetStatus(Localization.F("device.restore_done", summary), error: !result.AllOk);
        });

        await OnActivatedAsync();
    }

    private static string RestoreStatusText(RestoreStatus status) => status switch
    {
        RestoreStatus.Skipped => Localization.T("restore.skipped"),
        RestoreStatus.Mismatch => Localization.T("restore.mismatch"),
        _ => Localization.T("restore.verified"),
    };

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
