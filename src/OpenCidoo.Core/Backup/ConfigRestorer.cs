using OpenCidoo.Core.Commands;
using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.Core.Backup;

public enum RestoreStatus
{
    Restored,
    Verified,
    Mismatch,
    Skipped,
}

public sealed record RestoreSectionResult(string Section, RestoreStatus Status, string Detail);

public sealed record RestoreResult(IReadOnlyList<RestoreSectionResult> Sections)
{
    public bool AllOk => Sections.All(s => s.Status is RestoreStatus.Restored or RestoreStatus.Verified or RestoreStatus.Skipped);
}

public sealed class RestoreOptions
{
    public bool RestoreLighting { get; init; } = true;
    public bool RestoreKeymap { get; init; } = true;
    public bool RestoreMacros { get; init; } = true;
    public bool RestoreSocd { get; init; } = true;
    public bool RestoreAxis { get; init; } = true;
    public bool RestoreDeadBand { get; init; } = true;
    public bool RestoreTriggers { get; init; } = true;
    public bool RestoreSettings { get; init; } = true;
}

/// <summary>
/// Writes a <see cref="DeviceBackup"/> back to the keyboard section by section, verifying each
/// section by reading it back. Read-only data (product info, serial, fn-editable mask, advanced
/// key reads, trigger limits) is not written.
/// </summary>
public sealed class ConfigRestorer
{
    private readonly DeviceSession _session;
    private readonly RestoreOptions _options;

    public ConfigRestorer(DeviceSession session, RestoreOptions? options = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _options = options ?? new RestoreOptions();
    }

    public async Task<RestoreResult> RestoreAllAsync(DeviceBackup backup, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(backup);
        var sections = new List<RestoreSectionResult>();

        if (_options.RestoreLighting)
            sections.Add(await RestoreLightingAsync(backup.Lighting, cancellationToken).ConfigureAwait(false));
        if (_options.RestoreKeymap)
            sections.Add(await RestoreKeymapAsync(backup.Keymap, cancellationToken).ConfigureAwait(false));
        if (_options.RestoreMacros)
            sections.Add(await RestoreMacrosAsync(backup.Macros, cancellationToken).ConfigureAwait(false));
        if (_options.RestoreSocd)
            sections.Add(await RestoreSocdAsync(backup.Socd, cancellationToken).ConfigureAwait(false));
        if (_options.RestoreAxis)
            sections.Add(await RestoreAxisAsync(backup.Axis, cancellationToken).ConfigureAwait(false));
        if (_options.RestoreDeadBand)
            sections.Add(await RestoreDeadBandAsync(backup.DeadBand, cancellationToken).ConfigureAwait(false));
        if (_options.RestoreTriggers)
            sections.Add(await RestoreTriggersAsync(backup.Triggers, cancellationToken).ConfigureAwait(false));
        if (_options.RestoreSettings)
            sections.Add(await RestoreSettingsAsync(backup.Settings, cancellationToken).ConfigureAwait(false));

        return new RestoreResult(sections);
    }

