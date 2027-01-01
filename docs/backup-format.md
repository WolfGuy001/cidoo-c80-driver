# Backup format (schema v1)

[English](backup-format.md) | [Русский](backup-format.ru.md)

`cidoo backup` writes a UTF-8 JSON file (camelCase properties, pretty-printed). It is a read-only
snapshot of the keyboard configuration; schema version is `1`.

| Field | Contents |
|---|---|
| `schemaVersion` | `1` |
| `capturedAt` | Local time with UTC offset (ISO 8601) |
| `toolVersion` | Version of `Cidoo.Core` that produced the file |
| `identity` | `vendorId`, `productId`, `hidProductName`, `productInfoRaw`, `productInfoFields[]`, `product`, `firmware`, `buildTimestamp`, `serialNumber`, `mode`, `batteryStatus`, `batteryPercent`, `triMode`, `supportDataHex`, `capabilities[]` |
| `lighting.main`, `lighting.side` | `modesReceived`, `modes[]`, `maxSpeed`, `maxBrightness`, `rawModesPacketHex`, `configReceived`, `config { mode, brightness, speed, foreground {r,g,b}, background {r,g,b}, direction, fullColor, power, timer }`, `rawConfigPacketHex` |
| `lighting.customLight` | `currentLayer`, `rawNumberPacketHex`, `layers[]`: `{ layer, pageCount, complete, colors[{index,r,g,b}], rawPagesHex[] }` for L0 and L1 |
| `keymap.default`, `keymap.fn` | `layer`, `pageCount`, `complete`, `keys[{index,code1,hidCode,code3,code4}]`, `rawPagesHex[]` |
| `keymap.fnEditable` | `received`, `keys[]` (key indices editable on the Fn layer), `rawPacketHex` |
| `macros[]` | 10 slots: `slot`, `isAssigned`, `isCopy`, `index`, `type`, `stepLength`, `count`, `pageCount`, `steps[{keyCode,type,state,delay}]`, `rawDataHex` (256-byte slot), `rawPagesHex[]` |
| `advancedKeys` | `pageCount`, `entries[{index,typeCode}]`, `rawPagesHex[]` |
| `socd` | `received`, `configs[{index,state,model,keyCode1,keyCode2}]`, `power {power,keyCode1,keyCode2}`, `dataPageCount`, `rawDataPagesHex[]`, `rawPowerPacketHex` |
| `axis` | `received`, `pageCount`, `entries[{index,switch}]`, `rawPagesHex[]` |
| `deadBand` | `received`, `pageCount`, `entries[{index,top,bottom}]`, `rawPagesHex[]` |
| `triggers` | `config {triggerUnitRaw,maxTriggerTravelRaw,minTriggerTravelRaw,triggerUnit,minTravel,maxTravel}`, `rawConfigPacketHex`, `keyCount`, `failedCount`, `abortedEarly`, `keys[{index,row,col,mode,travel,interval1,interval2}]` |
| `settings` | `pollRate`, `pollRateHz`, `rawPollRatePacketHex`, `sleepTimer {sleepSeconds,standbySeconds}` (omitted on USB), `rawSleepTimerPacketHex`, `locks {lockWin,lockShiftTab,lockAltF4,lockAltTab,superPerformanceMode,supportsSuperPerformance,is6KeyMode}` |
| `transactions[]` | Every packet in order: `{ "direction": "TX" \| "RX", "hex": "01 00 ..." }`; omitted with `--no-trace` |

## Conventions

- All `*PacketHex` / `rawPagesHex` values are exact 63-byte payloads (hex, space separated, report
  ID `0x01` stripped), exactly as the device returned them. They are the source of truth for a
  future restore: a write request reuses the same payload layout with the write sub-command byte.
- `rawDataHex` in a macro slot is the flat 256-byte slot buffer (page payloads at 58-byte offsets).
- Zero keymap entries mean "firmware default / no override"; the C80 returns all zeroes in the
  factory state. Unused macro slots are all `0xFF` (`isAssigned: false`).
- `sleepTimer` is omitted over USB because the device answers `0x14 [1]=0x02` with an empty packet;
  the raw response is still kept in `rawSleepTimerPacketHex`.
- `--no-triggers` skips the 132 per-key trigger reads (`keys` is empty, `keyCount` is 0, the trigger
  config is still read). `--no-trace` drops `transactions` from the file.
- `BackupJson.Deserialize` in `Cidoo.Core.Backup` reads the same schema back into `DeviceBackup`
  (covered by unit tests).
