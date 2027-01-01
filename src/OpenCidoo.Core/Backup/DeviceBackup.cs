using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenCidoo.Core.Backup;

/// <summary>Complete read-only snapshot of a CIDOO C80 configuration (backup schema v1).</summary>
public sealed class DeviceBackup
{
    public int SchemaVersion { get; set; } = 1;
    public DateTimeOffset CapturedAt { get; set; }
    public string ToolVersion { get; set; } = string.Empty;
    public DeviceIdentity Identity { get; set; } = new();
    public LightingBackup Lighting { get; set; } = new();
    public KeymapBackup Keymap { get; set; } = new();
    public List<MacroSlotBackup> Macros { get; set; } = new();
    public AdvancedKeysBackup AdvancedKeys { get; set; } = new();
    public SocdBackup Socd { get; set; } = new();
    public AxisBackup Axis { get; set; } = new();
    public DeadBandBackup DeadBand { get; set; } = new();
    public TriggersBackup Triggers { get; set; } = new();
    public SettingsBackup Settings { get; set; } = new();
    public List<TransactionBackup> Transactions { get; set; } = new();
}

public sealed class DeviceIdentity
{
    public int VendorId { get; set; }
    public int ProductId { get; set; }
    public string HidProductName { get; set; } = string.Empty;
    public string ProductInfoRaw { get; set; } = string.Empty;
    public List<string> ProductInfoFields { get; set; } = new();
    public string Product { get; set; } = string.Empty;
    public string Firmware { get; set; } = string.Empty;
    public string BuildTimestamp { get; set; } = string.Empty;
    public string SerialNumber { get; set; } = string.Empty;
    public string Mode { get; set; } = string.Empty;
    public int BatteryStatus { get; set; }
    public int BatteryPercent { get; set; }
    public int TriMode { get; set; }
    public string SupportDataHex { get; set; } = string.Empty;
    public List<string> Capabilities { get; set; } = new();
}

public sealed class LightingBackup
{
    public LightChannelBackup Main { get; set; } = new();
    public LightChannelBackup Side { get; set; } = new();
    public CustomLightBackup CustomLight { get; set; } = new();
}

public sealed class LightChannelBackup
{
    public bool ModesReceived { get; set; }
    public List<int> Modes { get; set; } = new();
    public int MaxSpeed { get; set; }
    public int MaxBrightness { get; set; }
    public string RawModesPacketHex { get; set; } = string.Empty;
    public bool ConfigReceived { get; set; }
    public LightConfigBackup? Config { get; set; }
    public string RawConfigPacketHex { get; set; } = string.Empty;
}

public sealed class LightConfigBackup
{
    public int Mode { get; set; }
    public int Brightness { get; set; }
    public int Speed { get; set; }
    public RgbBackup Foreground { get; set; } = new();
    public RgbBackup Background { get; set; } = new();
    public int Direction { get; set; }
    public int FullColor { get; set; }
    public int Power { get; set; }
    public int Timer { get; set; }
}

public sealed class RgbBackup
{
    public int R { get; set; }
    public int G { get; set; }
    public int B { get; set; }
}

public sealed class CustomLightBackup
{
    public int? CurrentLayer { get; set; }
    public string RawNumberPacketHex { get; set; } = string.Empty;
    public List<CustomLightLayerBackup> Layers { get; set; } = new();
}

public sealed class CustomLightLayerBackup
{
    public int Layer { get; set; }
    public int PageCount { get; set; }
    public bool Complete { get; set; }
    public List<ColorEntryBackup> Colors { get; set; } = new();
    public List<string> RawPagesHex { get; set; } = new();
}

public sealed class ColorEntryBackup
{
    public int Index { get; set; }
    public int R { get; set; }
    public int G { get; set; }
    public int B { get; set; }
}

public sealed class KeymapBackup
{
    public KeyLayerBackup Default { get; set; } = new();
    public KeyLayerBackup Fn { get; set; } = new();
    public FnEditableBackup FnEditable { get; set; } = new();
}

public sealed class KeyLayerBackup
{
    public string Layer { get; set; } = string.Empty;
    public int PageCount { get; set; }
    public bool Complete { get; set; }
    public List<KeyBindingBackup> Keys { get; set; } = new();
    public List<string> RawPagesHex { get; set; } = new();
}

public sealed class KeyBindingBackup
{
    public int Index { get; set; }
    public int Code1 { get; set; }
    public int HidCode { get; set; }
    public int Code3 { get; set; }
    public int Code4 { get; set; }
}

public sealed class FnEditableBackup
{
    public bool Received { get; set; }
    public List<int> Keys { get; set; } = new();
    public string RawPacketHex { get; set; } = string.Empty;
}

