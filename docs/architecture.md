# Architecture

[English](architecture.md) | [Русский](architecture.ru.md)

Status: stack decided (C# / .NET 8, WPF, raw Win32 HID). Stages 1–7 (Core + Hid + CLI, full
read-only configuration backup, lighting/keymap/settings/macro/magnetic writes, WPF desktop app)
are implemented and verified on a real C80; firmware/bootloader is out of scope.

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
    Commands/            LightingService (stage 3), KeymapService + SettingsService + StoringWaiter
                         (stage 4), MacroService (stage 5), MagneticService: triggers, dead band,
                         axis/switch types, SOCD (stage 6)                                      [done]
    Model/               C80KeyLayout (82 physical keys -> 132 slots) + profile models       [stage 7]
    Profiles/            JSON profile export/import + restore logic                          [stage 7]
  Cidoo.Hid/             net8.0-windows                                       [implemented, stage 1]
    HidDeviceEnumerator  SetupAPI enumeration, usage page/usage filter, metadata via access=0
    HidDevice            CreateFile + overlapped ReadFile loop + overlapped WriteFile
    Native/              P/Invoke declarations
    HotplugWatcher.cs    Device arrival/removal notification                  [stage 7 / later]
  Cidoo.Cli/             net8.0-windows, cidoo.exe                            [implemented, stages 1-6]
    probe | info | dump | backup | light | keys | settings | macros | magnetic
  Cidoo.App/             net8.0-windows WPF (MVVM)                            [implemented, stage 7]
    MainWindow + Views (Device, Lighting, Keys, Macros, Magnetic, Settings, About)
    ViewModels (one per page, DeviceService with one serialized session)
    Themes/Light.xaml, Themes/Dark.xaml, Themes/Styles.xaml (Fluent controls, keyboard key button)
    Infrastructure/ThemeManager, WindowBackdrop (DWM Mica, dark title bar, rounded corners)
tests/
  Cidoo.Core.Tests/      xUnit: live-capture golden packets, session, parsers, services, JSON [158 tests]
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
- Keymap/settings writes (stage 4): `KeymapService` reads a layer as a 528-byte image (10 pages),
  writes all 10 pages with per-page ACK on `0x18 [1]=0x00/0x02` (fallback to fire-and-forget), then
  `StoringWaiter` polls the handshake `isStoringData` bit every 60 ms (250 ms settle window until a
  clean wait is observed, 2000 ms timeout). `SettingsService` writes lock flags (`0x14`), sleep
  timer (unverified on USB) and poll rate (`0x21` sub `0x09`); the CLI verifies flags via a fresh
  handshake and poll rate via its read command. `C80KeyLayout` provides physical key names and
  standard HID usages for `--key NAME`.
- Macro writes (stage 5): `MacroService` reads slots (5 pages) and writes a 256-byte slot image as
  5 pages (`0x19 [1]=slot`, ACK on `0x19 [1]=slot` per page with fire-and-forget fallback), clears
  with `delMacroValue` + zeroed image. Binding a macro to a key is a regular keymap slot
  (`code1=0x10`, `hidCode` = physical key usage, `code3` = macro slot) written via `KeymapService`.
- Magnetic settings (stage 6): `MagneticService` reads/writes per-key triggers (`0x21` [4]=`0x18`
  groups, fire-and-forget, read-back verified per key; reset sub `0x06`), dead band (`0x26`, 5
  pages with ACK) and switch types (`0x25`, 3 pages with ACK) with read-modify-write, SOCD data
  (`0x24`, 2 pages with ACK) and power toggle. Paged/ACK writes reuse the vendor pattern (100 ms
  ACK wait, fire-and-forget fallback). Calibration/ADC, advanced keys and gamepad mode are not
  exposed.
- Desktop app (stage 7): WPF MVVM, no third-party packages. `DeviceService` owns one HID
  session and serializes all page operations; each page ViewModel loads its data on activation and
  runs writes through the same Core services as the CLI. `WindowBackdrop` sets DWM rounded corners,
  dark title bar attribute and the Windows 11 Mica backdrop (`DWMWA_SYSTEMBACKDROP_TYPE = 2`,
  `DwmExtendFrameIntoClientArea(-1)`, transparent WPF background, `WindowChrome GlassFrameThickness=-1`);
  on older Windows it falls back to a solid themed background. Themes are two `ResourceDictionary`
  files (`Light.xaml` / `Dark.xaml`) swapped at runtime; controls (buttons, toggle switch, slider,
  text box, combo box, navigation list, key button, palette swatch) are styled in `Styles.xaml`.
  The visual keyboard uses the layout rectangles from `C80KeyLayout` on a 640 x 264 canvas and is
  shared by the Lighting per-key editor and the Keys page. The app accepts an optional startup page
  and theme override: `Cidoo.exe [page] [light|dark]`.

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
| 4 | Keymap / Fn / settings writes | Remap a key, press it, verify; restore from backup | **done (read-back)** — `cidoo keys set/clear`, `cidoo settings set`; slot A→B (default) and S→C (Fn), lockWin 1→0→1, poll rate 8→4→8; original state restored; 127 tests |
| 5 | Macros | Record and play a macro on hardware | **done (read-back)** — `cidoo macros set/bind/clear`; slot 0 with 2 steps written and read back, bound to key slot 68, unbound and cleared; 142 tests. Physical key-press playback left to manual check |
| 6 | Magnetic settings (dead band, rapid trigger, SOCD, calibration, poll rate, gamepad) | Read-modify-write round-trip + observable effect | **done (read-back)** — `cidoo magnetic trigger/deadband/axis/socd ...`; trigger key 68 170→200→170 + reset, dead band key 68 5/7 + reset, axis 0x14 normalised to 0x07 then restored 0x13, SOCD config + power on/off; final state equals pre-test backup; 158 tests. Calibration/ADC, advanced keys and gamepad mode not exposed |
| 7 | WPF app | Manual use on the C80; works with network disabled | **done** — Wintoys-style Fluent UI (Mica, nav rail, cards, light/dark), pages Device/Lighting/Keys/Macros/Magnetic/Settings/About; every page launched against a live C80 and checked visually (light + dark); CLI/Core writes verified; app writes call the same read-back-verified services. Remaining: backup restore UI, calibration/advanced keys/gamepad UI, RU localization |

## Open decisions

- Whether to ship a portable self-contained single-file build (`dotnet publish -r win-x64
  --self-contained`) — proposed for releases.
- UI localization: English + Russian (follow the system language, with a manual switch).
