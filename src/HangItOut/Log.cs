using System.Diagnostics;

namespace HangItOut;

/// Debug builds only: a plain log in %LOCALAPPDATA%\HangItOut\debug.log.
internal static class Log
{
    private static readonly Lock s_lock = new();
    private static readonly string s_path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HangItOut", "debug.log");

    [Conditional("DEBUG")]
    public static void Write(string message)
    {
        lock (s_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(s_path)!);
            File.AppendAllText(s_path, $"{DateTime.Now:HH:mm:ss.fff} [{Environment.CurrentManagedThreadId}] {message}{Environment.NewLine}");
        }
    }
}
