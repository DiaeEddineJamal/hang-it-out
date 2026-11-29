using System.Numerics;
using HangItOut.Input;
using HangItOut.Model;
using HangItOut.Native;
using HangItOut.Watchers;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;

namespace HangItOut.Shell;

/// A transparent strip along the top of a monitor that floats over every
/// app, never takes focus, and lets clicks pass through everywhere except
/// over the photos. Tucked away, it leaves no window behind.
public sealed partial class LineWindow : Window
{
    private static readonly Random s_random = new();

    /// How long the pointer is away before the line tucks back up.
    private static readonly TimeSpan RetractDelay = TimeSpan.FromSeconds(0.5);

    private readonly Line _line;
    private readonly nint _hwnd;
    private readonly Visual _stage;
    private readonly Compositor _c;
    private readonly Dictionary<Guid, CardView> _cards = [];
    private readonly DispatcherQueueTimer _awayTimer;
    private readonly DispatcherQueueTimer _breezeTimer;
    private readonly DispatcherQueueTimer _hideTimer;

    private nint _monitor;
    private int _monitorTop;
    private double _scale = 1;
    private RectInt32 _bounds;
    private double _width;

    private bool _revealed;
    /// Brought down on purpose (shortcut or tray): stays until the pointer
    /// has visited it and left, or it is put away again.
    private bool _openedOnPurpose;
    private DateTime _peekUntil;
    private bool _relayingOut;
    private readonly DispatcherQueueTimer _regionTimer;
    private DateTime _wholeStripUntil;
    private bool _wholeStrip = true;

    internal MouseWatcher Watcher { get; }
    public bool IsRevealed => _revealed;

    internal LineWindow(Line line)
    {
        InitializeComponent();
        HintText.Text = Loc.T("Take a screenshot and it will hang here");
        _line = line;
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);

