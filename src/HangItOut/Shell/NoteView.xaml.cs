using System.Text.RegularExpressions;
using HangItOut.Model;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace HangItOut.Shell;

/// Copied text drawn as a sheet: its first line as a bold title, the rest
/// below, code in a monospaced block, a link as its site and path, and the
/// time it was copied. Drawn for a card 136 wide and scaled from there.
public sealed partial class NoteView : UserControl
{
    public const double DesignWidth = 136;

    internal NoteView(Note note)
    {
        InitializeComponent();
        Width = DesignWidth;
        When.Text = note.DateText;
        Words.SizeChanged += (_, e) =>
            Words.Clip = new RectangleGeometry { Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };

        if (note.Link is not null)
        {
            LinkPanel.Visibility = Visibility.Visible;
            Site.Text = note.Title;
            LinkPath.Text = note.LinkPath;
            LinkPath.Visibility = note.LinkPath.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        if (note.Code)
        {
            CodePanel.Visibility = Visibility.Visible;
            Code.Text = string.Join('\n', note.Body.Split('\n').Take(14));
            return;
        }
        if (note.Title.Length > 0)
        {
            Title.Visibility = Visibility.Visible;
            Title.FontSize = note.Body.Length == 0 ? 12.5 : 11;
            Fill(Title.Inlines, note.Title, note.Markdown);
        }
        if (note.Body.Length > 0)
        {
            Body.Visibility = Visibility.Visible;
            // Without a title, the words are the note: a little bigger.
            Body.FontSize = note.Title.Length == 0 ? 9.5 : 8.5;
            var lines = note.Body.Split('\n').Take(16);
            var first = true;
            foreach (var raw in lines)
            {
                if (!first) Body.Inlines.Add(new LineBreak());
                first = false;
                Fill(Body.Inlines, note.Markdown ? Bullet(raw) : raw, note.Markdown);
            }
        }
    }

    /// The height the text would like at the design width.
    public double NaturalHeight()
    {
        Measure(new Size(DesignWidth, double.PositiveInfinity));
        return DesiredSize.Height;
    }

    /// "- item" reads as "• item"; a heading as its words.
    private static string Bullet(string line)
    {
        var t = line.TrimEnd('\r');
        var m = ListRegex().Match(t);
        if (m.Success) return m.Groups[1].Value + "•  " + t[m.Length..];
        var h = HeadingRegex().Match(t);
        return h.Success ? h.Groups[1].Value : t;
    }

    /// Plain text, or Markdown's **bold**, *italic* and `code`.
    private static void Fill(InlineCollection inlines, string text, bool markdown)
    {
        text = text.TrimEnd('\r');
        if (!markdown)
        {
            inlines.Add(new Run { Text = text });
            return;
        }
        var at = 0;
        foreach (Match m in InlineRegex().Matches(text))
        {
            if (m.Index > at) inlines.Add(new Run { Text = text[at..m.Index] });
            if (m.Groups["bold"].Success)
                inlines.Add(new Run { Text = m.Groups["bold"].Value, FontWeight = FontWeights.Bold });
            else if (m.Groups["italic"].Success)
                inlines.Add(new Run { Text = m.Groups["italic"].Value, FontStyle = Windows.UI.Text.FontStyle.Italic });
            else
                inlines.Add(new Run { Text = m.Groups["code"].Value, FontFamily = new FontFamily("Cascadia Mono, Consolas") });
            at = m.Index + m.Length;
        }
        if (at < text.Length) inlines.Add(new Run { Text = text[at..] });
    }

    [GeneratedRegex(@"\*\*(?<bold>[^*]+)\*\*|\*(?<italic>[^*\s][^*]*)\*|`(?<code>[^`]+)`")]
    private static partial Regex InlineRegex();

    [GeneratedRegex(@"^(\s*)(?:[-*+]|\d+[.)])\s+")]
    private static partial Regex ListRegex();

    [GeneratedRegex(@"^#{1,6}\s+(.+)$")]
    private static partial Regex HeadingRegex();
}
