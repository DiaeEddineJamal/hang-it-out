using System.Numerics;
using HangItOut.Model;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;

namespace HangItOut.Shell;

/// One photo with its clothespin. All the charm lives here: it drops onto
/// the line, swings, sways with the breeze and falls when it lets go.
public sealed partial class CardView : UserControl
{
    private static readonly Random s_random = new();

    private readonly Visual _body;
    private readonly Compositor _c;
    private readonly DropShadow _shadow;
    private readonly Func<bool> _lineIsDown;
    private bool _gliding;

    internal Pegged Item { get; }

    internal CardView(Pegged item, Func<bool> lineIsDown)
    {
        InitializeComponent();
        Item = item;
        _lineIsDown = lineIsDown;

        ElementCompositionPreview.SetIsTranslationEnabled(Body, true);
        _body = ElementCompositionPreview.GetElementVisual(Body);
        _c = _body.Compositor;
        _shadow = Shadows.Attach(Frame, ShadowHost, blur: 20f, offsetY: 5f, opacity: 0.18f);

        if (item.Note is { } note)
        {
            // Copied text: a sheet in place of the photo, its height what
            // the words need, between a strip and a full card.
            var sheet = new NoteView(note);
            var u = (Layout.CardWidth - 14) / NoteView.DesignWidth;
            var height = Math.Clamp(sheet.NaturalHeight(), NoteView.DesignWidth * 0.42, Layout.PhotoMaxHeight / u);
            sheet.Height = height;
            item.PixelWidth = (int)(NoteView.DesignWidth * 100);
            item.PixelHeight = (int)(height * 100);
            Photo.Background = null;
            Photo.BorderThickness = new Thickness(0);
            Photo.Child = new Viewbox { Child = sheet, Stretch = Microsoft.UI.Xaml.Media.Stretch.Fill };
        }
        else
        {
            PhotoBrush.ImageSource = item.Thumb;
        }
        PlayBadge.Visibility = item.Kind == PeggedKind.Recording ? Visibility.Visible : Visibility.Collapsed;
        Pin.Pinned = item.Pinned;
        ApplySize();

        PointerEntered += (_, _) => Hover(true);
        PointerExited += (_, _) => Hover(false);
        PointerCanceled += (_, _) => Hover(false);
        PointerCaptureLost += (_, _) => Hover(false);
        Loaded += (_, _) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, EnableGlide);
    }

    /// Sizes the frame around the photo's own proportions.
    public void ApplySize()
    {
        var (pw, ph) = Layout.PhotoSize(Item.PixelWidth, Item.PixelHeight);
        double inset = Layout.FrameInset, top = Layout.CardTop;
        double cw = pw + inset * 2, ch = ph + inset * 2;

        Width = cw;
        Height = top + ch;

        Frame.Width = cw;
        Frame.Height = ch;
        Frame.Margin = new Thickness(0, top, 0, 0);

        FrameOutline.Width = cw + 1;
        FrameOutline.Height = ch + 1;
        FrameOutline.Margin = new Thickness(-0.5, top - 0.5, 0, 0);

        ShadowHost.Width = cw;
        ShadowHost.Height = ch;
        ShadowHost.Margin = new Thickness(0, top, 0, 0);

        Photo.Width = pw;
        Photo.Height = ph;
        Photo.Margin = new Thickness(inset, top + inset, 0, 0);

        PlayBadge.Margin = new Thickness(inset + pw / 2 - 14, top + inset + ph / 2 - 14, 0, 0);

        // It swings and grows from the top of its clip.
        _body.CenterPoint = new Vector3((float)(cw / 2), 0, 0);
    }

    /// Once in place, moving along the line glides instead of jumping.
    private void EnableGlide()
    {
        if (_gliding) return;
        _gliding = true;
        var visual = ElementCompositionPreview.GetElementVisual(this);
        var glide = _c.CreateVector3KeyFrameAnimation();
        glide.Target = "Offset";
        glide.InsertExpressionKeyFrame(1f, "this.FinalValue", Motion.Glide(_c));
        glide.Duration = TimeSpan.FromSeconds(0.55);
        var implicitAnimations = _c.CreateImplicitAnimationCollection();
        implicitAnimations["Offset"] = glide;
        visual.ImplicitAnimations = implicitAnimations;
    }

    /// Hangs on the line: drops in from above and swings out from a push.
    public void Arrive(bool animate)
    {
        var tilt = (float)Item.Tilt;
        if (!animate)
        {
            _body.RotationAngleInDegrees = tilt;
            return;
        }
        _body.Opacity = 0;
        _body.StartAnimation("Opacity", Motion.Ease(_c, 1f, 0.28, Motion.EaseOut(_c)));
        _body.StartAnimation("Translation.Y", Motion.Spring(_c, 0.42f, 0.72f, 0f, initial: -46f));
        _body.StartAnimation("RotationAngleInDegrees", Motion.Swing(_c, 46f, 2.6f, tilt, 0f, from: tilt + 16f));
    }

    /// Waits out of sight while the capture flies in to take its place.
    public void HideForFlight()
    {
        _body.RotationAngleInDegrees = (float)Item.Tilt;
        _body.Opacity = 0;
    }

    /// The capture has reached the line: the real card takes over, with a
    /// small sway from rest rather than a jump.
    public void Land()
    {
        Item.Flying = false;
        _body.Opacity = 1;
        Nudge(2.2f);
    }

    /// A small push that swings it out and lets it settle.
    public void Nudge(float degrees)
    {
        if (!_lineIsDown() || Item.Falling) return;
        _body.StartAnimation("RotationAngleInDegrees",
            Motion.Swing(_c, 38f, 2.4f, (float)Item.Tilt, Motion.ImpulseFor(degrees)));
    }

    /// A gust reaches each photo a moment apart, and each sways its own way.
    public async void Breeze()
    {
        try
        {
            await Task.Delay(s_random.Next(0, 350));
            Nudge(1.6f + (float)s_random.NextDouble() * 1.8f);
        }
        catch (Exception e)
        {
            // A gust is never worth stopping the app for.
            Log.Write($"Breeze failed: {e.Message}");
        }
    }

    private void Hover(bool on)
    {
        if (Item.Falling) return;
        var s = on ? 1.035f : 1f;
        _body.StartAnimation("Scale", Motion.Spring(_c, 0.3f, 0.6f, new Vector3(s, s, 1)));

        var ease = Motion.EaseOut(_c);
        _shadow.StartAnimation("Opacity", Motion.Ease(_c, on ? 0.26f : 0.18f, 0.18, ease));
        _shadow.StartAnimation("BlurRadius", Motion.Ease(_c, on ? 28f : 20f, 0.18, ease));
        var offset = _c.CreateVector3KeyFrameAnimation();
        offset.InsertKeyFrame(1f, new Vector3(0, on ? 8f : 5f, 0), ease);
        offset.Duration = TimeSpan.FromSeconds(0.18);
        _shadow.StartAnimation("Offset", offset);
    }

    /// Lets go of the line and falls out of sight.
    public void Fall(Action fallen)
    {
        IsHitTestVisible = false;
        var ease = Motion.EaseIn(_c);
        var side = s_random.Next(2) == 0 ? -1f : 1f;

        var batch = _c.CreateScopedBatch(CompositionBatchTypes.Animation);
        _body.StartAnimation("Translation.Y", Motion.Ease(_c, (float)(Layout.PanelHeight + 40), 0.5, ease));
        _body.StartAnimation("RotationAngleInDegrees", Motion.Ease(_c, (float)Item.Tilt + side * 28f, 0.5, ease));
        _body.StartAnimation("Opacity", Motion.Ease(_c, 0f, 0.35, ease, delay: 0.15));
        batch.End();
        batch.Completed += (_, _) => fallen();
    }
}
