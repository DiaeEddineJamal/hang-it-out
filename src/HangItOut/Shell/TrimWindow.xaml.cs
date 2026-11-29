using HangItOut.Model;
using HangItOut.Native;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.Media.Core;
using Windows.Media.Editing;
using Windows.Storage;

namespace HangItOut.Shell;

/// Press and hold a screen recording to trim it: choose where it starts and
/// ends, and a trimmed copy takes its place on the line.
public sealed partial class TrimWindow : Window
{
    private readonly Pegged _item;
    private double _duration;

    /// The trimmed copy is saved and ready to hang in place of the original.
    internal event Action<Pegged, string>? Trimmed;

    internal TrimWindow(Pegged item)
    {
        InitializeComponent();
        _item = item;
        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        AppIcon.Apply(AppWindow);
        Caption.Text = Loc.F("Trim %@", Path.GetFileName(item.Path));
        Title = Loc.T("Trim recording");
        StartsAt.Text = Loc.T("Starts at");
        EndsAt.Text = Loc.T("Ends at");
        CancelButton.Content = Loc.T("Cancel");
        SaveButton.Content = Loc.T("Save trimmed copy");

        var monitor = Win32.MonitorUnderCursor();
        var work = Win32.MonitorInfo(monitor).rcWork;
        int w = (int)(work.Width * 0.5), h = (int)(work.Height * 0.66);
        AppWindow.MoveAndResize(new RectInt32(work.Left + (work.Width - w) / 2, work.Top + (work.Height - h) / 2, w, h));

        Player.Source = MediaSource.CreateFromUri(new Uri(item.Path));
        Player.MediaPlayer.MediaOpened += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            _duration = Player.MediaPlayer.PlaybackSession.NaturalDuration.TotalSeconds;
            StartSlider.Maximum = EndSlider.Maximum = _duration;
            EndSlider.Value = _duration;
            Update();
        });
        StartSlider.ValueChanged += (_, _) =>
        {
            if (StartSlider.Value > EndSlider.Value - 0.5) StartSlider.Value = Math.Max(0, EndSlider.Value - 0.5);
            Player.MediaPlayer.PlaybackSession.Position = TimeSpan.FromSeconds(StartSlider.Value);
            Update();
        };
        EndSlider.ValueChanged += (_, _) =>
        {
            if (EndSlider.Value < StartSlider.Value + 0.5) EndSlider.Value = Math.Min(_duration, StartSlider.Value + 0.5);
            Player.MediaPlayer.PlaybackSession.Position = TimeSpan.FromSeconds(EndSlider.Value);
            Update();
        };
        CancelButton.Click += (_, _) => Close();
        SaveButton.Click += async (_, _) => await SaveAsync();
        Closed += (_, _) => Player.Source = null;
    }

    private void Update()
    {
        StartLabel.Text = Format(StartSlider.Value);
        EndLabel.Text = $"{Format(EndSlider.Value)}  ·  {Loc.F("%@ long", Format(EndSlider.Value - StartSlider.Value))}";
        SaveButton.IsEnabled = StartSlider.Value > 0.05 || EndSlider.Value < _duration - 0.05;
    }

    private static string Format(double seconds) => TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600 ? @"h\:mm\:ss\.f" : @"m\:ss\.f");

    private async Task SaveAsync()
    {
        SaveButton.IsEnabled = CancelButton.IsEnabled = false;
        Working.IsActive = true;
        Player.MediaPlayer.Pause();
        try
        {
            var source = await StorageFile.GetFileFromPathAsync(_item.Path);
            var clip = await MediaClip.CreateFromFileAsync(source);
            clip.TrimTimeFromStart = TimeSpan.FromSeconds(StartSlider.Value);
            clip.TrimTimeFromEnd = TimeSpan.FromSeconds(Math.Max(0, _duration - EndSlider.Value));
            var composition = new MediaComposition();
            composition.Clips.Add(clip);

            var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(_item.Path)!);
            var name = Path.GetFileNameWithoutExtension(_item.Path) + " (trimmed).mp4";
            var target = await folder.CreateFileAsync(name, CreationCollisionOption.GenerateUniqueName);
            await composition.RenderToFileAsync(target, MediaTrimmingPreference.Precise);
            Trimmed?.Invoke(_item, target.Path);
            Close();
        }
        catch (Exception e)
        {
            Log.Write($"Trim failed: {e.Message}");
            Working.IsActive = false;
            SaveButton.IsEnabled = CancelButton.IsEnabled = true;
            Win32.MessageBeep(0);
        }
    }
}
