# Linux Phase 4 Architecture — Cross-Distro Packaging, Release Automation & CI

## 1. Packaging Formats & Targets (`packaging/linux/` + `dist/linux/`)

All Linux release artifacts are compiled as self-contained `.NET 10` (`net10.0`) single-file ELF binaries with embedded compression (`PublishSingleFile=true`, `EnableCompressionInSingleFile=true`, `IncludeNativeLibrariesForSelfExtract=true`) for both **`linux-x64`** and **`linux-arm64`**, output into `dist/linux/`:

| Format | Output Files | Target Distributions | Install Location & Entrypoint |
|---|---|---|---|
| **Portable Archive** | `NothingEarPC-Portable-linux-x64.tar.gz`<br>`NothingEarPC-Portable-linux-arm64.tar.gz` | Any Linux distro (USB / portable) | Extracts `NothingEarPC` (`0755`) + `portable.mode` -> `./data/` |
| **Debian / Ubuntu (`.deb`)** | `NothingEarPC-linux-amd64.deb`<br>`NothingEarPC-linux-arm64.deb` | Ubuntu 22.04–26.04, Debian 12+, Pop!_OS, Linux Mint | `/opt/nothing-ear-pc/NothingEarPC` + `/usr/bin/nothing-ear-pc` symlink + `.desktop` + `metainfo.xml` + 256px PNG icon |
| **Fedora / RHEL / openSUSE (`.rpm`)** | `NothingEarPC-linux-x86_64.rpm`<br>`NothingEarPC-linux-aarch64.rpm` | Fedora, RHEL, Rocky, AlmaLinux, openSUSE | `/opt/nothing-ear-pc/NothingEarPC` + `/usr/bin/nothing-ear-pc` symlink + `.desktop` + `metainfo.xml` + icon (`_build_id_links none` avoids Fedora `.build-id` collisions) |
| **AppImage recipe** | `packaging/linux/appimage/AppRun` | Universal desktop Linux | Executed by `scripts/build-linux-release.sh` when `appimagetool` is installed |
| **Arch / AUR recipe** | `packaging/linux/arch/PKGBUILD` | Arch Linux, Manjaro, EndeavourOS, CachyOS | `makepkg` package definition for `x86_64` and `aarch64` |

### 1.1 Distro-Flexible Dependency Matrix (`packaging/linux/deb/control.in`)
The Debian control template uses OR-dependencies across LTS releases (`libgtk-3-0t64 | libgtk-3-0`, `libwebkit2gtk-4.1-0 | libwebkit2gtk-4.0-37`, `libglib2.0-0t64 | libglib2.0-0`, `bluez`, `libegl1`, `libgl1`, `xdg-utils`) paired with runtime ABI fallback in `LinuxGtkInterop`. Version-pinned `libicuNN` names are intentionally omitted from `Depends:` because `libwebkit2gtk-4.1-0` / `libwebkit2gtk-4.0-37` already pulls the exact distribution ICU library (`libicu70` on 22.04, `libicu74` on 24.04, `libicu78` on 26.04, `libicu72` on Debian 12).

### 1.2 XDG Data Fallback & VMware/Headless WebKit Guard
- **XDG Data Fallback (`LinuxDesktopBridgeHelpers.ResolveLocalDataRoot`)**: During Docker package install testing on a fresh Ubuntu environment (where `~/.local/share` did not yet exist), `.NET`'s default `Environment.GetFolderPath(SpecialFolder.LocalApplicationData)` returned `""`, causing non-portable runs to resolve `dataDir` as relative `NothingEarPC`. `Program.cs` passes `LinuxDesktopBridgeHelpers.ResolveLocalDataRoot()` (`XDG_DATA_HOME` -> `SpecialFolderOption.DoNotVerify` -> `$HOME/.local/share` -> `/tmp/NothingEarPC-data`) as `localAppDataOverride` cleanly without editing Windows `AppEnvironment.cs`.
- **VMware / Headless DMA-BUF Guard (`Program.ConfigureWebKitEnvironmentForLinux`)**: On hypervisor guests (`VMware`, `VirtualBox`, `QEMU`, `KVM`, `Microsoft`) or renderless sessions lacking `/dev/dri/renderD*`, automatically sets `WEBKIT_DISABLE_DMABUF_RENDERER=1` unless already configured by the user so WebKitGTK 4.1 avoids DRI3/EGL black-screen issues.

## 2. Automation & CI Pipeline

- **`scripts/build-linux-release.ps1`**: Cross-platform PowerShell release builder for Windows hosts. Runs `dotnet test src\linux\EarPC.Linux.slnx -c Release`, cross-publishes Portable and Installed payloads for `linux-x64` & `linux-arm64`, invokes Docker Linux toolchains (`dpkg-deb --root-owner-group` & `rpmbuild` + GNU `tar` preserving `0755` bits), and emits `dist/linux/SHA256SUMS.txt`.
- **`scripts/build-linux-release.sh`**: Native Linux release builder for Ubuntu/Debian/Fedora/Arch hosts & CI (`auto`, `all`, or explicit RID). Supports `.tar.gz`, `.deb`, `.rpm`, `.AppImage`, and `SHA256SUMS.txt`.
- **`.github/workflows/linux-release.yml`**: Two-stage GitHub Actions workflow (`test-and-smoke` on `ubuntu-24.04` running xUnit + D-Bus RFCOMM/SNI + headless Xvfb `--smoke-test`/`--mock-bt-test`, followed by `package-linux` building and checksum-verifying `dist/linux/` artifacts).
