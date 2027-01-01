# CIDOO C80 HID protocol

[English](protocol.md) | [Русский](protocol.ru.md) | [中文](protocol.zh.md)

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
| Gamepad mode | `[0]=0x14, [1]=0x03, [4]=0x01, [5]=mode` (0 keyboard, 1/2 gamepad firmware; write-only, current mode derived from the gamepad PID `0xC366`/`0xC367`) |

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

### 3.13 Read requests verified on the C80 (full configuration backup)

Every read below was sent with our Win32 transport and the response was decoded on a live C80
(USB, firmware `V3.22.00`). `payload` always means `packet[5..5+packet[4])`.

| Feature | Request | Response / decoding | C80 value |
|---|---|---|---|
| Main light effect list | `0x0A`, `[1]=0x00` | one packet; list = `payload[0..len-4)`, `maxSpeed = payload[len-2]`, `maxBrightness = payload[len-1]` | 14 modes `[2,1,3,9,4,0,14,15,6,7,11,12,16,8]`, speed 4, brightness 4 |
| Side light effect list | `0x02`, `[1]=0x00` | same layout | 0 modes, speed 4, brightness 4 |
| Main light config | `0x07`, `[1]=0x01` | one packet, `len=12`, payload fields as in 3.4 | mode 2, brightness 1, speed 0, fg `FF00FF`, bg `000000`, direction 4, fullColor 0, power 0, timer 0 |
| Side light config | `0x08`, `[1]=0x01` | same layout | mode 2, brightness 4, speed 3, fg `FF0000`, bg `000000`, direction 0, fullColor 1, power 0, timer 0 |
| Custom-light current layer | `0x09`, `[1]=0x20` | `packet[1]` = layer; empty payload | layer 0 |
| Custom-light per-key colours | `0x09`, `[1]=0x80` (L0) or `0x81` (L1) | 8 pages (`page = packet[2..3]`): pages 0..6 carry 54 bytes (18 keys), page 7 carries 18 bytes (6 keys); RGB triples at `packet[5..]`; `index = page*18 + i` | 132 keys per layer (L0: 8 non-zero, L1: 34 non-zero) |
| Keymap layers | `0x18`, `[1]=0x80` (default) or `0x82` (Fn) | 10 pages (`page = packet[2..3]`): pages 0..8 carry 56 bytes (14 keys), page 9 carries 24 bytes (6 keys); 4 bytes per key at `packet[5+4i]`; `index = page*14 + i` | 132 slots per layer, **all zeroes** — see note below |
| Fn-key editability | `0x0E` | `len = packet[4] = 22` columns; byte `packet[5+col]`, bits 0..5 = row; `index = row*22 + col` | `[121]` |
| Sleep timer | `0x14`, `[1]=0x02` | valid when `packet[1] == 0x02`: `sleep = packet[8..9]` BE, `standby = packet[10..11]` BE | USB returns an empty packet (`packet[1]=0`): not applicable |
| Poll rate | `0x21`, `[4]=0x01`, `[5]=0x09` | `packet[6]` = rate code | `8` → 8000 Hz (map 1/2/4/8 → 1000/2000/4000/8000 Hz) |
| Macro slot | `0x19`, `[1]=0x80+slot` (0..9) | 5 pages (0..4) of 58 bytes, last page 24 bytes; stop at page 4 or `count == 0`; 256-byte slot model, see note | 10 slots, all `0xFF` = unused |
| Advanced keys | `0x22`, `[1]=0x80` | 40 pages (0..39), `count = 40`; `packet[5]` = type (0 = empty, 1..6 = in use) | 40 pages, no entries |
| SOCD data | `0x24`, `[1]=0x01` | 2 pages (0..1), 40 bytes = 10 entries × 4 (state, model, key1, key2); `index = page*10 + i`; skip state 0 and `07 FF FF FF` | 0 configs |
| SOCD power | `0x24`, `[1]=0x02` | `len=6`; `payload[0]` = power, `payload[4..5]` = key codes | power off, key codes `FA E5` |
| Switch types (axis) | `0x25`, `[1]=0x02` | 3 pages (0..2); `count = packet[4]`, values at `packet[5..]`; `index = page*58 + i` | 132 keys, all `0x13` |
| Dead band | `0x26`, `[1]=0x00` | 5 pages (0..4); 29 entries × 2 bytes (top, bottom) per page; `index = page*29 + i` (< 132) | 132 keys, all zero |
| Trigger config | `0x21`, `[4]=0x18`, `[5]=0x04` | `unitRaw = packet[7]` (0 → 10); `maxRaw = packet[9]<<8 | packet[6]`; `minRaw = packet[10]`; unit = `unitRaw / 100` (or `/1000` when `isHighPrecision`) | unit 0.01 mm, min 0.10 mm, max 3.40 mm (unitRaw 1, maxRaw 340, minRaw 10) |
| Trigger per key | `0x21`, `[4]=0x18`, `[5]=0x05`, `[6]=row`, `[7]=col` | `mode = packet[6]`, `travel = packet[11]<<8 | packet[7]`, `interval1 = packet[13]<<8 | packet[9]`, `interval2 = packet[14]<<8 | packet[10]`; row/col echoed at `packet[15..16]` | 6 × 22 = 132 slots, every slot `mode 0 / travel 170 / intervals 1,1` |
| Preset index query | `0x21`, `[5]=0x11`, no response expected | unsolicited `presetIndex` event: `packet[6]` = index, `packet[7]==1` = report kind | no packet received within 500 ms over USB; not used for backup |

