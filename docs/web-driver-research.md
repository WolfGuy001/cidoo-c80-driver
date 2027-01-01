# How the official online driver works

[English](web-driver-research.md) | [Русский](web-driver-research.ru.md) | [中文](web-driver-research.zh.md)

Notes from analysing `https://cidoo.illumipc.com/` (the configurator linked from
`cidootech.com/blogs/software/cidoo-c80-driver`).

## Loading chain

1. The page loads `boot.js`.
2. `boot.js` fetches `app.js` (~3 MB) and checks for the magic prefix `57 4D 4A 31` (`WMJ1`).
3. The rest of the file is XOR-ed with the repeating 16-byte key `witmod-app-0x5a`.
4. The decrypted bundle is executed with `eval(..., sourceURL = 'app.js')`.

The "encryption" is a fixed-key XOR; there is no key exchange, no signature check and no secret
on the device side.

## Obfuscation

After XOR decryption the bundle is still minified and obfuscated (obfuscator.io style):

- string literals live in a rotated array, encoded as base64 and passed through
  `decodeURIComponent`; the decoder is a small function (`b(n)` in the current bundle);
- property accesses become `obj[alias(0x1234)]` calls with local aliases (`const x = b`).

This is a speed bump, not protection. `tools/research/app-strings.mjs` loads the decoder from a
decrypted bundle and resolves any string index.

## Transport: WebHID

- Device selection: `navigator.hid.requestDevice({ filters: [...] })` with a long list of
  `{ vendorId, productId, usagePage: 0xff1b, usage: 0x91 }` filters covering many CIDOO/other
  models, including `{ vendorId: 0x2e3c, productId: 0xc368 }` (the C80).
- Opening: `device.open()`, then `device.sendReport(0x01, packet63)` and
  `device.addEventListener('inputreport', ...)`.
- Incoming events with `reportId === 0x01` are parsed: the 63-byte payload starts with the
  command byte.
- There is also a bridge (`window.qt` / `QWebChannel`) for embedding the same app in a Qt shell,
  but the device path is still plain HID reports.
- A heartbeat task sends a `0x01` packet periodically, and a queue/scheduler handles timeouts,
  retries and response matching.

No WebSocket/HTTP is used for device control; the cloud only serves the page.

## Protocol layers in the bundle

- **Legacy layer**: `class ahz` (send) + `class ahA` (parse responses) — event-based
  (`deviceStatus`, `lightConfig`, `sideLightConfig`, `customLightColors`, `lightModes`,
  `fnEditable`, `keyData`, `macroData`, `appFunctionTrigger`, `deviceAck`, `sleepTimer`, ...).
- **Newer layer**: a device manager with `execute({ name, packets, matcher, retries, timeout })`,
  a `DeviceController` (handshake, product info, serial, settings, bootloader entry, calibration,
  etc.) and a support/capability cache (`SupportData`).
- Command IDs live in the `ahM` enum (see `docs/protocol.md`).

## Feature areas exposed by the app

- Lighting: effect list, main-light and side-light config (mode, brightness, speed, foreground /
  background colour, direction, full colour, power, timer), per-key static colours, LED test,
  lighting sync.
- Keys: remapping on default and Fn layers, Fn-key editability, key/function trigger events.
- Macros: slot-based macro steps (key code, type, state, delay), copy/finish handling.
- Magnetic switches: any-key calibration, dead band, rapid trigger (RS / RKRT), SOCD / PRCS data,
  travel precision, switch type, poll rate, gamepad mode, DKS / MDS, presets.
- Settings: sleep/standby timers, Win/Alt/Ctrl lock flags, super performance, 6-key mode,
  factory reset, bootloader entry, dot-matrix screen (other models).
- Searchable strings in the app mention "online" firmware update flows; `0x0B` =
  `ENTER_BOOTLOADER`. Not needed for configuration and treated as out of scope.

## What this means for a native driver

- The keyboard listens on a normal HID collection; any process that can open the device path can
  talk to it. On Windows that is `CreateFile` + `WriteFile` / `ReadFile`, no kernel driver, no
  admin rights.
- A live probe (raw P/Invoke, no third-party libraries) from this project already received valid
  `0x01`, `0x0D` and `0x15` responses from the C80 — see `docs/protocol.md`.
- The only real risk is writing wrong data to the keyboard's flash, not access control. That is
  handled by read-first backups, capability gating and staged feature verification.
