using HangItOut.Model;
using Microsoft.UI.Dispatching;

namespace HangItOut.Watchers;

/// Notices new captures wherever Windows saves them, plus any folders the
/// user added. Hang It Out never takes screenshots itself: Win+PrtScn,
/// Snipping Tool or any other tool keeps working as it does.
///
/// With "Handle screenshots" on, a new capture is moved into the app's own
/// folder the moment it is written, so Pictures\Screenshots and Screen
/// Recordings only get what you keep: drag a capture off the line to keep
/// it. Nothing in Windows' settings is changed, so there is nothing to put
/// back if the app quits.
internal sealed class Captures : IDisposable
{
    private readonly DispatcherQueue _ui;
    private readonly List<FolderWatcher> _watchers = [];

    /// A capture or picture is ready to hang. UI thread. The flag says
    /// whether it is a fresh capture (it flies in) or a file from a watched
    /// folder.
    public event Action<string, bool>? Ready;

    public Captures(DispatcherQueue ui)
    {
        _ui = ui;
        Restart();
    }

    /// Watches what the settings say, after any change to them.
    public void Restart()
    {
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();

        _watchers.Add(new FolderWatcher(AppPaths.Screenshots, recordings: false, _ui, p => Captured(p)));
        _watchers.Add(new FolderWatcher(AppPaths.ScreenRecordings, recordings: true, _ui, p => Captured(p)));
        foreach (var folder in Settings.Current.ExtraFolders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Directory.Exists(folder))
                _watchers.Add(new FolderWatcher(folder, recordings: false, _ui, p => Ready?.Invoke(p, false)));
        }
    }

    private void Captured(string path)
    {
        if (Settings.Current.HandleScreenshots && TakeIn(path) is { } moved) path = moved;
        Ready?.Invoke(path, true);
    }

    /// Moves a capture into the app's folder, keeping its name.
    private static string? TakeIn(string path)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Inbox);
            var name = Path.GetFileNameWithoutExtension(path);
            var ext = Path.GetExtension(path);
            var target = Path.Combine(AppPaths.Inbox, name + ext);
            for (var n = 2; File.Exists(target); n++) target = Path.Combine(AppPaths.Inbox, $"{name} ({n}){ext}");
            File.Move(path, target);
            return target;
        }
        catch (Exception e)
        {
            // Left where it is: it still hangs from there.
            Log.Write($"Could not take in {path}: {e.Message}");
            return null;
        }
    }

    public void Dispose()
    {
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
    }
}