**Keymap zeroes.** The C80 returns all zeroes for both keymap layers in the factory state. The
vendor app merges these responses with a per-product layout file (`config/keys/<product>.json`):
keys whose device entry differs from the firmware default are overrides, everything else is the
default. So zero means "firmware default / no override". Our backup stores the raw page bytes and
the parsed slots exactly as returned; a future restore writes those bytes back unchanged.

**Macro slot model (newer app layer, 256 bytes).** Pages are assembled into a 256-byte buffer at
58-byte page offsets. Header: `[0] = index | (isCopy ? 0x80 : 0)`, `[1] = type`, `[3] = stepLen`,
`[4..5] = count` (big-endian). `stepLen` outside 4..248 means the slot is unused (all `0xFF` on an
empty C80). Steps are 4 bytes each starting at buffer offset 8: `keyCode`, `flags`
(`type = flags & 0x0F`, `state = flags >> 4`), `delay` (big-endian). Two page layouts exist and are
auto-detected from page 1: *flat* (payloads concatenated directly at `page*58 - 8` in step space)
and *page* (each page repeats the 8-byte header; payload bytes from index 8 go to `page*50`).

**Timing.** A complete read of every feature above (including all 132 trigger slots) takes about
1.9 s on the C80 over USB and produces ~450 raw packets.

### 3.14 Lighting writes verified on the C80

**Effect config — `0x07` (main) / `0x08` (side), fire-and-forget.**

```
[0]    = 0x07 main | 0x08 side
[1]    = 0x00
[2..3] = 0x00
[4]    = 0x0E (14 payload bytes)
[5]    = mode
[6]    = brightness
[7]    = speed
[8..10]  = foreground RGB
[11..13] = background RGB
[14]   = direction
[15]   = fullColor
[16]   = power
[17]   = timer
```

The vendor app reads the current config, merges the change, writes the whole packet and does not
wait for a response. Live: changing `brightness`/`speed` via `opencidoo light set main` was read back
identical immediately after 80 ms; restoring the original config behaved the same.

**Custom per-key colours — `0x09`, 8 pages with ACK.**

```
[0]    = 0x09
[1]    = layer index: 0 for L0, 1 for L1   (write uses 0/1; read uses 0x80/0x81)
[2..3] = page (big-endian, 0..7)
[4]    = byte count: 54 for pages 0..6, 18 for page 7
[5..]  = RGB triples (132 keys = 396 bytes total)
```

