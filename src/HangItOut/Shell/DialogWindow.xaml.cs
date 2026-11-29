using HangItOut.Input;
using HangItOut.Native;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using Windows.UI.Core;

namespace HangItOut.Shell;

/// A small Windows 11 dialog of its own, since the app has no main window:
/// a question with two answers, or the field for a new shortcut.
public sealed partial class DialogWindow : Window
{
    private uint _mods, _key;
    private bool _capturing;

    /// The first answer was chosen: true. The second, or closed: false.
    internal event Action<bool>? Answered;
    /// A new shortcut, or (0, 0) to remove it.
    internal event Action<uint, uint>? ShortcutChosen;

    internal DialogWindow(string heading, string message, string primary, string secondary, string glyph = "")
    {
        InitializeComponent();
        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        AppIcon.Apply(AppWindow);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
        }
        Heading.Text = heading;
        Message.Text = message;
        Primary.Content = primary;
        Secondary.Content = secondary;
        Glyph.Glyph = glyph;

        var answered = false;
        Primary.Click += (_, _) => { answered = true; Answer(true); };
        Secondary.Click += (_, _) => { answered = true; Answer(false); };
        Closed += (_, _) => { if (!answered && !_capturing) Answered?.Invoke(false); };
    }

    private void Answer(bool yes)
    {
        if (_capturing)
        {
            if (yes) ShortcutChosen?.Invoke(_mods, _key);
        }
        else
        {
            Answered?.Invoke(yes);
        }
        Close();
    }

    /// Becomes the field for a new shortcut: what is pressed shows as it is
    /// pressed. Escape cancels; Delete removes the shortcut.
    internal void CaptureShortcut(uint mods, uint key)
    {
        _capturing = true;
        _mods = mods;
        _key = key;
        KeysBox.Visibility = Visibility.Visible;
        Keys.Text = Shortcuts.Describe(mods, key);
        Primary.IsEnabled = false;
        Root.KeyDown += OnKey;
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        e.Handled = true;
        var key = (uint)e.Key;
        if (e.Key == VirtualKey.Escape) { Close(); return; }
        if (e.Key is VirtualKey.Delete or VirtualKey.Back)
        {
            ShortcutChosen?.Invoke(0, 0);
            Close();
            return;
        }
        // Modifiers alone are not a shortcut yet.
        if (e.Key is VirtualKey.Control or VirtualKey.Menu or VirtualKey.Shift or VirtualKey.LeftWindows or VirtualKey.RightWindows
            or VirtualKey.LeftControl or VirtualKey.RightControl or VirtualKey.LeftMenu or VirtualKey.RightMenu
            or VirtualKey.LeftShift or VirtualKey.RightShift) return;
        uint mods = 0;
        bool Down(VirtualKey k) => InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(CoreVirtualKeyStates.Down);
        if (Down(VirtualKey.Control)) mods |= Shortcuts.Control;
        if (Down(VirtualKey.Menu)) mods |= Shortcuts.Alt;
        if (Down(VirtualKey.Shift)) mods |= Shortcuts.ShiftKey;
        if (Down(VirtualKey.LeftWindows) || Down(VirtualKey.RightWindows)) mods |= Shortcuts.Win;
        // A shortcut needs Ctrl, Alt or Win, so typing never sets one off.
        if ((mods & (Shortcuts.Control | Shortcuts.Alt | Shortcuts.Win)) == 0) return;
        _mods = mods;
        _key = key;
        Keys.Text = Shortcuts.Describe(mods, key);
        Primary.IsEnabled = true;
    }

    /// In the middle of the screen with the pointer, in front.
    internal void ShowCentred(int width = 440, int height = 300)
    {
        var monitor = Win32.MonitorUnderCursor();
        var work = Win32.MonitorInfo(monitor).rcWork;
        var scale = Win32.ScaleOf(monitor);
        // As tall as its words need: longer languages take more lines.
        Root.Measure(new Windows.Foundation.Size(width, double.PositiveInfinity));
        var needed = Math.Max(height, Root.DesiredSize.Height + 8);
        int w = (int)(width * scale), h = (int)(needed * scale);
        AppWindow.MoveAndResize(new RectInt32(work.Left + (work.Width - w) / 2, work.Top + (work.Height - h) / 2, w, h));
        Activate();
        Win32.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
        if (_capturing) KeysBox.Focus(FocusState.Programmatic);
        else Primary.Focus(FocusState.Programmatic);
    }
}