    private async Task<RestoreSectionResult> RestoreLightingAsync(LightingBackup lighting, CancellationToken ct)
    {
        var problems = new List<string>();
        bool didAnything = false;
        var service = new LightingService(_session);

        // Custom per-key colours first: writing them switches the main light to mode 10,
        // so the main/side effect configs are restored afterwards.
        foreach (CustomLightLayerBackup layer in lighting.CustomLight.Layers.OrderBy(l => l.Layer))
        {
            if (layer.Layer is not (0 or 1) || layer.Colors.Count == 0)
                continue;
            var colors = new RgbColor[CustomLightLayerState.KeyCount];
            foreach (ColorEntryBackup entry in layer.Colors)
            {
                if (entry.Index >= 0 && entry.Index < colors.Length)
                    colors[entry.Index] = new RgbColor((byte)Math.Clamp(entry.R, 0, 255), (byte)Math.Clamp(entry.G, 0, 255), (byte)Math.Clamp(entry.B, 0, 255));
            }
            didAnything = true;
            await service.SetCustomLightAsync(layer.Layer, CustomLightLayerState.SerializeColors(colors), ct).ConfigureAwait(false);
            await Task.Delay(60, ct).ConfigureAwait(false);
            CustomLightLayerState after = await service.GetCustomLightAsync(layer.Layer, ct).ConfigureAwait(false);
            if (!after.Colors.SequenceEqual(colors))
                problems.Add($"custom light L{layer.Layer} read-back differs");
        }

        if (lighting.Main.ConfigReceived && lighting.Main.Config is not null)
        {
            LightConfig config = ToLightConfig(lighting.Main.Config);
            didAnything = true;
            await service.SetConfigAsync(config, side: false, ct).ConfigureAwait(false);
            await Task.Delay(80, ct).ConfigureAwait(false);
            LightConfig after = await service.GetConfigAsync(side: false, ct).ConfigureAwait(false);
            if (after != config)
                problems.Add("main light config read-back differs");
        }
        if (lighting.Side.ConfigReceived && lighting.Side.Config is not null)
        {
            LightConfig config = ToLightConfig(lighting.Side.Config);
            didAnything = true;
            await service.SetConfigAsync(config, side: true, ct).ConfigureAwait(false);
            await Task.Delay(80, ct).ConfigureAwait(false);
            LightConfig after = await service.GetConfigAsync(side: true, ct).ConfigureAwait(false);
            if (after != config)
                problems.Add("side light config read-back differs");
        }

        if (!didAnything)
            return new RestoreSectionResult("lighting", RestoreStatus.Skipped, "no lighting data in backup");
        return problems.Count == 0
            ? new RestoreSectionResult("lighting", RestoreStatus.Verified, "lighting restored and read back")
            : new RestoreSectionResult("lighting", RestoreStatus.Mismatch, string.Join("; ", problems));
    }

    private static LightConfig ToLightConfig(LightConfigBackup config) => new()
    {
        Mode = (byte)Math.Clamp(config.Mode, 0, 255),
        Brightness = (byte)Math.Clamp(config.Brightness, 0, 255),
        Speed = (byte)Math.Clamp(config.Speed, 0, 255),
        Foreground = new RgbColor((byte)Math.Clamp(config.Foreground.R, 0, 255), (byte)Math.Clamp(config.Foreground.G, 0, 255), (byte)Math.Clamp(config.Foreground.B, 0, 255)),
        Background = new RgbColor((byte)Math.Clamp(config.Background.R, 0, 255), (byte)Math.Clamp(config.Background.G, 0, 255), (byte)Math.Clamp(config.Background.B, 0, 255)),
        Direction = (byte)Math.Clamp(config.Direction, 0, 255),
        FullColor = (byte)Math.Clamp(config.FullColor, 0, 255),
        Power = (byte)Math.Clamp(config.Power, 0, 255),
        Timer = (byte)Math.Clamp(config.Timer, 0, 255),
    };

    private async Task<RestoreSectionResult> RestoreKeymapAsync(KeymapBackup keymap, CancellationToken ct)
    {
        var problems = new List<string>();
        bool didAnything = false;
        var service = new KeymapService(_session);

        foreach ((bool fn, KeyLayerBackup layer) in new[] { (false, keymap.Default), (true, keymap.Fn) })
        {
            if (layer.Keys.Count == 0)
                continue;
            didAnything = true;
            var bindings = layer.Keys.Select(k => new KeyBinding
            {
                Index = k.Index,
                Code1 = (byte)Math.Clamp(k.Code1, 0, 255),
                HidCode = (byte)Math.Clamp(k.HidCode, 0, 255),
                Code3 = (byte)Math.Clamp(k.Code3, 0, 255),
                Code4 = (byte)Math.Clamp(k.Code4, 0, 255),
            }).ToList();
            byte[] data = KeyMapPackets.SerializeLayer(bindings);
            await service.WriteLayerAsync(fn, data, waitForStoring: true, ct).ConfigureAwait(false);
            await Task.Delay(100, ct).ConfigureAwait(false);
            KeyLayerState after = await service.GetLayerAsync(fn, ct).ConfigureAwait(false);
            if (!after.Data.AsSpan().SequenceEqual(data))
                problems.Add($"{(fn ? "Fn" : "default")} layer read-back differs");
        }

        if (!didAnything)
            return new RestoreSectionResult("keymap", RestoreStatus.Skipped, "no keymap data in backup");
        return problems.Count == 0
            ? new RestoreSectionResult("keymap", RestoreStatus.Verified, "keymap layers restored and read back")
            : new RestoreSectionResult("keymap", RestoreStatus.Mismatch, string.Join("; ", problems));
    }

