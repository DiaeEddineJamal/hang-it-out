using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace HangItOut.Shell;

/// A small wooden clothespin with a steel spring, the same as on the app's
/// icon, and a soft shadow so it reads on any background.
public sealed partial class Clothespin : UserControl
{
    public Clothespin()
    {
        InitializeComponent();
        Shadows.Attach(Wood, ShadowHost, blur: 4f, offsetY: 1.5f, opacity: 0.32f);
    }

    /// Maple for what comes and goes, walnut for what you pinned.
    public bool Pinned
    {
        get => _pinned;
        set
        {
            if (_pinned == value) return;
            _pinned = value;
            Wood.Fill = (Brush)Resources[value ? "Walnut" : "Maple"];
            Wood.Stroke = (Brush)Resources[value ? "WalnutEdge" : "MapleEdge"];
            Grain.Stroke = new SolidColorBrush(value
                ? Windows.UI.Color.FromArgb(0x30, 0x1A, 0x0C, 0x04)
                : Windows.UI.Color.FromArgb(0x22, 0x60, 0x3A, 0x10));
            Slot.Fill = new SolidColorBrush(value
                ? Windows.UI.Color.FromArgb(0x99, 0x1A, 0x0C, 0x04)
                : Windows.UI.Color.FromArgb(0x66, 0x40, 0x2A, 0x10));
        }
    }
    private bool _pinned;
}
