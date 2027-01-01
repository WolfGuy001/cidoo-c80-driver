using OpenCidoo.Core.Backup;
using OpenCidoo.Core.Commands;
using OpenCidoo.Core.Model;
using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.Core.Tests;

public class RestoreTests
{
    private static readonly SessionOptions FastOptions = new()
    {
        DefaultTimeoutMs = 150,
        DefaultRetries = 0,
        WriteDelayMs = 0,
    };

    private sealed class SimDevice
    {
        public byte[] MainConfig { get; private set; } = new byte[13];
        public bool HasMainConfig { get; private set; }
        public byte[] DefaultLayer { get; } = new byte[528];
        public byte[] FnLayer { get; } = new byte[528];
        public byte[] Axis { get; } = Enumerable.Repeat((byte)0x13, 132).ToArray();
        public bool LockWin { get; private set; }
        public bool LockShiftTab { get; private set; }
        public bool LockAltF4 { get; private set; }
        public bool LockAltTab { get; private set; }
        public bool SuperPerformance { get; private set; }
        public bool Is6Key { get; private set; }
        public int ConfigWrites { get; private set; }
        public int LayerWrites { get; private set; }
        public int FlagWrites { get; private set; }

        private FakeTransport? _transport;

        public FakeTransport CreateTransport()
        {
            _transport = new FakeTransport(Handle);
            return _transport;
        }

        private byte[]? Handle(byte[] request)
        {
            switch (request[0])
            {
                case (byte)CommandId.LightSet:
                    if (request[1] == 0x00)
                    {
                        HasMainConfig = true;
                        MainConfig = request[5..18];
                        ConfigWrites++;
                        return null;
                    }
                    return ConfigResponse(CommandId.LightSet, MainConfig);

                case (byte)CommandId.KeyMap when request[1] is 0x00 or 0x02:
                {
                    byte[] layer = request[1] == 0x00 ? DefaultLayer : FnLayer;
                    int page = (request[2] << 8) | request[3];
                    int count = request[4];
                    Buffer.BlockCopy(request, 5, layer, page * 56, count);
                    LayerWrites++;
                    var ack = new byte[Packet.Length];
                    ack[0] = (byte)CommandId.KeyMap;
                    ack[1] = 0x00;
                    return ack;
                }
                case (byte)CommandId.KeyMap when request[1] is 0x80 or 0x82:
                {
                    bool fn = request[1] == 0x82;
                    byte[] layer = fn ? FnLayer : DefaultLayer;
                    for (int page = 1; page <= 9; page++)
                        _transport!.QueuedResponses.Enqueue(KeymapPage(request[1], layer, page));
                    return KeymapPage(request[1], layer, 0);
                }
                case (byte)CommandId.Handshake:
                    return HandshakeResponse();
                case (byte)CommandId.DeviceSettings when request[4] == 0x01:
                    LockWin = request[0x0C] == 1;
                    LockShiftTab = request[0x0D] == 1;
                    LockAltF4 = request[0x0E] == 1;
                    LockAltTab = request[0x0F] == 1;
                    SuperPerformance = request[0x11] == 1;
                    Is6Key = request[0x12] == 1;
                    FlagWrites++;
                    return null;
                case (byte)CommandId.SwitchTypeSet when request[1] == 0x01:
                {
                    int page = (request[2] << 8) | request[3];
                    int count = request[4];
                    for (int i = 0; i < count && page * 58 + i < Axis.Length; i++)
                    {
                        byte value = request[5 + i];
                        Axis[page * 58 + i] = value == 0x14 ? (byte)0x07 : value; // firmware normalises unknown codes
                    }
                    var ack = new byte[Packet.Length];
                    ack[0] = (byte)CommandId.SwitchTypeSet;
                    ack[1] = 0x01;
                    return ack;
                }
                case (byte)CommandId.SwitchTypeSet when request[1] == 0x02:
                {
                    for (int page = 1; page <= 2; page++)
                        _transport!.QueuedResponses.Enqueue(AxisPage(page));
                    return AxisPage(0);
                }
                default:
                    return null;
            }
        }

