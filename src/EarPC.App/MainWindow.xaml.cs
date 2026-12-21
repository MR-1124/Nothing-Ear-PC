using System.ComponentModel;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using EarPC.App.Dialogs;
using EarPC.App.Interop;
using EarPC.App.Services;
using EarPC.Bluetooth;
using Microsoft.Web.WebView2.Core;

namespace EarPC.App;

public partial class MainWindow : Window
{
    private readonly AppEnvironment _environment;
    private readonly AppSettings _settings;
    private readonly ProtocolDiagnosticsLog _diagnostics = new();
    private readonly bool _debugMode;
    private readonly bool _smokeTestMode;
    private readonly bool _mockBtTestMode;
    private readonly bool _startInTray;
    private readonly VirtualAssetRouter _assetRouter;

    private TrayIconService? _trayIcon;
    private TrayFlyoutWindow? _flyoutWindow;
    private GlobalHotkeyService? _hotkeys;
    private readonly LowBatteryMonitor _lowBatteryMonitor = new();
    private SerialBridgeHost? _serialBridge;
    private MockNothingBluetoothTransport? _mockTransport;
    private FlyoutState _latestFlyoutState = FlyoutState.Disconnected;
    private string? _pendingConnectionError;
    private readonly object _settingsLock = new();
    private string? _activeBluetoothAddress;
    private volatile bool _isOnHomeHub = true;
    private readonly CancellationTokenSource _autoConnectCts = new();
    private readonly ConcurrentDictionary<string, byte> _suppressedAutoConnectAddresses = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTime> _autoConnectCooldowns = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, int> _autoConnectAttempts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _wasConnectedByMonitor = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _forceExit;
    private bool _smokeNavCompleted;
    private bool _mockBtConnectTriggered;
    private bool _mockBtPhaseVerified;
    private bool _mockBtDisconnectTested;
    private readonly List<string> _smokeErrors = [];

    public MainWindow(
        AppEnvironment environment,
        bool debugMode,
        bool smokeTestMode,
        bool mockBtTestMode = false,
        bool startInTray = false)
    {
        _environment = environment;
        _settings = AppSettingsStore.Load(environment);
        _diagnostics.AttachLogDirectory(environment.LogsDirectory);
        _debugMode = debugMode;
        _smokeTestMode = smokeTestMode;
        _mockBtTestMode = mockBtTestMode;
        _startInTray = startInTray;
        _assetRouter = new VirtualAssetRouter();

        InitializeComponent();

        TitleBarDarkLogo.Source = AppThemeService.LoadEmbeddedPngBitmap("dark_mode.png");
        TitleBarLightLogo.Source = AppThemeService.LoadEmbeddedPngBitmap("light_mode.png");

        ModeBadgeText.Text = environment.IsPortable ? "PORTABLE" : "DESKTOP";
        VersionBadgeText.Text = $"v{AppThemeService.GetAppVersion()}";
        DevToolsButton.Visibility = debugMode ? Visibility.Visible : Visibility.Collapsed;

        if (!smokeTestMode && !mockBtTestMode)
        {
            _flyoutWindow = new TrayFlyoutWindow();
            _flyoutWindow.CommandRequested += cmd => Dispatcher.InvokeAsync(() => DispatchFlyoutCommandAsync(cmd));
            _flyoutWindow.OpenMainWindowRequested += () => Dispatcher.Invoke(RestoreFromTray);
            _flyoutWindow.QuitRequested += () => Dispatcher.Invoke(ForceExit);
            _flyoutWindow.ThemeToggleRequested += () => Dispatcher.Invoke(ToggleThemeAndPersist);

            _trayIcon = new TrayIconService(_settings.IsLightTheme);
            _trayIcon.FlyoutToggleRequested += () => Dispatcher.Invoke(() => _flyoutWindow?.ToggleNearCursor());
            _trayIcon.ShowRequested += () => Dispatcher.Invoke(RestoreFromTray);
            _trayIcon.BluetoothSettingsRequested += () => OpenExternalUri("ms-settings:bluetooth");
            _trayIcon.ExitRequested += () => Dispatcher.Invoke(ForceExit);

            _hotkeys = new GlobalHotkeyService(this);
            _hotkeys.CycleAncRequested += () => Dispatcher.InvokeAsync(CycleAncAsync);
            _hotkeys.ToggleBassRequested += () => Dispatcher.InvokeAsync(() => DispatchFlyoutCommandAsync(new { action = "toggleBassEnhance" }));
            _hotkeys.ToggleFlyoutRequested += () => Dispatcher.Invoke(() => _flyoutWindow?.ToggleNearCursor());

            WindowsStartupService.Sync(_settings.StartWithWindows, Environment.ProcessPath, _environment.IsPortable);
        }

        ApplyTheme(_settings.IsLightTheme, animate: false);

        SourceInitialized += (_, _) => NativeWindowChrome.ApplyThemeFrame(this, _settings.IsLightTheme);
        StateChanged += MainWindow_StateChanged;
        PreviewKeyDown += MainWindow_PreviewKeyDown;
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        Closed += MainWindow_Closed;
    }

