// WasdLink.cs - LEAF on Meitou's soft link to PZA's WASD & Controller Support's flight (2026-11-29). Author: PZA. GPLv3 or later.
// WASD's public door, found by type name "PZA.WASDControl.Meitou.WasdApi" (neither mod references the other). From its contract
// version 3: bool Flight(CharacterId id, out string mode, out float speedMps, out float pitchRad), true while that character flies,
// mode "Hover" / "Cruise" / "Dive" (and "Glide" while that character glides, 2026-11-29, user "Yes, add glide"). LEAF asks once per cape step per wearer that has flight poses (leaf.json "flight"); the answer
// drives leafcore's flight poses (ABI 21, leaf_cape_set_flight). WASD missing, older than v3, or a Flight that throws: every wearer
// is on the ground, exactly as before. Looked for again every 10 s while missing (WASD may load after LEAF); a throw turns it off
// for a minute.
using System.Reflection;
using Meitou.Simulation;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

public static class WasdLink
{
    public const string TypeName = "PZA.WASDControl.Meitou.WasdApi";
    public const int MinVersion = 3;
    public delegate bool FlightFn(CharacterId id, out string mode, out float speedMps, out float pitchRad);

    static volatile FlightFn? s_fn;
    static double s_nextTry = double.NegativeInfinity;
    static string s_state = "not looked for yet";
    static readonly object s_lock = new();
    public static long Calls, Flying, Faults, Looks;
    public static string State => s_state;

    /// <summary>Offline check / fuzz: answers in place of WASD (the mode and speed for a character state).</summary>
    public static Func<object, (int Mode, float Mps)>? OverrideForCheck;
    /// <summary>Offline check / fuzz: answers for a character id number in place of WASD (the flight air's path).</summary>
    public static Func<long, (int Mode, float Mps)>? OverrideIdForCheck;
    /// <summary>Offline check / fuzz: the type to bind in place of the loaded assemblies' (null = look them up).</summary>
    public static Func<Type?>? FindForCheck;

    /// <summary>Binds WASD's Flight on type t; null with the reason when t is missing, older than v3, or has no matching Flight. Never throws.</summary>
    public static FlightFn? Bind(Type? t, out string why)
    {
        if (t is null) { why = "PZA's WASD & Controller Support is not loaded"; return null; }
        try
        {
            var vf = t.GetField("Version", BindingFlags.Public | BindingFlags.Static);
            object? raw = vf is null ? null : vf.IsLiteral ? vf.GetRawConstantValue() : vf.GetValue(null);
            if (raw is not int v) { why = "WasdApi has no int Version"; return null; }
            if (v < MinVersion) { why = $"WasdApi v{v} (the flight wings need v{MinVersion}+)"; return null; }
            var mi = t.GetMethod("Flight", BindingFlags.Public | BindingFlags.Static, null,
                [typeof(CharacterId), typeof(string).MakeByRefType(), typeof(float).MakeByRefType(), typeof(float).MakeByRefType()], null);
            if (mi is null || mi.ReturnType != typeof(bool) || !mi.GetParameters().Skip(1).All(p => p.IsOut))
            { why = $"WasdApi v{v} has no bool Flight(CharacterId, out string, out float, out float)"; return null; }
            why = $"WasdApi v{v}";
            return mi.CreateDelegate<FlightFn>();
        }
        catch (Exception e) { why = "binding failed: " + e.GetType().Name; return null; }
    }

    static Type? Find()
    {
        if (FindForCheck is { } f) return f();
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
        {
            try { if (a.GetType(TypeName, false) is { } t) return t; } catch { }
        }
        return null;
    }

    /// <summary>LeafCore.Fly* for WASD's mode name; anything else = ground.</summary>
    public static int ModeOf(string? m) => m switch { "Hover" => LeafCore.FlyHover, "Cruise" => LeafCore.FlyCruise, "Dive" => LeafCore.FlyDive, "Glide" => LeafCore.FlyGlide, _ => LeafCore.FlyGround };

    static double Now() => Environment.TickCount64 / 1000.0;

    /// <summary>Forget the binding (tests, a new session): the next call looks again.</summary>
    public static void Reset() { lock (s_lock) { s_fn = null; s_nextTry = double.NegativeInfinity; s_state = "not looked for yet"; } }

    /// <summary>The wearer's flight mode (LeafCore.Fly*) and speed (m/s): ground and 0 unless WASD says this character flies. Never throws.</summary>
    public static (int Mode, float Mps) ModeFor(object? charState)
    {
        if (charState is null) return (LeafCore.FlyGround, 0f);
        if (OverrideForCheck is { } o)
        {
            try { var (m, s) = o(charState); return (m is >= 0 and <= 4 ? m : LeafCore.FlyGround, float.IsFinite(s) && s >= 0 ? s : 0f); }
            catch { Interlocked.Increment(ref Faults); return (LeafCore.FlyGround, 0f); }
        }
        return ModeForIdNum(States.IdNumOf(charState));
    }

    /// <summary>The same for a character id number ((slot &lt;&lt; 32) | generation; long.MinValue = unknown, on the ground). Never throws.</summary>
    public static (int Mode, float Mps) ModeForIdNum(long idn)
    {
        if (OverrideIdForCheck is { } oi)
        {
            try { var (m, s) = oi(idn); return (m is >= 0 and <= 4 ? m : LeafCore.FlyGround, float.IsFinite(s) && s >= 0 ? s : 0f); }
            catch { Interlocked.Increment(ref Faults); return (LeafCore.FlyGround, 0f); }
        }
        var fn = s_fn;
        if (fn is null)
        {
            double now = Now();
            if (now < s_nextTry) return (LeafCore.FlyGround, 0f);
            lock (s_lock)
            {
                if (s_fn is null && now >= s_nextTry)
                {
                    Interlocked.Increment(ref Looks);
                    s_nextTry = now + 10.0;
                    var f = Bind(Find(), out var why);
                    if (why != s_state) Leaf.Log(Strings.Format("log.wasd_link", f is not null ? "on" : "off", why));
                    s_state = why; s_fn = f;
                }
                fn = s_fn;
            }
            if (fn is null) return (LeafCore.FlyGround, 0f);
        }
        if (idn == long.MinValue) return (LeafCore.FlyGround, 0f);
        try
        {
            Interlocked.Increment(ref Calls);
            if (!fn(new CharacterId((int)(idn >> 32), (int)(uint)idn), out var mode, out var mps, out _)) return (LeafCore.FlyGround, 0f);
            Interlocked.Increment(ref Flying);
            return (ModeOf(mode), float.IsFinite(mps) && mps >= 0f ? mps : 0f);
        }
        catch (Exception e)
        {
            Interlocked.Increment(ref Faults);
            lock (s_lock) { s_fn = null; s_nextTry = Now() + 60.0; s_state = "Flight threw " + e.GetType().Name + "; off for a minute"; }
            Leaf.Log(Strings.Format("log.wasd_link", "off", s_state));
            return (LeafCore.FlyGround, 0f);
        }
    }
}
