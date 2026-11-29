# Nothing Ear (PC)

A native Windows desktop application (available in both **Portable** and **Installable `.msi`** editions) for controlling Nothing and CMF audio devices over Windows Bluetooth RFCOMM — built with **C# (`.NET 10`, WPF, WebView2, WinRT RFCOMM)** by reusing and enhancing [`radiance-project/ear-web`](https://github.com/radiance-project/ear-web).

---

## Features

- **Native Windows Bluetooth RFCOMM Bridge**: Connects directly to paired Nothing/CMF audio devices via WinRT `RfcommDeviceService` & `StreamSocket` (Fast Pair ID + Nothing SPP) — no browser required.
- **Modern Nothing-Themed Desktop UI**:
  - Custom frameless dark title bar with Windows 11 rounded corners, live model context pill, and live battery telemetry pill.
  - Redesigned Connection Hub with searchable/filterable 20-device hardware explorer and Windows Bluetooth Settings shortcut.
  - Enhanced dark styling layered cleanly onto all 21 `MainControl_*` device control views (ANC, Transparency, Presets & Chart.js Custom/Advanced EQ, Gestures, Bass Enhance, Spatial Audio, Dual Connect, In-Ear Detection, Low Latency, Find My Earbuds).
- **Desktop Integration**:
  - **System Tray** with live battery/device tooltip, quick restore, and configurable Close-to-Tray / Minimize-to-Tray behavior.
  - **Single-Instance Guard** that brings the existing window to focus on relaunch.
  - **Bluetooth Packet Diagnostics** log (`AUTH`, `OPEN`, `TX`, `RX`, `CLOSE`) and Settings dialog (`Settings` button in the title bar).
- **Portable & Installable Distributions**:
  - **Portable (`NothingEarPC-Portable-win-x64.exe` / `.zip`)**: Self-contained single executable storing settings and WebView2 data in `.\data\` beside the `.exe`.
  - **Windows Installer (`NothingEarPC-Setup-win-x64.msi`)**: Installs to `Program Files\Nothing Ear (PC)` with Start Menu & Desktop shortcuts, Add/Remove Programs integration, and `%LocalAppData%\NothingEarPC\` storage.

---

## Supported Devices

- **Nothing**: `ear (1)`, `ear (stick)`, `ear (2)`, `Nothing Ear`, `Ear (a)`, `Ear (open)`, `Ear (3)`, `Ear (3a)`, `Headphone (1)`, `Headphone (a)`, `Headphone (1) Pro`
- **CMF by Nothing**: `Buds Pro`, `Buds`, `Neckband Pro`, `Buds Pro 2`, `Buds 2`, `Buds 2 Plus`, `Buds 2a`, `Headphone Pro`, `Clip Pro`

---

## Usage

1. Pair your Nothing or CMF audio device in **Windows Bluetooth & devices** settings.
2. Keep earbuds out of the case (or headphones powered on and connected).
3. Launch `NothingEarPC.exe` and click **Connect Device**, then select your device from the picker.

### Requirements
- Windows 10 (build 19041+) or Windows 11 (`x64`)
- Microsoft Edge WebView2 Evergreen Runtime (preinstalled on Windows 11 and modern Windows 10)
- Bluetooth Classic adapter

---

## Building from Source

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/) (or newer compatible SDK with Windows Desktop workload)
- `git` in `PATH` (if building from a fresh clone, the build automatically fetches [`radiance-project/ear-web`](https://github.com/radiance-project/ear-web) assets into `ear-web/`)

### Run Tests
```powershell
dotnet test src\EarPC.slnx
```

### Run Interactive Debug / Smoke Checks
```powershell
dotnet run --project src\EarPC.App\EarPC.App.csproj -- --debug --portable
```

### Build Portable `.exe` & `.msi` Installer
```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-release.ps1
```
Output artifacts and `SHA256SUMS.txt` are generated in `dist/`.

---

## Repository Structure

```text
├── src/
│   ├── EarPC.slnx
│   ├── EarPC.Bluetooth/       # WinRT RFCOMM transport, SerialBridgeHost, settings, diagnostics
│   ├── EarPC.App/             # WPF + WebView2 host, custom title bar, tray, desktop UI overrides
│   └── EarPC.Tests/           # xUnit test suite (50 tests)
├── packaging/EarPC.Installer/ # WiX v5 MSI installer definition
├── scripts/build-release.ps1  # Automated test + Portable + MSI build script
└── docs/                      # Master implementation plan & phase reports
```

*(Upstream `ear-web/` is excluded from git via `.gitignore` and fetched automatically during `dotnet build`.)*

---

## Links & Support

- **Report Issues**: [GitHub Issues](https://github.com/MR-1124/Nothing-Ear-PC/issues)
- **Support**: [Buy Me a Coffee](https://buymeacoffee.com/mr1124)

---

## Credits & License

- Built on top of [`radiance-project/ear-web`](https://github.com/radiance-project/ear-web) (credits to **RapidZapper**, **Bendix**, and **DerrenGoneDigital**).
- Licensed under the **GNU General Public License / AGPL-3.0** terms of the upstream `ear-web` project (see [upstream LICENSE](https://github.com/radiance-project/ear-web/blob/main/LICENSE)).
- This is an unofficial application and is not affiliated with, sponsored by, or endorsed by Nothing Technology Limited.
