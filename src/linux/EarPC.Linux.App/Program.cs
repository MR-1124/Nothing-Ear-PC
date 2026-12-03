using EarPC.Bluetooth;
using EarPC.Linux.Core;

namespace EarPC.Linux.App;

public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Any(a => a.Equals("--version", StringComparison.OrdinalIgnoreCase) || a.Equals("-v", StringComparison.OrdinalIgnoreCase)))
        {
            var version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.1.3";
            Console.WriteLine($"Nothing Ear (PC) {version}");
            return 0;
        }

        var debugMode = args.Any(a => a.Equals("--debug", StringComparison.OrdinalIgnoreCase));
        var smokeTestMode = args.Any(a => a.Equals("--smoke-test", StringComparison.OrdinalIgnoreCase));
        var mockBtTestMode = args.Any(a => a.Equals("--mock-bt-test", StringComparison.OrdinalIgnoreCase));
        var mockMode = args.Any(a => a.Equals("--mock", StringComparison.OrdinalIgnoreCase));
        var dbusSelfTest = args.Any(a => a.Equals("--dbus-rfcomm-test", StringComparison.OrdinalIgnoreCase));
        var sniSelfTest = args.Any(a => a.Equals("--dbus-sni-test", StringComparison.OrdinalIgnoreCase));
        var startInTray = args.Any(a => a.Equals("--startup", StringComparison.OrdinalIgnoreCase));

#if PORTABLE_BUILD
        const bool defaultPortable = true;
#else
        const bool defaultPortable = false;
#endif

        var appEnv = AppEnvironment.Resolve(
            args,
            localAppDataOverride: LinuxDesktopBridgeHelpers.ResolveLocalDataRoot(),
            defaultPortable: defaultPortable);

        if (!OperatingSystem.IsLinux())
        {
            Console.Error.WriteLine("[EarPC Linux] This host binary requires Linux (GTK3 + WebKitGTK).");
            return 1;
        }

        ConfigureWebKitEnvironmentForLinux();

        if (dbusSelfTest)
        {
            return DbusRfcommSelfTest.RunAsync().GetAwaiter().GetResult();
        }

        if (sniSelfTest)
        {
            return DbusRfcommSelfTest.RunSniSelfTestAsync().GetAwaiter().GetResult();
        }

        LinuxSingleInstanceManager? singleInstance = null;
        var automatedTest = smokeTestMode || mockBtTestMode;
        if (!automatedTest)
        {
            try
            {
                singleInstance = LinuxSingleInstanceManager.Acquire(replaceStaleInstance: true);
                if (!singleInstance.IsPrimary)
                {
                    singleInstance.TryNotifyPrimaryAsync().GetAwaiter().GetResult();
                    singleInstance.Dispose();
                    return 0;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[EarPC Linux] Single-instance warning: {ex.Message}");
            }
        }

        try
        {
            var window = new LinuxMainWindow(
                appEnv,
                debugMode,
                smokeTestMode,
                mockBtTestMode,
                mockMode,
                startInTray);

            if (singleInstance is not null)
            {
                singleInstance.ActivationRequested += window.RequestRestoreFromTray;
            }

            return window.Run();
        }
        catch (DllNotFoundException ex)
        {
            Console.Error.WriteLine($"[EarPC Linux] Missing native runtime dependency: {ex.Message}");
            return 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[EarPC Linux] Unhandled startup error: {ex}");
            return 1;
        }
        finally
        {
            singleInstance?.Dispose();
        }
    }

    internal static bool ShouldUseSoftwareWebKitCompositing()
    {
        if (string.Equals(Environment.GetEnvironmentVariable("WEBKIT_DISABLE_COMPOSITING_MODE"), "1", StringComparison.Ordinal))
        {
            return true;
        }

        var hasRenderNode = Directory.Exists("/dev/dri") &&
                            Directory.EnumerateFileSystemEntries("/dev/dri", "renderD*").Any();
        var isHypervisor = false;
        try
        {
            const string vendorPath = "/sys/class/dmi/id/sys_vendor";
            if (File.Exists(vendorPath))
            {
                var vendor = File.ReadAllText(vendorPath);
                isHypervisor = vendor.Contains("VMware", StringComparison.OrdinalIgnoreCase) ||
                               vendor.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase) ||
                               vendor.Contains("QEMU", StringComparison.OrdinalIgnoreCase) ||
                               vendor.Contains("KVM", StringComparison.OrdinalIgnoreCase) ||
                               vendor.Contains("Microsoft", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch
        {
            // Ignore unreadable sysfs entries on restricted containers.
        }

        return !hasRenderNode || isHypervisor;
    }

    private static void ConfigureWebKitEnvironmentForLinux()
    {
        if (!ShouldUseSoftwareWebKitCompositing())
        {
            return;
        }

        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBKIT_DISABLE_DMABUF_RENDERER")))
        {
            Environment.SetEnvironmentVariable("WEBKIT_DISABLE_DMABUF_RENDERER", "1");
        }

        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBKIT_DISABLE_COMPOSITING_MODE")))
        {
            Environment.SetEnvironmentVariable("WEBKIT_DISABLE_COMPOSITING_MODE", "1");
        }
    }
}
