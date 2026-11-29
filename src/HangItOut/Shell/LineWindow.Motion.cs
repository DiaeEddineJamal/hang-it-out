using System.Numerics;
using HangItOut.Native;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;

namespace HangItOut.Shell;

/// How the line moves as a whole and answers the hand: it is lowered like a
/// real line, the rope catching the weight of what hangs on it, and the
/// photos feel the pointer go past.
public sealed partial class LineWindow
{
    /// How long the rope keeps moving after a landing or a pluck, after which
    /// the links between rope and photos stop and the compositor can rest.
    private static readonly TimeSpan RopeSettles = TimeSpan.FromSeconds(1.7);

    private Visual _rope = null!;
    /// "Sag": how deep the rope hangs, 1 at rest. The rope's curve and how
    /// far each photo rides down with it follow this one number.
    private CompositionPropertySet _physics = null!;
    private DispatcherQueueTimer _ropeTimer = null!;
    private bool _ropeLinked;

    // The pointer, as the mouse watcher last saw it: for its speed and for
    // when it crosses the rope.
    private Win32.POINT _lastPointer;
    private long _lastPointerTicks;
    private float _pointerVx;
    private bool _havePointer;

    private void SetUpMotion()
    {
        _rope = ElementCompositionPreview.GetElementVisual(Rope);
        // The rope deepens or eases around the height of its ends.
        _rope.CenterPoint = new Vector3(0, (float)Layout.RopeTop, 0);
        _physics = _c.CreatePropertySet();
        _physics.InsertScalar("Sag", 1f);
        ElementCompositionPreview.SetIsTranslationEnabled(Knot, true);

        _ropeTimer = DispatcherQueue.CreateTimer();
        _ropeTimer.IsRepeating = false;
        _ropeTimer.Tick += (_, _) => UnlinkRope();

        Watcher.PointerAt += OnPointerAt;
    }

    /// Each photo, and the knot, rides the rope: a deeper sag lowers what
    /// hangs near the middle more than what hangs near the ends.
    private void LinkRope()
    {
        _ropeTimer.Stop();
        _ropeTimer.Interval = RopeSettles;
        _ropeTimer.Start();
        if (_ropeLinked) return;
        _ropeLinked = true;

        var scale = _c.CreateExpressionAnimation("Vector3(1, p.Sag, 1)");
        scale.SetReferenceParameter("p", _physics);
        _rope.StartAnimation("Scale", scale);

        void Ride(UIElement element, double x)
        {
            var depth = (float)(Layout.RopeY(x, _width) - Layout.RopeTop);
            var ride = _c.CreateExpressionAnimation("(p.Sag - 1) * depth");
            ride.SetReferenceParameter("p", _physics);
            ride.SetScalarParameter("depth", depth);
            ElementCompositionPreview.GetElementVisual(element).StartAnimation("Translation.Y", ride);
        }
        foreach (var card in _cards.Values) Ride(card, Canvas.GetLeft(card) + card.Width / 2);
        if (Knot.Visibility == Visibility.Visible) Ride(Knot, Canvas.GetLeft(Knot) + 3.5);
    }

    /// Back at rest: the links stop, so nothing is worked out frame by frame.
    private void UnlinkRope()
    {
        _ropeTimer.Stop();
        if (!_ropeLinked) return;
        _ropeLinked = false;
        _physics.StopAnimation("Sag");
        _physics.InsertScalar("Sag", 1f);
        _rope.StopAnimation("Scale");
        _rope.Scale = Vector3.One;
        void Rest(UIElement element)
        {
            var v = ElementCompositionPreview.GetElementVisual(element);
            v.StopAnimation("Translation.Y");
            v.Properties.InsertVector3("Translation", Vector3.Zero);
        }
        foreach (var card in _cards.Values) Rest(card);
        Rest(Knot);
    }

    /// Lets the line down. It drops from under the top edge with a little
    /// more speed than it needs, so it dips past its place and comes back;
    /// the rope, slack while it moves, takes the weight as it stops and sags
    /// deeper for a moment; and the photos, carried on, swing out and back,
    /// starting in the middle and running out to both ends.
    private void Lower()
    {
        _stage.StartAnimation("Translation.Y", Motion.Spring(_c, 0.5f, 0.66f, 0f));

        // Slack on the way down, then caught: overshoots to about 1.15.
        LinkRope();
        _physics.InsertScalar("Sag", 0.45f);
        _physics.StartAnimation("Sag", Motion.Spring(_c, 0.62f, 0.42f, 1f, initial: 0.45f));

        var middle = _width / 2;
        foreach (var card in _cards.Values)
        {
            if (card.Item.Falling) continue;
            var x = Canvas.GetLeft(card) + card.Width / 2;
            var off = Math.Clamp((x - middle) / Math.Max(middle, 1), -1, 1);
            var reach = (float)Math.Abs(off);
            var degrees = 1.1f + 1.7f * reach + (float)s_random.NextDouble() * 0.5f;
            // The ends swing outwards first; the middle either way.
            var side = reach < 0.12 ? (s_random.Next(2) == 0 ? -1f : 1f) : (off > 0 ? -1f : 1f);
            card.Settle(side * degrees, 0.2 + 0.14 * reach);
        }
    }

