using System.Text;
using System.Text.RegularExpressions;

namespace HangItOut.Model;

/// What a copied text shows on the line: its first line as a title and the
/// rest as the body, or the whole of it as code, and when it was copied.
internal sealed partial record Note(string Title, string Body, bool Code, DateTime Date, Uri? Link = null, bool Markdown = false)
{
    /// About two lines of a card in bold.
    private const int TitleLimit = 60;

    public static Note? Read(string path)
    {
        string text;
        var monospaced = false;
        try
        {
            if (path.EndsWith(".rtf", StringComparison.OrdinalIgnoreCase))
            {
                var rtf = File.ReadAllText(path, Encoding.Latin1);
                text = Rtf.PlainText(rtf);
                monospaced = Rtf.IsMonospaced(rtf);
            }
            else
            {
                text = File.ReadAllText(path, Encoding.UTF8);
            }
        }
        catch (IOException)
        {
            return null;
        }

        if (text.Length > 4000) text = text[..4000];
        var date = File.GetCreationTime(path);
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return null;

        if (WebAddress(trimmed) is { } link)
        {
            var host = link.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? link.Host[4..] : link.Host;
            return new Note(host, trimmed, false, date, link);
        }

        var lines = trimmed.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        var first = lines[0].Trim();
        var rest = string.Join('\n', lines.Skip(1)).Trim();

        // Markdown before code: a list can look like code at a glance.
        if (path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || (!monospaced && LooksLikeMarkdown(trimmed)))
        {
            if (HeadingRegex().Match(first) is { Success: true } heading)
                return new Note(heading.Groups[1].Value.Trim(), rest, false, date, Markdown: true);
            if (StartsBlock(first) || first.Length > TitleLimit)
                return new Note("", trimmed, false, date, Markdown: true);
            return new Note(first, rest, false, date, Markdown: true);
        }

        if (monospaced || LooksLikeCode(trimmed)) return new Note("", trimmed, true, date);

        // A title is short. A long first line is the start of a paragraph,
        // as most copied text is: then it all reads as body.
        return first.Length > TitleLimit
            ? new Note("", trimmed, false, date)
            : new Note(first, rest, false, date);
    }

    /// The whole copy is one web address, and nothing else.
    public static Uri? WebAddress(string text)
    {
        if (text.Length == 0 || text.Any(char.IsWhiteSpace)) return null;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;
        return uri.Scheme is "http" or "https" && uri.Host.Contains('.') ? uri : null;
    }

    /// What follows the site, for the line under it: "/reel/DfhgD7X". The
    /// query is left out: it is mostly tracking.
    public string LinkPath => Link is { AbsolutePath: var p } && p != "/" ? Uri.UnescapeDataString(p) : "";

    /// "Today, 16:02" or "28/11/2026, 09:15", in the system's own format.
    public string DateText
    {
        get
        {
            var time = Date.ToString("t");
            if (Date.Date == DateTime.Today) return Loc.F("Today, %@", time);
            if (Date.Date == DateTime.Today.AddDays(-1)) return Loc.F("Yesterday, %@", time);
            return $"{Date:d}, {time}";
        }
    }

    /// Several lines that are indented, end like code or are full of the
    /// symbols prose rarely uses.
    private static bool LooksLikeCode(string text)
    {
        var lines = text.Split('\n').Where(l => l.Trim().Length > 0).ToArray();
        if (lines.Length < 2) return false;
        string[] endings = ["{", "}", ";", "\\", ")", "=>", "->"];
        var codeLike = lines.Count(l => l.StartsWith("  ") || l.StartsWith('\t') || endings.Any(e => l.TrimEnd('\r').EndsWith(e)));
        var symbols = text.Count(c => "{}[]();=<>$#|\\".Contains(c));
        return codeLike * 2 >= lines.Length || symbols * 12 >= text.Length;
    }

