using HangItOut.Input;
using HangItOut.Model;
using HangItOut.Native;
using HangItOut.Services;
using HangItOut.Shell;
using HangItOut.Watchers;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using static HangItOut.Loc;

namespace HangItOut;

public partial class App : Application
{
    private Line _line = null!;
    private LineWindow _window = null!;
    private FlightWindow? _flight;
    private TrayIcon _tray = null!;
    private TrayMenuWindow? _trayMenu;
    private Shortcuts _shortcuts = null!;
    private Captures _captures = null!;
    private ClipboardWatcher _clipboard = null!;
    private SearchWindow? _search;
    private PreviewWindow? _preview;
    private readonly Dictionary<Guid, HeldWindow> _held = [];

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
        Layout.Size = Enum.TryParse<Layout.LineSize>(Settings.Current.LineSize, out var size) ? size : Layout.LineSize.Medium;

        _line = new Line();
        _window = new LineWindow(_line);
        _window.Watcher.RevealFromEdge = Settings.Current.RevealFromEdge;
        var ui = _window.DispatcherQueue;

        // A second launch hands over what it was asked: files to hang from
        // File Explorer, or just "show the line".
        MessageWindow.Shared.Add((msg, wParam, lParam) =>
        {
            if (Program.Received(msg, lParam) is not { } received) return null;
            ui.TryEnqueue(() => _ = HandleArgumentsAsync(received));
            return 1;
        });

        _tray = new TrayIcon(AppIcon.Small());
        _tray.ToggleRequested += _window.Toggle;
        _tray.MenuRequested += (x, y) =>
        {
            _trayMenu ??= new TrayMenuWindow();
            _trayMenu.ShowMenu(x, y, BuildMenu());
        };
        _shortcuts = new Shortcuts();
        _shortcuts.Pressed += which =>
        {
            if (which == Shortcut.Toggle) _window.Toggle();
            else StartSearch();
        };

        // Anything left waiting for an undo by a crash goes to the Recycle Bin.
        Line.EmptyTakenDown();

        // What hung last time comes back, quietly.
        var restored = new List<(Pegged, LineEntry)>();
        foreach (var entry in Settings.Current.Line)
        {
            if (await Thumbnails.LoadAsync(entry.Path) is { } item) restored.Add((item, entry));
        }
        _line.Restore(restored);
        _line.Changed += () => _line.Index.Update(_line.Live);
        _line.Index.Changed += () =>
        {
            if (!_line.IsSearching) return;
            _line.Refresh();
            RefreshSearchCount();
        };
        _line.Index.Update(_line.Live);

        WireWindows();

        _captures = new Captures(ui);
        _captures.Ready += (path, fresh) => _ = HangAsync(path, fresh);

        _clipboard = new ClipboardWatcher(ui) { JustCaptured = JustCaptured };
        _clipboard.Saved += path => _ = HangAsync(path, fresh: true, copied: true);

        // The real app (not a test copy) adds itself to File Explorer.
        if (Environment.GetEnvironmentVariable("HANGITOUT_DATA") is null) Integration.RegisterHangVerb();

