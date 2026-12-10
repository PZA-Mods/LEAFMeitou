// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The chest spring (LEAF\src\ChestJiggle.h through leafcore ABI 2, and the plugin's ChestFrame behaviour in ChainRig.cpp, read only):
// a damped spring on the female skeleton's "L Boob" / "R Boob" bones, both children of "Bip01 Spine2" (F152: the female body and
// many female armours are weighted to them, and no animation moves them).
//
// In Meitou those are ordinary BODY-rig handles, so the spring is a palette write on handles that already exist: after Meitou's pose
// (the Repose postfix, the same per-character worker as the cloth), each bone's skin matrix gets a model-space move = Spine2's derived
// rotation x (the spring's Spine2-local offset x Spine2's scale). Everything skinned to the bone (body skin, armour) follows.
//
// Rules, each counted / logged:
//   - only rigs with both bones parented to Spine2 (male / other races: "no chest bones");
//   - a ragdolled body (CharState.PosedRagdoll set) is released: no write, spring reset;
//   - P4 (WP-B, 2026-11-16): also released whenever the state rules hide the cloth (States.ChestRelease: down / KO, in bed or prison,
//     carried, carrying, on a machine, dead, the 3 s after getting up, not among the cloth candidates), as the plugin's ChestFrame does
//     (it springs only the cloth candidates, and lets go while down / in bed);
//   - dt from the cloth clock per character (game time, 0 while paused); paused frames keep the last offset (the header returns 0 at
//     dt 0, which would snap the chest to rest whenever the game pauses);
//   - at most MaxChests characters; a fault turns the spring off for that character; every write is finite or skipped.
// The bed / KO facts come from the snapshot through the state reader (WorldSnapshot.cs InBed / Down; Cloth\States.cs).
using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Data.Characters;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

/// <summary>The chest presets (the RE_Kenshi LEAF window's Packs tab: firm / soft / bouncy = loose; LEAF 05df3ea values, Soft default).</summary>
public static class ChestConfig
{
    public const string Firm = "Firm", Soft = "Soft", Loose = "Loose";
    public static readonly string[] Presets = [Firm, Soft, Loose];

    static volatile bool s_on = true;
    static volatile string s_preset = Soft;
    static float s_sideGain = 0.60f, s_tiltShare = 0.55f, s_inGain = 0.35f;
    public static bool On => s_on;
    public static string Preset => s_preset;
    public static float SideGain => Volatile.Read(ref s_sideGain);
    public static float TiltShare => Volatile.Read(ref s_tiltShare);
    public static float InGain => Volatile.Read(ref s_inGain);

    /// <summary>Copied from the Settings page once a frame on the render thread (HostPatches), read by the pose workers.</summary>
    public static void Set(bool on, string? preset, float sideGain = 0.60f, float tiltShare = 0.55f, float inGain = 0.35f)
    {
        s_on = on;
        s_preset = preset is Firm or Soft or Loose ? preset : Soft;
        Volatile.Write(ref s_sideGain, float.IsFinite(sideGain) ? Math.Clamp(sideGain, 0f, 1.5f) : 0.60f);
        Volatile.Write(ref s_tiltShare, float.IsFinite(tiltShare) ? Math.Clamp(tiltShare, 0f, 1.0f) : 0.55f);
        Volatile.Write(ref s_inGain, float.IsFinite(inGain) ? Math.Clamp(inGain, 0f, 1.0f) : 0.35f);
    }

    public static LeafChestParams Params(string preset)
    {
        // LEAF 05df3ea (2026-11-16): the springs sit off the running rhythm (the old ones resonated with a 2.3-3 Hz body bob and rode their
        // soft limits half the time: "rigid, weird"); the in-limit is 0.15 (1.5 cm), was a fixed 0.04. Values = LeafWindow.cpp's Packs tab.
        // 0.6.15: SideGain / InGain are now live settings (defaults 0.60 / 0.35) because ChestChar tilts around the pivot instead of sliding.
        var p = new LeafChestParams { Size = (uint)Unsafe.SizeOf<LeafChestParams>(), Gain = 1f, MaxIn = 0.15f, SideGain = SideGain, InGain = InGain };
        (p.Hz, p.Damp, p.MaxUp, p.MaxSide) = preset switch
        {
            Firm => (4.5f, 0.40f, 0.35f, 0.22f),
            Loose => (2.4f, 0.23f, 0.70f, 0.35f),   // "Loose+" (LEAF fdcf0b8, user: "ever so slightly turned up"): +19% run bounce, <= 66% of the limit
            _ => (3.4f, 0.32f, 0.50f, 0.28f),   // Soft, the default (= ChestJiggle Params() defaults)
        };
        return p;
    }
}

