using HangItOut.Model;
using HangItOut.Native;
using HangItOut.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.System;

namespace HangItOut.Shell;

/// A photo taken off the line to keep in front of you while you work: a
/// design to copy, numbers to type in, steps to follow. It is the photo
/// itself, not a copy: its clip waits on the line, and Hang back, or
/// Escape, sends it home. It opens in the middle of the screen you are on;
/// drag it anywhere and stretch it from any edge. Several can be held.
public sealed partial class HeldWindow : Window
{
    private static int s_open;
    private readonly nint _hwnd;
    private readonly int _naturalWidth, _naturalHeight;

    internal Pegged Item { get; }

    /// Asked to go back to its clip, from where it is now on screen.
    internal event Action<HeldWindow>? HangBackRequested;
    internal event Action? HangEverythingBackRequested;

    internal HeldWindow(Pegged item)
    {
        InitializeComponent();
        Item = item;
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        Title = Path.GetFileName(item.Path);
        ToolTipService.SetToolTip(HangBack, Loc.T("Hang back"));
        SystemBackdrop = new DesktopAcrylicBackdrop();
        ExtendsContentIntoTitleBar = true;
        // No caption buttons over the content: the window has no title bar.
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;
        AppIcon.Apply(AppWindow);

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(true, false);
            presenter.IsAlwaysOnTop = true;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }

        // Its size at 100%, in DIPs: the picture's own pixels, or a sheet.
        var monitor = Win32.MonitorUnderCursor();
        var scale = Win32.ScaleOf(monitor);
        if (item.Note is { } note)
        {
            ShowNote(note);
            (_naturalWidth, _naturalHeight) = (420, 360);
        }
        else
        {
            _ = LoadPictureAsync(item.Path);
            (_naturalWidth, _naturalHeight) = (item.PixelWidth, item.PixelHeight);
        }
        Place(monitor, scale, fit: 0.7);
        s_open++;

        Root.PointerPressed += OnPressed;
        Root.PointerMoved += OnMoved;
        Root.PointerReleased += (_, _) => _pressedAt = null;
        Root.DoubleTapped += (_, _) => Files.OpenFile(Item);
        Root.RightTapped += (_, e) => ShowMenu(e.GetPosition(Root));
        Root.PointerEntered += (_, _) => HangBack.Opacity = 1;
        Root.PointerExited += (_, _) => HangBack.Opacity = 0;
        HangBack.Click += (_, _) => HangBackRequested?.Invoke(this);

        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += (_, e) => { HangBackRequested?.Invoke(this); e.Handled = true; };
        Root.KeyboardAccelerators.Add(escape);
        var copy = new KeyboardAccelerator { Key = VirtualKey.C, Modifiers = VirtualKeyModifiers.Control };
        copy.Invoked += (sender, e) =>
        {
            // In a note with text selected, the selection; else the whole item.
            if (Item.Note is not null && NoteBody.SelectedText.Length > 0) return;
            CopyItem();
            e.Handled = true;
        };
        Root.KeyboardAccelerators.Add(copy);
        Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated && Item.Note is null)
                FocusSink.Focus(FocusState.Programmatic);
#if DEBUG
            Log.Write($"Held {e.WindowActivationState}");
#endif
        };
        Root.KeyDown += (_, e) => Log.Write($"Held key {e.Key}");
        Closed += (_, _) => s_open--;
    }

    private async void CopyItem() => await Clip.CopyAsync(Item);

    /// Where it is on screen, in pixels, to fly back from.
    internal RectInt32 ScreenRect => new(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);

    private async Task LoadPictureAsync(string path)
    {
        var bitmap = await Thumbnails.LargeAsync(path, Math.Min(_naturalWidth, 3840));
        if (bitmap is not null) Picture.Source = bitmap;
    }

    private void ShowNote(Note note)
    {
        PictureFrame.Visibility = Visibility.Collapsed;
        NoteScroll.Visibility = Visibility.Visible;
        NoteTitle.Text = note.Link is null ? note.Title : note.Title + note.LinkPath;
        NoteTitle.Visibility = NoteTitle.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var paragraph = new Paragraph();
        if (note.Link is { } link)
        {
            var hyperlink = new Hyperlink { NavigateUri = link };
            hyperlink.Inlines.Add(new Run { Text = link.AbsoluteUri });
            paragraph.Inlines.Add(hyperlink);
        }
        else
        {
            if (note.Code) NoteBody.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            paragraph.Inlines.Add(new Run { Text = note.Body });
        }
        NoteBody.Blocks.Add(paragraph);
        NoteDate.Text = note.DateText;
    }

    /// In the middle of the screen, each new one a little lower and to the
    /// right so none hides another, never bigger than most of the screen.
    private void Place(nint monitor, double scale, double fit)
    {
        var work = Win32.MonitorInfo(monitor).rcWork;
        double w = _naturalWidth / scale + 12, h = _naturalHeight / scale + 12;
        var shrink = Math.Min(1, Math.Min(work.Width / scale * fit / w, work.Height / scale * fit / h));
        w = Math.Max(160, w * shrink);
        h = Math.Max(120, h * shrink);
        int pw = (int)(w * scale), ph = (int)(h * scale);
        var offset = (int)(s_open * 28 * scale);
        AppWindow.MoveAndResize(new RectInt32(
            work.Left + (work.Width - pw) / 2 + offset, work.Top + (work.Height - ph) / 2 + offset, pw, ph));
    }

    /// The photo at its real size, as far as the screen allows.
    private void ActualSize()
    {
        var monitor = Win32.MonitorFromPoint(new Win32.POINT { X = AppWindow.Position.X + 1, Y = AppWindow.Position.Y + 1 }, Win32.MONITOR_DEFAULTTONEAREST);
        Place(monitor, Win32.ScaleOf(monitor), fit: 0.95);
    }

    private Windows.Foundation.Point? _pressedAt;

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        // A click brings it to the front, so it takes Escape and Ctrl+C.
        Activate();
        Win32.SetForegroundWindow(_hwnd);
        FocusSink.Focus(FocusState.Programmatic);
        // Dragged from anywhere, as a card is, once the pointer actually
        // moves: a click stays a click. Text stays selectable.
        var point = e.GetCurrentPoint(Root);
        _pressedAt = Item.Note is null && point.Properties.IsLeftButtonPressed ? point.Position : null;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_pressedAt is not { } from) return;
        var point = e.GetCurrentPoint(Root);
        if (!point.Properties.IsLeftButtonPressed) { _pressedAt = null; return; }
        if (Math.Abs(point.Position.X - from.X) + Math.Abs(point.Position.Y - from.Y) < 4) return;
        _pressedAt = null;
        Win32.DragWindow(_hwnd);
    }

    private void ShowMenu(Windows.Foundation.Point at)
    {
        var menu = new MenuFlyout();
        void Add(string text, string glyph, Action action)
        {
            var entry = new MenuFlyoutItem { Text = Loc.T(text), Icon = new FontIcon { Glyph = glyph } };
            entry.Click += (_, _) => action();
            menu.Items.Add(entry);
        }
        Add("Copy", "", CopyItem);
        if (Item.Note is null) Add("Actual size", "", ActualSize);
        Add("Open", "", () => Files.OpenFile(Item));
        menu.Items.Add(new MenuFlyoutSeparator());
        Add("Hang back", "", () => HangBackRequested?.Invoke(this));
        if (s_open > 1) Add("Hang everything back", "", () => HangEverythingBackRequested?.Invoke());
        menu.ShowAt(Root, at);
    }
}
