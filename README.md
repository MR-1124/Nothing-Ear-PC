<div align="center">

# Nothing Ear (PC)

**Native Windows Desktop Control Companion for Nothing & CMF Audio Devices**

[![Release](https://img.shields.io/github/v/release/MR-1124/Nothing-Ear-PC?style=for-the-badge&color=d71921&label=Release)](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-18181b?style=for-the-badge&logo=windows)](https://github.com/MR-1124/Nothing-Ear-PC/releases)
[![.NET 10](https://img.shields.io/badge/.NET-10%20WPF%20%2B%20WebView2-512BD4?style=for-the-badge&logo=dotnet)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/License-AGPL--3.0-27272a?style=for-the-badge)](https://github.com/radiance-project/ear-web/blob/main/LICENSE)
[![Support](https://img.shields.io/badge/Buy%20Me%20a%20Coffee-Support-ffdd00?style=for-the-badge&logo=buymeacoffee&logoColor=black)](https://buymeacoffee.com/mr1124)

Built with **C# (`.NET 10`, WPF, WebView2, WinRT RFCOMM)** by wrapping and enhancing [`radiance-project/ear-web`](https://github.com/radiance-project/ear-web) into standalone **Portable** and **Installable** Windows builds.

[Download Latest Release](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest) · [Supported Devices](#-supported-devices-20-models) · [Build from Source](#-building-from-source) · [Report Issue](https://github.com/MR-1124/Nothing-Ear-PC/issues) · [Support](https://buymeacoffee.com/mr1124)

<br />

<img src="img/Screenshot_Home.png" alt="Nothing Ear (PC) Connection Hub" width="900" />

*Connection Hub featuring a custom frameless Nothing-themed title bar, live Bluetooth bridge status, and a searchable 20-device hardware explorer.*

</div>

---

## ✨ Features

- **Native Windows Bluetooth RFCOMM Bridge**
  - Connects directly to paired Nothing & CMF earbuds/headphones via WinRT `RfcommDeviceService` & `StreamSocket` (Fast Pair ID + Nothing SPP) — no Chromium browser tab or Web Serial flags needed.
  - Custom dark-themed device picker showing paired & connected devices with a one-click shortcut to Windows Bluetooth Settings.
- **Modern Desktop UI & Live Telemetry**
  - Custom `42px` frameless title bar with Windows 11 rounded corners, runtime mode badge (`PORTABLE` / `DESKTOP`), active device pill, and live **battery status pill** synced directly from the device control view.
  - Redesigned glassmorphic Connection Hub with instant brand filters (`All`, `Nothing`, `CMF`) and search across all 20 supported models.
  - Full control parity across all `ear-web` device views: **ANC / Transparency**, **Presets & Chart.js Custom / Advanced EQ**, **Gestures**, **Bass Enhance**, **Spatial Audio**, **Dual Connect**, **In-Ear Detection**, **Low Latency**, and **Find My Earbuds**.
- **Interactive System Tray Flyout & Desktop Quality of Life**
  - **Tray Quick-Control Panel**: Left-click the tray icon for a native popup with live Left/Right/Case/Headphone battery bars, **Noise Control & Intensity**, **Bass Enhance**, **Equalizer presets**, and **Quick Settings** (In-Ear Detection, Low Latency, Spatial Audio, Dual Connection switcher, Find Buds, and Firmware version).
  - **Light & Dark Mode**: Switch smoothly between Light and Dark themes from the title bar, tray flyout, or Settings, with animated native dialogs, theme-aware web UI, and matching rounded icons.
  - **Start with Windows & Background Auto-Connect**: Starts silently in the System Tray with Windows (configurable in **Settings**) and automatically detects and connects remembered earbuds as soon as they pair/connect over Windows Bluetooth.
  - **Single-Instance & Diagnostics**: Relaunching activates the existing window, and **Settings** includes a built-in `AUTH` / `OPEN` / `TX` / `RX` / `CLOSE` Bluetooth packet log viewer.

---

## 📦 Downloads & Editions

Grab the latest `win-x64` release from the [Releases page](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest):

| Edition | File | Data Storage | Best For |
|---|---|---|---|
| **Windows Installer** | `NothingEarPC-Setup-win-x64.msi` | `%LocalAppData%\NothingEarPC\` | Standard install to `Program Files\Nothing Ear (PC)` with Start Menu & Desktop shortcuts |
| **Portable (Single EXE)** | `NothingEarPC-Portable-win-x64.exe` | `.\data\` beside the `.exe` | Zero-install USB / folder usage with zero system footprint |
| **Portable (Archive)** | `NothingEarPC-Portable-win-x64.zip` | `.\data\` beside the `.exe` | Portable `.exe` + `portable.mode` marker + `README.txt` |

### System Requirements
- **OS**: Windows 10 (build `19041`+) or Windows 11 (`x64`)
- **Runtime**: Microsoft Edge WebView2 Evergreen Runtime *(preinstalled on Windows 11 and modern Windows 10)*
- **Hardware**: Bluetooth Classic adapter

---

## 🚀 Quick Start

1. Pair your Nothing or CMF audio device in **Windows Settings → Bluetooth & devices**.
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
- [.NET 10 SDK](https://dotnet.microsoft.com/) (with Windows Desktop workload)
- `git` available in `PATH` *(fresh-clone builds automatically fetch [`radiance-project/ear-web`](https://github.com/radiance-project/ear-web) assets into `ear-web/`)*

### Run Tests
```powershell
dotnet test src\EarPC.slnx
```

### Run in Debug Mode
```powershell
dotnet run --project src\EarPC.App\EarPC.App.csproj -- --debug --portable
```

### Build Portable `.exe` & `.msi` Installer
```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-release.ps1
```
All release binaries and `SHA256SUMS.txt` are generated under `dist/`.

---

## 📁 Repository Structure

```text
├── icons/                      # Rounded-squircle dark, light, and transparent icons
├── img/                        # Application screenshots for README
├── src/
│   ├── EarPC.slnx
│   ├── EarPC.Bluetooth/        # WinRT RFCOMM transport, SerialBridgeHost, startup, settings, diagnostics
│   ├── EarPC.App/              # WPF + WebView2 host, tray flyout, themes, desktop UI overrides
│   └── EarPC.Tests/            # xUnit verification suite (61 tests)
├── packaging/EarPC.Installer/  # WiX v5 MSI installer project
├── scripts/build-release.ps1   # Automated test + Portable + MSI build script
└── docs/                       # Implementation plan & phase reports
```

---

## 💬 Links & Support

- **Bug Reports & Feature Requests**: [GitHub Issues](https://github.com/MR-1124/Nothing-Ear-PC/issues)
- **Support Development**: [Buy Me a Coffee](https://buymeacoffee.com/mr1124)

---

## 🙏 Credits & License

- Built on top of [`radiance-project/ear-web`](https://github.com/radiance-project/ear-web) — upstream credits to **RapidZapper**, **Bendix**, and **DerrenGoneDigital**.
- Distributed under the **GNU General Public License / AGPL-3.0** terms of the upstream `ear-web` project (see [upstream LICENSE](https://github.com/radiance-project/ear-web/blob/main/LICENSE)).
- *Disclaimer: This is an unofficial companion application and is not affiliated with, sponsored by, or endorsed by Nothing Technology Limited.*
