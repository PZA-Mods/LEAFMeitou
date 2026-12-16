// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Finds leafcore in the mod folder on every system (Linux report 2026-12-13: LEAF stayed off on Linux). Windows: leafcore.dll; Linux: libleafcore.so;
// macOS: libleafcore.dylib. Meitou's mod load context already probes the mod folder; this resolver does the same for every Meitou version
// and says which file it took, and it is set before the first leafcore call. Nothing Windows-only here (no kernel32).
using System.Reflection;
using System.Runtime.InteropServices;

namespace PZA.LEAF.Meitou.Native;

public static class CoreLoader
{
    /// <summary>The file names leafcore may have on this system, in the order they are tried.</summary>
    public static string[] FileNames()
    {
        if (OperatingSystem.IsWindows()) return ["leafcore.dll"];
        if (OperatingSystem.IsMacOS()) return ["libleafcore.dylib", "leafcore.dylib"];
        return ["libleafcore.so", "leafcore.so"];
    }

    /// <summary>What the resolver did, for the log line ("" before the first leafcore call).</summary>
    public static string Taken = "";

    static string folder = "";
    static bool installed;

    /// <summary>Sets the resolver once (a second call only changes the folder). Returns a line for the log.</summary>
    public static string Install(string modFolder)
    {
        folder = modFolder;
        if (installed) return "leafcore resolver already set";
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(CoreLoader).Assembly, Resolve);
            installed = true;
            return $"leafcore resolver set ({RuntimeInformation.RuntimeIdentifier}: {string.Join(" / ", FileNames())})";
        }
        catch (InvalidOperationException)
        {   // someone set one for this assembly already (an older copy of this code in the same context): Meitou's own probing still applies
            installed = true;
            return "leafcore resolver: one was already set, Meitou's own probing applies";
        }
    }

    static nint Resolve(string name, Assembly assembly, DllImportSearchPath? search)
    {
        if (!string.Equals(name, "leafcore", StringComparison.OrdinalIgnoreCase)) return 0;
        foreach (var file in FileNames())
        {
            string path = folder.Length > 0 ? Path.Combine(folder, file) : file;
            if (!File.Exists(path)) continue;
            if (NativeLibrary.TryLoad(path, out nint h)) { Taken = path; return h; }
            Taken = path + " (did not load)";
        }
        return 0;   // the runtime's and Meitou's own search follow; a miss is a DllNotFoundException, logged by Leaf.LoadCore
    }
}
