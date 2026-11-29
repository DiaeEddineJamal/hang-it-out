using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace HangItOut.Shell;

/// A minimal aluminium clip: a brushed metal pill with a slot where it grips
/// the line, and a soft shadow so it reads on any background.
public sealed partial class Clothespin : UserControl
{
    public Clothespin()
    {
        InitializeComponent();
        Shadows.Attach(Metal, ShadowHost, blur: 4f, offsetY: 1.5f, opacity: 0.30f);
    }

    /// Silver for what comes and goes, space grey for what you pinned.
    public bool Pinned
    {
        get => _pinned;
        set
        {
            if (_pinned == value) return;
            _pinned = value;
            Metal.Fill = (Brush)Resources[value ? "SpaceGrey" : "Silver"];
            Metal.Stroke = (Brush)Resources[value ? "SpaceGreyEdge" : "SilverEdge"];
            // A darker slot on the darker metal.
            Slot.Fill = new SolidColorBrush(value
                ? Windows.UI.Color.FromArgb(0x8C, 0, 0, 0)
                : Windows.UI.Color.FromArgb(0x52, 0, 0, 0));
        }
    }
    private bool _pinned;
}
