using HangItOut.Native;
using Microsoft.UI.Dispatching;

namespace HangItOut.Watchers;

/// Notices new screenshots. A first version for Milestone 1: it watches the
/// folder Windows saves screenshots to (Win+PrtScn, Snipping Tool). Taking
/// over capture settings, recordings and extra folders come in Milestone 2.
internal sealed class ScreenshotFolder : IDisposable
{
    private static readonly Guid FolderIdScreenshots = new("b7bede81-df94-4682-a7d8-57a52620b86f");
    private static readonly HashSet<string> ImageExtensions =
        new([".png", ".jpg", ".jpeg", ".bmp", ".gif"], StringComparer.OrdinalIgnoreCase);

    private readonly DispatcherQueue _ui;
    private readonly FileSystemWatcher? _watcher;

    public string Folder { get; }

    /// A new image landed in the folder. UI thread.
    public event Action<string>? Created;

    public ScreenshotFolder(string folder, DispatcherQueue ui)
    {
        Folder = folder;
        _ui = ui;
        if (!Directory.Exists(folder)) return;

        _watcher = new FileSystemWatcher(folder)
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.FileName,
        };
        _watcher.Created += (_, e) => Notice(e.FullPath);
        _watcher.Renamed += (_, e) => Notice(e.FullPath);
        _watcher.EnableRaisingEvents = true;
    }

    public static string DefaultFolder() =>
        Win32.KnownFolder(FolderIdScreenshots)
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");

    public static bool IsImage(string path) => ImageExtensions.Contains(Path.GetExtension(path));

    /// The newest images already there, oldest first.
    public IReadOnlyList<string> Newest(int count)
    {
        if (!Directory.Exists(Folder)) return [];
        return new DirectoryInfo(Folder).EnumerateFiles()
            .Where(f => IsImage(f.Name))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Take(count)
            .Reverse()
            .Select(f => f.FullName)
            .ToList();
    }

    private void Notice(string path)
    {
        if (!IsImage(path)) return;
        _ui.TryEnqueue(() => Created?.Invoke(path));
    }

    public void Dispose() => _watcher?.Dispose();
}
