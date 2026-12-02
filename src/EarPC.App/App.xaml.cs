using System.Windows;
using EarPC.Bluetooth;

namespace EarPC.App;

public partial class App : System.Windows.Application
{
    private SingleInstanceManager? _singleInstance;

    public AppEnvironment EnvironmentConfig { get; private set; } = null!;
    public bool DebugMode { get; private set; }
    public bool SmokeTestMode { get; private set; }
    public bool MockBluetoothTestMode { get; private set; }
    public bool StartMinimizedToTray { get; private set; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

#if PORTABLE_BUILD
        const bool defaultPortable = true;
#else
        const bool defaultPortable = false;
#endif
        EnvironmentConfig = AppEnvironment.Resolve(e.Args, defaultPortable: defaultPortable);
        EnvironmentConfig.EnsureDirectoriesExist();

        DebugMode = e.Args.Any(a => string.Equals(a, "--debug", StringComparison.OrdinalIgnoreCase));
        SmokeTestMode = e.Args.Any(a => string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase));
        MockBluetoothTestMode = e.Args.Any(a => string.Equals(a, "--mock-bt-test", StringComparison.OrdinalIgnoreCase));
        StartMinimizedToTray = e.Args.Any(a => string.Equals(a, "--startup", StringComparison.OrdinalIgnoreCase));

        bool automatedTest = SmokeTestMode || MockBluetoothTestMode;
        if (!automatedTest)
        {
            _singleInstance = SingleInstanceManager.Acquire();
            if (!_singleInstance.IsPrimary)
            {
                await _singleInstance.TryNotifyPrimaryAsync();
                _singleInstance.Dispose();
                Shutdown(0);
                return;
            }
        }

        var window = new MainWindow(EnvironmentConfig, DebugMode, SmokeTestMode, MockBluetoothTestMode, StartMinimizedToTray);
        MainWindow = window;

        if (StartMinimizedToTray && !automatedTest)
        {
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.WindowState = WindowState.Minimized;
            window.Show();
            window.Hide();
        }
        else
        {
            window.Show();
        }

        _singleInstance?.StartListening(() =>
        {
            Dispatcher.Invoke(() => window.RestoreFromTray());
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
