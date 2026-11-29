using HangItOut.Services;

namespace HangItOut.Model;

/// What hangs on the line, oldest first and newest last, and what you can
/// do with it. Saved after every change so the line comes back as it was.
internal sealed class Line
{
    /// "Keep on line" choices besides "As many as fit".
    public static readonly int[] KeepChoices = [25, 50, 100];

    private readonly List<Pegged> _items = [];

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

    /// Pinned photos hang first, at the left end.
    public int PinnedLead => _items.TakeWhile(i => i.Pinned).Count();

    public event Action<Pegged>? Added;
    /// An item starts falling off; the view removes it once it has fallen.
    public event Action<Pegged>? Dropping;
    public event Action? Changed;

    public bool Contains(string path) =>
        _items.Any(i => !i.Falling && string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));

    public void Add(Pegged item)
    {
        _items.Add(item);
        Scroll = 0;
        Added?.Invoke(item);
        // A full line lets the oldest photo fall off the far end. Only one:
        // a line hung on a wider screen keeps its length here instead of
        // losing several photos to a single capture.
        if (LiveCount > MaxItems && OldestLoose() is { } oldest) LetGo(oldest);
        Save();
        Changed?.Invoke();
    }

    /// Puts back what hung last time, without any fuss.
    public void Restore(IEnumerable<(Pegged Item, bool Pinned)> items)
    {
        foreach (var (item, pinned) in items)
        {
            item.Pinned = pinned;
            _items.Add(item);
            Added?.Invoke(item);
        }
        // Nothing lets go here, even on a smaller screen than last time.
        Changed?.Invoke();
    }

    /// Starts an item falling off the line.
    public void Drop(Pegged item)
    {
        if (item.Falling) return;
        item.Falling = true;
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

    private Pegged? OldestLoose() => _items.FirstOrDefault(i => !i.Falling && !i.Pinned);

    /// A capture in the app's own folder goes to the Recycle Bin, where it
    /// can still be found; anything else only leaves the line.
    private void LetGo(Pegged item)
    {
        if (AppPaths.IsOurs(item.Path)) RecycleBin.Send(item.Path);
        Drop(item);
    }

    public void Save()
    {
        Settings.Current.Line = Live.Select(i => new LineEntry { Path = i.Path, Pinned = i.Pinned }).ToList();
        Settings.Save();
    }
}
