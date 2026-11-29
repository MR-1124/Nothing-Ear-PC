# Phase 4 Report — Portable Executable, Windows MSI Installer & Release Automation

**Status**: Complete & Verified  
**Date**: 2026-11-29  
**Version**: `1.0.0` (`win-x64`)

---

## 1. Summary of Implemented Work

1. **Build-Time Portable Mode (`PORTABLE_BUILD`)**:
   - Updated `EarPC.Bluetooth/AppEnvironment.cs` (`defaultPortable` parameter), `EarPC.App/EarPC.App.csproj` (`PortableBuild=true` → `PORTABLE_BUILD` compile constant, `<Version>1.0.0</Version>`), and `EarPC.App/App.xaml.cs`.
   - Portable builds default to `./data/` beside the executable automatically—even when distributed as a single standalone `.exe` without a `portable.mode` marker or `--portable` flag.

2. **WiX v5 Windows Installer (`packaging/EarPC.Installer/`)**:
   - `EarPC.Installer.wixproj` (`WixToolset.Sdk/5.0.2`, `WixToolset.UI.wixext/5.0.2`, `InstallerPlatform=x64`).
   - `Package.wxs` & `License.rtf`: Builds `NothingEarPC-Setup-win-x64.msi` (`Scope="perMachine"`, `WixUI_InstallDir`, installs `NothingEarPC.exe` to `ProgramFiles64Folder\Nothing Ear (PC)`, creates Start Menu + Desktop shortcuts, sets `ARPPRODUCTICON`, supports major upgrades & clean uninstall, with **0 warnings / 0 errors**).

3. **Release Automation (`scripts/build-release.ps1`)**:
   - Runs full `dotnet test src\EarPC.slnx -c Release`.
   - Publishes compressed self-contained single-file Portable `.exe` and `.zip` bundle (`NothingEarPC.exe`, `portable.mode`, `README.txt`).
   - Publishes non-portable self-contained payload and builds `NothingEarPC-Setup-win-x64.msi`.
   - Computes `dist/SHA256SUMS.txt`.

---

## 2. Release Artifacts (`dist/`)

| Artifact | Size (Bytes) | SHA-256 |
|---|---:|---|
| `NothingEarPC-Portable-win-x64.exe` | `180,481,413` | `10ce4008eef7c8b2119324efcad18a8afc8226885d90638ec0af17fde2154df6` |
| `NothingEarPC-Portable-win-x64.zip` | `172,091,192` | `63fd70a935628eaa1b3783acc506d6fca387a375ce014fe77b921e5ae8589908` |
| `NothingEarPC-Setup-win-x64.msi` | `154,214,400` | `391b0bc4d0eab53eda76e594b9ba335473b2b9281bc1689f4634fbeefc13c7b5` |

---

## 3. Verification & Test Results

| Check | Scope | Result |
|---|---|---|
| `dotnet test src\EarPC.slnx -c Release` | All unit tests across Phases 1–4 (50 cases including `defaultPortable: true` coverage) | **50 / 50 Passed** (0 Failed, 0 Skipped) |
| Clean-folder Portable launch (`NothingEarPC-Portable-win-x64.exe --smoke-test`, `--mock-bt-test`) | Executed standalone `.exe` in isolated `%TEMP%` directory with no marker/CLI flag | **Passed** (`PortableSmoke=0`, `PortableMockBt=0`, `data\WebView2` created = `True`) |
| MSI payload extraction & launch (`msiexec /a NothingEarPC-Setup-win-x64.msi /qn`) | Administrative extraction of MSI payload and `--smoke-test` execution of extracted `NothingEarPC.exe` | **Passed** (`MsiAdminExtract=0`, `ExtractedExeFound=True`, `MsiExtractedSmoke=0`) |
