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
    /// <summary>The contract version (1: SailSway; 2: CapeSolver A/B toggle; 3: ropes and chains, RopeTie / RopeToPoint / RopeCut / RopeAuto; every rope call is thread-safe, any thread;
    /// 4: a hung cloth on something that moves, TarpMeshes / TarpStep / TarpPush;
    /// 5: a moving 2D cloth flag/pennant on a vehicle or mast, FlagMeshes / FlagStep).</summary>
    public const int Version = 5;

    // ---------------------------------------------------------------- 5: moving 2D cloth flags / pennants (vehicles, bikes, boats)
    sealed class MovingFlag { public required Flags.FlagCloth Cloth; public double Last = double.NaN; public long Seen; }
    static readonly Dictionary<(string Owner, string Key), MovingFlag> s_flags = [];
    public static long FlagCalls, FlagRefused;
    const int MaxFlags = 64;

    /// <summary>
    /// The small triangle meshes a moving cloth flag/pennant of <paramref name="cols"/> x <paramref name="rows"/> cells is drawn with
    /// (2 * cols * rows full paths, in the order of <see cref="FlagStep"/>'s matrices), each with its UV slice of <paramref name="material"/>.
    /// Written once into LEAF's rig cache. Null when LEAF is off or arguments are out of range.
    /// </summary>
    public static string[]? FlagMeshes(string owner, string material, int cols, int rows, float u0 = 0f, float v0 = 0f, float u1 = 1f, float v1 = 1f, bool mirror = false)
    {
        if (!Leaf.On || string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(material)
            || cols is < 1 or > Flags.FlagShape.MaxCols || rows is < 1 or > Flags.FlagShape.MaxRows
            || !float.IsFinite(u0 + v0 + u1 + v1)) return null;
        try
        {
            var shape = new Flags.FlagShape(cols, rows, cols, rows);
            string tag = $"{owner}_{material}_{cols}x{rows}_{(int)MathF.Round(u0 * 1000)}_{(int)MathF.Round(v0 * 1000)}_{(int)MathF.Round(u1 * 1000)}_{(int)MathF.Round(v1 * 1000)}_{(mirror ? 1 : 0)}";
            return Flags.FlagMesh.Ensure(Path.Combine(Leaf.RigFilesDir, "flags"), new Flags.FlagDef(tag, material, shape, Vector3.Zero, u0, v0, u1, v1, mirror), shape);
        }
        catch (Exception e) { Interlocked.Increment(ref FlagRefused); Leaf.Exception("LeafApi.FlagMeshes", e); return null; }
    }

    /// <summary>
    /// Advances a real 2D LEAF cloth flag/pennant pinned to a moving mast under <paramref name="owner"/> + <paramref name="key"/> and writes
    /// its 2 * cols * rows world triangle matrices into <paramref name="into"/>. Uses simulation time (ClothClock.GameSeconds) plus LEAF's world
    /// wind minus <paramref name="velocity"/> (relative slipstream in world units/s, 10 per m/s), so it works identically in live play, fast-forward,
    /// and headless stepped runs. <paramref name="foot"/> is the lower hoist point in world space; <paramref name="mastUp"/> is the mast's up direction.
    /// <paramref name="width"/> and <paramref name="height"/> are in world units (0.5..120; 10 per m); <paramref name="weight"/> 1 = flag cotton.
    /// False = draw nothing (LEAF off or bad input). Unused flags are forgotten after 10 s. Thread-safe. Never throws.
    /// </summary>
    public static bool FlagStep(string owner, string key, int cols, int rows, float width, float height, float weight,
        Vector3 foot, Vector3 mastUp, Vector3 velocity, Matrix4x4[] into)
    {
        if (!Leaf.On || owner is null || key is null || into is null
            || cols is < 1 or > Flags.FlagShape.MaxCols || rows is < 1 or > Flags.FlagShape.MaxRows
            || into.Length < 2 * cols * rows) { Interlocked.Increment(ref FlagRefused); return false; }
        try
        {
            var shape = new Flags.FlagShape(width, height, cols, rows, weight).Sane();
            lock (s_flags)
            {
                FlagCalls++;
                long ms = Environment.TickCount64;
                if (!s_flags.TryGetValue((owner, key), out var f) || f.Cloth.Shape != shape)
                {
                    foreach (var old in s_flags.Where(kv => ms - kv.Value.Seen > 10_000).Select(kv => kv.Key).ToList()) s_flags.Remove(old);
                    if (s_flags.Count >= MaxFlags && !s_flags.ContainsKey((owner, key))) { FlagRefused++; return false; }
                    s_flags[(owner, key)] = f = new() { Cloth = new(shape, Flags.FlagRules.Phase(owner + key)) };
                }
                double now = ClothClock.GameSeconds;
                float dt = double.IsNaN(f.Last) ? 0f : (float)Math.Clamp(now - f.Last, 0.0, 0.25);
                if (now < f.Last - 1.0) f.Last = now;   // a load
                f.Last = now; f.Seen = ms;
                if (SpeedCut.Off) dt = 0f;
                var air = Wind.Current;
                float mps = float.IsFinite(foot.X + foot.Z) ? MathF.Max(Wind.SpeedAt(air, foot.X, foot.Z), Flags.FlagGame.Breeze) : Flags.FlagGame.Breeze;
                if (!f.Cloth.StepMoving(foot, mastUp, velocity, new Vector3(air.DirX, 0, air.DirZ) * (mps * 10f), dt)) { FlagRefused++; return false; }
                Flags.FlagMesh.Matrices(f.Cloth.Points, f.Cloth.Shape, f.Cloth.Origin, into);
                return true;
            }
        }
        catch (Exception e) { Interlocked.Increment(ref FlagRefused); Leaf.Exception("LeafApi.FlagStep", e); return false; }
    }

    // ---------------------------------------------------------------- 4: a hung cloth on something that moves (2026-12-24; docs/tarp.md)
    sealed class Tarp { public required Flags.TarpCloth Cloth; public double Last = double.NaN; public long Seen; }
    static readonly Dictionary<(string Owner, string Key), Tarp> s_tarps = [];
    public static long TarpCalls, TarpRefused;
    const int MaxTarps = 32;

    /// <summary>
    /// The small meshes a hung cloth of <paramref name="cols"/> x <paramref name="rows"/> cells is drawn with (two a cell, full paths, in the order of
    /// <see cref="TarpStep"/>'s matrices), each with its piece of <paramref name="material"/>'s picture: its top edge is the pinned one. The material
    /// comes from the caller's own .material file; leave its culling on (each piece has a face on either side). Written once. Null when LEAF is off
    /// or the files cannot be written.
    /// </summary>
    public static string[]? TarpMeshes(string owner, string material, int cols, int rows)
    {
        if (!Leaf.On || string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(material) || cols is < 1 or > Flags.TarpCloth.MaxCols || rows is < 1 or > Flags.TarpCloth.MaxRows) return null;
        try
        {
            var shape = new Flags.FlagShape(cols, rows, cols, rows);
            return Flags.FlagMesh.Ensure(Path.Combine(Leaf.RigFilesDir, "tarps"), new Flags.FlagDef($"{owner}_{material}_{cols}x{rows}", material, shape, Vector3.Zero, 0f, 0f, 1f, 1f, false), shape);
        }
        catch (Exception e) { Interlocked.Increment(ref TarpRefused); Leaf.Exception("LeafApi.TarpMeshes", e); return null; }
    }

    /// <summary>
    /// Moves the cloth kept under <paramref name="owner"/> + <paramref name="key"/> to the time the frame shows and writes where each of its pieces goes
    /// (world; 2 x cols x rows matrices). Call it once a drawn frame from the frame callback and draw the pieces yourself: then the cloth and what it
    /// hangs on are of the same moment. <paramref name="pins"/>: cols + 1 world places of the pinned edge. <paramref name="capA"/>, <paramref name="capB"/>,
    /// <paramref name="capR"/>: round bars it cannot enter (at most 12). <paramref name="width"/> and <paramref name="length"/> in world units (10 a metre);
    /// <paramref name="weight"/> 1 = a flag's cotton. <paramref name="fall"/>: the way it is laid out when hung afresh. The world's wind is added here.
    /// False: draw nothing (LEAF off, or a junk call). Unused for 10 s it is forgotten. Display only. Never throws.
    /// </summary>
    public static bool TarpStep(string owner, string key, int cols, int rows, float width, float length, float weight, Vector3[] pins,
        Vector3[] capA, Vector3[] capB, float[] capR, Vector3 fall, Matrix4x4[] into)
    {
        if (!Leaf.On || owner is null || key is null || pins is null || pins.Length == 0 || capA is null || capB is null || capR is null || into is null
            || capA.Length != capB.Length || capA.Length != capR.Length || capA.Length > Flags.TarpCloth.MaxCaps || cols is < 1 or > Flags.TarpCloth.MaxCols
            || rows is < 1 or > Flags.TarpCloth.MaxRows || into.Length < 2 * cols * rows) { Interlocked.Increment(ref TarpRefused); return false; }
        try
        {
            lock (s_tarps)
            {
                TarpCalls++;
                long ms = Environment.TickCount64;
                if (!s_tarps.TryGetValue((owner, key), out var t) || t.Cloth.Cols != cols || t.Cloth.Rows != rows || t.Cloth.Width != width || t.Cloth.Length != length || t.Cloth.Weight != weight)
                {
                    foreach (var old in s_tarps.Where(kv => ms - kv.Value.Seen > 10_000).Select(kv => kv.Key).ToList()) s_tarps.Remove(old);
                    if (s_tarps.Count >= MaxTarps && !s_tarps.ContainsKey((owner, key))) { TarpRefused++; return false; }
                    s_tarps[(owner, key)] = t = new() { Cloth = new(cols, rows, width, length, weight, Flags.FlagRules.Phase(owner + key)) };
                }
                double now = ClothClock.GameSeconds;
                float dt = double.IsNaN(t.Last) ? 0f : (float)Math.Clamp(now - t.Last, 0.0, 0.25);
                if (now < t.Last - 1.0) t.Last = now;   // a load
                t.Last = now; t.Seen = ms;
                if (SpeedCut.Off) dt = 0f;
                var air = Wind.Current;
                float mps = float.IsFinite(pins[0].X + pins[0].Z) ? MathF.Max(Wind.SpeedAt(air, pins[0].X, pins[0].Z), Flags.FlagGame.Breeze) : 0f;
                Span<Flags.TarpCap> caps = stackalloc Flags.TarpCap[capA.Length];
                for (int i = 0; i < caps.Length; i++) caps[i] = new(capA[i], capB[i], capR[i]);
                if (!t.Cloth.Step(pins, caps, fall, new Vector3(air.DirX, 0, air.DirZ) * (mps * 10f), dt)) { TarpRefused++; return false; }
                Flags.FlagMesh.Matrices(t.Cloth.Points, new Flags.FlagShape(width, length, cols, rows), t.Cloth.Origin, into);
                return true;
            }
        }
        catch (Exception e) { Interlocked.Increment(ref TarpRefused); Leaf.Exception("LeafApi.TarpStep", e); return false; }
    }

    /// <summary>A shock wave at <paramref name="at"/> (world): every cloth of <paramref name="owner"/> within <paramref name="reach"/> units is thrown away
    /// from it, at up to <paramref name="speed"/> units a second beside it. Any thread. Never throws.</summary>
    public static void TarpPush(string owner, Vector3 at, float reach, float speed)
    {
        if (!Leaf.On || owner is null) return;
        lock (s_tarps) foreach (var (k, t) in s_tarps) if (k.Owner == owner) t.Cloth.Push(at, reach, speed);
    }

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
