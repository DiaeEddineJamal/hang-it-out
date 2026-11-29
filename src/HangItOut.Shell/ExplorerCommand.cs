using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace HangItOut.Shell;

/// "Hang on Hang It Out", for pictures and text files, in File Explorer's
/// right-click menu. A COM server written by hand: two objects that live for
/// as long as the DLL (so counting references is not needed), each a pointer
/// to a table of functions. Choosing the item starts Hang It Out with the
/// selected files; a running Hang It Out takes them over and the new one quits.
internal static unsafe class ExplorerCommand
{
    /// The class Windows asks for; the same Id is in the package manifest.
    private static readonly Guid Clsid = new("820D7DB4-97DA-4311-A2A7-2DFECDC7BEA1");

    private static readonly Guid IID_IUnknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid IID_IClassFactory = new("00000001-0000-0000-C000-000000000046");
    private static readonly Guid IID_IExplorerCommand = new("A08CE4D0-FA25-44AB-B57C-C7B1C323E0B9");

    private const int S_OK = 0, S_FALSE = 1;
    private const int E_NOTIMPL = unchecked((int)0x80004001), E_NOINTERFACE = unchecked((int)0x80004002);
    private const int E_POINTER = unchecked((int)0x80004003), E_FAIL = unchecked((int)0x80004005);
    private const int CLASS_E_CLASSNOTAVAILABLE = unchecked((int)0x80040111), CLASS_E_NOAGGREGATION = unchecked((int)0x80040110);
    private const uint SIGDN_FILESYSPATH = 0x80058000;