/// <summary>Where a rig's chest bones are (null in the table = the rig has none).</summary>
public sealed class ChestRig
{
    public required int L, R, Spine;
    public required Quaternion SpineBind;        // Spine2's bind rotation in model space
    public required Vector3 BindL, BindR;        // the bones' bind positions in model space (what their skin matrices move)
    public required Vector3 Up, In, SideL;       // Spine2-local axes: up the body at bind, into the ribcage, right -> left
    public required Vector3 SideBind, UpBind, FwdBind;   // the same orthonormal basis in bind/model space (for pivot rotation)
    public required float Handed;                // +1 if (SideBind x UpBind) . FwdBind >= 0, else -1 (mirrored rigs)

    static readonly ConditionalWeakTable<SkeletonRig, StrongBox<ChestRig?>> s_byRig = new();
    public static int NoChestRigs;

    public static ChestRig? Of(SkeletonRig rig) => s_byRig.GetValue(rig, r => new StrongBox<ChestRig?>(Make(r))).Value;

    static ChestRig? Make(SkeletonRig rig)
    {
        int? l = rig.Handle("L Boob"), r = rig.Handle("R Boob"), sp = rig.Handle("Bip01 Spine2");
        if (l is not int hl || r is not int hr || sp is not int hs || rig.Parent[hl] != hs || rig.Parent[hr] != hs)
        {
            Interlocked.Increment(ref NoChestRigs);
            return null;
        }
        var bind = Quaternion.Inverse(rig.BindRotationInverse[hs]);
        var up = Vector3.Normalize(Vector3.Transform(Vector3.UnitY, Quaternion.Inverse(bind)));
        // into the ribcage: minus the mean of the two bones' local offsets under Spine2, across up (ChainRig.cpp ChestFrame)
        var initL = rig.ByHandle[hl]!.Position; var initR = rig.ByHandle[hr]!.Position;
        var inn = -(initL + initR) * 0.5f;
        inn -= up * Vector3.Dot(inn, up);
        inn = inn.LengthSquared() > 1e-8f ? Vector3.Normalize(inn) : Vector3.UnitZ;
        var sideL = initL - initR;
        sideL -= up * Vector3.Dot(sideL, up);
        sideL -= inn * Vector3.Dot(sideL, inn);
        sideL = sideL.LengthSquared() > 1e-8f ? Vector3.Normalize(sideL) : Vector3.Normalize(Vector3.Cross(up, -inn));
        var sideBind = Vector3.Normalize(Vector3.Transform(sideL, bind));
        var upBind = Vector3.Normalize(Vector3.Transform(up, bind));
        var fwdBind = Vector3.Normalize(Vector3.Transform(-inn, bind));
        float handed = Vector3.Dot(Vector3.Cross(sideBind, upBind), fwdBind) >= 0 ? 1f : -1f;
        var cr = new ChestRig { L = hl, R = hr, Spine = hs, SpineBind = bind, BindL = rig.BindPosition[hl], BindR = rig.BindPosition[hr],
            Up = up, In = inn, SideL = sideL, SideBind = sideBind, UpBind = upBind, FwdBind = fwdBind, Handed = handed };
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        Leaf.LogRule("chest rig", Strings.Format("log.chest_rig", rig.BoneCount, hl, hr, hs,
            $"{up.X.ToString("0.00", inv)} {up.Y.ToString("0.00", inv)} {up.Z.ToString("0.00", inv)}",
            $"{inn.X.ToString("0.00", inv)} {inn.Y.ToString("0.00", inv)} {inn.Z.ToString("0.00", inv)}"));
        return cr;
    }
}

/// <summary>One character's chest spring.</summary>
public sealed unsafe class ChestChar
{
    public const int MaxChests = 64;
    public static int Live, Releases, Faults, Writes, Held, NonFinite, Rebases, Capped;
    public static int Evicted;
    long _drawnMs;
    int _counted = 1;   // 1 while it holds a place in Live (Retire or the finalizer gives it back, once; 2026-12-06, as GluteChar)
    /// <summary>Its place in the table: true while it holds one (for the checks).</summary>
    public bool Counted => Volatile.Read(ref _counted) == 1;

