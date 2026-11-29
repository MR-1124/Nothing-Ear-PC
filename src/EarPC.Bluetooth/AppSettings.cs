using System.Text.Json;

namespace EarPC.Bluetooth;

public sealed class AppSettings
{
    public bool CloseToTray { get; set; } = true;
    public bool MinimizeToTray { get; set; } = false;
    public bool AutoReconnectPrompt { get; set; } = true;
    public string? LastDeviceName { get; set; }
    public string? LastDeviceAddress { get; set; }
}

public static class AppSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static string GetSettingsPath(AppEnvironment env) =>
        Path.Combine(env.DataDirectory, "settings.json");

    public static AppSettings Load(AppEnvironment env)
    {
        string path = GetSettingsPath(env);
        if (!File.Exists(path))
        {
            return new AppSettings();
        }

        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public static void Save(AppEnvironment env, AppSettings settings)
    {
        env.EnsureDirectoriesExist();
        string path = GetSettingsPath(env);
        string json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(path, json);
    }
}
