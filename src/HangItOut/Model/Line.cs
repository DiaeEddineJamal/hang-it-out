using HangItOut.Services;

namespace HangItOut.Model;

/// What hangs on the line, oldest first and newest last, and what you can
/// do with it. The files never move unless you ask: the line is a view onto
/// them. Saved after every change so the line comes back as it was.
internal sealed class Line
{
    /// "Keep on line" choices besides "As many as fit".
    public static readonly int[] KeepChoices = [25, 50, 100];

    /// How many undo steps are kept.
    private const int MaxSteps = 20;

    private readonly List<Pegged> _items = [];
    private readonly List<Step> _steps = [];

    public IReadOnlyList<Pegged> Items => _items;

    /// Everything still hanging, not falling off.
    public IEnumerable<Pegged> Live => _items.Where(i => !i.Falling);
    public int LiveCount => _items.Count(i => !i.Falling);

    /// How many photos fit across the screen the line is on.
    public int VisibleCount { get; set; } = 8;

    /// "Keep on line": a fixed number of photos, or null for as many as fit.
    public int? KeepOnLine
    {
        get => KeepChoices.Contains(Settings.Current.KeepOnLine) ? Settings.Current.KeepOnLine : null;
        set
        {
            Settings.Current.KeepOnLine = value ?? 0;
            Settings.Save();
            Scroll = 0;
            Trim();
            Changed?.Invoke();
        }
    }

    public int MaxItems => Math.Max(VisibleCount, KeepOnLine ?? VisibleCount);

    /// How far the line is scrolled towards older photos, in DIPs; 0 shows
    /// the newest.
    public double Scroll { get; set; }

    /// Pinned photos hang first, at the left end, before the knot.
    public int PinnedLead => Live.TakeWhile(i => i.Pinned).Count();

    /// Selected with Shift-click: the menu, Ctrl+C, Delete and a drag act on all.
    public HashSet<Guid> Selected { get; } = [];

    /// The words of everything on the line, for searching it.
    public SearchIndex Index { get; } = new();

    private string _query = "";

    /// What is typed in the search field under the line.
    public string Query
    {
        get => _query;
        set
        {
            if (_query == value) return;
            _query = value;
            Changed?.Invoke();
        }
    }

    public bool IsSearching => SearchIndex.Words(_query).Count > 0;

    /// Lays the line out again, as when new words make a photo match.
    public void Refresh() => Changed?.Invoke();

    /// What hangs, narrowed by the search. What does not match leaves the
    /// line only while the search lasts; nothing is taken down.
    public List<Pegged> Shown
    {
        get
        {
            var words = SearchIndex.Words(_query);
            return words.Count == 0 ? Live.ToList() : Live.Where(i => Index.Matches(i, words)).ToList();
        }
    }

    public event Action<Pegged>? Added;
    /// An item starts falling off; the view removes it once it has fallen.
    public event Action<Pegged>? Dropping;
    /// Anything about the line changed: order, pins, selection, holds.
    public event Action? Changed;
    /// These were just copied: their cards say so.
    public event Action<IReadOnlyList<Pegged>>? Copied;
    /// Something could not be done.
    public event Action? Refused;

    public Pegged? Find(Guid id) => _items.FirstOrDefault(i => i.Id == id && !i.Falling);