    /// Puts the line away: the rope draws taut as it is lifted.
    private void Raise()
    {
        UnlinkRope();
        _stage.StartAnimation("Translation.Y", Motion.Ease(_c, (float)Layout.HiddenOffset, 0.24, Motion.EaseIn(_c)));
    }

    /// The pointer moved over the line: works out how fast it goes, lets the
    /// photos it sweeps past swing, and plucks the rope when it crosses it.
    private void OnPointerAt(Win32.POINT p)
    {
        if (!_revealed) return;
        var now = Environment.TickCount64;
        if (!_havePointer || now - _lastPointerTicks > 120)
        {
            // A fresh start: no speed to speak of yet.
            _havePointer = true;
            _pointerVx = 0;
            _lastPointer = p;
            _lastPointerTicks = now;
            return;
        }
        var dt = Math.Max(now - _lastPointerTicks, 4) / 1000f;
        // Smoothed a little so one jumpy report does not fling the photos.
        var vx = (p.X - _lastPointer.X) / dt / (float)_scale;
        var vy = (p.Y - _lastPointer.Y) / dt / (float)_scale;
        _pointerVx = _pointerVx * 0.35f + vx * 0.65f;

        // In the line's own units.
        double x0 = (_lastPointer.X - _bounds.X) / _scale, y0 = (_lastPointer.Y - _bounds.Y) / _scale;
        double x1 = (p.X - _bounds.X) / _scale, y1 = (p.Y - _bounds.Y) / _scale;

        foreach (var card in _cards.Values)
        {
            if (card.Item.Falling || card.Opacity < 0.5) continue;
            double left = Canvas.GetLeft(card), top = Canvas.GetTop(card);
            var cx = left + card.Width / 2;
            // The hand passed across the photo's middle, at the height of its
            // clip or its upper part, quickly: brushed, not rested on.
            var crossed = (x0 < cx) != (x1 < cx);
            var y = (y0 + y1) / 2;
            if (crossed && y >= top - 14 && y <= top + card.Height && MathF.Abs(_pointerVx) > 260)
                card.Brush(_pointerVx, y < top + Layout.CardTop ? 0.6f : 1f);
        }

        // Crossing the rope quickly plucks it: it springs and the photos bob,
        // more in the middle, and those close by sway.
        double r0 = Layout.RopeY(x0, _width), r1 = Layout.RopeY(x1, _width);
        if ((y0 < r0) != (y1 < r1) && MathF.Abs(vy) > 220)
        {
            var kick = Math.Clamp(MathF.Abs(vy) / 1800f, 0.25f, 1.1f) * MathF.Sign(vy);
            LinkRope();
            // From wherever the rope is now, given a push.
            _physics.StartAnimation("Sag", Motion.Physical(_c, 90f, 4.2f, 1f, velocity: kick * 1.6f));
            var at = (x0 + x1) / 2;
            foreach (var card in _cards.Values)
            {
                var d = Math.Abs(Canvas.GetLeft(card) + card.Width / 2 - at);
                if (d < 240) card.Nudge((float)(0.4 + 1.2 * (1 - d / 240)) * (s_random.Next(2) == 0 ? -1 : 1), d / 1400);
            }
        }

        _lastPointer = p;
        _lastPointerTicks = now;
    }

    /// Resting on a photo, its neighbours make a little room: those beside
    /// it lean away more than those one further along.
    private void UpdateNeighbours()
    {
        var order = _cards.Values.Where(c => !c.Item.Falling).OrderBy(Canvas.GetLeft).ToList();
        var at = _hovered is null ? -1 : order.IndexOf(_hovered);
        for (var i = 0; i < order.Count; i++)
        {
            var gap = at < 0 ? 0 : i - at;
            var dx = Math.Abs(gap) switch { 1 => 7f, 2 => 2.5f, _ => 0f } * Math.Sign(gap);
            order[i].Lean(dx);
        }
    }
}
