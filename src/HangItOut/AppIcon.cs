using HangItOut.Native;
using Microsoft.UI.Windowing;

namespace HangItOut;

/// The app's icon, drawn by tools\make-icon.ps1: in the tray, and on every
/// window's title bar and taskbar button.
internal static class AppIcon
{
    public static string Path { get; } = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "HangItOut.ico");

    public static void Apply(AppWindow window)
    {
        if (File.Exists(Path)) window.SetIcon(Path);
    }

    /// The small icon at the size the tray asks for, sharp at any scaling.
    public static nint Small()
    {
        var size = Win32.GetSystemMetrics(49 /* SM_CXSMICON */);
        return Win32.LoadImage(0, Path, 1 /* IMAGE_ICON */, size, size, 0x10 /* LR_LOADFROMFILE */);
    }
}
