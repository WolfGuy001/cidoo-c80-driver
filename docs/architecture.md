# Architecture (proposal)

Status: proposed. Stack: C# / .NET 8, WPF, raw Win32 HID (see `README.md`).

## Principles

1. **Offline and self-contained.** No network calls at runtime. No browser. No vendor service.
2. **No kernel driver.** The keyboard is a standard HID device; user-mode HID APIs are enough.
3. **No third-party runtime dependencies for transport.** Raw P/Invoke to `setupapi.dll`,
   `hid.dll` and `kernel32.dll` is small, proven on the C80 and keeps the app supply-chain clean.
4. **Read before write, verify on hardware.** Every write feature is added only after its packet
   layout is confirmed by a live capture and the resulting state is observed on the keyboard.
5. **Capability gating.** UI and API expose only features reported by the handshake `SupportData`
   (and per-model metadata where needed).

## Planned projects

```
src/
  Cidoo.Core/            net8.0, no Win32/UI dependencies
    Packets/             PacketBuilder, PacketReader, hex dump helpers
    Commands/            Typed requests/responses per feature (Handshake, ProductInfo, Lighting, ...)
    Session/             DeviceSession: single command queue, matcher, timeout/retries, heartbeat
    Model/               Capabilities, DeviceStatus, LightConfig, Keymap, Macro, MagneticSettings
    Profiles/            JSON profile export/import + raw backup format
  Cidoo.Hid/             net8.0-windows
    HidEnumerator.cs     SetupAPI enumeration filtered by VID/PID + usage page/usage
    HidDevice.cs         CreateFile, overlapped ReadFile loop, WriteFile, cancellation
    HotplugWatcher.cs    Device arrival/removal notification or polling
  Cidoo.Cli/             net8.0 console
    probe | info | dump | monitor | backup | restore
  Cidoo.App/             net8.0-windows WPF (MVVM)
tests/
  Cidoo.Core.Tests/      xUnit: packet codecs against captured bytes
```

### Data flow

```
WPF ViewModel / CLI
        │  typed commands (e.g. SetLightConfig)
        ▼
DeviceSession  ──▶  ITransport (HidDevice)
  queue, one in-flight request      WriteFile: [0x01][cmd][params...]
  response matcher + timeout        Read loop:  [0x01][cmd][data...] → packet[63]
  retry policy, heartbeat           └─▶ pending waiter / event subscribers
        ▼
Packet codecs (Cidoo.Core)
```

- The read loop runs on a dedicated background task; reports are read with overlapped I/O so the
  session can cancel cleanly on disconnect or timeout.
- Only one request is in flight. Requests that expect a response resolve when a packet matches
  their matcher; fire-and-forget writes complete when `WriteFile` succeeds.
- Session emits typed events (status updated, lighting changed, key event, disconnect) for the UI.

## Safety rules

- On connect: handshake `0x01`, product info `0x0D`, serial `0x15`; cache capabilities. No writes
  until the user asks or the app loads configuration for display.
- Before the first write in a session, offer/perform a raw backup dump.
- Capability checks before building any feature write; unsupported features are hidden/disabled.
- `ENTER_BOOTLOADER` (`0x0B`), firmware update and factory reset are never triggered implicitly;
  bootloader/firmware are out of scope until the rest is verified.
- Structured log of every TX/RX packet (hex) for diagnostics; no telemetry, no network.

## Verification plan

| Phase | Deliverable | Verified by |
|---|---|---|
| 0 | Research docs, decoder tool, live probe | Handshake + product info read from the C80 |
| 1 | `Cidoo.Hid` + `Cidoo.Core` session + CLI `info`/`dump` | CLI reproduces `docs/protocol.md` output on the C80 |
| 2 | Read full config (lighting, keymap, macros, settings) into a backup | Backup differs correctly after a manual change in the indicator/OSD; round-trip JSON |
| 3 | Lighting writes (effects, per-key) | Change lighting from CLI, observe on device, persists after replug |
| 4 | Keymap / Fn / settings writes | Remap a key, press it, verify; restore from backup |
| 5 | Macros | Record and play a macro on hardware |
| 6 | Magnetic settings (dead band, rapid trigger, SOCD, calibration, poll rate, gamepad) | Read-modify-write round-trip + observable effect (key tester / gamepad tester) |
| 7 | WPF app | Manual use on the C80; works with network disabled |

Unit tests cover codecs with captured packets; hardware checks are done manually through the CLI
and documented in `docs/protocol.md`.

## Open decisions

- WPF vs WinUI 3 (WPF proposed: no extra SDK/NuGet packaging).
- Whether to ship a portable self-contained single-file build (`dotnet publish -r win-x64
  --self-contained`) — proposed for releases.
- Localization of the UI (Russian / English).
