using System.Runtime.InteropServices;
using HangItOut.Model;
using HangItOut.Native;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace HangItOut;

/// One Hang It Out at a time. A second launch, such as "Hang on Hang It Out"
/// from File Explorer or opening the app again from Start, hands what it
/// was asked to the running app and quits.
public static class Program
{
    /// Marks the message a second launch sends.
    public const nint Handoff = 0x48494F;

    private static Mutex? s_single;

    [STAThread]
    private static int Main(string[] args)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();

        // One per data folder, so a test copy never meets the real one.
        // (A stable hash: string.GetHashCode differs in every process.)
        var hash = 2166136261u;
        foreach (var c in AppPaths.Data.ToLowerInvariant()) hash = (hash ^ c) * 16777619u;
        var name = "Local\\HangItOut-" + hash.ToString("x8");
        s_single = new Mutex(true, name, out var first);
        if (!first)
        {
            HandOff(args);
            return 0;
        }

        Application.Start(start =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
        GC.KeepAlive(s_single);
        return 0;
    }

    /// Sends the arguments to the running app's message window.
    private static unsafe void HandOff(string[] args)
    {
        var window = Win32.FindWindow("HangItOut.Messages", null);
        if (window == 0) return;
        var text = string.Join('\n', args.Length == 0 ? ["--show"] : args) + '\0';
        fixed (char* p = text)
        {
            var data = new Win32.COPYDATASTRUCT { dwData = Handoff, cbData = text.Length * 2, lpData = (nint)p };
            Win32.SendMessage(window, Win32.WM_COPYDATA, 0, (nint)(&data));
        }
    }

    /// The arguments a second launch sent, or null for another message.
    public static unsafe string[]? Received(uint msg, nint lParam)
    {
        if (msg != Win32.WM_COPYDATA) return null;
        var data = (Win32.COPYDATASTRUCT*)lParam;
        if (data->dwData != Handoff || data->cbData <= 0) return null;
        var text = new string((char*)data->lpData, 0, data->cbData / 2).TrimEnd('\0');
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }
}
