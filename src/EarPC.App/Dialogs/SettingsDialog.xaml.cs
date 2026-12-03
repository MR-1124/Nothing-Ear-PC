using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using EarPC.App.Interop;
using EarPC.App.Services;
using EarPC.Bluetooth;

namespace EarPC.App.Dialogs;

public partial class SettingsDialog : Window
{
    private readonly AppEnvironment _environment;
    private readonly AppSettings _settings;
    private readonly ProtocolDiagnosticsLog _diagnostics;
    private readonly Action<bool>? _onThemeChanged;
    private readonly bool _initialIsLight;
    private bool _initializing;

    public SettingsDialog(
        AppEnvironment environment,
        AppSettings settings,
        ProtocolDiagnosticsLog diagnostics,
        Action<bool>? onThemeChanged = null)
    {
        _environment = environment;
        _settings = settings;
        _diagnostics = diagnostics;
        _onThemeChanged = onThemeChanged;
        _initialIsLight = settings.IsLightTheme;

        _initializing = true;
        InitializeComponent();

        SourceInitialized += (_, _) => NativeWindowChrome.ApplyThemeFrame(this, _settings.IsLightTheme);
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is FrameworkElement)
            {
                try { DragMove(); } catch { }
            }
        };

        StartWithWindowsCheck.IsChecked = _settings.StartWithWindows;
        AutoConnectCheck.IsChecked = _settings.AutoConnectRemembered;
        CloseToTrayCheck.IsChecked = _settings.CloseToTray;
        MinimizeToTrayCheck.IsChecked = _settings.MinimizeToTray;
        DarkModeRadio.IsChecked = !_settings.IsLightTheme;
        LightModeRadio.IsChecked = _settings.IsLightTheme;
        _initializing = false;

        string appVersion = AppThemeService.GetAppVersion();
        SettingsVersionText.Text = $"v{appVersion}";
        FooterVersionText.Text = $" · v{appVersion}";
        string modeLabel = _environment.IsPortable ? "Portable" : "Installed";
        StorageSummaryText.Text = $"{modeLabel} · v{appVersion} · {_environment.DataDirectory}";
        RefreshRememberedDeviceText();
        RefreshDiagnosticsText();
    }

    private void ThemeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }
        bool isLight = LightModeRadio.IsChecked == true;
        NativeWindowChrome.ApplyThemeFrame(this, isLight);
        _onThemeChanged?.Invoke(isLight);
    }

    private void RefreshRememberedDeviceText()
    {
        int count = _settings.RememberedDevices.Count;
        if (string.IsNullOrWhiteSpace(_settings.LastDeviceAddress) && count == 0)
        {
            RememberedDeviceText.Text = "Remembered devices: None";
            ForgetDeviceButton.IsEnabled = false;
        }
        else if (!string.IsNullOrWhiteSpace(_settings.LastDeviceAddress))
        {
            string extra = count > 1 ? $" (+{count - 1} more)" : "";
            RememberedDeviceText.Text = $"Last device: {_settings.LastDeviceName} ({_settings.LastDeviceAddress}){extra}";
            ForgetDeviceButton.IsEnabled = true;
        }
        else
        {
            RememberedDeviceText.Text = $"Remembered devices: {count}";
            ForgetDeviceButton.IsEnabled = true;
        }
    }

    private void RefreshDiagnosticsText()
    {
        string text = _diagnostics.FormatAsText();
        DiagnosticsTextBox.Text = string.IsNullOrEmpty(text)
            ? "(No Bluetooth packet activity recorded yet)"
            : text;
        DiagnosticsTextBox.ScrollToEnd();
    }

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        _environment.EnsureDirectoriesExist();
        Process.Start(new ProcessStartInfo(_environment.DataDirectory) { UseShellExecute = true });
    }

    private void ForgetDevice_Click(object sender, RoutedEventArgs e)
    {
        _settings.ClearRememberedDevices();
        AppSettingsStore.Save(_environment, _settings);
        RefreshRememberedDeviceText();
    }

    private void RefreshLog_Click(object sender, RoutedEventArgs e) => RefreshDiagnosticsText();

    private void CopyLog_Click(object sender, RoutedEventArgs e)
    {
        System.Windows.Clipboard.SetText(DiagnosticsTextBox.Text);
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e)
    {
        _diagnostics.Clear();
        RefreshDiagnosticsText();
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        _settings.StartWithWindows = StartWithWindowsCheck.IsChecked == true;
        _settings.AutoConnectRemembered = AutoConnectCheck.IsChecked == true;
        _settings.CloseToTray = CloseToTrayCheck.IsChecked == true;
        _settings.MinimizeToTray = MinimizeToTrayCheck.IsChecked == true;
        _settings.Theme = LightModeRadio.IsChecked == true ? "light" : "dark";
        AppSettingsStore.Save(_environment, _settings);
        WindowsStartupService.Sync(_settings.StartWithWindows, Environment.ProcessPath, _environment.IsPortable);
        DialogResult = true;
        Close();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        if (LightModeRadio.IsChecked == true != _initialIsLight)
        {
            _onThemeChanged?.Invoke(_initialIsLight);
        }
        DialogResult = false;
        Close();
    }
}
