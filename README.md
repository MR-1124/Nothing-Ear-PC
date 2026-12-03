<div align="center">

# Nothing Ear (PC)

**Native Cross-Platform Desktop Control Companion for Nothing & CMF Audio Devices**

[![Release](https://img.shields.io/github/v/release/MR-1124/Nothing-Ear-PC?style=for-the-badge&color=d71921&label=Release)](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest)
[![Windows](https://img.shields.io/badge/Windows-10%2F11%20x64-18181b?style=for-the-badge&logo=windows)](https://github.com/MR-1124/Nothing-Ear-PC/releases)
[![Linux](https://img.shields.io/badge/Linux-x64%20%7C%20ARM64-27272a?style=for-the-badge&logo=linux)](https://github.com/MR-1124/Nothing-Ear-PC/releases)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?style=for-the-badge&logo=dotnet)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/License-AGPL--3.0-27272a?style=for-the-badge)](https://github.com/radiance-project/ear-web/blob/main/LICENSE)
[![Support](https://img.shields.io/badge/Buy%20Me%20a%20Coffee-Support-ffdd00?style=for-the-badge&logo=buymeacoffee&logoColor=black)](https://buymeacoffee.com/mr1124)

Built with **C# (`.NET 10`)** by wrapping and enhancing [`radiance-project/ear-web`](https://github.com/radiance-project/ear-web) with native Bluetooth RFCOMM bridges (**WinRT** on Windows, **BlueZ D-Bus** on Linux) into standalone **Portable** and **Installable** desktop editions.

[Download Latest Release](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest) · [Changelog](CHANGELOG.md) · [Supported Devices](#-supported-devices-20-models) · [Build from Source](#-building-from-source) · [Report Issue](https://github.com/MR-1124/Nothing-Ear-PC/issues) · [Support](https://buymeacoffee.com/mr1124)

<br />

<img src="img/Screenshot_Home.png" alt="Nothing Ear (PC) Connection Hub" width="900" />

*Connection Hub featuring a custom Nothing-themed title bar, live Bluetooth bridge status, and a searchable 20-device hardware explorer.*

<br />

<img src="img/Connected_Page.png" alt="Nothing Ear (PC) Connected Device Controls" width="900" />

*Connected device view (`CMF Buds 2`) displaying real-time battery level, ANC / Transparency controls, Equalizer presets, and live title bar telemetry pills.*

</div>

---

## ✨ Features

- **Native Bluetooth Classic RFCOMM Bridges (Windows & Linux)**
  - **Windows**: WinRT `RfcommDeviceService` & `StreamSocket` (Fast Pair ID + Nothing SPP) — no Chromium flags needed.
  - **Linux**: Unprivileged **BlueZ 5 D-Bus** (`org.bluez.Device1`, `ProfileManager1`, `Profile1` Unix FD RFCOMM sockets) across Ubuntu, Debian, Mint, Pop!_OS, Fedora, RHEL, openSUSE, and Arch/Wayland/X11.
  - Native desktop device picker showing paired & connected devices with a shortcut to system Bluetooth settings.
- **Modern Desktop UI & Live Telemetry**
  - Custom `Nothing Ear (PC)` header bar with runtime mode badge (`PORTABLE` / `DESKTOP`), active device pill, and live **battery status pill** synced directly from the device control view.
  - Redesigned Connection Hub with instant brand filters (`All`, `Nothing`, `CMF`) and search across all 20 supported models.
  - Full control parity across all `ear-web` device views: **ANC / Transparency**, **Presets & Chart.js Custom / Advanced EQ**, **Gestures**, **Bass Enhance**, **Spatial Audio**, **Dual Connect**, **In-Ear Detection**, **Low Latency**, and **Find My Earbuds**.
- **Interactive System Tray Flyout & Desktop Quality of Life**
  - **Tray Quick-Control Panel**: Click the tray icon (`NotifyIcon` on Windows, `StatusNotifierItem` + `DBusMenu` on Linux) for a native popup with live Left/Right/Case/Headphone battery bars, **Noise Control & Intensity**, **Bass Enhance**, **Equalizer presets**, and **Quick Settings** (In-Ear Detection, Low Latency, Spatial Audio, Dual Connection switcher, Find Buds, and Firmware version).
  - **Light & Dark Mode**: Switch smoothly between Light and Dark themes from the title bar, tray flyout, or Settings, with theme-aware web UI, high-contrast tray controls, and dynamic dark/light icons.
  - **Autostart & Background Auto-Connect**: Starts silently in the tray on login (`HKCU\...\Run` on Windows, XDG `~/.config/autostart/nothing-ear-pc.desktop` on Linux) and automatically detects and connects remembered earbuds.
  - **Version Visibility, Single-Instance & Diagnostics**: Shows the running app version across title bars, Settings, tray flyout, and footer, activates the existing window on relaunch, and includes a built-in `AUTH` / `OPEN` / `TX` / `RX` / `CLOSE` Bluetooth packet log viewer in **Settings**.

---

## 📦 Downloads & Editions

Grab the latest release from `dist/windows/`, `dist/linux/`, or the [Releases page](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest):

### Windows (`win-x64`)
| Edition | File | Data Storage | Best For |
|---|---|---|---|
| **Windows Installer** | `NothingEarPC-Setup-win-x64.msi` | `%LocalAppData%\NothingEarPC\` | Standard install to `Program Files\Nothing Ear (PC)` with Start Menu & Desktop shortcuts |
| **Portable (Single EXE)** | `NothingEarPC-Portable-win-x64.exe` | `.\data\` beside the `.exe` | Zero-install USB / folder usage |
| **Portable (Archive)** | `NothingEarPC-Portable-win-x64.zip` | `.\data\` beside the `.exe` | Portable `.exe` + `portable.mode` marker + `README.txt` |

### Linux (`x64` / `amd64` & `arm64` / `aarch64`)
| Edition | File | Data Storage | Best For |
|---|---|---|---|
| **Debian / Ubuntu (`.deb`)** | `NothingEarPC-linux-amd64.deb`<br>`NothingEarPC-linux-arm64.deb` | `~/.local/share/NothingEarPC/` | Ubuntu 22.04–26.04+, Debian 12+, Pop!_OS, Linux Mint (`sudo apt install ./NothingEarPC-linux-amd64.deb`) |
| **Fedora / RHEL / openSUSE (`.rpm`)** | `NothingEarPC-linux-x86_64.rpm`<br>`NothingEarPC-linux-aarch64.rpm` | `~/.local/share/NothingEarPC/` | Fedora, RHEL, Rocky, openSUSE (`sudo dnf install ./NothingEarPC-linux-x86_64.rpm`) |
| **Portable Archive (`.tar.gz`)** | `NothingEarPC-Portable-linux-x64.tar.gz`<br>`NothingEarPC-Portable-linux-arm64.tar.gz` | `./data/` beside `NothingEarPC` | Any Linux distro without system installation (`tar -xzf ... && ./NothingEarPC`) |
| **Arch Linux / AUR Recipe** | `packaging/linux/arch/PKGBUILD` | `~/.local/share/NothingEarPC/` | Build natively with `makepkg -si` |

### System Requirements
- **Windows**: Windows 10 (`19041`+) or Windows 11 (`x64`), Edge WebView2 Evergreen Runtime *(preinstalled on Win 11)*, Bluetooth Classic adapter.
- **Linux**: X11 or Wayland desktop with **GTK 3** (`libgtk-3-0`), **WebKitGTK 4.1** (`libwebkit2gtk-4.1-0`, fallback `4.0`), **BlueZ 5** (`bluez`), and `xdg-utils`. On GNOME desktops, install/enable `gnome-shell-extension-appindicator` for top-bar tray icon display (or use the HeaderBar **Flyout** button).

---

## 🚀 Quick Start

1. Pair your Nothing or CMF audio device in **Windows Bluetooth Settings** or your **Linux Bluetooth Settings**.
2. Keep earbuds out of the charging case (or headphones powered on and connected).
3. Launch **Nothing Ear (PC)**, click **Connect Device**, and pick your device from the list.

---

## 🎧 Supported Devices (20 Models)

| Nothing | CMF by Nothing |
|---|---|
| Nothing ear (1) | CMF Buds Pro |
| Nothing ear (stick) | CMF Buds |
| Nothing ear (2) | CMF Neckband Pro |
| Nothing Ear | CMF Buds Pro 2 |
| Nothing Ear (a) | CMF Buds 2 |
| Nothing Ear (open) | CMF Buds 2 Plus |
| Nothing Ear (3) | CMF Buds 2a |
| Nothing Ear (3a) | CMF Headphone Pro |
| Nothing Headphone (1) | CMF Clip Pro |
| Nothing Headphone (a) | |
| Nothing Headphone (1) Pro | |

---

## 🛠️ Building from Source

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/) (Windows Desktop workload on Windows)
- `git` available in `PATH` *(fresh-clone builds automatically fetch [`radiance-project/ear-web`](https://github.com/radiance-project/ear-web) assets into `ear-web/`)*
- On Linux runtime/packaging: `libgtk-3-0t64` / `gtk3`, `libwebkit2gtk-4.1-0` / `webkit2gtk4.1`, `bluez` (`dpkg-deb` / `rpmbuild` for packaging)

### Windows Commands
```powershell
dotnet test src\EarPC.slnx -c Release
dotnet run --project src\EarPC.App\EarPC.App.csproj -- --debug --portable
powershell -ExecutionPolicy Bypass -File scripts\build-release.ps1
```

### Linux Commands
```bash
# Run unit tests (works on both Windows and Linux)
dotnet test src/linux/EarPC.Linux.slnx -c Release

# Run locally on Linux
dotnet run --project src/linux/EarPC.Linux.App/EarPC.Linux.App.csproj -- --debug --portable

# Build Portable .tar.gz, .deb, .rpm & SHA256SUMS.txt into dist/linux/ (plus .AppImage if appimagetool is installed)
bash scripts/build-linux-release.sh all
```
Cross-compile Linux release packages from Windows (requires Docker Desktop for `.deb`/`.rpm`):
```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-linux-release.ps1
```

---

## 📁 Repository Structure

```text
├── .github/workflows/
│   └── linux-release.yml               # GitHub Actions CI & Linux test/packaging workflow
├── CHANGELOG.md                        # Release notes & version history
├── icons/                              # Rounded-squircle dark, light, and transparent icons
├── img/                                # Application screenshots for README
├── src/
│   ├── EarPC.slnx                      # Windows solution
│   ├── EarPC.Bluetooth/                # WinRT RFCOMM transport + shared cross-platform C# models
│   ├── EarPC.App/                      # Windows WPF + WebView2 host & shared desktop WebAssets
│   ├── EarPC.Tests/                    # Windows xUnit verification suite (62 tests)
│   └── linux/
│       ├── EarPC.Linux.slnx            # Linux solution
│       ├── EarPC.Linux.Core/           # net10.0 asset router, WebKit bridge shim, XDG autostart, UDS single-instance
│       ├── EarPC.Linux.Bluetooth/      # BlueZ 5 D-Bus transport (Tmds.DBus), RFCOMM FD stream, auto-connect monitor
│       ├── EarPC.Linux.App/            # GTK3 + WebKitGTK host, StatusNotifierItem tray, GTK Flyout & Settings
│       └── EarPC.Linux.Tests/          # Linux xUnit verification suite (52 tests)
├── packaging/
│   ├── EarPC.Installer/                # Windows WiX v5 MSI installer project
│   └── linux/                          # Linux .desktop, AppStream XML, deb/control.in, rpm.spec, AppRun, PKGBUILD
├── scripts/
│   ├── build-release.ps1               # Windows test + Portable + MSI build script -> dist/windows/
│   ├── build-linux-release.ps1         # Windows-to-Linux cross-publish & Docker packaging -> dist/linux/
│   └── build-linux-release.sh          # Native Linux build + tar.gz / deb / rpm / AppImage -> dist/linux/
├── docs/
│   ├── README.md
│   ├── windows/                        # Windows implementation plan & phase 1–4 reports
│   └── linux/                          # Linux implementation plan & phase 1–4 reports
└── dist/
    ├── windows/                        # Windows binaries + SHA256SUMS.txt
    └── linux/                          # Linux binaries (.tar.gz, .deb, .rpm) + SHA256SUMS.txt
```

---

## 💬 Links, Release History & Issue Reporting

- **Release Notes & Changelog**: [CHANGELOG.md](CHANGELOG.md)
- **Found a Bug or Device Issue?**: [Report an Issue on GitHub](https://github.com/MR-1124/Nothing-Ear-PC/issues/new) — please include your OS/distro, app version (`v1.1.4`), earbuds/headphone model, and recent lines from **Settings → Diagnostics Log**.
- **Support Development**: [Buy Me a Coffee](https://buymeacoffee.com/mr1124)

---

## 🙏 Credits & License

- Built on top of [`radiance-project/ear-web`](https://github.com/radiance-project/ear-web) — upstream credits to **RapidZapper**, **Bendix**, and **DerrenGoneDigital**.
- Distributed under the **GNU General Public License / AGPL-3.0** terms of the upstream `ear-web` project (see [upstream LICENSE](https://github.com/radiance-project/ear-web/blob/main/LICENSE)).
- *Disclaimer: This is an unofficial companion application and is not affiliated with, sponsored by, or endorsed by Nothing Technology Limited.*