    private async Task<RestoreSectionResult> RestoreMacrosAsync(IReadOnlyList<MacroSlotBackup> macros, CancellationToken ct)
    {
        if (macros.Count == 0)
            return new RestoreSectionResult("macros", RestoreStatus.Skipped, "no macro data in backup");

        var problems = new List<string>();
        var service = new MacroService(_session);
        var written = new List<(int Slot, byte[] Raw)>();
        foreach (MacroSlotBackup slot in macros.OrderBy(m => m.Slot))
        {
            if (slot.Slot is < 0 or >= MacroPackets.SlotCount || string.IsNullOrWhiteSpace(slot.RawDataHex))
                continue;
            byte[] raw = Packet.FromHex(slot.RawDataHex);
            if (raw.Length != MacroPackets.SlotSize)
            {
                problems.Add($"slot {slot.Slot}: rawDataHex is {raw.Length} bytes");
                continue;
            }
            await service.WriteSlotAsync(slot.Slot, raw, ct).ConfigureAwait(false);
            written.Add((slot.Slot, raw));
        }
        await Task.Delay(120, ct).ConfigureAwait(false);
        foreach ((int slot, byte[] raw) in written)
        {
            MacroSlotData after = await service.GetSlotAsync(slot, ct).ConfigureAwait(false);
            if (!after.RawData.AsSpan().SequenceEqual(raw))
                problems.Add($"slot {slot} read-back differs");
        }

        if (written.Count == 0)
            return new RestoreSectionResult("macros", RestoreStatus.Skipped, "no macro slots with raw data in backup");
        return problems.Count == 0
            ? new RestoreSectionResult("macros", RestoreStatus.Verified, $"{written.Count} macro slot(s) restored and read back")
            : new RestoreSectionResult("macros", RestoreStatus.Mismatch, string.Join("; ", problems));
    }

    private async Task<RestoreSectionResult> RestoreSocdAsync(SocdBackup socd, CancellationToken ct)
    {
        if (!socd.Received && socd.Power is null && socd.Configs.Count == 0)
            return new RestoreSectionResult("socd", RestoreStatus.Skipped, "no SOCD data in backup");

        var problems = new List<string>();
        var service = new MagneticService(_session);
        var configs = socd.Configs.Select(c => new SocdConfig
        {
            Index = c.Index,
            State = (byte)Math.Clamp(c.State, 0, 255),
            Model = (byte)Math.Clamp(c.Model, 0, 255),
            KeyCode1 = (byte)Math.Clamp(c.KeyCode1, 0, 255),
            KeyCode2 = (byte)Math.Clamp(c.KeyCode2, 0, 255),
        }).ToList();

        if (socd.Received || configs.Count > 0)
            await service.SetSocdDataAsync(configs, ct).ConfigureAwait(false);
        if (socd.Power is not null)
            await service.SetSocdPowerAsync(socd.Power.Power, ct).ConfigureAwait(false);
        await Task.Delay(120, ct).ConfigureAwait(false);

        (List<SocdConfig> afterConfigs, SocdPowerInfo? afterPower) = await service.GetSocdAsync(ct).ConfigureAwait(false);
        if (socd.Received || configs.Count > 0)
        {
            bool configsOk = afterConfigs.Count == configs.Count && configs.All(e =>
                afterConfigs.Any(a => a.Index == e.Index && a.State == e.State && a.Model == e.Model && a.KeyCode1 == e.KeyCode1 && a.KeyCode2 == e.KeyCode2));
            if (!configsOk)
                problems.Add("SOCD configs read-back differs");
        }
        if (socd.Power is not null && (afterPower is null || afterPower.Power != socd.Power.Power))
            problems.Add("SOCD power read-back differs");

        return problems.Count == 0
            ? new RestoreSectionResult("socd", RestoreStatus.Verified, "SOCD restored and read back")
            : new RestoreSectionResult("socd", RestoreStatus.Mismatch, string.Join("; ", problems));
    }

