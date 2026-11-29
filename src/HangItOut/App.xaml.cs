using HangItOut.Model;
using HangItOut.Native;
using HangItOut.Services;
using HangItOut.Shell;
using HangItOut.Watchers;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace HangItOut;

public partial class App : Application
{
    private Line _line = null!;
    private LineWindow _window = null!;
    private FlightWindow? _flight;
    private TrayIcon _tray = null!;
    private Captures _captures = null!;
    private ClipboardWatcher _clipboard = null!;

    /// Screenshots that hung in the last few seconds, by pixel size, so a
    /// copy of the same capture on the clipboard does not hang twice.
    private readonly List<(DateTime At, int Width, int Height)> _recent = [];

    public App()
    {
        InitializeComponent();
        // The line window hides rather than closes; the app lives in the tray.
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        Settings.Load();
        FullScreen.ShowLineOver = Settings.Current.ShowOverFullScreen;

        _line = new Line();
        _window = new LineWindow(_line);
        _window.Watcher.RevealFromEdge = Settings.Current.RevealFromEdge;
        var ui = _window.DispatcherQueue;

        _tray = new TrayIcon { Menu = BuildMenu };
        _tray.ToggleRequested += _window.Toggle;

        // Anything left waiting for an undo by a crash goes to the Recycle Bin.
        Line.EmptyTakenDown();

        // What hung last time comes back, quietly.
        var restored = new List<(Pegged, LineEntry)>();
        foreach (var entry in Settings.Current.Line)
        {
            if (await Thumbnails.LoadAsync(entry.Path) is { } item) restored.Add((item, entry));
        }
        _line.Restore(restored);

        _window.HoldRequested += Hold;
        _window.HangBackRequested += item => { if (_held.TryGetValue(item.Id, out var w)) HangBack(w); };
        _window.PreviewRequested += item =>
        {
            if (_preview is null)
            {
                _preview = new PreviewWindow();
                _preview.Closed += (_, _) => _preview = null;
            }
            _preview.Show(_line.Live.ToList(), item);
        };
        _window.TrimRequested += item =>
        {
            var trim = new TrimWindow(item);
            trim.Trimmed += async (old, path) =>
            {
                if (await Thumbnails.LoadAsync(path) is not { } fresh) return;
                _line.Replace(old, fresh);
                if (AppPaths.IsOurs(old.Path)) RecycleBin.Send(old.Path);
            };
            trim.Activate();
        };
        _window.ZoomRequested += (item, card) =>
        {
            _flight ??= new FlightWindow();
            _flight.ShowZoom(item.Path, new RectInt32(card.X, card.Y, card.Width, card.Height),
                item.PixelWidth, item.PixelHeight, _window.Monitor, _window.Bottom);
        };
        _window.ZoomEnded += () => _flight?.HideZoom();

        _captures = new Captures(ui);
        _captures.Ready += (path, fresh) => _ = HangAsync(path, fresh);

        _clipboard = new ClipboardWatcher(ui) { JustCaptured = JustCaptured };
        _clipboard.Saved += path => _ = HangAsync(path, fresh: true, copied: true);

        // For development: --reveal brings the line down at start, and
        // --snapshot <file> draws it to a PNG without touching the screen.
        var argv = Environment.GetCommandLineArgs();
        if (argv.Contains("--reveal")) _window.Reveal(onPurpose: true);
#if DEBUG
        var at = Array.IndexOf(argv, "--snapshot");
        if (at >= 0 && at + 1 < argv.Length)
        {
            _window.Reveal(onPurpose: true);
            await Task.Delay(1500);
            await _window.SnapshotAsync(argv[at + 1]);
        }
#endif
    }

