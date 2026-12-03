# Nothing Ear (PC) for Linux — Implementation Plan

## 1. Objective, Constraints & Environment Baseline

Build a full-featured native **Linux** edition of **Nothing Ear (PC)** targeting wide Linux distributions (`Ubuntu`, `Debian`, `Linux Mint`, `Fedora`, `RHEL/Rocky`, `Arch Linux`, `openSUSE`, `Pop!_OS`, `NixOS`, `Wayland` & `X11`) with feature parity to the Windows `v1.1.0` application, while **keeping all Windows source code and Windows build definitions completely untouched**.

### Hard Constraints
1. **Zero Windows Code Changes**: Do not modify `src/EarPC.slnx`, `src/EarPC.Bluetooth/`, `src/EarPC.App/`, `src/EarPC.Tests/`, `packaging/EarPC.Installer/`, or `scripts/build-release.ps1` logic for the Windows build.
2. **Code & Asset Reuse**: Reuse `ear-web/res/**/*`, `src/EarPC.App/WebAssets/**/*`, `icons/*.png`, and cross-platform C# domain/protocol classes (`SerialBridgeHost`, `IBluetoothSerialTransport`, `BluetoothProtocolConstants`, `FlyoutState`, `AppSettings`, `AppEnvironment`, `ProtocolDiagnosticsLog`, `MockNothingBluetoothTransport`) directly via MSBuild file linking (`<Compile Include="..." />`).
3. **Separate `docs/` and `dist/` Categorization**:
   - `docs/windows/` (existing Windows plan + phase reports 1–4)
   - `docs/linux/` (Linux plan + phase reports 1–4)
   - `dist/windows/` (Windows MSI, Portable EXE, ZIP, `SHA256SUMS.txt`)
   - `dist/linux/` (Linux Portable `.tar.gz`, `.deb`, `.rpm`, `AppImage`, `SHA256SUMS.txt`)
4. **Phased Delivery with Gate Verification**: Implement **one phase at a time**, ending each phase with automated tests, phase documentation (`REPORT.md` + technical design doc), and passing verification checks before proceeding to the next phase.

### Observed Host Toolchain Inventory
- **Installed**: `.NET SDK 10.0.404` & `11.0.100` (supports cross-publishing `net10.0` ELF targets for `linux-x64` and `linux-arm64`), `Node.js v26.13.1`, `Git`.
- **Not installed locally**: `WSL2`, `Docker`, Linux desktop runtime (`libwebkit2gtk`, `bluez`).
- **Implication**: Cross-compilation, unit tests, packaging staging (`.tar.gz`, `.deb`, `PKGBUILD`), and contract/protocol tests run directly on Windows; live GTK3/WebKitGTK UI (`--smoke-test`, `--mock-bt-test`) and BlueZ/AppImage/RPM runtime verification run via GitHub Actions (`ubuntu-latest` + `xvfb-run` + `dbus-run-session`) or target Linux hardware.

---

## 2. Architecture & Technology Stack Decisions

| Layer | Windows Stack (Untouched) | Linux Stack | Rationale |
|---|---|---|---|
| **Runtime & Shared Core** | `.NET 10` (`net10.0-windows10.0.19041.0`) | `.NET 10` (`net10.0`) linked to pure cross-platform C# files from `EarPC.Bluetooth` | Preserves 100% protocol, settings, diagnostics, and flyout state parity with zero duplicate logic |
| **Window & Web Host** | WPF + WebView2 (`https://ear.local/`) | Thin GTK3 (`libgtk-3.so.0`) + **WebKitGTK 4.1** (`libwebkit2gtk-4.1.so.0`, fallback `4.0`) using custom **`ear://ear.local/`** URI scheme | `gtk3` + `webkit2gtk-4.1` is shipped in Ubuntu 22.04/24.04, Debian 12+, Fedora 39+, Arch, and openSUSE (whereas `webkitgtk-6.0` is absent on older LTS distros). Works on both **X11** and **Wayland** |
| **JS ↔ Native Bridge** | `window.chrome.webview.postMessage` | Injected **`linux-bridge-shim.js`** mapping `window.chrome.webview` onto `window.webkit.messageHandlers.earHost` | Reuses `serial-polyfill.js`, `desktop-shell.js`, `desktop-theme.css`, `index.html`, and all `MainControl_*` views without editing Windows files |
| **Bluetooth RFCOMM** | WinRT `RfcommDeviceService` & `StreamSocket` | Managed **BlueZ D-Bus** (`Tmds.DBus`) via `org.bluez.Device1`, `org.bluez.ProfileManager1` (`NewConnection` Unix FD → async `Stream`), and `PropertiesChanged` | Standard unprivileged BlueZ 5 API; requires no `root` or external `rfcomm`/`sdptool` CLI calls |
| **System Tray & Menu** | `NotifyIcon` + WPF `TrayFlyoutWindow` | Managed **D-Bus `StatusNotifierItem` + `DBusMenu`** (`Tmds.DBus`) + native GTK **Tray Flyout Window** | Supported across KDE Plasma, XFCE, MATE, Cinnamon, Waybar/Hyprland/Sway, and GNOME (AppIndicator extension) across X11 and Wayland without X11-only `GtkStatusIcon` |
| **Startup & Single Instance** | Registry `HKCU\...\Run` + Windows Named Pipe/Mutex | **XDG Autostart** (`~/.config/autostart/nothing-ear-pc.desktop` with `--startup`) + **Unix Domain Socket** in `$XDG_RUNTIME_DIR` (`$TMPDIR` fallback) | Follows freedesktop.org desktop standards for user-level login startup & activation forwarding |

