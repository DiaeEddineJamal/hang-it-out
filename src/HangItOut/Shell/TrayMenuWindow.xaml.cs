using HangItOut.Native;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;
using Windows.Graphics;

namespace HangItOut.Shell;

/// The tray menu as a real Windows 11 menu: Fluent, with submenus and check
/// marks, light or dark with the system. It opens from an invisible pixel
/// at the pointer and goes when you click away.
public sealed partial class TrayMenuWindow : Window
{
    private readonly nint _hwnd;

    public TrayMenuWindow()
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
        var ex = Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE) | Win32.WS_EX_TOOLWINDOW;
        Win32.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, ex);
    }

    /// Opens the menu at the pointer, in screen pixels.
    internal void ShowMenu(int x, int y, IReadOnlyList<MenuEntry?> entries)
    {
        Log.Write($"Tray menu at {x},{y}");
        AppWindow.MoveAndResize(new RectInt32(x, y, 1, 1));
        AppWindow.Show(true);
        Activate();
        Win32.SetForegroundWindow(_hwnd);

        var menu = new MenuFlyout { ShouldConstrainToRootBounds = false };
        foreach (var item in Build(entries)) menu.Items.Add(item);
        menu.Closed += (_, _) => AppWindow.Hide();
        void Open() => menu.ShowAt(Root, new FlyoutShowOptions { Position = new Point(0, 0), Placement = FlyoutPlacementMode.Auto });
        // The first time, the window's content is not ready until it has loaded.
        if (Root.IsLoaded) Open();
        else
        {
            void Loaded(object s, RoutedEventArgs e)
            {
                Root.Loaded -= Loaded;
                Open();
            }
            Root.Loaded += Loaded;
        }
    }

    private static IEnumerable<MenuFlyoutItemBase> Build(IReadOnlyList<MenuEntry?> entries)
    {
        foreach (var entry in entries)
        {
            if (entry is null)
            {
                yield return new MenuFlyoutSeparator();
                continue;
            }
            var text = entry.Text.Split('\t');
            if (entry.Children is { } children)
            {
                var sub = new MenuFlyoutSubItem { Text = text[0], IsEnabled = entry.Enabled };
                if (entry.Glyph is { } glyph) sub.Icon = new FontIcon { Glyph = glyph };
                foreach (var child in Build(children)) sub.Items.Add(child);
                yield return sub;
                continue;
            }
            MenuFlyoutItem item = entry.Checkable
                ? new ToggleMenuFlyoutItem { IsChecked = entry.Checked }
                : new MenuFlyoutItem();
            item.Text = text[0];
            item.IsEnabled = entry.Enabled;
            if (text.Length > 1) item.KeyboardAcceleratorTextOverride = text[1];
            if (entry.Glyph is { } icon) item.Icon = new FontIcon { Glyph = icon };
            if (entry.Action is { } action) item.Click += (_, _) => action();
            yield return item;
        }
    }
}
