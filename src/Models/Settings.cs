using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace WslDashboard.Models;

public sealed class Settings
{
    /// <summary>"RU" or "EN"; when not set, follows the Windows language.</summary>
    public string? Language { get; set; }
    public string? Distro { get; set; }
    /// <summary>Paths relative to the WSL user's home directory (or absolute).</summary>
    public string StartScript { get; set; } = "bin/start-server.sh";
    public string StopScript { get; set; } = "bin/stop-server.sh";
    public int RefreshSeconds { get; set; } = 5;
    public bool AutoRefresh { get; set; } = true;
    /// <summary>Start the distro on app start if it is stopped.</summary>
    public bool AutoStartWsl { get; set; } = true;
    /// <summary>Closing the window hides it to the tray; the app keeps polling in the background.</summary>
    public bool MinimizeToTray { get; set; } = true;
    /// <summary>Show a Windows notification when WSL or something inside it goes down.</summary>
    public bool Notifications { get; set; } = true;
    /// <summary>Keys of the problems the user dismissed on the overview ("do not show any more").</summary>
    public List<string> MutedProblems { get; set; } = [];
    /// <summary>
    /// Project folder → the newest log error line at the moment the user marked the errors as read.
    /// While that line is still the newest one, the errors count as read.
    /// </summary>
    public Dictionary<string, string> ReadLogErrors { get; set; } = [];
    /// <summary>Project folders whose log errors and queues are not watched (no colour, no summary line, no notification).</summary>
    public List<string> IgnoredProjects { get; set; } = [];

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WslDashboard", "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch
        {
            // broken settings file: fall back to defaults
        }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // settings are not critical
        }
    }
}