---

## 3. Target Repository Organization

```text
Nothing Ear (PC)/
├── docs/
│   ├── windows/
│   │   ├── IMPLEMENTATION_PLAN.md          # Moved from docs/IMPLEMENTATION_PLAN.md
│   │   └── phases/phase-1..4/              # Moved from docs/phases/
│   └── linux/
│       ├── IMPLEMENTATION_PLAN.md          # This master plan
│       └── phases/phase-1..4/              # REPORT.md + phase architecture/feature docs
├── src/
│   ├── EarPC.slnx                          # Windows solution (UNTOUCHED)
│   ├── EarPC.Bluetooth/                    # Windows + shared C# sources (UNTOUCHED)
│   ├── EarPC.App/                          # Windows WPF + WebAssets (UNTOUCHED)
│   ├── EarPC.Tests/                        # Windows test suite (UNTOUCHED)
│   └── linux/
│       ├── EarPC.Linux.slnx                # Linux solution
│       ├── EarPC.Linux.Core/               # net10.0 shared core links, XDG autostart, UDS single-instance, Linux asset router
│       ├── EarPC.Linux.Bluetooth/          # Tmds.DBus BlueZ discovery, Profile1 RFCOMM stream, auto-connect monitor
│       ├── EarPC.Linux.App/                # GTK3 + WebKitGTK host, tray SNI, flyout window, Settings & Device Picker dialogs
│       └── EarPC.Linux.Tests/              # xUnit test suite
├── packaging/
│   ├── EarPC.Installer/                    # Windows WiX MSI (UNTOUCHED)
│   └── linux/
│       ├── desktop/                        # nothing-ear-pc.desktop & metainfo.xml
│       ├── deb/                            # Debian/Ubuntu control templates
│       ├── rpm/                            # Fedora/openSUSE .spec template
│       ├── appimage/                       # AppRun & AppImage builder script
│       └── arch/                           # PKGBUILD for Arch/AUR
├── scripts/
│   ├── build-release.ps1                   # Windows release script (UNTOUCHED)
│   ├── build-linux-release.ps1             # Cross-publish linux-x64 & linux-arm64 tar.gz / .deb staging into dist/linux/
│   └── build-linux-release.sh              # Native Linux build + .deb / .rpm / AppImage / tarball packaging
├── .github/workflows/
│   └── linux-release.yml                   # CI matrix: build, xvfb-run smoke/mock-bt tests, package Linux artifacts
└── dist/
    ├── windows/                            # Windows binaries + SHA256SUMS.txt
    └── linux/                              # Linux binaries (.tar.gz, .deb, .rpm, .AppImage) + SHA256SUMS.txt
```

---

## 4. Phased Implementation Plan

### Phase 1 — Documentation/Dist Reorganization, Linux Solution & WebKitGTK Host
**Goal**: Organize `docs/` (`windows/` + `linux/`) and `dist/` (`windows/` + `linux/`), stand up `src/linux/EarPC.Linux.slnx`, and serve all embedded frontend UI (`ear-web` + `WebAssets` + `icons/`) offline inside a GTK3 + WebKitGTK window with Light/Dark theme sync.

