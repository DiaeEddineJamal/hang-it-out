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
    /// A picture as an image, for pasting into a chat or a document, and as
    /// a file, for pasting into a folder.
    public static async Task<bool> CopyAsync(Pegged item)
    {
        try
        {
            var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            package.SetData(ClipboardWatcher.SelfFormat, "1");
            if (item.IsText)
            {
                var text = item.Path.EndsWith(".rtf", StringComparison.OrdinalIgnoreCase)
                    ? Rtf.PlainText(await File.ReadAllTextAsync(item.Path, System.Text.Encoding.Latin1))
                    : await File.ReadAllTextAsync(item.Path);
                package.SetText(text.Trim());
                if (item.Path.EndsWith(".rtf", StringComparison.OrdinalIgnoreCase))
                    package.SetRtf(await File.ReadAllTextAsync(item.Path, System.Text.Encoding.Latin1));
                if (item.Note?.Link is { } link) package.SetWebLink(link);
            }
            else
            {
                var file = await StorageFile.GetFileFromPathAsync(item.Path);
                if (item.Kind == PeggedKind.Photo) package.SetBitmap(RandomAccessStreamReference.CreateFromFile(file));
                package.SetStorageItems([file]);
            }
            Clipboard.SetContent(package);
            // Kept after the app quits.
            Clipboard.Flush();
            return true;
        }
        catch (Exception e)
        {
            Log.Write($"Copy failed for {item.Path}: {e.Message}");
            return false;
        }
    }
}
