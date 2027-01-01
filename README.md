# cidoo-c80-driver

[English](README.md) | [Русский](README.ru.md)

An offline, native Windows control app for the **CIDOO C80** keyboard — a replacement for the
vendor's browser-only WebHID configurator (`cidoo.illumipc.com`).

> **Status:** stages 1–7 done — protocol core, raw Win32 HID transport, diagnostic CLI, full
> read-only configuration backup, lighting/keymap/settings/macro/magnetic writes and the WPF desktop
> app (Fluent UI in the style of Wintoys) are implemented and verified on a real C80 over USB
> (158 unit tests pass). Firmware/bootloader is out of scope.

The keyboard is a standard USB HID device. Its vendor configurator is a web page that talks to the
keyboard through WebHID, and the protocol is plain binary reports. Nothing in the device requires
the browser, the cloud, a kernel driver or any vendor software. This project reimplements that
protocol directly on top of Windows HID APIs.

## Device

| | |
|---|---|
| Model | CIDOO C80 |
| USB VID / PID | `0x2E3C` / `0xC368` |
| Config interface | HID collection, usage page `0xFF1B`, usage `0x91` (vendor-defined) |
| Reports | 64 bytes on the wire: report ID `0x01` + 63-byte payload |
| Product info (`0x0D`) | `W669,34,KB,ML,QK75EHEARGB,V3.22.00` |
| Build timestamp (`0x0D` page 1) | `Aug 20 2026,14:41:39` |
| Capabilities (handshake `0x01`) | any-key calibration, custom per-key lighting, more-switch, poll rate, dead band, music rhythm, report key settings, SOCD, gamepad mode, rapid trigger (RS / RKRT), calibrated, lockWin |

The C80 reports the product id `QK75EHEARGB` and advertises magnetic-switch capabilities in its
handshake (any-key calibration, dead band, rapid trigger RS / RKRT, gamepad mode), which is why the
vendor app exposes those settings next to the usual lighting, remapping and macro features.

## How it works

- Transport: HID report ID `0x01`, 63-byte packets, command byte first (`packet[0]`).
  See [docs/protocol.md](docs/protocol.md) ([Русский](docs/protocol.ru.md)).
- The official web driver is analysed in
  [docs/web-driver-research.md](docs/web-driver-research.md) ([Русский](docs/web-driver-research.ru.md)).
- No authentication, encryption or signing on the device side: any process that can open the HID
  collection can configure the keyboard. On Windows that is `CreateFile` + `ReadFile` / `WriteFile`
  in user mode, no kernel driver and no administrator rights.

## Stack

| Layer | Choice | Why |
|---|---|---|
| Language / runtime | C# 12, .NET 8 (LTS) | Installed SDK, fast desktop development, single self-contained `.exe` |
| HID transport | Raw Win32 (`setupapi.dll`, `hid.dll`, `kernel32.dll`) via P/Invoke | Zero third-party dependencies; verified on the C80; full control over timeouts, cancellation and hot-plug |
| Core protocol | `Cidoo.Core` class library, no UI or Win32 dependencies | Unit-testable packet codecs, command queue, device session |
| GUI | WPF (MVVM, no heavy framework) | Mature, ships with the .NET Windows Desktop runtime, no NuGet/packaging overhead |
| CLI / diagnostics | `Cidoo.Cli` console tool (`cidoo.exe`) | `probe`, `info`, `dump`; used to capture and verify protocol behaviour |
| Tests | xUnit | Golden-packet tests built from live captures |

### UI direction

The app follows the **style of Wintoys** — Fluent Design, not a copy of its layout or assets:
Mica window backdrop via DWM, custom title bar, a left navigation rail with icons, rounded card
sections, Segoe UI Variable typography, light/dark theme following the system, accent colour
support. Implemented in WPF with custom styles in stage 7.

