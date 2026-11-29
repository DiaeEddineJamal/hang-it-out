using HangItOut.Native;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace HangItOut.Shell;

/// A fully see-through window background, so only what is drawn shows: the
/// rope, the clips and the cards. Everything else is the desktop behind.
internal sealed partial class TransparentBackdrop : SystemBackdrop
{
    private static Windows.UI.Composition.Compositor? s_compositor;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        connectedTarget.SystemBackdrop = SystemCompositor().CreateColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        disconnectedTarget.SystemBackdrop = null;
        base.OnTargetDisconnected(disconnectedTarget);
    }

    /// The backdrop brush comes from the system compositor, which needs a
    /// system dispatcher queue on this thread.
    private static Windows.UI.Composition.Compositor SystemCompositor()
    {
        if (s_compositor is not null) return s_compositor;
        if (Windows.System.DispatcherQueue.GetForCurrentThread() is null)
        {
            var options = new Win32.DispatcherQueueOptions
            {
                dwSize = System.Runtime.InteropServices.Marshal.SizeOf<Win32.DispatcherQueueOptions>(),
                threadType = 2,     // DQTYPE_THREAD_CURRENT
                apartmentType = 2,  // DQTAT_COM_STA
            };
            Win32.CreateDispatcherQueueController(options, out _);
        }
        return s_compositor = new Windows.UI.Composition.Compositor();
    }

    /// Lets DWM honour the alpha the window draws. The blur region sits
    /// off-window, so nothing is actually blurred.
    public static void PrepareWindow(nint hwnd)
    {
        var region = Win32.CreateRectRgn(-2, -2, -1, -1);
        var blur = new Win32.DWM_BLURBEHIND
        {
            dwFlags = 0x1 | 0x2, // DWM_BB_ENABLE | DWM_BB_BLURREGION
            fEnable = 1,
            hRgnBlur = region,
        };
        Win32.DwmEnableBlurBehindWindow(hwnd, blur);
        Win32.DeleteObject(region);

        Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_WINDOW_CORNER_PREFERENCE, Win32.DWMWCP_DONOTROUND, sizeof(int));
        Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_BORDER_COLOR, Win32.DWMWA_COLOR_NONE, sizeof(int));
    }
}