    public void RestoreFromTray()
    {
        ShowInTaskbar = true;
        if (!IsVisible)
        {
            Show();
        }
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    public void ForceExit()
    {
        _forceExit = true;
        Close();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _hotkeys?.SetEnabled(_settings.GlobalHotkeysEnabled);
        try
        {
            await InitializeWebViewAsync();
            if (!_smokeTestMode && !_mockBtTestMode)
            {
                _ = Task.Run(() => RunAutoConnectMonitorAsync(_autoConnectCts.Token));
                if (_settings.CheckForUpdates)
                {
                    _ = Task.Run(CheckForUpdatesOnStartupAsync);
                }
            }
        }
        catch (WebView2RuntimeNotFoundException)
        {
            if (_smokeTestMode || _mockBtTestMode)
            {
                Console.Error.WriteLine("TEST_FAIL: WebView2 runtime not found.");
                Environment.ExitCode = 1;
                ForceExit();
                return;
            }

            System.Windows.MessageBox.Show(
                this,
                "Microsoft Edge WebView2 Evergreen Runtime is required to run Nothing Ear (PC).\n\n" +
                "Download it from:\nhttps://developer.microsoft.com/microsoft-edge/webview2/",
                "Nothing Ear (PC) — Missing Runtime",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        catch (Exception ex)
        {
            if (_smokeTestMode || _mockBtTestMode)
            {
                Console.Error.WriteLine($"TEST_FAIL: WebView2 initialization threw: {ex}");
                Environment.ExitCode = 1;
                ForceExit();
                return;
            }

            System.Windows.MessageBox.Show(
                this,
                $"Failed to initialize WebView2 runtime.\n\n{ex.Message}",
                "Nothing Ear (PC)",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void OnPowerModeChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Resume)
        {
            _autoConnectCooldowns.Clear();
            _autoConnectAttempts.Clear();
            _suppressedAutoConnectAddresses.Clear();
            _wasConnectedByMonitor.Clear();
            _diagnostics.Record("SYS", "power", "System resumed from sleep; reset auto-connect state.");
        }
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (!_forceExit && !_smokeTestMode && !_mockBtTestMode && _settings.CloseToTray)
        {
            e.Cancel = true;
            Hide();
        }
    }

    private async void MainWindow_Closed(object? sender, EventArgs e)
    {
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        try { _autoConnectCts.Cancel(); } catch { }
        _autoConnectCts.Dispose();

        _hotkeys?.Dispose();
        _hotkeys = null;

        _flyoutWindow?.Close();
        _flyoutWindow = null;

        _trayIcon?.Dispose();
        _trayIcon = null;

        if (_serialBridge is not null)
        {
            await _serialBridge.DisposeAsync();
        }
    }

    private async Task InitializeWebViewAsync()
    {
        var creationOptions = new CoreWebView2EnvironmentOptions();
        var env = await CoreWebView2Environment.CreateAsync(
            browserExecutableFolder: null,
            userDataFolder: _environment.WebView2UserDataDirectory,
            options: creationOptions);

        await WebView.EnsureCoreWebView2Async(env);

        CoreWebView2 core = WebView.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = _debugMode;
        core.Settings.AreDevToolsEnabled = true;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;

        core.AddWebResourceRequestedFilter(
            $"{BluetoothProtocolConstants.VirtualOrigin}/*",
            CoreWebView2WebResourceContext.All);

        core.WebResourceRequested += Core_WebResourceRequested;
        core.WebResourceResponseReceived += Core_WebResourceResponseReceived;
        core.NavigationStarting += Core_NavigationStarting;
        core.NewWindowRequested += Core_NewWindowRequested;
        core.WebMessageReceived += Core_WebMessageReceived;
        core.NavigationCompleted += Core_NavigationCompleted;

        IBluetoothSerialTransport transport;
        if (_mockBtTestMode)
        {
            _mockTransport = new MockNothingBluetoothTransport();
            transport = _mockTransport;
        }
        else
        {
            transport = new WinRtRfcommTransport();
        }

        IDevicePicker picker = _mockBtTestMode
            ? new AutoSelectFirstDevicePicker()
            : new WpfDevicePicker(this);

        _serialBridge = new SerialBridgeHost(transport, picker, new WebView2Messenger(core), _diagnostics);
        _serialBridge.DeviceAuthorized += choice =>
        {
            if (_mockBtTestMode || _smokeTestMode)
            {
                return;
            }
            _pendingConnectionError = null;
            Volatile.Write(ref _activeBluetoothAddress, choice.BluetoothAddress);
            _suppressedAutoConnectAddresses.TryRemove(choice.BluetoothAddress, out _);
            _autoConnectAttempts.TryRemove(choice.BluetoothAddress, out _);
            lock (_settingsLock)
            {
                _settings.LastDeviceName = choice.DeviceName;
                _settings.LastDeviceAddress = choice.BluetoothAddress;
                AppSettingsStore.Save(_environment, _settings);
            }
        };
        _serialBridge.ErrorOccurred += err =>
        {
            if (!_mockBtTestMode && !_smokeTestMode)
            {
                _pendingConnectionError = err;
                Dispatcher.InvokeAsync(async () =>
                {
                    if (WebView.CoreWebView2?.Source?.Contains("index.html", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        string msgJson = JsonSerializer.Serialize(err);
                        await WebView.CoreWebView2.ExecuteScriptAsync($"window.showHostConnectionError?.({msgJson});");
                    }
                });
            }
        };

        string themeInitScript =
            $"window.__earInitialTheme = '{(_settings.IsLightTheme ? "light" : "dark")}';\n" +
            $"window.__earAppVersion = '{AppThemeService.GetAppVersion()}';\n" +
            $"window.__earRememberedDevices = {BuildRememberedDevicesJson()};";
        await core.AddScriptToExecuteOnDocumentCreatedAsync(themeInitScript);

        if (_assetRouter.TryResolve($"{BluetoothProtocolConstants.VirtualOrigin}/serial-polyfill.js", out VirtualAssetResponse polyfill))
        {
            string polyfillScript = Encoding.UTF8.GetString(polyfill.Body);
            await core.AddScriptToExecuteOnDocumentCreatedAsync(polyfillScript);
        }

        string initialUrl = _debugMode
            ? $"{BluetoothProtocolConstants.VirtualOrigin}/index.html?debug=1"
            : $"{BluetoothProtocolConstants.VirtualOrigin}/index.html";

        core.Navigate(initialUrl);
    }

    private void Core_WebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (WebView.CoreWebView2 is null)
        {
            return;
        }

        if (!_assetRouter.TryResolve(e.Request.Uri, out VirtualAssetResponse asset))
        {
            return;
        }

        var headers = $"Content-Type: {asset.ContentType}\r\nCache-Control: no-cache";
        var stream = new MemoryStream(asset.Body);
        e.Response = WebView.CoreWebView2.Environment.CreateWebResourceResponse(
            stream,
            asset.StatusCode,
            asset.ReasonPhrase,
            headers);
    }

    private void Core_WebResourceResponseReceived(object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        if (!_smokeTestMode && !_mockBtTestMode)
        {
            return;
        }

        if (e.Request.Uri.StartsWith(BluetoothProtocolConstants.VirtualOrigin, StringComparison.OrdinalIgnoreCase) &&
            e.Response.StatusCode >= 400)
        {
            _smokeErrors.Add($"HTTP {e.Response.StatusCode} for {e.Request.Uri}");
        }
    }

    private async void Core_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (IsVirtualOriginUri(e.Uri))
        {
            UpdateRouteChrome(e.Uri);
            if (_serialBridge is not null)
            {
                await _serialBridge.CloseAllOpenPortsAsync();
            }
            return;
        }

        e.Cancel = true;
        OpenExternalUri(e.Uri);
    }

    private void Core_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (!IsVirtualOriginUri(e.Uri))
        {
            OpenExternalUri(e.Uri);
        }
        else
        {
            WebView.CoreWebView2?.Navigate(e.Uri);
        }
    }

    private async void Core_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!IsVirtualOriginUri(e.Source))
        {
            _diagnostics.Record("WEB-WARN", "origin", $"Blocked web message from untrusted origin: {e.Source}");
            return;
        }

        try
        {
            if (_serialBridge is not null && await _serialBridge.HandleWebMessageAsync(e.WebMessageAsJson))
            {
                return;
            }

            using JsonDocument doc = JsonDocument.Parse(e.WebMessageAsJson);
            if (!doc.RootElement.TryGetProperty("type", out JsonElement typeEl))
            {
                return;
            }

            string? type = typeEl.GetString();
            switch (type)
            {
                case "openBluetoothSettings":
                    OpenExternalUri("ms-settings:bluetooth");
                    break;

                case "openDiagnostics":
                    OpenSettingsDialog();
                    break;

                case "webDiagnostic":
                    RecordWebDiagnostic(doc.RootElement);
                    break;

                case "deviceRecognized":
                    HandleDeviceRecognized(doc.RootElement);
                    break;

                case "contextChanged":
                    if (doc.RootElement.TryGetProperty("label", out JsonElement labelEl) &&
                        labelEl.GetString() is { Length: > 0 } label)
                    {
                        ContextText.Text = label;
                    }
                    break;

                case "deviceStatus":
                    UpdateLiveDeviceStatus(doc.RootElement);
                    break;

                case "flyoutState":
                    if (doc.RootElement.TryGetProperty("state", out JsonElement stateEl))
                    {
                        FlyoutState? parsed = JsonSerializer.Deserialize<FlyoutState>(stateEl.GetRawText());
                        if (parsed is not null)
                        {
                            _latestFlyoutState = parsed;
                            _flyoutWindow?.UpdateState(parsed);
                            CheckLowBatteryAlerts(parsed);
                        }
                    }
                    break;

                case "showMainWindow":
                    RestoreFromTray();
                    break;

                case "smokeCheck":
                    if (_smokeTestMode && _smokeNavCompleted)
                    {
                        CompleteSmokeTest(doc.RootElement);
                    }
                    break;

                case "mockBtVerified":
                    if (_mockBtTestMode)
                    {
                        await HandleMockBtVerifiedAsync(doc.RootElement);
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            if (_debugMode)
            {
                Debug.WriteLine($"WebMessage parse error: {ex.Message}");
            }
        }
    }

    private void RecordWebDiagnostic(JsonElement root)
    {
        string level = root.TryGetProperty("level", out JsonElement lvlEl) ? lvlEl.GetString() ?? "info" : "info";
        string source = root.TryGetProperty("source", out JsonElement srcEl) ? srcEl.GetString() ?? "web" : "web";
        string message = root.TryGetProperty("message", out JsonElement msgEl) ? msgEl.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        string tag = level.Equals("error", StringComparison.OrdinalIgnoreCase)
            ? "WEB-ERR"
            : level.Equals("warn", StringComparison.OrdinalIgnoreCase) ? "WEB-WARN" : "WEB";
        _diagnostics.Record(tag, source, message);
    }

    private void UpdateLiveDeviceStatus(JsonElement payload)
    {
        string model = payload.TryGetProperty("model", out var mEl) ? mEl.GetString() ?? "" : "";
        string battery = payload.TryGetProperty("batterySummary", out var bEl) ? bEl.GetString() ?? "" : "";

        if (!string.IsNullOrWhiteSpace(battery))
        {
            BatteryText.Text = battery;
            BatteryPill.Visibility = Visibility.Visible;
        }
        else
        {
            BatteryPill.Visibility = Visibility.Collapsed;
        }

        string traySummary = string.IsNullOrWhiteSpace(model)
            ? "Connected"
            : string.IsNullOrWhiteSpace(battery) ? model : $"{model} · {battery}";
        _trayIcon?.UpdateStatus(traySummary);
    }

    private async void Core_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        LoadingOverlay.Visibility = Visibility.Collapsed;

        if (!string.IsNullOrEmpty(_pendingConnectionError) &&
            WebView.CoreWebView2.Source.Contains("index.html", StringComparison.OrdinalIgnoreCase))
        {
            string msgJson = JsonSerializer.Serialize(_pendingConnectionError);
            _pendingConnectionError = null;
            await WebView.CoreWebView2.ExecuteScriptAsync($"window.showHostConnectionError?.({msgJson});");
        }

        if (_mockBtTestMode)
        {
            await RunMockBtVerificationStepAsync(e);
            return;
        }

        if (!_smokeTestMode)
        {
            return;
        }

        _smokeNavCompleted = true;
        if (!e.IsSuccess)
        {
            _smokeErrors.Add($"Navigation failed with status {e.WebErrorStatus}");
        }

        const string probeScript = """
            (() => {
                const scanBtn = document.getElementById('scan_button-c');
                const deviceCards = document.querySelectorAll('[data-device-card]').length;
                const hasDesktopBridge = typeof window.earDesktop === 'object';
                const hasSerial = typeof navigator.serial === 'object';
                window.chrome.webview.postMessage({
                    type: 'smokeCheck',
                    title: document.title,
                    hasScanButton: !!scanBtn,
                    scanText: scanBtn ? scanBtn.innerText : '',
                    deviceCards,
                    hasDesktopBridge,
                    hasSerial
                });
            })();
            """;

        try
        {
            await WebView.CoreWebView2.ExecuteScriptAsync(probeScript);
        }
        catch (Exception ex)
        {
            _smokeErrors.Add($"Smoke probe script failed: {ex.Message}");
            Environment.ExitCode = 1;
            ForceExit();
        }
    }

    private async Task RunMockBtVerificationStepAsync(CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess)
        {
            _smokeErrors.Add($"Navigation failed: {e.WebErrorStatus}");
            Environment.ExitCode = 1;
            ForceExit();
            return;
        }

        string currentSource = WebView.CoreWebView2.Source;
        if (!_mockBtConnectTriggered &&
            currentSource.Contains("index.html", StringComparison.OrdinalIgnoreCase))
        {
            _mockBtConnectTriggered = true;
            await Task.Delay(250);
            await WebView.CoreWebView2.ExecuteScriptAsync("document.getElementById('scan_button').click();");
            return;
        }

        if (_mockBtDisconnectTested &&
            currentSource.Contains("index.html", StringComparison.OrdinalIgnoreCase))
        {
            // Disconnect recovery back to index.html succeeded!
            Environment.ExitCode = _smokeErrors.Count > 0 ? 1 : 0;
            ForceExit();
            return;
        }

        if (currentSource.Contains("MainControl_twos", StringComparison.OrdinalIgnoreCase))
        {
            const string verifyScript = """
                (() => {
                    const deadline = Date.now() + 5000;
                    const timer = setInterval(() => {
                        const fw = (document.getElementById('settings_subtitle_firmware')?.textContent || '').trim();
                        const batL = (document.getElementById('battery-l')?.textContent || '').trim();
                        const batR = (document.getElementById('battery-r')?.textContent || '').trim();
                        const prod = (document.getElementById('prod_name')?.textContent || '').trim();
                        const overlay = document.getElementById('device_loading_overlay');
                        const overlayHidden = !overlay || window.getComputedStyle(overlay).display === 'none';
                        if ((overlayHidden && fw === '1.0.1.54' && batL.includes('85') && batR.includes('90')) || Date.now() > deadline) {
                            clearInterval(timer);
                            // Exercise flyout bridge commands (EQ + ANC mode + ANC strength) + Carousel right->right + Theme toggle
                            if (window.earDesktop && typeof window.earDesktop.executeFlyoutCommand === 'function') {
                                window.earDesktop.executeFlyoutCommand({ action: 'selectEqMode', index: 1 });
                                window.earDesktop.executeFlyoutCommand({ action: 'setAncMode', mode: 'on' });
                                window.earDesktop.executeFlyoutCommand({ action: 'setAncStrength', strength: 'low' });
                                window.earDesktop.executeFlyoutCommand({ action: 'setAncStrength', strength: 'high' });
                            }
                            const rightArrow = document.getElementById('right-arrow');
                            if (rightArrow) {
                                rightArrow.click();
                                setTimeout(() => { rightArrow.click(); }, 120);
                            }
                            if (window.earDesktop && typeof window.earDesktop.applyTheme === 'function') {
                                window.earDesktop.applyTheme('light');
                            }
                            setTimeout(() => {
                                const p1 = document.getElementById('page_1_container');
                                const p2 = document.getElementById('page_2_container');
                                const p3 = document.getElementById('page_3_container');
                                const op1 = p1 ? parseFloat(window.getComputedStyle(p1).opacity || '1') : -1;
                                const op2 = p2 ? parseFloat(window.getComputedStyle(p2).opacity || '1') : -1;
                                const op3 = p3 ? parseFloat(window.getComputedStyle(p3).opacity || '0') : -1;
                                const themeVal = document.documentElement.dataset.theme || '';
                                const hasCredit = !!document.getElementById('mr1124_credit_line');
                                window.chrome.webview.postMessage({
                                    type: 'mockBtVerified',
                                    firmware: fw,
                                    batteryLeft: batL,
                                    batteryRight: batR,
                                    prodName: prod,
                                    op1,
                                    op2,
                                    op3,
                                    themeVal,
                                    hasCredit
                                });
                            }, 650);
                        }
                    }, 100);
                })();
                """;
            await WebView.CoreWebView2.ExecuteScriptAsync(verifyScript);
        }
    }