- ACK: the device answers every page with a packet `0x09`, `packet[1] = layer index`, empty
  payload. The vendor's `writePacketWithAck` waits up to 100 ms for the ACK per page and, if the
  first ACK times out, sends the remaining pages fire-and-forget (and stops waiting for that
  command family).
- Live: the C80 acknowledged every page, all 8 pages were accepted and the read-back matched the
  written colours.

**Mode switch side effect (observed live).** Writing custom per-key colours automatically switches
the main light to mode `10` — the custom per-key mode the vendor app appends to the main list
because `isCustomLight` is set. In mode 10 the main config reads back as `brightness=4, speed=3,
fg=FF0000, bg=000000, direction=0, fullColor=1, power=0, timer=0` on the tested unit; the side
config is unchanged. Writing the main config back to the previous mode (`2`, brightness 1, speed 0,
fg `FF00FF`, direction 4, fullColor 0) restores the original state; L0 and L1 colours are stored
independently of the active mode.

**Persistence.** Lighting writes are the same packets the vendor app sends (it does not poll the
`isStoringData` flag after them). Read-back after every write is verified; persistence across a
physical replug has not been machine-verified yet.

### 3.15 Keymap and settings writes verified on the C80

**Keymap layer write — `0x18`, 10 pages with ACK + storing wait.**

```
[0]    = 0x18
[1]    = write layer: 0x00 default, 0x02 Fn   (read uses 0x80/0x82 instead!)
[2..3] = page (big-endian, 0..9)
[4]    = byte count: 56 for pages 0..8, 24 for page 9
[5..]  = 14 keys x 4 bytes (code1, hidCode, code3, code4) for this page
```

- The full layer is 528 bytes (132 slots x 4). A zeroed slot means "firmware default"; non-zero
  slots are overrides. The vendor app rebuilds the whole layer from its layout defaults + user
  changes and sends all 10 pages; our CLI does read-modify-write on the raw 528-byte image instead.
- ACK: the device answers each page with `0x18 [1]=0x00` (empty payload). The vendor matcher accepts
  `packet[1] == 0x00 || packet[1] == written layer`; first-page ACK wait is 100 ms, and if it times
  out the remaining pages are sent fire-and-forget (`forceStrict` + per-layer cache key).
- Storing wait (vendor `_waitStoringDone`): after the pages, send handshake `0x01` (timeout 300 ms,
  0 retries) and read `isStoringData` = `packet[0x16] & 0x02`, polling every 60 ms. If the flag
  sets, wait until it clears or 2000 ms pass. If it was never seen on previous waits, wait a
  250 ms settle window of clean polls; after one clean wait the settle window drops to 0 ms.
- Live: both default and Fn layers were written, the C80 ACKed every page, the storing flag was
  never asserted (clean first poll, ~250–280 ms settle, 5 probes), and read-back matched the whole
  528-byte layer. Setting one slot (`slot 68 = HID 0x05`) and clearing it back to zero both verified.

**Key codes.** A standard HID keyboard key is `code1 = 0x00`, `hidCode` = USB HID usage
(0x04..0xE7; e.g. A = 0x04, B = 0x05, Esc = 0x29), `code3 = code4 = 0x00`. Vendor-specific `code1`
values seen in the app: `0x01` Fn, `0x10` macro (`code3` = macro index), `0x12` special key
(`hidCode`/`code3` swapped on the wire), `0x13` up to 3-key combo, `0x17` advanced key, `0x18`/`0x19`
gamepad keys.