    /// Hangs a new file: the line comes down for a moment and the capture
    /// flies up to its place, or simply drops on.
    private async Task HangAsync(string path, bool fresh, bool copied = false)
    {
        if (_line.Contains(path)) return;
        if (await Thumbnails.LoadAsync(path) is not { } item || _line.Contains(path)) return;

        if (item.Kind == PeggedKind.Photo && fresh && !copied)
        {
            _recent.Add((DateTime.UtcNow, item.PixelWidth, item.PixelHeight));
            // "Copy each screenshot": ready to paste the moment it hangs.
            if (Settings.Current.CopyScreenshots) _ = Clip.CopyAsync(item);
        }

        if (Settings.Current.PeekOnNew) _window.Reveal(peekFor: 2.5);

        // A picture flies in from where it was on screen; text drops on.
        var monitor = Win32.MonitorUnderCursor();
        item.Flying = fresh && _window.IsRevealed && item.Kind == PeggedKind.Photo;
        _line.Add(item);
        if (item.Flying)
        {
            // Let the line lay out the new card before measuring where it goes.
            await Task.Yield();
            if (_window.TryGetCardRect(item.Id, out var to))
            {
                _flight ??= new FlightWindow();
                _flight.Fly(path, StartRect(item, monitor), to, item.Tilt, monitor, () => _window.Land(item.Id));
            }
            else
            {
                _window.Land(item.Id);
            }
        }
    }

    /// Where a capture was on screen. Windows does not record it, so: a
    /// capture the size of a monitor is that monitor; anything else was
    /// most likely dragged out ending at the pointer, so its bottom-right
    /// corner is there.
    private static RectInt32 StartRect(Pegged item, nint monitor)
    {
        int w = item.PixelWidth, h = item.PixelHeight;
        var m = Win32.MonitorInfo(monitor).rcMonitor;
        if (w == m.Width && h == m.Height) return new RectInt32(m.Left, m.Top, w, h);

        // Too big to fit: shown at most most of the monitor.
        var fit = Math.Min(1.0, Math.Min(m.Width * 0.8 / w, m.Height * 0.8 / h));
        w = (int)(w * fit);
        h = (int)(h * fit);
        Win32.GetCursorPos(out var p);
        var x = Math.Clamp(p.X - w, m.Left, m.Right - w);
        var y = Math.Clamp(p.Y - h, m.Top, m.Bottom - h);
        return new RectInt32(x, y, w, h);
    }

    // MARK: Holding

    private readonly Dictionary<Guid, HeldWindow> _held = [];
    private PreviewWindow? _preview;

    /// Takes a photo off the line to hold in front of you. The line goes
    /// up, out of the way of what you are looking at.
    private void Hold(Pegged item)
    {
        if (_held.TryGetValue(item.Id, out var open))
        {
            open.Activate();
            return;
        }
        _line.SetHeld(item, true);
        var window = new HeldWindow(item);
        window.HangBackRequested += HangBack;
        window.HangEverythingBackRequested += () => { foreach (var w in _held.Values.ToList()) HangBack(w); };
        _held[item.Id] = window;
        _window.Tuck();
        window.AppWindow.Show(false);
    }

    /// Back onto its clip: the line comes down and the photo flies home
    /// from where it was held.
    private void HangBack(HeldWindow window)
    {
        var item = window.Item;
        var from = window.ScreenRect;
        _held.Remove(item.Id);
        window.Close();
        var monitor = Win32.MonitorFromPoint(new Win32.POINT { X = from.X + from.Width / 2, Y = from.Y + from.Height / 2 }, Win32.MONITOR_DEFAULTTONEAREST);
        _window.Reveal(monitor, peekFor: 2.5, onPurpose: false);
        _line.SetHeld(item, false);
        if (item.Kind == PeggedKind.Photo && _window.IsRevealed && _window.TryGetCardRect(item.Id, out var to))
        {
            _window.HideCard(item.Id);
            _flight ??= new FlightWindow();
            _flight.Fly(item.Path, from, to, item.Tilt, _window.Monitor, () => _window.Land(item.Id));
        }
    }

    private bool JustCaptured(int width, int height)
    {
        _recent.RemoveAll(r => DateTime.UtcNow - r.At > TimeSpan.FromSeconds(6));
        return _recent.Any(r => r.Width == width && r.Height == height);
    }

    // MARK: The tray menu (a plain menu until Milestone 4 brings the Fluent one)

