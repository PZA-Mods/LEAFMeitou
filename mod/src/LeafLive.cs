// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The page's and the LEAF window's settings, applied live to the cloth (parity rows U2, U3, U6, W6; WP-I).
//
// The ini layers, as the plugin's own (its window writes LEAF.ini, LoadSettings reads it):
//   base     Kenshi\mods\LEAF\LEAF.ini when the RE_Kenshi LEAF is installed (read only, never written), else nothing;
//   overlay  the mod's own LEAF.ini (Kenshi\mods\LEAFMeitou\LEAF.ini): what the window changed, plus anything the player writes by hand
//            (U6: the advanced layer). Only its [LEAF] keys reach the cloth; [CapePreset1..3] hold the window's saved capes;
//   page     the Settings page's switches (Enabled, Wind, StormBoost, AutoClothRoute, PackSway), written last.
// Leaf.IniCopy (cache\LEAF.ini.copy) = base + overlay + page, with Liveliness pinned at 3 (Normal): it is what ClothRig.MakeCloth reads, so
// a rig's Tuning is its Normal tuning. LiveIni (cache\LEAF.ini.live) = the same at the page's Liveliness.
//
// Live drivers (ClothChar.StepLocked):
//   - Tuning(normal): Liveliness only, as two factors (gravity, drag) that leafcore itself gives (LiveIni / IniCopy, plain garment).
//     Exact for Liveliness because AutoClothGame.h GameTuning multiplies exactly those two (liveWeight, liveDrag). Checked offline against
//     leafcore 73971ee: Calm x1.176 / x1.571 .. Dramatic x0.824 / x0.429, from the user's LEAF.ini and from an empty one.
//   - Tuning(normal, kind, armourClass, armourMaterial, worn): EXACT for everything (window sliders, feels, Swing, By armour, Liveliness):
//     leaf_settings_from_ini(LiveIni, kind, class, material) + Garments.TuningOverride(worn), the same two calls ClothRig.MakeCloth makes,
//     cached per garment kind and generation. Until something changes after the start it returns the rig's own tuning, bit for bit.
// The state is published as one immutable record, so the parallel steps read a consistent set without a lock.
// Falsifier: the "LEAF feel" line's factors are not 1 at Normal, or a live driver's tuning (5 s line, .lrec header) keeps the old value.
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using PZA.LEAF.Meitou.Cloth;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou;

public static unsafe class LeafLive
{
    /// <summary>One consistent set. <see cref="Gen"/> counts the changes; <see cref="Exact"/> = something changed since the start, so the exact
    /// path re-reads the ini for live drivers.</summary>
    public sealed record Feel(int Gen, int Level, float Gravity, float Drag, float CapeWind, int WindPreset, bool Storm, bool Enabled,
                              bool AutoCloth, bool PackSway, bool Exact, bool Weapons = true, bool Backpack = true);

    static volatile Feel s_feel = new(0, 3, 1f, 1f, 2.5f, 2, true, true, true, true, false);
    static readonly object s_lock = new();
    static ConcurrentDictionary<(int, int, int, string, int), LeafTuning> s_cache = new();
    static int s_cacheMisses, s_cacheFails;

    /// <summary>The state in force now (any thread). WP-B (Enabled, AutoCloth), WP-C (WindPreset, Storm), WP-E (PackSway) and W4's colliders
    /// (Weapons: ClothOverWeapons; Backpack: ClothOverPacks; the plugin's keys, both ON by default) read it.</summary>
    public static Feel Current => s_feel;

    /// <summary>Liveliness only (see the header). Any thread; once per driver step.</summary>
    public static LeafTuning Tuning(LeafTuning rigNormal)
    {
        var f = s_feel;
        rigNormal.Gravity *= f.Gravity;
        rigNormal.Drag *= f.Drag;
        return rigNormal;
    }

