using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Shapes;

namespace HangItOut.Shell;

/// Soft drop shadows that follow a shape's exact outline, rounded corners
/// and all, drawn by the compositor.
internal static class Shadows
{
    /// Hangs a shadow of <paramref name="shape"/> on <paramref name="host"/>,
    /// an empty element laid out right behind the shape at the same size.
    public static DropShadow Attach(Shape shape, FrameworkElement host, float blur, float offsetY, float opacity)
    {
        var hostVisual = ElementCompositionPreview.GetElementVisual(host);
        var c = hostVisual.Compositor;

        var shadow = c.CreateDropShadow();
        shadow.Mask = shape.GetAlphaMask();
        shadow.BlurRadius = blur;
        shadow.Offset = new System.Numerics.Vector3(0, offsetY, 0);
        shadow.Color = Colors.Black;
        shadow.Opacity = opacity;

        var sprite = c.CreateSpriteVisual();
        sprite.Shadow = shadow;
        // Sized once and again only when the host changes. (An expression
        // binding would be re-evaluated every frame and keep the compositor,
        // and the CPU, busy.)
        sprite.Size = new System.Numerics.Vector2((float)host.Width, (float)host.Height);
        host.SizeChanged += (_, e) =>
            sprite.Size = new System.Numerics.Vector2((float)e.NewSize.Width, (float)e.NewSize.Height);

        ElementCompositionPreview.SetElementChildVisual(host, sprite);
        return shadow;
    }
}