    readonly ChestHandle _h;
    public readonly ChestRig Rig;
    public readonly object Asset;
    readonly object _state;   // the CharState (the table's key; a value may hold its key in a ConditionalWeakTable)
    public bool Off;
    bool _stepped, _ragdolled, _haveOrigin;
    double _tLast;
    Vector3 _origin;
    readonly float[] _off = new float[6];

    ChestChar(ChestRig rig, object asset, object state, nint h) { Rig = rig; Asset = asset; _state = state; _h = new ChestHandle(h); Book = Report.Chest.Open("chest " + s_serial++); _drawnMs = GluteChar.Now(); Interlocked.Increment(ref Live); }
    ~ChestChar() { if (Interlocked.Exchange(ref _counted, 0) == 1) Interlocked.Decrement(ref Live); Report.Chest.Retire(Book); }
    static int s_serial;
    /// <summary>Its book in the chest ledger (0.6.3: counters in managed memory, written by its own step).</summary>
    public readonly CounterLedger.Entry Book;
    public float OffMaxSeen;
    public bool Retired => Book.IsRetired;

    /// <summary>Leaves its table: counters folded once, the native spring freed now (0.6.3; was: only by the GC finalizer).</summary>
    public void Retire()
    {
        if (Book.IsRetired) return;
        Off = true;
        // 2026-12-06: Live went down only in the finalizer (the glute spring's bug: after 64 looks every new spring refused)
        if (Interlocked.Exchange(ref _counted, 0) == 1) Interlocked.Decrement(ref Live);
        Report.Chest.Retire(Book);
        _h.Dispose();
    }

    void BookStep()
    {
        var n = Counters();
        Span<long> v = stackalloc long[7] { n.Steps, n.Resets, n.UpCaps, n.SideCaps, n.InCaps, n.OffN, float.IsFinite(n.OffSum) ? (long)(n.OffSum * 1e6) : -1 };
        Report.Chest.Update(Book, v);
        if (float.IsFinite(n.OffMax) && n.OffMax > OffMaxSeen && n.OffMax < 100f) OffMaxSeen = n.OffMax;
    }

    static readonly ConditionalWeakTable<object, ChestChar> s_byState = new();
    static readonly object s_create = new();

    public static IEnumerable<ChestChar> All() { foreach (var kv in s_byState) if (!kv.Value.Retired) yield return kv.Value; }

    /// <summary>The state's chest spring for this asset (made on first need); null when capped or refused.</summary>
    public static ChestChar? For(object state, object asset, ChestRig rig)
    {
        if (s_byState.TryGetValue(state, out var c) && ReferenceEquals(c.Asset, asset)) return c;
        lock (s_create)
        {
            if (s_byState.TryGetValue(state, out c))
            {
                if (ReferenceEquals(c.Asset, asset)) return c;
                s_byState.Remove(state);
                c.Retire();
            }
            if (Live >= MaxChests)
            {   // full: the spring drawn longest ago (not drawn for GluteChar.IdleMs) gives its place, so characters on screen always get one
                var list = All().ToList();
                int v = GluteChar.PickVictim(list.Select(x => x._drawnMs).ToArray(), GluteChar.Now(), GluteChar.IdleMs);
                if (v >= 0) { var old = list[v]; s_byState.Remove(old._state); old.Retire(); Interlocked.Increment(ref Evicted); Leaf.LogRule("chest evict", Strings.Format("log.chest_evict", MaxChests)); }
                if (Live >= MaxChests) { Interlocked.Increment(ref Capped); Leaf.LogRule("chest cap", Strings.Format("log.chest_cap", MaxChests)); return null; }
            }
            nint h = LeafCore.leaf_chest_create();
            if (h == 0) { Leaf.LogRule("chest refused", Strings.Format("log.chest_refused", LeafCore.LastError())); return null; }
            c = new ChestChar(rig, asset, state, h);
            s_byState.AddOrUpdate(state, c);
            Leaf.LogRule("chest running", Strings.Format("log.chest_running", ChestConfig.Preset));
            return c;
        }
    }