    private static bool LooksLikeMarkdown(string text)
    {
        var lines = text.Split('\n');
        var marks = lines.Count(l => HeadingRegex().IsMatch(l) || StartsBlock(l))
                    + BoldRegex().Matches(text).Count;
        return marks >= 2 || HeadingRegex().IsMatch(lines[0]);
    }

    /// A list item, a quote or a code fence.
    private static bool StartsBlock(string line)
    {
        var t = line.TrimStart();
        return t.StartsWith("- ") || t.StartsWith("* ") || t.StartsWith("> ") || t.StartsWith("```")
               || ListNumberRegex().IsMatch(t);
    }

    [GeneratedRegex(@"^#{1,6}\s+(.+)$")]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"\*\*[^*\n]+\*\*")]
    private static partial Regex BoldRegex();

    [GeneratedRegex(@"^\d+[.)]\s")]
    private static partial Regex ListNumberRegex();
}

/// Just enough RTF reading to show a copied text's words on its card.
internal static partial class Rtf
{
    public static string PlainText(string rtf)
    {
        var sb = new StringBuilder(rtf.Length / 2);
        var skipDepth = int.MaxValue;
        var depth = 0;
        var ucSkip = 1;
        for (var i = 0; i < rtf.Length; i++)
        {
            var c = rtf[i];
            if (c == '{') { depth++; continue; }
            if (c == '}') { if (depth == skipDepth) skipDepth = int.MaxValue; depth--; continue; }
            if (c is '\r' or '\n') continue;
            if (c != '\\')
            {
                if (depth < skipDepth) sb.Append(c);
                continue;
            }
            if (i + 1 >= rtf.Length) break;
            var next = rtf[i + 1];
            if (next is '\\' or '{' or '}')
            {
                if (depth < skipDepth) sb.Append(next);
                i++;
                continue;
            }
            if (next == '\'')
            {
                if (i + 3 < rtf.Length && depth < skipDepth &&
                    byte.TryParse(rtf.AsSpan(i + 2, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
                    sb.Append(Encoding.Latin1.GetString([b]));
                i += 3;
                continue;
            }
            if (next == '*') { if (skipDepth == int.MaxValue) skipDepth = depth; i++; continue; }

            // A control word and its optional number.
            var j = i + 1;
            while (j < rtf.Length && char.IsAsciiLetter(rtf[j])) j++;
            var word = rtf[(i + 1)..j];
            var numStart = j;
            if (j < rtf.Length && (rtf[j] == '-' || char.IsAsciiDigit(rtf[j]))) { j++; while (j < rtf.Length && char.IsAsciiDigit(rtf[j])) j++; }
            int.TryParse(rtf.AsSpan(numStart, j - numStart), out var arg);
            if (j < rtf.Length && rtf[j] == ' ') j++;
            i = j - 1;

            if (word is "fonttbl" or "colortbl" or "stylesheet" or "info" or "pict" or "header" or "footer" or "listtable" or "listoverridetable")
            {
                if (skipDepth == int.MaxValue) skipDepth = depth;
                continue;
            }
            if (depth >= skipDepth) continue;
            switch (word)
            {
                case "par" or "line" or "row": sb.Append('\n'); break;
                case "tab" or "cell": sb.Append('\t'); break;
                case "uc": ucSkip = arg; break;
                case "u":
                    sb.Append((char)(arg < 0 ? arg + 65536 : arg));
                    i += ucSkip; // the stand-in for readers without Unicode
                    break;
            }
        }
        return sb.ToString();
    }

    /// Whether the text starts in a fixed-pitch font, as code copied from an
    /// editor does.
    public static bool IsMonospaced(string rtf) => MonoFontRegex().IsMatch(rtf.Length > 4000 ? rtf[..4000] : rtf);

    [GeneratedRegex(@"\\f0[^;]*?(Consolas|Cascadia|Courier|Mono|Menlo|Lucida Console)", RegexOptions.IgnoreCase)]
    private static partial Regex MonoFontRegex();
}