**Key layout (for UI names/positions).** The device only returns slot data; the vendor app merges it
with a per-product layout JSON (`config/keys/<product>.json`, e.g. `QK75EHEARGB.json` served by the
site). It describes 82 physical keys on the 6 x 22 matrix: e.g. Esc = 0, F1 = 2, Del = 14, knob = 15,
`` `~ `` = 22, Back = 36, Tab = 44, A = 68, Enter = 80, L-Shift = 88, Z = 90, Space = 116, L-Win =
111, Fn = 121 (the only Fn-editable key per `0x0E`), arrows = 123–125. `OpenCidoo.Core.Model.C80KeyLayout`
embeds the 80 keys that emit standard HID usages.

**Lock flags — `0x14` sub-command `0x01`, fire-and-forget.**

```
[0] = 0x14, [4] = 0x01
[0x0C] = lockWin        [0x0D] = lockShiftTab
[0x0E] = lockAltF4      [0x0F] = lockAltTab
[0x11] = superPerformance   [0x12] = is6Key
```

- Live: toggling `lockWin` 1 → 0 → 1 via `opencidoo settings set --lock-win` and re-reading the
  handshake showed the new values immediately (and back again). `superPerformance` is not
  supported on the C80 (`isSupportSuperPerformance = false`); `is6Key` gating is `isAllAnd6KeySwitch`.

**Sleep timer — `0x14` sub-command `0x01` write / `0x02` read, fire-and-forget.**

```
write: [0] = 0x14, [1] = 0x01, [8..9] = sleep seconds BE, [10..11] = standby seconds BE
read : [0] = 0x14, [1] = 0x02  -> valid only if response [1] == 0x02
```

Over USB the C80 answers the read with an empty packet (`packet[1] = 0`), so the write could not be
verified live (the vendor app only reads the sleep timer when `triMode` is 1 or 2). Packet layout is
taken from the vendor app; treat the write as unverified on wired USB.

**Poll rate — `0x21` sub-command `0x09` write, fire-and-forget.**

```
write: [0] = 0x21, [5] = 0x09, [6] = 0x01, [7] = rate code (1/2/4/8)
read : [0] = 0x21, [4] = 0x01, [5] = 0x09  -> rate code at packet[6]
```

- Live: 8 (8000 Hz) → 4 (4000 Hz) → read-back 4000 Hz → 8 → read-back 8000 Hz.
- After a poll-rate change the keyboard briefly disappears from USB enumeration (it re-enumerates);
  an already-open handle still read the new value, but a new process started immediately after the
  write may not find the device for a moment.

### 3.16 Macro writes verified on the C80

**Slot write — `0x19`, 5 pages, fire-and-forget with optional `macroWriteFinish` ACK.**

```
[0]    = 0x19
[1]    = slot (0..9)              (read uses 0x80 + slot)
[2..3] = page (big-endian, 0..4)
[4]    = byte count: 58 for pages 0..3, 24 for page 4
[5..]  = slot bytes of that page  (256 bytes total)
```

Slot image (256 bytes, see 3.13): `[0] = index | (isCopy ? 0x80 : 0)`, `[1] = type`,
`[3] = steps * 4` (max 248 -> 62 steps), `[4..5] = count` (big-endian; vendor uses `count || 1`),
steps start at offset 8, 4 bytes each: `keyCode` (HID usage of the step key), `flags`
(`state << 4 | type`; state 1 = down, 0 = up; type 0 = keyboard key), `delay` (big-endian 16-bit).

- ACK: the device answers a page with `0x19` whose second byte is the slot number (the vendor's
  `macroWriteFinish` event, `packet[1] < 0x80`). The vendor app waits up to 100 ms for it per page
  and stops waiting for the remaining pages after the first timeout.
- Clear: vendor `delMacroValue` = `0x19 [1]=0x03 [4]=macro index`, followed by rewriting the slot
  with a zeroed 256-byte image. A zero header (step length 0) is treated as an unused slot;
  factory-empty slots read back as all `0xFF`.
- Delay note: when writing, the vendor app fills step `i`'s delay field with the delay of step
  `i + 1` (`steps[i+1].delay`), so its editor shifts delays by one step on a write/read round-trip.
  Our implementation stores each step's delay value as given (round-trip identity); the exact
  firmware meaning of the delay field (delay after vs. before the step) was not machine-verified.
- Live: the C80 acknowledged every page of slot 0 (`device ack: yes`), steps
  `B down delay 30, B up delay 10` read back identically (`index=0 type=0 steps=2 count=1
  stepLen=8 isCopy=false`); `macros clear` wrote `delMacroValue` + zero slot and the slot read
  back as unused.

**Bind a macro to a key.** A macro key binding is a normal keymap slot with `code1 = 0x10`,
`hidCode` = HID usage of the physical key being replaced (e.g. A = 0x04), `code3` = macro index
(slot number), `code4 = 0x00`. It is written through the regular 10-page `0x18` layer write
(ACK + storing wait). Live: binding slot 0 to key slot 68 (A) wrote
`code1=0x10 hid=0x04 code3=0x00`, read-back matched on both layers; `keys clear` restored the slot
to empty. Physical execution of a bound macro (pressing the key) is left to manual verification.

### 3.17 Magnetic setting writes verified on the C80

**Per-key triggers — `0x21` [4]=`0x18`.**

```
read one key : [5]=0x05, [6]=row, [7]=col   (response: [6]=mode, [7]=travel lo, [9]=interval1 lo,
                [10]=interval2 lo, [11]=travel hi, [13]=interval1 hi, [14]=interval2 hi,
                [15..16]=row/col echo)
