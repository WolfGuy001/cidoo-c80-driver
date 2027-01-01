# cidoo-c80-driver

An offline, native Windows control app for the **CIDOO C80** keyboard — a replacement for the
vendor's browser-only WebHID configurator (`cidoo.illumipc.com`).

> **Status:** protocol research complete, application not written yet.
> Stack and architecture below are the current proposal and are not final.

The keyboard is a standard USB HID device. Its vendor configurator is a web page that talks to the
keyboard through WebHID, and the protocol is uncompressed, unencrypted binary reports. Nothing in
the device requires the browser, the cloud, a kernel driver or any vendor software. This project
reimplements that protocol directly on top of Windows HID APIs.

## Device

| | |
|---|---|
| Model | CIDOO C80 |
| USB VID / PID | `0x2E3C` / `0xC368` |
| Config interface | HID collection, usage page `0xFF1B`, usage `0x91` (vendor-defined) |
| Reports | 64 bytes on the wire: report ID `0x01` + 63-byte payload |
| Product info (`0x0D`) | `W669,34,KB,ML,QK75EHEARGB,V3.22.00` |
| Capabilities (handshake `0x01`) | any-key calibration, custom per-key lighting, more-switch, poll rate, dead band, music rhythm, report key settings, SOCD, gamepad mode, rapid trigger (RS / RKRT), calibrated, lockWin |

The C80 reports the product id `QK75EHEARGB` and advertises magnetic-switch capabilities in its
handshake (any-key calibration, dead band, rapid trigger RS / RKRT, gamepad mode), which is why the
vendor app exposes those settings next to the usual lighting, remapping and macro features.

## Proposed stack

| Layer | Choice | Why |
|---|---|---|
| Language / runtime | C# 12, .NET 8 (LTS) | Installed SDK, fast desktop development, single self-contained `.exe` |
| HID transport | Raw Win32 (`setupapi.dll`, `hid.dll`, `kernel32.dll` `CreateFile`/`ReadFile`/`WriteFile`) via P/Invoke | Zero third-party dependencies; verified on the C80 with a standalone probe; full control over timeouts, cancellation and hot-plug |
| Core protocol | `Cidoo.Core` class library, no UI or Win32 dependencies | Unit-testable packet codecs, command queue, device session |
| GUI | WPF (MVVM, no heavy framework) | Mature, ships with the .NET Windows Desktop runtime, no NuGet/packaging overhead |
| CLI / diagnostics | `Cidoo.Cli` console tool | `probe`, `info`, `dump`, profile backup/restore — also used to capture and verify protocol behaviour |
| Tests | xUnit | Golden-packet tests built from live captures |

Alternatives considered:

- **Rust + egui/Tauri** — nice single binary, but no Rust toolchain is installed and the UI work is
  larger for a one-person project.
- **C++/Qt** — heavy toolchain, slower iteration, no benefit here.
- **Python + Qt/hidapi** — fastest to prototype, but packaging a non-native-feeling app and
  shipping a Python runtime is worse for a long-lived utility.
- **Electron/Tauri reusing the vendor web app** — not native, still depends on WebHID quirks, and
  keeps the obfuscated vendor bundle in the loop. Rejected.

## Repository layout

```
docs/
  protocol.md            Reverse-engineered C80 HID protocol (commands, packets, flags)
  web-driver-research.md How the official online driver is built and loaded
  architecture.md        Planned native architecture, layers, safety rules, roadmap
tools/
  research/              Helpers for inspecting the vendor bundle (dev-only, not shipped)
src/                     Application code (to be added after stack approval)
tests/                   Test projects
research/                Local-only: vendor app.js dumps and scratch scripts (gitignored)
```

`research/` is not published: it contains the vendor's JavaScript bundle. The repository only
contains our own documentation and code.

## Roadmap

1. **Core + CLI**: HID enumeration, session with command queue/retries, handshake, product info,
   raw packet dump; capture the full default configuration (backup).
2. **Lighting**: effect config (commands `0x07`/`0x08`), per-key RGB (`0x09`).
3. **Keys**: remapping (`0x18`), Fn layer, Fn key state (`0x0E`), sleep timer (`0x14`), flag settings (`0x14` sub `0x01`).
4. **Macros** (`0x19`).
5. **Magnetic switches**: actuation/dead band, rapid trigger, SOCD, any-key calibration, poll rate,
   gamepad mode — gated by the handshake capability flags.
6. **WPF app**: device status, lighting editor, keymap editor, macro editor, settings, profile
   backup/restore.
7. **Firmware / bootloader (`0x0B`)**: out of scope initially. It is the only brick-risk operation
   and is deliberately deferred until everything else is proven on real hardware.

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