**Scope**:
1. Organize `docs/` into `docs/windows/` and `docs/linux/` and `dist/` into `dist/windows/` and `dist/linux/` cleanly without altering Windows source code.
2. Create `src/linux/EarPC.Linux.slnx`, `EarPC.Linux.Core`, `EarPC.Linux.App`, and `EarPC.Linux.Tests`.
3. Link pure C# files from `src/EarPC.Bluetooth/` (`AppEnvironment`, `AppSettings`, `BluetoothProtocolConstants`, `FlyoutState`, `IDevicePicker`, `IBluetoothSerialTransport`, `MockNothingBluetoothTransport`, `ProtocolDiagnosticsLog`, `SerialBridgeHost`) into `EarPC.Linux.Core` (`net10.0`).
4. Implement `LinuxVirtualAssetRouter` wrapping `VirtualAssetRouter` route/MIME mapping for `ear://ear.local/` (rewriting absolute `/...` or `https://ear.local/` links safely) and embedding `ear-web/res/**/*`, `src/EarPC.App/WebAssets/**/*`, `icons/*.png`.
5. Implement GTK3 + WebKitGTK `NativeGtkInterop` & `LinuxBridgeShim.js` (`window.chrome.webview` polyfill over `window.webkit.messageHandlers.earHost`) and main desktop shell window with header controls (Home, Bluetooth Settings via `xdg-open`/`gnome-control-center`/`kcmshell`, Reload, Light/Dark theme toggle, Settings, DevTools).
6. Implement Light/Dark CSS + GTK theme synchronization and `App.desktop` metadata.
7. **Tests & Verification**:
   - xUnit tests in `EarPC.Linux.Tests` covering `LinuxVirtualAssetRouter` (all 21 `MainControl_*` routes, `index.html`, icons, `ear://` scheme handling, traversal guard), `AppEnvironment` Linux XDG paths (`~/.local/share/NothingEarPC` vs `--portable`), and theme serialization.
   - `dotnet publish` verification compiling ELF binaries for `linux-x64` & `linux-arm64`.
8. **Phase Docs**: `docs/linux/phases/phase-1/REPORT.md` & `docs/linux/phases/phase-1/ARCHITECTURE.md`.

---

### Phase 2 — BlueZ D-Bus Transport, Profile1 RFCOMM & Device Picker
**Goal**: Implement native Linux Bluetooth RFCOMM connectivity via BlueZ D-Bus (`org.bluez`) wired into `SerialBridgeHost` and a native GTK Device Picker dialog, including FastPair silent-timeout recovery.

**Scope**:
1. Implement `BlueZTransport` in `EarPC.Linux.Bluetooth` (`Tmds.DBus`):
   - Connect to System D-Bus and query `org.freedesktop.DBus.ObjectManager.GetManagedObjects` on `org.bluez` to enumerate `org.bluez.Device1` objects exposing `FASTPAIR_UUID` (`df21fe2c-...`) or `SPP_UUID` (`aeac4a03-...`).
   - Implement `org.bluez.Profile1` exported D-Bus service registered via `org.bluez.ProfileManager1.RegisterProfile` (unprivileged user-space client profile) receiving connected RFCOMM socket file descriptors (`SafeFileHandle` → async `NetworkStream`/`FileStream` wrapper).
   - Call `org.bluez.Device1.ConnectProfile(uuid)` with clean 10s timeout and clear Linux diagnostic messages for BlueZ errors (`org.bluez.Error.Failed`, `NotReady`, `AlreadyConnected`, `InProgress`, D-Bus policy/permission errors).
2. Implement native GTK **Device Picker Dialog** (`LinuxDevicePicker`) with paired/connected badges, Refresh button, Double-click/Enter select, and distro-aware Bluetooth settings launcher (`gnome-control-center bluetooth`, `kcmshell6`/`kcmshell5 kcm_bluetooth`, `blueman-manager`).
3. Ensure JS `index.html` FastPair + Remembered-Device + Device-Name SPP fallback works identically on WebKitGTK.
4. **Tests & Verification**:
   - Unit tests for BlueZ device dictionary parsing, UUID matching, profile registration lifecycle/disconnect cleanup, and RFCOMM FD stream framing via `MockNothingBluetoothTransport` & simulated BlueZ adapters.
   - Cross-compile `linux-x64` & `linux-arm64` cleanly.
5. **Phase Docs**: `docs/linux/phases/phase-2/REPORT.md` & `docs/linux/phases/phase-2/BLUETOOTH_BRIDGE.md`.

---

