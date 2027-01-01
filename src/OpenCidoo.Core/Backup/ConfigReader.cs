using OpenCidoo.Core.Commands;
using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.Core.Backup;

/// <summary>USB identity of the device being backed up (known before connecting).</summary>
public sealed record BackupDeviceDescriptor(ushort VendorId, ushort ProductId, string HidProductName);

public sealed class BackupOptions
{
    /// <summary>Read per-key trigger data for all 6 x 22 = 132 slots (132 extra requests).</summary>
    public bool IncludeTriggers { get; init; } = true;

    /// <summary>Store every TX/RX packet in <see cref="DeviceBackup.Transactions"/>.</summary>
    public bool IncludeTransactions { get; init; } = true;

    /// <summary>How long a paged read waits for the next page before finishing.</summary>
    public int IdleTimeoutMs { get; init; } = 250;

    /// <summary>Per-attempt timeout for one per-key trigger read.</summary>
    public int TriggerKeyTimeoutMs { get; init; } = 300;
}

/// <summary>
/// Reads the full device configuration (read-only) into a <see cref="DeviceBackup"/>.
/// Every request/response layout mirrors the vendor app's read functions; see docs/protocol.md.
/// </summary>
public sealed class ConfigReader
{
    private readonly DeviceSession _session;
    private readonly BackupDeviceDescriptor? _descriptor;
    private readonly BackupOptions _options;

    public ConfigReader(DeviceSession session, BackupDeviceDescriptor? descriptor = null, BackupOptions? options = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _descriptor = descriptor;
        _options = options ?? new BackupOptions();
    }

    public async Task<DeviceBackup> ReadAllAsync(CancellationToken cancellationToken = default)
    {
        var transactions = new List<TransactionBackup>();
        void OnTrace(TraceEntry entry)
        {
            lock (transactions)
            {
                transactions.Add(new TransactionBackup
                {
                    Direction = entry.Outgoing ? "TX" : "RX",
                    Hex = Packet.ToHexSpaced(entry.Packet),
                });
            }
        }

        _session.Trace += OnTrace;
        try
        {
            DeviceStatus status = await _session.GetDeviceStatusAsync(cancellationToken).ConfigureAwait(false);
            ProductInfo product = await _session.GetProductInfoAsync(cancellationToken).ConfigureAwait(false);
            string serial = await _session.GetSerialNumberAsync(cancellationToken).ConfigureAwait(false);
            string buildTimestamp = await ReadBuildTimestampAsync(cancellationToken).ConfigureAwait(false);

            var backup = new DeviceBackup
            {
                CapturedAt = DateTimeOffset.Now,
                ToolVersion = GetToolVersion(),
                Identity = BuildIdentity(status, product, serial, buildTimestamp),
                Lighting = new LightingBackup
                {
                    Main = await ReadLightChannelAsync(side: false, cancellationToken).ConfigureAwait(false),
                    Side = await ReadLightChannelAsync(side: true, cancellationToken).ConfigureAwait(false),
                    CustomLight = await ReadCustomLightAsync(status.Capabilities, cancellationToken).ConfigureAwait(false),
                },
                Keymap = await ReadKeymapAsync(cancellationToken).ConfigureAwait(false),
                Macros = await ReadMacrosAsync(cancellationToken).ConfigureAwait(false),
                AdvancedKeys = await ReadAdvancedKeysAsync(cancellationToken).ConfigureAwait(false),
                Socd = await ReadSocdAsync(status.Capabilities, cancellationToken).ConfigureAwait(false),
                Axis = await ReadAxisAsync(status.Capabilities, cancellationToken).ConfigureAwait(false),
                DeadBand = await ReadDeadBandAsync(status.Capabilities, cancellationToken).ConfigureAwait(false),
                Triggers = await ReadTriggersAsync(status.Capabilities, cancellationToken).ConfigureAwait(false),
                Settings = await ReadSettingsAsync(status.Capabilities, cancellationToken).ConfigureAwait(false),
            };

            if (_options.IncludeTransactions)
            {
                lock (transactions)
                {
                    backup.Transactions = transactions.ToList();
                }
            }

            return backup;
        }
        finally
        {
            _session.Trace -= OnTrace;
        }
    }

