using System.ComponentModel;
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
    private readonly VirtualAssetRouter _assetRouter;

    private TrayIconService? _trayIcon;
    private SerialBridgeHost? _serialBridge;
    private MockNothingBluetoothTransport? _mockTransport;
    private bool _forceExit;
    private bool _smokeNavCompleted;
    private bool _mockBtConnectTriggered;
    private bool _mockBtPhaseVerified;
    private bool _mockBtDisconnectTested;
    private readonly List<string> _smokeErrors = [];

    public MainWindow(
        AppEnvironment environment,
        bool debugMode,
        bool smokeTestMode,
        bool mockBtTestMode = false)
    {
        _environment = environment;
        _settings = AppSettingsStore.Load(environment);
        _debugMode = debugMode;
        _smokeTestMode = smokeTestMode;
        _mockBtTestMode = mockBtTestMode;
        _assetRouter = new VirtualAssetRouter();

        InitializeComponent();

        ModeBadgeText.Text = environment.IsPortable ? "PORTABLE" : "DESKTOP";
        DevToolsButton.Visibility = debugMode ? Visibility.Visible : Visibility.Collapsed;

        if (!smokeTestMode && !mockBtTestMode)
        {
            _trayIcon = new TrayIconService();
            _trayIcon.ShowRequested += () => Dispatcher.Invoke(RestoreFromTray);
            _trayIcon.BluetoothSettingsRequested += () => OpenExternalUri("ms-settings:bluetooth");
            _trayIcon.ExitRequested += () => Dispatcher.Invoke(ForceExit);
        }

        SourceInitialized += (_, _) => NativeWindowChrome.ApplyModernDarkFrame(this);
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
        try
        {
            await InitializeWebViewAsync();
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
            _settings.LastDeviceName = choice.DeviceName;
            _settings.LastDeviceAddress = choice.BluetoothAddress;
            AppSettingsStore.Save(_environment, _settings);
        };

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
                        if ((fw === '1.0.1.54' && batL.includes('85') && batR.includes('90')) || Date.now() > deadline) {
                            clearInterval(timer);
                            // Exercise interactive EQ and ANC UI actions
                            if (typeof EQButtonPress === 'function') EQButtonPress(3);
                            if (typeof setANC === 'function') setANC(0);
                            setTimeout(() => {
                                window.chrome.webview.postMessage({
                                    type: 'mockBtVerified',
                                    firmware: fw,
                                    batteryLeft: batL,
                                    batteryRight: batR,
                                    prodName: prod
                                });
                            }, 350);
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

        bool hasEqSet = _mockTransport?.ReceivedSppCommands.Any(c => c.Command == 0xF010 && c.Payload.Length > 0 && c.Payload[0] == 3) == true;
        bool hasAncSet = _mockTransport?.ReceivedSppCommands.Any(c => c.Command == 0xF00F) == true;
        bool hasBatteryPill = BatteryPill.Visibility == Visibility.Visible && BatteryText.Text.Contains("85", StringComparison.Ordinal);

        if (fw != "1.0.1.54" || !batL.Contains("85", StringComparison.Ordinal) || !batR.Contains("90", StringComparison.Ordinal) ||
            !hasEqSet || !hasAncSet || !hasBatteryPill)
        {
            _smokeErrors.Add($"MockBT checks failed: fw={fw}, batL={batL}, batR={batR}, hasEqSet={hasEqSet}, hasAncSet={hasAncSet}, hasBatteryPill={hasBatteryPill}");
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

        HomeButton.Visibility = isHome ? Visibility.Collapsed : Visibility.Visible;
        ContextText.Text = isHome ? "Connection Hub" : path.Replace("MainControl_", "Device · ", StringComparison.OrdinalIgnoreCase);

        if (isHome)
        {
            BatteryPill.Visibility = Visibility.Collapsed;
            BatteryText.Text = "";
            _trayIcon?.UpdateStatus("Disconnected");
        }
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
        WebView.CoreWebView2?.Navigate($"{BluetoothProtocolConstants.VirtualOrigin}/index.html");
    }

    private void BluetoothSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        OpenExternalUri("ms-settings:bluetooth");
    }

    private void ReloadButton_Click(object sender, RoutedEventArgs e)
    {
        WebView.CoreWebView2?.Reload();
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsDialog(_environment, _settings, _diagnostics)
        {
            Owner = this
        };
        dialog.ShowDialog();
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
