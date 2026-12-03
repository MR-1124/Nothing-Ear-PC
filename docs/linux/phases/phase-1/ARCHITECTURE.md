# Linux Phase 1 Architecture — Repository Organization, `EarPC.Linux.Core`, and GTK3 + WebKitGTK Host

## 1. Platform Separation & Folder Layout

To guarantee zero regressions to the shipping Windows build while sharing cross-platform logic cleanly, documentation, binaries, and source projects are strictly partitioned by platform:

```text
docs/
├── README.md
├── windows/
│   ├── IMPLEMENTATION_PLAN.md
│   └── phases/
└── linux/
    ├── IMPLEMENTATION_PLAN.md
    └── phases/
        └── phase-1/
            ├── ARCHITECTURE.md
            └── REPORT.md

dist/
├── windows/        # Windows portable, MSI installer, and SHA256SUMS.txt
└── linux/          # Reserved for verified Phase 4 Linux release artifacts

src/
├── EarPC.slnx                  # Untouched Windows solution
├── EarPC.Bluetooth/            # Untouched Windows Bluetooth + shared core C# files
├── EarPC.App/                  # Untouched WPF + WebView2 Windows host
├── EarPC.Tests/                # Untouched Windows test suite
└── linux/
    ├── EarPC.Linux.slnx
    ├── EarPC.Linux.Core/       # net10.0 cross-platform core + asset router + bridge shim
    ├── EarPC.Linux.App/        # net10.0 GTK3 + WebKitGTK P/Invoke desktop host
    └── EarPC.Linux.Tests/      # net10.0 xUnit verification suite
```

## 2. Shared Cross-Platform Core (`EarPC.Linux.Core`)

Instead of duplicating C# logic, `EarPC.Linux.Core` (`net10.0`) links the pure platform-neutral files directly from `src/EarPC.Bluetooth/`:
- `AppEnvironment.cs` (`--portable`, `portable.mode`, or `SpecialFolder.LocalApplicationData` -> `~/.local/share/NothingEarPC` on Linux)
- `AppSettings.cs` (`AppSettings`, `RememberedBluetoothDevice`, `AppSettingsStore`)
- `BluetoothProtocolConstants.cs`
- `FlyoutState.cs`
- `IBluetoothSerialTransport.cs`
- `IDevicePicker.cs`
- `MockNothingBluetoothTransport.cs`
- `ProtocolDiagnosticsLog.cs`
- `SerialBridgeHost.cs`

`EarPC.Linux.Core` also embeds upstream `ear-web/res/**/*`, `src/EarPC.App/WebAssets/**/*`, `icons/*.png`, `src/EarPC.App/Assets/app.ico`, and its Linux WebKit bridge shim `src/linux/EarPC.Linux.Core/WebAssets/linux-bridge-shim.js`.

### 2.1 `LinuxVirtualAssetRouter`

WebKitGTK cannot intercept `https://` for an arbitrary host cleanly without triggering TLS checks, so `LinuxVirtualAssetRouter` supports both:
- **`ear://ear.local/...`** (primary Linux WebKitGTK custom scheme, registered as secure and CORS-enabled via `WebKitSecurityManager`)
- **`https://ear.local/...`** (parity for shared asset/helper tests)

Resolution order matches Windows `VirtualAssetRouter`:
1. `/` and `/index.html` -> `desktop-ui/index.html` with `<script src="/linux-bridge-shim.js"></script>` injected before `</head>`.
2. `/sw.js` -> no-op service worker script.
3. `/MainControl_<slug>` -> `ear-web/MainControl/MainControl_<slug>.html` with `/desktop-theme.css`, `/linux-bridge-shim.js`, and `/serial-polyfill.js` injected before `</head>`.
4. Embedded `desktop-ui/*` overrides (CSS, shell JS, `icons/dark_mode.png`, `icons/light_mode.png`, `icons/transparent.png`, `linux-bridge-shim.js`).
5. Embedded `ear-web/*` static assets (`/assets/*`, `/js/*`, `/css/*`, `/ear_config_file.json`).
6. Strict path traversal (`..`, `.`, null-byte) and non-`ear.local` origin rejection.

### 2.2 `linux-bridge-shim.js` & `LinuxDesktopBridgeHelpers`

`linux-bridge-shim.js` polyfills the WebView2 `window.chrome.webview` contract over WebKitGTK's native `window.webkit.messageHandlers.earHost`:
- Outbound JS -> Host: `window.chrome.webview.postMessage(payload)` serializes payloads to `window.webkit.messageHandlers.earHost.postMessage(...)`.
- Inbound Host -> JS: `window.__earReceiveHostMessage(payload)` dispatches standard `MessageEvent("message", { data })` objects to registered `addEventListener("message", ...)` listeners and `webview.onmessage`.

`LinuxDesktopBridgeHelpers.BuildStartupBootstrapScript(...)` generates a `DocumentStart` `WebKitUserScript` combining:
1. `linux-bridge-shim.js`
2. `window.__earInitialTheme` and `window.__earRememberedDevices`
3. `window.__earPlatform = "linux"`
4. `serial-polyfill.js` (so `navigator.serial` exists on both `ear://ear.local/index.html` and `/MainControl_*`, matching Windows `MainWindow.xaml.cs`).

## 3. Native Linux Host (`EarPC.Linux.App`)

`EarPC.Linux.App` compiles as a zero-NuGet-native-binding `net10.0` executable (`NothingEarPC`) using direct P/Invoke bindings (`LinuxGtkInterop.cs`) and `NativeLibrary.SetDllImportResolver`:
- **GTK / GLib / GdkPixbuf**: `libgtk-3.so.0`, `libgdk-3.so.0`, `libgdk_pixbuf-2.0.so.0`, `libglib-2.0.so.0`, `libgobject-2.0.so.0`, `libgio-2.0.so.0`.
- **WebKitGTK & JavaScriptCore**: probes `libwebkit2gtk-4.1.so.0` + `libjavascriptcoregtk-4.1.so.0` first (Ubuntu 24.04+, Fedora, Arch, Mint 22, etc.), with fallback to `libwebkit2gtk-4.0.so.37` + `libjavascriptcoregtk-4.0.so.18` (Ubuntu 22.04, Debian 11/12).

### Window Shell & Lifecycle (`LinuxMainWindow.cs`)
- Custom GTK3 `GtkHeaderBar` themed via `GtkCssProvider` (`.ear-dark` / `.ear-light`) synchronized with web `window.earDesktop.applyTheme(...)` and `settings.json` persistence, switching embedded `dark_mode.png` / `light_mode.png` window & header icons dynamically.
- Header controls: `NOTHING EAR (PC)`, `PORTABLE` / `DESKTOP` badge, `Home`, `Bluetooth` (launches `gnome-control-center bluetooth`, `kcmshell6`/`kcmshell5 kcm_bluetooth`, `blueman-manager`, or `blueberry`), `Reload`, Light/Dark toggle, `Settings` (Phase 3 placeholder dialog), and `DevTools` (when `--debug` is passed).
- External URI navigation (`decide-policy` signal) blocks non-`ear://ear.local` navigation inside WebKit and hands `http://`/`https://` URIs to `xdg-open`.
- Headless `--smoke-test` mode runs a DOM & fetch probe inside the live WebKitGTK view verifying `window.chrome.webview`, `window.earDesktop`, `navigator.serial`, `#scan_button-c`, `[data-device-card]`, and `fetch('/MainControl_twos')`.
