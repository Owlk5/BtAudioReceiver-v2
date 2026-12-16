using System.IO;
using System.Text.Json;

namespace BtAudioReceiver;

/// <summary>User settings, stored as JSON in %APPDATA%\BtAudioReceiver\settings.json.</summary>
internal sealed class Settings
{
    /// <summary>Bluetooth device IDs that may stream to this PC. Paired devices not in this list are ignored.</summary>
    public List<string> AllowedDeviceIds { get; set; } = new();

    /// <summary>Open the connection to allowed phones at app start and after the PC wakes up.</summary>
    public bool AutoConnect { get; set; } = true;

    /// <summary>Re-open the connection if it drops. Off by default: a disconnect from the iPhone looks the same as a drop.</summary>
    public bool AutoReconnect { get; set; }

    /// <summary>Close and re-open an active connection after the Windows output device is switched from the tray menu.</summary>
    public bool ReconnectAfterOutputSwitch { get; set; } = true;

    public bool ShowNotifications { get; set; } = true;

    private static string Dir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BtAudioReceiver");

    private static string FilePath => Path.Combine(Dir, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch (Exception ex)
        {
            Log.Error("Could not read settings; using defaults", ex);
        }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Error("Could not save settings", ex);
        }
    }
}
