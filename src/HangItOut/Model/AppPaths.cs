using HangItOut.Native;

namespace HangItOut.Model;

/// Where things live on disk.
internal static class AppPaths
{
    private static readonly Guid FolderIdScreenshots = new("b7bede81-df94-4682-a7d8-57a52620b86f");
    private static readonly Guid FolderIdVideos = new("18989B1D-99B5-455B-841C-AB7C74E4DDFC");

    // For development and tests, each folder can be pointed elsewhere:
    // HANGITOUT_DATA, HANGITOUT_SCREENSHOTS and HANGITOUT_RECORDINGS.
    private static string? Override(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;

    public static string Data { get; } = Override("HANGITOUT_DATA") ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HangItOut");

    /// Captures taken over by "Handle screenshots", and copied images.
    public static string Inbox { get; } = Path.Combine(Data, "Screenshots");

    /// Copied text and links: next to the captures, never mixed with them.
    public static string Notes { get; } = Path.Combine(Data, "Notes");

    /// Discarded files wait here while their step can still be undone, then
    /// go to the Recycle Bin.
    public static string TakenDown { get; } = Path.Combine(Data, "Taken down");

    public static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    /// Where Windows saves screenshots: Win+PrtScn and Snipping Tool.
    public static string Screenshots =>
        Override("HANGITOUT_SCREENSHOTS") ?? Win32.KnownFolder(FolderIdScreenshots)
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");

    /// Where Snipping Tool saves screen recordings.
    public static string ScreenRecordings =>
        Override("HANGITOUT_RECORDINGS") ?? Path.Combine(Win32.KnownFolder(FolderIdVideos)
                     ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Screen Recordings");

    /// Files the app owns: letting go of one sends it to the Recycle Bin.
    public static bool IsOurs(string path) => IsIn(path, Inbox) || IsIn(path, Notes);

    public static bool IsIn(string path, string folder)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        return string.Equals(dir?.TrimEnd('\\'), Path.GetFullPath(folder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }

    /// A free name for <paramref name="fileName"/> in a folder: "name (2).png" if taken.
    public static string Free(string folder, string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        var path = Path.Combine(folder, fileName);
        for (var n = 2; File.Exists(path); n++) path = Path.Combine(folder, $"{name} ({n}){ext}");
        return path;
    }

    /// "Screenshot 2026-11-29 at 18.04.12.png", numbered if taken.
    public static string Unique(string folder, string name, string extension)
    {
        var stamp = DateTime.Now.ToString("yyyy-MM-dd 'at' HH.mm.ss", System.Globalization.CultureInfo.InvariantCulture);
        var path = Path.Combine(folder, $"{name} {stamp}{extension}");
        for (var n = 2; File.Exists(path); n++)
            path = Path.Combine(folder, $"{name} {stamp} {n}{extension}");
        return path;
    }
}