    private DeviceIdentity BuildIdentity(DeviceStatus status, ProductInfo product, string serial, string buildTimestamp)
    {
        return new DeviceIdentity
        {
            VendorId = _descriptor?.VendorId ?? 0,
            ProductId = _descriptor?.ProductId ?? 0,
            HidProductName = _descriptor?.HidProductName ?? string.Empty,
            ProductInfoRaw = product.Raw,
            ProductInfoFields = product.Fields.ToList(),
            Product = product.Product,
            Firmware = product.Firmware,
            BuildTimestamp = buildTimestamp,
            SerialNumber = serial,
            Mode = FormatMode(status),
            BatteryStatus = status.BatteryStatus,
            BatteryPercent = status.BatteryPercent,
            TriMode = status.TriMode,
            SupportDataHex = Packet.ToHexSpaced(status.Capabilities.SupportData),
            Capabilities = status.Capabilities.EnabledNames().ToList(),
        };
    }

    private async Task<string> ReadBuildTimestampAsync(CancellationToken cancellationToken)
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
            IReadOnlyList<byte[]> pages = await _session.ExecuteCollectAsync(
                request,
                isLastPacket: packet => ProductInfoPageParser.TryParsePage(packet, out int page, out _) && page == 1,
                idleTimeoutMs: 200,
                cancellationToken: cancellationToken).ConfigureAwait(false);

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

    private async Task<LightChannelBackup> ReadLightChannelAsync(bool side, CancellationToken cancellationToken)
    {
        var result = new LightChannelBackup();

        CommandId modesCommand = side ? CommandId.QuerySideLightModes : CommandId.QueryLightModes;
        var modesRequest = new CommandRequest
        {
            Name = side ? "sideLightModes" : "lightModes",
            Packets = new[] { CreatePacket(modesCommand, (1, 0x00)) },
        };
        byte[] modesResponse = await _session.ExecuteAsync(modesRequest, cancellationToken).ConfigureAwait(false);
        result.RawModesPacketHex = Packet.ToHexSpaced(modesResponse);
        if (LightingParser.TryParseModes(modesResponse, modesCommand, out LightModes? modes))
        {
            result.ModesReceived = true;
            result.Modes = modes.Modes.Select(m => (int)m).ToList();
            result.MaxSpeed = modes.MaxSpeed;
            result.MaxBrightness = modes.MaxBrightness;
        }

        CommandId configCommand = side ? CommandId.SideLightSet : CommandId.LightSet;
        var configRequest = new CommandRequest
        {
            Name = side ? "sideLightConfig" : "lightConfig",
            Packets = new[] { CreatePacket(configCommand, (1, 0x01)) },
        };
        byte[] configResponse = await _session.ExecuteAsync(configRequest, cancellationToken).ConfigureAwait(false);
        result.RawConfigPacketHex = Packet.ToHexSpaced(configResponse);
        if (LightingParser.TryParseConfig(configResponse, configCommand, out LightConfig? config))
        {
            result.ConfigReceived = true;
            result.Config = new LightConfigBackup
            {
                Mode = config.Mode,
                Brightness = config.Brightness,
                Speed = config.Speed,
                Foreground = new RgbBackup { R = config.Foreground.R, G = config.Foreground.G, B = config.Foreground.B },
                Background = new RgbBackup { R = config.Background.R, G = config.Background.G, B = config.Background.B },
                Direction = config.Direction,
                FullColor = config.FullColor,
                Power = config.Power,
                Timer = config.Timer,
            };
        }
        return result;
    }

