using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.ApplicationModel;

namespace HangItOut.Services;

/// Where Hang It Out plugs into Windows for the current user only: the
/// "Hang on Hang It Out" item in File Explorer's right-click menu, and
/// opening at sign-in. No administrator rights, nothing outside HKCU.
///
/// Installed from the MSIX package, both come from its manifest instead:
/// the item sits in Windows 11's first menu (packaging\AppxManifest.xml and
/// src\HangItOut.Shell), and opening at sign-in is a startup task the user
/// can also switch in Settings › Apps › Startup.
internal static partial class Integration
{
    private const string Verb = "HangItOut";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    /// The startup task's Id in the package manifest.
    private const string StartupTaskId = "HangItOutStartup";

    private static string Exe => Environment.ProcessPath ?? "";

    /// Running from the installed MSIX package.
    public static bool IsPackaged { get; } = DetectPackage();

    private static bool DetectPackage()
    {
        uint length = 0;
        // APPMODEL_ERROR_NO_PACKAGE (15700): a plain, unpackaged process.
        return GetCurrentPackageFullName(ref length, 0) != 15700;
    }

    [LibraryImport("kernel32.dll")]
    private static partial int GetCurrentPackageFullName(ref uint length, nint name);

    /// Pictures and text files offer "Hang on Hang It Out". Unpackaged, on
    /// Windows 11 it is under "Show more options"; the package adds it to the
    /// first menu itself, so nothing is written then.
    public static void RegisterHangVerb()
    {
        if (IsPackaged || Exe.Length == 0) return;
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
            if (IsPackaged) return Task()?.State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Verb) is string;
        }
        set
        {
            if (IsPackaged)
            {
                if (Task() is not { } task) return;
                if (value) task.RequestEnableAsync().AsTask().GetAwaiter().GetResult();
                else task.Disable();
                return;
            }
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(Verb, $"\"{Exe}\"");
            else key.DeleteValue(Verb, throwOnMissingValue: false);
        }
    }

    private static StartupTask? Task()
    {
        try
        {
            return StartupTask.GetAsync(StartupTaskId).AsTask().GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            Log.Write($"No startup task: {e.Message}");
            return null;
        }
    }
}