    public static void Drop(object state)
    {
        if (!s_byState.TryGetValue(state, out _)) return;
        lock (s_create) if (s_byState.TryGetValue(state, out var c)) { s_byState.Remove(state); c.Retire(); }
    }

    /// <summary>The spring's native counters (zeros once it is retired). Only its own step reads them (BookStep).</summary>
    public LeafChestCounters Counters()
    {
        var n = new LeafChestCounters { Size = (uint)sizeof(LeafChestCounters) };
        try { if (_h.IsClosed || LeafCore.leaf_chest_get_counters(_h, &n) != LeafCore.Ok) n = new LeafChestCounters { Size = (uint)sizeof(LeafChestCounters) }; }
        catch (ObjectDisposedException) { n = new LeafChestCounters { Size = (uint)sizeof(LeafChestCounters) }; }
        return n;
    }

    /// <summary>One frame, after Meitou's pose (and the cloth): writes the two bones' skin matrices (and Previous on a first pose / snap).</summary>
    public void Step(Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world, bool ragdoll)
    {
        if (Off || _h.IsClosed) return;
        var r = Rig;
        if (bones.Length <= Math.Max(r.Spine, Math.Max(r.L, r.R))) return;
        int rule = ragdoll ? Rule.Ragdoll : Rule.None;
        if (ragdoll || States.ChestRelease(_state, out rule))
        {   // the body is driven by physics, or the state rules hide the cloth: give the bones back (Meitou's own pose), restart the spring after
            if (!_ragdolled)
            {
                _ragdolled = true; Interlocked.Increment(ref Releases);
                if (ragdoll) Leaf.LogRule("chest release", Strings.Get("log.chest_release"));
                else Leaf.LogRule("chest release " + Rule.Name(rule), Strings.Format("state.chest_release", Rule.Name(rule)));
            }
            LeafCore.leaf_chest_reset(_h);
            _stepped = false;
            return;
        }
        _drawnMs = GluteChar.Now();   // stepping this frame (not when released: hidden NPCs filled the table, 0.6.6): it keeps its place
        _ragdolled = false;

        // snap / first pose: Meitou copied Bones into Previous before this postfix (bitwise equal on the spine and the bones)
        bool snap = previous.Length == bones.Length && previous[r.Spine].Equals(bones[r.Spine]) && previous[r.L].Equals(bones[r.L]) && previous[r.R].Equals(bones[r.R]);

        double t = ClothClock.GameSeconds;
        float dt;
        if (!_stepped) { dt = 0; _tLast = t; }
        else { double d = t - _tLast; if (d > 0) _tLast = t; else d = 0; dt = (float)d; }

        if (dt > 0 || !_stepped)
        {
            if (!Matrix4x4.Decompose(world, out _, out var qWorld, out var pWorld)) return;
            if (!_haveOrigin || Vector3.Distance(pWorld, _origin) > Leaf.RebaseDistance)
            {
                if (_haveOrigin) { Interlocked.Increment(ref Rebases); LeafCore.leaf_chest_reset(_h); }
                _origin = new Vector3(MathF.Round(pWorld.X), MathF.Round(pWorld.Y), MathF.Round(pWorld.Z));
                _haveOrigin = true;
            }
            var w = world; w.Translation -= _origin;
            // the bones' animated rest points, in the re-based world
            var bl = Vector3.Transform(Vector3.Transform(r.BindL, bones[r.L]), w);
            var br = Vector3.Transform(Vector3.Transform(r.BindR, bones[r.R]), w);
            // Spine2's world rotation: world x (skin rotation x bind rotation)
            if (!Matrix4x4.Decompose(bones[r.Spine], out _, out var qSkin, out _)) return;
            var qSpineWorld = Quaternion.Normalize(qWorld * Quaternion.Normalize(qSkin * r.SpineBind));
            var m = Matrix4x4.CreateFromQuaternion(qSpineWorld);   // row-vector: Ogre's R transposed = world -> local (LEAF's Rinv)
            float* pW = stackalloc float[6] { bl.X, bl.Y, bl.Z, br.X, br.Y, br.Z };
            float* rinv = stackalloc float[9] { m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33 };
            float* up = stackalloc float[3] { r.Up.X, r.Up.Y, r.Up.Z };
            float* inn = stackalloc float[3] { r.In.X, r.In.Y, r.In.Z };
            var prm = ChestConfig.Params(ChestConfig.Preset);
            int rc;
            try { fixed (float* off = _off) rc = LeafCore.leaf_chest_step(_h, &prm, pW, rinv, up, inn, dt, off); }
            catch (ObjectDisposedException) { Off = true; return; }   // retired while this frame ran
            _stepped = true;
            if (rc != LeafCore.Ok)
            {
                Off = true; Interlocked.Increment(ref Faults);
                Leaf.Fault("chest", LeafCore.LastError());
                return;
            }
            BookStep();
        }
        else Interlocked.Increment(ref Held);   // paused: the last offset stays (never snaps to rest)

        // 0.6.15: split Spine2-local offset into pivot tilt rotation around BindL / BindR + linear shift, with tighter inward clamp
        // toward the sternum so higher SideGain gives natural lateral sway on turns instead of sliding as a block or colliding inward.
        float tilt = ChestConfig.TiltShare;
        var dml = Delta(r, new Vector3(_off[0], _off[1], _off[2]), isLeft: true, tilt);
        var dmr = Delta(r, new Vector3(_off[3], _off[4], _off[5]), isLeft: false, tilt);
        var ml = dml * bones[r.L];
        var mr = dmr * bones[r.R];
        if (!FiniteMat(ml) || !FiniteMat(mr)) { Interlocked.Increment(ref NonFinite); return; }
        bones[r.L] = ml;
        bones[r.R] = mr;
        if (snap) { previous[r.L] = ml; previous[r.R] = mr; }
        Interlocked.Increment(ref Writes);
    }

