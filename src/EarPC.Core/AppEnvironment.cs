namespace EarPC.Bluetooth;

/// <summary>
/// Resolves runtime storage paths for Portable vs Installed distributions.
/// </summary>
public sealed class AppEnvironment
{
    public const string AppFolderName = "NothingEarPC";
    public const string PortableMarkerFileName = "portable.mode";

    public bool IsPortable { get; }
    public string BaseDirectory { get; }
    public string DataDirectory { get; }
    public string WebView2UserDataDirectory { get; }
    public string LogsDirectory { get; }

    public AppEnvironment(bool isPortable, string baseDirectory, string dataDirectory)
    {
        IsPortable = isPortable;
        BaseDirectory = baseDirectory;
        DataDirectory = dataDirectory;
        WebView2UserDataDirectory = Path.Combine(dataDirectory, "WebView2");
        LogsDirectory = Path.Combine(dataDirectory, "Logs");
    }

    /// <summary>
    /// Detects portable mode (via CLI flag or marker file beside executable) and computes paths.
    /// </summary>
    public static AppEnvironment Resolve(
        string[]? args = null,
        string? baseDirectoryOverride = null,
        string? localAppDataOverride = null,
        bool defaultPortable = false)
    {
        string baseDir = Path.GetFullPath(baseDirectoryOverride ?? AppContext.BaseDirectory);
        bool cliPortable = args?.Any(a => string.Equals(a, "--portable", StringComparison.OrdinalIgnoreCase)) ?? false;
        bool markerPortable = File.Exists(Path.Combine(baseDir, PortableMarkerFileName));
        bool isPortable = defaultPortable || cliPortable || markerPortable;

        string dataDir = isPortable
            ? Path.Combine(baseDir, "data")
            : Path.Combine(
                localAppDataOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                AppFolderName);

        return new AppEnvironment(isPortable, baseDir, dataDir);
    }

    public void EnsureDirectoriesExist()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(WebView2UserDataDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}
