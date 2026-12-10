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
    /// <summary>The contract version (1: SailSway; 2: CapeSolver A/B toggle; 3: ropes and chains, RopeTie / RopeToPoint / RopeCut / RopeAuto; every rope call is thread-safe, any thread).</summary>
    public const int Version = 3;

    // ---------------------------------------------------------------- 3: ropes (2026-12-04; docs/ropes.md section 6)
    /// <summary>Ropes are drawn here (Meitou 0.25.0+ with its moving meshes, and LEAF on).</summary>
    public static bool RopesAvailable => Leaf.On && Ropes.RopeGame.On;

    /// <summary>
    /// Ties a rope (<paramref name="kind"/> 0) or chain (1) of <paramref name="length"/> world units (10 a metre) between bone
    /// <paramref name="boneA"/> of <paramref name="a"/> and bone <paramref name="boneB"/> of <paramref name="b"/> (Ogre bone names, e.g.
    /// "Bip01 R Hand"; "" for the middle of the two hands). Kept under <paramref name="owner"/> + <paramref name="key"/> (the same pair replaces it)
    /// until <see cref="RopeCut"/>, drawn while both characters are in the world. Display only. False when refused (ropes off, junk, 64 held).
    /// </summary>
    public static bool RopeTie(string owner, string key, CharacterId a, string boneA, CharacterId b, string boneB, float length, int kind)
    {
        try
        {
            if (!RopesAvailable || a.IsNone || b.IsNone || kind is < 0 or > 1) return false;
            return Ropes.RopeGame.Tie(owner, key, End(a, boneA), End(b, boneB), (Ropes.RopeKind)kind, length);
        }
        catch (Exception e) { Leaf.Exception("LeafApi.RopeTie", e); return false; }
    }

    /// <summary>The same with the far end fixed at world point <paramref name="point"/> (a post, a cage bar, a ring in a wall).</summary>
    public static bool RopeToPoint(string owner, string key, CharacterId a, string boneA, Vector3 point, float length, int kind)
    {
        try
        {
            if (!RopesAvailable || a.IsNone || kind is < 0 or > 1 || !float.IsFinite(point.X + point.Y + point.Z)) return false;
            return Ropes.RopeGame.Tie(owner, key, End(a, boneA), Ropes.RopeEnd.At(point), (Ropes.RopeKind)kind, length);
        }
        catch (Exception e) { Leaf.Exception("LeafApi.RopeToPoint", e); return false; }
    }

    /// <summary>Cuts one rope of <paramref name="owner"/> (a null or empty key: every rope it holds). The number cut.</summary>
    public static int RopeCut(string owner, string? key)
    {
        try { return string.IsNullOrEmpty(key) ? Ropes.RopeGame.CutAll(owner) : Ropes.RopeGame.Cut(owner, key) ? 1 : 0; }
        catch (Exception e) { Leaf.Exception("LeafApi.RopeCut", e); return 0; }
    }

    /// <summary>
    /// Switches <paramref name="who"/>'s automatic ropes (wrists, gang, lead, carry, stake) off (<paramref name="on"/> false) or back on for
    /// <paramref name="owner"/>; they stay off while any owner has them off. For a rope that burns through or is cut in the story. False when refused.
    /// </summary>
    public static bool RopeAuto(string owner, CharacterId who, bool on)
    {
        try
        {
            if (!RopesAvailable || who.IsNone || string.IsNullOrWhiteSpace(owner)) return false;
            Ropes.RopeGame.Auto(owner, Game.GameAccess.IdNumber(who.Slot, unchecked((uint)who.Generation)), on);
            return true;
        }
        catch (Exception e) { Leaf.Exception("LeafApi.RopeAuto", e); return false; }
    }

    static Ropes.RopeEnd End(CharacterId c, string? bone)
    {
        long id = Game.GameAccess.IdNumber(c.Slot, unchecked((uint)c.Generation));
        return string.IsNullOrWhiteSpace(bone) ? Ropes.RopeEnd.On(id, Ropes.RopeBone.HandsMid) : Ropes.RopeEnd.OnBone(id, bone);
    }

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