    /// <summary>Everything the window and the page set, exactly as a rig made now would get it. Any thread; once per driver step. The ini is
    /// read once per garment kind after each change (leaf_settings_from_ini is serialised inside leafcore). <paramref name="kind"/> is the rig's
    /// kind, passed straight to leafcore (LeafCore.KindGarment / KindPack / KindHead: since ABI 9 a head rig has its own tuning).</summary>
    public static LeafTuning Tuning(LeafTuning rigNormal, int kind, int armourClass, int armourMaterial, string wornName, int drape = 0)
    {
        var f = s_feel;
        if (!f.Exact) return rigNormal;
        var cache = s_cache;
        var key = (kind, armourClass, armourMaterial, wornName, drape);
        if (cache.TryGetValue(key, out var t)) return t;
        Interlocked.Increment(ref s_cacheMisses);
        var tun = LeafCore.DefaultTuning();
        int rc;
        fixed (byte* p = LeafCore.Z(LiveIni)) rc = LeafCore.leaf_settings_from_ini(p, kind, armourClass, armourMaterial, null, &tun, null);
        if (rc != LeafCore.Ok)
        {
            if (Interlocked.Increment(ref s_cacheFails) <= 3) Leaf.Log(Strings.Format("log.feel_fail", wornName, LeafCore.LastError()));
            tun = Tuning(rigNormal);   // the Liveliness factors still apply
        }
        else Patches.Garments.TuningOverride(wornName, ref tun, drape);
        cache[key] = tun;
        return tun;
    }

    /// <summary>The same for a garment (false) or a pack (true): kept for callers from before the rig kinds.</summary>
    public static LeafTuning Tuning(LeafTuning rigNormal, bool pack, int armourClass, int armourMaterial, string wornName) =>
        Tuning(rigNormal, pack ? LeafCore.KindPack : LeafCore.KindGarment, armourClass, armourMaterial, wornName);

    /// <summary>Where the rigs' settings came from (for the "LEAF on" line).</summary>
    public static string IniSource { get; private set; } = "leafcore's defaults (no LEAF.ini)";

    public static string OwnIni => Path.Combine(Leaf.Folder, "LEAF.ini");
    static string WritableOwnIni => string.IsNullOrEmpty(Leaf.DataDir) ? "" : Path.Combine(Leaf.DataDir, "LEAF.ini");
    static string BaseIni => Path.Combine(Leaf.KenshiDir, "mods", "LEAF", "LEAF.ini");
    static string LiveIni => string.IsNullOrEmpty(Leaf.IniCopy) ? "" : Path.Combine(Path.GetDirectoryName(Leaf.IniCopy) ?? "", "LEAF.ini.live");

    /// <summary>Right after Leaf.SetFolders, before any rig: builds the rigs' copy (U6, the layers above).</summary>
    public static void PrepareIni()
    {
        lock (s_lock) BuildCopy();
        Leaf.IniFound = !string.IsNullOrEmpty(Leaf.IniCopy) && File.Exists(Leaf.IniCopy);
    }

    static void BuildCopy()
    {
        if (string.IsNullOrEmpty(Leaf.IniCopy))
        {
            IniSource = "the plugin's defaults (cache folder not writable)";
            return;
        }
        bool baseThere = File.Exists(BaseIni);
        string ownPath = File.Exists(WritableOwnIni) ? WritableOwnIni : OwnIni;
        bool own = !string.IsNullOrEmpty(ownPath) && File.Exists(ownPath);
        if (baseThere) File.Copy(BaseIni, Leaf.IniCopy, overwrite: true);
        else File.WriteAllText(Leaf.IniCopy, "[LEAF]\r\n", Encoding.ASCII);
        int n = 0;
        if (own)
            foreach (var (k, v) in Section(ownPath, "LEAF"))
                if (!string.Equals(k, "Liveliness", StringComparison.OrdinalIgnoreCase) && SetIni(Leaf.IniCopy, "LEAF", k, v)) n++;
        if (LeafMod.Settings is { } s) WritePage(Leaf.IniCopy, s);
        SetIni(Leaf.IniCopy, "LEAF", "Liveliness", "3");
        IniSource = (baseThere ? "a copy of Kenshi\\mods\\LEAF\\LEAF.ini" : "the plugin's defaults (no Kenshi\\mods\\LEAF\\LEAF.ini)")
                    + (own ? " + " + n.ToString(CultureInfo.InvariantCulture) + " key(s) of the mod's own LEAF.ini" : "");
    }

