using HangItOut.Input;
using HangItOut.Model;
using HangItOut.Native;
using HangItOut.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;

namespace HangItOut.Shell;

/// What the hand does on the line: clicks, presses, drags, the menu, the
/// borrowed keys and the knot.
public sealed partial class LineWindow
{
    private readonly LineKeys _keys;
    private readonly DispatcherQueueTimer _zoomTimer;
    private CardView? _hovered;
    private bool _inside;
    private bool _menuOpen;
    private bool _dragging;
    private bool _neighboursPending;

    /// Something reaches past the line, so it waits before tucking away.
    private bool Busy => _menuOpen || _dragging || Searching;

    /// The search field under the line is open: the line stays down.
    internal bool Searching { get; set; }

    internal event Action<Pegged>? HoldRequested;
    internal event Action<Pegged>? HangBackRequested;
    internal event Action<Pegged>? PreviewRequested;
    internal event Action<Pegged>? TrimRequested;
    internal event Action<Pegged, RectInt>? ZoomRequested;
    internal event Action? ZoomEnded;

    private void Wire(CardView card)
    {
        card.Clicked += OnClicked;
        card.DoubleClicked += c => Files.Open(c.Item);
        card.LongPressed += OnLongPressed;
        card.CornerPressed += c =>
        {
            Log.Write($"Corner {Path.GetFileName(c.Item.Path)}: {Line.CornerOf(c.Item)}");
            _line.PressCorner(c.Item);
        };
        card.MenuRequested += ShowMenu;
        card.HoverChanged += OnHover;
        card.DragItems = c => _line.Targets(c.Item);
        card.PointerVelocityX = () => _havePointer && Environment.TickCount64 - _lastPointerTicks < 120 ? _pointerVx : 0;
        card.PointerStillOver = c =>
        {
            if (!_revealed || c.Item.Falling) return false;
            var left = Canvas.GetLeft(c);
            var top = Canvas.GetTop(c);
            Win32.GetCursorPos(out var p);
            double x = (p.X - _bounds.X) / _scale, y = (p.Y - _bounds.Y) / _scale;
            return x >= left && x < left + c.Width && y >= top && y < top + c.Height;
        };
        card.DragBegan += c =>
        {
            Log.Write($"Drag began: {Path.GetFileName(c.Item.Path)}");
            _dragging = true;
            HideZoom();
        };
        card.DragEnded += (c, result) =>
        {
            Log.Write($"Drag ended: {Path.GetFileName(c.Item.Path)} → {result}");
            _dragging = false;
            // Moved into a folder or onto the Recycle Bin: it has left. File
            // Explorer moves the file after the drop has ended and may report
            // no effect at all, so look again a little later too.
            if (result != DataPackageOperation.Copy) PruneSoon();
            ScheduleAway();
        };
    }

    private async void PruneSoon()
    {
        foreach (var wait in new[] { 0, 400, 1200, 3000 })
        {
            await Task.Delay(wait);
            _line.Prune();
        }
    }

    private void OnReplaced(Pegged old, Pegged fresh)
    {
        if (!_cards.Remove(old.Id, out var card)) return;
        Cards.Children.Remove(card);
        var replacement = new CardView(fresh, () => _revealed);
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(replacement, true);
        Wire(replacement);
        _cards[fresh.Id] = replacement;
        Cards.Children.Add(replacement);
        replacement.Arrive(animate: false);
    }

    private void OnClicked(CardView card, bool shift)
    {
        var item = card.Item;
        // A held photo's trace: a click brings it back.
        if (item.Held)
        {
            HangBackRequested?.Invoke(item);
            return;
        }
        if (shift)
        {
            _line.ToggleSelection(item.Id);
            return;
        }
        // A plain click on a line with a selection only clears it.
        if (_line.Selected.Count > 0)
        {
            _line.ClearSelection();
            return;
        }
        _line.Copy([item]);
    }

    /// Press and hold: a picture opens to mark up, a note to edit, and a
    /// recording to trim.
    private void OnLongPressed(CardView card)
    {
        var item = card.Item;
        if (item.Kind == PeggedKind.Recording) TrimRequested?.Invoke(item);
        else Files.Edit(item);
    }