Alternatives considered: Rust + egui/Tauri (no Rust toolchain installed, more UI work), C++/Qt
(heavy toolchain), Python + Qt/hidapi (not native, awkward packaging), Electron/Tauri reusing the
vendor web app (not native, still depends on WebHID quirks and the obfuscated vendor bundle).

## Repository layout

```
src/
  Cidoo.Core/            net8.0 — protocol codecs, DeviceSession, Lighting/Keymap/Settings/Macro/Magnetic services, backup
  Cidoo.Hid/             net8.0-windows — Win32 HID transport (SetupAPI + overlapped I/O)
  Cidoo.Cli/             net8.0-windows — cidoo.exe: probe | info | dump | backup | light | keys | settings | macros | magnetic
  Cidoo.App/             net8.0-windows WPF desktop app (Cidoo.exe)
tests/
  Cidoo.Core.Tests/      xUnit tests (live-capture golden packets, session behaviour, backup JSON)
docs/
  protocol.md            Reverse-engineered C80 HID protocol
  backup-format.md       JSON backup format (schema v1)
  web-driver-research.md How the official online driver is built and loaded
  architecture.md        Architecture, safety rules, roadmap
  *.ru.md                Russian translations (linked from each English page)
tools/
  research/              Helpers for inspecting the vendor bundle (dev-only, not shipped)
research/                Local-only: vendor app.js dumps and scratch scripts (gitignored)
```

`research/` is not published: it contains the vendor's JavaScript bundle. The repository only
contains our own documentation and code.

## Building and running

Requires Windows 10/11 and the .NET 8 SDK (or newer).

```powershell
dotnet build Cidoo.sln
dotnet test Cidoo.sln
dotnet run --project src/Cidoo.Cli -- probe
dotnet run --project src/Cidoo.Cli -- info
dotnet run --project src/Cidoo.Cli -- dump
dotnet run --project src/Cidoo.Cli -- backup
dotnet run --project src/Cidoo.Cli -- light get
dotnet run --project src/Cidoo.Cli -- keys get --layer default
dotnet run --project src/Cidoo.Cli -- settings get
dotnet run --project src/Cidoo.Cli -- macros get
dotnet run --project src/Cidoo.Cli -- magnetic get
```

`cidoo info` on a connected C80:

```
Device       : CIDOO C80 (0x2E3C:0xC368)
Interface    : usagePage=0xFF1B usage=0x0091 reports 64/64
Product      : QK75EHEARGB
Firmware     : V3.22.00
Product raw  : W669,34,KB,ML,QK75EHEARGB,V3.22.00
Serial       : (empty)
Mode         : USB
Battery      : 0% (status 0x00)
Tri-mode     : 0x00
Capabilities : IsSocd, IsAnyKeyCalibration, IsCustomLight, IsMoreSwitch, IsPollRate, IsDeadBand,
               IsMusicRhythm, IsReportKeySettings, IsGamePad, IsRS, IsRKRT, IsCalibrated, LockWin
SupportData  : 00 00 00 00 00 00 00 00 00 01 00 00 7F 1C 01 01 00 00
```

- `probe [--vid 2E3C] [--pid C368] [--all]` — list HID interfaces, marking the `[config]` one.
- `info [--path ...]` — handshake, product info, serial number, decoded capabilities.
- `dump [--path ...]` — raw TX/RX hex for those commands.
- `backup [--out file.json] [--no-triggers] [--no-trace]` — read the whole configuration
  (read-only) into a JSON backup; format in [docs/backup-format.md](docs/backup-format.md)
  ([Русский](docs/backup-format.ru.md)).

`cidoo backup` on a connected C80 (~1.9 s, ~450 raw packets):

