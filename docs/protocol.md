# CIDOO C80 HID protocol

[English](protocol.md) | [Русский](protocol.ru.md)

Reconstructed from the vendor's online configurator (`cidoo.illumipc.com`, `app.js`) and verified
against live traffic on a CIDOO C80 (USB, firmware `V3.22.00`, product string `QK75EHEARGB`).

Everything here is **descriptive**: the device speaks plain binary HID reports. No command is
encrypted, signed or authenticated.

Legend: **[live]** = observed on the C80 in this project; **[js]** = taken from the vendor app's
packet parser/builder, not yet exercised on hardware.

---

## 1. Transport

| | |
|---|---|
| Interface | HID collection with usage page `0xFF1B`, usage `0x91` |
| USB IDs | VID `0x2E3C`, PID `0xC368` (`MI_02` interface on Windows) |
| Product string | `CIDOO C80` |
| Report sizes | InputReportByteLength = 64, OutputReportByteLength = 64, Feature = 0 **[live]** |
| Report ID | `0x01` for both directions |
| Payload | 63 bytes per report (`0x3F`) |
| Encoding | Raw bytes, little-endian multi-byte fields |

### 1.1 Host → keyboard **[live]**

WebHID: `device.sendReport(0x01, payload63)`.

Win32: `WriteFile` a 64-byte buffer where

```
buf[0]    = 0x01   report ID
buf[1]    = command
buf[2..63] = parameters (zero-padded)
```

The vendor app builds a 63-byte `Uint8Array` (`new Uint8Array(0x3f)`) with the command at index 0;
the report ID is supplied separately by WebHID. On Windows the report ID is the first byte of the
buffer passed to `WriteFile`.

### 1.2 Keyboard → host **[live]**

Win32: `ReadFile` returns 64 bytes where `buf[0]` is the report ID (`0x01`) and `buf[1..63]` is the
same 63-byte packet. WebHID delivers `reportId = 0x01` and `data` **without** the report ID.

> **Off-by-one trap:** all layouts below use **packet indices** (`packet[0]` = command = `buf[1]`
> on Windows). Handshake flag `sd[i]` is `packet[5+i]` = `buf[6+i]`.

Every valid packet has `packet[0] == command` and length 63; the parser requires at least 5 bytes.

---

## 2. Command set

### 2.1 Command IDs in the vendor app's new protocol layer **[js]**

| ID | Name in app | Purpose |
|---|---|---|
| `0x01` | `HANDSHAKE` | Device status + capability flags. Also used as keep-alive. **[live]** |
| `0x02` | `QUERY_SIDE_LIGHT_MODES` | List of side-light effects |
| `0x07` | `LIGHT_SET` | Read/write lighting config |
| `0x08` | `SIDE_LIGHT_SET` | Read/write side-light config |
| `0x09` | `CUSTOM_STATIC_LIGHT` | Per-key / per-zone static colours |
| `0x0A` | `QUERY_LIGHT_MODES` | List of main-light effects |
| `0x0B` | `ENTER_BOOTLOADER` | Firmware update mode — **do not use** |
| `0x0D` | `QUERY_PRODUCT_INFO` | Product CSV string **[live]** |
| `0x14` | (settings / sleep timer / reset) | Legacy group: `packet[1]` selects the sub-command **[js]** |
| `0x15` | (serial number) | Serial string **[live]** |
| `0x17` | `ENTER_SYNC_LIGHT` | Sync lighting |
| `0x18` | (key remapping) | Read/write keymap pages, default and Fn layers **[js]** |
| `0x19` | `MACRO_DATA` | Macro slots and steps **[js]** |
| `0x20` | (key state / app function trigger) | Reports a key/function event **[js]** |
| `0x21` | `MAGNETIC_SENSITIVITY` | Magnetic-switch family, `packet[5]` = sub-command |
| `0x24` | `PRCS_DATA` | PRCS data (per-key RGB calibration / profile data) |
| `0x25` | `SWITCH_TYPE_SET` | Switch type setting |
| `0x2A` | `DOT_MATRIX_SCREEN` | Dot-matrix screen (other models) |

