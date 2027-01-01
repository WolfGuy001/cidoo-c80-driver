using OpenCidoo.Core.Backup;
using OpenCidoo.Core.Protocol;

namespace OpenCidoo.Core.Tests;

public class BackupJsonTests
{
    private static DeviceBackup CreateSample()
    {
        return new DeviceBackup
        {
            CapturedAt = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.FromHours(3)),
            ToolVersion = "0.2.0",
            Identity = new DeviceIdentity
            {
                VendorId = 0x2E3C,
                ProductId = 0xC368,
                HidProductName = "CIDOO C80",
                Product = "QK75EHEARGB",
                Firmware = "V3.22.00",
                BuildTimestamp = "Aug 20 2026,14:41:39",
                Mode = "USB",
                Capabilities = new List<string> { "IsSocd", "IsRKRT" },
            },
            Lighting = new LightingBackup
            {
                Main = new LightChannelBackup
                {
                    ModesReceived = true,
                    Modes = new List<int> { 2, 1, 3 },
                    MaxSpeed = 4,
                    MaxBrightness = 4,
                    ConfigReceived = true,
                    Config = new LightConfigBackup
                    {
                        Mode = 2,
                        Brightness = 1,
                        Foreground = new RgbBackup { R = 255, G = 0, B = 255 },
                    },
                },
            },
            Macros = new List<MacroSlotBackup>
            {
                new()
                {
                    Slot = 0,
                    IsAssigned = true,
                    Index = 5,
                    StepLength = 8,
                    Steps = new List<MacroStepBackup> { new() { KeyCode = 4, Type = 0, State = 1, Delay = 100 } },
                },
            },
            Transactions = new List<TransactionBackup>
            {
                new() { Direction = "TX", Hex = "01 00" },
                new() { Direction = "RX", Hex = "01 00" },
            },
        };
    }

    [Fact]
    public void SerializeDeserialize_RoundTrips()
    {
        DeviceBackup original = CreateSample();

        string json = BackupJson.Serialize(original);
        DeviceBackup? restored = BackupJson.Deserialize(json);

        Assert.NotNull(restored);
        Assert.Equal(1, restored!.SchemaVersion);
        Assert.Equal(original.CapturedAt, restored.CapturedAt);
        Assert.Equal("0.2.0", restored.ToolVersion);
        Assert.Equal("QK75EHEARGB", restored.Identity.Product);
        Assert.Equal(new[] { "IsSocd", "IsRKRT" }, restored.Identity.Capabilities);
        Assert.Equal(new[] { 2, 1, 3 }, restored.Lighting.Main.Modes);
        Assert.Equal(255, restored.Lighting.Main.Config!.Foreground.R);
        Assert.Equal(255, restored.Lighting.Main.Config.Foreground.B);
        Assert.Equal(0, restored.Lighting.Main.Config.Background.R);
        Assert.Equal(0, restored.Lighting.Main.Config.Background.G);
        Assert.Null(restored.Lighting.Side.Config);
        Assert.Single(restored.Macros);
        Assert.Equal(100, restored.Macros[0].Steps[0].Delay);
        Assert.Equal(2, restored.Transactions.Count);
        Assert.Null(restored.Settings.PollRate);
    }

    [Fact]
    public void Serialize_UsesCamelCaseAndOmitsNulls()
    {
        string json = BackupJson.Serialize(CreateSample());

        Assert.Contains("\"schemaVersion\": 1", json);
        Assert.Contains("\"product\": \"QK75EHEARGB\"", json);
        Assert.DoesNotContain("\"sleepTimer\"", json);
        Assert.DoesNotContain("\"power\": null", json);
    }
}
