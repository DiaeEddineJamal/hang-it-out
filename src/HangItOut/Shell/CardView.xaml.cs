using System.Numerics;
using HangItOut.Model;
using HangItOut.Native;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;

namespace HangItOut.Shell;

/// One photo with its clothespin. All the charm lives here: it drops onto
/// the line, swings, sways with the breeze and falls when it lets go. And
/// it answers the hand: click copies, double click opens, press and hold
/// edits, drag takes it anywhere, and its corner button lets it go.
public sealed partial class CardView : UserControl
{
    private static readonly Random s_random = new();
    /// Pressing builds up to opening the editor this long.
    private static readonly TimeSpan HoldDuration = TimeSpan.FromSeconds(0.45);

    private readonly Visual _body;
    private readonly Visual _corner;
    private readonly Visual _copied;
    private readonly Compositor _c;
    private readonly DropShadow _shadow;
    private readonly Func<bool> _lineIsDown;
    private readonly DispatcherQueueTimer _holdTimer;
    private readonly DispatcherQueueTimer _copiedTimer;
    private bool _gliding;
    private bool _hovering;
    private bool _pressed;
    private bool _heldDown;

    internal Pegged Item { get; }

    internal event Action<CardView, bool>? Clicked;          // shift held
    internal event Action<CardView>? DoubleClicked;
    internal event Action<CardView>? LongPressed;
    internal event Action<CardView>? CornerPressed;
    internal event Action<CardView, Point>? MenuRequested;
    internal event Action<CardView, bool>? HoverChanged;
    internal event Action<CardView>? DragBegan;
    internal event Action<CardView, DataPackageOperation>? DragEnded;
    /// Whether the pointer is really over this card, in screen terms.
    internal Func<CardView, bool> PointerStillOver { get; set; } = _ => false;

    /// Asked when a drag starts: everything that goes along with this card.
    internal Func<CardView, IReadOnlyList<Pegged>> DragItems { get; set; } = c => [c.Item];

    internal CardView(Pegged item, Func<bool> lineIsDown)
    {
        InitializeComponent();
        Item = item;
        _lineIsDown = lineIsDown;

        ElementCompositionPreview.SetIsTranslationEnabled(Body, true);
        _body = ElementCompositionPreview.GetElementVisual(Body);
        _corner = ElementCompositionPreview.GetElementVisual(Corner);
        _copied = ElementCompositionPreview.GetElementVisual(CopiedBadge);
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
        ApplySize();
        Refresh(selected: false);

        var queue = DispatcherQueue;
        _holdTimer = queue.CreateTimer();
        _holdTimer.Interval = HoldDuration;
        _holdTimer.IsRepeating = false;
        _holdTimer.Tick += (_, _) =>
        {
            if (!_pressed) return;
            _heldDown = true;
            Press(false);
#if DEBUG
            Log.Write($"Long press on {Path.GetFileName(Item.Path)}");
#endif
            LongPressed?.Invoke(this);
        };
        _copiedTimer = queue.CreateTimer();
        _copiedTimer.IsRepeating = false;
        _copiedTimer.Interval = TimeSpan.FromSeconds(1.3);
        _copiedTimer.Tick += (_, _) => FadeCopied(false);

        PointerEntered += (_, _) => Hover(true);
        // A window appearing near the line can report the pointer gone, or
        // cancel it, when it has not moved off the card at all.
        void Leave(string why, object source)
        {
            var still = PointerStillOver(this);
#if DEBUG
            Log.Write($"Leave {Path.GetFileName(Item.Path)} by {why} from {source.GetType().Name}: still over {still}");
#endif
            if (still) return;
            Hover(false);
            CancelPress();
        }
        PointerExited += (_, e) => Leave("exit", e.OriginalSource);
        PointerCanceled += (_, e) => Leave("cancel", e.OriginalSource);
        PointerCaptureLost += (_, _) =>
        {
#if DEBUG
            Log.Write($"Capture lost on {Path.GetFileName(Item.Path)}, pressed {_pressed}");
#endif
        };
        PointerPressed += OnPressed;
        PointerReleased += (_, _) => { _holdTimer.Stop(); Press(false); };
        Tapped += (_, e) =>
        {
            if (_heldDown) { _heldDown = false; return; }
            Clicked?.Invoke(this, (Win32.GetAsyncKeyState(0x10 /* VK_SHIFT */) & 0x8000) != 0);
            e.Handled = true;
        };
        DoubleTapped += (_, e) => { if (!Item.Held) DoubleClicked?.Invoke(this); e.Handled = true; };
        RightTapped += (_, e) => { MenuRequested?.Invoke(this, e.GetPosition(this)); e.Handled = true; };

        Corner.PointerPressed += (_, e) => e.Handled = true;
        Corner.Tapped += (_, e) => { CornerPressed?.Invoke(this); e.Handled = true; };
        Corner.DoubleTapped += (_, e) => e.Handled = true;

        CanDrag = true;
        DragStarting += OnDragStarting;
        DropCompleted += (_, e) =>
        {
            _body.Opacity = Item.Held ? 0.3f : 1f;
            DragEnded?.Invoke(this, e.DropResult);
        };
        ElementCompositionPreview.SetIsTranslationEnabled(CopiedBadge, true);
        Loaded += (_, _) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, EnableGlide);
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

