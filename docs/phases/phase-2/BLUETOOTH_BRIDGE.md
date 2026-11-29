# Phase 2 Reference — Bluetooth Bridge & Protocol Flow

## 1. End-to-End Connection Flow

1. **Page Load (`index.html`)**:
   - `serial-polyfill.js` is injected via `CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync` prior to DOM scripts.
   - `window.onload` detects `navigator.serial` and runs `forgetAllDevices()` (`getPorts()` → `close()` / `forget()`).
2. **Fast Pair Model Discovery (`nothing_connected.js`)**:
   - User clicks `#scan_button` → `scanNewDevicesFastpair()` calls:
     `navigator.serial.requestPort({ allowedBluetoothServiceClassIds: [SPP_UUID, FASTPAIR_UUID], filters: [{ bluetoothServiceClassId: FASTPAIR_UUID }] })`
   - `SerialBridgeHost` discovers paired RFCOMM endpoints for both UUIDs, groups by `BluetoothAddress`, and shows `DevicePickerDialog`.
   - Selecting a device authorizes **both** `FASTPAIR_UUID` and `SPP_UUID` `BluetoothPortDescriptor` entries in `_authorizedPorts`, returning the `FASTPAIR_UUID` port.
   - `nothing_connected.js` opens the Fast Pair port, reads 7 bytes (`[4 prefix][3-byte model ID]`), saves `model` & `sku` in `localStorage`, closes the port, and navigates to `MainControl_<codename>`.
3. **Navigation Continuity & SPP Control (`MainWindow.xaml.cs` + `control.js` + `bluetooth_socket.js`)**:
   - On `NavigationStarting`, `MainWindow` calls `_serialBridge.CloseAllOpenPortsAsync()` while keeping `_authorizedPorts` intact.
   - `MainControl_<codename>` calls `updateBudsInfo()` → `navigator.serial.getPorts()`, finds the pre-authorized `SPP_UUID` port (`aeac4a03-dff5-498f-843a-34487cf133eb`), opens it, and executes `initDevice()`.

---

## 2. JS ↔ C# Bridge Message Contract

| Direction | `type` | Payload Fields | Notes |
|---|---|---|---|
| JS → Host | `serial:getPorts` | `reqId` | Returns authorized `PortDto[]` |
| JS → Host | `serial:requestPort` | `reqId`, `filterServiceClassIds[]`, `allowedBluetoothServiceClassIds[]` | Opens `IDevicePicker`; returns primary `PortDto` or `NotFoundError` |
| JS → Host | `serial:open` | `reqId`, `portId`, `baudRate`, `bufferSize` | Opens `IBluetoothSerialPort` and starts `ReadLoopAsync` |
| JS → Host | `serial:write` | `reqId`, `portId`, `dataBase64` | Writes raw frame bytes to RFCOMM stream |
| JS → Host | `serial:close` | `reqId`, `portId` | Cancels read loop and closes RFCOMM socket |
| JS → Host | `serial:forget` | `reqId`, `portId` | Closes if open and removes port authorization |
| Host → JS | `serial:response` | `reqId`, `ok`, `data` / `errorName`, `error` | Resolves or rejects pending `callHost()` Promise |
| Host → JS | `serial:rx` | `portId`, `dataBase64` | Pushes incoming RFCOMM chunk to `port.readable` queue |
| Host → JS | `serial:closed` | `portId`, `error` | Ends `port.readable` stream on unexpected disconnect |

---

## 3. Important Web Serial Compatibility Note

`ear-web/res/js/bluetooth_socket.js` (`writeFrame`) acquires a writer (`SPPsocket.writable.getWriter()`), writes one frame, and immediately calls `await writer.close()` on every packet. `serial-polyfill.js` intentionally treats `writer.close()` as a per-frame flush/no-op so subsequent `writable.getWriter()` calls succeed while the RFCOMM socket remains open.