    private async Task<CustomLightBackup> ReadCustomLightAsync(DeviceCapabilities capabilities, CancellationToken cancellationToken)
    {
        var result = new CustomLightBackup();

        try
        {
            var numberRequest = new CommandRequest
            {
                Name = "customLightNumber",
                Packets = new[] { CreatePacket(CommandId.CustomStaticLight, (1, 0x20)) },
                Matcher = packet => packet.Length > 1
                    && packet[0] == (byte)CommandId.CustomStaticLight
                    && packet[1] != 0x80 && packet[1] != 0x81,
            };
            byte[] numberResponse = await _session.ExecuteAsync(numberRequest, cancellationToken).ConfigureAwait(false);
            result.RawNumberPacketHex = Packet.ToHexSpaced(numberResponse);
            if (CustomLightNumberParser.TryParseLayer(numberResponse, out int layer))
                result.CurrentLayer = layer;
        }
        catch (CommandTimeoutException)
        {
            // Layer hint is optional.
        }

        if (!capabilities.IsCustomLight)
            return result;

        foreach (int layer in new[] { 0, 1 })
        {
            byte layerByte = layer == 0 ? (byte)0x80 : (byte)0x81;
            var request = new CommandRequest
            {
                Name = "customLightLayer" + layer,
                Packets = new[] { CreatePacket(CommandId.CustomStaticLight, (1, layerByte)) },
                Matcher = packet => packet.Length > 3
                    && packet[0] == (byte)CommandId.CustomStaticLight
                    && packet[1] == layerByte,
            };
            IReadOnlyList<byte[]> pages = await _session.ExecuteCollectAsync(
                request,
                isLastPacket: packet => CustomLightParser.TryParsePage(packet, layerByte, out int page, out _)
                    && page == CustomLightParser.LastPage,
                idleTimeoutMs: _options.IdleTimeoutMs,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var layerBackup = new CustomLightLayerBackup
            {
                Layer = layer,
                PageCount = pages.Count,
                Complete = pages.Count >= CustomLightParser.LastPage + 1,
            };
            var colors = new List<ColorEntryBackup>();
            foreach (byte[] page in pages)
            {
                layerBackup.RawPagesHex.Add(Packet.ToHexSpaced(page));
                if (CustomLightParser.TryParsePage(page, layerByte, out _, out List<(int Index, RgbColor Color)> pageColors))
                {
                    foreach ((int index, RgbColor color) in pageColors)
                        colors.Add(new ColorEntryBackup { Index = index, R = color.R, G = color.G, B = color.B });
                }
            }
            layerBackup.Colors = colors.OrderBy(c => c.Index).ToList();
            result.Layers.Add(layerBackup);
        }
        return result;
    }

    private async Task<KeymapBackup> ReadKeymapAsync(CancellationToken cancellationToken)
    {
        return new KeymapBackup
        {
            Default = await ReadKeyLayerAsync("default", KeyMapParser.DefaultLayerByte, cancellationToken).ConfigureAwait(false),
            Fn = await ReadKeyLayerAsync("fn", KeyMapParser.FnLayerByte, cancellationToken).ConfigureAwait(false),
            FnEditable = await ReadFnEditableAsync(cancellationToken).ConfigureAwait(false),
        };
    }

    private async Task<KeyLayerBackup> ReadKeyLayerAsync(string name, byte layerByte, CancellationToken cancellationToken)
    {
        var request = new CommandRequest
        {
            Name = "keymap_" + name,
            Packets = new[] { CreatePacket(CommandId.KeyMap, (1, layerByte)) },
            Matcher = packet => packet.Length > 3
                && packet[0] == (byte)CommandId.KeyMap
                && packet[1] == layerByte,
        };
        IReadOnlyList<byte[]> pages = await _session.ExecuteCollectAsync(
            request,
            isLastPacket: packet => KeyMapParser.TryParsePage(packet, layerByte, out int page, out _)
                && page == KeyMapParser.LastPage,
            idleTimeoutMs: _options.IdleTimeoutMs,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var result = new KeyLayerBackup
        {
            Layer = name,
            PageCount = pages.Count,
            Complete = pages.Count >= KeyMapParser.PageCount,
        };
        var parsed = new List<List<KeyBinding>>();
        foreach (byte[] page in pages)
        {
            result.RawPagesHex.Add(Packet.ToHexSpaced(page));
            if (KeyMapParser.TryParsePage(page, layerByte, out _, out List<KeyBinding> keys))
                parsed.Add(keys);
        }
        result.Keys = KeyMapParser.Flatten(parsed)
            .Select(k => new KeyBindingBackup
            {
                Index = k.Index,
                Code1 = k.Code1,
                HidCode = k.HidCode,
                Code3 = k.Code3,
                Code4 = k.Code4,
            })
            .ToList();
        return result;
    }

    private async Task<FnEditableBackup> ReadFnEditableAsync(CancellationToken cancellationToken)
    {
        var result = new FnEditableBackup();
        byte[] response = await _session.ExecuteAsync(
            CommandRequest.Create("fnEditable", CommandId.FnKeyState), cancellationToken).ConfigureAwait(false);
        result.RawPacketHex = Packet.ToHexSpaced(response);
        if (KeyMapParser.TryParseFnEditable(response, out List<int> keys))
        {
            result.Received = true;
            result.Keys = keys;
        }
        return result;
    }

    private async Task<List<MacroSlotBackup>> ReadMacrosAsync(CancellationToken cancellationToken)
    {
        var result = new List<MacroSlotBackup>();
        bool abort = false;

        for (int slot = 0; slot < MacroParser.SlotCount && !abort; slot++)
        {
            byte slotByte = (byte)(0x80 + slot);
            var request = new CommandRequest
            {
                Name = "macroSlot" + slot,
                Packets = new[] { CreatePacket(CommandId.MacroData, (1, slotByte)) },
                Matcher = packet => packet.Length > 4
                    && packet[0] == (byte)CommandId.MacroData
                    && packet[1] == slotByte,
            };

            try
            {
                IReadOnlyList<byte[]> pages = await _session.ExecuteCollectAsync(
                    request,
                    isLastPacket: packet => packet.Length > 4
                        && packet[0] == (byte)CommandId.MacroData
                        && (((packet[2] << 8) | packet[3]) == MacroParser.PagesPerSlot - 1 || packet[4] == 0),
                    idleTimeoutMs: _options.IdleTimeoutMs,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                MacroSlotData data = MacroParser.Parse(slot, pages);
                result.Add(new MacroSlotBackup
                {
                    Slot = slot,
                    IsAssigned = data.IsAssigned,
                    IsCopy = data.IsCopy,
                    Index = data.Index,
                    Type = data.Type,
                    StepLength = data.StepLength,
                    Count = data.Count,
                    PageCount = pages.Count,
                    Steps = data.Steps.Select(s => new MacroStepBackup
                    {
                        KeyCode = s.KeyCode,
                        Type = s.Type,
                        State = s.State,
                        Delay = s.Delay,
                    }).ToList(),
                    RawDataHex = Packet.ToHex(data.RawData),
                    RawPagesHex = pages.Select(p => Packet.ToHexSpaced(p)).ToList(),
                });
            }
            catch (CommandTimeoutException)
            {
                result.Add(new MacroSlotBackup { Slot = slot, PageCount = 0 });
                if (slot == 0)
                    abort = true;
            }
        }
        return result;
    }

    private async Task<AdvancedKeysBackup> ReadAdvancedKeysAsync(CancellationToken cancellationToken)
    {
        var request = new CommandRequest
        {
            Name = "advancedKeys",
            Packets = new[] { CreatePacket(CommandId.AdvancedKeySet, (1, AdvancedKeyParser.LayerByte)) },
            Matcher = packet => packet.Length > 4
                && packet[0] == (byte)CommandId.AdvancedKeySet
                && packet[1] == AdvancedKeyParser.LayerByte,
        };
        IReadOnlyList<byte[]> pages = await _session.ExecuteCollectAsync(
            request,
            isLastPacket: packet => packet.Length > 3 && ((packet[2] << 8) | packet[3]) == AdvancedKeyParser.LastPage,
            idleTimeoutMs: _options.IdleTimeoutMs,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var result = new AdvancedKeysBackup { PageCount = pages.Count };
        var entries = new List<AdvancedKeyEntryBackup>();
        foreach (byte[] page in pages)
        {
            result.RawPagesHex.Add(Packet.ToHexSpaced(page));
            if (AdvancedKeyParser.TryParsePage(page, out _, out AdvancedKeyEntry? entry) && entry is not null)
                entries.Add(new AdvancedKeyEntryBackup { Index = entry.Index, TypeCode = entry.TypeCode });
        }
        result.Entries = entries.OrderBy(e => e.Index).ToList();
        return result;
    }

    private async Task<SocdBackup> ReadSocdAsync(DeviceCapabilities capabilities, CancellationToken cancellationToken)
    {
        var result = new SocdBackup();
        if (!capabilities.IsSocd)
            return result;

        var dataRequest = new CommandRequest
        {
            Name = "socdData",
            Packets = new[] { CreatePacket(CommandId.PrcsData, (1, 0x01)) },
            Matcher = packet => packet.Length > 4
                && packet[0] == (byte)CommandId.PrcsData
                && packet[1] == 0x01,
        };
        IReadOnlyList<byte[]> dataPages = await _session.ExecuteCollectAsync(
            dataRequest,
            isLastPacket: packet => packet.Length > 3
                && packet[0] == (byte)CommandId.PrcsData
                && packet[1] == 0x01
                && ((packet[2] << 8) | packet[3]) == SocdParser.LastPage,
            idleTimeoutMs: _options.IdleTimeoutMs,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        result.DataPageCount = dataPages.Count;
        result.Received = dataPages.Count > 0;
        var configs = new List<SocdConfigBackup>();
        foreach (byte[] page in dataPages)
        {
            result.RawDataPagesHex.Add(Packet.ToHexSpaced(page));
            if (SocdParser.TryParseDataPage(page, out _, out List<SocdConfig> pageConfigs))
            {
                foreach (SocdConfig c in pageConfigs)
                {
                    configs.Add(new SocdConfigBackup
                    {
                        Index = c.Index,
                        State = c.State,
                        Model = c.Model,
                        KeyCode1 = c.KeyCode1,
                        KeyCode2 = c.KeyCode2,
                    });
                }
            }
        }
        result.Configs = configs.OrderBy(c => c.Index).ToList();

        var powerRequest = new CommandRequest
        {
            Name = "socdPower",
            Packets = new[] { CreatePacket(CommandId.PrcsData, (1, 0x02)) },
            Matcher = packet => packet.Length > 1
                && packet[0] == (byte)CommandId.PrcsData
                && packet[1] == 0x02,
        };
        byte[] powerResponse = await _session.ExecuteAsync(powerRequest, cancellationToken).ConfigureAwait(false);
        result.RawPowerPacketHex = Packet.ToHexSpaced(powerResponse);
        if (SocdParser.TryParsePower(powerResponse, out SocdPowerInfo? power))
        {
            result.Power = new SocdPowerBackup
            {
                Power = power.Power,
                KeyCode1 = power.KeyCode1,
                KeyCode2 = power.KeyCode2,
            };
        }
        return result;
    }

    private async Task<AxisBackup> ReadAxisAsync(DeviceCapabilities capabilities, CancellationToken cancellationToken)
    {
        var result = new AxisBackup();
        if (!capabilities.IsMoreSwitch)
            return result;

        var request = new CommandRequest
        {
            Name = "axisSwitchTypes",
            Packets = new[] { CreatePacket(CommandId.SwitchTypeSet, (1, 0x02)) },
            Matcher = packet => packet.Length > 4
                && packet[0] == (byte)CommandId.SwitchTypeSet
                && packet[1] == 0x02,
        };
        IReadOnlyList<byte[]> pages = await _session.ExecuteCollectAsync(
            request,
            isLastPacket: packet => packet.Length > 3
                && packet[0] == (byte)CommandId.SwitchTypeSet
                && packet[1] == 0x02
                && ((packet[2] << 8) | packet[3]) == AxisParser.LastPage,
            idleTimeoutMs: _options.IdleTimeoutMs,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        result.PageCount = pages.Count;
        result.Received = pages.Count > 0;
        var entries = new List<AxisEntryBackup>();
        foreach (byte[] page in pages)
        {
            result.RawPagesHex.Add(Packet.ToHexSpaced(page));
            if (AxisParser.TryParsePage(page, out _, out List<AxisSwitch> pageEntries))
            {
                foreach (AxisSwitch e in pageEntries)
                    entries.Add(new AxisEntryBackup { Index = e.Index, Switch = e.Switch });
            }
        }
        result.Entries = entries.OrderBy(e => e.Index).ToList();
        return result;
    }

    private async Task<DeadBandBackup> ReadDeadBandAsync(DeviceCapabilities capabilities, CancellationToken cancellationToken)
    {
        var result = new DeadBandBackup();
        if (!capabilities.IsDeadBand)
            return result;

        var request = new CommandRequest
        {
            Name = "deadBand",
            Packets = new[] { CreatePacket(CommandId.DeadBand, (1, 0x00)) },
            Matcher = packet => packet.Length > 4
                && packet[0] == (byte)CommandId.DeadBand
                && packet[1] == 0x00,
        };
        IReadOnlyList<byte[]> pages = await _session.ExecuteCollectAsync(
            request,
            isLastPacket: packet => packet.Length > 3
                && packet[0] == (byte)CommandId.DeadBand
                && packet[1] == 0x00
                && ((packet[2] << 8) | packet[3]) == DeadBandParser.LastPage,
            idleTimeoutMs: _options.IdleTimeoutMs,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        result.PageCount = pages.Count;
        result.Received = pages.Count > 0;
        var entries = new List<DeadBandEntryBackup>();
        foreach (byte[] page in pages)
        {
            result.RawPagesHex.Add(Packet.ToHexSpaced(page));
            if (DeadBandParser.TryParsePage(page, out _, out List<DeadBandEntry> pageEntries))
            {
                foreach (DeadBandEntry e in pageEntries)
                    entries.Add(new DeadBandEntryBackup { Index = e.Index, Top = e.Top, Bottom = e.Bottom });
            }
        }
        result.Entries = entries.OrderBy(e => e.Index).ToList();
        return result;
    }

    private async Task<TriggersBackup> ReadTriggersAsync(DeviceCapabilities capabilities, CancellationToken cancellationToken)
    {
        var result = new TriggersBackup();

        var configRequest = new CommandRequest
        {
            Name = "triggerConfig",
            Packets = new[] { CreatePacket(CommandId.Magnetic, (4, 0x18), (5, 0x04)) },
            Matcher = packet => packet.Length > 5
                && packet[0] == (byte)CommandId.Magnetic
                && packet[5] == 0x04,
        };
        byte[] configResponse = await _session.ExecuteAsync(configRequest, cancellationToken).ConfigureAwait(false);
        result.RawConfigPacketHex = Packet.ToHexSpaced(configResponse);
        if (TriggerParser.TryParseConfig(configResponse, capabilities.IsHighPrecision, out TriggerConfigData? config))
        {
            result.Config = new TriggerConfigBackup
            {
                TriggerUnitRaw = config.TriggerUnitRaw,
                MaxTriggerTravelRaw = config.MaxTriggerTravelRaw,
                MinTriggerTravelRaw = config.MinTriggerTravelRaw,
                TriggerUnit = config.TriggerUnit,
                MinTravel = config.MinTravel,
                MaxTravel = config.MaxTravel,
            };
        }

        if (!_options.IncludeTriggers)
            return result;

        int successes = 0;
        int failures = 0;
        bool abort = false;
        var keys = new List<TriggerKeyBackup>();

        for (int row = 0; row < 6 && !abort; row++)
        {
            for (int col = 0; col < 22 && !abort; col++)
            {
                var request = new CommandRequest
                {
                    Name = "triggerKey_r" + row + "c" + col,
                    Packets = new[]
                    {
                        CreatePacket(CommandId.Magnetic, (4, 0x18), (5, 0x05), (6, (byte)row), (7, (byte)col)),
                    },
                    Matcher = packet => packet.Length > 5
                        && packet[0] == (byte)CommandId.Magnetic
                        && packet[5] == 0x05,
                    TimeoutMs = _options.TriggerKeyTimeoutMs,
                    Retries = 1,
                };
                try
                {
                    byte[] response = await _session.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
                    successes++;
                    if (TriggerParser.TryParseKeyData(response, out TriggerKeyData? data))
                    {
                        keys.Add(new TriggerKeyBackup
                        {
                            Index = row * 22 + col,
                            Row = row,
                            Col = col,
                            Mode = data.Mode,
                            Travel = data.Travel,
                            Interval1 = data.Interval1,
                            Interval2 = data.Interval2,
                        });
                    }
                }
                catch (CommandTimeoutException)
                {
                    failures++;
                    if (successes == 0 && failures >= 3)
                    {
                        result.AbortedEarly = true;
                        abort = true;
                    }
                }
            }
        }

        result.Keys = keys.OrderBy(k => k.Index).ToList();
        result.KeyCount = result.Keys.Count;
        result.FailedCount = failures;
        return result;
    }

    private async Task<SettingsBackup> ReadSettingsAsync(DeviceCapabilities capabilities, CancellationToken cancellationToken)
    {
        var result = new SettingsBackup
        {
            Locks = new LockFlagsBackup
            {
                LockWin = capabilities.LockWin,
                LockShiftTab = capabilities.LockShiftTab,
                LockAltF4 = capabilities.LockAltF4,
                LockAltTab = capabilities.LockAltTab,
                SuperPerformanceMode = capabilities.IsSuperPerformanceMode,
                SupportsSuperPerformance = capabilities.IsSupportSuperPerformance,
                Is6KeyMode = capabilities.Is6KeyMode,
            },
            GamePadMode = _descriptor is null ? null : SettingsService.GamePadModeFromProductId(_descriptor.ProductId),
        };

        if (capabilities.IsPollRate)
        {
            var request = new CommandRequest
            {
                Name = "pollRate",
                Packets = new[] { CreatePacket(CommandId.Magnetic, (4, 0x01), (5, 0x09)) },
                Matcher = packet => packet.Length > 6
                    && packet[0] == (byte)CommandId.Magnetic
                    && packet[5] == 0x09,
            };
            byte[] response = await _session.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
            result.RawPollRatePacketHex = Packet.ToHexSpaced(response);
            if (PollRateParser.TryParse(response, out PollRateInfo? info))
            {
                result.PollRate = info.Rate;
                result.PollRateHz = info.FrequencyHz;
            }
        }

        try
        {
            var request = new CommandRequest
            {
                Name = "sleepTimer",
                Packets = new[] { CreatePacket(CommandId.DeviceSettings, (1, 0x02)) },
                Matcher = packet => packet.Length > 1 && packet[0] == (byte)CommandId.DeviceSettings,
                TimeoutMs = 300,
                Retries = 0,
            };
            byte[] response = await _session.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
            result.RawSleepTimerPacketHex = Packet.ToHexSpaced(response);
            if (SleepTimerParser.TryParse(response, out SleepTimerInfo? timer))
            {
                result.SleepTimer = new SleepTimerBackup
                {
                    SleepSeconds = timer.SleepSeconds,
                    StandbySeconds = timer.StandbySeconds,
                };
            }
        }
        catch (CommandTimeoutException)
        {
            // Sleep timer is only reported in wireless modes on the C80.
        }

        return result;
    }

    private static byte[] CreatePacket(CommandId command, params (int Index, byte Value)[] fields)
    {
        byte[] packet = Packet.Create(command);
        foreach ((int index, byte value) in fields)
            packet[index] = value;
        return packet;
    }

    private static string FormatMode(DeviceStatus status) => status.RawMode switch
    {
        0x00 => "USB",
        0x01 => "Bluetooth",
        0x02 => "2.4 GHz",
        _ => $"0x{status.RawMode:X2}",
    };

    private static string GetToolVersion()
    {
        Version? version = typeof(ConfigReader).Assembly.GetName().Version;
        return version is null ? "0.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
    }
}