        SelectionRing.Width = cw;
        SelectionRing.Height = ch;
        SelectionRing.Margin = new Thickness(0, top, 0, 0);
        SelectionCheck.Margin = new Thickness(cw - 18 - 5, top + 5, 0, 0);

        Corner.Margin = new Thickness(3, top + 3, 0, 0);
        _corner.CenterPoint = new Vector3(10, 10, 0);

        CopiedBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        CopiedBadge.Margin = new Thickness(cw / 2 - CopiedBadge.DesiredSize.Width / 2, top + ch + 16 - CopiedBadge.DesiredSize.Height / 2, 0, 0);
        _copied.CenterPoint = new Vector3((float)CopiedBadge.DesiredSize.Width / 2, 0, 0);

        // It swings and grows from the top of its clip.
        _body.CenterPoint = new Vector3((float)(cw / 2), 0, 0);
    }

    private bool _filteredOut;

    /// Left out of a search, a photo rises out of sight instead of falling:
    /// it is still on the line, and comes back down when the search ends.
    internal void SetFilteredOut(bool outOfSearch)
    {
        if (_filteredOut == outOfSearch || Item.Falling) return;
        _filteredOut = outOfSearch;
        IsHitTestVisible = !outOfSearch;
        var ease = Motion.EaseOut(_c);
        _body.StartAnimation("Translation.Y", Motion.Ease(_c, outOfSearch ? -40f : 0f, 0.25, ease));
        _body.StartAnimation("Opacity", Motion.Ease(_c, outOfSearch ? 0f : Item.Held ? 0.3f : 1f, 0.2, ease));
    }

    /// Shows its pin, selection and held state as they are now.
    internal void Refresh(bool selected)
    {
        Pin.Pinned = Item.Pinned;
        SelectionRing.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        SelectionCheck.Visibility = SelectionRing.Visibility;
        CornerGlyph.Glyph = Line.CornerOf(Item) switch
        {
            Line.Corner.Unpin => "",
            Line.Corner.Hide => "",
            _ => "",
        };
        // Held in your hand: a faded trace of it waits on its clip.
        var held = Item.Held ? 0.3f : 1f;
        if (Math.Abs(_body.Opacity - held) > 0.01 && !Item.Falling && !Item.Flying)
            _body.StartAnimation("Opacity", Motion.Ease(_c, held, 0.25, Motion.EaseOut(_c)));
        CanDrag = !Item.Held;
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

    // MARK: Motion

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

    // MARK: The hand

    private void Hover(bool on)
    {
        if (Item.Falling || _hovering == on) return;
        _hovering = on;
        HoverChanged?.Invoke(this, on);
        if (!_pressed) Grow(on ? 1.035f : 1f, spring: true);

        var ease = Motion.EaseOut(_c);
        _shadow.StartAnimation("Opacity", Motion.Ease(_c, on ? 0.26f : 0.18f, 0.18, ease));
        _shadow.StartAnimation("BlurRadius", Motion.Ease(_c, on ? 28f : 20f, 0.18, ease));
        var offset = _c.CreateVector3KeyFrameAnimation();
        offset.InsertKeyFrame(1f, new Vector3(0, on ? 8f : 5f, 0), ease);
        offset.Duration = TimeSpan.FromSeconds(0.18);
        _shadow.StartAnimation("Offset", offset);

        // The corner button appears on hover, growing in from small.
        var show = on && !Item.Held;
        _corner.StartAnimation("Opacity", Motion.Ease(_c, show ? 1f : 0f, 0.18, ease));
        _corner.StartAnimation("Scale", Motion.Spring(_c, 0.3f, 0.7f, show ? Vector3.One : new Vector3(0.6f, 0.6f, 1)));
        Corner.IsHitTestVisible = show;
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed || Item.Held) return;
        _heldDown = false;
        Press(true);
        _holdTimer.Start();
    }

    /// Holding presses the photo in slowly, so a long press feels like it is
    /// building up to something; letting go springs it back.
    private void Press(bool down)
    {
        if (_pressed == down) return;
        _pressed = down;
        if (down)
        {
            var a = _c.CreateVector3KeyFrameAnimation();
            a.InsertKeyFrame(1f, new Vector3(0.95f, 0.95f, 1),
                _c.CreateCubicBezierEasingFunction(new Vector2(0.42f, 0), new Vector2(0.58f, 1)));
            a.Duration = HoldDuration;
            _body.StartAnimation("Scale", a);
        }
        else
        {
            Grow(_hovering ? 1.035f : 1f, spring: true);
        }
    }

    private void CancelPress()
    {
        _holdTimer.Stop();
        Press(false);
    }

    private void Grow(float scale, bool spring) =>
        _body.StartAnimation("Scale", Motion.Spring(_c, 0.3f, 0.6f, new Vector3(scale, scale, 1)));

    /// "Copied" shows under the card for a moment, and the card swings a little.
    public void ShowCopied(string text = "Copied")
    {
        CopiedText.Text = Loc.T(text);
        FadeCopied(true);
        _copiedTimer.Stop();
        _copiedTimer.Start();
        Nudge(3);
    }

    private void FadeCopied(bool on)
    {
        var ease = Motion.EaseOut(_c);
        _copied.StartAnimation("Opacity", Motion.Ease(_c, on ? 1f : 0f, 0.2, ease));
        var slide = _c.CreateScalarKeyFrameAnimation();
        slide.InsertKeyFrame(0f, on ? -4f : 0f);
        slide.InsertKeyFrame(1f, on ? 0f : -4f, ease);
        slide.Duration = TimeSpan.FromSeconds(0.2);
        _copied.StartAnimation("Translation.Y", slide);
    }

    // MARK: Drag and drop

    /// Dragged as a real file: into an app it gives a copy and stays; into a
    /// folder it is kept there and leaves the line; onto the Recycle Bin it
    /// goes. Selected with others, they all go along.
    private async void OnDragStarting(UIElement sender, DragStartingEventArgs e)
    {
        CancelPress();
        var deferral = e.GetDeferral();
        try
        {
            var items = DragItems(this);
            var files = new List<IStorageItem>();
            foreach (var item in items) files.Add(await StorageFile.GetFileFromPathAsync(item.Path));
            e.Data.SetStorageItems(files);
            if (items is [{ Note: { } note }])
            {
                e.Data.SetText(note.Link?.AbsoluteUri ?? (note.Title.Length > 0 ? $"{note.Title}\n{note.Body}" : note.Body));
            }
            e.Data.SetData(Watchers.ClipboardWatcher.SelfFormat, "1");
            e.AllowedOperations = DataPackageOperation.Copy | DataPackageOperation.Move;
            e.Data.RequestedOperation = DataPackageOperation.Copy | DataPackageOperation.Move;
            if (Item.Thumb is { } thumb) e.DragUI.SetContentFromBitmapImage(thumb);
            _body.Opacity = 0.45f;
            DragBegan?.Invoke(this);
        }
        catch (Exception ex)
        {
            Log.Write($"Drag failed: {ex.Message}");
            e.Cancel = true;
        }
        finally
        {
            deferral.Complete();
        }
    }
}
