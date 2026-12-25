using System.IO;
using System.Text.Json;

namespace WorkshopSweeper.App.Services;

public sealed class AppSettings
{
    public string? CustomSteamRoot { get; set; }
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public SettingsStore(string? dataDirectoryOverride)
    {
        if (!string.IsNullOrWhiteSpace(dataDirectoryOverride))
        {
            DataDirectory = Path.GetFullPath(dataDirectoryOverride);
        }
        else
        {
            // Portable preference: keep settings and logs in the app folder unless a previous
            // settings.json sits directly beside the exe (legacy portable mode). Fall back to
            // %LOCALAPPDATA% and finally TEMP when the app folder is read-only.
            var exeDirectory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            var portableSettings = Path.Combine(exeDirectory, "settings.json");
            if (File.Exists(portableSettings))
            {
                DataDirectory = exeDirectory;
            }
            else
            {
                var candidates = new List<string> { Path.Combine(exeDirectory, "data") };
                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrWhiteSpace(localAppData))
                    candidates.Add(Path.Combine(localAppData, "WorkshopSweeper"));
                candidates.Add(Path.Combine(Path.GetTempPath(), "WorkshopSweeper"));
                DataDirectory = SelectWritableDirectory(candidates);
            }
        }
        SettingsPath = Path.Combine(DataDirectory, "settings.json");
        LogPath = Path.Combine(DataDirectory, "logs", "app.log");

        try
        {
            Directory.CreateDirectory(DataDirectory);
        }
        catch
        {
            // Settings persistence is optional; the app can still scan.
        }
    }

    public string DataDirectory { get; }
    public string SettingsPath { get; }
    public string LogPath { get; }

    private static string SelectWritableDirectory(List<string> candidates)
    {
        foreach (var candidate in candidates)
        {
            try
            {
                var logs = Path.Combine(candidate, "logs");
                Directory.CreateDirectory(logs);
                var probe = Path.Combine(logs, ".write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return candidate;
            }
            catch
            {
                // Try the next candidate.
            }
        }

        return candidates.Count > 0 ? candidates[0] : AppContext.BaseDirectory;
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new AppSettings();
            var json = File.ReadAllText(SettingsPath);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch (Exception ex)
        {
            Log("Failed to load settings: " + ex.Message);
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch (Exception ex)
        {
            Log("Failed to save settings: " + ex.Message);
        }
    }

    public void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never break the UI.
        }
    }
}
