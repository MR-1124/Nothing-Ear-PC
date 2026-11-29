# Phase 2 Report — Windows Bluetooth RFCOMM Transport & `navigator.serial` Bridge

**Status**: Complete & Verified  
**Date**: 2026-11-29  
**Target Framework**: `.NET 10 LTS` (`net10.0-windows10.0.19041.0`)

---

## 1. Summary of Implemented Work

1. **Native WinRT Bluetooth RFCOMM Transport (`src/EarPC.Bluetooth/WinRtRfcommTransport.cs`)**:
   - Discovers paired Bluetooth Classic RFCOMM endpoints via `RfcommDeviceService.GetDeviceSelector(RfcommServiceId.FromUuid(...))` and `DeviceInformation.FindAllAsync(...)` for both `FASTPAIR_UUID` (`df21fe2c-2515-4fdb-8886-f12c4d67927c`) and `SPP_UUID` (`aeac4a03-dff5-498f-843a-34487cf133eb`).
   - Connects via `StreamSocket` (`BluetoothEncryptionAllowNullAuthentication` with automatic fallback to `service.ProtectionLevel`) and exposes serialized `WriteAsync`, buffered `ReadAsync`, and clean `CloseAsync`/`DisposeAsync`.

2. **Native Bridge Host & Web Serial JS Polyfill**:
   - `SerialBridgeHost.cs` (`src/EarPC.Bluetooth/SerialBridgeHost.cs`): Handles `serial:getPorts`, `serial:requestPort`, `serial:open`, `serial:write`, `serial:close`, and `serial:forget` over WebView2 JSON messaging, streaming RX packets via `serial:rx` and unexpected remote disconnects via `serial:closed`.
   - Authorizes **all** requested service UUIDs (`FASTPAIR_UUID` + `SPP_UUID`) on the chosen physical device so `MainControl_*` pages immediately locate the `SPP_UUID` port via `navigator.serial.getPorts()` without showing a second picker.
   - `serial-polyfill.js` (`src/EarPC.App/WebAssets/serial-polyfill.js`): Injected via `AddScriptToExecuteOnDocumentCreatedAsync` before page scripts run; implements `navigator.serial`, `DesktopSerialPort.readable.getReader()`, and `DesktopSerialPort.writable.getWriter()` (specifically supporting `ear-web`'s `writeFrame()` pattern that calls `writable.getWriter()` + `writer.write()` + `writer.close()` per frame without locking out future frames).

3. **Nothing-Styled Native Device Picker (`src/EarPC.App/Dialogs/DevicePickerDialog.xaml`, `.xaml.cs`, `WpfDevicePicker.cs`)**:
   - Borderless dark dialog matching `MainWindow`, grouping physical Bluetooth devices by MAC address, showing live `CONNECTED` / `PAIRED` status pills, refresh re-scan, double-click connect, and a direct Windows Bluetooth Settings (`ms-settings:bluetooth`) shortcut when no devices are paired.

4. **Simulated Device Transport & End-to-End Integration (`src/EarPC.Bluetooth/MockNothingBluetoothTransport.cs`, `MainWindow.xaml.cs`)**:
   - Simulates Fast Pair 7-byte identification (`FEB1C7` Nothing Ear) and CRC-16 Nothing SPP replies (`0x4007` battery, `0x4042` firmware, `0x401E` ANC, `0x401F` EQ, and `0x70xx` set ACKs) for deterministic automated testing.

---

## 2. Verification & Test Results

| Check | Scope | Result |
|---|---|---|
| `dotnet test src/EarPC.slnx` | All Phase 1 tests (41) + `SerialBridgeHostTests` (4 tests covering MAC formatting, dual-UUID authorization, picker cancel `NotFoundError`, Fast Pair 7-byte RX, SPP battery/ANC ACK framing, and `forget`) | **45 / 45 Passed** (0 Failed, 0 Skipped) |
| `NothingEarPC.exe --smoke-test --portable` | WebView2 DOM load + `navigator.serial` bridge presence + zero HTTP `>= 400` responses | **Passed** (`SmokeExitCode=0`) |
| `NothingEarPC.exe --mock-bt-test --portable` | Full WebView2 E2E: `index.html` Connect → Fast Pair `FEB1C7` → `MainControl_twos` navigation → `initDevice()` → live DOM updates (`firmware = 1.0.1.54`, `battery-l` includes `85`, `battery-r` includes `90`) | **Passed** (`MockBtExitCode=0`) |

---

## 3. Handoff Notes for Phase 3

- Phase 3 will exercise additional device profiles & interactive flows (ANC changes, Chart.js EQ writes, gestures, disconnect recovery) and add desktop-native UX features (single-instance guard, system tray with battery/status & minimize/close-to-tray, and diagnostics/auto-reconnect).
