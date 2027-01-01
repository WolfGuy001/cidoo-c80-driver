namespace OpenCidoo.Core.Protocol;

/// <summary>Command byte stored at packet[0] (both directions).</summary>
public enum CommandId : byte
{
    Handshake = 0x01,
    QuerySideLightModes = 0x02,
    LightSet = 0x07,
    SideLightSet = 0x08,
    CustomStaticLight = 0x09,
    QueryLightModes = 0x0A,
    EnterBootloader = 0x0B,
    QueryProductInfo = 0x0D,
    FnKeyState = 0x0E,
    DeviceSettings = 0x14,
    SerialNumber = 0x15,
    EnterSyncLight = 0x17,
    KeyMap = 0x18,
    MacroData = 0x19,
    KeyEvent = 0x20,
    Magnetic = 0x21,
    AdvancedKeySet = 0x22,
    PrcsData = 0x24,
    SwitchTypeSet = 0x25,
    DeadBand = 0x26,
    DotMatrixScreen = 0x2A,
}
