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
    public static SpringScalarNaturalMotionAnimation Physical(Compositor c, float stiffness, float damping,
                                                             float final, float? initial = null, float velocity = 0)
    {
        var w0 = MathF.Sqrt(stiffness);
        var a = c.CreateSpringScalarAnimation();
        a.Period = TimeSpan.FromSeconds(2 * MathF.PI / w0);
        a.DampingRatio = damping / (2 * w0);
        a.FinalValue = final;
        if (initial is float i) a.InitialValue = i;
        a.InitialVelocity = velocity;
        return a;
    }

    /// A spring described the way SwiftUI's spring(response:dampingFraction:) is.
    public static SpringScalarNaturalMotionAnimation Spring(Compositor c, float response, float dampingFraction,
                                                           float final, float? initial = null)
    {
        var a = c.CreateSpringScalarAnimation();
        a.Period = TimeSpan.FromSeconds(response);
        a.DampingRatio = dampingFraction;
        a.FinalValue = final;
        if (initial is float i) a.InitialValue = i;
        return a;
    }

    public static SpringVector3NaturalMotionAnimation Spring(Compositor c, float response, float dampingFraction,
                                                            Vector3 final)
    {
        var a = c.CreateSpringVector3Animation();
        a.Period = TimeSpan.FromSeconds(response);
        a.DampingRatio = dampingFraction;
        a.FinalValue = final;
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
