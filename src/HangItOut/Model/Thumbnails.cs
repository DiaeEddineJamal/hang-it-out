using HangItOut.Shell;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace HangItOut.Model;

/// Turns a file into something that hangs. Pictures are read just large
/// enough for their card: twice its size, as on a high-DPI screen, and no
/// more, since every photo on the line keeps one in memory.
internal static class Thumbnails
{
    private static readonly HashSet<string> ImageExtensions =
        new([".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".heic", ".tif", ".tiff"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> RecordingExtensions =
        new([".mp4", ".mov", ".mkv", ".webm", ".avi", ".wmv"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> TextExtensions =
        new([".txt", ".rtf", ".md"], StringComparer.OrdinalIgnoreCase);

    public static bool IsImage(string path) => ImageExtensions.Contains(Path.GetExtension(path));
    public static bool IsRecording(string path) => RecordingExtensions.Contains(Path.GetExtension(path));
    public static bool IsText(string path) => TextExtensions.Contains(Path.GetExtension(path));

    public static async Task<Pegged?> LoadAsync(string path)
    {
        if (!File.Exists(path)) return null;
        var modified = File.GetLastWriteTimeUtc(path);
        Pegged? item = null;
        if (IsText(path)) item = LoadNote(path);
        else if (IsRecording(path)) item = await LoadRecordingAsync(path);
        else if (IsImage(path)) item = await LoadImageAsync(path);
        return item is null ? null : Stamp(item, modified);
    }

    private static Pegged Stamp(Pegged item, DateTime modified) => new()
    {
        Path = item.Path, Kind = item.Kind, Modified = modified, Note = item.Note,
        PixelWidth = item.PixelWidth, PixelHeight = item.PixelHeight, Thumb = item.Thumb,
    };

    private static Pegged? LoadNote(string path)
    {
        if (Note.Read(path) is not { } note) return null;
        return new Pegged { Path = path, Kind = note.Link is null ? PeggedKind.Note : PeggedKind.Link, Note = note };
    }

    private static async Task<Pegged?> LoadImageAsync(string path)
    {
        // A capture can still be being written when it is noticed.
        for (var attempt = 0; attempt < 12; attempt++)
        {
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var stream = file.AsRandomAccessStream();
                var decoder = await BitmapDecoder.CreateAsync(stream);
                int width = (int)decoder.OrientedPixelWidth, height = (int)decoder.OrientedPixelHeight;
                stream.Seek(0);
                var bitmap = await DecodeAsync(stream, width, height);
                return new Pegged { Path = path, Kind = PeggedKind.Photo, PixelWidth = width, PixelHeight = height, Thumb = bitmap };
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (Exception)
            {
                await Task.Delay(250);
            }
        }
        return null;
    }

    /// A recording shows its first frame, from the Windows thumbnail service.
    private static async Task<Pegged?> LoadRecordingAsync(string path)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            try
            {
                var file = await StorageFile.GetFileFromPathAsync(path);
                using var thumb = await file.GetThumbnailAsync(ThumbnailMode.SingleItem,
                    (uint)Math.Ceiling(Layout.CardWidth * 2), ThumbnailOptions.ResizeThumbnail);
                if (thumb is null || thumb.OriginalWidth == 0) throw new InvalidDataException("No thumbnail yet");
                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(thumb);
                return new Pegged
                {
                    Path = path, Kind = PeggedKind.Recording,
                    PixelWidth = (int)thumb.OriginalWidth, PixelHeight = (int)thumb.OriginalHeight, Thumb = bitmap,
                };
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (Exception)
            {
                await Task.Delay(500);
            }
        }
        return null;
    }

    private static async Task<BitmapImage> DecodeAsync(Windows.Storage.Streams.IRandomAccessStream stream, int width, int height)
    {
        var (photoWidth, _) = Layout.PhotoSize(width, height);
        var bitmap = new BitmapImage
        {
            DecodePixelType = DecodePixelType.Physical,
            DecodePixelWidth = Math.Min(width, (int)Math.Ceiling(photoWidth * 2 * 1.035)),
        };
        await bitmap.SetSourceAsync(stream);
        return bitmap;
    }

    /// The same picture at up to <paramref name="maxWidth"/> pixels, for a
    /// capture flying in from full size. Let go of it once it has landed.
    public static async Task<BitmapImage?> LargeAsync(string path, int maxWidth)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var stream = file.AsRandomAccessStream();
            var bitmap = new BitmapImage { DecodePixelType = DecodePixelType.Physical, DecodePixelWidth = maxWidth };
            await bitmap.SetSourceAsync(stream);
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