    // Each object is a single pointer to its function table.
    private static readonly nint* s_factory = Make(
        (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&FactoryQueryInterface,
        (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&AddRef,
        (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Release,
        (nint)(delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)&CreateInstance,
        (nint)(delegate* unmanaged[Stdcall]<nint, int, int>)&LockServer);

    private static readonly nint* s_command = Make(
        (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&CommandQueryInterface,
        (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&AddRef,
        (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Release,
        (nint)(delegate* unmanaged[Stdcall]<nint, nint, char**, int>)&GetTitle,
        (nint)(delegate* unmanaged[Stdcall]<nint, nint, char**, int>)&GetIcon,
        (nint)(delegate* unmanaged[Stdcall]<nint, nint, char**, int>)&GetToolTip,
        (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, int>)&GetCanonicalName,
        (nint)(delegate* unmanaged[Stdcall]<nint, nint, int, uint*, int>)&GetState,
        (nint)(delegate* unmanaged[Stdcall]<nint, nint, nint, int>)&Invoke,
        (nint)(delegate* unmanaged[Stdcall]<nint, uint*, int>)&GetFlags,
        (nint)(delegate* unmanaged[Stdcall]<nint, nint*, int>)&EnumSubCommands);

    private static nint* Make(params nint[] functions)
    {
        var table = (nint*)NativeMemory.Alloc((nuint)(functions.Length * sizeof(nint)));
        for (var i = 0; i < functions.Length; i++) table[i] = functions[i];
        var obj = (nint*)NativeMemory.Alloc((nuint)sizeof(nint));
        *obj = (nint)table;
        return obj;
    }

    // MARK: What Windows calls

    [UnmanagedCallersOnly(EntryPoint = "DllGetClassObject", CallConvs = [typeof(CallConvStdcall)])]
    private static int DllGetClassObject(Guid* clsid, Guid* iid, nint* result)
    {
        if (result is null) return E_POINTER;
        *result = 0;
        if (*clsid != Clsid) return CLASS_E_CLASSNOTAVAILABLE;
        return Query((nint)s_factory, IID_IClassFactory, iid, result);
    }

    /// QueryInterface for an object that is IUnknown and one interface more.
    private static int Query(nint self, Guid own, Guid* iid, nint* result)
    {
        if (result is null) return E_POINTER;
        if (*iid == IID_IUnknown || *iid == own) { *result = self; return S_OK; }
        *result = 0;
        return E_NOINTERFACE;
    }

    /// Never unloaded: the objects are static.
    [UnmanagedCallersOnly(EntryPoint = "DllCanUnloadNow", CallConvs = [typeof(CallConvStdcall)])]
    private static int DllCanUnloadNow() => S_FALSE;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(nint self) => 2;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Release(nint self) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FactoryQueryInterface(nint self, Guid* iid, nint* result) => Query(self, IID_IClassFactory, iid, result);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateInstance(nint self, nint outer, Guid* iid, nint* result)
    {
        if (result is null) return E_POINTER;
        *result = 0;
        if (outer != 0) return CLASS_E_NOAGGREGATION;
        return Query((nint)s_command, IID_IExplorerCommand, iid, result);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int LockServer(nint self, int locking) => S_OK;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CommandQueryInterface(nint self, Guid* iid, nint* result) => Query(self, IID_IExplorerCommand, iid, result);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetTitle(nint self, nint items, char** name) => Text(Title(), name);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetIcon(nint self, nint items, char** icon) => Text($"{AppPath()},0", icon);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetToolTip(nint self, nint items, char** tip)
    {
        *tip = null;
        return E_NOTIMPL;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetCanonicalName(nint self, Guid* name)
    {
        *name = Clsid;
        return S_OK;
    }

    /// Always offered, enabled (ECS_ENABLED) for the kinds of file listed in the manifest.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetState(nint self, nint items, int okToBeSlow, uint* state)
    {
        *state = 0;
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Invoke(nint self, nint items, nint bindContext)
    {
        try
        {
            var paths = Paths(items);
            if (paths.Count == 0) return S_OK;
            var start = new ProcessStartInfo(AppPath()) { UseShellExecute = false };
            start.ArgumentList.Add("--hang");
            foreach (var path in paths) start.ArgumentList.Add(path);
            Process.Start(start)?.Dispose();
            return S_OK;
        }
        catch
        {
            return E_FAIL;
        }
    }

    /// ECF_DEFAULT: a plain item, no submenu.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetFlags(nint self, uint* flags)
    {
        *flags = 0;
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int EnumSubCommands(nint self, nint* commands)
    {
        *commands = 0;
        return E_NOTIMPL;
    }

    // MARK: Helpers

    /// A string handed to Windows, which frees it with CoTaskMemFree.
    private static int Text(string value, char** result)
    {
        if (result is null) return E_POINTER;
        *result = (char*)Marshal.StringToCoTaskMemUni(value);
        return S_OK;
    }

    /// The selected files' paths, read through IShellItemArray and IShellItem.
    private static List<string> Paths(nint items)
    {
        var paths = new List<string>();
        if (items == 0) return paths;
        var arrayTable = *(nint**)items;
        uint count;
        // IShellItemArray::GetCount is the 8th function (IUnknown's three, then BindToHandler,
        // GetPropertyStore, GetPropertyDescriptionList, GetAttributes).
        if (((delegate* unmanaged[Stdcall]<nint, uint*, int>)arrayTable[7])(items, &count) != S_OK) return paths;
        for (uint i = 0; i < count; i++)
        {
            nint item;
            if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)arrayTable[8])(items, i, &item) != S_OK || item == 0) continue;
            var itemTable = *(nint**)item;
            char* name;
            // IShellItem::GetDisplayName is the 6th function (after BindToHandler and GetParent).
            if (((delegate* unmanaged[Stdcall]<nint, uint, char**, int>)itemTable[5])(item, SIGDN_FILESYSPATH, &name) == S_OK && name is not null)
            {
                paths.Add(new string(name));
                Marshal.FreeCoTaskMem((nint)name);
            }
            ((delegate* unmanaged[Stdcall]<nint, uint>)itemTable[2])(item);
        }
        return paths;
    }

    /// The app sits next to this DLL in the package.
    private static string AppPath() => Path.Combine(Path.GetDirectoryName(ModulePath()) ?? "", "HangItOut.exe");

    private static string? s_modulePath;

    private static string ModulePath()
    {
        if (s_modulePath is not null) return s_modulePath;
        nint module;
        // GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | UNCHANGED_REFCOUNT: the module this code is in.
        if (!GetModuleHandleExW(0x4 | 0x2, (nint)(delegate* unmanaged[Stdcall]<int>)&DllCanUnloadNow, &module)) return "";
        var buffer = stackalloc char[1024];
        var length = GetModuleFileNameW(module, buffer, 1024);
        return s_modulePath = new string(buffer, 0, (int)length);
    }

    /// In the language Windows is shown in, for the languages the app speaks.
    private static string Title()
    {
        var lang = System.Globalization.CultureInfo.CurrentUICulture.Name;
        var two = lang.Length >= 2 ? lang[..2] : lang;
        return two switch
        {
            "es" => "Colgar en Hang It Out",
            "gl" => "Colgar en Hang It Out",
            "fr" => "Suspendre dans Hang It Out",
            "pt" => "Pendurar no Hang It Out",
            "it" => "Appendi su Hang It Out",
            "ja" => "Hang It Out に掛ける",
            "ko" => "Hang It Out에 걸기",
            "zh" => "挂到 Hang It Out",
            "tr" => "Hang It Out'a as",
            "az" => "Hang It Out-a as",
            "hi" => "Hang It Out पर टाँगें",
            "vi" => "Treo lên Hang It Out",
            "el" => "Κρέμασέ το στο Hang It Out",
            "ru" => "Повесить в Hang It Out",
            _ => "Hang on Hang It Out",
        };
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool GetModuleHandleExW(uint flags, nint address, nint* module);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetModuleFileNameW(nint module, char* buffer, uint size);
}
