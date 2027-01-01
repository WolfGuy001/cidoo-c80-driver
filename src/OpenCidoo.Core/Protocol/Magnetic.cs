using System.Diagnostics.CodeAnalysis;

namespace OpenCidoo.Core.Protocol;

public sealed record SocdConfig
{
    public required int Index { get; init; }
    public required byte State { get; init; }
    public required byte Model { get; init; }
    public required byte KeyCode1 { get; init; }
    public required byte KeyCode2 { get; init; }
}

public sealed record SocdPowerInfo
{
    public required bool Power { get; init; }
    public required byte KeyCode1 { get; init; }
    public required byte KeyCode2 { get; init; }
}

public sealed record AxisSwitch
{
    public required int Index { get; init; }
    public required byte Switch { get; init; }
}

public sealed record DeadBandEntry
{
    public required int Index { get; init; }
    public required byte Top { get; init; }
    public required byte Bottom { get; init; }
}

public sealed record TriggerConfigData
{
    public required byte TriggerUnitRaw { get; init; }
    public required int MaxTriggerTravelRaw { get; init; }
    public required int MinTriggerTravelRaw { get; init; }
    public required double TriggerUnit { get; init; }
    public required double MinTravel { get; init; }
    public required double MaxTravel { get; init; }
    public required byte[] Raw { get; init; }
}

public sealed record TriggerKeyData
{
    public required int Index { get; init; }
    public required int Row { get; init; }
    public required int Col { get; init; }
    public required byte Mode { get; init; }
    public required int Travel { get; init; }
    public required int Interval1 { get; init; }
    public required int Interval2 { get; init; }
}

public sealed record AdvancedKeyEntry
{
    public required int Index { get; init; }
    public required byte TypeCode { get; init; }
}

public sealed record PollRateInfo
{
    public required byte Rate { get; init; }
    public required int FrequencyHz { get; init; }
}

public sealed record SleepTimerInfo
{
    public required int SleepSeconds { get; init; }
    public required int StandbySeconds { get; init; }
}

public static class SocdParser
{
    public const int EntriesPerPage = 10;
    public const int LastPage = 1;

    /// <summary>0x24 sub 0x01: two pages of 10 entries x 4 bytes (state, model, key1, key2).</summary>
    public static bool TryParseDataPage(ReadOnlySpan<byte> packet, out int page, out List<SocdConfig> configs)
    {
        page = -1;
        configs = new List<SocdConfig>();
        if (packet.Length < 5 || packet[0] != (byte)CommandId.PrcsData || packet[1] != 0x01)
            return false;

        page = (packet[2] << 8) | packet[3];
        int length = Math.Min((int)packet[4], packet.Length - 5);
        ReadOnlySpan<byte> payload = packet.Slice(5, length);
        int entries = Math.Min(EntriesPerPage, payload.Length / 4);
        for (int i = 0; i < entries; i++)
        {
            int o = i * 4;
            byte state = payload[o];
            byte model = payload[o + 1];
            byte key1 = payload[o + 2];
            byte key2 = payload[o + 3];
            if (state == 0 || (state == 0x07 && model == 0xFF && key1 == 0xFF && key2 == 0xFF))
                continue;
            configs.Add(new SocdConfig
            {
                Index = page * EntriesPerPage + i,
                State = state,
                Model = model,
                KeyCode1 = key1,
                KeyCode2 = key2,
            });
        }
        return true;
    }

    /// <summary>0x24 sub 0x02: payload[0] = power, payload[4..5] = key codes.</summary>
    public static bool TryParsePower(ReadOnlySpan<byte> packet, [NotNullWhen(true)] out SocdPowerInfo? power)
    {
        power = null;
        if (packet.Length < 11 || packet[0] != (byte)CommandId.PrcsData || packet[1] != 0x02)
            return false;

        int length = packet[4];
        if (length < 6 || 5 + length > packet.Length)
            return false;

        power = new SocdPowerInfo
        {
            Power = packet[5] == 0x01,
            KeyCode1 = packet[9],
            KeyCode2 = packet[10],
        };
        return true;
    }
}

public static class AxisParser
{
    public const int KeysPerPage = 0x3A; // 58
    public const int LastPage = 2;

    /// <summary>0x25 sub 0x02: [4]=count, values at [5..5+count), index = page * 58 + i.</summary>
    public static bool TryParsePage(ReadOnlySpan<byte> packet, out int page, out List<AxisSwitch> entries)
    {
        page = -1;
        entries = new List<AxisSwitch>();
        if (packet.Length < 5 || packet[0] != (byte)CommandId.SwitchTypeSet || packet[1] != 0x02)
            return false;

        page = (packet[2] << 8) | packet[3];
        int count = packet[4];
        if (5 + count > packet.Length)
            return false;

        for (int i = 0; i < count; i++)
        {
            entries.Add(new AxisSwitch
            {
                Index = page * KeysPerPage + i,
                Switch = packet[5 + i],
            });
        }
        return true;
    }
}

public static class DeadBandParser
{
    public const int EntriesPerPage = 0x1D; // 29
    public const int LastPage = 4;
    public const int MaxKeys = 0x84; // 132

    /// <summary>0x26 sub 0x00: [4]=count, entries of (top, bottom) bytes; index = page * 29 + i.</summary>
    public static bool TryParsePage(ReadOnlySpan<byte> packet, out int page, out List<DeadBandEntry> entries)
    {
        page = -1;
        entries = new List<DeadBandEntry>();
        if (packet.Length < 5 || packet[0] != (byte)CommandId.DeadBand || packet[1] != 0x00)
            return false;

        page = (packet[2] << 8) | packet[3];
        int length = Math.Min((int)packet[4], packet.Length - 5);
        for (int i = 0; i < EntriesPerPage; i++)
        {
            int index = page * EntriesPerPage + i;
            if (index >= MaxKeys || i * 2 + 1 >= length)
                break;
            entries.Add(new DeadBandEntry
            {
                Index = index,
                Top = packet[5 + i * 2],
                Bottom = packet[5 + i * 2 + 1],
            });
        }
        return true;
    }
}

