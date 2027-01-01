# cidoo-c80-driver

[English](README.md) | [Русский](README.ru.md)

An offline, native Windows control app for the **CIDOO C80** keyboard — a replacement for the
vendor's browser-only WebHID configurator (`cidoo.illumipc.com`).

> **Status:** stages 1–3 done — protocol core, raw Win32 HID transport, diagnostic CLI, full
> read-only configuration backup and lighting writes (effect config + per-key colours) are
> implemented and verified on a real C80 over USB (83 unit tests pass). Keymap/settings/macros,
> magnetic settings and the WPF app come next.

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
  Cidoo.Core/            net8.0 — protocol codecs, DeviceSession, LightingService, backup reader
  Cidoo.Hid/             net8.0-windows — Win32 HID transport (SetupAPI + overlapped I/O)
  Cidoo.Cli/             net8.0-windows — cidoo.exe: probe | info | dump | backup | light
  Cidoo.App/             WPF app (stage 7, not created yet)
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

## Roadmap

- [x] **1. Core + CLI**: HID enumeration, session queue with matching/retries, handshake, product
  info, serial, raw packet dump.
- [x] **2. Read & backup**: full configuration read (lighting, keymap, macros, advanced keys, SOCD,
  switch types, dead band, trigger settings, poll rate) into a JSON backup with raw packets.
- [x] **3. Lighting**: effect config (`0x07`/`0x08`) and per-key RGB (`0x09`), read-back verified
  on the C80.
- [ ] **4. Keys & settings**: remapping (`0x18`), Fn layer, Fn key state (`0x0E`), sleep timer and
  flags (`0x14`).
- [ ] **5. Macros** (`0x19`).
- [ ] **6. Magnetic switches**: actuation/dead band, rapid trigger, SOCD, any-key calibration, poll
  rate, gamepad mode — gated by the handshake capability flags.
- [ ] **7. WPF app**: Wintoys-inspired Fluent UI, device status, lighting editor, keymap editor,
  macro editor, settings, profile backup/restore.
- [ ] **8. Firmware / bootloader (`0x0B`)**: out of scope initially. It is the only brick-risk
  operation and is deliberately deferred until everything else is proven on real hardware.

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