    private void OnHover(CardView card, bool on)
    {
        if (on) _hovered = card;
        else if (_hovered == card) _hovered = null;
        UpdateKeys();
        // Moving from one photo to the next leaves one and enters the other:
        // the neighbours move once, for where the pointer ended up.
        if (!_neighboursPending)
        {
            _neighboursPending = true;
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => { _neighboursPending = false; UpdateNeighbours(); });
        }
        // Zoom on hover: after a short rest, so sweeping along the line does
        // not set it off; moving to the next card follows at once.
        _zoomTimer.Stop();
        if (!Settings.Current.ZoomOnHover || _dragging || _menuOpen) return;
        if (on && card.Item.Kind == PeggedKind.Photo && !card.Item.Held)
        {
            _zoomTimer.Interval = TimeSpan.FromSeconds(_zoomShown ? 0.01 : 0.35);
            _zoomTimer.Start();
        }
        else if (!on)
        {
            _zoomTimer.Interval = TimeSpan.FromSeconds(0.15);
            _zoomTimer.Start();
        }
    }

    private bool _zoomShown;

    private void ShowZoom()
    {
        if (_hovered is not { Item.Kind: PeggedKind.Photo } card || !TryGetCardRect(card.Item.Id, out var rect))
        {
            HideZoom();
            return;
        }
        _zoomShown = true;
        ZoomRequested?.Invoke(card.Item, new RectInt(rect.X, rect.Y, rect.Width, rect.Height));
    }

    private void HideZoom()
    {
        _zoomTimer.Stop();
        if (!_zoomShown) return;
        _zoomShown = false;
        ZoomEnded?.Invoke();
    }

    // MARK: Keys

    /// Borrows exactly the keys that mean something where the pointer is.
    private void UpdateKeys()
    {
        var keys = new HashSet<LineKey>();
        if (_revealed && !_menuOpen)
        {
            if (_hovered is { Item.Held: false })
            {
                keys.Add(LineKey.Space);
                keys.Add(LineKey.Delete);
            }
            if (_inside && _line.Selected.Count > 0)
            {
                keys.Add(LineKey.Copy);
                keys.Add(LineKey.Delete);
                keys.Add(LineKey.Escape);
            }
            if (_inside && _line.CanPutBack) keys.Add(LineKey.Undo);
        }
        _keys.Hold(keys);
    }

    private async void OnKey(LineKey key)
    {
        var selection = _line.ActionItems(_line.Selected);
        Log.Write($"Key {key}: selection {selection.Count}, hovered {(_hovered is null ? "none" : Path.GetFileName(_hovered.Item.Path))}");
        switch (key)
        {
            case LineKey.Space when _hovered is { } card:
                PreviewRequested?.Invoke(card.Item);
                break;
            case LineKey.Delete when selection.Count > 0:
                _line.Discard(selection);
                break;
            case LineKey.Delete when _hovered is { } card:
                _line.PressCorner(card.Item);
                break;
            case LineKey.Copy when selection.Count > 0:
                _line.Copy(selection);
                break;
            case LineKey.Escape:
                _line.ClearSelection();
                break;
            case LineKey.Undo:
                await _line.PutBack();
                break;
        }
        UpdateKeys();
    }

    // MARK: The knot

    /// Halfway between the last pinned photo and the next one.
    private void PlaceKnot(double width, List<Pegged> live, int pinned, bool keep)
    {
        if (pinned == 0)
        {
            Knot.Visibility = Visibility.Collapsed;
            return;
        }
        double X(int i) => Layout.X(i, live.Count, width, _line.VisibleCount, _line.Scroll, pinned, keep);
        var last = X(pinned - 1);
        var next = pinned < live.Count ? X(pinned) : last + Layout.Spacing;
        var x = (last + next) / 2;
        Canvas.SetLeft(Knot, x - 3.5);
        Canvas.SetTop(Knot, Layout.RopeY(x, width) - 2.25);
        Knot.Visibility = Visibility.Visible;
    }

    // MARK: The menu

    private void ShowMenu(CardView card, Point at)
    {
        var item = card.Item;
        if (item.Held) return;
        var group = _line.Selected.Contains(item.Id) && _line.Selected.Count > 1;
        if (!group) _line.ClearSelection();
        // The menu captures what it acts on when it opens: photos arriving
        // meanwhile never become part of an action by accident.
        var targets = group ? _line.ActionItems(_line.Selected) : [item];

        var menu = new MenuFlyout { ShouldConstrainToRootBounds = false, Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        void Add(string text, string glyph, Action action, bool enabled = true)
        {
            var entry = new MenuFlyoutItem { Text = Loc.T(text), Icon = new FontIcon { Glyph = glyph }, IsEnabled = enabled };
            entry.Click += (_, _) => action();
            menu.Items.Add(entry);
        }
        void Separate() => menu.Items.Add(new MenuFlyoutSeparator());

        if (group)
        {
            menu.Items.Add(new MenuFlyoutItem { Text = Loc.F("%d selected", targets.Count), IsEnabled = false });
            Separate();
        }
        Add("Copy", "", () => _line.Copy(targets));
        Add(group ? "Copy paths" : "Copy path", "", () => _line.CopyPath(targets));
        Add("Open", "", () => { foreach (var t in targets) Files.OpenFile(t); });
        if (!group && item.Note?.Link is not null) Add("Open link", "", () => Files.Open(item));
        if (!group)
        {
            Add("Preview", "", () => PreviewRequested?.Invoke(item));
            if (item.Kind != PeggedKind.Recording) Add("Hold", "", () => HoldRequested?.Invoke(item));
            if (item.Kind == PeggedKind.Photo) Add("Mark up", "", () => Files.Edit(item));
            if (item.Kind == PeggedKind.Recording) Add("Trim", "", () => TrimRequested?.Invoke(item));
        }
        Add("Show in File Explorer", "", () => Files.ShowInExplorer(targets));
        Separate();
        Add("Share…", "", () => Files.Share(targets, _hwnd));
        Separate();

        if (targets.Any(t => !t.Pinned)) Add("Pin", "", () => _line.Pin(targets.Where(t => !t.Pinned).ToList()));
        if (targets.Any(t => t.Pinned && !t.ByHand)) Add("Unpin", "", () => _line.Unpin(targets.Where(t => t.Pinned && !t.ByHand).ToList()));
        var canSave = targets.Any(Line.CanSaveToDesktop);
        Add(canSave ? "Save to Desktop" : "Save to Desktop (inbox or Desktop only)", "",
            () => _line.SaveToDesktop(targets), canSave);
        Separate();

        if (group)
        {
            var ours = targets.All(t => !t.Pinned && AppPaths.IsOurs(t.Path));
            Add(ours ? "Discard" : "Take down", ours ? "" : "", () => _line.Discard(targets), Line.CanDiscard(targets));
        }
        else if (item.Pinned)
        {
            // A pinned photo never goes to the Recycle Bin from here.
            if (item.ByHand) Add("Take down", "", () => _line.Discard(targets));
        }
        else if (AppPaths.IsOurs(item.Path))
        {
            Add("Discard", "", () => _line.Discard(targets));
        }
        else
        {
            Add("Take down", "", () => _line.Discard(targets));
            Add("Move to Recycle Bin", "", () => _line.Trash(targets));
        }
        if (!group)
        {
            Add("Take down everything to the left", "", () => _line.TakeDown(item, true), _line.Neighbours(item, true).Count > 0);
            Add("Take down everything to the right", "", () => _line.TakeDown(item, false), _line.Neighbours(item, false).Count > 0);
        }

        _menuOpen = true;
        HideZoom();
        UpdateKeys();
        HoldWholeStrip(0.3);
        menu.Closed += (_, _) =>
        {
            _menuOpen = false;
            UpdateKeys();
            ScheduleAway();
        };
        menu.ShowAt(card, new FlyoutShowOptions { Position = at, ShowMode = FlyoutShowMode.Standard });
    }
}

/// A rectangle in screen pixels.
internal readonly record struct RectInt(int X, int Y, int Width, int Height);
