using System.IO;

namespace CapCutRichPresence;

internal static class AppLogger
{
    private static readonly object Sync = new();

    public static string LogDirectory =>
        Path.Combine(
            AppConfig.ConfigDirectory,
            "logs");

    public static string CurrentLogPath =>
        Path.Combine(
            LogDirectory,
            $"CapCutRichPresence-{DateTime.Now:yyyy-MM-dd}.log");

    public static void Info(string message) =>
        Write("INFO", message);

    public static void Error(
        string message,
        Exception? exception = null)
    {
        Write(
            "ERROR",
            exception is null
                ? message
                : $"{message}{Environment.NewLine}{exception}");
    }

    private static void Write(
        string level,
        string message)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(
                    LogDirectory);

                File.AppendAllText(
                    CurrentLogPath,
                    $"[{DateTimeOffset.Now:O}] [{level}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
        }
    }
}
