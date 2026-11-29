using System.Numerics;
using HangItOut.Native;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace HangItOut.Shell;

/// The capture lifting off the screen and flying up to the line. It turns
/// into the hanging card on the way: it shrinks, rounds its corners, tilts
/// into place and grows its glass frame, so there is nothing left to change
/// when it lands. Drawn in a see-through window over the whole monitor that
/// clicks pass straight through, shown only while something flies.
public sealed partial class FlightWindow : Window
{
    public const double Duration = 0.65;
    /// How high the gentle arc rises halfway, in DIPs.
    private const float Arc = 30;

    private readonly nint _hwnd;
    private readonly Compositor _c;
    private readonly ContainerVisual _root;
    private int _flying;

    public FlightWindow()
    {
        InitializeComponent();
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        SystemBackdrop = new TransparentBackdrop();

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsAlwaysOnTop = true;
        }
        AppWindow.IsShownInSwitchers = false;

        var style = (long)Win32.GetWindowLongPtr(_hwnd, Win32.GWL_STYLE);
        Win32.SetWindowLongPtr(_hwnd, Win32.GWL_STYLE, (nint)((style & ~Win32.WS_FRAME_BITS) | Win32.WS_POPUP));
        Win32.SetWindowPos(_hwnd, 0, 0, 0, 0, 0, Win32.SWP_FRAMECHANGED_ONLY);
        TransparentBackdrop.PrepareWindow(_hwnd);

        PassClicksThrough();

