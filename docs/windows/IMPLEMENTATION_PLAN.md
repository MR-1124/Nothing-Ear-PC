# Nothing Ear (PC) — Implementation Plan

## 1. Objective & Source Analysis

Rebuild [`radiance-project/ear-web`](https://github.com/radiance-project/ear-web) (cloned into `ear-web/`) into a native Windows desktop application available in both **Portable** and **Installable** distributions, while **reusing `ear-web`'s frontend source code, device configurations, assets, and protocol logic directly**.

### Key Findings from `ear-web/` Audit
1. **Self-Contained Frontend (`ear-web/res/`)**:
   - Static HTML, CSS (`tailwind.css`, `global.css`), vendored JS (`vendor/chart-2.9.4.min.js`, `vendor/chartjs-plugin-dragdata-1.1.3.min.js`), icons, `.webp` device renders, `ear_config_file.json` (14,222 lines), and 21 device-specific views (`res/MainControl/MainControl_*.html`) supporting 20+ Nothing and CMF audio models.
   - Zero runtime CDN dependencies. Only external URLs are support/community links (`github.com`, `discord.gg`, `ko-fi.com`) on `res/index.html`.
2. **Hardware Transport (`navigator.serial` over Bluetooth RFCOMM)**:
   - `res/js/nothing_connected.js` opens a Bluetooth RFCOMM port for Fast Pair ID UUID `df21fe2c-2515-4fdb-8886-f12c4d67927c`, reads a 7-byte identification payload, extracts the 6-hex-char model ID (`FASTPAIR_MODELS`), saves `model` and `sku` to `localStorage`, and navigates to `MainControl_<codename>`.
   - `res/js/control.js` and `res/js/bluetooth_socket.js` call `navigator.serial.getPorts()` / `requestPort()` for Nothing SPP UUID `aeac4a03-dff5-498f-843a-34487cf133eb` (using the permission granted alongside `FASTPAIR_UUID` so no second prompt is needed) and exchange CRC-16 framed binary packets (`0x55 0x60 0x01 ...`).
3. **Routing & Web Runtime Assumptions**:
   - `nothing_connected.js` navigates via extensionless relative URLs (`MainControl_one`, `MainControl_sticks`, etc.), while `MainControl/*.html` references `../js/...` and `../assets/...`, and `bluetooth_socket.js` calls `fetch("/js/ear_config_file.json")` and redirects back to `"index.html"` on disconnect.
   - `control.js` attempts `navigator.serviceWorker.register("/sw.js")`.

---

## 2. Technology Decision: C# (.NET 10 LTS + WPF + WebView2 + WinRT RFCOMM) vs Rust

| Criterion | C# (.NET 10 + WPF + WebView2) | Rust (`wry`/`tauri` + `windows`) |
|---|---|---|
| **Windows Bluetooth RFCOMM** | First-class `async/await` WinRT projections (`Windows.Devices.Bluetooth.Rfcomm.RfcommDeviceService`, `StreamSocket`, `DeviceInformation`) | Manual COM/WinRT apartment handling (`IAsyncOperation`) or raw WinSock `AF_BTH` SDP plumbing |
| **WebView2 & Asset Virtualization** | Official `Microsoft.Web.WebView2` (`WebResourceRequested` on `https://ear.local/`, `AddScriptToExecuteOnDocumentCreatedAsync`, `WebMessageReceived`) | `wry` custom protocol; extra work for Windows STA threading and `WebView2Loader.dll` packaging |
| **Local Toolchain Readiness** | `.NET 8.0.34`, `.NET 10.0.15`, `.NET 11.0.0`, and `WebView2 158.0.4370.45` already installed | `rustc 1.100.0` installed, but `tauri-cli` / crates not yet fetched |
| **Desktop UX & System Tray** | Native WPF dark window, system tray icon, single-instance pipe, WinRT Bluetooth settings deep-link | Requires separate `tray-icon` + `win32` crates |
| **Packaging** | Single-file self-contained Portable `.exe` + WiX / Inno Setup Installer | Smaller binary (~8 MB vs ~70 MB self-contained .NET), NSIS/WiX |

**Decision**: **C# (`.NET 10 LTS`, `net10.0-windows10.0.19041.0`, WPF + WebView2)** is the strongest fit. It provides rock-solid native Windows Bluetooth RFCOMM APIs, zero-friction WebView2 virtual hosting and JS-to-native bridging, fast build/test cycles (`xUnit`), and clean Portable + Installable output.

---

## 3. Target Repository Layout

`ear-web/` remains cleanly cloned and unmodified as the upstream web source; our Windows application lives alongside it:

```text
d:\Nothing Ear (PC)\
├── ear-web\                        # Cloned upstream repo (reused directly as embedded web source)
├── src\
│   ├── EarPC.sln
│   ├── EarPC.App\                  # WPF + WebView2 host, system tray, native device picker
│   ├── EarPC.Bluetooth\            # RFCOMM transport abstractions + WinRT implementation
│   └── EarPC.Tests\                # xUnit unit & integration tests (transport, routing, bridge, protocol)
├── packaging\                      # Installer scripts (Inno Setup / WiX) & portable build configs
├── scripts\                        # Build, test, and release automation
└── docs\
    ├── IMPLEMENTATION_PLAN.md      # This master plan
    └── phases\
        ├── phase-1\                # REPORT.md + ARCHITECTURE.md
        ├── phase-2\                # REPORT.md + BLUETOOTH_BRIDGE.md
        ├── phase-3\                # REPORT.md + DESKTOP_FEATURES.md
        └── phase-4\                # REPORT.md + PACKAGING_AND_RELEASE.md
```

---

## 4. Phased Implementation Plan

> **Execution Rule**: Only **one phase** is implemented at a time. Each phase ends with automated verification tests, a phase completion `REPORT.md`, and reference documentation for subsequent phases, then pauses for user confirmation (`next`).

### Phase 1 — Solution Scaffolding, Embedded WebView2 Host & Virtual Router
**Goal**: Stand up the C# WPF + WebView2 desktop shell serving `ear-web/res/` completely offline on a virtual HTTPS origin with zero modifications to `ear-web/`.

**Scope**:
1. Create `EarPC.sln`, `EarPC.App` (`net10.0-windows10.0.19041.0`, WPF), `EarPC.Bluetooth`, and `EarPC.Tests` (xUnit).
2. Embed `ear-web/res/**/*` into `EarPC.App` as embedded resources (generated via `.csproj` wildcard item group so upstream updates are picked up automatically).
3. Implement `VirtualAssetRouter` serving `https://ear.local/` via WebView2 `AddWebResourceRequestedFilter`:
   - `/` and `/index.html` → `res/index.html`
   - `/MainControl_<name>` and `/MainControl/MainControl_<name>.html` → `res/MainControl/MainControl_<name>.html`
   - `/js/*`, `/assets/*`, `/icons/*`, `/global.css`, `/tailwind.css`, `/manifest.json` → corresponding embedded file with exact MIME types.
   - `/sw.js` → lightweight no-op Service Worker script (prevents stale PWA caching across desktop releases while keeping `control.js` registration error-free).
4. Handle external navigation (`github.com`, `discord.gg`, `ko-fi.com`, `mailto:`) by canceling in-app navigation and launching the default OS browser.
5. Apply Windows 11/10 dark title bar (`DwmSetWindowAttribute`), Nothing app icon (`ear-web/res/icons/`), appropriate default window size (`920×780`, min `720×600`) for `viewport_scale.js`, and Portable vs Installed `UserDataFolder` resolution.
6. **Testing & Verification**:
   - `dotnet test` unit tests for `VirtualAssetRouter` (all 21 `MainControl_*` routes, `ear_config_file.json`, MIME types, 404 handling) and path/mode resolver.
   - Automated WebView2 smoke test launching the app headlessly/briefly or verifying clean build + asset integrity.
7. **Phase Docs**: `docs/phases/phase-1/REPORT.md` and `docs/phases/phase-1/ARCHITECTURE.md`.

---

### Phase 2 — Windows Bluetooth RFCOMM Transport & `navigator.serial` Native Bridge
**Goal**: Replace Chromium's Web Serial dependency with a native Windows Bluetooth RFCOMM transport + `navigator.serial` JS polyfill so `ear-web` discovers, identifies, and controls Nothing/CMF earbuds inside WebView2.

**Scope**:
1. Implement `IBluetoothSerialTransport` & `WinRtRfcommTransport` in `EarPC.Bluetooth`:
   - Enumerate paired Bluetooth devices exposing `FASTPAIR_UUID` (`df21fe2c-2515-4fdb-8886-f12c4d67927c`) and/or `SPP_UUID` (`aeac4a03-dff5-498f-843a-34487cf133eb`) via `RfcommDeviceService.GetDeviceSelector(...)` + `DeviceInformation.FindAllAsync(...)`.
   - Open `StreamSocket` connections (`SocketProtectionLevel.BluetoothEncryptionAllowNullAuthentication` / `PlainSocket` fallback as needed by Windows RFCOMM drivers), stream asynchronous `ReadAsync` chunks, and serialize `WriteAsync` frames.
   - Handle clean disconnect, error propagation, and device-forget semantics.
2. Implement a native Nothing-styled **Device Picker Dialog** (triggered on `navigator.serial.requestPort`) showing paired matching Bluetooth audio devices, connection status, refresh button, and a "Open Windows Bluetooth Settings" (`ms-settings:bluetooth`) helper button.
3. Implement `SerialBridgeHost` + injected JS polyfill (`AddScriptToExecuteOnDocumentCreatedAsync`):
   - Full `navigator.serial` API surface used by `ear-web`: `getPorts()`, `requestPort(options)`, `port.getInfo()`, `port.open(opts)`, `port.close()`, `port.forget()`, `port.readable.getReader()`, `port.writable.getWriter()`.
   - Grant both `FASTPAIR_UUID` and `SPP_UUID` handles for the chosen physical Bluetooth device when `allowedBluetoothServiceClassIds` includes both, persisting authorization across the `index.html` → `MainControl_<codename>` page navigation so `updateBudsInfo()` connects seamlessly without a second picker.
4. **Testing & Verification**:
   - Unit tests for binary frame chunking/base64 bridge encoding, port permission lifecycle (`requestPort` → `getPorts` → `forget`), and mock Fast Pair + Nothing SPP protocol simulator (testing `0x55 0x60` CRC-16 frame exchange for Battery `0xC007`, Firmware `0xC042`, ANC `0xC01E`, EQ `0xC01F`).
   - End-to-end WebView2 integration test with the mock transport verifying `index.html` Connect → Fast Pair 7-byte ID (`FEB1C7` Nothing Ear) → navigation to `MainControl_twos` → live UI update of battery, firmware, and ANC/EQ state.
5. **Phase Docs**: `docs/phases/phase-2/REPORT.md` and `docs/phases/phase-2/BLUETOOTH_BRIDGE.md`.

---

### Phase 3 — Full Feature Verification & Desktop-Native UX Enhancements
**Goal**: Verify all `ear-web` device workflows end-to-end and add native Windows desktop capabilities (tray, single-instance, diagnostics, auto-reconnect).

**Scope**:
1. **Protocol & UI Regression Pass**:
   - Verify Fast Pair + SPP flows across representative models (earbuds with L/R/Case like `B171` Nothing Ear, headphones like `B170` Headphone (1), CMF Buds Pro 2 `B172`/`B195` Smart Dial, and reboot-reconnect flow `awaitingReboot`).
   - Fix any WebView2-specific JS/CSS edge cases discovered (e.g., `alert()` replacement, drag-data EQ chart pointer events, popup sizing, debug console toggle via `--debug`).
2. **Desktop Enhancements**:
   - **Single-Instance Guard**: Named mutex + named pipe activating and restoring the running window on second launch.
   - **System Tray Integration**: Optional Minimize-to-Tray / Close-to-Tray setting, tray icon tooltip showing connected model & battery, context menu (`Show Window`, `Reconnect`, `Quit`).
   - **Diagnostics & Debug Mode**: Optional `--debug` CLI flag / menu toggle opening WebView2 DevTools or packet log viewer for troubleshooting Bluetooth connections.
3. **Testing & Verification**:
   - Unit tests for single-instance activation, app settings persistence (portable vs installed paths), and tray view-model state.
   - Full mocked end-to-end test suite exercising EQ writes, ANC transitions, gesture updates, and unexpected disconnect recovery back to `index.html`.
4. **Phase Docs**: `docs/phases/phase-3/REPORT.md` and `docs/phases/phase-3/DESKTOP_FEATURES.md`.

---

### Phase 4 — Portable Build, Windows Installer & Release Automation
**Goal**: Package the verified application into production-ready **Portable** and **Installable** Windows distributions with automated verification.

**Scope**:
1. **Portable Distribution**:
   - Self-contained single-file `NothingEarPC-Portable-win-x64.exe` (via `dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true`).
   - Portable runtime detection (`portable.mode` marker or build constant) storing WebView2 profile & app settings in `./data/` beside the executable.
2. **Installable Distribution**:
   - Build a clean Windows installer (`NothingEarPC-Setup-win-x64.exe` via Inno Setup 6 or WiX v5 MSI) installing to `%ProgramFiles%\Nothing Ear (PC)`, creating Start Menu + optional Desktop shortcuts, registering Add/Remove Programs uninstaller, checking/bootstrapping WebView2 Evergreen Runtime if absent, and storing user data in `%LocalAppData%\NothingEarPC`.
3. **Automation (`scripts/build-release.ps1`)**:
   - Runs full `dotnet test` suite, builds Portable + Installer outputs under `dist/`, and writes `SHA256SUMS.txt`.
4. **Testing & Verification**:
   - Launch and smoke-test Portable `.exe` from an isolated clean folder (verifying `./data` creation and zero external dependencies).
   - Install, launch, verify shortcuts/registry entry, and cleanly uninstall the Installer build.
5. **Phase Docs**: `docs/phases/phase-4/REPORT.md` and `docs/phases/phase-4/PACKAGING_AND_RELEASE.md`.