    private async Task HandleMockBtVerifiedAsync(JsonElement payload)
    {
        if (_mockBtPhaseVerified)
        {
            return;
        }
        _mockBtPhaseVerified = true;

        string fw = payload.TryGetProperty("firmware", out var fwEl) ? fwEl.GetString() ?? "" : "";
        string batL = payload.TryGetProperty("batteryLeft", out var blEl) ? blEl.GetString() ?? "" : "";
        string batR = payload.TryGetProperty("batteryRight", out var brEl) ? brEl.GetString() ?? "" : "";
        double op1 = payload.TryGetProperty("op1", out var o1El) ? o1El.GetDouble() : -1;
        double op2 = payload.TryGetProperty("op2", out var o2El) ? o2El.GetDouble() : -1;
        double op3 = payload.TryGetProperty("op3", out var o3El) ? o3El.GetDouble() : -1;
        string themeVal = payload.TryGetProperty("themeVal", out var thEl) ? thEl.GetString() ?? "" : "";
        bool hasCredit = payload.TryGetProperty("hasCredit", out var crEl) && crEl.GetBoolean();

        bool hasEqSet = _mockTransport?.ReceivedSppCommands.Any(c => c.Command == 0xF010 && c.Payload.Length > 0 && c.Payload[0] == 3) == true;
        bool hasAncSet = _mockTransport?.ReceivedSppCommands.Any(c => c.Command == 0xF00F) == true;
        bool hasAncHighSet = _mockTransport?.ReceivedSppCommands.Any(c => c.Command == 0xF00F && c.Payload.Length >= 2 && c.Payload[0] == 0x01 && c.Payload[1] == 0x01) == true;
        bool hasBatteryPill = BatteryPill.Visibility == Visibility.Visible && BatteryText.Text.Contains("85", StringComparison.Ordinal);
        bool hasCleanCarousel = op1 > 0.9 && op2 > 0.9 && op3 > 0.9;
        bool hasThemeAndCredit = themeVal == "light" && hasCredit;
        bool hasFlyoutState = _latestFlyoutState.IsConnected &&
                              _latestFlyoutState.Battery.Left == 85 &&
                              _latestFlyoutState.Battery.Right == 90 &&
                              _latestFlyoutState.Equalizer.Supported &&
                              _latestFlyoutState.Equalizer.Modes.Count >= 4 &&
                              _latestFlyoutState.Anc.Supported &&
                              _latestFlyoutState.Anc.Mode == "on" &&
                              _latestFlyoutState.Anc.Strength == "high";

        if (fw != "1.0.1.54" || !batL.Contains("85", StringComparison.Ordinal) || !batR.Contains("90", StringComparison.Ordinal) ||
            !hasEqSet || !hasAncSet || !hasAncHighSet || !hasBatteryPill || !hasCleanCarousel || !hasThemeAndCredit || !hasFlyoutState)
        {
            _smokeErrors.Add($"MockBT checks failed: fw={fw}, batL={batL}, batR={batR}, hasEqSet={hasEqSet}, hasAncSet={hasAncSet}, hasAncHighSet={hasAncHighSet}, hasBatteryPill={hasBatteryPill}, carousel=({op1},{op2},{op3}), theme={themeVal}, credit={hasCredit}, hasFlyoutState={hasFlyoutState}");
            Environment.ExitCode = 1;
            ForceExit();
            return;
        }

        // Now test unexpected remote disconnect recovery -> must navigate back to index.html
        _mockBtDisconnectTested = true;
        _mockTransport?.SimulateRemoteDisconnect();

        // Safety timeout in case disconnect redirect stalls
        await Task.Delay(4000);
        if (IsVisible)
        {
            _smokeErrors.Add("Timed out waiting for disconnect redirect back to index.html");
            Environment.ExitCode = 1;
            ForceExit();
        }
    }

