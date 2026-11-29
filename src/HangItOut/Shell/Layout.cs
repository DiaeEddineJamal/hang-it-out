namespace HangItOut.Shell;

/// Where everything hangs, in device-independent pixels. Ported from the
/// original's Layout so the line has the same proportions.
internal static class Layout
{
    public enum LineSize { Small, Medium, Large }

    public static LineSize Size { get; set; } = LineSize.Medium;

    /// The clip, the rope and the glass frame keep their size; the photos
    /// and the room they take grow or shrink.
    public static double Scale => Size switch
    {
        LineSize.Small => 0.8,
        LineSize.Large => 1.35,
        _ => 1.0,
    };

    public static double PhotoMaxHeight => Math.Round(104 * Scale);
    public static double CardWidth => Math.Round(150 * Scale);
    public static double Spacing => CardWidth + 24;
    public static double PanelHeight => PhotoMaxHeight + 106;

    public const double RopeTop = 10;
    /// How far above the rope the top of a clip sits.
    public const double PinAbove = 9.5;

    public const double ClipWidth = 9;
    public const double ClipHeight = 26;
    /// The card tucks this far up under its clip.
    public const double ClipOverlap = 12;
    public const double CardTop = ClipHeight - ClipOverlap;

    public const double FrameRadius = 16;
    public const double FrameInset = 4;

    /// How far the whole line rises out of sight when tucked away.
    public static double HiddenOffset => -(PanelHeight + 12);

    /// The rope hangs as a parabola from edge to edge of the screen.
    public static double Sag(double width) => Math.Min(30, width * 0.018);

    public static double RopeY(double x, double width)
    {
        if (width <= 0) return RopeTop;
        var f = x / width;
        return RopeTop + 4 * Sag(width) * f * (1 - f);
    }

    /// How many photos fit side by side, as on the original: never fewer
    /// than three, never more than twelve.
    public static int Fits(double width) => Math.Clamp((int)((width - 200) / Spacing), 3, 12);

    public static bool AnchorsPinned(int pinned, int visible) => pinned > 0 && pinned < visible - 1;

    /// The centre of the photo at <paramref name="index"/>. Photos hang
    /// <see cref="Spacing"/> apart, centred. With "keep on line" set and more
    /// photos than fit, the newest stays where the last one would hang on a
    /// full line and <paramref name="scroll"/> brings older ones in from the
    /// left; otherwise they move closer together so none is past the edge.
    public static double X(int index, int count, double width, int visible, double scroll,
                           int pinned, bool keepOnLine)
    {
        if (keepOnLine && count > visible)
        {
            var newest = width / 2 + (visible - 1) * Spacing / 2;
            if (AnchorsPinned(pinned, visible) && index < pinned)
                return newest - (visible - 1 - index) * Spacing;
            return newest - (count - 1 - index) * Spacing + scroll;
        }
        double gaps = Math.Max(count - 1, 0);
        var step = gaps > 0 ? Math.Min(Spacing, Math.Max(0, width - 200) / gaps) : Spacing;
        return width / 2 - gaps * step / 2 + index * step;
    }

    /// The photo fits inside the card keeping its proportions, so the frame
    /// hugs it whether the screenshot is wide or tall.
    public static (double W, double H) PhotoSize(double pixelWidth, double pixelHeight)
    {
        double maxW = CardWidth - 14, maxH = PhotoMaxHeight;
        if (pixelWidth <= 0 || pixelHeight <= 0) return (maxW, maxH);
        var s = Math.Min(maxW / pixelWidth, maxH / pixelHeight);
        return (Math.Round(pixelWidth * s), Math.Round(pixelHeight * s));
    }

    public static (double W, double H) CardSize(double pixelWidth, double pixelHeight)
    {
        var (w, h) = PhotoSize(pixelWidth, pixelHeight);
        return (w + FrameInset * 2, h + FrameInset * 2);
    }
}