    private IReadOnlyList<MenuEntry?> BuildMenu()
    {
        var s = Settings.Current;
        var keep = _line.KeepOnLine;
        var folders = s.ExtraFolders.Select(f => (MenuEntry?)new MenuEntry(f, () => RemoveFolder(f), Checked: true)).ToList();
        if (folders.Count > 0) folders.Add(null);
        folders.Add(new MenuEntry("Add folder…", AddFolder));

        return
        [
            new MenuEntry(_window.IsRevealed ? "Hide line\tCtrl+Alt+T" : "Show line\tCtrl+Alt+T", _window.Toggle),
            new MenuEntry("Take everything down", _line.TakeEverythingDown, Enabled: _line.Live.Any(i => !i.Pinned && !i.Held)),
            new MenuEntry("Put back", () => _ = _line.PutBack(), Enabled: _line.CanPutBack),
            null,
            new MenuEntry("Screenshots", Children:
            [
                new MenuEntry("Handle screenshots", () => Toggle(() => s.HandleScreenshots = !s.HandleScreenshots), s.HandleScreenshots),
                new MenuEntry("Copy each screenshot", () => Toggle(() => s.CopyScreenshots = !s.CopyScreenshots), s.CopyScreenshots),
                null,
                new MenuEntry("Open screenshots folder", OpenInbox),
            ]),
            new MenuEntry("Hang what you copy", Children:
            [
                new MenuEntry("Images", () => Toggle(() => s.ClipboardImages = !s.ClipboardImages), s.ClipboardImages),
                new MenuEntry("Text", () => Toggle(() => s.ClipboardText = !s.ClipboardText), s.ClipboardText),
                new MenuEntry("Links", () => Toggle(() => s.ClipboardLinks = !s.ClipboardLinks), s.ClipboardLinks),
            ], Checked: s.ClipboardImages || s.ClipboardText || s.ClipboardLinks),
            new MenuEntry("Keep on line", Children:
            [
                new MenuEntry("As many as fit", () => _line.KeepOnLine = null, keep is null),
                .. Line.KeepChoices.Select(n => (MenuEntry?)new MenuEntry($"{n} photos", () => _line.KeepOnLine = n, keep == n)),
            ]),
            new MenuEntry("Also watch folders", Children: folders),
            new MenuEntry("Zoom on hover", () => Toggle(() => s.ZoomOnHover = !s.ZoomOnHover), s.ZoomOnHover),
            new MenuEntry("Bring the line down", Children:
            [
                new MenuEntry("When the pointer rests at the top", () => Toggle(() =>
                {
                    s.RevealFromEdge = !s.RevealFromEdge;
                    _window.Watcher.RevealFromEdge = s.RevealFromEdge;
                }), s.RevealFromEdge),
                new MenuEntry("When something new hangs", () => Toggle(() => s.PeekOnNew = !s.PeekOnNew), s.PeekOnNew),
                new MenuEntry("Over full screen apps", () => Toggle(() =>
                {
                    s.ShowOverFullScreen = !s.ShowOverFullScreen;
                    FullScreen.ShowLineOver = s.ShowOverFullScreen;
                }), s.ShowOverFullScreen),
            ]),
            null,
            new MenuEntry("Quit Hang It Out", Quit),
        ];
    }

    private void Toggle(Action change)
    {
        change();
        Settings.Save();
        _clipboard.Update();
    }

    private static void OpenInbox()
    {
        Directory.CreateDirectory(AppPaths.Inbox);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppPaths.Inbox) { UseShellExecute = true });
    }

    private async void AddFolder()
    {
        var picker = new Windows.Storage.Pickers.FolderPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, MessageWindow.Shared.Handle);
        if (await picker.PickSingleFolderAsync() is not { } folder) return;
        if (!Settings.Current.ExtraFolders.Contains(folder.Path, StringComparer.OrdinalIgnoreCase))
        {
            Settings.Current.ExtraFolders.Add(folder.Path);
            Settings.Save();
            _captures.Restart();
        }
    }

    private void RemoveFolder(string folder)
    {
        Settings.Current.ExtraFolders.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
        Settings.Save();
        _captures.Restart();
    }

    private void Quit()
    {
        // What waited for an undo goes to the Recycle Bin, still recoverable.
        Line.EmptyTakenDown();
        foreach (var w in _held.Values.ToList()) w.Close();
        _preview?.Close();
        _captures.Dispose();
        _clipboard.Dispose();
        _tray.Dispose();
        _flight?.Close();
        _window.Shutdown();
        MessageWindow.Shared.Dispose();
        Exit();
    }
}
