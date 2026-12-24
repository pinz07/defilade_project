using System.IO;
using System.Text.Json;
using DefiladeReconAssistant.Models;

namespace DefiladeReconAssistant.Services;

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public string ConfigFilePath { get; }

    public ConfigService(string? customPath = null)
    {
        ConfigFilePath = customPath ?? ResolveWritableConfigPath();
    }

    private static string ResolveWritableConfigPath()
    {
        string localPath = Path.Combine(AppContext.BaseDirectory, "config.json");
        try
        {
            string? dir = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrEmpty(dir))
            {
                string probe = Path.Combine(dir, ".write_test.tmp");
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);
                return localPath;
            }
        }
        catch
        {
            // Fallback to LocalAppData if program directory is read-only
        }

        string appDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DefiladeReconAssistant");
        Directory.CreateDirectory(appDataDir);
        return Path.Combine(appDataDir, "config.json");
    }

    public AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigFilePath))
            {
                string json = File.ReadAllText(ConfigFilePath);
                var loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (loaded is not null)
                {
                    Normalize(loaded);
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults if config is corrupted
        }

        var defaults = new AppConfig();
        Save(defaults);
        return defaults;
    }

    public void Save(AppConfig config)
    {
        Normalize(config);
        string? dir = Path.GetDirectoryName(ConfigFilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(ConfigFilePath, json);
    }

    private static void Normalize(AppConfig config)
    {
        config.BaseRx = Math.Clamp(config.BaseRx, 10, 2000);
        config.BaseRy = Math.Clamp(config.BaseRy, 10, 2000);
        config.HoldBeforeDeleteMs = Math.Clamp(config.HoldBeforeDeleteMs, 20, 5000);
        config.ActionDelayMs = Math.Clamp(config.ActionDelayMs, 5, 2000);
        config.AfterDeleteDelayMs = Math.Clamp(config.AfterDeleteDelayMs, 5, 2000);
        config.KeyPressHoldMs = Math.Clamp(config.KeyPressHoldMs, 5, 500);
        config.OverlapPercent = Math.Clamp(config.OverlapPercent, -25, 45);
        config.WindowOpacityPercent = Math.Clamp(config.WindowOpacityPercent, 35, 100);
        if (config.SelectHotkeyVk <= 0) config.SelectHotkeyVk = 0x76;
        if (config.StopHotkeyVk <= 0) config.StopHotkeyVk = 0x77;
    }
}
