using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace HangItOut.Model;

/// The words on what hangs, so the line can be searched. A screenshot's are
/// read once with Windows' own text recognition when it hangs, on this PC
/// and in the background, and kept on disk with the date of the file they
/// came from. A note's or a link's are its own.
internal sealed class SearchIndex
{
    private static readonly string s_file = Path.Combine(AppPaths.Data, "SearchIndex.json");

    private Dictionary<string, IndexEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _toRead = new();
    private readonly HashSet<string> _queued = new(StringComparer.OrdinalIgnoreCase);
    private bool _reading;

    /// New words arrived, so a search under way sees them. UI thread.
    public event Action? Changed;

    public SearchIndex()
    {
        try
        {
            if (File.Exists(s_file) &&
                JsonSerializer.Deserialize(File.ReadAllText(s_file), IndexJson.Default.DictionaryStringIndexEntry) is { } saved)
                _entries = new Dictionary<string, IndexEntry>(saved, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e)
        {
            Log.Write($"Search index unreadable, starting fresh: {e.Message}");
        }
    }

    /// Keeps the words of exactly what hangs: reads what is new or changed,
    /// forgets what left. Cheap when nothing changed.
    public void Update(IEnumerable<Pegged> items)
    {
        var live = items.ToList();
        var paths = live.Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var gone = _entries.Keys.Where(k => !paths.Contains(k)).ToList();
        foreach (var k in gone) _entries.Remove(k);
        if (gone.Count > 0) Save();

        foreach (var item in live.Where(i => i.Kind == PeggedKind.Photo))
        {
            if (_entries.TryGetValue(item.Path, out var e) && e.Modified == item.Modified.Ticks) continue;
            if (_queued.Add(item.Path)) _toRead.Enqueue(item.Path);
        }
        _ = ReadNextAsync();
    }

    /// One picture at a time, so reading never competes with your work.
    private async Task ReadNextAsync()
    {
        if (_reading) return;
        _reading = true;
        try
        {
            while (_toRead.TryDequeue(out var path))
            {
                _queued.Remove(path);
                if (!File.Exists(path)) continue;
                var modified = File.GetLastWriteTimeUtc(path).Ticks;
                var text = await Task.Run(() => RecognizeAsync(path));
                _entries[path] = new IndexEntry(modified, Fold(text ?? ""));
                Save();
                Changed?.Invoke();
            }
        }
        finally
        {
            _reading = false;
        }
    }

    private static async Task<string?> RecognizeAsync(string path)
    {
        try
        {
            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine is null) return null;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var stream = file.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            // Windows reads text in pictures up to a size; larger ones are
            // scaled down to it, which keeps the words legible.
            var max = OcrEngine.MaxImageDimension;
            var scale = Math.Min(1.0, (double)max / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
            var transform = new BitmapTransform
            {
                ScaledWidth = (uint)Math.Max(1, decoder.PixelWidth * scale),
                ScaledHeight = (uint)Math.Max(1, decoder.PixelHeight * scale),
                InterpolationMode = BitmapInterpolationMode.Fant,
            };
            using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
            var result = await engine.RecognizeAsync(bitmap);
            return string.Join('\n', result.Lines.Select(l => l.Text));
        }
        catch (Exception e)
        {
            Log.Write($"Could not read text in {path}: {e.Message}");
            return null;
        }
    }

    /// Whether an item has every word of the search, ignoring case, accents
    /// and width: "menu" finds "Menú".
    public bool Matches(Pegged item, IReadOnlyList<string> words)
    {
        if (words.Count == 0) return true;
        string text;
        if (item.Note is { } note)
        {
            text = Fold(string.Join('\n', note.Title, note.Body, note.Link?.Host ?? "", note.Link?.AbsolutePath ?? ""));
        }
        else
        {
            text = _entries.TryGetValue(item.Path, out var e) ? e.Text : "";
        }
        return words.All(text.Contains);
    }

    /// What was typed, as words to find.
    public static IReadOnlyList<string> Words(string query) =>
        Fold(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// Lower case, no accents, no full-width forms.
    public static string Fold(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormKD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Data);
            File.WriteAllText(s_file, JsonSerializer.Serialize(_entries, IndexJson.Default.DictionaryStringIndexEntry));
        }
        catch (Exception e)
        {
            Log.Write($"Search index not saved: {e.Message}");
        }
    }
}

internal sealed record IndexEntry(long Modified, string Text);

[JsonSerializable(typeof(Dictionary<string, IndexEntry>))]
internal sealed partial class IndexJson : JsonSerializerContext;