Some enum entries are really sub-commands of `0x21` (e.g. `PRESET_QUERY 0x11`, `PRESET_SET 0x12`,
`ADVANCED_KEY_SET 0x22`, `LED_TEST 0x12`, `MAGNETIC_SENSITIVITY` sub-commands `0x01`, `0x07/0x08/0x0F`,
`0x11`, `0x12`). Exact mapping is pinned per feature during implementation.

### 2.2 Additional commands seen only in the legacy parser **[js]**

| ID | Parsed response |
|---|---|
| `0x0E` | Fn-key editability bitmask |
| `0x14` | Sleep timer, device ack, reset ack |
| `0x18` | Key remapping pages |
| `0x19` | Macro data |
| `0x20` | App function trigger |
| `0x21` | Sub-command responses (travel, progress, preset index, preset set result) |

---

## 3. Packet layouts

### 3.1 Device status / handshake — `0x01` **[live]**

Request: `packet[0] = 0x01`, everything else `0x00`.

Live response from the C80 (packet bytes, report ID stripped):

```
01 00 00 00 11 00 00 00 00 00 00 00 00 00 00 01
00 00 7F 1C 01 01 00 00 00 ...
```

| Field | Offset | C80 value |
|---|---|---|
| command | `packet[0]` | `0x01` |
| mode (`isModeChange`) | `packet[1]` | `0x00` = USB (`0x01` BT, `0x02` 2.4 GHz per app enum) |
| battery status | `packet[8]` | `0x00` (USB powered) |
| battery percent | `packet[9]` | `0x00` (USB powered) |
| tri-mode | `packet[10]` | `0x00` |
| support data | `packet[5..22]` (18 bytes, `sd[0..17]`) | see below |
| unknown | `packet[4]` | `0x11` |

`SupportData` (`sd[i] = packet[5+i]`), C80 raw bytes:
`00 00 00 00 00 00 00 00 00 01 00 00 7F 1C 01 01 00 00`

| Flag | Condition | C80 |
|---|---|---|
| `lockKeyEnable` | `sd[0] == 1` | no |
| `isSocd` (legacy name `isPrcs`) | `sd[9] == 1` | **yes** |
| `isSupportSuperPerformance` | `sd[0xA] == 1` | no |
| `isSuperPerformanceMode` | `sd[0xB] == 1` | no |
| `isAnyKeyCalibration` | `sd[0xC] & 0x01` | **yes** |
| `isCustomLight` | `sd[0xC] & 0x02` | **yes** |
| `isMoreSwitch` | `sd[0xC] & 0x04` | **yes** |
| `isPollRate` | `sd[0xC] & 0x08` | **yes** |
| `isDeadBand` | `sd[0xC] & 0x10` | **yes** |
| `isMusicRhythm` | `sd[0xC] & 0x20` | **yes** |
| `isReportKeySettings` | `sd[0xC] & 0x40` | **yes** |
| `isAllAnd6KeySwitch` | `sd[0xC] & 0x80` | no |
| `isHighPrecision` | `sd[0xD] & 0x01` | no |
| `isLightPositionSwitch` | `sd[0xD] & 0x02` | no |
| `isGamePad` | `sd[0xD] & 0x04` | **yes** |
| `isRS` | `sd[0xD] & 0x08` | **yes** |
| `isRKRT` | `sd[0xD] & 0x10` | **yes** |
| `isDKSMouse` | `sd[0xD] & 0x20` | no |
| `isMDS` | `sd[0xD] & 0x40` | no |
| `isTravelPrecision` | `sd[0xD] & 0x80` | no |
| `isCalibrated` | `sd[0xE] == 1` | **yes** |
| lock flags / performance value | `sd[0xF]` (bit 0 lockWin, bit 1 lockShiftTab, bit 2 lockAltF4, bit 3 lockAltTab) | `0x01` (lockWin) |
| `isMusicRhythmOn` | `sd[0x10] == 1` | no |
| `is6KeyMode` | `sd[0x11] & 0x01` | no |
| `isStoringData` | `sd[0x11] & 0x02` | no |

(Older app code names `sd[9]` `isPrcs`; the newer layer calls the same bit `isSocd`.)

### 3.2 Product info — `0x0D` (`QueryProductInfo`, paged) **[live]**

