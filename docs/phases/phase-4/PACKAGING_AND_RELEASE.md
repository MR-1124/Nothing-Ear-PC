# Phase 4 Reference — Packaging & Release Guide

## 1. Building Releases

Run from the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-release.ps1
```

Optional `-SkipTests` skips the initial `dotnet test -c Release` pass.

All output artifacts are placed in `dist/`:
- `NothingEarPC-Portable-win-x64.exe`: Standalone self-contained Portable executable (`PORTABLE_BUILD` enabled; stores settings & WebView2 cache in `.\data\`).
- `NothingEarPC-Portable-win-x64.zip`: Portable bundle containing `NothingEarPC.exe`, `portable.mode`, and `README.txt`.
- `NothingEarPC-Setup-win-x64.msi`: Per-machine Windows Installer (`Program Files\Nothing Ear (PC)`, Start Menu & Desktop shortcuts, Add/Remove Programs entry, stores user data in `%LocalAppData%\NothingEarPC\`).
- `SHA256SUMS.txt`: SHA-256 digests for all artifacts.

---

## 2. Runtime Prerequisites

- Windows 10 (build 19041+) or Windows 11 (`win-x64`)
- Microsoft Edge WebView2 Evergreen Runtime (preinstalled on Windows 11 and modern Windows 10)
- Bluetooth Classic adapter + paired Nothing or CMF audio device
