# Linux Phase 2 Architecture — BlueZ D-Bus Transport, Profile1 RFCOMM & Device Picker

## 1. Overview

Phase 2 replaces the Windows WinRT Bluetooth layer with a pure managed Linux D-Bus implementation (`EarPC.Linux.Bluetooth`) backed by **BlueZ 5** and **`Tmds.DBus` (`0.95.2`)**, wired directly into the shared `SerialBridgeHost` protocol bridge without altering Windows code or calling root/privileged `rfcomm`/`sdptool` binaries.

```text
WebKitGTK DOM (serial-polyfill.js + desktop-shell.js)
        │  window.webkit.messageHandlers.earHost
        ▼
LinuxMainWindow  <──>  SerialBridgeHost (shared EarPC.Bluetooth)
                             │
         ┌───────────────────┴───────────────────┐
         ▼                                       ▼
   LinuxDevicePicker                      BlueZTransport
   (Modal GTK3 ListBox)          (org.freedesktop.DBus.ObjectManager
                                  + org.bluez.ProfileManager1
                                  + org.bluez.Profile1 UNIX_FD)
                                                 │
                                                 ▼
                                        LinuxRfcommFdStream
                                    (POSIX poll / read / write)
```

## 2. `EarPC.Linux.Bluetooth` Components

### 2.1 `BlueZDeviceParser`
Pure dictionary parser converting `org.freedesktop.DBus.ObjectManager.GetManagedObjects()` payloads into `BlueZManagedSnapshot`:
- **Adapters (`org.bluez.Adapter1`)**: extracts `Address`, `Alias`, and `Powered`.
- **Devices (`org.bluez.Device1`)**: tracks live `Connected` state per normalized uppercase MAC address, filters for `Paired == true`, matches `UUIDs` case-insensitively against requested service UUIDs (`FastPairServiceUuid` `df21fe2c-2515-4fdb-8886-f12c4d67927c` and `NothingSppServiceUuid` `aeac4a03-dff5-498f-843a-34487cf133eb`), and orders connected devices first.
- **`MapDBusException`**: maps `org.bluez.Error.NotReady`, `AlreadyConnected`, `InProgress`, `AuthenticationFailed`/`AuthenticationRejected`, `DoesNotExist`, `Failed`, `org.freedesktop.DBus.Error.AccessDenied`, and `ServiceUnknown` into actionable `IOException` guidance.

### 2.2 `BlueZProfileHandler` (`org.bluez.Profile1`) & `BlueZTransport`
- Registers one unprivileged `org.bluez.Profile1` object per requested UUID under `/io/earpc/bluez/p<pid>/<uuid>` with options `Role = "client"`, `AutoConnect = false`, `RequireAuthentication = false`, `RequireAuthorization = false` on `/org/bluez` (`org.bluez.ProfileManager1`).
- Before calling `org.bluez.Device1.ConnectProfile(uuid)` (bounded by a 10-second timeout), installs a pending `TaskCompletionSource<CloseSafeHandle>` waiter keyed by D-Bus device `ObjectPath`.
- Receives the kernel RFCOMM socket file descriptor in `Profile1.NewConnection(device, fd, fdProperties)`, hands ownership to `LinuxRfcommFdStream`, wires `RequestDisconnection` to tear down the active `BlueZRfcommPort`, and disposes any unsolicited FDs immediately to prevent descriptor leaks.

### 2.3 `LinuxRfcommFdStream`
- Wraps `SafeHandle` (`CloseSafeHandle`) using `DangerousAddRef` / `DangerousRelease` around POSIX `libc` `poll`, `read`, and `write`.
- Polls in 150ms slices on `POLLIN` / `POLLOUT`, handles `EINTR` and `EAGAIN`, detects remote disconnect cleanly (`POLLHUP` / EOF returning `0`), and serializes writes via `SemaphoreSlim`.

## 3. Native GTK Device Picker & WebKit Host Bridge Wiring

- **`LinuxDevicePicker`** (`EarPC.Linux.App/LinuxDevicePicker.cs`): modal GTK3 `GtkListBox` picker window matching Light/Dark themes, showing paired/connected status pills, MAC address, endpoint count, double-click / Enter selection (`row-activated`), async `Refresh` button, and distro-aware `Bluetooth Settings` launcher (`gnome-control-center bluetooth`, `kcmshell6`/`kcmshell5 kcm_bluetooth`, `blueman-manager`, `blueberry`).
- **`LinuxMainWindow` Bridge Updates**:
  - Wires `SerialBridgeHost` with `BlueZTransport` + `LinuxDevicePicker` (or `MockNothingBluetoothTransport` + auto-picker under `--mock-bt-test` / `--mock`), marshaling all background RX frames onto the GTK loop via `g_idle_add` (`GCHandle` trampoline).
  - Handles `deviceRecognized`, `deviceStatus` (HeaderBar battery pill), `contextChanged` (HeaderBar context badge), `flyoutState`, `openDiagnostics` (`ProtocolDiagnosticsLog`), and host connection errors (`window.showHostConnectionError`).
  - Fixes `LinuxVirtualAssetRouter.InjectDesktopLayerIntoMainControlHtml` to inject `/desktop-shell.js` and rewrite `<title>ear (web)</title>` -> `<title>Nothing Ear (PC)</title>`, matching Windows `VirtualAssetRouter`.