    static void WritePage(string file, LeafSettings s)
    {
        SetIni(file, "LEAF", "Enabled", s.Enabled ? "1" : "0");
        SetIni(file, "LEAF", "Wind", WindIndex(s.Wind).ToString(CultureInfo.InvariantCulture));
        SetIni(file, "LEAF", "StormBoost", s.StormWind ? "1" : "0");
        SetIni(file, "LEAF", "AutoClothRoute", s.AutoCloth ? "bones" : "off");
        if (s.AutoCloth) SetIni(file, "LEAF", "ClothCopy", "1");
        SetIni(file, "LEAF", "PackSway", s.PackSway ? "1" : "0");
        SetIni(file, "LEAF", "CapeWind", s.CapeWind.ToString("0.0##", CultureInfo.InvariantCulture));
        SetIni(file, "LEAF", "ChestSpring", s.ChestSpring ? "1" : "0");
        SetIni(file, "LEAF", "ClothOverWeapons", s.ClothOverWeapons ? "1" : "0");
        SetIni(file, "LEAF", "ClothOverPacks", s.ClothOverPacks ? "1" : "0");
    }

    public static readonly string[] WindPresets = ["Off", "Low", "Normal", "High"];
    public static int WindIndex(string v) { int i = Array.IndexOf(WindPresets, v); return i < 0 ? 2 : i; }
    public static int LevelOf(string v) { int i = Array.IndexOf(Strings.LivelinessLevels, v); return i < 0 ? 3 : i + 1; }

    /// <summary>Reads the settings object and publishes the new state when it changed (the page's Changed, the window, Initialize).</summary>
    public static void Apply(LeafSettings s, string why = "settings") => Publish(s, false, why);

    /// <summary>The window wrote the mod's own LEAF.ini (or Reload ini): rebuild the copy and re-tune every live driver.</summary>
    public static void IniChanged(string why)
    {
        if (LeafMod.Settings is { } s) Publish(s, true, why);
    }

    static void Publish(LeafSettings s, bool iniChanged, string why)
    {
        lock (s_lock)
        {
            int level = LevelOf(s.Liveliness), wind = WindIndex(s.Wind);
            bool stop = s.ClothMotion == "Stop-motion", byDist = s.ClothMotion == "Stepped with distance";
            if (Lod.StopMotion != stop || Lod.RateSkipPage != byDist || Lod.StopMotionFps != Math.Clamp(s.StopMotionFps, Lod.StopMotionMinFps, Lod.StopMotionMaxFps))
            {
                Lod.SetStopMotion(stop, s.StopMotionFps);
                Lod.RateSkipPage = byDist;
                Leaf.Log(Strings.Format("log.stop_motion", stop ? "Stop-motion" : byDist ? "Stepped with distance" : "Smooth", Lod.StopMotionFps, why));
            }
            Lod.SetCap(s.UncapSimulated, s.MaxSimulatedChars);
            SpeedCut.Set(s.PhysicsWhenSpedUp);
            float folds = Cloth.CapeChar.FoldsOf(s.HeroFolds);
            if (Cloth.CapeChar.Folds != folds) { Cloth.CapeChar.Folds = folds; Leaf.Log("LEAF hero folds: " + s.HeroFolds + " (" + why + ")"); }
            int solver = Cloth.CapeChar.SolverOf(s.CapeSolver);
            if (Cloth.CapeChar.Solver != solver)
            {
                Cloth.CapeChar.Solver = solver;
                Leaf.Log("LEAF cape solver: " + (solver == Native.LeafCore.SolverXpbd ? "XPBD" : "Legacy") + " (" + why + ")");
            }
            var old = s_feel;
            bool pageSame = old.Gen > 0 && old.Level == level && old.CapeWind == s.CapeWind && old.WindPreset == wind && old.Storm == s.StormWind
                            && old.Enabled == s.Enabled && old.AutoCloth == s.AutoCloth && old.PackSway == s.PackSway
                            && old.Weapons == s.ClothOverWeapons && old.Backpack == s.ClothOverPacks;
            if (pageSame && !iniChanged) return;
            string err = "";
            float g = 1f, d = 1f;
            try
            {
                if (!string.IsNullOrEmpty(Leaf.IniCopy) && !string.IsNullOrEmpty(LiveIni))
                {
                    if (old.Gen > 0 || !File.Exists(Leaf.IniCopy)) BuildCopy();   // the first Apply follows PrepareIni: the copy is fresh
                    if (File.Exists(Leaf.IniCopy))
                    {
                        File.Copy(Leaf.IniCopy, LiveIni, overwrite: true);
                        SetIni(LiveIni, "LEAF", "Liveliness", level.ToString(CultureInfo.InvariantCulture));
                        if (level != 3 && !Factors(out g, out d, out err)) { g = 1f; d = 1f; }
                    }
                }
            }
            catch (Exception e) { err = " (" + e.GetType().Name + ": " + e.Message + ")"; }
            var f = new Feel(old.Gen + 1, level, g, d, s.CapeWind, wind, s.StormWind, s.Enabled, s.AutoCloth, s.PackSway, Exact: old.Gen > 0 || old.Exact,
                             Weapons: s.ClothOverWeapons, Backpack: s.ClothOverPacks);
            s_cache = new();
            s_feel = f;
            Leaf.Log(Strings.Format("log.feel", Strings.LivelinessLevels[level - 1], level, F(g), F(d), F(s.CapeWind), f.Gen, err));
            Leaf.Log(Strings.Format("log.feel_page", why, s.Enabled ? "on" : "off", WindPresets[wind], s.StormWind ? "on" : "off",
                s.AutoCloth ? "on" : "off", s.PackSway ? "on" : "off", f.Exact ? "exact re-read per garment kind" : "the rigs' own tuning",
                s_cacheMisses, IniSource, s.ClothOverWeapons ? "on" : "off", s.ClothOverPacks ? "on" : "off"));
        }
    }

