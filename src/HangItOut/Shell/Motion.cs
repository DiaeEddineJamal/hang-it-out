using System.Numerics;
using Microsoft.UI.Composition;

namespace HangItOut.Shell;

/// Springs and curves, tuned to match the original. Every animation here
/// runs on the system compositor, not on the UI thread, so the line swings
/// smoothly at almost no CPU cost.
internal static class Motion
{
    /// A physical spring with unit mass, as SwiftUI's interpolatingSpring:
    /// natural frequency √k, damping ratio c / (2√k).
    public static ScalarKeyFrameAnimation Physical(Compositor c, float stiffness, float damping,
                                                   float final, float? initial = null, float velocity = 0)
    {
        double w0 = Math.Sqrt(stiffness);
        return Damped(c, w0, damping / (2 * w0), final, initial, velocity);
    }

    // The system's own springs (natural motion) stop short of where they
    // are going, by as much as a tenth of the way, and stay there: the line
    // ended up 24 px too high. These keyframes follow the exact motion of a
    // damped spring and always finish precisely on the target.

    private const int KeysPerSecond = 60;

    /// Plain decimals in brackets: the expression language reads neither
    /// exponents nor a sign straight after an operator.
    private static string N(double v) => "(" + v.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture) + ")";

    /// The two parts of a damped spring's motion at time t: how much of the
    /// starting offset is left, and how far the starting push has carried it.
    private static (double FromOffset, double FromPush) Response(double w0, double zeta, double t)
    {
        zeta = Math.Min(zeta, 0.995);
        double decay = zeta * w0, wd = w0 * Math.Sqrt(1 - zeta * zeta), e = Math.Exp(-decay * t);
        return (e * (Math.Cos(wd * t) + decay / wd * Math.Sin(wd * t)), e * Math.Sin(wd * t) / wd);
    }

    /// Until what is left of the motion is too small to see.
    private static int Steps(double w0, double zeta)
    {
        var seconds = Math.Clamp(Math.Log(400) / (Math.Min(zeta, 0.995) * w0), 0.15, 4);
        return Math.Max(2, (int)(seconds * KeysPerSecond));
    }

    private static ScalarKeyFrameAnimation Damped(Compositor c, double w0, double zeta, float to, float? from, float velocity)
    {
        var a = c.CreateScalarKeyFrameAnimation();
        var start = from is float f ? N(f) : "this.StartingValue";
        var linear = c.CreateLinearEasingFunction();
        var steps = Steps(w0, zeta);
        for (var i = 1; i < steps; i++)
        {
            var (offset, push) = Response(w0, zeta, i / (double)KeysPerSecond);
            a.InsertExpressionKeyFrame(i / (float)steps, $"{N(to)} + ({start} - {N(to)}) * {N(offset)} + {N(velocity * push)}", linear);
        }
        a.InsertKeyFrame(1f, to, linear);
        a.Duration = TimeSpan.FromSeconds(steps / (double)KeysPerSecond);
        return a;
    }

    /// A photo swinging on its clip: the exact motion of a lightly damped
    /// spring (stiffness k, damping c, unit mass) from wherever it is now,
    /// given a push of <paramref name="velocity"/> degrees per second, as
    /// keyframes. Unlike a natural-motion spring it ends as soon as the
    /// swing is too small to see, so the compositor can rest between gusts.
    public static ScalarKeyFrameAnimation Swing(Compositor c, float stiffness, float damping, float rest,
                                                float velocity, float? from = null)
    {
        double w0 = Math.Sqrt(stiffness), zeta = damping / (2 * w0);
        double decay = zeta * w0, wd = w0 * Math.Sqrt(1 - zeta * zeta);
        // Long enough for the biggest swing (16°, a new arrival plus a push)
        // to fall under 0.03°.
        var amplitude = Math.Abs(velocity) / wd + 16;
        var seconds = Math.Clamp(Math.Log(amplitude / 0.03) / decay, 1.5, 6);
        const int PerSecond = 30;
        var steps = (int)(seconds * PerSecond);

        // Plain decimals in brackets: the expression language reads neither
        // exponents nor a sign straight after an operator.
        static string N(double v) => "(" + v.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture) + ")";

        var a = c.CreateScalarKeyFrameAnimation();
        var start = from is float f ? N(f) : "this.StartingValue";
        var linear = c.CreateLinearEasingFunction();
        for (var i = 1; i <= steps; i++)
        {
            var t = i / (double)PerSecond;
            var e = Math.Exp(-decay * t);
            // Response to the starting offset (released from rest) and to the push.
            var fromOffset = e * (Math.Cos(wd * t) + decay / wd * Math.Sin(wd * t));
            var fromPush = velocity * e * Math.Sin(wd * t) / wd;
            a.InsertExpressionKeyFrame(i / (float)steps,
                $"{N(rest)} + ({start} - {N(rest)}) * {N(fromOffset)} + {N(fromPush)}", linear);
        }
        a.Duration = TimeSpan.FromSeconds(steps / (double)PerSecond);
        return a;
    }

    /// A spring described the way SwiftUI's spring(response:dampingFraction:) is.
    /// <paramref name="response"/> is the period of the undamped spring.
    public static ScalarKeyFrameAnimation Spring(Compositor c, float response, float dampingFraction,
                                                 float final, float? initial = null) =>
        Damped(c, 2 * Math.PI / response, dampingFraction, final, initial, 0);

    public static Vector3KeyFrameAnimation Spring(Compositor c, float response, float dampingFraction,
                                                  Vector3 final)
    {
        double w0 = 2 * Math.PI / response;
        var a = c.CreateVector3KeyFrameAnimation();
        var linear = c.CreateLinearEasingFunction();
        var steps = Steps(w0, dampingFraction);
        for (var i = 1; i < steps; i++)
        {
            var k = N(Response(w0, dampingFraction, i / (double)KeysPerSecond).FromOffset);
            string Axis(string axis, float to) => $"{N(to)} + (this.StartingValue.{axis} - {N(to)}) * {k}";
            a.InsertExpressionKeyFrame(i / (float)steps,
                $"Vector3({Axis("X", final.X)}, {Axis("Y", final.Y)}, {Axis("Z", final.Z)})", linear);
        }
        a.InsertKeyFrame(1f, final, linear);
        a.Duration = TimeSpan.FromSeconds(steps / (double)KeysPerSecond);
        return a;
    }

    public static ScalarKeyFrameAnimation Ease(Compositor c, float to, double seconds, CompositionEasingFunction easing,
                                               double delay = 0)
    {
        var a = c.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(1f, to, easing);
        a.Duration = TimeSpan.FromSeconds(seconds);
        if (delay > 0) a.DelayTime = TimeSpan.FromSeconds(delay);
        return a;
    }

    public static CompositionEasingFunction EaseOut(Compositor c) =>
        c.CreateCubicBezierEasingFunction(new Vector2(0f, 0f), new Vector2(0.58f, 1f));

    public static CompositionEasingFunction EaseIn(Compositor c) =>
        c.CreateCubicBezierEasingFunction(new Vector2(0.42f, 0f), new Vector2(1f, 1f));

    /// Close to spring(response 0.55, damping 0.78): photos making room or
    /// closing a gap glide over with a hint of settle.
    public static CompositionEasingFunction Glide(Compositor c) =>
        c.CreateCubicBezierEasingFunction(new Vector2(0.25f, 1f), new Vector2(0.3f, 1f));

    /// The velocity, in degrees per second, that swings a spring of the
    /// breeze's stiffness out to about <paramref name="degrees"/> before it
    /// comes back: peak ≈ v / ω · e^(−ζω·t_peak) for this light damping.
    public static float ImpulseFor(float degrees) => degrees * 7.95f;
}
