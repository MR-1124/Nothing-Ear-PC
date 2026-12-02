using Microsoft.Win32;

namespace EarPC.Bluetooth;

/// <summary>
/// Manages per-user Windows auto-start registration under HKCU\...\Run without requiring admin privileges.
/// </summary>
public static class WindowsStartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "NothingEarPC";

    public static string BuildStartupCommandLine(string executablePath, bool isPortable)
    {
        string exe = executablePath.Trim().Trim('"');
        return isPortable
            ? $"\"{exe}\" --portable --startup"
            : $"\"{exe}\" --startup";
    }

    public static bool IsEnabled(string runKeyPath = RunKeyPath, string valueName = ValueName)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(runKeyPath, writable: false);
            return key?.GetValue(valueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public static bool Sync(
        bool enabled,
        string? executablePath,
        bool isPortable,
        string runKeyPath = RunKeyPath,
        string valueName = ValueName)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.CreateSubKey(runKeyPath, writable: true);
            if (key is null)
            {
                return false;
            }

            if (enabled)
            {
                if (string.IsNullOrWhiteSpace(executablePath))
                {
                    return false;
                }

                string command = BuildStartupCommandLine(executablePath, isPortable);
                string? current = key.GetValue(valueName) as string;
                if (!string.Equals(current, command, StringComparison.OrdinalIgnoreCase))
                {
                    key.SetValue(valueName, command, RegistryValueKind.String);
                }
            }
            else
            {
                if (key.GetValue(valueName) is not null)
                {
                    key.DeleteValue(valueName, throwOnMissingValue: false);
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }
}