        private static byte[] ConfigResponse(CommandId command, byte[] payload)
        {
            var packet = new byte[Packet.Length];
            packet[0] = (byte)command;
            packet[4] = 12;
            Buffer.BlockCopy(payload, 0, packet, 5, 13);
            return packet;
        }

        private byte[] KeymapPage(byte layerByte, byte[] layer, int page)
        {
            var packet = new byte[Packet.Length];
            packet[0] = (byte)CommandId.KeyMap;
            packet[1] = layerByte;
            packet[3] = (byte)page;
            int offset = page * 56;
            int count = Math.Min(56, layer.Length - offset);
            packet[4] = (byte)count;
            Buffer.BlockCopy(layer, offset, packet, 5, count);
            return packet;
        }

        private byte[] AxisPage(int page)
        {
            var packet = new byte[Packet.Length];
            packet[0] = (byte)CommandId.SwitchTypeSet;
            packet[1] = 0x02;
            packet[3] = (byte)page;
            int offset = page * 58;
            int count = Math.Min(58, Axis.Length - offset);
            packet[4] = (byte)count;
            Buffer.BlockCopy(Axis, offset, packet, 5, count);
            return packet;
        }

        private byte[] HandshakeResponse()
        {
            var packet = new byte[Packet.Length];
            packet[0] = (byte)CommandId.Handshake;
            packet[4] = 0x11;
            byte lockFlags = 0;
            if (LockWin) lockFlags |= 0x01;
            if (LockShiftTab) lockFlags |= 0x02;
            if (LockAltF4) lockFlags |= 0x04;
            if (LockAltTab) lockFlags |= 0x08;
            packet[5 + 0x0F] = lockFlags;
            packet[5 + 0x0B] = (byte)(SuperPerformance ? 1 : 0);
            packet[5 + 0x11] = (byte)(Is6Key ? 1 : 0);
            return packet;
        }
    }

