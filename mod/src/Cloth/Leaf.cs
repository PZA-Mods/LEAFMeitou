// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Global state, guards and logging. Every rule that fires logs (the first few times in full, then it is counted in the 5 s line); faults switch
// LEAF off for one character, and too many faults or exceptions switch it off for the session, never the game.
using System.Collections.Concurrent;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

public static class Leaf
{
    // ---- caps and guards (first build: every one is logged when it bites)
    /// <summary>Most characters driven at once; the rest keep Meitou's parent-follow cloth bones.</summary>
    public const int MaxDrivers = 64;
    /// <summary>Most skin matrices a rig may have (Meitou's Model.Skin drops assignments to bones >= 256).</summary>
    public const int MaxBones = 255;
    /// <summary>The longest step the cloth takes (game seconds); longer gaps are clamped and counted.</summary>
    public const float MaxDt = 0.1f;
    /// <summary>Driver faults before LEAF turns itself off for the session.</summary>
    public const int MaxFaults = 8;
    /// <summary>Managed exceptions in the patches before LEAF turns itself off for the session.</summary>
    public const int MaxExceptions = 32;
    /// <summary>The scene frame is re-based (one counted cloth reset) once the wearer is this far from it, to keep float precision.</summary>
    public const float RebaseDistance = 4000f;
    /// <summary>Recorder ring length (frames) and how many wearers record from attach (later ones do not).</summary>
    public const int RecordFrames = 7200;
    /// <summary>2, or LEAF_RECORD_WEARERS=1..32 for a headless test (tests/headless/drape_take.py).</summary>
    public static readonly int RecordWearers = int.TryParse(Environment.GetEnvironmentVariable("LEAF_RECORD_WEARERS"), out int n) && n is > 0 and <= 32 ? n : 2;
    /// <summary>Times a log key prints in full before it is only counted.</summary>
    public const int LogFirst = 6;

    public static volatile bool On;
    public static volatile string OffWhy = "";
    public static Action<string> LogSink = _ => { };
    public static string CoreVersion = "";
    public static string ModVersion = "0.6.31";

    public static string Folder = "";        // Kenshi\mods\LEAFMeitou
    public static string KenshiDir = "";
    public static string CacheDir = "";      // <mod>\cache\autorig (leafcore's rig cache, the plugin's layout)
    public static string RigFilesDir = "";   // <mod>\cache\meitou (the rig mesh / skeleton Meitou reads, by stem)
    public static string RecordDir = "";     // <mod>\recordings
    public static string IniCopy = "";       // a copy of Kenshi\mods\LEAF\LEAF.ini (leaf_settings_from_ini may write migrated keys)
    public static bool IniFound;

    public static int Faults, Exceptions;
    public static int GuardTrips;

    static readonly ConcurrentDictionary<string, int> s_logCounts = new();

    public static void Log(string line) => LogSink(line);

    /// <summary>Logs the first <see cref="LogFirst"/> times a key fires, then only counts it (the 5 s line prints the counts).</summary>
    public static void LogRule(string key, string line)
    {
        int n = s_logCounts.AddOrUpdate(key, 1, (_, v) => v + 1);
        if (n <= LogFirst) LogSink(n == LogFirst ? line + "  (further '" + key + "' lines are counted only)" : line);
    }

    public static IEnumerable<KeyValuePair<string, int>> RuleCounts => s_logCounts.OrderBy(k => k.Key, StringComparer.Ordinal);

    public static void TurnOff(string why)
    {
        if (!On) return;
        On = false;
        OffWhy = why;
        LogSink(Strings.Format("log.off", why));
    }

    public static void Exception(string where, Exception e)
    {
        int n = Interlocked.Increment(ref Exceptions);
        LogRule("exception " + where, Strings.Format("log.exception", where, e.GetType().Name + ": " + e.Message, n));
        if (n >= MaxExceptions) TurnOff(Strings.Format("log.off_exceptions", n));
    }

    public static void Fault(string who, string what)
    {
        int n = Interlocked.Increment(ref Faults);
        LogSink(Strings.Format("log.fault", who, what, n));
        if (n >= MaxFaults) TurnOff(Strings.Format("log.off_faults", n));
    }

    /// <summary>Loads leafcore and checks its ABI; false (LEAF stays off) with the reason logged.</summary>
    public static bool LoadCore()
    {
        try
        {
            uint abi = LeafCore.leaf_abi_version();
            unsafe { CoreVersion = LeafCore.Str(LeafCore.leaf_version()); }
            if (abi < LeafCore.AbiVersion)
            {   // every leafcore ABI is a superset of the one before (WP-0, 2026-11-17): only an OLDER leafcore is refused
                Log(Strings.Format("log.core_abi", abi, LeafCore.AbiVersion));
                return false;
            }
            Log(Strings.Format("log.core", CoreVersion));
            if (Native.CoreLoader.Taken.Length > 0) Log("LEAF leafcore file: " + Native.CoreLoader.Taken);
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            Log(Strings.Format("log.core_missing", e.GetType().Name + ": " + e.Message));
            return false;
        }
    }

    public static void SetFolders(string modFolder)
    {
        Folder = modFolder;
        (KenshiDir, string how) = KenshiFolder.Find(modFolder);
        Log(KenshiDir.Length > 0 ? Strings.Format("log.kenshi", KenshiDir, how) : Strings.Format("log.kenshi_missing", how));
        CacheDir = Path.Combine(modFolder, "cache", "autorig");
        RigFilesDir = Path.Combine(modFolder, "cache", "meitou");
        RecordDir = Path.Combine(modFolder, "recordings");
        Directory.CreateDirectory(CacheDir);
        Directory.CreateDirectory(RigFilesDir);
        Directory.CreateDirectory(RecordDir);
        var ini = Path.Combine(KenshiDir, "mods", "LEAF", "LEAF.ini");
        IniCopy = Path.Combine(modFolder, "cache", "LEAF.ini.copy");
        IniFound = File.Exists(ini);
        if (IniFound) File.Copy(ini, IniCopy, overwrite: true);
    }
}