### Phase 3 — Linux Tray (`StatusNotifierItem`), Flyout UI, XDG Autostart & Auto-Connect
**Goal**: Bring full desktop-native QoL to Linux: system tray integration across desktop environments, interactive tray flyout panel, XDG desktop autostart, background Bluetooth auto-connect, UDS single-instance guard, and Settings/Diagnostics dialog.

**Scope**:
1. Implement `LinuxSingleInstanceManager` using Unix domain sockets + lock file under `$XDG_RUNTIME_DIR/NothingEarPC` (`ACTIVATE` signal restores hidden window).
2. Implement `XdgAutostartService` managing `~/.config/autostart/nothing-ear-pc.desktop` (`Exec=<exe> --startup`) synced with `AppSettings.StartWithWindows` and `--startup` headless tray boot.
3. Implement `StatusNotifierItemTrayService` (`org.kde.StatusNotifierItem` + `com.canonical.dbusmenu` over `Tmds.DBus`) switching tray `IconPixmap` dynamically between Light/Dark icons (`dark_mode.png` / `light_mode.png`) and handling left-click `Activate` + right-click context menu (`Status`, `Show Nothing Ear (PC)`, `Bluetooth Settings`, `Quit`).
4. Implement native GTK **Tray Flyout Window** matching Windows `TrayFlyoutWindow` (`FlyoutState` main view: L/R/Case battery bars, Noise Control, Intensity, Bass Enhance; Quick Settings view: In-Ear, Low Latency, Spatial Audio, Dual Connection switcher, Find Buds, Firmware & App version; Equalizer view; Light/Dark smooth styling + `Developed with ♥ by MR-1124`).
5. Implement `BlueZConnectionMonitor` subscribing to `org.bluez.Device1` `PropertiesChanged` (`Connected`) + safety poll to auto-connect remembered devices seamlessly when taken out of the case.
6. Implement native GTK **Settings & Packet Diagnostics Dialog** (Appearance Dark/Light, Autostart toggle, Auto-Connect toggle, Remembered Devices forget, Storage mode/data folder, and live Packet Log viewer).
7. **Tests & Verification**:
   - Unit tests for `XdgAutostartService` `.desktop` generation/removal, `LinuxSingleInstanceManager` UDS primary/secondary activation, BlueZ `PropertiesChanged` edge-trigger + cooldown logic, and `FlyoutState` binding consistency.
8. **Phase Docs**: `docs/linux/phases/phase-3/REPORT.md` & `docs/linux/phases/phase-3/DESKTOP_FEATURES.md`.

---

### Phase 4 — Cross-Distro Linux Packaging (`dist/linux/`), CI & Smoke Testing
**Goal**: Package universal Linux distributions into `dist/linux/` with checksums and automated headless verification.

**Scope**:
1. Add `--smoke-test` and `--mock-bt-test` CLI runners in `EarPC.Linux.App` mirroring Windows verification coverage.
2. Author desktop assets under `packaging/linux/`: `nothing-ear-pc.desktop`, `io.github.mr1124.nothing_ear_pc.metainfo.xml` (AppStream), `deb/` control metadata, `rpm/nothing-ear-pc.spec`, `appimage/AppRun`, and `arch/PKGBUILD`.
3. Create `scripts/build-linux-release.ps1` (cross-publishing `linux-x64` & `linux-arm64` Portable `.tar.gz` and `.deb` packages into `dist/linux/` + `SHA256SUMS.txt`) and `scripts/build-linux-release.sh` (native Linux build adding `.rpm` and `.AppImage`).
4. Add `.github/workflows/linux-release.yml` to run `dotnet test`, `xvfb-run` + `dbus-run-session` live `--smoke-test` / `--mock-bt-test` on `ubuntu-latest`, and produce `.tar.gz`, `.deb`, `.rpm`, and `.AppImage` artifacts.
5. **Tests & Verification**:
   - Full `dotnet test src/linux/EarPC.Linux.slnx` suite pass.
   - Verify generated `dist/linux/` packages (`tar.gz`, `.deb`, `.rpm` spec/`PKGBUILD`) and `dist/linux/SHA256SUMS.txt`.
   - Confirm zero regression or edits inside Windows source folders (`git diff src/EarPC.Bluetooth src/EarPC.App src/EarPC.Tests packaging/EarPC.Installer`).
6. **Phase Docs**: `docs/linux/phases/phase-4/REPORT.md` & `docs/linux/phases/phase-4/PACKAGING_AND_RELEASE.md`.