    private async Task<RestoreSectionResult> RestoreAxisAsync(AxisBackup axis, CancellationToken ct)
    {
        if (!axis.Received && axis.Entries.Count == 0)
            return new RestoreSectionResult("axis", RestoreStatus.Skipped, "no switch types in backup");

        var service = new MagneticService(_session);
        var bytes = new byte[AxisPackets.KeyCount];
        foreach (AxisEntryBackup entry in axis.Entries)
        {
            if (entry.Index >= 0 && entry.Index < bytes.Length)
                bytes[entry.Index] = (byte)Math.Clamp(entry.Switch, 0, 255);
        }
        await service.SetAxisAsync(bytes, ct).ConfigureAwait(false);
        await Task.Delay(120, ct).ConfigureAwait(false);
        List<AxisSwitch> after = await service.GetAxisAsync(ct).ConfigureAwait(false);
        var readBack = new byte[AxisPackets.KeyCount];
        foreach (AxisSwitch entry in after)
        {
            if (entry.Index >= 0 && entry.Index < readBack.Length)
                readBack[entry.Index] = entry.Switch;
        }
        return readBack.AsSpan().SequenceEqual(bytes)
            ? new RestoreSectionResult("axis", RestoreStatus.Verified, "switch types restored and read back")
            : new RestoreSectionResult("axis", RestoreStatus.Mismatch, "switch type read-back differs (the firmware may normalise switch codes)");
    }

    private async Task<RestoreSectionResult> RestoreDeadBandAsync(DeadBandBackup deadBand, CancellationToken ct)
    {
        if (!deadBand.Received && deadBand.Entries.Count == 0)
            return new RestoreSectionResult("deadband", RestoreStatus.Skipped, "no dead band data in backup");

        var service = new MagneticService(_session);
        var entries = deadBand.Entries.Select(e => new DeadBandEntry
        {
            Index = e.Index,
            Top = (byte)Math.Clamp(e.Top, 0, 255),
            Bottom = (byte)Math.Clamp(e.Bottom, 0, 255),
        }).ToList();
        byte[] bytes = MagneticService.BuildDeadBandBytes(entries);
        await service.SetDeadBandAsync(bytes, ct).ConfigureAwait(false);
        await Task.Delay(120, ct).ConfigureAwait(false);
        List<DeadBandEntry> after = await service.GetDeadBandAsync(ct).ConfigureAwait(false);
        byte[] readBack = MagneticService.BuildDeadBandBytes(after);
        return readBack.AsSpan().SequenceEqual(bytes)
            ? new RestoreSectionResult("deadband", RestoreStatus.Verified, "dead band restored and read back")
            : new RestoreSectionResult("deadband", RestoreStatus.Mismatch, "dead band read-back differs");
    }

