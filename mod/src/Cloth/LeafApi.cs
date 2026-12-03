// LeafApi.cs - LEAF on Meitou's public door for other mods (2026-11-30). Author: PZA. GPLv3 or later.
// Found by type name "PZA.LEAF.Meitou.Cloth.LeafApi" (static class); neither mod references the other, so each works alone.
// Version 1: SailSway, a light LEAF touch for a rigid sail / canopy a mod hangs as a Meitou bone mesh (PZA's WASD & Controller
// Support's glider; the user: "something very light that makes it look like it's picking up some wind"). The caller composes the
// angles into the bone mesh's rotation each tick: pitchDeg about the sail's span (nose up +), rollDeg about its chord, edgeDeg for a
// trailing-edge piece hinged on its own (when the caller has one). The motion lives in the shared core (CapeStep.h SailSwayStep,
// leafcore leaf_sail_sway): a slow breath, a roll wander, a flutter rising with the air, the world's wind at the place adding gusts;
// at most 4 / 3 / 12 degrees, still in still air. LEAF off or a junk call: false and zeros (the sail stays as modelled).
using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Simulation;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

public static unsafe class LeafApi
{
    /// <summary>The contract version (1: SailSway; 2: CapeSolver A/B toggle).</summary>
    public const int Version = 2;

    /// <summary>Current hand-rigged cape solver: 0 = Legacy (GridCloth), 1 = XPBD (XpbdCloth).</summary>
    public static int GetCapeSolver() => CapeChar.Solver;

    /// <summary>Switch hand-rigged cape solver live (0 = Legacy, 1 = XPBD). Refuses any other value.</summary>
    public static bool SetCapeSolver(int solver)
    {
        if (solver != LeafCore.SolverLegacy && solver != LeafCore.SolverXpbd) return false;
        CapeChar.Solver = solver;
        return true;
    }

    sealed class Sail { public LeafSailTrack Track; public double Last = double.NaN; public double Seen; }
    static readonly ConcurrentDictionary<long, Sail> s_sails = new();
    public static long SailCalls, SailRefused;

    /// <summary>The sail's angles this tick for character <paramref name="id"/> gliding at <paramref name="airMps"/> (m/s) at
    /// <paramref name="worldPos"/> (for the world's wind there). Read-only for the caller; LEAF keeps one small state per character
    /// (dropped after 30 s unused). Never throws.</summary>
    public static bool SailSway(CharacterId id, float airMps, Vector3 worldPos, out float pitchDeg, out float rollDeg, out float edgeDeg)
    {
        pitchDeg = rollDeg = edgeDeg = 0f;
        if (!Leaf.On) return false;
        try
        {
            var f = Wind.Current;
            float wind = float.IsFinite(worldPos.X + worldPos.Z) ? Wind.SpeedAt(f, worldPos.X, worldPos.Z) : 0f;
            long idn = (long)id.Slot << 32 | (uint)id.Generation;
            return SailSwayAt(idn, airMps, wind, ClothClock.GameSeconds, out pitchDeg, out rollDeg, out edgeDeg);
        }
        catch (Exception e) { Interlocked.Increment(ref SailRefused); Leaf.Exception("LeafApi.SailSway", e); return false; }
    }

    /// <summary>The same with the wind speed and the game time given (the offline check and the fuzz drive it).</summary>
    public static bool SailSwayAt(long idNum, float airMps, float windMps, double now, out float pitchDeg, out float rollDeg, out float edgeDeg)
    {
        pitchDeg = rollDeg = edgeDeg = 0f;
        if (!double.IsFinite(now)) { Interlocked.Increment(ref SailRefused); return false; }
        var s = s_sails.GetOrAdd(idNum, _ => new Sail { Track = new LeafSailTrack { Size = (uint)sizeof(LeafSailTrack) } });
        float* o = stackalloc float[3];
        int rc;
        lock (s)
        {
            double d = double.IsNaN(s.Last) ? 0.0 : now - s.Last;
            if (!(d > 0.0)) d = 0.0;
            s.Last = now; s.Seen = now;
            var input = new LeafSailIn { Size = (uint)sizeof(LeafSailIn), Air = airMps, Wind = windMps, Dt = (float)d };
            fixed (LeafSailTrack* t = &s.Track) rc = LeafCore.leaf_sail_sway(t, &input, o);
        }
        Interlocked.Increment(ref SailCalls);
        if (rc != LeafCore.Ok) { Interlocked.Increment(ref SailRefused); return false; }
        pitchDeg = o[0]; rollDeg = o[1]; edgeDeg = o[2];
        if (s_sails.Count > 16) Prune(now);
        return true;
    }

    static void Prune(double now)
    {
        foreach (var kv in s_sails) if (now - kv.Value.Seen > 30.0 || now < kv.Value.Seen - 1.0) s_sails.TryRemove(kv.Key, out _);
    }

    /// <summary>Offline check / fuzz: forget every sail.</summary>
    public static void ResetForCheck() => s_sails.Clear();
}