reset all    : [5]=0x06 (fire-and-forget)
write group  : [5..35] = 31-byte payload:
    [5]      = mode
    [6..27]  = 22 column bitmasks (bit 0..5 = row; key index = row*22 + col)
    [28..29] = travel lo (twice)      [32..33] = travel hi (twice)
    [30]     = interval1 lo           [34]     = interval1 hi
    [31]     = interval2 lo           [35]     = interval2 hi
```

One fire-and-forget packet is sent per group of keys that share the same
`(mode, travel, interval1, interval2)`. Values are raw 16-bit units from the trigger config
(`0.01 mm` on the C80: travel 170 = 1.70 mm). Live: key 68 (A) travel 170 → 200 wrote and read back
200 (summary `131 x 170`, `1 x 200`), restored to 170; `reset` restored all 132 keys to
`mode 0 / travel 170 / interval1 1 / interval2 1`.

**Dead band — `0x26` [1]=`0x01`, 5 pages of 264 bytes (132 keys × top, bottom).**

- Pages: [0]=0x26, [1]=0x01, [2..3]=page, [4]=count (58, 58, 58, 58, 32), [5..]=data; key i at
  bytes `2i` (top) and `2i+1` (bottom). ACK: `0x26 [1]=0x01` per page (vendor waits ≤100 ms per
  page, then fire-and-forget); reset writes the same zeroed image.
- Live: key 68 `top=5 bottom=7` → every page ACKed, read-back matched the whole 264-byte image;
  zero image reset → read-back all zero.

**Switch types (axis) — `0x25` [1]=`0x01`, 3 pages of 132 bytes (one switch code per key).**

- Pages: [0]=0x25, [1]=0x01, [2..3]=page, [4]=count (58, 58, 16), [5..]=switch bytes; ACK
  `0x25 [1]=0x01`. Read request is `0x25 [1]=0x02`.
- Live: writing key 68 = `0x14` was accepted (ACK yes) but read back as `0x07` — the firmware
  normalises/validates switch codes, so the read-back image differed from the written one.
  Restoring `0x13` read back `0x13` and matched (factory value on this unit: `0x13` for all 132
  keys). The CLI reports any such mismatch.

**SOCD — `0x24`.**

```
data read  : [1]=0x01 -> 2 pages; entry i (page = index/10, slot = index%10) at [5+slot*4]:
             state, model, keyCode1, keyCode2
