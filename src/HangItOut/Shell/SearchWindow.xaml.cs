using HangItOut.Native;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;

namespace HangItOut.Shell;

/// Searching the line: a small glass field under it, the way Windows
/// Search opens from the taskbar. Typing narrows the line to what matches,
/// read from the photos' own words; Return copies the newest match.
public sealed partial class SearchWindow : Window
{
    private readonly nint _hwnd;

    /// The text changed.
    internal event Action<string>? QueryChanged;
    /// Return: the newest match is copied and the search ends.
    internal event Action? Submitted;
    /// The search ends; true when the line should go up with it.
    internal event Action<bool>? Ended;

    public SearchWindow()
    {
        InitializeComponent();
        Field.PlaceholderText = Title = Loc.T("Search the line");
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        SystemBackdrop = new DesktopAcrylicBackdrop();
        ExtendsContentIntoTitleBar = true;
        // No caption buttons over the field: the window has no title bar.
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(true, false);
            presenter.IsResizable = false;
            presenter.IsAlwaysOnTop = true;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }
        AppWindow.IsShownInSwitchers = false;

        Field.TextChanged += (_, _) => QueryChanged?.Invoke(Field.Text);
        Field.KeyDown += OnKey;
        Activated += (_, e) =>
        {
            // A click anywhere else ends the search; the line stays as it is.
            if (e.WindowActivationState == WindowActivationState.Deactivated && AppWindow.IsVisible) Ended?.Invoke(false);
        };
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Enter:
                Submitted?.Invoke();
                e.Handled = true;
                break;
            case VirtualKey.Escape:
                // The first Escape clears what was typed; the next ends the search.
                if (Field.Text.Length > 0) Field.Text = "";
                else Ended?.Invoke(true);
                e.Handled = true;
                break;
        }
    }

    /// Under the line, in the middle of its screen, ready to type.
    internal void Show(int centreX, int lineBottom, double scale)
    {
        int w = (int)(360 * scale), h = (int)(44 * scale);
        AppWindow.MoveAndResize(new RectInt32(centreX - w / 2, lineBottom + (int)(6 * scale), w, h));
        Field.Text = "";
        Count.Text = "";
        Activate();
        Win32.SetForegroundWindow(_hwnd);
        Field.Focus(FocusState.Programmatic);
    }

    internal void ShowCount(int shown, int total, bool searching) =>
        Count.Text = searching ? Loc.F("%d of %d", shown, total) : "";

    internal void Close(bool hide)
    {
        if (hide) AppWindow.Hide();
    }
}
