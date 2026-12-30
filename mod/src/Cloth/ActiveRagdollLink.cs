// LEAF for Meitou: PZA's Active Ragdoll link (author PZA, GPLv3 or later).
// PZA's Active Ragdoll (pza.activeragdoll) writes Live.Bones for 0.5-1.5 s hit reactions on upright characters; Meitou then sets
// CharState.PosedRagdoll = Live.Bones, and the chest / glute springs took that for a real ragdoll: released and reset on every flinch.
// Its read-only API, PZA.ActiveRagdoll.Meitou.ActiveRagdollApi.IsActivePose(long drawKeyMasked) (key = Live.Key & 0x00FFFFFFFFFFFFFF),
// says true while the pose is an upright reaction (false for its collapse and for Meitou's own ragdoll). Found by reflection: without
// the mod (or with a build that has no API) LEAF behaves as before.
using System;
using System.Reflection;
using System.Threading;

namespace PZA.LEAF.Meitou.Cloth;

public static class ActiveRagdollLink
{
    public const string TypeName = "PZA.ActiveRagdoll.Meitou.ActiveRagdollApi", MethodName = "IsActivePose";
    public const long KeyMask = 0x00FFFFFFFFFFFFFF;
    /// <summary>Real seconds between lookups while the API is not found (the mod may load after LEAF).</summary>
    public const double RetrySeconds = 10;

    static Func<long, bool>? s_api;
    static long s_nextTryTicks;
    static volatile bool s_broken;
    /// <summary>Springs kept running through an upright reaction (the 5 s chest / glute lines).</summary>
    public static long GluteKept, ChestKept;
    public static bool Found => s_api is not null;

    /// <summary>The check the springs ask when Meitou reports a posed ragdoll: true when PZA's Active Ragdoll says it is only an upright
    /// reaction, so the springs keep running on the posed bones. False when the mod or its API is not there, the key is unknown, or the
    /// API threw (then it is never asked again this session).</summary>
    public static bool IsActivePose(long drawKey)
    {
        if (s_broken || drawKey == long.MinValue) return false;
        var api = s_api ?? Resolve();
        if (api is null) return false;
        try { return api(drawKey & KeyMask); }
        catch (Exception e)
        {
            s_broken = true;
            Leaf.LogRule("active ragdoll link broken", $"LEAF: PZA's Active Ragdoll API threw ({e.GetType().Name}: {e.Message}); its reactions release the springs again this session");
            return false;
        }
    }

    /// <summary>The springs' rule (pure): a posed ragdoll stops them unless it is an upright active-ragdoll reaction.</summary>
    public static bool TreatAsRagdoll(bool posedRagdoll, Func<bool> isActivePose) => posedRagdoll && !isActivePose();

    /// <summary>Allocation-free overload when the caller already computed <paramref name="isActivePose"/>.</summary>
    public static bool TreatAsRagdoll(bool posedRagdoll, bool isActivePose) => posedRagdoll && !isActivePose;

    static Func<long, bool>? Resolve()
    {
        long now = Environment.TickCount64;
        if (now < Interlocked.Read(ref s_nextTryTicks)) return null;
        Interlocked.Exchange(ref s_nextTryTicks, now + (long)(RetrySeconds * 1000));
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType(TypeName, false);
                var m = t?.GetMethod(MethodName, BindingFlags.Public | BindingFlags.Static, null, [typeof(long)], null);
                if (m is null || m.ReturnType != typeof(bool)) continue;
                s_api = m.CreateDelegate<Func<long, bool>>();
                Leaf.LogRule("active ragdoll link", $"LEAF: PZA's Active Ragdoll found ({asm.GetName().Name} {asm.GetName().Version}): its upright hit reactions keep the chest and glute springs running");
                return s_api;
            }
        }
        catch (Exception e) { Leaf.LogRule("active ragdoll lookup", $"LEAF: looking for PZA's Active Ragdoll API failed ({e.GetType().Name}); tried again in {RetrySeconds:0} s"); }
        return null;
    }

    /// <summary>For the checks: forget the lookup.</summary>
    public static void ResetForCheck(Func<long, bool>? api = null) { s_api = api; s_broken = false; s_nextTryTicks = 0; GluteKept = ChestKept = 0; }
}