Request: `packet[0] = 0x0D`.
Response: `packet[0] = 0x0D`, `page = packet[2] << 8 | packet[3]`, `packet[4] = length`,
`packet[5..5+len)` = UTF-8 string (NUL/space padded).

| Page | Content | C80 value |
|---|---|---|
| 0 | Product CSV | `W669,34,KB,ML,QK75EHEARGB,V3.22.00` |
| 1 | Build timestamp | `Aug 20 2026,14:41:39` |

```
infos[0] = W669
infos[1] = 34
infos[2] = KB
infos[3] = ML
infos[4] = QK75EHEARGB   <- product identifier
infos[5] = V3.22.00      <- firmware
```

Both pages arrive as separate packets: page 0 with the data above, page 1 right after it
(observed arriving with the next exchange if the host does not read it immediately). The vendor
app sends `0x0D` with `collectPages: true`, waits for the page-1 packet (`matcher: page == 1`,
idle timeout 300 ms) and then uses the first collected page as the product CSV. Our session
matches page 0 explicitly and ignores page-1 packets; `ProductInfo.TryParse` rejects any page
other than 0.

### 3.3 Serial number — `0x15` **[live]**

Request: `packet[0] = 0x15`.
Response: `packet[0] = 0x15`, `packet[4] = length` (`0x20`), `packet[5..5+len)` = text.
The tested C80 returns an all-zero (empty) serial over USB.

### 3.4 Lighting config — `0x07` (main), `0x08` (side) **[js]**

Response: `len = packet[4]`, payload = `packet[5..5+len)` (needs ≥ 12 bytes):

| Payload index | Field |
|---|---|
| 0 | mode (effect id) |
| 1 | brightness |
| 2 | speed |
| 3..5 | foreground RGB |
| 6..8 | background RGB |
| 9 | direction (`>= 6` is normalised to `0`) |
| 0xA | fullColor |
| 0xB | power |
| 0xC | timer |

Write packets use the same payload shape starting at `packet[5]` (to be confirmed by capture
before enabling writes).

### 3.5 Light effect lists — `0x02` (side), `0x0A` (main) **[js]**

Response: `len = packet[4]`, payload = `packet[5..5+len)`.
`payload[0..len-4)` = list of effect ids; `payload[len-2]` = maxSpeed;
`payload[len-1]` = maxBrightness.

### 3.6 Per-key colours — `0x09` **[js]**

Response when `packet[1]` is `0x80` (default layer) or `0x81` (Fn layer):

- `page = packet[2] << 8 | packet[3]`
- `count = packet[4]`, colours = `packet[5..5+count)`, 3 bytes per key (R, G, B)
- `index = page * 0x12 + i` (0x12 = 18 keys per page)
- `layer = packet[1] == 0x80 ? 0 : 1`

Otherwise `packet[1]` is the layer number of an acknowledgement.

### 3.7 Fn-key editability — `0x0E` **[js]**

Response: `len = packet[4]`; for `i` in `0..len-1`, byte `b = packet[5+i]`; bit `k` (`0..5`) set ⇒
key index `k * 0x16 + i` is Fn-editable (22 keys per row).

### 3.8 Sleep timer, settings, reset — `0x14` **[js]**

- `packet[1] == 0x02` → sleep timer: `sleepSeconds = packet[8] << 8 | packet[9]`,
  `standbySeconds = packet[0xA] << 8 | packet[0xB]`.
- `packet[1] == 0x01, packet[5] == 0x01` → reset acknowledgement.
- otherwise → generic `deviceAck`: `subCommand = packet[1]`, `resultCode = packet[5]`,
  `lightPosition = packet[6]`.

Write packets seen in the app (63 bytes):

| Purpose | Bytes |
|---|---|
| Write flags | `[0]=0x14, [4]=0x01, [0xC]=lockWin, [0xD]=lockShiftTab, [0xE]=lockAltF4, [0xF]=lockAltTab, [0x11]=superPerformance, [0x12]=is6Key` |
| Reset keyboard | `[0]=0x14, [4]=0x01, [5]=0x01` |
| Factory reset | `[0]=0x14, [1]=0x02` |

### 3.9 Key remapping — `0x18` **[js]**

Response when `packet[1]` is `0x80` (default layer) or `0x82` (Fn layer):