    private static DeviceBackup BuildBackup() => new()
    {
        CapturedAt = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.FromHours(3)),
        Identity = new DeviceIdentity { Product = "QK75EHEARGB", Firmware = "V3.22.00" },
        Lighting = new LightingBackup
        {
            Main = new LightChannelBackup
            {
                ConfigReceived = true,
                Config = new LightConfigBackup
                {
                    Mode = 3,
                    Brightness = 2,
                    Speed = 1,
                    Foreground = new RgbBackup { R = 0x11, G = 0x22, B = 0x33 },
                    Background = new RgbBackup { R = 0x44, G = 0x55, B = 0x66 },
                    Direction = 1,
                    FullColor = 1,
                    Power = 0,
                    Timer = 5,
                },
            },
        },
        Keymap = new KeymapBackup
        {
            Default = new KeyLayerBackup
            {
                Keys = new List<KeyBindingBackup>
                {
                    new() { Index = 68, Code1 = 0x00, HidCode = 0x05, Code3 = 0x00, Code4 = 0x00 },
                },
            },
            Fn = new KeyLayerBackup
            {
                Keys = new List<KeyBindingBackup>
                {
                    new() { Index = 69, Code1 = 0x00, HidCode = 0x06, Code3 = 0x00, Code4 = 0x00 },
                },
            },
        },
        Settings = new SettingsBackup
        {
            Locks = new LockFlagsBackup { LockWin = true, LockAltF4 = true },
        },
    };

    [Fact]
    public async Task RestoreAllAsync_RestoresLightingKeymapAndFlags_WithReadBack()
    {
        var sim = new SimDevice();
        FakeTransport transport = sim.CreateTransport();
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();

        RestoreResult result = await new ConfigRestorer(session).RestoreAllAsync(BuildBackup());

        Assert.True(result.AllOk, string.Join("; ", result.Sections.Select(s => $"{s.Section}={s.Status}:{s.Detail}")));
        Assert.Equal(RestoreStatus.Verified, result.Sections.Single(s => s.Section == "lighting").Status);
        Assert.Equal(RestoreStatus.Verified, result.Sections.Single(s => s.Section == "keymap").Status);
        Assert.Equal(RestoreStatus.Verified, result.Sections.Single(s => s.Section == "settings").Status);
        Assert.Equal(RestoreStatus.Skipped, result.Sections.Single(s => s.Section == "macros").Status);
        Assert.Equal(RestoreStatus.Skipped, result.Sections.Single(s => s.Section == "triggers").Status);

        // Device state after restore.
        var lighting = new LightingService(session);
        LightConfig config = await lighting.GetConfigAsync(side: false);
        Assert.Equal(3, config.Mode);
        Assert.Equal(2, config.Brightness);
        Assert.Equal(new RgbColor(0x11, 0x22, 0x33), config.Foreground);
        Assert.Equal(new RgbColor(0x44, 0x55, 0x66), config.Background);
        Assert.Equal(5, config.Timer);

        var keymap = new KeymapService(session);
        KeyBinding[] defaultLayer = (await keymap.GetLayerAsync(fnLayer: false)).GetBindings();
        KeyBinding[] fnLayer = (await keymap.GetLayerAsync(fnLayer: true)).GetBindings();
        Assert.Equal(0x05, defaultLayer[68].HidCode);
        Assert.Equal(0x00, defaultLayer[69].HidCode);
        Assert.Equal(0x06, fnLayer[69].HidCode);
        Assert.Equal(0x00, fnLayer[68].HidCode);

        DeviceStatus status = await session.GetDeviceStatusAsync();
        Assert.True(status.Capabilities.LockWin);
        Assert.True(status.Capabilities.LockAltF4);
        Assert.False(status.Capabilities.LockShiftTab);
        Assert.False(status.Capabilities.LockAltTab);

        Assert.Equal(1, sim.ConfigWrites);
        Assert.Equal(20, sim.LayerWrites); // 10 pages per layer
        Assert.Equal(1, sim.FlagWrites);
    }

    [Fact]
    public async Task RestoreAllAsync_NormalisedSwitchType_ReportsMismatch()
    {
        var sim = new SimDevice();
        FakeTransport transport = sim.CreateTransport();
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();

        var backup = new DeviceBackup
        {
            Axis = new AxisBackup
            {
                Received = true,
                Entries = new List<AxisEntryBackup> { new() { Index = 0, Switch = 0x14 } },
            },
        };
        var options = new RestoreOptions
        {
            RestoreLighting = false,
            RestoreKeymap = false,
            RestoreMacros = false,
            RestoreSocd = false,
            RestoreDeadBand = false,
            RestoreTriggers = false,
            RestoreSettings = false,
        };

        RestoreResult result = await new ConfigRestorer(session, options).RestoreAllAsync(backup);

        RestoreSectionResult axis = Assert.Single(result.Sections);
        Assert.Equal("axis", axis.Section);
        Assert.Equal(RestoreStatus.Mismatch, axis.Status);
        Assert.False(result.AllOk);
        Assert.Equal(0x07, sim.Axis[0]); // firmware normalised 0x14 -> 0x07
    }
}

public class TriggerTestModeTests
{
    private static readonly SessionOptions FastOptions = new()
    {
        DefaultTimeoutMs = 150,
        DefaultRetries = 0,
        WriteDelayMs = 0,
    };