```
Backup written: ...\cidoo-c80-backup-20270101-123456.json (264432 bytes, 448 raw packets)
  device     : QK75EHEARGB, firmware V3.22.00, build Aug 20 2026,14:41:39
  lighting   : main 14 mode(s) maxSpeed=4 maxBrightness=4 config=yes; side 0 mode(s) config=yes
  customLight: L0 8 page(s) complete, L1 8 page(s) complete
  keymap     : default 10 page(s) / 132 keys, fn 10 page(s) / 132 keys, fn-editable 1 key(s)
  macros     : 0 assigned of 10 slot(s)
  advanced   : 0 entr(y/ies) over 40 page(s)
  socd       : 0 config(s), power=off
  axis       : 132 key(s) over 3 page(s)
  deadband   : 132 key(s) over 5 page(s)
  triggers   : 132 key(s) read, 0 failed, config=yes
  settings   : poll rate 8000 Hz, sleep timer n/a, locks [win]
```

Notes: the C80 returns zeroes for keymap entries at firmware defaults (only overrides are stored);
unused macro slots are all `0xFF`; the backup stores both parsed fields and the raw page packets so
a future restore can write back exactly what was read.

`cidoo light` — lighting read/write (each write is verified by reading the value back):

```
cidoo light get
cidoo light set main --brightness 4 --speed 1 --fg FF8800 --bg 000000 --direction 0
cidoo light perkey get --layer 0|1 [--all]
cidoo light perkey set --layer 0 --index 12 --color FF0000 [--index 13 --color 00FF00 ...]
cidoo light perkey set --layer 0 --fill 202020
```

- `light set <main|side>` is a read-modify-write: only the passed fields change; the CLI prints the
  old config, the sent config and the read-back config (exit code 1 if read-back differs).
- `light perkey set` is a read-modify-write of all 8 colour pages (132 keys): the device ACKs every
  page; if ACKs are not supported the remaining pages are sent fire-and-forget.
- Writing per-key colours makes the C80 switch the main light to mode `10` (custom per-key mode)
  automatically; the side-light config is not touched. Write `light set main --mode <old mode>`
  (e.g. `2`) to return to the previous effect.

`cidoo keys` — keymap layers (each write is a read-modify-write of the full 528-byte layer, 10 pages
with ACK, storing-flag wait, then read-back verification):

```
cidoo keys get [--layer default|fn] [--all]
cidoo keys set --layer default --index 68 --key B          # slot 68 (A) now emits B
cidoo keys set --layer fn --index 69 --key C               # Fn layer, slot 69 (S) -> C
cidoo keys set --layer default --index 0 --code1 0 --hid 0x04 --code3 0 --code4 0
cidoo keys clear --layer default --index 68                # back to firmware default (zeros)
```

- `--key NAME` accepts C80 key names (`A`..`Z`, `0`..`9`, `Esc`, `F1`..`F12`, `Space`, `Enter`,
  `Backspace`, arrows, modifiers, punctuation; see `C80KeyLayout.Keys`). `--index 0..131` is the
  device matrix slot. Standard HID keys write `code1=0x00, hid=HID usage`; vendor-specific codes can
  be written with `--code1/--hid/--code3/--code4`.
- A zero slot is a firmware default; non-zero slots are the overrides the device stores. C80
  acknowledges every page; the storing flag (`isStoringData`) is polled every 60 ms (it never
  asserted on the tested unit, so each write waits the 250 ms settle window; `--no-storing-wait`
  skips it).

`cidoo settings` — lock flags, poll rate, sleep timer:

```
cidoo settings get
cidoo settings set --lock-win 0            # verify via fresh handshake, then: --lock-win 1
cidoo settings set --poll-rate 4           # 1/2/4/8 kHz, verified by reading back
cidoo settings set --sleep-seconds 300 --standby-seconds 60
```

- Lock flags (`--lock-win`, `--lock-shift-tab`, `--lock-alt-f4`, `--lock-alt-tab`, `--six-key`,
  `--super-performance`) are written with `0x14` and verified by reading the handshake SupportData
  again. `--super-performance` is not supported on the C80.
- Sleep timer write uses the vendor packet layout (`0x14 [1]=0x01`), but the C80 does not report
  sleep timers over USB, so the CLI reports it as unverified on this transport.
