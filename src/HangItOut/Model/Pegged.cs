using Microsoft.UI.Xaml.Media.Imaging;

namespace HangItOut.Model;

internal enum PeggedKind { Photo, Recording, Note, Link }

/// One thing hanging on the line. The file never moves; the line is only a
/// view onto it.
internal sealed class Pegged
{
    private static readonly Random s_random = new();

    public Guid Id { get; } = Guid.NewGuid();
    public required string Path { get; init; }
    public PeggedKind Kind { get; init; }

    /// A slight lean of its own, so the line looks hung by hand.
    public double Tilt { get; } = s_random.NextDouble() * 5 - 2.5;

    /// The picture's size in pixels, which sets the card's proportions.
    public int PixelWidth { get; set; }
    public int PixelHeight { get; set; }
    public BitmapImage? Thumb { get; set; }

    /// Copied text and links: what the card shows.
    public Note? Note { get; set; }

    /// Pinned: stays on the line, left of the knot, never pushed off.
    public bool Pinned { get; set; }

    /// On its way off the line; it no longer counts.
    public bool Falling { get; set; }

    /// Still flying in from where it was captured; the card waits hidden.
    public bool Flying { get; set; }

    public bool IsText => Kind is PeggedKind.Note or PeggedKind.Link;
}