    const float PivotLever = 0.55f;   // 5.5 cm lever from bone pivot to tip (for converting offset to tilt angle)
    const float InwardScale = 0.45f;  // tighter motion toward the midline so L / R never collide across the sternum

    /// <summary>Bind-space delta matrix for one breast bone (pure, tested by fuzz): pivot rotation + linear shift around BindL / BindR.
    /// Zero offset returns Matrix4x4.Identity bit for bit; tilt = 0 is pure translation.</summary>
    public static Matrix4x4 Delta(ChestRig r, Vector3 offLocal, bool isLeft, float tiltShare)
    {
        if (!float.IsFinite(offLocal.X + offLocal.Y + offLocal.Z) || offLocal.LengthSquared() < 1e-12f) return Matrix4x4.Identity;
        float u = Vector3.Dot(offLocal, r.Up);
        float inAmt = Vector3.Dot(offLocal, r.In);
        float lat = Vector3.Dot(offLocal, r.SideL);
        // asymmetric midline clamp: moving toward the sternum is damped relative to outward swing
        if ((isLeft && lat < 0) || (!isLeft && lat > 0)) lat *= InwardScale;
        float rotShare = float.IsFinite(tiltShare) ? Math.Clamp(tiltShare, 0f, 0.85f) : 0f;
        float linShare = 1f - rotShare;
        var pivot = isLeft ? r.BindL : r.BindR;
        var shift = r.SideBind * (lat * linShare) + r.UpBind * (u * linShare) + r.FwdBind * (-inAmt);
        if (rotShare < 1e-4f) return Matrix4x4.CreateTranslation(shift);
        float pitch = Math.Clamp(-r.Handed * (u * rotShare / PivotLever), -0.40f, 0.40f);
        float yaw = Math.Clamp(r.Handed * (lat * rotShare / PivotLever), -0.35f, 0.35f);
        return Matrix4x4.CreateTranslation(-pivot)
             * Matrix4x4.CreateFromAxisAngle(r.SideBind, pitch)
             * Matrix4x4.CreateFromAxisAngle(r.UpBind, yaw)
             * Matrix4x4.CreateTranslation(pivot + shift);
    }

    static bool FiniteMat(in Matrix4x4 m) =>
        float.IsFinite(m.M11 + m.M12 + m.M13 + m.M21 + m.M22 + m.M23 + m.M31 + m.M32 + m.M33 + m.M41 + m.M42 + m.M43);

    /// <summary>The last offsets (Spine2-local, model units), for the check and the 5 s line.</summary>
    public (Vector3 L, Vector3 R) LastOffsets => (new Vector3(_off[0], _off[1], _off[2]), new Vector3(_off[3], _off[4], _off[5]));
}
