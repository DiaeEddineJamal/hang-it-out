using HangItOut.Model;
using HangItOut.Watchers;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Streams;

namespace HangItOut.Services;

/// Puts things from the line on the clipboard, marked so the clipboard
/// watcher knows not to hang them again.
internal static class Clip
{
    public static Task<bool> CopyAsync(Pegged item) => CopyAsync([item]);

    /// One picture goes as an image, for pasting into a chat or a document,
    /// and as a file, for pasting into a folder. A note goes as its text,
    /// styled when it was. Several go as files.
    public static async Task<bool> CopyAsync(IReadOnlyList<Pegged> items)
    {
        try
        {
            var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            package.SetData(ClipboardWatcher.SelfFormat, "1");
            if (items is [{ IsText: true } note])
            {
                var rtf = note.Path.EndsWith(".rtf", StringComparison.OrdinalIgnoreCase);
                var raw = await File.ReadAllTextAsync(note.Path, rtf ? System.Text.Encoding.Latin1 : System.Text.Encoding.UTF8);
                package.SetText((rtf ? Rtf.PlainText(raw) : raw).Trim());
                if (rtf) package.SetRtf(raw);
                if (note.Note?.Link is { } link) package.SetWebLink(link);
            }
            else
            {
                var files = new List<IStorageItem>();
                foreach (var item in items) files.Add(await StorageFile.GetFileFromPathAsync(item.Path));
                if (items is [{ Kind: PeggedKind.Photo }])
                    package.SetBitmap(RandomAccessStreamReference.CreateFromFile((StorageFile)files[0]));
                package.SetStorageItems(files);
            }
            return await PutAsync(package);
        }
        catch (Exception e)
        {
            Log.Write($"Copy failed: {e}");
            return false;
        }
    }

    public static void CopyText(string text)
    {
        var package = new DataPackage();
        package.SetData(ClipboardWatcher.SelfFormat, "1");
        package.SetText(text);
        _ = PutAsync(package);
    }

    /// Another app may have the clipboard open for a moment: try a few times.
    private static async Task<bool> PutAsync(DataPackage package)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Clipboard.SetContent(package);
                // Kept after the app quits.
                Clipboard.Flush();
                return true;
            }
            catch (Exception) when (attempt < 6)
            {
                await Task.Delay(60);
            }
        }
    }
}
