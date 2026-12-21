# Changelog

All notable changes to **Nothing Ear (PC)** are documented in this file.

If you run into any bugs, device connection failures, or UI issues, please [open an issue on GitHub](https://github.com/MR-1124/Nothing-Ear-PC/issues/new) with your OS/distro, app version, audio device model, and **Settings → Diagnostics Log** output.

---

## [1.1.5] — 2026-12-21

Hotfix addressing **Nothing Ear (a)** / Noise Control Panel UI responsiveness ([#1](https://github.com/MR-1124/Nothing-Ear-PC/issues/1)).

### Fixed
- **Noise Control Panel UI Responsiveness (`desktop-shell.js`)**:
  - Pre-hydrated `modelSpecs` from `/js/ear_config_file.json` on `MainControl_*` load (and guarded `setModelBase()` so it doesn't revert `modelSpecs` back to a raw JSON string), enabling `ancSupported()` and ANC controls immediately without blocking solely on `readFirmware()`. Multi-config models with differing `ancLevel` (`B157` ear (stick)) remain safely deferred until firmware version is known.
  - Guarded `setANC()` when `modelSpecs` is unhydrated so clicks await hydration instead of silently transmitting stale `ANC_type = 1` (Transparency), and wrapped `readANC` (`0xC01E` / `0xE003`) to replay queued ANC state once config loads.
  - Normalized inline `!important` fill styles on `#ANC_on`, `#trans_on`, and `#anc_off` for reliable Dark/Light contrast across WebKitGTK and WebView2.

### Added
- **WebView Diagnostics Forwarding (`Windows` & `Linux`)**: Forwarded JS errors, unhandled rejections, config fetch failures, and pre-hydration status (`WEB` / `WEB-WARN` / `WEB-ERR`) into **Settings → Diagnostics Log**.
- **Stricter Linux Mock-BT Verification**: `--mock-bt-test` now asserts live ANC DOM updates (`ancSupportedNow`, `#selector` offset, icon fill priority, and active strength dot height) alongside SPP command bytes.

---

## [1.1.4] — 2026-12-04

Cross-platform **Linux Edition** launch alongside Windows stability, theming, and version-visibility updates across both platforms.

### Added
- **Full Cross-Platform Linux Edition (`x64` / `amd64` & `arm64` / `aarch64`)**:
  - Native **GTK 3 + WebKitGTK 4.1** desktop host (`EarPC.Linux.App`) and headless WebKit/serial bridge core (`EarPC.Linux.Core`).
  - Unprivileged **BlueZ 5 D-Bus** Bluetooth Classic RFCOMM bridge (`EarPC.Linux.Bluetooth` using `Tmds.DBus`, `org.bluez.Device1`, `ProfileManager1`, and `Profile1` Unix FD RFCOMM sockets).
  - **StatusNotifierItem + DBusMenu** system tray integration, GTK Quick-Control Flyout (Left/Right/Case battery, Noise Control, Bass Enhance, Equalizer presets, Quick Settings), Light/Dark themes, XDG desktop autostart (`~/.config/autostart/nothing-ear-pc.desktop`), UDS single-instance lock, and native Settings & Diagnostics dialog.
  - Native Linux distribution packages: `.deb` (Ubuntu 22.04–26.04+ / Debian / Pop!_OS / Mint), `.rpm` (Fedora / RHEL / openSUSE), Portable `.tar.gz`, and Arch `PKGBUILD`.
  - GitHub Actions Linux CI & packaging workflow (`.github/workflows/linux-release.yml`).
- **In-App Version Display (`v1.1.4`) Across Windows & Linux**:
  - Displayed version badge/label across the Windows & Linux main window title bars, **Settings & Diagnostics** dialogs, System Tray flyouts (`FlyoutVersionText` / `QsAppVersionText` on Windows; firmware & footer labels on Linux), and desktop web shell footers.

### Fixed
- **Windows Dark/Light System Tray Flyout Text Visibility**:
  - Fixed WPF freezing `SolidColorBrush` resources referenced by sealed styles/templates (`FlyoutTextPrimaryBrush`, `FlyoutTextSecondaryBrush`, `FlyoutBtnBgBrush`, `FlyoutIconIdleFgBrush`) before theme animations ran, which previously left Light-mode dark text colors (`#18181B` / `#3F3F46` / `#52525B`) stuck over `#141416` Dark-mode flyout backgrounds.
  - Animated mutable brushes prior to inserting into the `ResourceDictionary`, disabled animations when the flyout is hidden (`animate && IsVisible`), replaced hardcoded Quick Settings icon backgrounds with `{DynamicResource FlyoutBtnBgBrush}`, and re-applied live state on theme switches.
- **Linux BlueZ RFCOMM, Theme & VM Compatibility Fixes**:
  - Fixed `Operation not supported for AutoConnect Connection` on BlueZ kernels/distros (including Arch / EndeavourOS and Ubuntu) by connecting with explicit RFCOMM / SDP probing rather than unsupported `AutoConnect` flags.
  - Fixed Ubuntu 25.x / 26.x `.deb` dependency compatibility by allowing `libicu78 | libicu74 | libicu76 | libicu72 | libicu70`.
  - Fixed Light/Dark contrast visibility issues in the Linux desktop shell, HeaderBar pills, flyout controls, Linux Bluetooth Settings prompt wording, and WebKitGTK hardware hover / VM rendering glitches.

### Changed
- Reorganized platform build scripts and outputs into `dist/windows/` and `dist/linux/` with per-platform `SHA256SUMS.txt`.
- Organized platform architecture & milestone documentation under `docs/windows/` and `docs/linux/`.
- Expanded automated test coverage to **62 Windows tests** (`EarPC.Tests`) and **52 Linux tests** (`EarPC.Linux.Tests`).

---

## [1.1.0] — 2026-12-02

### Added
- **System Tray Quick-Control Flyout** (`NotifyIcon` left-click panel): live Left/Right/Case/Headphone battery bars, ANC/Transparency modes & intensity, Bass Enhance, Equalizer presets, and Quick Settings (In-Ear Detection, Low Latency, Spatial Audio, Dual Connection switcher, Find Buds, Firmware info).
- **Light Mode & Dark Mode** with smooth animated transitions and custom rounded-squircle dark/light/transparent icons across executable, MSI installer, title bar, Connection Hub, and tray.
- **Start with Windows** (`HKCU\...\Run`) and background **Auto-Detect & Auto-Connect** for remembered earbuds.

### Fixed
- Recovered FastPair silent timeouts automatically via Remembered Devices / device-name SPP fallback.
- Fixed Ultra Bass / Quick Settings pane overlap when paging forward via carousel arrow.
- Updated publisher/installer attribution to **MR-1124** while preserving upstream `ear-web` credits.

---

## [1.0.0] — 2026-11-29

### Added
- Initial Windows (`win-x64`) release of **Nothing Ear (PC)** (`NothingEarPC-Setup-win-x64.msi`, `NothingEarPC-Portable-win-x64.exe`, `NothingEarPC-Portable-win-x64.zip`).
- Native WinRT Bluetooth Classic RFCOMM bridge (`RfcommDeviceService` & `StreamSocket`) wrapping `radiance-project/ear-web`.
- Custom frameless title bar with live device/battery pill, searchable 20-model Connection Hub, system tray telemetry tooltip, Close/Minimize-to-Tray options, single-instance focus guard, and diagnostics packet log.