    /// <summary>leafcore's own Liveliness factors: LiveIni against the Normal copy, both as a plain garment.</summary>
    static bool Factors(out float gravity, out float drag, out string why)
    {
        gravity = drag = 1f; why = "";
        LeafTuning n = LeafCore.DefaultTuning(), l = LeafCore.DefaultTuning();
        fixed (byte* a = LeafCore.Z(Leaf.IniCopy), b = LeafCore.Z(LiveIni))
        {
            if (LeafCore.leaf_settings_from_ini(a, 0, -1, -1, null, &n, null) != LeafCore.Ok
                || LeafCore.leaf_settings_from_ini(b, 0, -1, -1, null, &l, null) != LeafCore.Ok)
            { why = " (leafcore: " + LeafCore.LastError() + ")"; return false; }
        }
        float g = l.Gravity / n.Gravity, d = l.Drag / n.Drag;
        // caps from the first build: the plugin's rows stay within 0.4..1.6 of Normal
        if (!float.IsFinite(g) || !float.IsFinite(d) || g is < 0.25f or > 4f || d is < 0.25f or > 4f)
        { why = " (factors out of range: gravity " + F(g) + ", drag " + F(d) + ")"; return false; }
        gravity = g; drag = d;
        return true;
    }

    // ---- the window's access to the layers ----

    /// <summary>A key's value as the cloth sees it now (the copy: base + overlay + page), or null when no layer sets it.</summary>
    public static string? Effective(string key) => GetIni(Leaf.IniCopy, "LEAF", key);

    /// <summary>A value from the mod's own LEAF.ini (any section), or null.</summary>
    public static string? Own(string section, string key)
    {
        if (!string.IsNullOrEmpty(WritableOwnIni) && File.Exists(WritableOwnIni)) return GetIni(WritableOwnIni, section, key);
        return File.Exists(OwnIni) ? GetIni(OwnIni, section, key) : null;
    }

    /// <summary>Writes keys into the mod's own LEAF.ini (creating it), then rebuilds the copy and re-tunes live drivers (one generation).</summary>
    public static bool WriteOwn(string why, string section, params (string Key, string Value)[] kv)
    {
        string target = WritableOwnIni;
        if (string.IsNullOrEmpty(target)) return false;
        bool ok = true;
        lock (s_lock)
        {
            try
            {
                if (!File.Exists(target))
                {
                    if (target != OwnIni && File.Exists(OwnIni)) File.Copy(OwnIni, target, overwrite: true);
                    else File.WriteAllText(target, "; LEAF for Meitou: the LEAF window's settings (the plugin's LEAF.ini keys). Edit by hand, then Reload ini.\r\n[LEAF]\r\n", Encoding.ASCII);
                }
                foreach (var (k, v) in kv) ok &= SetIni(target, section, k, v);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Leaf.Log($"LEAF warning: could not write '{target}' ({e.GetType().Name}: {e.Message})");
                return false;
            }
        }
        if (section == "LEAF") IniChanged(why);
        if (!ok) Leaf.Log(Strings.Format("log.feel_ini", target, Marshal.GetLastPInvokeError()));
        return ok;
    }

