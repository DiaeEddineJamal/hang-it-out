using HangItOut.Model;
using Microsoft.UI.Dispatching;

namespace HangItOut.Watchers;

/// Notices new pictures, and recordings where they are expected, in one
/// folder. A file is only reported once it has been written to the end: a
/// recording or a download can take seconds to fill in, and hung at once it
/// would be cut off.
internal sealed class FolderWatcher : IDisposable
{
    private readonly DispatcherQueue _ui;
    private readonly FileSystemWatcher? _watcher;
    private readonly bool _recordings;
    private readonly Action<string> _onReady;
    private readonly HashSet<string> _waiting = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _stop = new();

    public string Folder { get; }

    public FolderWatcher(string folder, bool recordings, DispatcherQueue ui, Action<string> onReady)
    {
        Folder = Path.GetFullPath(folder);
        _recordings = recordings;
        _ui = ui;
        _onReady = onReady;

        // A folder that does not exist yet, such as Screen Recordings before
        // the first recording, is watched from its parent.
        var watched = Directory.Exists(Folder) ? Folder : Path.GetDirectoryName(Folder);
        if (watched is null || !Directory.Exists(watched)) return;
        _watcher = new FileSystemWatcher(watched)
        {
            IncludeSubdirectories = watched != Folder,
            NotifyFilter = NotifyFilters.FileName,
            InternalBufferSize = 64 * 1024,
        };
        _watcher.Created += (_, e) => Notice(e.FullPath);
        _watcher.Renamed += (_, e) => Notice(e.FullPath);
        _watcher.EnableRaisingEvents = true;
    }

    private void Notice(string path)
    {
        if (!string.Equals(Path.GetDirectoryName(path), Folder, StringComparison.OrdinalIgnoreCase)) return;
        var name = Path.GetFileName(path);
        if (name.StartsWith('.') || name.StartsWith('~')) return;
        if (!Thumbnails.IsImage(path) && !(_recordings && Thumbnails.IsRecording(path))) return;
        lock (_waiting)
        {
            if (!_waiting.Add(path)) return;
        }
        _ = WaitUntilWholeAsync(path);
    }

    private async Task WaitUntilWholeAsync(string path)
    {
        try
        {
            // Screenshots arrive whole and hang at once. Anything still being
            // written is looked at again every half second, for up to ten
            // minutes; a stalled download or a broken file is let go.
            var deadline = DateTime.UtcNow.AddMinutes(10);
            while (!_stop.IsCancellationRequested && DateTime.UtcNow < deadline)
            {
                if (!File.Exists(path)) return;
                if (IsWhole(path))
                {
                    _ui.TryEnqueue(() => { if (!_stop.IsCancellationRequested) _onReady(path); });
                    return;
                }
                await Task.Delay(500, _stop.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            lock (_waiting) _waiting.Remove(path);
        }
    }

    /// Whether a file has been written to the end. Nothing may still have it
    /// open for writing, and formats that mark their end must have it.
    public static bool IsWhole(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var size = file.Length;
            if (size == 0) return false;
            Span<byte> tail = stackalloc byte[(int)Math.Min(32, size)];
            file.Seek(-tail.Length, SeekOrigin.End);
            file.ReadExactly(tail);
            return Path.GetExtension(path).ToLowerInvariant() switch
            {
                // The IEND chunk and its checksum close every PNG.
                ".png" => tail.Length >= 12 && tail[^12..].SequenceEqual(
                    (ReadOnlySpan<byte>)[0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82]),
                // The end of image marker, allowing a few bytes of padding after it.
                ".jpg" or ".jpeg" => EndsJpeg(tail),
                ".gif" => tail[^1] == 0x3B,
                _ => true,
            };
        }
        catch (IOException)
        {
            // Still open for writing elsewhere.
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool EndsJpeg(ReadOnlySpan<byte> tail)
    {
        for (var i = 0; i + 1 < tail.Length; i++)
            if (tail[i] == 0xFF && tail[i + 1] == 0xD9) return true;
        return false;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _watcher?.Dispose();
    }
}