public static class AdvancedKeyParser
{
    public const byte LayerByte = 0x80;
    public const int LastPage = 0x27; // 39

    /// <summary>0x22 with [1]=0x80: 40 pages; [5] = type code (1..6 when the slot is in use).</summary>
    public static bool TryParsePage(ReadOnlySpan<byte> packet, out int page, out AdvancedKeyEntry? entry)
    {
        page = -1;
        entry = null;
        if (packet.Length < 6 || packet[0] != (byte)CommandId.AdvancedKeySet || packet[1] != LayerByte)
            return false;

        page = (packet[2] << 8) | packet[3];
        byte typeCode = packet[5];
        if (typeCode is >= 0x01 and <= 0x06)
            entry = new AdvancedKeyEntry { Index = page, TypeCode = typeCode };
        return true;
    }
}

public static class TriggerParser
{
    /// <summary>0x21 [4]=0x18 [5]=0x04: global travel limits and unit.</summary>
    public static bool TryParseConfig(
        ReadOnlySpan<byte> packet, bool highPrecision, [NotNullWhen(true)] out TriggerConfigData? config)
    {
        config = null;
        if (packet.Length < 12 || packet[0] != (byte)CommandId.Magnetic || packet[5] != 0x04)
            return false;

        byte unitRaw = packet[7] == 0 ? (byte)10 : packet[7];
        int maxRaw = (packet[9] << 8) | packet[6];
        int minRaw = packet[10];
        double denominator = highPrecision ? 1000.0 : 100.0;
        double unit = unitRaw / denominator;
        config = new TriggerConfigData
        {
            TriggerUnitRaw = unitRaw,
            MaxTriggerTravelRaw = maxRaw,
            MinTriggerTravelRaw = minRaw,
            TriggerUnit = unit,
            MinTravel = minRaw * unit,
            MaxTravel = maxRaw * unit,
            Raw = packet.ToArray(),
        };
        return true;
    }

    /// <summary>
    /// Unsolicited trigger-test event: 0x21 with packet[5]=0x01, row at [6], col at [7],
    /// travel at [8..9] (little-endian). Index = row * 22 + col.
    /// </summary>
    public static bool TryParseTriggerEvent(ReadOnlySpan<byte> packet, out TriggerKeyData? data)
    {
        data = null;
        if (packet.Length < 10 || packet[0] != (byte)CommandId.Magnetic || packet[5] != 0x01)
            return false;

        int row = packet[6];
        int col = packet[7];
        data = new TriggerKeyData
        {
            Index = row * 22 + col,
            Row = row,
            Col = col,
            Mode = 0,
            Travel = (packet[9] << 8) | packet[8],
            Interval1 = 0,
            Interval2 = 0,
        };
        return true;
    }

    /// <summary>0x21 [4]=0x18 [5]=0x05 [6]=row [7]=col: per-key trigger settings.</summary>
    public static bool TryParseKeyData(ReadOnlySpan<byte> packet, [NotNullWhen(true)] out TriggerKeyData? data)
    {
        data = null;
        if (packet.Length < 17 || packet[0] != (byte)CommandId.Magnetic || packet[5] != 0x05)
            return false;

        int row = packet[15];
        int col = packet[16];
        data = new TriggerKeyData
        {
            Index = row * 22 + col,
            Row = row,
            Col = col,
            Mode = packet[6],
            Travel = (packet[11] << 8) | packet[7],
            Interval1 = (packet[13] << 8) | packet[9],
            Interval2 = (packet[14] << 8) | packet[10],
        };
        return true;
    }
}

public static class PollRateParser
{
    /// <summary>0x21 [4]=0x01 [5]=0x09: rate code at packet[6].</summary>
    public static bool TryParse(ReadOnlySpan<byte> packet, [NotNullWhen(true)] out PollRateInfo? info)
    {
        info = null;
        if (packet.Length < 7 || packet[0] != (byte)CommandId.Magnetic || packet[5] != 0x09)
            return false;

        byte rate = packet[6];
        info = new PollRateInfo
        {
            Rate = rate,
            FrequencyHz = rate switch
            {
                1 => 1000,
                2 => 2000,
                4 => 4000,
                8 => 8000,
                _ => 1000,
            },
        };
        return true;
    }
}

public static class SleepTimerParser
{
    /// <summary>0x14 [1]=0x02: sleep (packet[8..9]) and standby (packet[10..11]) seconds, big-endian.</summary>
    public static bool TryParse(ReadOnlySpan<byte> packet, [NotNullWhen(true)] out SleepTimerInfo? info)
    {
        info = null;
        if (packet.Length < 12 || packet[0] != (byte)CommandId.DeviceSettings || packet[1] != 0x02)
            return false;

        info = new SleepTimerInfo
        {
            SleepSeconds = (packet[8] << 8) | packet[9],
            StandbySeconds = (packet[10] << 8) | packet[11],
        };
        return true;
    }
}

public static class CustomLightNumberParser
{
    /// <summary>0x09 with [1]=0x20: the response carries the current custom-light layer in packet[1].</summary>
    public static bool TryParseLayer(ReadOnlySpan<byte> packet, out int layer)
    {
        layer = -1;
        if (packet.Length < 2 || packet[0] != (byte)CommandId.CustomStaticLight)
            return false;
        if (packet[1] == 0x80 || packet[1] == 0x81)
            return false;
        layer = packet[1];
        return true;
    }
}
