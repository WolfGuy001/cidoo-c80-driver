# Architecture

[English](architecture.md) | [Русский](architecture.ru.md)

Status: stack decided (C# / .NET 8, WPF, raw Win32 HID). Stages 1–3 (Core + Hid + CLI, full
read-only configuration backup, lighting writes) are implemented and verified on a real C80;
keymap/settings writes start at stage 4, the WPF app is stage 7.

## Principles

1. **Offline and self-contained.** No network calls at runtime. No browser. No vendor service.
2. **No kernel driver.** The keyboard is a standard HID device; user-mode HID APIs are enough.
3. **No third-party runtime dependencies for transport.** Raw P/Invoke to `setupapi.dll`,
   `hid.dll` and `kernel32.dll` is small, proven on the C80 and keeps the app supply-chain clean.
4. **Read before write, verify on hardware.** Every write feature is added only after its packet
   layout is confirmed by a live capture and the resulting state is observed on the keyboard.
5. **Capability gating.** UI and API expose only features reported by the handshake `SupportData`
   (and per-model metadata where needed).

## Projects

```
src/
  Cidoo.Core/            net8.0, no Win32/UI dependencies                     [implemented, stages 1-2]
    Protocol/            Packet, CommandId, parsers for status, product info, lighting,
                         keymap, custom light, macros, SOCD, axis, dead band, advanced keys,
                         trigger config / per-key data, poll rate, sleep timer
    Transport/           IHidTransport (63-byte packets, no report ID)
    Session/             CommandRequest, SessionOptions, DeviceSession (single + paged reads)
    Backup/              ConfigReader, DeviceBackup model, BackupJson                [stage 2]
    Commands/            LightingService + write packet builders (stage 3); typed write
                         requests for keys / settings / macros / magnetic               [stage 4+]
    Model/               editable profile models                                     [stage 4+]
    Profiles/            JSON profile export/import + restore logic                  [stage 4+]
  Cidoo.Hid/             net8.0-windows                                       [implemented, stage 1]
    HidDeviceEnumerator  SetupAPI enumeration, usage page/usage filter, metadata via access=0
    HidDevice            CreateFile + overlapped ReadFile loop + overlapped WriteFile
    Native/              P/Invoke declarations
    HotplugWatcher.cs    Device arrival/removal notification                  [stage 7 / later]
  Cidoo.Cli/             net8.0-windows, cidoo.exe                            [implemented, stages 1-3]
    probe | info | dump | backup | light
  Cidoo.App/             net8.0-windows WPF (MVVM)                            [stage 7]
tests/
  Cidoo.Core.Tests/      xUnit: live-capture golden packets, session, parsers, services, JSON [83 tests]
```

### Data flow

```
WPF ViewModel / CLI
        │  typed commands (e.g. SetLightConfig)
        ▼
DeviceSession  ──▶  IHidTransport (HidDevice)
  queue, one in-flight request      WriteFile: [0x01][cmd][params...]
  response matcher + timeout        Read loop:  [0x01][cmd][data...] → packet[63]
  retry policy, heartbeat           └─▶ pending waiter / PacketObserved / Trace
        ▼
Packet codecs (Cidoo.Core)
```

Implemented details (stage 1):

- `DeviceSession` serializes requests (`SemaphoreSlim`, one in flight), sets a response waiter
  before writing, matches responses (default: same command byte; product info: command `0x0D` and
  page 0), retries on per-attempt timeout (default 500 ms, 2 retries), and exposes `Trace`
  (every TX/RX packet) and `PacketObserved` (every incoming packet, including unsolicited ones).
- `HidDevice` opens the collection with `FILE_FLAG_OVERLAPPED`, runs a dedicated reader thread
  with an overlapped `ReadFile` + wait on (I/O event, cancellation), strips the report ID, pads
  to 63 bytes, and writes 64-byte reports (`0x01` + 63 bytes). Closing cancels pending I/O and
  joins the reader before releasing the handle.
- `HidDeviceEnumerator` opens collections with `desiredAccess = 0` for metadata, so keyboard/mouse
  collections can be listed too; only the `0xFF1B/0x91` collection is opened read/write.