    private void CompleteSmokeTest(JsonElement payload)
    {
        bool hasScanButton = payload.TryGetProperty("hasScanButton", out var scanEl) && scanEl.GetBoolean();
        bool hasDesktopBridge = payload.TryGetProperty("hasDesktopBridge", out var bridgeEl) && bridgeEl.GetBoolean();
        bool hasSerial = payload.TryGetProperty("hasSerial", out var serialEl) && serialEl.GetBoolean();
        int deviceCards = payload.TryGetProperty("deviceCards", out var cardsEl) ? cardsEl.GetInt32() : 0;

        if (!hasScanButton || !hasDesktopBridge || !hasSerial || deviceCards == 0)
        {
            _smokeErrors.Add($"DOM assertion failed: hasScanButton={hasScanButton}, hasDesktopBridge={hasDesktopBridge}, hasSerial={hasSerial}, deviceCards={deviceCards}");
        }

        Environment.ExitCode = _smokeErrors.Count > 0 ? 1 : 0;
        ForceExit();
    }

    private void UpdateRouteChrome(string uriString)
    {
        if (!Uri.TryCreate(uriString, UriKind.Absolute, out Uri? uri))
        {
            return;
        }

        string path = uri.AbsolutePath.Trim('/');
        bool isHome = string.IsNullOrEmpty(path) || string.Equals(path, "index.html", StringComparison.OrdinalIgnoreCase);
        _isOnHomeHub = isHome;

        HomeButton.Visibility = isHome ? Visibility.Collapsed : Visibility.Visible;
        ContextText.Text = isHome ? "Connection Hub" : path.Replace("MainControl_", "Device · ", StringComparison.OrdinalIgnoreCase);

        if (isHome)
        {
            BatteryPill.Visibility = Visibility.Collapsed;
            BatteryText.Text = "";
            _trayIcon?.UpdateStatus("Disconnected");
            _latestFlyoutState = FlyoutState.Disconnected;
            _flyoutWindow?.UpdateState(FlyoutState.Disconnected);
        }
    }