public sealed class MacroSlotBackup
{
    public int Slot { get; set; }
    public bool IsAssigned { get; set; }
    public bool IsCopy { get; set; }
    public int Index { get; set; }
    public int Type { get; set; }
    public int StepLength { get; set; }
    public int Count { get; set; }
    public int PageCount { get; set; }
    public List<MacroStepBackup> Steps { get; set; } = new();
    public string RawDataHex { get; set; } = string.Empty;
    public List<string> RawPagesHex { get; set; } = new();
}

public sealed class MacroStepBackup
{
    public int KeyCode { get; set; }
    public int Type { get; set; }
    public int State { get; set; }
    public int Delay { get; set; }
}

public sealed class AdvancedKeysBackup
{
    public int PageCount { get; set; }
    public List<AdvancedKeyEntryBackup> Entries { get; set; } = new();
    public List<string> RawPagesHex { get; set; } = new();
}

public sealed class AdvancedKeyEntryBackup
{
    public int Index { get; set; }
    public int TypeCode { get; set; }
}

public sealed class SocdBackup
{
    public bool Received { get; set; }
    public List<SocdConfigBackup> Configs { get; set; } = new();
    public SocdPowerBackup? Power { get; set; }
    public int DataPageCount { get; set; }
    public List<string> RawDataPagesHex { get; set; } = new();
    public string RawPowerPacketHex { get; set; } = string.Empty;
}

public sealed class SocdConfigBackup
{
    public int Index { get; set; }
    public int State { get; set; }
    public int Model { get; set; }
    public int KeyCode1 { get; set; }
    public int KeyCode2 { get; set; }
}

public sealed class SocdPowerBackup
{
    public bool Power { get; set; }
    public int KeyCode1 { get; set; }
    public int KeyCode2 { get; set; }
}

public sealed class AxisBackup
{
    public bool Received { get; set; }
    public int PageCount { get; set; }
    public List<AxisEntryBackup> Entries { get; set; } = new();
    public List<string> RawPagesHex { get; set; } = new();
}

public sealed class AxisEntryBackup
{
    public int Index { get; set; }
    public int Switch { get; set; }
}

public sealed class DeadBandBackup
{
    public bool Received { get; set; }
    public int PageCount { get; set; }
    public List<DeadBandEntryBackup> Entries { get; set; } = new();
    public List<string> RawPagesHex { get; set; } = new();
}

public sealed class DeadBandEntryBackup
{
    public int Index { get; set; }
    public int Top { get; set; }
    public int Bottom { get; set; }
}

public sealed class TriggersBackup
{
    public TriggerConfigBackup? Config { get; set; }
    public string RawConfigPacketHex { get; set; } = string.Empty;
    public int KeyCount { get; set; }
    public int FailedCount { get; set; }
    public bool AbortedEarly { get; set; }
    public List<TriggerKeyBackup> Keys { get; set; } = new();
}

public sealed class TriggerConfigBackup
{
    public int TriggerUnitRaw { get; set; }
    public int MaxTriggerTravelRaw { get; set; }
    public int MinTriggerTravelRaw { get; set; }
    public double TriggerUnit { get; set; }
    public double MinTravel { get; set; }
    public double MaxTravel { get; set; }
}

public sealed class TriggerKeyBackup
{
    public int Index { get; set; }
    public int Row { get; set; }
    public int Col { get; set; }
    public int Mode { get; set; }
    public int Travel { get; set; }
    public int Interval1 { get; set; }
    public int Interval2 { get; set; }
}

public sealed class SettingsBackup
{
    public int? PollRate { get; set; }
    public int? PollRateHz { get; set; }
    public string RawPollRatePacketHex { get; set; } = string.Empty;
    public SleepTimerBackup? SleepTimer { get; set; }
    public string RawSleepTimerPacketHex { get; set; } = string.Empty;
    public LockFlagsBackup Locks { get; set; } = new();
    public int? GamePadMode { get; set; }
}

public sealed class SleepTimerBackup
{
    public int SleepSeconds { get; set; }
    public int StandbySeconds { get; set; }
}

public sealed class LockFlagsBackup
{
    public bool LockWin { get; set; }
    public bool LockShiftTab { get; set; }
    public bool LockAltF4 { get; set; }
    public bool LockAltTab { get; set; }
    public bool SuperPerformanceMode { get; set; }
    public bool SupportsSuperPerformance { get; set; }
    public bool Is6KeyMode { get; set; }
}

public sealed class TransactionBackup
{
    public string Direction { get; set; } = string.Empty;
    public string Hex { get; set; } = string.Empty;
}

public static class BackupJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Serialize(DeviceBackup backup) => JsonSerializer.Serialize(backup, Options);

    public static DeviceBackup? Deserialize(string json) => JsonSerializer.Deserialize<DeviceBackup>(json, Options);
}
