using System.Diagnostics;
using HangItOut.Model;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace HangItOut.Services;

/// Opening, editing, showing and sharing what hangs, with the apps Windows
/// already has.
internal static class Files
{
    /// A double click: a link opens in the browser, anything else in its app.
    public static void Open(Pegged item)
    {
        if (item.Note?.Link is { } link) Launch(link.AbsoluteUri);
        else Launch(item.Path);
    }

    /// The file itself, in its app. This is how a note is edited.
    public static void OpenFile(Pegged item) => Launch(item.Path);

    public static void ShowInExplorer(IReadOnlyList<Pegged> items)
    {
        if (items.Count == 0) return;
        Start("explorer.exe", $"/select,\"{items[0].Path}\"");
    }

    /// Press and hold: a picture opens for markup in Snipping Tool's editor,
    /// or Paint where that is missing; a note opens to edit.
    public static void Edit(Pegged item)
    {
        if (item.IsText)
        {
            OpenFile(item);
            return;
        }
        if (!Start("mspaint.exe", $"\"{item.Path}\"")) Launch(item.Path);
    }

    private static IReadOnlyList<Pegged> s_sharing = [];
    private static readonly HashSet<nint> s_shareWindows = [];

    /// The Windows share sheet, for one or several files.
    public static void Share(IReadOnlyList<Pegged> items, nint window)
    {
        try
        {
            s_sharing = items;
            if (s_shareWindows.Add(window))
            {
                var manager = DataTransferManagerInterop.GetForWindow(window);
                manager.DataRequested += async (_, e) =>
                {
                    var deferral = e.Request.GetDeferral();
                    try
                    {
                        var sharing = s_sharing;
                        e.Request.Data.Properties.Title = sharing.Count == 1 ? Path.GetFileName(sharing[0].Path) : $"{sharing.Count} items";
                        if (sharing is [{ Note.Link: { } link }]) e.Request.Data.SetWebLink(link);
                        var files = new List<IStorageItem>();
                        foreach (var item in sharing) files.Add(await StorageFile.GetFileFromPathAsync(item.Path));
                        e.Request.Data.SetStorageItems(files);
                    }
                    finally
                    {
                        deferral.Complete();
                    }
                };
            }
            DataTransferManagerInterop.ShowShareUIForWindow(window);
        }
        catch (Exception e)
        {
            Log.Write($"Share failed: {e.Message}");
        }
    }

    private static void Launch(string target) =>
        Start(target, null);

    private static bool Start(string file, string? arguments)
    {
        try
        {
            Process.Start(new ProcessStartInfo(file) { Arguments = arguments ?? "", UseShellExecute = true });
            return true;
        }
        catch (Exception e)
        {
            Log.Write($"Could not start {file}: {e.Message}");
            return false;
        }
    }
}
