# Linux Phase 1 Completion Report — Scaffolding, Asset Router & GTK3/WebKitGTK Host

- **Date:** 2026-12-03
- **Status:** **PASSED (Unit tests, cross-RID publish, Docker Ubuntu 24.04 WebKitGTK smoke test, Windows regression check)**

## Summary of Deliverables

1. **Platform Categorization (`docs/` & `dist/`)**
   - Moved Windows documentation to `docs/windows/` and release binaries to `dist/windows/`.
   - Added `docs/README.md`, `docs/linux/IMPLEMENTATION_PLAN.md`, `docs/linux/phases/phase-1/ARCHITECTURE.md`, and prepared `dist/linux/` for Phase 4 release packaging.
2. **Shared Cross-Platform Linux Core (`src/linux/EarPC.Linux.Core/`)**
   - `EarPC.Linux.Core.csproj` (`net10.0`): links 9 pure C# source files from `src/EarPC.Bluetooth/` and embeds `ear-web/res`, `src/EarPC.App/WebAssets`, `icons/*.png`, `app.ico`, and `WebAssets/linux-bridge-shim.js`.
   - `LinuxVirtualAssetRouter.cs`: routes `ear://ear.local/*` and `https://ear.local/*`, serves `/`, `/index.html`, `/sw.js`, `/icons/*`, `/MainControl_*` (`MainControl/MainControl_*.html`), and static assets with traversal/origin guards.
   - `LinuxDesktopBridgeHelpers.cs`: generates `DocumentStart` startup scripts (`linux-bridge-shim.js`, theme state, remembered devices, `serial-polyfill.js`), parses incoming host messages, and validates external `http:`/`https:` URIs.
3. **GTK3 + WebKitGTK Host (`src/linux/EarPC.Linux.App/`)**
   - `Interop/LinuxGtkInterop.cs`: direct P/Invoke bindings with `NativeLibrary.SetDllImportResolver` supporting `libwebkit2gtk-4.1.so.0` + `libjavascriptcoregtk-4.1.so.0` (fallback `libwebkit2gtk-4.0.so.37` + `libjavascriptcoregtk-4.0.so.18`).
   - `LinuxMainWindow.cs` & `Program.cs`: builds GTK3 `HeaderBar` shell, registers `ear://` URI scheme + security manager flags, handles `earHost` script messages, syncs Dark/Light themes + icons cleanly, opens Bluetooth settings / `xdg-open` links, and executes `--smoke-test` + `--portable`.
4. **Linux Unit Tests (`src/linux/EarPC.Linux.Tests/`)**
   - `LinuxPhase1Tests.cs`: validates `ear://` and `https://` index routing, all discovered `MainControl_*` HTML routes and injections, MIME types, embedded icon PNGs, path traversal/external origin rejections, startup bootstrap scripts, and portable/XDG `AppEnvironment` + `AppSettingsStore` round-trips.

## Verification Evidence

### 1. Linux Unit Test Suite (`EarPC.Linux.slnx`)
- Command: `dotnet test "src\linux\EarPC.Linux.slnx" --nologo`
- Result: **Passed — 22 passed, 0 failed, 0 skipped, 0 warnings, 0 errors**.

### 2. Self-Contained Cross-Architecture Publish
- `dotnet publish "src\linux\EarPC.Linux.App\EarPC.Linux.App.csproj" -c Release -r linux-x64 --self-contained true --nologo` -> **Exited with code 0**
- `dotnet publish "src\linux\EarPC.Linux.App\EarPC.Linux.App.csproj" -c Release -r linux-arm64 --self-contained true --nologo` -> **Exited with code 0**

### 3. Live Ubuntu 24.04 + WebKitGTK 4.1 Smoke Test (Docker)
- Container image: `earpc-ubuntu-smoke:24.04` (`ubuntu:24.04` with `libgtk-3-0t64`, `libwebkit2gtk-4.1-0`, `libicu74`, `xvfb`, `dbus-x11`, `libegl1`, `libgl1`).
- Command:
  `dbus-run-session -- xvfb-run -a -s '-screen 0 1280x800x24' /tmp/app/NothingEarPC --smoke-test --portable && ls -la /tmp/app/data`
- Output:
  ```text
  [EarPC Linux Smoke] webkit4.1=True bridge=True serial=True button=True routeOk=True devices=20
  ```
- Verified exit code **`0`** and portable `/tmp/app/data/Logs` directory creation.
- **Note caught & resolved during verification:** An initial `MainControl` path layout mismatch (`MainControl/<slug>/index.html` vs `MainControl/MainControl_<slug>.html`) and missing `serial-polyfill.js` in the `DocumentStart` bootstrap script (`index.html` only loads `desktop-shell.js`) were caught immediately by unit tests and the Docker smoke run, fixed, and re-verified green across all checks.

### 4. Windows Source Integrity & Regression Check
- `git diff --name-only -- "src/EarPC.Bluetooth" "src/EarPC.App" "src/EarPC.Tests" "src/EarPC.slnx" "packaging/EarPC.Installer" "scripts"` -> **Empty (0 Windows source/packaging files modified)**.
- `dotnet test "src\EarPC.slnx" --nologo` -> **Passed — 61 passed, 0 failed, 0 skipped**.

## Next Gate
Awaiting user confirmation to begin **Phase 2: BlueZ D-Bus & RFCOMM Bluetooth Transport (`EarPC.Linux.Bluetooth`)**.
