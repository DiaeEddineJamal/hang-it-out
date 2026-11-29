using System.Runtime.InteropServices;

namespace HangItOut.Native;

/// One hidden window on the UI thread that receives Windows messages for the
/// tray icon, the global shortcut and the clipboard. Messages arrive through
/// the app's own message loop: nothing polls.
internal sealed unsafe class MessageWindow : IDisposable
{
    private const string ClassName = "HangItOut.Messages";

    /// A handler returns a result when it took the message, or null.
    public delegate nint? Handler(uint msg, nint wParam, nint lParam);

    private static MessageWindow? s_shared;
    private readonly List<Handler> _handlers = [];

    public nint Handle { get; }

    /// Created on first use, on the UI thread.
    public static MessageWindow Shared => s_shared ??= new MessageWindow();

    private MessageWindow()
    {
        var instance = Win32.GetModuleHandle(null);
        fixed (char* name = ClassName)
        {
            var wc = new Win32.WNDCLASSEXW
            {
                cbSize = sizeof(Win32.WNDCLASSEXW),
                lpfnWndProc = (nint)(delegate* unmanaged<nint, uint, nint, nint, nint>)&WndProc,
                hInstance = instance,
                lpszClassName = name,
            };
            Win32.RegisterClassEx(wc);
        }
        // A hidden top-level window rather than a message-only one: those
        // miss broadcasts such as TaskbarCreated, sent when Explorer restarts.
        Handle = Win32.CreateWindowEx(0, ClassName, "Hang It Out", 0, 0, 0, 0, 0, 0, 0, instance, 0);
    }

    public void Add(Handler handler) => _handlers.Add(handler);

    [UnmanagedCallersOnly]
    private static nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        try
        {
            if (s_shared is { } self && hwnd == self.Handle)
            {
                foreach (var handler in self._handlers)
                {
                    if (handler(msg, wParam, lParam) is nint result) return result;
                }
            }
        }
        catch (Exception e)
        {
            // Exceptions must not cross back into Windows.
            Log.Write($"Message {msg:X} failed: {e}");
        }
        return Win32.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        Win32.DestroyWindow(Handle);
        if (s_shared == this) s_shared = null;
    }
}
