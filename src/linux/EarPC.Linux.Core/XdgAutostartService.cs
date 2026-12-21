using System.Text;

namespace EarPC.Linux.Core;

/// <summary>
/// Manages freedesktop XDG Autostart entry (<c>~/.config/autostart/nothing-ear-pc.desktop</c>)
/// so the companion starts silently in the system tray at login on GNOME, KDE, XFCE, Sway, etc.
/// </summary>
public static class XdgAutostartService
{
    public const string DesktopFileName = "nothing-ear-pc.desktop";

    public static string GetAutostartFilePath(string? configHomeOverride = null)
    {
        var configHome = !string.IsNullOrWhiteSpace(configHomeOverride)
            ? configHomeOverride
            : Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");

        if (string.IsNullOrWhiteSpace(configHome))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            configHome = Path.Combine(home, ".config");
        }

        return Path.Combine(configHome, "autostart", DesktopFileName);
    }

    public static bool IsEnabled(string? configHomeOverride = null) =>
        File.Exists(GetAutostartFilePath(configHomeOverride));

    public static void SetEnabled(
        bool enabled,
        string? executablePath = null,
        bool isPortable = false,
        string? configHomeOverride = null)
    {
        var path = GetAutostartFilePath(configHomeOverride);
        if (!enabled)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            return;
        }

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var exe = string.IsNullOrWhiteSpace(executablePath)
            ? (Environment.ProcessPath ?? AppContext.BaseDirectory)
            : executablePath;

        var content = BuildDesktopEntryContent(exe, isPortable);
        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public static string BuildDesktopEntryContent(string executablePath, bool isPortable)
    {
        var escapedExe = EscapeDesktopExecArg(executablePath);
        var args = isPortable ? "--startup --portable" : "--startup";

        return $"""
            [Desktop Entry]
            Type=Application
            Version=1.0
            Name=Nothing Ear (PC)
            Comment=Desktop companion for Nothing & CMF audio devices
            Exec={escapedExe} {args}
            Icon=nothing-ear-pc
            Terminal=false
            Categories=AudioVideo;Audio;Utility;
            StartupNotify=false
            X-GNOME-Autostart-enabled=true
            """.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
    }

    internal static string EscapeDesktopExecArg(string arg)
    {
        // Per freedesktop Desktop Entry Specification, wrap arguments containing spaces or special chars
        // in double quotes and escape backslash, double quote, dollar, and backtick.
        var sb = new StringBuilder(arg.Length + 4);
        sb.Append('"');
        foreach (var ch in arg)
        {
            if (ch == '%')
            {
                sb.Append("%%");
                continue;
            }
            if (ch is '\\' or '"' or '$' or '`')
            {
                sb.Append('\\');
            }

            sb.Append(ch);
        }

        sb.Append('"');
        return sb.ToString();
    }
}
