# Phase 1 Architecture Reference (For Phase 2+ Implementation)

## 1. Component Overview

- **`EarPC.Bluetooth`** (`src/EarPC.Bluetooth/`)
  - `AppEnvironment`: Call `AppEnvironment.Resolve(args)` to obtain `IsPortable`, `DataDirectory`, `WebView2UserDataDirectory`, and `LogsDirectory`. Portable mode activates when `--portable` is passed or `portable.mode` exists beside `NothingEarPC.exe`.
  - `BluetoothProtocolConstants`:
    - `FastPairServiceUuid`: `df21fe2c-2515-4fdb-8886-f12c4d67927c`
    - `NothingSppServiceUuid`: `aeac4a03-dff5-498f-843a-34487cf133eb`
    - `VirtualOrigin`: `https://ear.local`
  - `IBluetoothSerialTransport` / `IBluetoothSerialPort` / `BluetoothPortDescriptor`: Phase 2 will implement `WinRtRfcommTransport` against these abstractions and inject a mock implementation in `EarPC.Tests`.

- **`EarPC.App`** (`src/EarPC.App/`)
  - `Services/VirtualAssetRouter`:
    - Indexes assembly resources prefixed with `ear-web/` (from `..\..\ear-web\res\**\*`) and overlays `desktop-ui/` (from `WebAssets\**\*`).
    - All `MainControl/MainControl_*.html` responses receive `<link href="/desktop-theme.css" rel="stylesheet" />` and `<script src="/desktop-shell.js"></script>` before `</head>`.
  - `MainWindow`:
    - Hosts `CoreWebView2` with `WebResourceRequested` bound to `https://ear.local/*`.
    - Handles `WebMessageReceived` JSON payloads (`type: "openBluetoothSettings" | "contextChanged" | "smokeCheck"`).

---

## 2. Phase 2 Integration Hook Points

1. **JS Polyfill Injection (`AddScriptToExecuteOnDocumentCreatedAsync`)**:
   - In `MainWindow.InitializeWebViewAsync()`, register the `navigator.serial` polyfill script before calling `core.Navigate(initialUrl)` so it executes before `nothing_connected.js`, `control.js`, and `bluetooth_socket.js` on every page load (`index.html` and `MainControl_*`).
2. **Host-to-JS & JS-to-Host Messaging (`Core_WebMessageReceived`)**:
   - Extend the `switch (type)` handler in `MainWindow.Core_WebMessageReceived` (or delegate to a dedicated `SerialBridgeHost` class) to handle `serial:getPorts`, `serial:requestPort`, `serial:open`, `serial:write`, `serial:close`, and `serial:forget`, posting `serial:rx` / `serial:disconnected` events back via `CoreWebView2.PostWebMessageAsJson`.
3. **Permission Continuity Across Page Navigation**:
   - When `requestPort` authorizes a device for `[SPP_UUID, FASTPAIR_UUID]`, `SerialBridgeHost` must retain the authorized `BluetoothPortDescriptor` entries in memory for both UUIDs so `MainControl_*.html` → `updateBudsInfo()` → `navigator.serial.getPorts()` finds the `SPP_UUID` port immediately without prompting again.
   - `index.html` calls `forgetAllDevices()` on load (`window.onload`), which clears prior grants cleanly at the start of a new connection session.