data write : [1]=0x00, [2..3]=page, [4]=0x28, 10 entries x 4 bytes; ACK 0x24 [1]=0x00
power read : [1]=0x02 -> payload[0] = power, payload[4..5] = key codes
power write: [1]=0x03, [4]=0x01, [5]=power (fire-and-forget)
```

- Live: config #0 `state=1 model=0 key1=0x04 (A) key2=0x05 (B)` → 2 pages ACKed, read-back matched;
  `clear-configs` (zero pages) → read-back 0 configs; power `on` → read-back on; power `off` →
  read-back off. Final device state matched the pre-test backup.

**Implemented in 0.7.0 (trigger-test mode, gamepad mode).** The trigger-test open packet
`0x21 [4]=0x18 [5]=0x02` carries 22 column bitmasks at `[6..27]` (bit = row) selecting the physical
keys to monitor; leaving the test is `0x21 [4]=0x18 [5]=0x03`. While the test is active the keyboard
streams unsolicited travel events `0x21` with `packet[5]=0x01`, row at `[6]`, column at `[7]` and
travel at `[8..9]` little-endian (`index = row * 22 + col`). Gamepad mode write
`0x14 [1]=0x03 [4]=0x01 [5]=mode` is also exposed; it is write-only on the C80 (the mode is derived
from the USB product id instead). `.NET`: `TriggerPackets.CreateTestOpenPacket/CreateTestClosePacket`,
`TriggerParser.TryParseTriggerEvent`, `SettingsPackets.CreateGamePadModeWritePacket`.

**Not implemented (documented only).** Calibration / ADC sub-commands
(`0x21 [4]=0x18 [5]=0x07..0x10`) and advanced key writes (`0x22`) are not exposed yet; calibration
has hardware side effects and is deliberately left out until it is needed.

### 3.18 Trigger-test events, gamepad mode and restore verified on the C80 (0.7.0)

- Trigger test (the "key test" / "прозвонка" page): `0x21 [4]=0x18 [5]=0x02` with 22 column bitmasks
  (`[6..27]`, bit = row) entered test mode; the keyboard then streamed `0x21 [5]=0x01` travel events
  for pressed keys (row `[6]`, col `[7]`, travel LE `[8..9]`). `0x21 [4]=0x18 [5]=0x03` left the mode
  and normal typing returned immediately. No configuration is changed by the test.
- Gamepad mode: `0x14 [1]=0x03 [4]=0x01 [5]=0` sent and acknowledged; the C80 only reports mode 0
  (product `QK75EHEARGB`), non-zero modes are not verified on this hardware and correspond to the
  gamepad PIDs `0xC366`/`0xC367`. The setting is write-only (not readable back).
- Restore: `opencidoo restore --in backup.json` wrote all sections (lighting main/side + per-key
  L0/L1, keymap default/Fn, 10 macros, SOCD, switch types, dead band, 132 triggers, lock flags,
  poll rate, gamepad mode) and verified each by read-back. Live on a backup of the 46-key heart
  motif: every section reported `verified` and the per-key layer read back 46 keys.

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

- Advanced key writes (`0x22`) and calibration / ADC sub-commands (`0x21 [4]=0x18 [5]=0x07..0x10`):
  payloads known from the vendor app, not implemented in the CLI yet.
- Switch type code table: the C80 normalised a written `0x14` to `0x07`; the full mapping and
  the effect of each switch type on actuation are not documented yet (factory value is `0x13`).
- Macro delay-field semantics (delay before vs. after a step) and physical execution of a bound
  macro were verified only by read-back, not by pressing keys in an automated test.
- Advanced keys / macro / special-key binding codes (`0x12`, `0x13`, `0x17`, `0x18`, `0x19`) are
  documented from the app only; standard HID keys and macro bindings (`0x10`) were written to
  hardware.
- Whether lighting and keymap writes survive a physical replug without an explicit storing wait
  (the vendor app only polls the storing flag after keymap writes). The storing flag was never
  observed asserted on the tested C80.
- Sleep timer write over USB is unverified (the C80 does not report sleep timers when wired);
  verify in Bluetooth / 2.4 GHz mode.
- Vendor-specific key codes (`0x01` Fn, `0x10` macro, `0x12` special, `0x13` combo, `0x17` advanced,
  `0x18`/`0x19` gamepad) are documented from the app only; only standard HID keys (`code1 = 0x00`)
  were written to hardware so far.
- Whether commands differ in Bluetooth / 2.4 GHz modes (handshake `mode` byte `0x01` / `0x02`);
  sleep timer and preset-index query are expected to work there (untested — tested unit is wired USB).
- Meaning of `packet[4] = 0x11` in the handshake response.
- Full `0x21` sub-command map for calibration and ADC (`0x02`/`0x03` trigger-test open/close and the
  event format are known, see 3.17).
- Source of the default keymap/layout metadata (vendor layout JSON is not stored on the device) —
  needed for the UI key names/positions.
- Bootloader / firmware update flow (`0x0B`) — documented only for completeness, not implemented.

## 6. Verification log

| Date | Firmware | What was checked |
|---|---|---|
| 2027-01-01 | `V3.22.00` | USB enumeration, handshake `0x01`, product info `0x0D` (pages 0 and 1), serial `0x15` — via `opencidoo info` / `opencidoo dump` (raw Win32 HID, no third-party libraries) |
| 2027-01-01 | `V3.22.00` | Full read-only configuration backup (`opencidoo backup`, 1.9 s, ~450 packets): lighting lists and configs (main + side), custom light L0/L1 (8 pages each), keymap default/Fn (10 pages each), Fn editability, 10 macro slots, advanced keys, SOCD data/power, switch types, dead band, trigger config, 132 per-key trigger slots, poll rate — all decoded and round-tripped in JSON |
| 2027-01-01 | `V3.22.00` | Lighting writes: main config (`0x07`) via `opencidoo light set main` and per-key colours (`0x09`, L0, 8 pages ACKed) via `opencidoo light perkey set`; read-back matched after every write; per-key write switched main mode to 10 automatically; original state (config + L0 colours) restored and verified; side config untouched |
| 2027-01-01 | `V3.22.00` | Keymap and settings writes: default layer slot 68 (A) → B and Fn layer slot 69 (S) → C via `opencidoo keys set` (10 pages ACKed per layer, storing flag polled, read-back matched), both cleared back to empty; lockWin toggled 1 → 0 → 1 with handshake verification; poll rate 8 → 4 → 8 with read-back verification; original state restored |
| 2027-01-01 | `V3.22.00` | Macro writes: slot 0 with steps `B down delay 30, B up delay 10` via `opencidoo macros set` (5 pages ACKed, read-back matched), bound to default key slot 68 (A) via `opencidoo macros bind` (keymap read-back `code1=0x10 hid=0x04 code3=0x00`), unbound with `opencidoo keys clear`, macro slot cleared with `opencidoo macros clear` (delMacroValue + zero image, read-back unassigned); original state restored |
| 2027-01-01 | `V3.22.00` | Magnetic settings: trigger key 68 travel 170 → 200 → 170 (read-back verified each step) and `trigger reset` (all 132 keys back to defaults); dead band key 68 top=5 bottom=7 → read-back matched 264-byte image → zero reset; axis key 68 0x14 normalised to 0x07 by firmware, restored 0x13; SOCD config #0 written/read back, cleared, power on/off read back; final state equals pre-test backup |
| 2027-01-01 | `V3.22.00` | 0.7.0: trigger-test mode `0x21 [4]=0x18 [5]=0x02/0x03` open/close live, unsolicited `0x21 [5]=0x01` travel events parsed; gamepad mode `0x14 [1]=0x03 [4]=0x01 [5]=0` acknowledged (write-only); `opencidoo restore --in` of the 46-key heart backup verified every section by read-back (lighting, keymap, macros, SOCD, axis, dead band, 132 triggers, settings) |