    [Fact]
    public void CreateTestOpenPacket_MasksPhysicalKeysByColumnAndRow()
    {
        byte[] packet = TriggerPackets.CreateTestOpenPacket();

        Assert.Equal(Packet.Length, packet.Length);
        Assert.Equal(0x21, packet[0]);
        Assert.Equal(0x18, packet[4]);
        Assert.Equal(0x02, packet[5]);
        // Column 0 has keys in all six rows (Esc, `~, Tab, Caps, L-Shift, L-Ctrl) -> 0x3F.
        Assert.Equal(0x3F, packet[6 + 0]);
        // Column 1 has keys in rows 1, 2 and 5 (1!, Q, L-Win) -> 0b100110 = 0x26.
        Assert.Equal(0x26, packet[6 + 1]);
        // Column 15 has keys in all six rows (Knob, Home, End, PgUp, PgDn, Right) -> 0x3F.
        Assert.Equal(0x3F, packet[6 + 15]);
        // Columns 16..21 have no physical keys.
        for (int col = 16; col < 22; col++)
            Assert.Equal(0, packet[6 + col]);
    }

    [Fact]
    public void CreateTestClosePacket_UsesSubCommand03()
    {
        byte[] packet = TriggerPackets.CreateTestClosePacket();
        Assert.Equal(0x21, packet[0]);
        Assert.Equal(0x18, packet[4]);
        Assert.Equal(0x03, packet[5]);
    }

    [Fact]
    public void TryParseTriggerEvent_DecodesRowColAndLittleEndianTravel()
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.Magnetic;
        packet[5] = 0x01;
        packet[6] = 5;
        packet[7] = 13;
        packet[8] = 0x34;
        packet[9] = 0x02;

        Assert.True(TriggerParser.TryParseTriggerEvent(packet, out TriggerKeyData? data));
        Assert.Equal(123, data!.Index);
        Assert.Equal(5, data.Row);
        Assert.Equal(13, data.Col);
        Assert.Equal(0x0234, data.Travel);
    }

    [Fact]
    public void TryParseTriggerEvent_OtherSubCommand_ReturnsFalse()
    {
        var packet = new byte[Packet.Length];
        packet[0] = (byte)CommandId.Magnetic;
        packet[5] = 0x05;
        Assert.False(TriggerParser.TryParseTriggerEvent(packet, out _));
    }

    [Fact]
    public async Task OpenAndCloseTriggerTest_SendVendorPackets()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, FastOptions);
        await session.ConnectAsync();
        var service = new MagneticService(session);

        await service.OpenTriggerTestAsync();
        await service.CloseTriggerTestAsync();

        Assert.Equal(2, transport.Written.Count);
        Assert.Equal(new byte[] { 0x21, 0x18, 0x02 }, new[] { transport.Written[0][0], transport.Written[0][4], transport.Written[0][5] });
        Assert.Equal(new byte[] { 0x21, 0x18, 0x03 }, new[] { transport.Written[1][0], transport.Written[1][4], transport.Written[1][5] });
    }
}

public class GamePadModeTests
{
    [Theory]
    [InlineData(0xC368, 0)]
    [InlineData(0xC366, 1)]
    [InlineData(0xC367, 2)]
    [InlineData(0x7500, 0)]
    public void GamePadModeFromProductId_MatchesVendorMapping(ushort productId, byte expected)
    {
        Assert.Equal(expected, SettingsService.GamePadModeFromProductId(productId));
    }

    [Fact]
    public void CreateGamePadModeWritePacket_UsesVendorLayout()
    {
        byte[] packet = SettingsPackets.CreateGamePadModeWritePacket(2);
        Assert.Equal(0x14, packet[0]);
        Assert.Equal(0x03, packet[1]);
        Assert.Equal(0x01, packet[4]);
        Assert.Equal(0x02, packet[5]);
    }

    [Fact]
    public async Task SetGamePadModeAsync_SendsFireAndForgetPacket()
    {
        var transport = new FakeTransport(_ => null);
        await using var session = new DeviceSession(transport, options: new SessionOptions { WriteDelayMs = 0 });
        await session.ConnectAsync();
        var service = new SettingsService(session);

        await service.SetGamePadModeAsync(1);

        byte[] packet = Assert.Single(transport.Written);
        Assert.Equal(0x14, packet[0]);
        Assert.Equal(0x03, packet[1]);
        Assert.Equal(0x01, packet[4]);
        Assert.Equal(0x01, packet[5]);
    }
}