        var host = ElementCompositionPreview.GetElementVisual(Stage);
        _c = host.Compositor;
        _root = _c.CreateContainerVisual();
        ElementCompositionPreview.SetElementChildVisual(Stage, _root);
    }

    /// Clicks go straight through, everywhere. It only shows for a flight
    /// or a zoom, so the cost of a layered window is brief. Applied again
    /// each time it shows: showing a window can reset its styles.
    private void PassClicksThrough()
    {
        var ex = Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);
        var wanted = ex | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT;
        if (wanted != ex) Win32.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, wanted);
        Win32.SetLayeredWindowAttributes(_hwnd, 0, 255, Win32.LWA_ALPHA);
    }

    private void ShowOnTop()
    {
        AppWindow.Show(false);
        PassClicksThrough();
        Win32.SetWindowPos(_hwnd, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
#if DEBUG
        Log.Write($"Overlay shown, exstyle {Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE):X}");
#endif
    }

    /// Flies a picture from <paramref name="from"/> to the card frame at
    /// <paramref name="to"/>, both in screen pixels on <paramref name="monitor"/>.
    public void Fly(string path, RectInt32 from, RectInt32 to, double tilt, nint monitor, Action landed)
    {
        var info = Win32.MonitorInfo(monitor);
        var m = info.rcMonitor;
        var scale = Win32.ScaleOf(monitor);
        if (_flying == 0)
        {
            // A zoom showing moves with the window: it is hidden for the flight.
            if (_zoomShown) HideZoom();
            AppWindow.MoveAndResize(new RectInt32(m.Left, m.Top, m.Width, m.Height));
        }

        // Everything below is in DIPs relative to the monitor.
        Vector2 Dip(int x, int y) => new((float)((x - m.Left) / scale), (float)((y - m.Top) / scale));
        var start = Dip(from.X, from.Y);
        var startSize = new Vector2((float)(from.Width / scale), (float)(from.Height / scale));
        var end = Dip(to.X, to.Y);
        var size = new Vector2((float)(to.Width / scale), (float)(to.Height / scale));
        var inset = (float)Layout.FrameInset;

        Stream file;
        try
        {
            file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (IOException)
        {
            landed();
            return;
        }
        var surface = LoadedImageSurface.StartLoadFromStream(
            file.AsRandomAccessStream(), new Windows.Foundation.Size(from.Width, from.Height));
        surface.LoadCompleted += (_, e) =>
        {
            file.Dispose();
            if (e.Status != LoadedImageSourceLoadStatus.Success)
            {
                surface.Dispose();
                landed();
                return;
            }
            Launch(surface, start, startSize, end, size, inset, (float)tilt, landed);
        };
    }

    private void Launch(LoadedImageSurface surface, Vector2 start, Vector2 startSize, Vector2 end, Vector2 size,
                        float inset, float tilt, Action landed)
    {
        _flying++;
        ShowOnTop();

        var ease = _c.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.2f, 1f));
        var duration = TimeSpan.FromSeconds(Duration);

        // The card: scaled from the capture's size down to its own, about
        // the top centre where its clip will hold it.
        var card = _c.CreateContainerVisual();
        card.Size = size;
        card.CenterPoint = new Vector3(size.X / 2, 0, 0);
        var s0 = new Vector2(startSize.X / size.X, startSize.Y / size.Y);
        Vector3 OffsetFor(Vector2 topLeft, Vector2 s) => new(topLeft.X - size.X / 2 * (1 - s.X), topLeft.Y, 0);
        card.Offset = OffsetFor(start, s0);
        card.Scale = new Vector3(s0, 1);

        // Its glass frame grows in over the second half.
        var frameGeometry = _c.CreateRoundedRectangleGeometry();
        frameGeometry.Size = size;
        frameGeometry.CornerRadius = new Vector2((float)Layout.FrameRadius);
        var frameShape = _c.CreateSpriteShape(frameGeometry);
        frameShape.FillBrush = _c.CreateColorBrush(FrameColor());
        frameShape.StrokeBrush = _c.CreateColorBrush(Windows.UI.Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
        frameShape.StrokeThickness = 0.75f;
        var frame = _c.CreateShapeVisual();
        frame.Size = size;
        frame.Shapes.Add(frameShape);
        frame.Opacity = 0;

        var shadow = _c.CreateDropShadow();
        shadow.BlurRadius = 20;
        shadow.Offset = new Vector3(0, 5, 0);
        shadow.Opacity = 0;
        shadow.Color = Colors.Black;
        var shadowHost = _c.CreateSpriteVisual();
        shadowHost.Size = size;
        shadowHost.Shadow = shadow;

        // The photo: edge to edge at first, then inset in its frame with
        // corners concentric with the frame's.
        var photo = _c.CreateSpriteVisual();
        photo.Size = size;
        photo.CenterPoint = new Vector3(size / 2, 0);
        var brush = _c.CreateSurfaceBrush(surface);
        brush.Stretch = CompositionStretch.UniformToFill;
        photo.Brush = brush;
        var clipGeometry = _c.CreateRoundedRectangleGeometry();
        clipGeometry.Size = size;
        clipGeometry.CornerRadius = Vector2.Zero;
        photo.Clip = _c.CreateGeometricClip(clipGeometry);

        card.Children.InsertAtTop(shadowHost);
        card.Children.InsertAtTop(frame);
        card.Children.InsertAtTop(photo);

        // A gentle arc: the whole card rides up and back down on the way.
        var arc = _c.CreateContainerVisual();
        arc.Children.InsertAtTop(card);
        _root.Children.InsertAtTop(arc);

        var batch = _c.CreateScopedBatch(CompositionBatchTypes.Animation);

        var offset = _c.CreateVector3KeyFrameAnimation();
        offset.InsertKeyFrame(1f, OffsetFor(end, Vector2.One), ease);
        offset.Duration = duration;
        card.StartAnimation("Offset", offset);

        var grow = _c.CreateVector3KeyFrameAnimation();
        grow.InsertKeyFrame(1f, Vector3.One, ease);
        grow.Duration = duration;
        card.StartAnimation("Scale", grow);

        var lean = _c.CreateScalarKeyFrameAnimation();
        lean.InsertKeyFrame(1f, tilt, ease);
        lean.Duration = duration;
        card.StartAnimation("RotationAngleInDegrees", lean);

        var lift = _c.CreateScalarKeyFrameAnimation();
        lift.InsertKeyFrame(0.5f, -Arc, _c.CreateCubicBezierEasingFunction(new Vector2(0.3f, 0f), new Vector2(0.6f, 1f)));
        lift.InsertKeyFrame(1f, 0f, _c.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.7f, 1f)));
        lift.Duration = duration;
        arc.StartAnimation("Offset.Y", lift);

        var appear = _c.CreateScalarKeyFrameAnimation();
        appear.InsertKeyFrame(0.45f, 0f);
        appear.InsertKeyFrame(1f, 1f, ease);
        appear.Duration = duration;
        frame.StartAnimation("Opacity", appear);
        var shade = _c.CreateScalarKeyFrameAnimation();
        shade.InsertKeyFrame(0.3f, 0f);
        shade.InsertKeyFrame(1f, 0.18f, ease);
        shade.Duration = duration;
        shadow.StartAnimation("Opacity", shade);

        var inner = new Vector3((size.X - inset * 2) / size.X, (size.Y - inset * 2) / size.Y, 1);
        var settle = _c.CreateVector3KeyFrameAnimation();
        settle.InsertKeyFrame(0.3f, Vector3.One);
        settle.InsertKeyFrame(1f, inner, ease);
        settle.Duration = duration;
        photo.StartAnimation("Scale", settle);

        var round = _c.CreateVector2KeyFrameAnimation();
        round.InsertKeyFrame(1f, new Vector2((float)(Layout.FrameRadius - inset)) / new Vector2(inner.X, inner.Y), ease);
        round.Duration = duration;
        clipGeometry.StartAnimation("CornerRadius", round);

        batch.End();
        batch.Completed += (_, _) =>
        {
            landed();
            _root.Children.Remove(arc);
            arc.Dispose();
            surface.Dispose();
            if (--_flying == 0 && !_zoomShown) AppWindow.Hide();
        };
    }

    // MARK: Zoom on hover

    private ContainerVisual? _zoom;
    private int _originY;
    private LoadedImageSurface? _zoomSurface;
    private string? _zoomPath;
    private bool _zoomShown;

    /// A closer look without clicking: a larger copy of the photo just below
    /// its card, growing in from it. Never takes a click.
    public void ShowZoom(string path, RectInt32 card, int pixelWidth, int pixelHeight, nint monitor, int lineBottom)
    {
        var m = Win32.MonitorInfo(monitor).rcMonitor;
        var scale = Win32.ScaleOf(monitor);
        // The zoom's window starts below the line, so nothing ever covers the
        // cards under the pointer. During a flight it already spans the screen.
        if (!_zoomShown && _flying == 0)
        {
            _originY = lineBottom;
            AppWindow.MoveAndResize(new RectInt32(m.Left, lineBottom, m.Width, m.Bottom - lineBottom));
        }
        var origin = _flying > 0 ? m.Top : _originY;

        // At most 560 × 420, keeping its shape, below the card clear of "Copied".
        const float MaxW = 560, MaxH = 420, Gap = 34;
        var fit = Math.Min(MaxW / pixelWidth, MaxH / pixelHeight);
        var photo = new System.Numerics.Vector2(pixelWidth * fit, pixelHeight * fit);
        var inset = (float)Layout.FrameInset;
        var size = photo + new System.Numerics.Vector2(inset * 2);
        var cardCenter = (float)((card.X + card.Width / 2.0 - m.Left) / scale);
        var top = Math.Max((float)((card.Y + card.Height - origin) / scale) + Gap, 14);
        var left = Math.Clamp(cardCenter - size.X / 2, 8, (float)(m.Width / scale) - size.X - 8);

        if (_zoomPath != path)
        {
            _zoomSurface?.Dispose();
            try
            {
                var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                _zoomSurface = LoadedImageSurface.StartLoadFromStream(file.AsRandomAccessStream(),
                    new Windows.Foundation.Size(photo.X * scale, photo.Y * scale));
                _zoomSurface.LoadCompleted += (_, _) => file.Dispose();
                _zoomPath = path;
            }
            catch (IOException)
            {
                return;
            }
        }

        if (_zoom is not null) _root.Children.Remove(_zoom);
        var zoom = _c.CreateContainerVisual();
        zoom.Size = size;
        zoom.Offset = new System.Numerics.Vector3(left, top, 0);
        zoom.CenterPoint = new System.Numerics.Vector3(cardCenter - left, 0, 0);

        var frameGeometry = _c.CreateRoundedRectangleGeometry();
        frameGeometry.Size = size;
        frameGeometry.CornerRadius = new System.Numerics.Vector2((float)Layout.FrameRadius);
        var frameShape = _c.CreateSpriteShape(frameGeometry);
        frameShape.FillBrush = _c.CreateColorBrush(FrameColor());
        frameShape.StrokeBrush = _c.CreateColorBrush(Windows.UI.Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
        frameShape.StrokeThickness = 0.75f;
        var frame = _c.CreateShapeVisual();
        frame.Size = size;
        frame.Shapes.Add(frameShape);

        var shadow = _c.CreateDropShadow();
        shadow.BlurRadius = 36;
        shadow.Offset = new System.Numerics.Vector3(0, 10, 0);
        shadow.Opacity = 0.28f;
        shadow.Color = Colors.Black;
        var shadowHost = _c.CreateSpriteVisual();
        shadowHost.Size = size;
        shadowHost.Shadow = shadow;

        var picture = _c.CreateSpriteVisual();
        picture.Size = photo;
        picture.Offset = new System.Numerics.Vector3(inset, inset, 0);
        var brush = _c.CreateSurfaceBrush(_zoomSurface);
        brush.Stretch = CompositionStretch.UniformToFill;
        picture.Brush = brush;
        var clip = _c.CreateRoundedRectangleGeometry();
        clip.Size = photo;
        clip.CornerRadius = new System.Numerics.Vector2((float)(Layout.FrameRadius - inset));
        picture.Clip = _c.CreateGeometricClip(clip);

        zoom.Children.InsertAtTop(shadowHost);
        zoom.Children.InsertAtTop(frame);
        zoom.Children.InsertAtTop(picture);
        _root.Children.InsertAtTop(zoom);
        _zoom = zoom;

        // Grows in from the card above it the first time; moving along the
        // line, it follows from one card to the next at once.
        if (!_zoomShown)
        {
            var ease = _c.CreateCubicBezierEasingFunction(new System.Numerics.Vector2(0, 0), new System.Numerics.Vector2(0.58f, 1));
            zoom.Opacity = 0;
            zoom.Scale = new System.Numerics.Vector3(0.9f, 0.9f, 1);
            var fade = _c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(1, 1, ease);
            fade.Duration = TimeSpan.FromSeconds(0.18);
            zoom.StartAnimation("Opacity", fade);
            var grow = _c.CreateVector3KeyFrameAnimation();
            grow.InsertKeyFrame(1, System.Numerics.Vector3.One, ease);
            grow.Duration = TimeSpan.FromSeconds(0.22);
            zoom.StartAnimation("Scale", grow);
        }
        _zoomShown = true;
        ShowOnTop();
    }

    public void HideZoom()
    {
        if (!_zoomShown || _zoom is null) return;
        _zoomShown = false;
        var zoom = _zoom;
        _zoom = null;
        var fade = _c.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1, 0);
        fade.Duration = TimeSpan.FromSeconds(0.14);
        var batch = _c.CreateScopedBatch(CompositionBatchTypes.Animation);
        zoom.StartAnimation("Opacity", fade);
        batch.End();
        batch.Completed += (_, _) =>
        {
            _root.Children.Remove(zoom);
            zoom.Dispose();
            if (!_zoomShown && _flying == 0) AppWindow.Hide();
        };
    }

    /// The glass colour, matching the cards on the line.
    private static Windows.UI.Color FrameColor()
    {
        var dark = Application.Current.RequestedTheme == ApplicationTheme.Dark;
        return dark ? Windows.UI.Color.FromArgb(0xD2, 0x2C, 0x2C, 0x2C) : Windows.UI.Color.FromArgb(0xD2, 0xFA, 0xFA, 0xFA);
    }
}
