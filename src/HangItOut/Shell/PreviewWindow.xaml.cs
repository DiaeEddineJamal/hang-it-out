using HangItOut.Model;
using HangItOut.Native;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.Media.Core;
using Windows.System;

namespace HangItOut.Shell;

/// A quick look at anything on the line, the rest of it a key press away:
/// Left and Right move along the line, Space or Escape closes.
public sealed partial class PreviewWindow : Window
{
    private IReadOnlyList<Pegged> _items = [];
    private int _index;

    public PreviewWindow()
    {
        InitializeComponent();
        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        AppIcon.Apply(AppWindow);

        void Key(VirtualKey key, Action action)
        {
            var accelerator = new KeyboardAccelerator { Key = key };
            accelerator.Invoked += (_, e) => { action(); e.Handled = true; };
            Root.KeyboardAccelerators.Add(accelerator);
        }
        Key(VirtualKey.Escape, Close);
        Key(VirtualKey.Space, Close);
        Key(VirtualKey.Left, () => Step(-1));
        Key(VirtualKey.Right, () => Step(1));
        Closed += (_, _) => Player.Source = null;
        Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated) FocusSink.Focus(FocusState.Programmatic);
#if DEBUG
            Log.Write($"Preview {e.WindowActivationState}, foreground is ours: {Win32.GetForegroundWindow() == WinRT.Interop.WindowNative.GetWindowHandle(this)}");
#endif
        };
        Root.KeyDown += (_, e) => Log.Write($"Preview key {e.Key}");
    }

    /// Opens on <paramref name="item"/>, with the whole line to move along.
    internal void Show(IReadOnlyList<Pegged> line, Pegged item)
    {
        _items = line;
        _index = Math.Max(0, line.ToList().IndexOf(item));
        var monitor = Win32.MonitorUnderCursor();
        var work = Win32.MonitorInfo(monitor).rcWork;
        int w = (int)(work.Width * 0.62), h = (int)(work.Height * 0.72);
        AppWindow.MoveAndResize(new RectInt32(work.Left + (work.Width - w) / 2, work.Top + (work.Height - h) / 2, w, h));
        ShowCurrent();
        Activate();
        // Brought to the front from a hot key, so Windows lets it take focus.
        Win32.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
        FocusSink.Focus(FocusState.Programmatic);
    }

    private void Step(int by)
    {
        if (_items.Count == 0) return;
        _index = (_index + by + _items.Count) % _items.Count;
        ShowCurrent();
    }

    private async void ShowCurrent()
    {
        var item = _items[_index];
        Caption.Text = Path.GetFileName(item.Path);
        Title = Caption.Text;
        Position.Text = _items.Count > 1 ? Loc.F("%d of %d", _index + 1, _items.Count) : "";
        Picture.Visibility = Player.Visibility = NoteScroll.Visibility = Visibility.Collapsed;
        Player.Source = null;
        Picture.Source = null;

        switch (item.Kind)
        {
            case PeggedKind.Recording:
                KindGlyph.Glyph = "";
                Player.Visibility = Visibility.Visible;
                Player.Source = MediaSource.CreateFromUri(new Uri(item.Path));
                break;
            case PeggedKind.Note or PeggedKind.Link when item.Note is { } note:
                KindGlyph.Glyph = note.Link is null ? "" : "";
                NoteScroll.Visibility = Visibility.Visible;
                NoteTitle.Text = note.Link is null ? note.Title : note.Link.Host;
                NoteTitle.Visibility = NoteTitle.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                NoteBody.Text = note.Link?.AbsoluteUri ?? note.Body;
                NoteBody.FontFamily = note.Code ? new FontFamily("Cascadia Mono, Consolas") : FontFamily.XamlAutoFontFamily;
                break;
            default:
                KindGlyph.Glyph = "";
                Picture.Visibility = Visibility.Visible;
                Picture.Source = await Thumbnails.LargeAsync(item.Path, Math.Min(item.PixelWidth, 3840));
                break;
        }
    }
}
