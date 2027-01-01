# Backup format (schema v1)

[English](backup-format.md) | [Русский](backup-format.ru.md) | [中文](backup-format.zh.md)

`opencidoo backup` writes a UTF-8 JSON file (camelCase properties, pretty-printed). It is a read-only
snapshot of the keyboard configuration; schema version is `1`.

| Field | Contents |
|---|---|
| `schemaVersion` | `1` |
| `capturedAt` | Local time with UTC offset (ISO 8601) |
| `toolVersion` | Version of `OpenCidoo.Core` that produced the file |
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
| `settings` | `pollRate`, `pollRateHz`, `rawPollRatePacketHex`, `sleepTimer {sleepSeconds,standbySeconds}` (omitted on USB), `rawSleepTimerPacketHex`, `locks {lockWin,lockShiftTab,lockAltF4,lockAltTab,superPerformanceMode,supportsSuperPerformance,is6KeyMode}`, `gamePadMode` (derived from the product id: `0xC366` → 1, `0xC367` → 2, otherwise 0; write-only on the device) |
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
- `BackupJson.Deserialize` in `OpenCidoo.Core.Backup` reads the same schema back into `DeviceBackup`
  (covered by unit tests).

## Restoring from a backup

`opencidoo restore --in file.json` (and the **Restore from backup…** button on the Device page of
the desktop app) parses the file with `BackupJson.Deserialize` and hands it to `ConfigRestorer`.
The following sections are written:

| Section | Written | Verified by |
|---|---|---|
| `lighting` | main and side configs (`0x07`/`0x08`), per-key colours of layers L0 and L1 (`0x09`) | reading the configs and colour pages back |
| `keymap` | default and Fn layers (`0x18`), 10 pages each | reading the layers back |
| `macros` | all 10 slots (`0x19`) | reading the slots back |
| `socd` | SOCD configs and power (`0x24`) | reading back |
| `axis` | switch types (`0x25`) | reading back (the firmware may normalise a code, e.g. `0x14` → `0x07`) |
| `deadband` | dead band (`0x26`) | reading back |
| `triggers` | all 132 trigger slots (`0x21` [4]=`0x18`) | reading each key back |
| `settings` | lock flags (`0x14`), poll rate (`0x21` sub `0x09`), gamepad mode (`0x14` [1]=`0x03` [4]=`0x01`) | flags via handshake, poll rate by read-back; gamepad mode is not readable (reported as sent) |

- Sections can be skipped: in the CLI with `--no-lighting`, `--no-keymap`, `--no-macros`,
  `--no-triggers`; in the API `RestoreOptions` also has `RestoreSocd`, `RestoreAxis`,
  `RestoreDeadBand` and `RestoreSettings`.
- Writes go through the normal services (`LightingService`, `KeymapService`, ...), so each section
  is ACKed and flash-waited where applicable.
- The bootloader / firmware (`0x0B`) is never touched by a restore.
- `gamePadMode` is the only settings field the firmware does not report on read; it is restored by
  writing and cannot be verified by reading back.