    public bool Contains(string path) =>
        _items.Any(i => !i.Falling && string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));

    // MARK: Hanging

    public void Add(Pegged item)
    {
        if (item.Pinned) InsertLive(item, PinnedLead);
        else _items.Add(item);
        Scroll = 0;
        Added?.Invoke(item);
        // A full line lets the oldest photo fall off the far end. Only one:
        // a line hung on a wider screen keeps its length here instead of
        // losing several photos to a single capture.
        if (LiveCount > MaxItems && OldestLoose() is { } oldest) LetGo(oldest);
        Save();
        Sounds.Hang();
        Changed?.Invoke();
    }

    /// Puts back what hung last time, without any fuss.
    public void Restore(IEnumerable<(Pegged Item, LineEntry Entry)> items)
    {
        foreach (var (item, entry) in items)
        {
            item.Pinned = entry.Pinned || entry.ByHand;
            item.ByHand = entry.ByHand;
            _items.Add(item);
            Added?.Invoke(item);
        }
        KeepPinnedFirst();
        // Nothing lets go here, even on a smaller screen than last time.
        Changed?.Invoke();
    }

    /// Starts an item falling off the line.
    public void Drop(Pegged item)
    {
        if (item.Falling) return;
        item.Falling = true;
        Selected.Remove(item.Id);
        Dropping?.Invoke(item);
        Save();
        Changed?.Invoke();
    }

    /// Called by the view once the fall has played.
    public void Forget(Pegged item) => _items.Remove(item);

    /// After choosing to keep fewer on the line, the oldest photos that are
    /// not pinned let go until it fits.
    private void Trim()
    {
        while (LiveCount > MaxItems && OldestLoose() is { } oldest) LetGo(oldest);
    }

    private Pegged? OldestLoose() => _items.FirstOrDefault(i => !i.Falling && !i.Pinned && !i.Held);

    /// The oldest photo falling off a full line. A capture in the app's own
    /// folder goes to the Recycle Bin, or nothing would ever take it out of
    /// there; anything else only leaves the line. Not undone.
    private void LetGo(Pegged item)
    {
        if (AppPaths.IsOurs(item.Path)) RecycleBin.Send(item.Path);
        Drop(item);
    }

    /// Photos whose file was moved or deleted, as by a drag into a folder or
    /// onto the Recycle Bin, fall off by themselves.
    public void Prune()
    {
        foreach (var item in Live.Where(i => !File.Exists(i.Path)).ToList()) Drop(item);
    }

    // MARK: Selecting

    public void ToggleSelection(Guid id)
    {
        if (!Selected.Remove(id)) Selected.Add(id);
        Changed?.Invoke();
    }

    public void ClearSelection()
    {
        if (Selected.Count == 0) return;
        Selected.Clear();
        Changed?.Invoke();
    }

    /// What an action applies to: these, in the line's order.
    public List<Pegged> ActionItems(IEnumerable<Guid> ids)
    {
        var set = ids.ToHashSet();
        return Live.Where(i => set.Contains(i.Id)).ToList();
    }

    /// The selection, or else just this one.
    public List<Pegged> Targets(Pegged item) =>
        Selected.Contains(item.Id) && Selected.Count > 1 ? ActionItems(Selected) : [item];

    // MARK: Copying and opening

    public async void Copy(IReadOnlyList<Pegged> items)
    {
        if (items.Count == 0) return;
        if (await Clip.CopyAsync(items)) Copied?.Invoke(items);
        else Refused?.Invoke();
    }

    /// The paths, quoted as a terminal writes a file dropped on it, so they
    /// paste whole into a shell or a coding agent.
    public void CopyPath(IReadOnlyList<Pegged> items)
    {
        if (items.Count == 0) return;
        Clip.CopyText(string.Join(' ', items.Select(i => i.Path.Contains(' ') ? $"\"{i.Path}\"" : i.Path)));
        Copied?.Invoke(items);
    }

    // MARK: Taking down and putting back

    /// What the button in a card's corner does.
    public enum Corner { Discard, Hide, Unpin }

    public static Corner CornerOf(Pegged item) =>
        item.Pinned && !item.ByHand ? Corner.Unpin
        : AppPaths.IsOurs(item.Path) && !item.Pinned ? Corner.Discard
        : Corner.Hide;

    public void PressCorner(Pegged item)
    {
        if (CornerOf(item) == Corner.Unpin) Unpin([item]);
        else Discard([item]);
    }

    /// Pinned photos must be unpinned first; ones hung by hand come down.
    public static bool CanDiscard(IEnumerable<Pegged> items) => items.All(i => !i.Pinned || i.ByHand);

    /// The corner button and "Discard" or "Take down": a capture in the
    /// app's own folder goes (undoably) towards the Recycle Bin; any other
    /// file only leaves the line.
    public void Discard(IReadOnlyList<Pegged> items)
    {
        if (!CanDiscard(items)) { Refused?.Invoke(); return; }
        var step = new Step();
        foreach (var item in items)
        {
            if (AppPaths.IsOurs(item.Path) && !item.Pinned) TakeAway(item, step);
            else TakeOff(item, step);
        }
        Remember(step);
    }

    /// "Move to Recycle Bin", for a file from anywhere.
    public void Trash(IReadOnlyList<Pegged> items)
    {
        var step = new Step();
        foreach (var item in items) TakeAway(item, step);
        Remember(step);
    }

    /// "Take down everything to the left (or right)": each goes the way of
    /// its own corner button, all in one step. Pinned photos stay.
    public void TakeDown(Pegged from, bool toTheLeft) => Discard(Neighbours(from, toTheLeft));

    public List<Pegged> Neighbours(Pegged from, bool toTheLeft)
    {
        var live = Live.ToList();
        var i = live.IndexOf(from);
        if (i < 0) return [];
        var side = toTheLeft ? live.Take(i) : live.Skip(i + 1);
        return side.Where(p => !p.Pinned && !p.Held).ToList();
    }

    /// "Take everything down", from the tray: everything past the knot.
    public void TakeEverythingDown() => Discard(Live.Where(p => !p.Pinned && !p.Held).ToList());

    public void Pin(IReadOnlyList<Pegged> items)
    {
        var step = new Step();
        foreach (var item in items.Where(i => !i.Pinned))
        {
            step.Photos.Add(new TakenDown(item, LiveIndex(item), item.Pinned, PinChange: true));
            item.Pinned = true;
            Move(item, PinnedLead);
        }
        Remember(step);
        Save();
        Changed?.Invoke();
    }

    public void Unpin(IReadOnlyList<Pegged> items)
    {
        var step = new Step();
        // Each joins the front of the loose ones, so work backwards.
        foreach (var item in items.Where(i => i.Pinned && !i.ByHand).Reverse())
        {
            step.Photos.Add(new TakenDown(item, LiveIndex(item), item.Pinned, PinChange: true));
            item.Pinned = false;
            Move(item, PinnedLead);
        }
        Remember(step);
        Save();
        Changed?.Invoke();
    }

    public static bool CanSaveToDesktop(Pegged item) =>
        AppPaths.IsOurs(item.Path) || AppPaths.IsIn(item.Path, AppPaths.Desktop);

    /// A capture in the app's folder moves to the Desktop; a file already
    /// on the Desktop gets another copy there. Either way it leaves the line.
    public void SaveToDesktop(IReadOnlyList<Pegged> items)
    {
        var step = new Step();
        foreach (var item in items.Where(CanSaveToDesktop))
        {
            try
            {
                var target = AppPaths.Free(AppPaths.Desktop, Path.GetFileName(item.Path));
                var copying = !AppPaths.IsOurs(item.Path);
                if (copying) File.Copy(item.Path, target);
                else File.Move(item.Path, target);
                step.Photos.Add(new TakenDown(item, LiveIndex(item), item.Pinned,
                    MovedTo: copying ? null : target, CopiedTo: copying ? target : null));
                Drop(item);
            }
            catch (Exception e)
            {
                Log.Write($"Save to Desktop failed: {e.Message}");
                Refused?.Invoke();
            }
        }
        Remember(step);
    }

    /// Moves the file out of sight, where Ctrl+Z can still find it, and
    /// takes the card off the line.
    private void TakeAway(Pegged item, Step step)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.TakenDown);
            var staged = AppPaths.Free(AppPaths.TakenDown, Path.GetFileName(item.Path));
            File.Move(item.Path, staged);
            step.Photos.Add(new TakenDown(item, LiveIndex(item), item.Pinned, MovedTo: staged));
            Drop(item);
        }
        catch (Exception e)
        {
            Log.Write($"Could not take away {item.Path}: {e.Message}");
            Refused?.Invoke();
        }
    }

    /// Off the line; the file stays where it is.
    private void TakeOff(Pegged item, Step step)
    {
        step.Photos.Add(new TakenDown(item, LiveIndex(item), item.Pinned));
        Drop(item);
    }

    public bool CanPutBack => _steps.Count > 0;

    /// Ctrl+Z: the last step comes back, files and all, each to its place.
    public async Task<bool> PutBack()
    {
        if (_steps.Count == 0) return false;
        var step = _steps[^1];
        _steps.RemoveAt(_steps.Count - 1);
        var back = 0;
        // The last one taken down goes back first, so each finds its place.
        foreach (var photo in Enumerable.Reverse(step.Photos))
        {
            if (photo.PinChange)
            {
                if (Find(photo.Item.Id) is not { } item) continue;
                item.Pinned = photo.WasPinned;
                Move(item, photo.Index);
                back++;
                continue;
            }
            var path = photo.Item.Path;
            try
            {
                if (photo.MovedTo is { } moved && File.Exists(moved))
                {
                    if (File.Exists(path)) path = AppPaths.Free(Path.GetDirectoryName(path)!, Path.GetFileName(path));
                    File.Move(moved, path);
                }
                else if (photo.CopiedTo is { } copy && File.Exists(copy))
                {
                    File.Delete(copy);
                }
            }
            catch (Exception e)
            {
                Log.Write($"Could not put back {path}: {e.Message}");
                continue;
            }
            if (!File.Exists(path) || Contains(path)) continue;
            if (await Thumbnails.LoadAsync(path) is not { } fresh) continue;
            fresh.Pinned = photo.WasPinned;
            fresh.ByHand = photo.Item.ByHand;
            InsertLive(fresh, Math.Min(photo.Index, LiveCount));
            Added?.Invoke(fresh);
            back++;
        }
        if (back == 0) { Refused?.Invoke(); return false; }
        KeepPinnedFirst();
        Save();
        Sounds.Hang();
        Changed?.Invoke();
        return true;
    }

    private void Remember(Step step)
    {
        if (step.Photos.Count == 0) return;
        // One sound for the whole step, however many went.
        if (step.Photos.Any(p => !p.PinChange)) Sounds.LetGo();
        _steps.Add(step);
        if (_steps.Count > MaxSteps)
        {
            Forget(_steps[0]);
            _steps.RemoveAt(0);
        }
    }

    /// A step that can no longer be undone: its files go to the Recycle Bin.
    private static void Forget(Step step)
    {
        foreach (var photo in step.Photos)
        {
            if (photo.MovedTo is { } moved && AppPaths.IsIn(moved, AppPaths.TakenDown)) RecycleBin.Send(moved);
        }
    }

    /// On quit, and at launch after a crash: whatever waits for an undo
    /// goes to the Recycle Bin.
    public static void EmptyTakenDown()
    {
        if (!Directory.Exists(AppPaths.TakenDown)) return;
        foreach (var file in Directory.EnumerateFiles(AppPaths.TakenDown)) RecycleBin.Send(file);
    }

    public event Action<Pegged, Pegged>? Replaced;

    /// A new version of the same item, as after an edit or a trim, takes
    /// its place without a fall.
    public void Replace(Pegged old, Pegged fresh)
    {
        var i = _items.IndexOf(old);
        if (i < 0 || old.Falling) return;
        fresh.Pinned = old.Pinned;
        fresh.ByHand = old.ByHand;
        _items[i] = fresh;
        Selected.Remove(old.Id);
        Replaced?.Invoke(old, fresh);
        Save();
        Changed?.Invoke();
    }

    /// Items whose file changed since they were read, edited in Paint or
    /// Notepad say, are read again.
    public async Task RefreshChangedAsync()
    {
        foreach (var item in Live.ToList())
        {
            if (!File.Exists(item.Path) || File.GetLastWriteTimeUtc(item.Path) == item.Modified) continue;
            if (await Thumbnails.LoadAsync(item.Path) is { } fresh) Replace(item, fresh);
        }
    }

    // MARK: Holding

    public void SetHeld(Pegged item, bool held)
    {
        item.Held = held;
        Changed?.Invoke();
    }

    // MARK: Order

    private int LiveIndex(Pegged item) => Live.ToList().IndexOf(item);

    private void InsertLive(Pegged item, int liveIndex)
    {
        var live = Live.ToList();
        if (liveIndex < live.Count) _items.Insert(_items.IndexOf(live[liveIndex]), item);
        else _items.Add(item);
    }

    private void Move(Pegged item, int liveIndex)
    {
        _items.Remove(item);
        InsertLive(item, Math.Clamp(liveIndex, 0, LiveCount));
    }

    private void KeepPinnedFirst()
    {
        var pinned = _items.Where(i => i.Pinned).ToList();
        var rest = _items.Where(i => !i.Pinned).ToList();
        _items.Clear();
        _items.AddRange(pinned);
        _items.AddRange(rest);
    }

    public void Save()
    {
        Settings.Current.Line = Live.Select(i => new LineEntry { Path = i.Path, Pinned = i.Pinned, ByHand = i.ByHand }).ToList();
        Settings.Save();
    }

    private sealed class Step
    {
        public List<TakenDown> Photos { get; } = [];
    }

    /// A photo before an undoable action: where it hung, whether it was
    /// pinned, and where its file went.
    private sealed record TakenDown(Pegged Item, int Index, bool WasPinned, string? MovedTo = null,
                                    string? CopiedTo = null, bool PinChange = false);
}