- Changing the poll rate makes the keyboard re-enumerate on USB for a moment; a new CLI invocation
  started immediately afterwards may not find it yet (retry after ~0.5 s).

`cidoo macros` — macro slots (0x19):

```
cidoo macros get [--slot 0..9]
cidoo macros set --slot 0 --steps "B:down:30,B:up:10"
cidoo macros bind --slot 0 --layer default --index 68      # key slot 68 (A) runs macro slot 0
cidoo macros clear --slot 0
```

- `--steps` is a comma-separated list of `KEY:down|up[:delay[:type]]`: KEY is a C80 key name or a raw
  HID usage (`0xNN`), delay (0..65535 ms) is stored in that step's 16-bit delay field, type is
  0..15 (default 0 = keyboard key). Up to 62 steps per macro.
- `macros set` writes the whole 256-byte slot image as 5 pages ([1] = slot number, [4] = 58/24
  bytes); the C80 ACKs every page with `0x19 [1]=slot`, and the CLI verifies the read-back.
- `macros bind` writes the keymap slot (`code1=0x10`, `hidCode` = physical key's HID usage,
  `code3` = macro slot) with the usual 10-page ACK + storing wait + read-back. `macros clear`
  sends `delMacroValue` (`0x19 [1]=0x03 [4]=slot`) and rewrites the slot with zeroes; key bindings
  are not removed automatically — use `keys clear`.
- Note: the vendor editor fills step `i`'s delay with step `i+1`'s delay when writing; this CLI
  stores each step's delay as given (round-trip identity). The firmware meaning of the delay field
  and the physical playback of a bound macro were verified only by read-back, not by an automated
  key-press test.

`cidoo magnetic` — magnetic switch settings (triggers, dead band, switch types, SOCD):

```
cidoo magnetic get
cidoo magnetic trigger get [--index 68] [--all]
cidoo magnetic trigger set --index 68 --mode 0 --travel 200 --interval1 1 --interval2 1
cidoo magnetic trigger reset
cidoo magnetic deadband get [--nonzero]
cidoo magnetic deadband set --index 68 --top 5 --bottom 7
cidoo magnetic deadband reset
cidoo magnetic axis get
cidoo magnetic axis set --index 68 --switch 0x13
cidoo magnetic socd get
cidoo magnetic socd power on|off
cidoo magnetic socd set-config --index 0 --state 1 --model 0 --key1 A --key2 B
cidoo magnetic socd clear-configs
```

- Trigger values are raw 16-bit units from the trigger config (`0.01 mm` on the C80; travel 170 =
  1.70 mm, range 0.10–3.40 mm). `trigger set` groups the given keys and sends one packet per
  variant, then verifies each key's read-back; `trigger reset` sends `0x21 [4]=0x18 [5]=0x06`.
- `deadband set` is a read-modify-write of the 264-byte image (5 pages, ACK, read-back verified);
  `axis set` is a read-modify-write of the 132-byte switch image (3 pages, ACK). Note: the C80
  normalises unknown switch codes when writing (0x14 was read back as 0x07; factory value is
  0x13), and the CLI reports a mismatch if that happens.
- `socd` reads/writes the two 40-byte data pages (`state, model, keyCode1, keyCode2` per entry) and
  the power bit; key names or raw HID usages are accepted for key1/key2.
- Not exposed yet: calibration/ADC/trigger-test sub-commands, advanced keys (`0x22`), gamepad mode.

## Desktop app

`src/Cidoo.App` is a WPF app styled after Wintoys / Fluent Design (not a clone): Mica backdrop via
DWM, custom title bar, left navigation rail, rounded cards, Segoe UI Variable, light/dark theme
following Windows (toggle in the title bar), accent colour. It talks to the keyboard through the same
`Cidoo.Core` services as the CLI, so every write is acknowledged, flash-waited where needed and
verified by reading the value back.

![Lighting page in light theme](docs/images/app-lighting.png)

![Settings page in dark theme](docs/images/app-settings-dark.png)

