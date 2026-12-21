<div align="center">

<img src="icons/transparent.png" alt="" width="84" />

# Nothing Ear (PC)

**Control your Nothing and CMF earbuds or headphones from Windows and Linux.**

[![Release](https://img.shields.io/github/v/release/MR-1124/Nothing-Ear-PC?style=flat-square&color=d71921)](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest)
[![Windows build](https://github.com/MR-1124/Nothing-Ear-PC/actions/workflows/windows-release.yml/badge.svg?branch=main)](https://github.com/MR-1124/Nothing-Ear-PC/actions/workflows/windows-release.yml)
[![Linux build](https://github.com/MR-1124/Nothing-Ear-PC/actions/workflows/linux-release.yml/badge.svg?branch=main)](https://github.com/MR-1124/Nothing-Ear-PC/actions/workflows/linux-release.yml)
[![License](https://img.shields.io/badge/license-AGPL--3.0-242428?style=flat-square)](LICENSE)

[**Download**](#download) · [First connection](#first-connection) · [Screenshots](#screenshots) · [Supported devices](#supported-devices) · [Changelog](CHANGELOG.md)

</div>

Check each earbud’s battery, switch to transparency mode or tune the bass without reaching for your phone. Open the tray panel to change settings while your music or game stays on screen.

## Download

Choose a package for your computer. The [latest release](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest) includes checksums for both platforms. The .NET runtime is bundled.

| Platform | Install | Run without installing |
| :--- | :--- | :--- |
| **Windows 10 / 11** · x64 | [**MSI installer**](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest/download/NothingEarPC-Setup-win-x64.msi) | [Single EXE](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest/download/NothingEarPC-Portable-win-x64.exe) · [ZIP](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest/download/NothingEarPC-Portable-win-x64.zip) |
| **Linux** · x64 | [Debian / Ubuntu](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest/download/NothingEarPC-linux-amd64.deb) · [RPM](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest/download/NothingEarPC-linux-x86_64.rpm) | [AppImage](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest/download/NothingEarPC-x86_64.AppImage) · [tar.gz](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest/download/NothingEarPC-Portable-linux-x64.tar.gz) |
| **Linux** · ARM64 | [Debian / Ubuntu](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest/download/NothingEarPC-linux-arm64.deb) · [RPM](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest/download/NothingEarPC-linux-aarch64.rpm) | [AppImage](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest/download/NothingEarPC-aarch64.AppImage) · [tar.gz](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest/download/NothingEarPC-Portable-linux-arm64.tar.gz) |

Both platforms need Bluetooth Classic. **Windows** requires build 19041 or later and the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). Keep the portable EXE in a writable folder.

**Linux** requires BlueZ 5, GTK 3, WebKitGTK 4.1 or 4.0, ICU and xdg-utils. On GNOME, enable an AppIndicator extension for tray support or use the flyout button in the window.

<details>
<summary>Linux installation commands</summary>

Run the command for your chosen x64 package from the download folder. For ARM64, use the matching filename above.

```bash
# Debian or Ubuntu
sudo apt install ./NothingEarPC-linux-amd64.deb

# Fedora
sudo dnf install ./NothingEarPC-linux-x86_64.rpm

# AppImage
chmod +x NothingEarPC-x86_64.AppImage
./NothingEarPC-x86_64.AppImage

# Portable archive
tar -xzf NothingEarPC-Portable-linux-x64.tar.gz
./NothingEarPC-Portable-linux-x64/NothingEarPC
```

</details>

<details>
<summary>Verify downloads and keep settings when upgrading</summary>

- **Windows** — Run `Get-FileHash .\NothingEarPC-Setup-win-x64.msi -Algorithm SHA256` in PowerShell. Substitute your filename and compare the result with [SHA256SUMS-windows.txt](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest/download/SHA256SUMS-windows.txt).
- **Linux** — Save [SHA256SUMS-linux.txt](https://github.com/MR-1124/Nothing-Ear-PC/releases/latest/download/SHA256SUMS-linux.txt) beside the package. Run `sha256sum --ignore-missing -c SHA256SUMS-linux.txt` and confirm the downloaded file reports `OK`.

Installed copies keep data under `%LOCALAPPDATA%\NothingEarPC` on Windows and usually `~/.local/share/NothingEarPC` on Linux. Portable EXE, ZIP and tarball editions keep a `data` folder beside the executable. Keep that folder when replacing the app.

</details>

## First connection

1. Pair the device in your computer’s Bluetooth settings.
2. Keep both earbuds out of the charging case or turn on your headphones. Confirm the computer has connected to them.
3. Open **Nothing Ear (PC)**, select **Connect Device** and choose the paired device.
4. Select an earbud on the dashboard to customize gestures. The back arrow returns you to battery levels.

## Screenshots

Select an image for the full-size view. These Windows captures show v2.0.0 using the app’s simulated Bluetooth device and sample readings.

| **Connection hub** · Search 20 models | **Dashboard** · Battery, ANC and EQ |
| :---: | :---: |
| [![Device gallery with Nothing and CMF filters](img/Screenshot_Home.png)](img/Screenshot_Home.png) | [![Connected earbuds, equalizer curve and quick settings](img/Connected_Page.png)](img/Connected_Page.png) |
| **Touch controls** · Configure each earbud | **Settings** · Light mode and diagnostics |
| [![Right earbud gesture assignments alongside audio controls](img/Gestures.png)](img/Gestures.png) | [![Windows settings and Bluetooth console](img/Settings.png)](img/Settings.png) |

## What you can control

| Task | Available controls |
| --- | --- |
| Tune your sound | Noise cancellation, transparency, bass enhancement, EQ presets, custom EQ and spatial audio |
| Customize your device | Touch gestures, in-ear detection, low latency and dual connection |
| Check your device | Earbud, headphone and case battery levels, low-battery alerts, firmware version and Find My Earbuds |
| Keep controls nearby | Tray flyout, launch at login, automatic reconnection and light or dark mode |

Features depend on your model and firmware. The app communicates directly with your device using Windows WinRT or Linux BlueZ.

### Shortcuts and automation

In the Windows app, enable global shortcuts in **Settings**. **Ctrl + Alt + A** cycles noise control, **Ctrl + Alt + B** toggles bass enhancement and **Ctrl + Alt + F** opens or closes the tray panel.

With the app running, use a second invocation to read status or change settings. Try these commands in the Windows portable folder.

```powershell
.\NothingEarPC-Portable-win-x64.exe --status
.\NothingEarPC-Portable-win-x64.exe --anc transparency
.\NothingEarPC-Portable-win-x64.exe --flyout
```

On Linux, use `nothing-ear-pc` for an installed package or `./NothingEarPC` in the portable folder. Run with `--help` for the full command list.

## Supported devices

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

## Troubleshooting

- **The picker is empty.** Check the device is paired and connected to this computer. If it is connected to a different host, disconnect that host and try again.
- **A control is missing.** Check whether your model supports it. Include the exact model and firmware when [requesting device support](https://github.com/MR-1124/Nothing-Ear-PC/issues/new/choose).
- **A connection fails.** Open **Settings → Bluetooth Console**, reproduce the issue and review the relevant lines before sharing them. Include the app version and operating system in your [bug report](https://github.com/MR-1124/Nothing-Ear-PC/issues/new/choose). Report security concerns [privately](SECURITY.md).

## Build from source

Install Git and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). The first build fetches [ear-web](https://github.com/radiance-project/ear-web) at the revision in [Directory.Build.props](Directory.Build.props). Run the builds sequentially when sharing a checkout.

| Target | Run tests | Build packages |
| --- | --- | --- |
| Windows | `dotnet test src/EarPC.slnx -c Release` | `powershell -ExecutionPolicy Bypass -File scripts/build-release.ps1` |
| Linux | `dotnet test src/linux/EarPC.Linux.slnx -c Release` | `bash scripts/build-linux-release.sh all` |

Outputs go to `dist/windows/` and `dist/linux/`. Linux packaging uses `dpkg-deb`, `rpmbuild` and `appimagetool` when available. See the [Arch recipe](packaging/linux/arch/PKGBUILD), [Flatpak manifest](packaging/linux/flatpak/io.github.mr1124.nothing_ear_pc.yml), [developer documentation](docs/README.md) and [contribution guide](CONTRIBUTING.md).

## Credits

Built by [MR-1124](https://github.com/MR-1124) with [radiance-project/ear-web](https://github.com/radiance-project/ear-web). Thanks to RapidZapper, Bendix and DerrenGoneDigital for the upstream work.

[AGPL-3.0-only](LICENSE) · [Changelog](CHANGELOG.md) · [Support development](https://buymeacoffee.com/mr1124)

*Nothing Ear (PC) is an unofficial companion app. Nothing Technology Limited does not sponsor or endorse it.*
