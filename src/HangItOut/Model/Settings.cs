using System.Text.Json;
using System.Text.Json.Serialization;

namespace HangItOut.Model;

/// Everything the user chose, and what hangs on the line, kept across
/// launches in %LOCALAPPDATA%\HangItOut\settings.json.
internal sealed class SettingsData
{
    // Screenshots
    public bool HandleScreenshots { get; set; }
    public bool HandleScreenshotsOffered { get; set; }
    public bool CopyScreenshots { get; set; }
    public List<string> ExtraFolders { get; set; } = [];

    // Hang what you copy: each off until chosen.
    public bool ClipboardImages { get; set; }
    public bool ClipboardText { get; set; }
    public bool ClipboardLinks { get; set; }
    public bool ClipboardOffered { get; set; }

    // The line
    /// 0 for as many as fit, or one of Line.KeepChoices.
    public int KeepOnLine { get; set; }
    public string LineSize { get; set; } = "Medium";
    public bool RevealFromEdge { get; set; } = true;
    public bool PeekOnNew { get; set; } = true;
    public bool ShowOverFullScreen { get; set; }
    public bool ZoomOnHover { get; set; }
    public bool Sounds { get; set; } = true;
    public bool LoginOffered { get; set; }

    // Shortcuts: Ctrl+Alt+T shows or hides the line, Ctrl+Alt+F searches it.
    public int ToggleMods { get; set; } = 0x3;
    public int ToggleKey { get; set; } = 'T';
    public int SearchMods { get; set; } = 0x3;
    public int SearchKey { get; set; } = 'F';

    /// What hangs, oldest first.
    public List<LineEntry> Line { get; set; } = [];
}

internal sealed class LineEntry
{
    public string Path { get; set; } = "";
    public bool Pinned { get; set; }
    public bool ByHand { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(SettingsData))]
internal sealed partial class SettingsJson : JsonSerializerContext;

internal static class Settings
{
    private static readonly string s_file = Path.Combine(AppPaths.Data, "settings.json");

    public static SettingsData Current { get; private set; } = new();

    public static void Load()
    {
        try
        {
            if (File.Exists(s_file))
                Current = JsonSerializer.Deserialize(File.ReadAllText(s_file), SettingsJson.Default.SettingsData) ?? new();
        }
        catch (Exception e)
        {
            // A damaged file starts over rather than stopping the app.
            Log.Write($"Settings unreadable, starting fresh: {e.Message}");
            Current = new();
        }
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Data);
            var temp = s_file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Current, SettingsJson.Default.SettingsData));
            File.Move(temp, s_file, overwrite: true);
        }
        catch (Exception e)
        {
            Log.Write($"Settings not saved: {e.Message}");
        }
    }
}