    internal async Task<IpcResponse> HandleIpcRequestAsync(IpcRequest request)
    {
        var ver = AppThemeService.GetAppVersion();
        switch (request.Command.ToUpperInvariant())
        {
            case IpcCommandProtocol.CmdActivate:
                RestoreFromTray();
                return IpcResponse.Success("Restored main window.", _latestFlyoutState, ver);
            case IpcCommandProtocol.CmdStatus:
                return IpcResponse.Success(null, _latestFlyoutState, ver);
            case IpcCommandProtocol.CmdFlyout:
                _flyoutWindow?.ToggleNearCursor();
                return IpcResponse.Success("Toggled tray flyout.", _latestFlyoutState, ver);
            case IpcCommandProtocol.CmdQuit:
                _ = Dispatcher.BeginInvoke(ForceExit);
                return IpcResponse.Success("Quitting.", version: ver);
            default:
                if (!_latestFlyoutState.IsConnected)
                {
                    return IpcResponse.Fail("No device is currently connected.");
                }
                var cmd = IpcCommandProtocol.ToFlyoutCommand(request, _latestFlyoutState);
                if (cmd is not null)
                {
                    await DispatchFlyoutCommandAsync(cmd);
                }
                return IpcResponse.Success($"Executed {request.Command}.", _latestFlyoutState, ver);
        }
    }

