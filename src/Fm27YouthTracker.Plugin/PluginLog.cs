using System.Text;

namespace Fm27YouthTracker.Plugin;

internal static class PluginLog
{
    private static readonly object Sync = new();
    private static string? _path;

    public static void Init(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        _path = Path.Combine(outputDir, "plugin.log");
        Write("INFO", $"--- plugin.log opened {DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ} ---");
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}: {ex}");

    private static void Write(string level, string message)
    {
        var line = $"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ} [{level}] {message}";
        lock (Sync)
        {
            if (_path is null)
                return;
            try
            {
                File.AppendAllText(_path, line + "\r\n", new UTF8Encoding(false));
            }
            catch
            {
                // Logging must never take the game down.
            }
        }
    }
}