        SystemBackdrop = new TransparentBackdrop();

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
        }
        AppWindow.IsShownInSwitchers = false;

        // A bare popup: no frame, so Windows draws no border line around the strip.
        var style = (long)Win32.GetWindowLongPtr(_hwnd, Win32.GWL_STYLE);
        style = (style & ~Win32.WS_FRAME_BITS) | Win32.WS_POPUP;
        Win32.SetWindowLongPtr(_hwnd, Win32.GWL_STYLE, (nint)style);
        Win32.SetWindowPos(_hwnd, 0, 0, 0, 0, 0, Win32.SWP_FRAMECHANGED_ONLY);
        TransparentBackdrop.PrepareWindow(_hwnd);

        // Never takes focus and never shows in Alt+Tab. Clicks pass through
        // wherever nothing is drawn: see ApplyRegion. (A layered,
        // click-through window would do it too, but makes every animation
        // frame several times more expensive.)
        var ex = Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);
        ex |= Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE;
        Win32.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, ex);

        ElementCompositionPreview.SetIsTranslationEnabled(Stage, true);
        _stage = ElementCompositionPreview.GetElementVisual(Stage);
        _c = _stage.Compositor;
        _stage.Properties.InsertVector3("Translation", new Vector3(0, (float)Layout.HiddenOffset, 0));

        var queue = DispatcherQueue;
        _awayTimer = queue.CreateTimer();
        _awayTimer.IsRepeating = false;
        _awayTimer.Tick += (_, _) => AwayElapsed();
        _breezeTimer = queue.CreateTimer();
        _breezeTimer.IsRepeating = false;
        _breezeTimer.Tick += (_, _) => Gust();
        _hideTimer = queue.CreateTimer();
        _hideTimer.IsRepeating = false;
        _hideTimer.Interval = TimeSpan.FromSeconds(0.3);
        _hideTimer.Tick += (_, _) => { if (!_revealed) Vanish(); };
        _restTimer = queue.CreateTimer();
        _restTimer.IsRepeating = false;
        _restTimer.Interval = TimeSpan.FromSeconds(4);
        _restTimer.Tick += (_, _) => Rest();
        _regionTimer = queue.CreateTimer();
        _regionTimer.IsRepeating = false;
        _regionTimer.Tick += (_, _) => ApplyRegion();

        Cards.PointerWheelChanged += OnWheel;
        _line.Added += OnAdded;
        _line.Dropping += OnDropping;
        _line.Changed += Relayout;
        _line.Replaced += OnReplaced;
        _line.Copied += items => { foreach (var i in items) if (_cards.TryGetValue(i.Id, out var c)) c.ShowCopied(); };
        _line.Refused += () => Win32.MessageBeep(0);
        _keys = new Input.LineKeys();
        _keys.Pressed += OnKey;
        _zoomTimer = queue.CreateTimer();
        _zoomTimer.IsRepeating = false;
        _zoomTimer.Tick += (_, _) => ShowZoom();

        // A monitor with a different scale can resize the window under us.
        AppWindow.Changed += (_, e) =>
        {
            if (e.DidSizeChange && (AppWindow.Size.Width != _bounds.Width || AppWindow.Size.Height != _bounds.Height))
                AppWindow.MoveAndResize(_bounds);
        };

        Watcher = new MouseWatcher(queue);
        Watcher.EdgeRested += monitor => { if (_line.LiveCount > 0) Reveal(monitor); };
        Watcher.PointerMoved += OnPointerMoved;
        SetUpMotion();
        FullScreen.Watch(OnFullScreen);

        PlaceOn(Win32.MonitorUnderCursor());
    }

    // MARK: Out of sight

    /// Put away, the window stays where it is with nothing in it: no pixel
    /// drawn and every click passing through. Coming down is then only an
    /// animation, with no window to bring back and redraw first.
    private void Vanish()
    {
        Win32.SetWindowRgn(_hwnd, Win32.CreateRectRgn(0, 0, 0, 0), true);
        _wholeStrip = false;
    }

    /// Ready to come down at once, put away and empty.
    internal void Prepare()
    {
        if (_revealed || AppWindow.IsVisible || FullScreen.IsActive(_monitor)) return;
        Vanish();
        AppWindow.Show(false);
        Win32.SetWindowPos(_hwnd, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 /* NOSIZE | NOMOVE | NOACTIVATE */);
    }

    /// A full-screen app, a game above all, has the screen to itself: not
    /// even an empty window of ours is left over it.
    private void OnFullScreen(bool opened)
    {
        if (_revealed) return;
        if (opened) AppWindow.Hide();
        else Prepare();
    }

    // MARK: Placement

    /// The line hangs along the top of the work area of one monitor: the
    /// one with the pointer, where you just took the screenshot.
    private void PlaceOn(nint monitor)
    {
        _monitor = monitor;
        var info = Win32.MonitorInfo(monitor);
        _scale = Win32.ScaleOf(monitor);
        _monitorTop = info.rcMonitor.Top;

        var work = info.rcWork;
        var height = (int)Math.Ceiling(Layout.PanelHeight * _scale);
        _bounds = new RectInt32(work.Left, work.Top, work.Width, height);
        _width = work.Width / _scale;
        AppWindow.MoveAndResize(_bounds);
        Relayout();
    }

    private void Relayout()
    {
        if (_relayingOut) return;
        _relayingOut = true;
        try
        {
            var width = _width;
            // A narrower screen packs the photos closer rather than letting
            // any go: only a new arrival pushes the oldest off.
            _line.VisibleCount = Layout.Fits(width);

            Stage.Width = width;
            Stage.Height = Layout.PanelHeight;
            DrawRope(width);

            // While searching, only what matches hangs, from the left as on
            // any line: no knot, no pinned end, no scroll.
            var searching = _line.IsSearching;
            var live = _line.Shown;
            var shownIds = live.Select(i => i.Id).ToHashSet();
            foreach (var card in _cards.Values) card.SetFilteredOut(searching && !shownIds.Contains(card.Item.Id));
            var pinned = searching ? 0 : _line.PinnedLead;
            var keep = _line.KeepOnLine is not null && !searching;
            if (searching) _line.Scroll = 0;
            _line.Scroll = Math.Clamp(_line.Scroll, 0, MaxScroll());
            for (var i = 0; i < live.Count; i++)
            {
                if (!_cards.TryGetValue(live[i].Id, out var card)) continue;
                var x = Layout.X(i, live.Count, width, _line.VisibleCount, _line.Scroll, pinned, keep);
                Canvas.SetLeft(card, x - card.Width / 2);
                Canvas.SetTop(card, Layout.RopeY(x, width) - Layout.PinAbove);
                Canvas.SetZIndex(card, i < pinned ? 1 : 0);
                // On a line that scrolls, photos fade out before they reach
                // an edge of the screen, and stop taking clicks.
                var fade = Math.Clamp(Math.Min(x, width - x) / 90, 0, 1);
                card.Opacity = fade;
                card.IsHitTestVisible = fade > 0.5;
            }

            // Each card shows its pin, selection and hold as they are now.
            foreach (var card in _cards.Values) card.Refresh(_line.Selected.Contains(card.Item.Id));
            PlaceKnot(width, live, pinned, keep);
            UpdateKeys();

            Hint.Visibility = _line.LiveCount == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_line.LiveCount == 0)
            {
                Hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(Hint, width / 2 - Hint.DesiredSize.Width / 2);
                Canvas.SetTop(Hint, Layout.RopeY(width / 2, width) + 34 - Hint.DesiredSize.Height / 2);
            }

            PushZone();
            // Photos glide to their new places.
            HoldWholeStrip(0.6);
#if DEBUG
            // Where each card is going, for the automated tests.
            foreach (var card in _cards.Values)
            {
                if (!card.Item.Falling && TryGetCardRect(card.Item.Id, out var r))
                    Log.Write($"Card {Path.GetFileName(card.Item.Path)} at {r.X},{r.Y},{r.Width},{r.Height}");
            }
#endif
        }
        finally
        {
            _relayingOut = false;
        }
    }

    /// How far a line kept longer than the screen can scroll towards older photos.
    private double MaxScroll() =>
        _line.KeepOnLine is null ? 0 : Math.Max(0, _line.LiveCount - _line.VisibleCount) * Layout.Spacing;

    /// The mouse wheel moves along a line that is longer than the screen.
    private void OnWheel(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (MaxScroll() <= 0) return;
        var delta = e.GetCurrentPoint(Stage).Properties.MouseWheelDelta;
        _line.Scroll = Math.Clamp(_line.Scroll + delta / 120.0 * Layout.Spacing, 0, MaxScroll());
        Relayout();
        e.Handled = true;
    }

    /// Where a card's frame is on screen, in pixels, once the line is down.
    public bool TryGetCardRect(Guid id, out RectInt32 rect)
    {
        rect = default;
        if (!_cards.TryGetValue(id, out var card)) return false;
        double left = Canvas.GetLeft(card), top = Canvas.GetTop(card) + Layout.CardTop;
        rect = new RectInt32(
            _bounds.X + (int)Math.Round(left * _scale), _bounds.Y + (int)Math.Round(top * _scale),
            (int)Math.Round(card.Width * _scale), (int)Math.Round((card.Height - Layout.CardTop) * _scale));
        return true;
    }

    /// After a change of size, the strip takes its new height.
    internal void Resize()
    {
        PlaceOn(_monitor);
        if (!_revealed) _stage.Properties.InsertVector3("Translation", new Vector3(0, (float)Layout.HiddenOffset, 0));
    }

    private readonly DispatcherQueueTimer _restTimer;

    /// Put away and left alone for a moment, the app hands the memory it is
    /// not using back to Windows. It stays reserved, so the line comes back
    /// as quickly as ever; it just is not held in RAM while nobody looks.
    private void Rest()
    {
        if (_revealed) return;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false, compacting: true);
        Win32.SetProcessWorkingSetSizeEx(Win32.GetCurrentProcess(), -1, -1, 0);
    }

    /// Called at launch, once everything has hung, to start at rest.
    internal void RestSoon() => _restTimer.Start();

    /// The monitor the line hangs on.
    internal nint Monitor => _monitor;

    /// The bottom edge of the line's strip, in screen pixels.
    internal int Bottom => _bounds.Y + _bounds.Height;

    /// The card waits hidden while its photo flies home.
    public void HideCard(Guid id)
    {
        if (_cards.TryGetValue(id, out var card)) card.HideForFlight();
    }

    public void Land(Guid id)
    {
        if (!_cards.TryGetValue(id, out var card)) return;
        HoldWholeStrip(3);
        card.Land();
    }

    // MARK: Where clicks land

    /// While anything moves, the window covers the whole strip so nothing
    /// is clipped mid-flight; clicks on empty parts are caught for that
    /// moment only.
    private void HoldWholeStrip(double seconds)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        if (until > _wholeStripUntil) _wholeStripUntil = until;
        if (!_wholeStrip)
        {
            Win32.SetWindowRgn(_hwnd, 0, true);
            _wholeStrip = true;
        }
        _regionTimer.Interval = _wholeStripUntil - DateTime.UtcNow;
        _regionTimer.Start();
    }

    /// At rest, the window is only the photos and a thin band along the
    /// rope. Everywhere else it does not exist, so clicks reach the apps
    /// underneath and nothing is drawn there.
    private void ApplyRegion()
    {
        if (!_revealed) return;
        var wait = _wholeStripUntil - DateTime.UtcNow;
        if (wait > TimeSpan.Zero)
        {
            _regionTimer.Interval = wait;
            _regionTimer.Start();
            return;
        }

        var s = _scale;
        int Px(double dip) => (int)Math.Round(dip * s);

        // The rope: its curve, a few pixels either side, shadow included.
        const int Steps = 48;
        var points = new Win32.POINT[(Steps + 1) * 2];
        for (var i = 0; i <= Steps; i++)
        {
            var x = _width * i / Steps;
            var y = Layout.RopeY(x, _width);
            points[i] = new Win32.POINT { X = Px(x), Y = Px(y - 4) };
            points[points.Length - 1 - i] = new Win32.POINT { X = Px(x), Y = Px(y + 6) };
        }
        var region = Win32.CreatePolygonRgn(points, points.Length, 1);

        // Each photo at rest, with room for its lean, its hover growth and
        // the whole of its soft shadow. Swings take the whole strip.
        foreach (var card in _cards.Values)
        {
            if (card.Item.Falling) continue;
            double left = Canvas.GetLeft(card), top = Canvas.GetTop(card);
            var side = card.Height * Math.Sin(3.5 * Math.PI / 180) + 30;
            var r = Win32.CreateRectRgn(
                Px(left - side), Px(top - 4), Px(left + card.Width + side), Px(top + card.Height + 46));
            Win32.CombineRgn(region, region, r, Win32.RGN_OR);
            Win32.DeleteObject(r);
        }

        // The hint on an empty line.
        if (Hint.Visibility == Visibility.Visible)
        {
            double left = Canvas.GetLeft(Hint), top = Canvas.GetTop(Hint);
            var r = Win32.CreateRoundRectRgn(Px(left - 4), Px(top - 4),
                Px(left + Hint.DesiredSize.Width + 4), Px(top + Hint.DesiredSize.Height + 4), Px(32), Px(32));
            Win32.CombineRgn(region, region, r, Win32.RGN_OR);
            Win32.DeleteObject(r);
        }

        // The window owns the region from here on.
        Win32.SetWindowRgn(_hwnd, region, true);
        _wholeStrip = false;
    }

    /// A thin, neutral line: a mid grey core with a faint highlight and a
    /// soft shadow, so it reads on light and dark backgrounds alike. It fades
    /// out at both ends so it seems to come from beyond the screen.
    private void DrawRope(double width)
    {
        Geometry Curve(double dy)
        {
            var top = Layout.RopeTop + dy;
            var figure = new PathFigure { StartPoint = new Point(-20, top), IsClosed = false, IsFilled = false };
            figure.Segments.Add(new QuadraticBezierSegment
            {
                Point1 = new Point(width / 2, top + 2 * Layout.Sag(width)),
                Point2 = new Point(width + 20, top),
            });
            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            return geometry;
        }

        RopeShadow.Data = Curve(1.4);
        RopeCore.Data = Curve(0);
        RopeTwist.Data = Curve(0);
        RopeShine.Data = Curve(-0.6);
        RopeShadow.Stroke ??= Faded(Windows.UI.Color.FromArgb(0x38, 0, 0, 0));
        RopeCore.Stroke ??= Faded(Windows.UI.Color.FromArgb(0xFF, 0xDD, 0xC9, 0xA3));
        RopeTwist.Stroke ??= Faded(Windows.UI.Color.FromArgb(0x8C, 0x8E, 0x76, 0x4E));
        RopeShine.Stroke ??= Faded(Windows.UI.Color.FromArgb(0x8C, 0xFF, 0xF8, 0xEA));
    }

    private static LinearGradientBrush Faded(Windows.UI.Color color)
    {
        var clear = Windows.UI.Color.FromArgb(0, color.R, color.G, color.B);
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
        brush.GradientStops.Add(new GradientStop { Color = clear, Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = color, Offset = 0.015 });
        brush.GradientStops.Add(new GradientStop { Color = color, Offset = 0.985 });
        brush.GradientStops.Add(new GradientStop { Color = clear, Offset = 1 });
        return brush;
    }

    /// Tells the mouse watcher, in screen pixels, where the line's zone and
    /// each photo are. The zone runs from the lowest point up to the top of
    /// the monitor, so moving up never hides the line.
    private void PushZone()
    {
        var zone = new Win32.RECT
        {
            Left = _bounds.X,
            Top = _monitorTop,
            Right = _bounds.X + _bounds.Width,
            Bottom = _bounds.Y + _bounds.Height,
        };
        var rects = new List<Win32.RECT>(_cards.Count);
        foreach (var card in _cards.Values)
        {
            if (card.Item.Falling) continue;
            double left = Canvas.GetLeft(card) - 4, top = Canvas.GetTop(card) - 4;
            rects.Add(new Win32.RECT
            {
                Left = _bounds.X + (int)(left * _scale),
                Top = _bounds.Y + (int)(top * _scale),
                Right = _bounds.X + (int)((left + card.Width + 8) * _scale),
                Bottom = _bounds.Y + (int)((top + card.Height + 8) * _scale),
            });
        }
        Watcher.SetZone(zone, [.. rects]);
    }

    // MARK: What hangs

    private void OnAdded(Pegged item)
    {
        var card = new CardView(item, () => _revealed);
        ElementCompositionPreview.SetIsTranslationEnabled(card, true);
        Wire(card);
        _cards[item.Id] = card;
        Cards.Children.Add(card);
        Relayout();
        if (item.Flying && _revealed)
        {
            card.HideForFlight();
        }
        else
        {
            item.Flying = false;
            card.Arrive(animate: _revealed);
        }
        // The drop and its swing, until it has nearly settled.
        if (_revealed) HoldWholeStrip(3);
    }

    private void OnDropping(Pegged item)
    {
        if (!_cards.TryGetValue(item.Id, out var card)) return;
        void Gone()
        {
            Cards.Children.Remove(card);
            _cards.Remove(item.Id);
            _line.Forget(item);
        }
        if (_revealed)
        {
            HoldWholeStrip(0.6);
            card.Fall(Gone);
        }
        else
        {
            Gone();
        }
    }

    // MARK: Coming down and going up

    /// Brings the line down. <paramref name="peekFor"/> keeps it down that
    /// long even with the pointer elsewhere, as when something new hangs.
    /// Unless brought down on purpose, it stays away from a monitor showing
    /// a full-screen app.
    public void Reveal(nint monitor = 0, double peekFor = 0, bool onPurpose = false)
    {
        if (monitor == 0) monitor = _revealed ? _monitor : Win32.MonitorUnderCursor();
        if (!onPurpose && !_revealed && FullScreen.BlocksLine(monitor)) return;

        if (onPurpose) _openedOnPurpose = true;
        if (peekFor > 0) _peekUntil = DateTime.UtcNow.AddSeconds(peekFor);
        _hideTimer.Stop();

        if (!_revealed)
        {
            _restTimer.Stop();
            Log.Write($"Reveal peek={peekFor} onPurpose={onPurpose}");
#if DEBUG
            // How long until the first frame reaches the screen.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            void FirstFrame(object? s, object e)
            {
                Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= FirstFrame;
                Log.Write($"First frame after reveal: {clock.Elapsed.TotalMilliseconds:N0} ms");
            }
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += FirstFrame;
#endif
            _revealed = true;
            if (monitor != _monitor || !AppWindow.IsVisible) PlaceOn(monitor);
            // The landing and its swing, all of it drawn.
            HoldWholeStrip(1.8);
            if (!AppWindow.IsVisible) AppWindow.Show(false);
            // Other always-on-top windows may have come along since; the line
            // goes back in front of them each time it comes down.
            Win32.SetWindowPos(_hwnd, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 /* NOSIZE | NOMOVE | NOACTIVATE */);
            // Lowered out from under the top edge.
            Lower();
            Watcher.Revealed = true;
            ScheduleGust();
            // It always comes down showing the newest, and anything edited
            // elsewhere since shows its new version.
            _line.Scroll = 0;
            _ = _line.RefreshChangedAsync();
        }
        ScheduleAway();
    }

    public void Tuck()
    {
        if (!_revealed) return;
        Log.Write("Tuck");
        _revealed = false;
        // Tucked away by any means, a selection, the keys and a zoom end with it.
        _line.Selected.Clear();
        _inside = false;
        _hovered = null;
        _havePointer = false;
        UpdateNeighbours();
        HideZoom();
        UpdateKeys();
        _openedOnPurpose = false;
        _peekUntil = default;
        Watcher.Revealed = false;
        _awayTimer.Stop();
        _breezeTimer.Stop();
        // Nothing clipped on the way up.
        _regionTimer.Stop();
        Win32.SetWindowRgn(_hwnd, 0, true);
        _wholeStrip = true;
        Raise();
        _hideTimer.Start();
        _restTimer.Start();
    }

    public void Toggle()
    {
        if (_revealed) Tuck();
        else Reveal(onPurpose: true);
    }

    private void OnPointerMoved(bool inside, bool overPhoto)
    {
        if (!_revealed) return;
        _inside = inside;
        UpdateKeys();
        if (inside)
        {
            _openedOnPurpose = false;
            _awayTimer.Stop();
        }
        else
        {
            HideZoom();
            ScheduleAway();
        }
    }

    private void ScheduleAway()
    {
        if (!_revealed || _openedOnPurpose) return;
        var wait = _peekUntil - DateTime.UtcNow;
        _awayTimer.Interval = wait > RetractDelay ? wait : RetractDelay;
        _awayTimer.Start();
    }

    private void AwayElapsed()
    {
        if (!_revealed || _openedOnPurpose) return;
        // Leaving the zone schedules this again.
        if (Watcher.PointerInZone()) return;
        // A menu or a drag reaches past the line, so the line waits for it.
        if (Busy)
        {
            ScheduleAway();
            return;
        }
        if (DateTime.UtcNow < _peekUntil)
        {
            ScheduleAway();
            return;
        }
        Tuck();
    }

    // MARK: The breeze

    /// Every so often a gust sways the photos, only while the line is down.
    private void ScheduleGust()
    {
        _breezeTimer.Interval = TimeSpan.FromSeconds(7 + s_random.NextDouble() * 9);
        _breezeTimer.Start();
    }

    private void Gust()
    {
        if (!_revealed) return;
        // Nothing clipped while the photos sway and settle.
        HoldWholeStrip(5.5);
        foreach (var card in _cards.Values) card.Breeze();
        ScheduleGust();
    }

    /// Development only: the line drawn to a PNG file, without looking at
    /// the screen. Compositor effects (shadows, swing) are not included.
    public async Task SnapshotAsync(string path)
    {
        var rtb = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
        await rtb.RenderAsync(Stage);
        var pixels = await rtb.GetPixelsAsync();
        using var file = new FileStream(path, FileMode.Create);
        using var stream = file.AsRandomAccessStream();
        var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(
            Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream);
        var dpi = 96 * _scale;
        encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
            (uint)rtb.PixelWidth, (uint)rtb.PixelHeight, dpi, dpi,
            System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(pixels));
        await encoder.FlushAsync();
    }

    public void Shutdown()
    {
        _keys.Dispose();
        Watcher.Dispose();
        FullScreen.StopWatching();
        Close();
    }
}
