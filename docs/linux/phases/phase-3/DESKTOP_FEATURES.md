# Linux Phase 3 Architecture — System Tray (`StatusNotifierItem`), Tray Flyout UI, XDG Autostart & Auto-Connect

## 1. Desktop Integration Modules

### 1.1 `LinuxSingleInstanceManager` (`EarPC.Linux.Core/LinuxSingleInstanceManager.cs`)
- Acquires an exclusive advisory lock (`FileShare.None`) and binds a Unix Domain Socket (`AddressFamily.Unix`, `SocketType.Stream`) under `$XDG_RUNTIME_DIR/NothingEarPC` (falling back to system temp).
- Secondary interactive invocations detect the lock, send `ACTIVATE` over the UDS socket, and exit `0`; the primary instance receives `ACTIVATE` and calls `RequestRestoreFromTray()` -> `gtk_window_present`.

### 1.2 `XdgAutostartService` (`EarPC.Linux.Core/XdgAutostartService.cs`)
- Creates and removes `~/.config/autostart/nothing-ear-pc.desktop` (honoring `$XDG_CONFIG_HOME`).
- Quotes and escapes executable arguments per the freedesktop Desktop Entry specification (`Exec="<exe>" --startup [--portable]`).
- Synced on startup and inside `LinuxSettingsDialog` via `AppSettings.StartWithWindows`.
- Launching with `--startup` starts the GTK/WebKitGTK host hidden in tray mode so background auto-connect runs without stealing focus at login.

### 1.3 `StatusNotifierItemTrayService` (`EarPC.Linux.App/Tray/StatusNotifierItemTrayService.cs`)
- Exports `org.kde.StatusNotifierItem` (`/StatusNotifierItem`) and `com.canonical.dbusmenu` (`/MenuBar`) over session D-Bus via `Tmds.DBus`, registering `org.kde.StatusNotifierItem-<pid>-1` with `org.kde.StatusNotifierWatcher`.
- Converts embedded `dark_mode.png` / `light_mode.png` `GdkPixbuf` icons into network-byte-order `ARGB32` `IconPixmap` tuples (`a(iiay)`) so custom Light/Dark icons display consistently in portable or installed runs even without global icon-theme installation.
- Left-click (`Activate`) toggles `LinuxTrayFlyoutWindow`; `DBusMenu` exposes live status, `Open Tray Panel`, `Show Nothing Ear (PC)`, `Bluetooth Settings`, and `Quit Nothing Ear (PC)`.

### 1.4 Native GTK Tray Flyout (`LinuxTrayFlyoutWindow.cs`)
- Undecorated, skip-taskbar/pager `GtkWindow` (`368px` wide) positioned using `TrayFlyoutPositioner.ComputePosition(...)` against `GdkMonitor` workarea geometry, auto-hiding cleanly on `focus-out-event` (with 250ms click-debounce).
- Supports all three panels driven by `FlyoutState`:
  - **Main**: L/Case/R batteries + `GtkProgressBar`s, Noise Control (`ANC`/`Transparency`/`Off`), ANC Intensity (`Low`/`Mid`/`High`/`Auto`), Ultra Bass toggle + level `-`/`+`.
  - **Quick Settings**: Firmware & app version, `In-Ear Detection`, `Low Latency Mode`, `Spatial Audio`, `Dual Connection` toggle & paired device list, `Find My Buds`.
  - **Equalizer**: Dynamic preset buttons populated from `FlyoutState.Equalizer.Modes`.
- Includes Light/Dark theme synchronization and footer attribution (`Developed with ♥ by MR-1124`).

### 1.5 `BlueZConnectionMonitor` & `AutoConnectStateTracker`
- Runs on a 3-second polling timer (with immediate `WakeNow()` trigger) over remembered devices in `AppSettings`.
- `AutoConnectStateTracker` implements edge detection (waiting 1200ms on fresh connect transitions so A2DP/SPP settle cleanly), 20-second retry cooldown, and manual-disconnect suppression until physical Bluetooth disconnection resets state.
- Dispatches `window.earDesktopAutoConnect?.(...)` onto the GTK UI loop once authorized.

### 1.6 `LinuxSettingsDialog` (`EarPC.Linux.App/Dialogs/LinuxSettingsDialog.cs`)
- Modal GTK3 dialog exposing:
  - XDG Autostart (`StartWithWindows`), Background Auto-Connect (`AutoConnectRemembered`), `CloseToTray`, `MinimizeToTray`
  - Dark / Light theme selector with live synchronized updates across MainWindow, HeaderBar icons, Tray `IconPixmap`, Tray Flyout, and WebKit CSS
  - Storage mode/data directory summary + `Open Data Folder` (`xdg-open`) + `Forget Saved Devices`
  - Read-only monospace `GtkTextView` packet diagnostics log (`Refresh`, `Copy Log`, `Clear Log`).