    private async Task CycleAncAsync()
    {
        if (!_latestFlyoutState.IsConnected || !_latestFlyoutState.Anc.Supported)
        {
            return;
        }
        string next = _latestFlyoutState.Anc.Mode?.ToLowerInvariant() switch
        {
            "on" => _latestFlyoutState.Anc.HasTransparency ? "transparency" : "off",
            "transparency" => "off",
            _ => "on"
        };
        await DispatchFlyoutCommandAsync(new { action = "setAncMode", mode = next });
    }

    private void CheckLowBatteryAlerts(FlyoutState state)
    {
        if (!_settings.LowBatteryAlertsEnabled || _smokeTestMode || _mockBtTestMode)
        {
            return;
        }

        foreach (var alert in _lowBatteryMonitor.Evaluate(state, _settings.LowBatteryThreshold))
        {
            string title = LocalizationService.Get("low_battery_title", _settings.Language, alert.DeviceName);
            string body = LocalizationService.Get("low_battery_body", _settings.Language, alert.Component, alert.Percent);
            _trayIcon?.ShowNotification(title, body, System.Windows.Forms.ToolTipIcon.Warning);
            _diagnostics.Record("BAT", alert.Component, $"{alert.DeviceName} dropped to {alert.Percent}%");
        }
    }

    private async Task CheckForUpdatesOnStartupAsync()
    {
        string current = AppThemeService.GetAppVersion();
        var result = await UpdateChecker.CheckForUpdateAsync(current);
        if (result.Success && result.UpdateAvailable && result.LatestVersion is not null)
        {
            string msg = LocalizationService.Get("update_available", _settings.Language, result.LatestVersion);
            _diagnostics.Record("UPD", "github", msg);
            Dispatcher.Invoke(() => _trayIcon?.ShowNotification("Nothing Ear (PC)", msg));
        }
    }

    private async Task DispatchFlyoutCommandAsync(object command)
    {
        if (WebView.CoreWebView2 is null)
        {
            return;
        }
        string json = JsonSerializer.Serialize(command);
        await WebView.CoreWebView2.ExecuteScriptAsync($"window.earDesktop?.executeFlyoutCommand({json});");
    }

    private static bool IsVirtualOriginUri(string uri)
    {
        return Uri.TryCreate(uri, UriKind.Absolute, out var parsed) &&
               string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(parsed.Host, BluetoothProtocolConstants.VirtualHost, StringComparison.OrdinalIgnoreCase);
    }

