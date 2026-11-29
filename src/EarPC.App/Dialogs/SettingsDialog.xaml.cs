using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using EarPC.App.Interop;
using EarPC.Bluetooth;

namespace EarPC.App.Dialogs;

public partial class SettingsDialog : Window
{
    private readonly AppEnvironment _environment;
    private readonly AppSettings _settings;
    private readonly ProtocolDiagnosticsLog _diagnostics;

    public SettingsDialog(
        AppEnvironment environment,
        AppSettings settings,
        ProtocolDiagnosticsLog diagnostics)
    {
        _environment = environment;
        _settings = settings;
        _diagnostics = diagnostics;

        InitializeComponent();

        SourceInitialized += (_, _) => NativeWindowChrome.ApplyModernDarkFrame(this);
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is FrameworkElement)
            {
                try { DragMove(); } catch { }
            }
        };

        CloseToTrayCheck.IsChecked = _settings.CloseToTray;
        MinimizeToTrayCheck.IsChecked = _settings.MinimizeToTray;

        string modeLabel = _environment.IsPortable ? "Portable" : "Installed";
        StorageSummaryText.Text = $"{modeLabel} · {_environment.DataDirectory}";
        RefreshRememberedDeviceText();
        RefreshDiagnosticsText();
    }

    private void RefreshRememberedDeviceText()
    {
        if (string.IsNullOrWhiteSpace(_settings.LastDeviceAddress))
        {
            RememberedDeviceText.Text = "Last device: None";
            ForgetDeviceButton.IsEnabled = false;
        }
        else
        {
            RememberedDeviceText.Text = $"Last device: {_settings.LastDeviceName} ({_settings.LastDeviceAddress})";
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
        _settings.LastDeviceName = null;
        _settings.LastDeviceAddress = null;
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
        _settings.CloseToTray = CloseToTrayCheck.IsChecked == true;
        _settings.MinimizeToTray = MinimizeToTrayCheck.IsChecked == true;
        AppSettingsStore.Save(_environment, _settings);
        DialogResult = true;
        Close();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