```powershell
dotnet run --project src/Cidoo.App
# or the built executable:
src\Cidoo.App\bin\Debug\net8.0-windows\Cidoo.exe [device|lighting|keys|macros|magnetic|settings|about] [light|dark]
```

- **Device** — product, firmware, build timestamp, serial, connection mode, battery, capabilities
  chips, raw SupportData; Refresh and **Save backup…** (JSON, same format as `cidoo backup`).
- **Lighting** — main/side effect config (channel, effect, brightness, speed, direction,
  foreground/background colours, timer, full colour, power) with read-back; per-key colour editor
  with a visual 75% keyboard layout, palette, hex input, fill/clear and layer write (L0/L1).
- **Keys** — visual default/Fn layer keymap: click a key, assign a standard HID key or reset it to
  default; non-default bindings are highlighted and badged (macro bindings show `M<slot>`).
- **Macros** — 10 slots, step editor (key, press/release, delay), save/clear, bind to a key on the
  default or Fn layer.
- **Magnetic** — per-key trigger settings (single slot or all 132), dead band, switch types, SOCD
  power/configs.
- **Settings** — lock flags, polling rate, sleep-timer reference; verified by read-back.
- **About** — version and disclaimer.

Limitations of the app for now: UI text is English only; backup restore from a JSON file, advanced
keys, calibration/ADC and gamepad mode are not in the UI yet (all available Core/CLI reads still
work; see the roadmap).

## Roadmap

- [x] **1. Core + CLI**: HID enumeration, session queue with matching/retries, handshake, product
  info, serial, raw packet dump.
- [x] **2. Read & backup**: full configuration read (lighting, keymap, macros, advanced keys, SOCD,
  switch types, dead band, trigger settings, poll rate) into a JSON backup with raw packets.
- [x] **3. Lighting**: effect config (`0x07`/`0x08`) and per-key RGB (`0x09`), read-back verified
  on the C80.
- [x] **4. Keys & settings**: remapping (`0x18`, default and Fn layers with storing-flag wait), lock
  flags (`0x14`), poll rate (`0x21` sub `0x09`), sleep timer write (unverified over USB) — verified
  by read-back on the C80.
- [x] **5. Macros**: macro slots read/write (`0x19`, 5 pages ACKed), binding to keys via keymap
  `code1=0x10`, clear with `delMacroValue` + zero image — verified by read-back on the C80.
- [x] **6. Magnetic settings**: per-key triggers (`0x21` [4]=`0x18`), dead band (`0x26`), SOCD
  (`0x24`), switch types (`0x25`) — written and verified by read-back on the C80. Calibration/ADC,
  advanced keys and gamepad mode are not exposed yet.
- [x] **7. WPF app**: Wintoys-inspired Fluent UI (Mica, navigation rail, cards, light/dark theme),
  device status + backup export, lighting editor with per-key canvas, keymap editor, macro editor,
  magnetic settings, settings pages — built and checked on a live C80.
- [ ] **8. Firmware / bootloader (`0x0B`)**: out of scope. It is the only brick-risk operation and
  stays deliberately unimplemented.
- Later ideas: restore a backup JSON into the device, calibration/ADC UI, advanced keys, gamepad
  mode, Russian UI localization.

## Safety principles

- Read everything from the keyboard before writing anything; keep a raw backup of the initial state.
- One command at a time, with matching on the response command byte, timeout and bounded retries
  (the vendor driver uses the same model: queue, 600 ms stale window, 5 ms write gap, heartbeat `0x01`).
- Never send `ENTER_BOOTLOADER` / firmware commands in normal operation.
- Every packet layout is verified against a live capture on the C80 before it is used for writes.

## Disclaimer

Unofficial, community-made project. Not affiliated with or endorsed by CIDOO / Witmod. Protocol
information was obtained by analysing the publicly served web configurator and observing HID
traffic on hardware we own, for interoperability. Vendor code is not redistributed.

## License

MIT — see [LICENSE](LICENSE).