    private static void OpenExternalUri(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed))
        {
            return;
        }

        if (parsed.Scheme is "https" or "http" or "ms-settings")
        {
            Process.Start(new ProcessStartInfo(parsed.AbsoluteUri) { UseShellExecute = true });
        }
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && _settings.MinimizeToTray && !_smokeTestMode && !_mockBtTestMode)
        {
            ShowInTaskbar = false;
            Hide();
            return;
        }

        if (WindowState == WindowState.Maximized)
        {
            RootBorder.BorderThickness = new Thickness(7);
            MaximizeButton.Content = "\uE923";
            MaximizeButton.ToolTip = "Restore";
        }
        else
        {
            RootBorder.BorderThickness = new Thickness(1);
            MaximizeButton.Content = "\uE922";
            MaximizeButton.ToolTip = "Maximize";
        }
    }

    private void MainWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.F12 && WebView.CoreWebView2 is not null)
        {
            DevToolsButton.Visibility = Visibility.Visible;
            WebView.CoreWebView2.OpenDevToolsWindow();
            e.Handled = true;
        }
    }

    private void HomeButton_Click(object sender, RoutedEventArgs e)
    {
        string? activeAddr = Volatile.Read(ref _activeBluetoothAddress);
        if (!string.IsNullOrWhiteSpace(activeAddr))
        {
            _suppressedAutoConnectAddresses[activeAddr] = 1;
        }
        WebView.CoreWebView2?.Navigate($"{BluetoothProtocolConstants.VirtualOrigin}/index.html");
    }

    private string BuildRememberedDevicesJson()
    {
        List<RememberedBluetoothDevice> snapshot;
        lock (_settingsLock)
        {
            snapshot = _settings.RememberedDevices.ToList();
        }
        var dto = snapshot
            .OrderByDescending(d => d.LastConnectedUtc)
            .Select(d => new
            {
                bluetoothAddress = d.BluetoothAddress,
                deviceName = d.DeviceName,
                sku = d.Sku,
                modelBase = d.ModelBase,
                modelJson = d.ModelJson
            });
        return JsonSerializer.Serialize(dto);
    }

    private void HandleDeviceRecognized(JsonElement root)
    {
        if (_mockBtTestMode || _smokeTestMode)
        {
            return;
        }

        string btAddress = root.TryGetProperty("bluetoothAddress", out var addrEl) ? addrEl.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(btAddress))
        {
            btAddress = Volatile.Read(ref _activeBluetoothAddress) ?? _settings.LastDeviceAddress ?? "";
        }

        string deviceName = root.TryGetProperty("deviceName", out var nameEl) ? nameEl.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            deviceName = _settings.LastDeviceName ?? "";
        }

        string sku = root.TryGetProperty("sku", out var skuEl) ? skuEl.GetString() ?? "" : "";
        string modelBase = root.TryGetProperty("modelBase", out var baseEl) ? baseEl.GetString() ?? "" : "";
        string modelJson = root.TryGetProperty("modelJson", out var mjEl) ? mjEl.GetString() ?? "" : "";

        if (string.IsNullOrWhiteSpace(sku) || string.IsNullOrWhiteSpace(modelJson))
        {
            return;
        }

        lock (_settingsLock)
        {
            _settings.UpsertRememberedDevice(btAddress, deviceName, sku, modelBase, modelJson);
            AppSettingsStore.Save(_environment, _settings);
        }

        if (WebView.CoreWebView2 is not null)
        {
            _ = WebView.CoreWebView2.ExecuteScriptAsync($"window.__earRememberedDevices = {BuildRememberedDevicesJson()};");
        }
    }

    private async Task RunAutoConnectMonitorAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                List<RememberedBluetoothDevice> snapshot;
                bool autoConnectEnabled;
                lock (_settingsLock)
                {
                    autoConnectEnabled = _settings.AutoConnectRemembered;
                    snapshot = _settings.RememberedDevices
                        .Where(d => !string.IsNullOrWhiteSpace(d.BluetoothAddress) && !string.IsNullOrWhiteSpace(d.Sku))
                        .OrderByDescending(d => d.LastConnectedUtc)
                        .ToList();
                }

                if (!autoConnectEnabled ||
                    snapshot.Count == 0 ||
                    !_isOnHomeHub ||
                    _serialBridge is null ||
                    _serialBridge.HasOpenPorts ||
                    _forceExit)
                {
                    continue;
                }

                foreach (RememberedBluetoothDevice remembered in snapshot)
                {
                    ct.ThrowIfCancellationRequested();

                    BluetoothDeviceChoice? connectedChoice = null;
                    try
                    {
                        connectedChoice = await _serialBridge.FindConnectedDeviceChoiceAsync(remembered.BluetoothAddress, ct);
                    }
                    catch
                    {
                        continue;
                    }

                    if (connectedChoice is null)
                    {
                        _suppressedAutoConnectAddresses.TryRemove(remembered.BluetoothAddress, out _);
                        _autoConnectAttempts.TryRemove(remembered.BluetoothAddress, out _);
                        _wasConnectedByMonitor[remembered.BluetoothAddress] = false;
                        continue;
                    }

                    bool wasConnected = _wasConnectedByMonitor.TryGetValue(remembered.BluetoothAddress, out bool prev) && prev;
                    _wasConnectedByMonitor[remembered.BluetoothAddress] = true;

                    if (_suppressedAutoConnectAddresses.ContainsKey(remembered.BluetoothAddress))
                    {
                        continue;
                    }

                    int priorAttempts = _autoConnectAttempts.TryGetValue(remembered.BluetoothAddress, out int att) ? att : 0;
                    double cooldownSec = Math.Min(300, 20 * Math.Pow(2, Math.Min(priorAttempts, 4)));
                    if (_autoConnectCooldowns.TryGetValue(remembered.BluetoothAddress, out DateTime lastAttempt) &&
                        (DateTime.UtcNow - lastAttempt).TotalSeconds < cooldownSec)
                    {
                        continue;
                    }

                    // On fresh Bluetooth wake/connect transition, let earbuds finish SPP/A2DP settle first
                    if (!wasConnected)
                    {
                        await Task.Delay(1200, ct);
                    }

                    if (!_isOnHomeHub || _serialBridge.HasOpenPorts || _forceExit)
                    {
                        break;
                    }

                    _autoConnectCooldowns[remembered.BluetoothAddress] = DateTime.UtcNow;
                    _autoConnectAttempts[remembered.BluetoothAddress] = priorAttempts + 1;

                    await Dispatcher.InvokeAsync(async () =>
                    {
                        if (!_isOnHomeHub || _serialBridge is null || _serialBridge.HasOpenPorts || WebView.CoreWebView2 is null)
                        {
                            return;
                        }

                        _serialBridge.AuthorizeDeviceChoice(connectedChoice);
                        string payloadJson = JsonSerializer.Serialize(new
                        {
                            bluetoothAddress = connectedChoice.BluetoothAddress,
                            deviceName = string.IsNullOrWhiteSpace(connectedChoice.DeviceName) ? remembered.DeviceName : connectedChoice.DeviceName,
                            sku = remembered.Sku,
                            modelJson = remembered.ModelJson
                        });
                        await WebView.CoreWebView2.ExecuteScriptAsync($"window.earDesktopAutoConnect?.({payloadJson});");
                    });

                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
    }

    private void BluetoothSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        OpenExternalUri("ms-settings:bluetooth");
    }

    private void ReloadButton_Click(object sender, RoutedEventArgs e)
    {
        WebView.CoreWebView2?.Reload();
    }

    private void ThemeToggleButton_Click(object sender, RoutedEventArgs e) => ToggleThemeAndPersist();

    private void ToggleThemeAndPersist()
    {
        bool nextLight = !_settings.IsLightTheme;
        _settings.Theme = nextLight ? "light" : "dark";
        AppSettingsStore.Save(_environment, _settings);
        ApplyTheme(nextLight, animate: true);
    }

    private void ApplyTheme(bool isLight, bool animate)
    {
        AppThemeService.ApplyApplicationBrushes(isLight, animate);
        AppThemeService.CrossFadeIconPair(TitleBarDarkLogo, TitleBarLightLogo, isLight, animate);
        NativeWindowChrome.ApplyThemeFrame(this, isLight);

        if (AppThemeService.LoadEmbeddedPngBitmap(isLight ? "light_mode.png" : "dark_mode.png") is { } windowIcon)
        {
            Icon = windowIcon;
        }

        ThemeToggleIcon.Text = isLight ? "\uE708" : "\uE706";
        ThemeToggleButton.ToolTip = isLight ? "Switch to Dark Mode" : "Switch to Light Mode";

        WebView.DefaultBackgroundColor = isLight
            ? System.Drawing.Color.FromArgb(0xF4, 0xF4, 0xF6)
            : System.Drawing.Color.FromArgb(0x11, 0x11, 0x12);

        _trayIcon?.SetTheme(isLight);
        _flyoutWindow?.ApplyTheme(isLight, animate);

        string themeName = isLight ? "light" : "dark";
        if (WebView.CoreWebView2 is not null)
        {
            _ = WebView.CoreWebView2.ExecuteScriptAsync($"window.earDesktop?.applyTheme('{themeName}');");
        }
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => OpenSettingsDialog();

    private void OpenSettingsDialog()
    {
        var dialog = new SettingsDialog(_environment, _settings, _diagnostics, isLight => ApplyTheme(isLight, animate: true))
        {
            Owner = this
        };
        if (dialog.ShowDialog() == true)
        {
            ApplyTheme(_settings.IsLightTheme, animate: true);
            _hotkeys?.SetEnabled(_settings.GlobalHotkeysEnabled);
        }

        if (WebView.CoreWebView2 is not null)
        {
            _ = WebView.CoreWebView2.ExecuteScriptAsync($"window.__earRememberedDevices = {BuildRememberedDevicesJson()};");
        }
    }

    private void DevToolsButton_Click(object sender, RoutedEventArgs e)
    {
        WebView.CoreWebView2?.OpenDevToolsWindow();
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void MaximizeButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        if (System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift))
        {
            ForceExit();
            return;
        }
        Close();
    }

    private sealed class WebView2Messenger : IWebBridgeMessenger
    {
        private readonly CoreWebView2 _core;
        private readonly System.Windows.Threading.Dispatcher _dispatcher;

        public WebView2Messenger(CoreWebView2 core)
        {
            _core = core;
            _dispatcher = System.Windows.Application.Current.Dispatcher;
        }

        public void PostJson(string json)
        {
            if (_dispatcher.CheckAccess())
            {
                _core.PostWebMessageAsJson(json);
            }
            else
            {
                _dispatcher.BeginInvoke(() => _core.PostWebMessageAsJson(json));
            }
        }
    }

    private sealed class AutoSelectFirstDevicePicker : IDevicePicker
    {
        public Task<BluetoothDeviceChoice?> PickDeviceAsync(
            IReadOnlyList<BluetoothDeviceChoice> availableDevices,
            Func<Task<IReadOnlyList<BluetoothDeviceChoice>>> refreshAsync,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(availableDevices.FirstOrDefault());
        }
    }
}