    private async Task<RestoreSectionResult> RestoreTriggersAsync(TriggersBackup triggers, CancellationToken ct)
    {
        if (triggers.Keys.Count == 0)
            return new RestoreSectionResult("triggers", RestoreStatus.Skipped, "no per-key trigger data in backup");

        var service = new MagneticService(_session);
        var keys = triggers.Keys.Select(k => new TriggerKeyData
        {
            Index = k.Index,
            Row = k.Index / TriggerPackets.Columns,
            Col = k.Index % TriggerPackets.Columns,
            Mode = (byte)Math.Clamp(k.Mode, 0, 255),
            Travel = Math.Clamp(k.Travel, 0, 0xFFFF),
            Interval1 = Math.Clamp(k.Interval1, 0, 0xFFFF),
            Interval2 = Math.Clamp(k.Interval2, 0, 0xFFFF),
        }).ToList();
        await service.SetTriggersAsync(keys, ct).ConfigureAwait(false);
        await Task.Delay(120, ct).ConfigureAwait(false);

        int mismatches = 0;
        foreach (TriggerKeyData expected in keys)
        {
            TriggerKeyData actual = await service.GetTriggerKeyAsync(expected.Index, cancellationToken: ct).ConfigureAwait(false);
            if (actual.Mode != expected.Mode || actual.Travel != expected.Travel
                || actual.Interval1 != expected.Interval1 || actual.Interval2 != expected.Interval2)
                mismatches++;
        }
        return mismatches == 0
            ? new RestoreSectionResult("triggers", RestoreStatus.Verified, $"{keys.Count} trigger slot(s) restored and read back")
            : new RestoreSectionResult("triggers", RestoreStatus.Mismatch, $"{mismatches} of {keys.Count} trigger slot(s) read back differently");
    }

    private async Task<RestoreSectionResult> RestoreSettingsAsync(SettingsBackup settings, CancellationToken ct)
    {
        var problems = new List<string>();
        var notes = new List<string>();
        bool didAnything = false;
        var service = new SettingsService(_session);

        LockFlags flags = new()
        {
            LockWin = settings.Locks.LockWin,
            LockShiftTab = settings.Locks.LockShiftTab,
            LockAltF4 = settings.Locks.LockAltF4,
            LockAltTab = settings.Locks.LockAltTab,
            SuperPerformance = settings.Locks.SuperPerformanceMode,
            Is6Key = settings.Locks.Is6KeyMode,
        };
        didAnything = true;
        await service.SetLockFlagsAsync(flags, ct).ConfigureAwait(false);
        await Task.Delay(120, ct).ConfigureAwait(false);
        DeviceStatus status = await _session.GetDeviceStatusAsync(ct).ConfigureAwait(false);
        LockFlags readFlags = SettingsService.LockFlagsFromCapabilities(status.Capabilities);
        if (readFlags != flags)
            problems.Add("lock flags read-back differs");

        if (settings.GamePadMode is int gamepadMode)
        {
            await service.SetGamePadModeAsync((byte)Math.Clamp(gamepadMode, 0, 255), ct).ConfigureAwait(false);
            notes.Add("gamepad mode sent (not readable)");
        }

        if (settings.SleepTimer is not null)
        {
            await service.SetSleepTimerAsync(settings.SleepTimer.SleepSeconds, settings.SleepTimer.StandbySeconds, ct).ConfigureAwait(false);
            notes.Add("sleep timer sent (unverified over USB)");
        }

        if (settings.PollRate is int pollRate)
        {
            PollRateInfo before = await service.GetPollRateAsync(ct).ConfigureAwait(false);
            if (before.Rate != pollRate)
            {
                await service.SetPollRateAsync((byte)Math.Clamp(pollRate, 0, 255), ct).ConfigureAwait(false);
                await Task.Delay(200, ct).ConfigureAwait(false);
                PollRateInfo after = await service.GetPollRateAsync(ct).ConfigureAwait(false);
                if (after.Rate != pollRate)
                    problems.Add($"poll rate read-back is {after.Rate}, expected {pollRate}");
            }
        }

        if (!didAnything)
            return new RestoreSectionResult("settings", RestoreStatus.Skipped, "no settings in backup");
        if (problems.Count > 0)
            return new RestoreSectionResult("settings", RestoreStatus.Mismatch, string.Join("; ", problems));
        string detail = notes.Count == 0 ? "settings restored and read back" : "settings restored (" + string.Join("; ", notes) + ")";
        return new RestoreSectionResult("settings", RestoreStatus.Verified, detail);
    }
}
