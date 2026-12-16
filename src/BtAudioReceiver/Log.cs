using System.IO;

namespace BtAudioReceiver;

/// <summary>Tiny append-only log in %LOCALAPPDATA%\BtAudioReceiver\log.txt (rotated at 1 MB).</summary>
internal static class Log
{
    private static readonly object Gate = new();

    public static string FilePath { get; private set; } = "";

    public static void Init()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BtAudioReceiver");
        Directory.CreateDirectory(dir);
        FilePath = Path.Combine(dir, "log.txt");
        try
        {
            var info = new FileInfo(FilePath);
            if (info.Exists && info.Length > 1_000_000)
                File.Move(FilePath, Path.Combine(dir, "log.old.txt"), overwrite: true);
        }
        catch
        {
            // Logging must never take the app down.
        }
    }

    public static void Info(string message) => Write("INFO ", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}: {ex}");

    private static void Write(string level, string message)
    {
        if (FilePath.Length == 0) return;
        lock (Gate)
        {
            try
            {
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
            }
            catch
            {
                // Ignore (disk full, file locked by an editor, ...).
            }
        }
    }
}
