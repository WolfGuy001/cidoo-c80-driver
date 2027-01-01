# OpenCidoo

[English](README.md) | [Русский](README.ru.md) | [中文](README.zh.md)

An offline, native Windows app and CLI for the **CIDOO C80** keyboard — a replacement for the
vendor's browser-only WebHID configurator (`cidoo.illumipc.com`).

> **Status:** version **0.7.0** — protocol core, raw Win32 HID transport, CLI, full configuration
> backup and restore, lighting / keymap / settings / macro / magnetic writes, and the WPF desktop
> app (localized in English, Russian and Simplified Chinese) are implemented and verified on a real
> C80 over USB (171 unit tests pass). Firmware/bootloader is out of scope.
>
> **Supported devices for now:** only the **CIDOO C80** (USB VID `0x2E3C` / PID `0xC368`). Other
> devices are planned for later releases.

The keyboard is a standard USB HID device. Its vendor configurator is a web page that talks to the
keyboard through WebHID, and the protocol is plain binary reports. Nothing in the device requires
the browser, the cloud, a kernel driver or any vendor software. OpenCidoo reimplements that protocol
directly on top of Windows HID APIs.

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

## How it works

- Transport: HID report ID `0x01`, 63-byte packets, command byte first (`packet[0]`).
  See [docs/protocol.md](docs/protocol.md) ([Русский](docs/protocol.ru.md), [中文](docs/protocol.zh.md)).
- The official web driver is analysed in
  [docs/web-driver-research.md](docs/web-driver-research.md)
  ([Русский](docs/web-driver-research.ru.md), [中文](docs/web-driver-research.zh.md)).
- No authentication, encryption or signing on the device side: any process that can open the HID
  collection can configure the keyboard. On Windows that is `CreateFile` + `ReadFile` / `WriteFile`
  in user mode, no kernel driver and no administrator rights.

## Stack

| Layer | Choice | Why |
|---|---|---|
| Language / runtime | C# 12, .NET 8 (LTS) | Installed SDK, fast desktop development, single self-contained `.exe` |
| HID transport | Raw Win32 (`setupapi.dll`, `hid.dll`, `kernel32.dll`) via P/Invoke | Zero third-party dependencies; verified on the C80; full control over timeouts, cancellation and hot-plug |
| Core protocol | `OpenCidoo.Core` class library, no UI or Win32 dependencies | Unit-testable packet codecs, command queue, device session, backup/restore |
| GUI | WPF (MVVM, no third-party packages) | Ships with the .NET Windows Desktop runtime, no NuGet/packaging overhead |
| CLI / diagnostics | `OpenCidoo.Cli` console tool (`opencidoo.exe`) | `probe`, `info`, `dump`, `backup`, `restore`, `light`, `keys`, `settings`, `macros`, `magnetic` |
| Tests | xUnit | Golden-packet tests built from live captures (171 tests) |

### UI design

The app follows **Fluent Design**: Mica backdrop via DWM, custom title bar, left navigation rail,
rounded cards, Segoe UI Variable typography, light/dark theme following Windows with a title-bar
toggle, accent colour and an original app icon (blue keycap with a pink heart). The interface is
available in English, Russian and Simplified Chinese; the language can be switched in the title bar
and is remembered in `%LOCALAPPDATA%\OpenCidoo\settings.json`.

## Screenshots

Per-key colour editor with the palette, hex input and a heart drawn on the keyboard layout
(English, light theme):

![Lighting page](docs/images/app-lighting.png)

| Русский | 中文 (dark theme) |
|---|---|
| ![Подсветка](docs/images/app-lighting-ru.png) | ![灯光](docs/images/app-lighting-zh.png) |

Settings in the dark theme (lock flags, polling rate, sleep timer, gamepad mode, language switch):

![Settings page in dark theme](docs/images/app-settings-dark.png)

Live key test ("прозвонка") — magnetic travel values are streamed from the keyboard while keys are
pressed, without changing any configuration:

![Key test page](docs/images/app-keytest.png)

## Repository layout

```
src/
  OpenCidoo.Core/        net8.0 — protocol codecs, DeviceSession, Lighting/Keymap/Settings/Macro/Magnetic
                         services, ConfigReader, ConfigRestorer, backup JSON
  OpenCidoo.Hid/         net8.0-windows — Win32 HID transport (SetupAPI + overlapped I/O)
  OpenCidoo.Cli/         net8.0-windows — opencidoo.exe: probe | info | dump | backup | restore | light |
                         keys | settings | macros | magnetic
  OpenCidoo.App/         net8.0-windows WPF desktop app (OpenCidoo.exe, Fluent UI, EN/RU/ZH)
tests/
  OpenCidoo.Core.Tests/  xUnit tests (live-capture golden packets, session, parsers, services, backup, restore)
docs/
  protocol.md            Reverse-engineered C80 HID protocol
  backup-format.md       JSON backup format (schema v1)
  web-driver-research.md How the official online driver is built and loaded
  architecture.md        Architecture, safety rules, roadmap
  *.ru.md, *.zh.md       Russian and Chinese translations (linked from each English page)
tools/
  research/              Helpers for inspecting the vendor bundle (dev-only, not shipped)
research/                Local-only: vendor app.js dumps and scratch scripts (gitignored)
```

`research/` is not published: it contains the vendor's JavaScript bundle. The repository only
contains our own documentation and code.

## Building and running

Requires Windows 10/11 and the .NET 8 SDK (or newer).

```powershell
dotnet build OpenCidoo.sln
dotnet test OpenCidoo.sln
dotnet run --project src/OpenCidoo.Cli -- probe
dotnet run --project src/OpenCidoo.Cli -- info
dotnet run --project src/OpenCidoo.Cli -- backup
dotnet run --project src/OpenCidoo.Cli -- restore --in backup.json
dotnet run --project src/OpenCidoo.App
```