    /// <summary>Reload ini: the base and the overlay are read again; live drivers re-tune.</summary>
    public static void Reload() => IniChanged("Reload ini");

    static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    // ---- Win32 profile API: the plugin's own way of reading and writing LEAF.ini (its ANSI file stays ANSI) ----

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "WritePrivateProfileStringW")]
    static extern bool WritePrivateProfileString(string section, string? key, string? value, string file);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetPrivateProfileStringW")]
    static extern uint GetPrivateProfileString(string section, string key, string def, char[] buf, uint size, string file);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetPrivateProfileSectionW")]
    static extern uint GetPrivateProfileSection(string section, char[] buf, uint size, string file);

    static bool SetIni(string file, string section, string key, string value)
    {
        if (OperatingSystem.IsWindows()) return WritePrivateProfileString(section, key, value, file);
        try
        {
            var lines = File.Exists(file) ? new List<string>(File.ReadAllLines(file, Encoding.UTF8)) : new List<string>();
            int secStart = -1, secEnd = lines.Count;
            bool replaced = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string t = lines[i].Trim();
                if (t.Length >= 2 && t[0] == '[' && t[^1] == ']')
                {
                    if (secStart >= 0) { secEnd = i; break; }
                    if (string.Equals(t[1..^1].Trim(), section, StringComparison.OrdinalIgnoreCase)) secStart = i;
                    continue;
                }
                if (secStart >= 0 && t.Length > 0 && t[0] != ';' && t[0] != '#')
                {
                    int eq = t.IndexOf('=');
                    if (eq > 0 && string.Equals(t[..eq].Trim(), key, StringComparison.OrdinalIgnoreCase))
                    {
                        lines[i] = key + "=" + value;
                        replaced = true;
                        break;
                    }
                }
            }
            if (!replaced)
            {
                if (secStart < 0)
                {
                    lines.Add("[" + section + "]");
                    lines.Add(key + "=" + value);
                }
                else
                {
                    lines.Insert(secEnd, key + "=" + value);
                }
            }
            File.WriteAllLines(file, lines, new UTF8Encoding(false));
            return true;
        }
        catch
        {
            return false;
        }
    }

    const string Missing = "\u0001missing";

    static string? GetIni(string file, string section, string key)
    {
        if (OperatingSystem.IsWindows())
        {
            var buf = new char[512];
            uint n = GetPrivateProfileString(section, key, Missing, buf, (uint)buf.Length, file);
            var s = new string(buf, 0, (int)n);
            return s == Missing ? null : s;
        }
        foreach (var (k, v) in Section(file, section))
            if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) return v;
        return null;
    }

    static List<(string, string)> Section(string file, string section)
    {
        if (OperatingSystem.IsWindows())
        {
            var buf = new char[1 << 16];
            uint n = GetPrivateProfileSection(section, buf, (uint)buf.Length, file);
            var list = new List<(string, string)>();
            foreach (var line in new string(buf, 0, (int)n).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = line.IndexOf('=');
                if (eq > 0 && line[0] != ';') list.Add((line[..eq].Trim(), line[(eq + 1)..].Trim()));
            }
            return list;
        }
        var res = new List<(string, string)>();
        if (!File.Exists(file)) return res;
        try
        {
            bool inSec = false;
            foreach (var raw in File.ReadAllLines(file, Encoding.UTF8))
            {
                string t = raw.Trim();
                if (t.Length == 0 || t[0] == ';' || t[0] == '#') continue;
                if (t.Length >= 2 && t[0] == '[' && t[^1] == ']')
                {
                    inSec = string.Equals(t[1..^1].Trim(), section, StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inSec) continue;
                int eq = t.IndexOf('=');
                if (eq > 0) res.Add((t[..eq].Trim(), t[(eq + 1)..].Trim()));
            }
        }
        catch { }
        return res;
    }
}
