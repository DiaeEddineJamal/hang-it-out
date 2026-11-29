using HangItOut.Model;
using HangItOut.Shell;
using HangItOut.Watchers;
using Microsoft.UI.Xaml;

namespace HangItOut;

public partial class App : Application
{
    private Line? _line;
    private LineWindow? _window;
    private TrayIcon? _tray;
    private ScreenshotFolder? _screenshots;

    public App()
    {
        InitializeComponent();
        // The line window hides rather than closes; the app lives in the tray.
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Command line, for development:
        //   --folder <path>  watch this folder instead of Pictures\Screenshots
        //   --reveal         bring the line down at start
        var argv = Environment.GetCommandLineArgs();
        var folderIndex = Array.IndexOf(argv, "--folder");
        var folder = folderIndex >= 0 && folderIndex + 1 < argv.Length ? argv[folderIndex + 1] : ScreenshotFolder.DefaultFolder();

        _line = new Line();
        _window = new LineWindow(_line);

        _tray = new TrayIcon { IsLineShown = () => _window.IsRevealed };
        _tray.ToggleRequested += _window.Toggle;
        _tray.QuitRequested += Quit;

        _screenshots = new ScreenshotFolder(folder, _window.DispatcherQueue);
        foreach (var path in _screenshots.Newest(_line.MaxItems))
        {
            if (await Thumbnails.LoadAsync(path) is { } item) _line.Add(item);
        }
        _screenshots.Created += async path =>
        {
            if (_line.Contains(path)) return;
            if (await Thumbnails.LoadAsync(path) is not { } item || _line.Contains(path)) return;
            // The line comes down for a moment and the new photo drops on.
            _window.Reveal(peekFor: 2.5);
            _line.Add(item);
        };

        if (argv.Contains("--reveal")) _window.Reveal(onPurpose: true);
    }

    private void Quit()
    {
        _screenshots?.Dispose();
        _tray?.Dispose();
        _window?.Shutdown();
        Exit();
    }
}