The built CLI executable is `opencidoo.exe`; the app is `OpenCidoo.exe` and accepts optional
arguments: `OpenCidoo.exe [page] [light|dark] [en|ru|zh]`, where `page` is one of `device`,
`lighting`, `keys`, `macros`, `magnetic`, `keytest`, `settings`, `about`.

### CLI quick reference

- `opencidoo probe [--vid 2E3C] [--pid C368] [--all]` — list HID interfaces, marking `[config]`.
- `opencidoo info` — handshake, product info, serial number, decoded capabilities.
- `opencidoo dump` — raw TX/RX hex for those commands.
- `opencidoo backup [--out file.json] [--no-triggers] [--no-trace]` — read the whole configuration
  into a JSON backup; format in [docs/backup-format.md](docs/backup-format.md).
- `opencidoo restore --in file.json [--no-lighting] [--no-keymap] [--no-macros] [--no-triggers]` —
  write a backup back (lighting, keymap, macros, SOCD, switch types, dead band, triggers, settings)
  and verify every section by reading it back.
- `opencidoo light get | set <main|side> ... | perkey get|set ...` — lighting effect config and
  per-key colours (`0x07`/`0x08`/`0x09`).
- `opencidoo keys get | set | clear ...` — keymap layers (`0x18`, default and Fn, storing wait).
- `opencidoo settings get | set ...` — lock flags, poll rate, sleep timer.
- `opencidoo macros get | set | bind | clear ...` — macro slots (`0x19`).
- `opencidoo magnetic get | trigger ... | deadband ... | axis ... | socd ...` — magnetic settings
  (`0x21`, `0x24`, `0x25`, `0x26`).

Every write reports whether the keyboard acknowledged it (`ACK`) and verifies the result by reading
the value back. Examples:

```
opencidoo light set main --brightness 4 --speed 1 --fg FF8800
opencidoo light perkey set --layer 0 --index 68 --color FF2D55
opencidoo keys set --layer default --index 68 --key B
opencidoo macros set --slot 0 --steps "B:down:30,B:up:10"
opencidoo macros bind --slot 0 --layer default --index 68
opencidoo magnetic trigger set --index 68 --mode 0 --travel 200 --interval1 1 --interval2 1
opencidoo magnetic deadband set --index 68 --top 5 --bottom 7
opencidoo magnetic socd power on
```

## Desktop app

`src/OpenCidoo.App` is a WPF app styled with Fluent Design (see `docs/architecture.md`). It talks to
the keyboard through the same `OpenCidoo.Core` services as the CLI, so every write is acknowledged,
flash-waited where needed and verified by reading the value back.

- **Device** — product, firmware, build timestamp, serial, connection mode, battery, capability
  chips, raw SupportData; **Refresh**, **Save backup…** (JSON, same format as `opencidoo backup`)
  and **Restore from backup…** (asks for confirmation, restores every section and verifies it).
- **Lighting** — main/side effect config (channel, effect, brightness, speed, direction,
  foreground/background colours, timer, full colour, power) with read-back; per-key colour editor
  with a visual 75% keyboard layout, palette, hex input, fill/clear and layer write (L0/L1).
- **Keys** — visual default/Fn layer keymap: click a key, assign a standard HID key or reset it to
  default; non-default bindings are highlighted and badged (macro bindings show `M<slot>`).
- **Macros** — 10 slots, step editor (key, press/release, delay), save/clear, bind to a key on the
  default or Fn layer.
- **Magnetic** — per-key trigger settings (single slot or all 132), dead band, switch types, SOCD
  power/configs.
- **Key test** — live magnetic travel test ("прозвонка"): enters the firmware trigger-test mode,
  shows each key's travel on the keyboard canvas (optional max-travel latch). Stop or leaving the
  page returns the keyboard to normal typing; no configuration is changed.
- **Settings** — lock flags, polling rate, sleep timer (reference), gamepad mode; verified by
  read-back where the firmware allows it.
- **About** — version, supported devices (CIDOO C80 only for now) and disclaimer.

Additional behaviour:

- **Auto reconnect** — a background watcher checks the HID session every second and reconnects
  automatically after a cable replug or the brief USB re-enumeration caused by a poll-rate change;
  the current page reloads its data when the keyboard is back.
- **Languages** — English, Russian and Chinese in the title bar; switching rebuilds the current page
  in the new language without restarting the app.

## Localization

- UI: English (default), Russian, Simplified Chinese.
- Documentation: each page has `.ru.md` and `.zh.md` translations linked from its language switcher.
- CLI output stays in English.

## Known limitations

- Only the CIDOO C80 (USB) is supported for now; other devices are planned for later releases.
- Bluetooth / 2.4 GHz modes and the sleep-timer write are not verified (the C80 reports sleep timers
  only in wireless modes).
- Gamepad modes 1/2 correspond to the gamepad firmware PIDs (`0xC366` / `0xC367`); on the C80 only
  mode 0 was observed, non-zero modes are not verified on this hardware.
- Switch type codes are validated by the firmware (e.g. `0x14` is read back as `0x07`); the UI
  reports such mismatches. Factory value is `0x13`.
- Advanced keys (`0x22`) and calibration/ADC sub-commands are documented in `docs/protocol.md` but
  not exposed in the UI yet; the key test page covers live travel checking.
- Firmware update / bootloader (`0x0B`) is out of scope. It is the only brick-risk operation.
- The macro delay field semantics (before/after a step) and physical playback of bound macros are
  verified by read-back only, not by an automated key-press test.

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
