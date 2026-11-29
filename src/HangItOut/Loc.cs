using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HangItOut;

/// The app's words in the language Windows speaks. Each string is written in
/// English in the code and looked up in Strings/<language>.json, as the
/// original looks up its Localizable.strings; anything missing stays English.
internal static class Loc
{
    private static readonly Dictionary<string, string> s_strings = Load();

    public static string Language { get; private set; } = "en";

    public static string T(string english) => s_strings.TryGetValue(english, out var t) ? t : english;

    /// A string with "%d" or "%@" filled in, in order.
    public static string F(string english, params object[] values)
    {
        var text = T(english);
        foreach (var v in values)
        {
            var at = text.IndexOfAny(['%']);
            while (at >= 0 && at + 1 < text.Length && text[at + 1] is not ('d' or '@')) at = text.IndexOf('%', at + 1);
            if (at < 0) break;
            text = text[..at] + Convert.ToString(v, CultureInfo.CurrentCulture) + text[(at + 2)..];
        }
        return text;
    }

    private static Dictionary<string, string> Load()
    {
        // The languages the original speaks, matched to Windows' own.
        string[] supported = ["es", "gl", "fr", "pt-BR", "it", "ja", "ko", "zh-Hans", "tr", "az", "hi", "vi", "el", "ru"];
        foreach (var culture in Cultures())
        {
            var match = supported.FirstOrDefault(s =>
                string.Equals(s, culture.Name, StringComparison.OrdinalIgnoreCase) ||
                (s == "zh-Hans" && culture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) && !culture.Name.Contains("Hant") && !culture.Name.EndsWith("TW") && !culture.Name.EndsWith("HK")) ||
                (s == "pt-BR" && culture.TwoLetterISOLanguageName == "pt") ||
                (s.Length == 2 && culture.TwoLetterISOLanguageName == s));
            if (culture.TwoLetterISOLanguageName == "en") return [];
            if (match is null) continue;
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"HangItOut.Strings.{match}.json");
            if (stream is null) continue;
            Language = match;
            return JsonSerializer.Deserialize(stream, StringsJson.Default.DictionaryStringString) ?? [];
        }
        return [];
    }

    private static IEnumerable<CultureInfo> Cultures()
    {
        // HANGITOUT_LANGUAGE picks one for testing; else Windows' display language.
        if (Environment.GetEnvironmentVariable("HANGITOUT_LANGUAGE") is { Length: > 0 } forced)
            yield return CultureInfo.GetCultureInfo(forced);
        foreach (var name in Windows.System.UserProfile.GlobalizationPreferences.Languages)
            yield return CultureInfo.GetCultureInfo(name);
        yield return CultureInfo.CurrentUICulture;
    }
}

[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class StringsJson : JsonSerializerContext;