- Paged reads (stage 2): `DeviceSession.ExecuteCollectAsync` sends a request and collects matching
  packets until a "last page" predicate fires or the device is idle for `idleTimeoutMs` after the
  last packet. The response timeout applies only to the first packet; paged reads retry only when
  no packet arrives at all. A `Timer` per attempt completes collection on idle; one request stays
  in flight on the shared request gate.
- `ConfigReader` (stage 2) reads the full configuration in protocol order: identity → lighting
  (main/side lists + configs, custom-light L0/L1) → keymap default/Fn pages + Fn editability →
  10 macro slots → advanced keys → SOCD data/power → switch types → dead band → trigger config +
  132 per-key trigger slots → poll rate, sleep timer, lock flags. Feature reads are gated by the
  handshake capability flags (`IsCustomLight`, `IsSocd`, `IsMoreSwitch`, `IsDeadBand`,
  `IsPollRate`); per-key trigger reads abort after 3 consecutive failures if nothing succeeded.
- Backup JSON (`docs/backup-format.md`) stores parsed fields, raw page packets per feature and a
  `transactions` list of every TX/RX packet (can be disabled).
- Lighting writes (stage 3): `LightingService` reads config/modes, writes the full `0x07`/`0x08`
  config packet (fire-and-forget, like the vendor app), reads/writes the 8 custom per-key colour
  pages with per-page ACK on `0x09 [1]=layer` (falls back to fire-and-forget if the first ACK
  times out), and the CLI verifies every write by reading it back. Writing per-key colours makes
  the C80 switch the main light to mode `10` automatically.

## Safety rules

- On connect: handshake `0x01`, product info `0x0D`, serial `0x15`; cache capabilities. No writes
  until the user asks or the app loads configuration for display.
- Before the first write in a session, offer/perform a raw backup dump.
- Capability checks before building any feature write; unsupported features are hidden/disabled.
- `ENTER_BOOTLOADER` (`0x0B`), firmware update and factory reset are never triggered implicitly;
  bootloader/firmware are out of scope until the rest is verified.
- Structured log of every TX/RX packet (hex) for diagnostics; no telemetry, no network.

## UI direction (stage 7)

Fluent Design **in the style of Wintoys**, not a clone of its layout or assets:

- Mica backdrop via `DwmSetWindowAttribute` (`DWMWA_SYSTEMBACKDROP_TYPE`, `DWMWA_USE_IMMERSIVE_DARK_MODE`,
  rounded corners) and a custom title bar extended into the client area.
- Left navigation rail with icons (Device, Lighting, Keys, Macros, Magnetic, Settings, About);
  page header + rounded card sections, toggle rows and sliders styled in Fluent style.
- Segoe UI Variable; light/dark theme following Windows; system accent colour.
- All custom styles live in `Cidoo.App/Themes` as WPF resource dictionaries; no WinUI/Windows App
  SDK dependency.

## Verification plan

| Phase | Deliverable | Verified by | Status |
|---|---|---|---|
| 0 | Research docs, decoder tool, live probe | Handshake + product info read from the C80 | done |
| 1 | `Cidoo.Hid` + `Cidoo.Core` session + CLI `info`/`dump` | CLI reproduces `docs/protocol.md` on the C80; 26 unit tests | **done** |
| 2 | Read full config (lighting, keymap, macros, settings) into a backup | Backup round-trips; changes after a manual edit are captured | **done** — `cidoo backup`, 1.9 s, 448 packets, 75 tests |
| 3 | Lighting writes (effects, per-key) | Change lighting from CLI, observe on device, persists after replug | **done (read-back)** — `cidoo light set`, `cidoo light perkey set`; 83 tests; original state restored. Replug persistence to be confirmed by hand |
| 4 | Keymap / Fn / settings writes | Remap a key, press it, verify; restore from backup | planned |
| 5 | Macros | Record and play a macro on hardware | planned |
| 6 | Magnetic settings (dead band, rapid trigger, SOCD, calibration, poll rate, gamepad) | Read-modify-write round-trip + observable effect | planned |
| 7 | WPF app | Manual use on the C80; works with network disabled | planned |

## Open decisions

- Whether to ship a portable self-contained single-file build (`dotnet publish -r win-x64
  --self-contained`) — proposed for releases.
- UI localization: English + Russian (follow the system language, with a manual switch).
