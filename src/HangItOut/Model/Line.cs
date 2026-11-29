namespace HangItOut.Model;

/// What hangs on the line, oldest first and newest last.
internal sealed class Line
{
    private readonly List<Pegged> _items = [];

    public IReadOnlyList<Pegged> Items => _items;

    /// Everything still hanging, not falling off.
    public IEnumerable<Pegged> Live => _items.Where(i => !i.Falling);
    public int LiveCount => _items.Count(i => !i.Falling);

    /// How many photos fit across the screen the line is on.
    public int VisibleCount { get; set; } = 8;

    /// "Keep on line": a fixed number of photos, or null for as many as fit.
    public int? KeepOnLine { get; set; }

    public int MaxItems => Math.Max(VisibleCount, KeepOnLine ?? VisibleCount);

    /// Pinned photos hang first, at the left end.
    public int PinnedLead => _items.TakeWhile(i => i.Pinned).Count();

    public event Action<Pegged>? Added;
    /// An item starts falling off; the view removes it once it has fallen.
    public event Action<Pegged>? Dropping;
    public event Action? Changed;

    public bool Contains(string path) => _items.Any(i => !i.Falling && string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));

    public void Add(Pegged item)
    {
        _items.Add(item);
        Added?.Invoke(item);
        Trim();
        Changed?.Invoke();
    }

    /// Starts an item falling off the line.
    public void Drop(Pegged item)
    {
        if (item.Falling) return;
        item.Falling = true;
        Dropping?.Invoke(item);
        Changed?.Invoke();
    }

    /// Called by the view once the fall has played.
    public void Forget(Pegged item)
    {
        _items.Remove(item);
    }

    /// When the line is full, the oldest photo that is not pinned lets go.
    public void Trim()
    {
        while (LiveCount > MaxItems)
        {
            var oldest = _items.FirstOrDefault(i => !i.Falling && !i.Pinned);
            if (oldest is null) break;
            Drop(oldest);
        }
    }
}