- `page = packet[2] << 8 | packet[3]`
- `count = packet[4]`, number of keys `n = count / 4`
- key `i`: `keyIndex = page * 0x0E + i` (14 keys per page), four bytes
  `code1 = packet[5+4i]`, `hidCode = packet[6+4i]`, `code3 = packet[7+4i]`, `code4 = packet[8+4i]`

Request shape from the app's older layer:
`[0x18] [layer: 0x80 default | 0x82 Fn] [pageHi] [pageLo] [count] [code1 hidCode code3 code4]...`

### 3.10 Macros — `0x19` **[js]**

Response when `packet[1] >= 0x80`:

- `page = packet[2] << 8 | packet[3]`, `slot = packet[1] - 0x80`
- `stepBytes = packet[8]` (1..0x3A), steps are 4 bytes each from `packet[0xD]`:
  `keyCode`, `flags` (`type = flags & 0x0F`, `state = flags >> 4 & 0x0F`),
  `delay = next two bytes big-endian`
- `isCopy = packet[5] & 0x80`, `index = packet[5] & 0x7F`, `type = packet[6]`,
  `mcCount = packet[9] << 8 | packet[0xA]`

Otherwise `packet[1]` is a slot id and the packet means `macroWriteFinish`.

### 3.11 Key / function events — `0x20` **[js]**

`param1 = packet[5]`, `param2 = packet[6]`, `param3 = packet[7]`, `param4 = packet[8]`,
`keyState = packet[9]` (`1` = pressed); `functionType = param1 << 8 | param2`.

### 3.12 Magnetic sub-commands — `0x21` **[js]**

`sub = packet[5]`:

| Sub | Meaning | Layout |
|---|---|---|
| `0x01` | Trigger / travel data | `row = packet[6]`, `col = packet[7]`, `travel = packet[9] << 8 | packet[8]` |
| `0x07`, `0x08`, `0x0F` | Progress reports (needs ≥ 0x1D bytes) | `packet[6]` = status; `1` = progress, values in `packet[7..0x1D)` |
| `0x11` | Preset index | `index = packet[6]`, `reportKind = packet[7] == 1` |
| `0x12` | Preset set result | `success = packet[6] == 1` |

---

## 4. Command scheduling (what the vendor driver does) **[js]**

The app wraps every exchange in a single-queue scheduler (`execute({ name, packets, matcher,
expectResponse, timeout, retries, maxTimeoutRetries })`):

- `matcher` selects the response, by default "same first byte (command) as the request".
- Default `staleWindow` = 600 ms, `writeDelay` = 5 ms, `retryBackoff` = 4.
- On timeout the same packets are re-sent up to `maxTimeoutRetries` times.
- Commands with `expectResponse: false` (e.g. many writes) are fire-and-forget.
- Keep-alive: every `heartbeatMs` the app sends a 63-byte packet `[0x01, 0, 0, ...]` without
  waiting for a response, and re-checks device status.
- The app verifies `writePacketWithAck` for certain operations and uses a `storingWait` /
  `isStoringData` handshake after flash writes.

Our implementation reproduces this queue model, with explicit timeouts, cancellation and logging.

---

## 5. Open questions (to pin during implementation)

- Exact write payloads for lighting (`0x07`/`0x08`/`0x09`), keymap (`0x18`), macros (`0x19`),
  magnetic settings (`0x21` sub-commands) and how "save to keyboard" / flash storing is triggered.
- Whether commands differ in Bluetooth / 2.4 GHz modes (handshake `mode` byte `0x01` / `0x02`).
- Meaning of `packet[4] = 0x11` in the handshake response.
- Full `0x21` sub-command map (calibration progress, dead band, rapid trigger, SOCD, poll rate,
  gamepad, DKS, MDS, switch type).
- Bootloader / firmware update flow (`0x0B`) — documented only for completeness, not implemented.

## 6. Verification log

| Date | Firmware | What was checked |
|---|---|---|
| 2027-01-01 | `V3.22.00` | USB enumeration, handshake `0x01`, product info `0x0D` (pages 0 and 1), serial `0x15` — via `cidoo info` / `cidoo dump` (raw Win32 HID, no third-party libraries) |
