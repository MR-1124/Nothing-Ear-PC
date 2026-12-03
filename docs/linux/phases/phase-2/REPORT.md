# Linux Phase 2 Completion Report — BlueZ D-Bus RFCOMM, Device Picker & End-to-End MockBT

- **Date:** 2026-12-03
- **Status:** **PASSED (33 Linux unit tests, D-Bus `UNIX_FD` RFCOMM self-test, live WebKitGTK `--smoke-test` + `--mock-bt-test` in Ubuntu 24.04 Docker, cross-RID publish, Windows regression check)**

## Summary of Deliverables

1. **Managed BlueZ D-Bus Transport (`src/linux/EarPC.Linux.Bluetooth/`)**
   - `EarPC.Linux.Bluetooth.csproj` (`net10.0`, `Tmds.DBus 0.95.2`).
   - `DBus/BlueZDBusInterfaces.cs`: D-Bus interfaces for `org.freedesktop.DBus.ObjectManager`, `org.bluez.Device1`, `org.bluez.ProfileManager1`, and `org.bluez.Profile1` (`CloseSafeHandle`).
   - `BlueZDeviceParser.cs`: paired/connected endpoint parsing and friendly BlueZ D-Bus error mapping.
   - `BlueZProfileHandler.cs`: `IProfile1` connection rendezvous, `RequestDisconnection` tear-down, and leak-free FD disposal.
   - `LinuxRfcommFdStream.cs`: POSIX `poll`/`read`/`write` RFCOMM descriptor stream with `DangerousAddRef` safety.
   - `BlueZTransport.cs`: implements `IBluetoothSerialTransport` & `IAsyncDisposable`.
2. **GTK3 Device Picker & Full Serial Bridge Wiring (`src/linux/EarPC.Linux.App/`)**
   - `LinuxDevicePicker.cs`: modal GTK3 `GtkListBox` device chooser implementing `IDevicePicker`.
   - Updated `LinuxGtkInterop.cs`, `LinuxMainWindow.cs`, `Program.cs`, and `DbusRfcommSelfTest.cs`: full `SerialBridgeHost` integration, HeaderBar live context/battery pills, `deviceRecognized` persistence, `--mock` / `--mock-bt-test`, and `--dbus-rfcomm-test`.
   - Updated `LinuxVirtualAssetRouter.cs`: injects `/desktop-shell.js` and title update into `MainControl_*.html`.
3. **Tests (`src/linux/EarPC.Linux.Tests/`)**
   - `BlueZPhase2Tests.cs`: covers `BlueZDeviceParser`, `MapDBusException`, `BlueZProfileHandler` lifecycle, and `SerialBridgeHost` mock protocol flow.

## Verification Evidence

### 1. Linux Unit Test Suite (`EarPC.Linux.slnx`)
- Command: `dotnet test "src\linux\EarPC.Linux.slnx" --nologo`
- Result: **Passed — 33 passed, 0 failed, 0 skipped, Duration: 120 ms**.

### 2. Cross-Architecture Publish
- `dotnet publish "src\linux\EarPC.Linux.App\EarPC.Linux.App.csproj" -c Release -r linux-x64 --self-contained true --nologo` -> **Exited with code 0**
- `dotnet publish "src\linux\EarPC.Linux.App\EarPC.Linux.App.csproj" -c Release -r linux-arm64 --self-contained true --nologo` -> **Exited with code 0**

### 3. Live Ubuntu 24.04 Docker Verification (`earpc-ubuntu-smoke:24.04`)
All three integration runs passed sequentially with exit code **`0`**:
1. **`dbus-run-session -- /tmp/app/NothingEarPC --dbus-rfcomm-test`** (real session `dbus-daemon` + fake `org.bluez` + POSIX `socketpair` `UNIX_FD` transfer):
   ```text
   [EarPC D-Bus Test] ObjectManager + ProfileManager1 + NewConnection(UNIX_FD) + DuplexStream OK
   ```
2. **`dbus-run-session -- xvfb-run ... /tmp/app/NothingEarPC --smoke-test --portable`**:
   ```text
   [EarPC Linux Smoke] webkit4.1=True bridge=True serial=True button=True routeOk=True devices=20
   ```
3. **`dbus-run-session -- xvfb-run ... /tmp/app/NothingEarPC --mock-bt-test --portable`** (live WebKitGTK click `#scan_button` -> FastPair + SPP handshake -> `MainControl_twos` -> EQ/ANC `low`/`high` SPP commands -> carousel -> Light theme toggle -> `#mr1124_credit_line` -> `FlyoutState` -> remote disconnect redirect back to `index.html`):
   ```text
   [EarPC Linux MockBT] prod='ear' fw=1.0.1.54 batL='85% L' batR='90% R' eq=True anc=True ancHigh=True carousel=(0.00,0.00,1.00) theme=light credit=True flyout=True
   [EarPC Linux MockBT] Disconnect recovery back to index.html succeeded.
   ```

### 4. Windows Source Integrity & Regression Check
- `git diff --name-only -- "src/EarPC.Bluetooth" "src/EarPC.App" "src/EarPC.Tests" "src/EarPC.slnx" "packaging/EarPC.Installer" "scripts"` -> **Empty (0 files modified)**.
- `dotnet test "src\EarPC.slnx" --nologo` -> **Passed — 61 passed, 0 failed, 0 skipped**.

## Next Gate
Awaiting user confirmation to proceed to **Phase 3: System Tray (`StatusNotifierItem`), Tray Flyout UI, Background Auto-Connect Monitor, Unix Domain Socket Single-Instance, and XDG Autostart / Settings**.
