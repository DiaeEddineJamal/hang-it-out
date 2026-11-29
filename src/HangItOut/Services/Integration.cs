using Microsoft.Win32;

namespace HangItOut.Services;

/// Where Hang It Out plugs into Windows for the current user only: the
/// "Hang on Hang It Out" item in File Explorer's right-click menu, and
/// opening at sign-in. No administrator rights, nothing outside HKCU.
internal static class Integration
{
    private const string Verb = "HangItOut";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static string Exe => Environment.ProcessPath ?? "";

    /// Pictures and text files offer "Hang on Hang It Out". On Windows 11 it
    /// is under "Show more options" until the packaged app adds it to the
    /// first menu.
    public static void RegisterHangVerb()
    {
        if (Exe.Length == 0) return;
        string[] kinds = [@"SystemFileAssociations\image", @"SystemFileAssociations\text", @"SystemFileAssociations\.md", @"SystemFileAssociations\.rtf"];
        foreach (var kind in kinds)
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{kind}\shell\{Verb}");
                key.SetValue("", "Hang on Hang It Out");
                key.SetValue("Icon", $"\"{Exe}\"");
                using var command = key.CreateSubKey("command");
                var wanted = $"\"{Exe}\" --hang \"%1\"";
                if (command.GetValue("") as string != wanted) command.SetValue("", wanted);
            }
            catch (Exception e)
            {
                Log.Write($"Could not register the Explorer item for {kind}: {e.Message}");
            }
        }
    }

    public static bool OpensAtLogin
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Verb) is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(Verb, $"\"{Exe}\"");
            else key.DeleteValue(Verb, throwOnMissingValue: false);
        }
    }
}