        var argv = Environment.GetCommandLineArgs().Skip(1).ToArray();
        await HandleArgumentsAsync(argv.Where(a => a != "--show").ToArray());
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
        if (!argv.Contains("--no-welcome")) _ = WelcomeAsync();
        // Waiting, empty and out of sight, to come down the moment it is wanted.
        _window.Prepare();
        if (!_window.IsRevealed) _window.RestSoon();
    }

    private void WireWindows()
    {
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
    }

    // MARK: Arguments from a second launch

    /// "--hang <file>…" hangs files by hand, pinned, as "Hang on Hang It Out"
    /// in File Explorer does; "--show" brings the line down.
    private async Task HandleArgumentsAsync(string[] args)
    {
        if (args.Contains("--show"))
        {
            _window.Reveal(onPurpose: true);
            return;
        }
        var at = Array.IndexOf(args, "--hang");
        if (at < 0) return;
        foreach (var path in args.Skip(at + 1).Where(File.Exists)) await HangByHandAsync(path);
    }

    /// Hung by hand: pinned at the left end, and it only ever comes down. A
    /// text file is copied in as a note, so the original stays untouched.
    private async Task HangByHandAsync(string path)
    {
        if (Thumbnails.IsText(path) && !AppPaths.IsIn(path, AppPaths.Notes))
        {
            if (new FileInfo(path).Length > 1_000_000) return;
            Directory.CreateDirectory(AppPaths.Notes);
            var copy = AppPaths.Free(AppPaths.Notes, Path.GetFileName(path));
            File.Copy(path, copy);
            path = copy;
        }
        if (_line.Contains(path) || await Thumbnails.LoadAsync(path) is not { } item) return;
        item.Pinned = true;
        item.ByHand = true;
        _window.Reveal(peekFor: 2.5, onPurpose: false);
        _line.Add(item);
    }

    // MARK: Hanging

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

        if (Settings.Current.PeekOnNew && !_window.Searching) _window.Reveal(peekFor: 2.5);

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

    private bool JustCaptured(int width, int height)
    {
        _recent.RemoveAll(r => DateTime.UtcNow - r.At > TimeSpan.FromSeconds(6));
        return _recent.Any(r => r.Width == width && r.Height == height);
    }

    // MARK: Searching

    /// Brings the line down and opens the search field under it.
    private void StartSearch()
    {
        if (_search is null)
        {
            _search = new SearchWindow();
            _search.QueryChanged += q => { _line.Query = q; RefreshSearchCount(); };
            _search.Submitted += CopyFirstMatch;
            _search.Ended += EndSearch;
        }
        if (!_window.IsRevealed) _window.Reveal(onPurpose: true);
        _window.Searching = true;
        var scale = Win32.ScaleOf(_window.Monitor);
        var work = Win32.MonitorInfo(_window.Monitor).rcWork;
        _search.Show(work.Left + work.Width / 2, _window.Bottom, scale);
    }

    private void RefreshSearchCount() =>
        _search?.ShowCount(_line.Shown.Count, _line.LiveCount, _line.IsSearching);

    /// Return copies the newest photo, note or link that matches, and the
    /// line goes back up, as after picking a result in Windows Search.
    private void CopyFirstMatch()
    {
        if (!_line.IsSearching || _line.Shown.LastOrDefault() is not { } item) return;
        _line.Copy([item]);
        EndSearch(true);
    }

    /// The whole line comes back. With Escape it also goes up; after a click
    /// elsewhere it stays as it is.
    private void EndSearch(bool tuckAway)
    {
        if (!_window.Searching) return;
        _window.Searching = false;
        _line.Query = "";
        _search?.Close(hide: true);
        if (tuckAway) _window.Tuck();
    }

    // MARK: Holding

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

    // MARK: First launch

    /// Asks, once each and one at a time: may Hang It Out handle your
    /// screenshots, hang what you copy, and open when you sign in?
    private async Task WelcomeAsync()
    {
        var s = Settings.Current;
        await Task.Delay(1200);
        if (!s.HandleScreenshotsOffered)
        {
            s.HandleScreenshotsOffered = true;
            Settings.Save();
            if (await AskAsync(T("Let Hang It Out handle your screenshots?"),
                    T("Screenshots will hang on the line the instant you take them and will not pile up in your Screenshots folder. Drag one to a folder to keep it, or discard it with the cross. You can turn this off from the tray menu."),
                    T("Turn on"), T("Not now"), ""))
            {
                s.HandleScreenshots = true;
                Settings.Save();
            }
        }
        if (!s.ClipboardOffered)
        {
            s.ClipboardOffered = true;
            Settings.Save();
            if (await AskAsync(T("Hang what you copy too?"),
                    T("Images, text and links you copy can hang on the line as well: text as a note, a link with its site. They stay on this PC, and nothing is ever kept from a password manager. Change it anytime under Hang what you copy in the tray menu."),
                    T("Turn on"), T("Not now"), ""))
            {
                s.ClipboardImages = s.ClipboardText = s.ClipboardLinks = true;
                Settings.Save();
                _clipboard.Update();
            }
        }
        if (!s.LoginOffered && !Integration.OpensAtLogin)
        {
            s.LoginOffered = true;
            Settings.Save();
            if (await AskAsync(T("Open Hang It Out at sign-in?"),
                    T("Hang It Out does not open when you sign in, so after a restart the line is gone until you open it again."),
                    T("Open at sign-in"), T("Not now"), ""))
                Integration.OpensAtLogin = true;
        }
    }

    private static Task<bool> AskAsync(string heading, string message, string yes, string no, string glyph)
    {
        var done = new TaskCompletionSource<bool>();
        var dialog = new DialogWindow(heading, message, yes, no, glyph);
        dialog.Answered += answer => done.TrySetResult(answer);
        dialog.ShowCentred();
        return done.Task;
    }

    private void ChangeShortcut(Shortcut which)
    {
        var (mods, key) = Shortcuts.Get(which);
        var dialog = new DialogWindow(T("Change Shortcut"), T("Press the new shortcut") + "\n" + T("Escape cancels. Delete removes the shortcut."),
            T("Save"), T("Cancel"), "");
        _shortcuts.Suspend();
        dialog.ShortcutChosen += (m, k) => _shortcuts.Set(which, m, k);
        dialog.Closed += (_, _) => _shortcuts.Register();
        dialog.CaptureShortcut(mods, key);
        dialog.ShowCentred(440, 320);
    }

    // MARK: Size

    /// Photos and the room they take grow or shrink; each is drawn sharp
    /// again at its new size.
    private async void SetSize(Layout.LineSize size)
    {
        if (Layout.Size == size) return;
        Layout.Size = size;
        Settings.Current.LineSize = size.ToString();
        Settings.Save();
        _window.Resize();
        foreach (var item in _line.Live.ToList())
        {
            if (await Thumbnails.LoadAsync(item.Path) is { } fresh) _line.Replace(item, fresh);
        }
    }

    // MARK: The tray menu

    private IReadOnlyList<MenuEntry?> BuildMenu()
    {
        var s = Settings.Current;
        var keep = _line.KeepOnLine;
        var folders = s.ExtraFolders.Select(f => (MenuEntry?)new MenuEntry(f, () => RemoveFolder(f), true, Checkable: true)).ToList();
        if (folders.Count > 0) folders.Add(null);
        folders.Add(new MenuEntry(T("Add Folder…"), AddFolder, Glyph: ""));
        var toggle = Shortcuts.Describe((uint)s.ToggleMods, (uint)s.ToggleKey);
        var search = Shortcuts.Describe((uint)s.SearchMods, (uint)s.SearchKey);
        MenuEntry Check(string text, bool on, Action change) => new(text, () => Toggle(change), on, Checkable: true);

        return
        [
            new MenuEntry((_window.IsRevealed ? T("Hide line") : T("Show line")) + (s.ToggleKey != 0 ? "\t" + toggle : ""), _window.Toggle, Glyph: ""),
            new MenuEntry(T("Search the line") + (s.SearchKey != 0 ? "\t" + search : ""), StartSearch, Glyph: ""),
            null,
            new MenuEntry(T("Take everything down"), _line.TakeEverythingDown, Enabled: _line.Live.Any(i => !i.Pinned && !i.Held), Glyph: ""),
            new MenuEntry(T("Put back"), () => _ = _line.PutBack(), Enabled: _line.CanPutBack, Glyph: ""),
            null,
            new MenuEntry(T("Screenshots"), Glyph: "", Children:
            [
                Check(T("Handle screenshots"), s.HandleScreenshots, () => s.HandleScreenshots = !s.HandleScreenshots),
                Check(T("Copy each screenshot"), s.CopyScreenshots, () => s.CopyScreenshots = !s.CopyScreenshots),
                null,
                new MenuEntry(T("Open screenshots folder"), OpenInbox, Glyph: ""),
            ]),
            new MenuEntry(T("Hang what you copy"), Glyph: "", Children:
            [
                Check(T("Images"), s.ClipboardImages, () => s.ClipboardImages = !s.ClipboardImages),
                Check(T("Text"), s.ClipboardText, () => s.ClipboardText = !s.ClipboardText),
                Check(T("Links"), s.ClipboardLinks, () => s.ClipboardLinks = !s.ClipboardLinks),
            ]),
            new MenuEntry(T("Also watch folders"), Glyph: "", Children: folders),
            null,
            new MenuEntry(T("Keep on line"), Glyph: "", Children:
            [
                new MenuEntry(T("As many as fit"), () => _line.KeepOnLine = null, keep is null, Checkable: true),
                .. Line.KeepChoices.Select(n => (MenuEntry?)new MenuEntry(F("%d photos", n), () => _line.KeepOnLine = n, keep == n, Checkable: true)),
            ]),
            new MenuEntry(T("Size"), Glyph: "", Children:
            [
                .. new[] { (Layout.LineSize.Small, "Small"), (Layout.LineSize.Medium, "Medium"), (Layout.LineSize.Large, "Large") }
                    .Select(z => (MenuEntry?)new MenuEntry(T(z.Item2), () => SetSize(z.Item1), Layout.Size == z.Item1, Checkable: true)),
            ]),
            new MenuEntry(T("Bring the line down"), Glyph: "", Children:
            [
                Check(T("When the pointer rests at the top"), s.RevealFromEdge, () =>
                {
                    s.RevealFromEdge = !s.RevealFromEdge;
                    _window.Watcher.RevealFromEdge = s.RevealFromEdge;
                }),
                Check(T("When something new hangs"), s.PeekOnNew, () => s.PeekOnNew = !s.PeekOnNew),
                Check(T("Over full screen apps"), s.ShowOverFullScreen, () =>
                {
                    s.ShowOverFullScreen = !s.ShowOverFullScreen;
                    FullScreen.ShowLineOver = s.ShowOverFullScreen;
                }),
            ]),
            Check(T("Zoom on hover"), s.ZoomOnHover, () => s.ZoomOnHover = !s.ZoomOnHover),
            Check(T("Sounds"), s.Sounds, () => s.Sounds = !s.Sounds),
            new MenuEntry(T("Shortcut"), Glyph: "", Children:
            [
                new MenuEntry(T("Show or hide the line") + "\t" + toggle, () => ChangeShortcut(Shortcut.Toggle)),
                new MenuEntry(T("Search the line") + "\t" + search, () => ChangeShortcut(Shortcut.Search)),
            ]),
            new MenuEntry(T("Open at sign-in"), () => Integration.OpensAtLogin = !Integration.OpensAtLogin, Integration.OpensAtLogin, Checkable: true),
            null,
            new MenuEntry(T("Quit Hang It Out"), Quit, Glyph: ""),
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
        _search?.Close();
        _trayMenu?.Close();
        _captures.Dispose();
        _clipboard.Dispose();
        _shortcuts.Dispose();
        _tray.Dispose();
        _flight?.Close();
        _window.Shutdown();
        MessageWindow.Shared.Dispose();
        Exit();
    }
}
