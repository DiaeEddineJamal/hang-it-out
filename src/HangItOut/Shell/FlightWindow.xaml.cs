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

        // Clicks go straight through, everywhere. It only shows for the
        // length of a flight, so the cost of a layered window is brief.
        var ex = Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);
        ex |= Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT;
        Win32.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, ex);
        Win32.SetLayeredWindowAttributes(_hwnd, 0, 255, Win32.LWA_ALPHA);

        var host = ElementCompositionPreview.GetElementVisual(Stage);
        _c = host.Compositor;
        _root = _c.CreateContainerVisual();
        ElementCompositionPreview.SetElementChildVisual(Stage, _root);
    }

    /// Flies a picture from <paramref name="from"/> to the card frame at
    /// <paramref name="to"/>, both in screen pixels on <paramref name="monitor"/>.
    public void Fly(string path, RectInt32 from, RectInt32 to, double tilt, nint monitor, Action landed)
    {
        var info = Win32.MonitorInfo(monitor);
        var m = info.rcMonitor;
        var scale = Win32.ScaleOf(monitor);
        if (_flying == 0) AppWindow.MoveAndResize(new RectInt32(m.Left, m.Top, m.Width, m.Height));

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
        AppWindow.Show(false);
        Win32.SetWindowPos(_hwnd, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);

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
            if (--_flying == 0) AppWindow.Hide();
        };
    }

    /// The glass colour, matching the cards on the line.
    private static Windows.UI.Color FrameColor()
    {
        var dark = Application.Current.RequestedTheme == ApplicationTheme.Dark;
        return dark ? Windows.UI.Color.FromArgb(0xD2, 0x2C, 0x2C, 0x2C) : Windows.UI.Color.FromArgb(0xD2, 0xFA, 0xFA, 0xFA);
    }
}
