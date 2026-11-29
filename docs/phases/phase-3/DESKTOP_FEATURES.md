# Phase 3 Reference — Desktop Features & Diagnostics

## 1. Settings & Storage Contract

- File: `<AppEnvironment.DataDirectory>\settings.json`
- Fields (`EarPC.Bluetooth.AppSettings`):
  - `CloseToTray` (`bool`, default `true`)
  - `MinimizeToTray` (`bool`, default `false`)
  - `AutoReconnectPrompt` (`bool`, default `true`)
  - `LastDeviceName` (`string?`)
  - `LastDeviceAddress` (`string?`)
- In **Portable** builds/runs (`portable.mode` beside `NothingEarPC.exe` or `--portable`), `DataDirectory` resolves to `<ExeDir>\data\`.
- In **Installed** builds, `DataDirectory` resolves to `%LocalAppData%\NothingEarPC\`.

---

## 2. Single-Instance & Tray Behavior

- **Mutex**: `Local\NothingEarPC_Main_Mutex`
- **Pipe**: `NothingEarPC_Main_Pipe` (`"ACTIVATE"` triggers `MainWindow.RestoreFromTray()`)
- **Automated Test Bypass**: `--smoke-test` and `--mock-bt-test` skip `SingleInstanceManager` and `TrayIconService` so CI/test runs never conflict with an interactive user session.
- **Force Exit**: `TrayIconService` `"Quit"` menu item or `Shift + Close` invokes `MainWindow.ForceExit()`, bypassing `CloseToTray`.

---

## 3. Live Telemetry & Packet Diagnostics

- `desktop-shell.js` sends `{ type: "deviceStatus", model, batterySummary }` whenever `#prod_name` or battery DOM elements change on `MainControl_*`.
- `MainWindow` updates `BatteryPill` in the `42px` custom title bar and `TrayIconService.UpdateStatus(...)`.
- `SerialBridgeHost.Diagnostics` (`ProtocolDiagnosticsLog`, capacity `250`) captures `AUTH`, `OPEN`, `TX` (up to 32B hex preview), `RX`, and `CLOSE` events viewable via the title bar **Settings** button.
