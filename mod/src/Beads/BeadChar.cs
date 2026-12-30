// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// WP-F: one wearer's bead chain (RigPatches.BeadStep, after Meitou's pose and the cloth, the per-character pose worker).
//
// The step is the plugin's own: leafcore's leaf_beads_step (ABI 10) over LEAF\src\BeadStep.h, the code ChainRig.cpp's UpdateRig runs (hang
// point, body capsules, necklace lift and targets, the chain and the spring, Inertia, the medallion frame). This file only feeds it and draws:
//   bones -> scene points (the world re-based like the cloth: Leaf.RebaseDistance) -> the necklace's home spots skinned like Kenshi's necklace
//   (Prayer) -> WP-B's gate as the action -> the bead wind (WP-C) -> terrain unknown (BeadStep.h then uses the feet) -> leaf_beads_step ->
//   skin matrices of the bead handles; the Light of Okran's attach entry onto the medallion.
// Kept here, as the plugin keeps them outside BeadStep.h: the bone reads, the skinned home spots, the hull fit / coat surface (B5: not on Meitou
// yet, fit and per-bead lift off), state / LOD, the wind source (WP-C's Wind.cs), terrain, logs, drawing.
// Skin matrix of bead i (row-vector, model space): T(-bind_i) x R x T(p_i): every copy in the strand is weighted 1.0 to its bone. Beads keep a
// fixed WORLD orientation (the plugin's bead entities are never turned); the medallion takes the plugin's frame.
// Hidden (the gate's hide, never placed yet, LEAF off or refused): every bead handle gets scale 0, so nothing is drawn at the world origin.
// A rig made while paused or on LOD-skipped frames hangs at rest from the hip before it is drawn: BeadStep.h's NeedsFirstSnap, inside
// leaf_beads_step since leafcore ABI 11 (LEAF f46fe71; out.FirstSnap on that frame).
using System.Numerics;
using System.Runtime.CompilerServices;
using PZA.LEAF.Meitou.Cloth;
using PZA.LEAF.Meitou.Game;
using PZA.LEAF.Meitou.Native;
using static PZA.LEAF.Meitou.Beads.BeadConst;

namespace PZA.LEAF.Meitou.Beads;

public sealed unsafe class BeadChar : IDisposable
{
    public const int MaxWearers = 64;
    public static int Live, Steps, Hidden, Faults, Snaps, Rebases, LampMoves, Capped, NonFinite, FirstHides, FirstSnaps, Evicted;
    /// <summary>When it was last drawn (GluteChar.Now ms): a full table takes the place of the one drawn longest ago (2026-12-06).</summary>
    public long DrawnMs = GluteChar.Now();
    int _counted = 1;   // 1 while it holds a place in Live (Dispose or the finalizer gives it back, once)
    public bool Counted => Volatile.Read(ref _counted) == 1;
    public bool Gone => Volatile.Read(ref _counted) == 0;
    static readonly object s_reg = new();
    static readonly List<WeakReference<BeadChar>> s_all = new();   // weak refs so despawned/reloaded wearers can GC and release BeadsHandle

    static void PruneDeadLocked()
    {
        for (int i = s_all.Count - 1; i >= 0; i--)
            if (!s_all[i].TryGetTarget(out var b) || b.Gone) s_all.RemoveAt(i);
    }

    static void RemoveAllLocked(BeadChar target)
    {
        for (int i = s_all.Count - 1; i >= 0; i--)
            if (!s_all[i].TryGetTarget(out var b) || ReferenceEquals(b, target) || b.Gone) s_all.RemoveAt(i);
    }

    public readonly BeadInfo Info;
    public readonly object Asset;
    readonly int _base;
    readonly int[] _bone = new int[BoneCount];
    readonly int[] _neckSkin = new int[4];
    readonly bool _neckSkinned;
    readonly BeadsHandle _h;
    public bool Off;

    bool _placed, _stepped, _haveOrigin;
    float _rateAcc;   // lod::RateAcc: game time owed at a reduced LOD tier
    Wind.WearerAir _air;   // WP-C: the wearer's motion track and indoor fade
    int _firstHidden, _lamp = -2, _skinLogged = -1;
    double _tLast;
    float _minCapGap = float.MaxValue, _minGroundGap = float.MaxValue, _lift = -1f, _spacing;
    long _groundHits;
    Vector3 _origin;
    public string Who = "?";
    public Vector3 LastMedallionWorld;

    BeadChar(BeadInfo info, object asset, int baseHandle, global::Meitou.Data.Characters.SkeletonRig rig)
    {
        Info = info; Asset = asset; _base = baseHandle;
        for (int i = 0; i < BoneCount; i++) _bone[i] = rig.Handle(BodyBones[i]) ?? -1;
        bool all = true;
        for (int k = 0; k < 4; k++) { _neckSkin[k] = rig.Handle(NeckTables.SkinBones[k]) ?? -1; if (_neckSkin[k] < 0) all = false; }
        _neckSkinned = all;
        nint h = LeafCore.leaf_beads_create((int)info.Kind);
        if (h == 0) throw new InvalidOperationException("leaf_beads_create: " + LeafCore.LastError());
        _h = new BeadsHandle(h);
        Interlocked.Increment(ref Live);
        lock (s_reg) { PruneDeadLocked(); s_all.Add(new WeakReference<BeadChar>(this)); }
    }
    ~BeadChar() { if (Interlocked.Exchange(ref _counted, 0) == 1) Interlocked.Decrement(ref Live); }
    /// <summary>Frees the strand now and its place (2026-12-06: Live went down only in the finalizer, so after 64 looks every new strand was
    /// refused).</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _counted, 0) == 1) { Interlocked.Decrement(ref Live); lock (s_reg) RemoveAllLocked(this); }
        _h.Dispose();
    }

    // ---------------------------------------------------------------- the table (per CharState and segment)
    static readonly ConditionalWeakTable<object, Dictionary<int, BeadChar>> s_byState = new();

    public static IEnumerable<BeadChar> All()
    {
        foreach (var kv in s_byState) lock (kv.Value) foreach (var b in kv.Value.Values) if (!b.Gone) yield return b;
    }

    public static BeadChar? For(object state, object asset, ExtRig ext, BeadSegment seg)
    {
        if (seg.Spec.Tag is not BeadInfo info) return null;
        var d = s_byState.GetValue(state, _ => new Dictionary<int, BeadChar>());
        lock (d)
        {
            if (d.TryGetValue(seg.Base, out var c) && ReferenceEquals(c.Asset, asset) && c.Info == info && !c.Gone) return c;
            if (c is not null) { d.Remove(seg.Base); c.Dispose(); }
            if (Live >= MaxWearers)
            {   // full (2026-12-06): the strand drawn longest ago (not for GluteChar.IdleMs) gives its place; its wearer makes a new one when drawn
                BeadChar? victim = null;
                lock (s_reg)
                {
                    PruneDeadLocked();
                    var live = new List<BeadChar>(s_all.Count);
                    for (int i = 0; i < s_all.Count; i++)
                        if (s_all[i].TryGetTarget(out var b) && !b.Gone) live.Add(b);
                    if (live.Count > 0)
                    {
                        var times = new long[live.Count];
                        for (int i = 0; i < live.Count; i++) times[i] = live[i].DrawnMs;
                        int v = GluteChar.PickVictim(times, GluteChar.Now(), GluteChar.IdleMs);
                        if (v >= 0) victim = live[v];
                    }
                }
                if (victim is not null) { victim.Off = true; victim.Dispose(); Interlocked.Increment(ref Evicted); }
            }
            if (Live >= MaxWearers) { Interlocked.Increment(ref Capped); Leaf.LogRule("beads cap", Strings.Format("beads.cap", MaxWearers)); return null; }
            try { c = new BeadChar(info, asset, seg.Base, ext.Rig); }
            catch (Exception e) { Leaf.LogRule("beads refused", Strings.Format("beads.refused", BeadItems.Name(info.Kind), e.Message)); return null; }
            d[seg.Base] = c;
            Leaf.LogRule("beads new " + BeadItems.Name(info.Kind), Strings.Format(info.Kind == BeadKind.Prayer ? "beads.new_prayer" : "beads.new_radiant", seg.Base, seg.Count));
            return c;
        }
    }

    // ---------------------------------------------------------------- one frame
    /// <summary>RigPatches.BeadStep target.</summary>
    public static void StepFn(object state, object asset, ExtRig ext, BeadSegment seg, Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world)
    {
        if (!Leaf.On || !BeadConfig.On) { Collapse(seg, bones, previous); return; }
        var c = For(state, asset, ext, seg);
        if (c is null || c.Off) { Collapse(seg, bones, previous); return; }
        var gate = States.BeadGate(state);   // WP-B: the beads' own rules (AttachState + LOD, no auto-cloth copy rules), one rules step per character
        if (gate.Action != ClothAction.Hide) c.DrawnMs = GluteChar.Now();   // shown this frame: it keeps its place (a hidden strand does not, 0.6.6)
        try { c.Step(state, gate, ext, seg, bones, previous, world); }
        catch (Exception e)
        {
            c.Off = true; Interlocked.Increment(ref Faults);
            Leaf.Fault("beads " + BeadItems.Name(c.Info.Kind), e.GetType().Name + ": " + e.Message);
            Collapse(seg, bones, previous);
        }
    }

    /// <summary>Every bead handle drawn at scale 0.</summary>
    static void Collapse(BeadSegment seg, Matrix4x4[] bones, Matrix4x4[] previous)
    {
        if (bones.Length < seg.Base + seg.Count) return;
        var m = Matrix4x4.CreateScale(0f);
        for (int i = 0; i < seg.Count; i++) { bones[seg.Base + i] = m; if (previous.Length == bones.Length) previous[seg.Base + i] = m; }
    }

    /// <summary>The plugin's settings in leafcore's struct (BeadConfig: Settings.h defaults, the user's LEAF.ini bead keys).</summary>
    static LeafBeadsParams Params()
    {
        var p = LeafCore.DefaultBeadsParams();
        var c = BeadConfig.Params;
        p.Drag = c.Drag; p.GravityScale = c.GravityScale; p.ThighRadius = c.ThighRadius;
        p.LegCollision = c.LegCollision ? 1 : 0; p.GroundCollision = c.GroundCollision ? 1 : 0; p.HullFit = c.HullFit ? 1 : 0; p.BeadLayer = c.BeadLayer;
        p.PrayerHold = c.PrayerHold; p.PrayerLift = c.PrayerLift; p.PrayerWind = c.PrayerWind; p.PrayerGap = c.PrayerGap; p.PrayerModel = c.PrayerModel;
        p.PrayerFreq = c.PrayerFreq; p.PrayerDamp = c.PrayerDamp; p.PrayerInertia = c.PrayerInertia; p.PrayerCarry = c.PrayerCarry;
        p.PrayerHang = c.PrayerHang; p.PrayerSoftMid = c.PrayerSoftMid; p.PrayerSwingMax = c.PrayerSwingMax;
        p.Inertia = c.Inertia ? 1 : 0; p.InertiaTime = c.InertiaTime;
        return p;
    }

    void Step(object state, ClothGate gate, ExtRig ext, BeadSegment seg, Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world)
    {
        var rig = ext.Rig;
        var info = Info;
        if (!_placed) _firstHidden++;   // frames drawn at scale 0 before the first placement (the 11-08 falsifier's count)
        if (bones.Length < _base + seg.Count || _bone[Pelvis] < 0) { Collapse(seg, bones, previous); return; }
        if (!Matrix4x4.Decompose(world, out var wScale, out var wRot, out var wPos)) { Collapse(seg, bones, previous); return; }
        float wpm = wScale.Y;
        if (!(wpm > 1e-4f)) { Collapse(seg, bones, previous); return; }

        // snap / first pose: Meitou copied Bones into Previous just before this postfix
        bool snap = previous.Length == bones.Length && previous[_bone[Pelvis]].Equals(bones[_bone[Pelvis]]);

        // dt: the cloth clock per wearer (game seconds, 0 while paused)
        double t = ClothClock.GameSeconds;
        float dt;
        if (!_stepped) { dt = 0; _tLast = t; _stepped = true; }
        else { double dd = t - _tLast; if (dd > 0) _tLast = t; else dd = 0; dt = (float)dd; }

        // the scene frame (re-based like the cloth and the chest); a re-base is a jump: reset
        bool rebased = false;
        if (!_haveOrigin || Vector3.Distance(wPos, _origin) > Leaf.RebaseDistance)
        {
            if (_haveOrigin) { Interlocked.Increment(ref Rebases); rebased = true; }
            _origin = new Vector3(MathF.Round(wPos.X), MathF.Round(wPos.Y), MathF.Round(wPos.Z));
            _haveOrigin = true;
        }
        var w = world; w.Translation -= _origin;
        Matrix4x4.Invert(w, out var wInv);
        var nodeP = wPos - _origin;
        Wind.Motion(ref _air, wPos, dt, Who);   // the wearer's velocity, before the gate's action is applied (UpdateRig: MotionUpdate)

        dt *= gate.DtScale;   // the 10x cap against the game's own speed (BeadGate; ClothSpeedCap is the cloth's only)
        // the gate's action (ClothAction and leafcore's action share their numbers: simulate 0, freeze 1, hide 2, reset 3). A LOD rate skip is
        // not a freeze for the beads: the plugin simulates with the time owed (lod::RateAcc.Take(ShouldStep, dt)); a freeze or reset clears it.
        int action = gate.Action switch { ClothAction.Freeze => 1, ClothAction.Hide => 2, ClothAction.Reset => 3, _ => 0 };
        bool rateSkip = action == 1 && gate.Rule == Cloth.Rule.RateSkip;
        if (rateSkip) action = 0;
        if (rebased && action == 0) action = 3;
        float chainDt;
        if (action == 0) { float acc = _rateAcc; chainDt = LeafCore.leaf_lod_rate_take(&acc, rateSkip ? 0 : 1, dt); _rateAcc = acc; }
        else { _rateAcc = 0f; chainDt = dt; }
        var f = LeafCore.DefaultBeadsFrame();
        f.Wpm = wpm; f.Dt = dt; f.ChainDt = chainDt;
        f.Action = action;

        // body bones in the scene
        uint have = 0;
        for (int i = 0; i < BoneCount; i++)
        {
            int h = _bone[i]; if (h < 0) continue;
            var p = Vector3.Transform(Vector3.Transform(rig.BindPosition[h], bones[h]), w);
            if (!float.IsFinite(p.X + p.Y + p.Z)) continue;
            f.Bone[3 * i] = p.X; f.Bone[3 * i + 1] = p.Y; f.Bone[3 * i + 2] = p.Z;
            have |= 1u << i;
        }
        if ((have & 1u) == 0) { Collapse(seg, bones, previous); return; }
        f.HaveMask = have;
        f.Pelvis[0] = f.Bone[0]; f.Pelvis[1] = f.Bone[1]; f.Pelvis[2] = f.Bone[2];
        f.Feet[0] = nodeP.X; f.Feet[1] = nodeP.Y; f.Feet[2] = nodeP.Z;
        f.NodeQ[0] = wRot.W; f.NodeQ[1] = wRot.X; f.NodeQ[2] = wRot.Y; f.NodeQ[3] = wRot.Z;
        if (action == 3) Wind.Forget(ref _air);   // the plugin's r.motion.Forget() on a reset
        // the bead wind (WP-C, Cloth\Wind.cs: SharedWind, indoor fade, MotionTrack, ApparentAccel; leafcore applies PrayerWind to the necklace).
        // The wind speed is read at the pelvis (the plugin: at the hip, ~1.3 units away). World wind / body share: the bead gate's (WP-B b1f0f4d).
        var pelvisAbs = new Vector3(f.Pelvis[0], f.Pelvis[1], f.Pelvis[2]) + _origin;
        (f.Gx, f.Gz) = Wind.BeadPush(ref _air, pelvisAbs, dt, gate.WorldWind, gate.BodyShare, wpm, Who);   // indoors: no world wind; ragdoll / carried: no body air
        f.TerrainY = float.NaN;          // terrain not read yet: BeadStep.h uses the feet (the indoor-safe half of the plugin's min)
        f.InBed = 0;                     // not read yet (the plugin lowers the ground 3 units in bed)

        // the necklace's rest spots, skinned exactly like Kenshi's necklace (Spine2, both clavicles, Neck) when all four bones exist
        if (info.Kind == BeadKind.Prayer)
        {
            bool fin = _neckSkinned;
            for (int i = 0; i < NeckN && fin; i++)
            {
                Vector3 mp = default; float ws = 0;
                for (int k = 0; k < 4; k++) { float wk = NeckTables.W[i, k]; if (wk > 0) { mp += Vector3.Transform(NeckTables.Bind[i], bones[_neckSkin[k]]) * wk; ws += wk; } }
                if (!(ws > 0.01f)) { fin = false; break; }
                var hs = Vector3.Transform(mp / ws, w);
                if (!float.IsFinite(hs.X + hs.Y + hs.Z)) { fin = false; break; }
                f.Home[3 * i] = hs.X; f.Home[3 * i + 1] = hs.Y; f.Home[3 * i + 2] = hs.Z;
            }
            f.Skinned = fin ? 1 : 0;
            if ((fin ? 1 : 0) != _skinLogged) { _skinLogged = fin ? 1 : 0; Leaf.LogRule("beads skinned", Strings.Get(fin ? "beads.skinned" : "beads.skin_fallback")); }
            f.PerBead = 0;               // per-bead coat lift needs the hull fit's coat points (B5)
        }
        // the armour-bulk guess (ChainRig.cpp SafeReadBulk: the worn items' weights per slot); the hull fit (B5) is not on Meitou yet
        var bulk = BulkOf();
        f.BulkBody = bulk.Body; f.BulkLegs = bulk.Legs; f.BulkBoots = bulk.Boots; f.BulkShirt = bulk.Shirt; f.Pack = bulk.Pack ? 1 : 0;
        f.FitValid = 0;

        var prm = Params();
        var o = new LeafBeadsOut { Size = (uint)sizeof(LeafBeadsOut) };
        int rc = LeafCore.leaf_beads_step(_h, &prm, &f, &o);
        if (rc != LeafCore.Ok) throw new InvalidOperationException("leaf_beads_step: " + LeafCore.LastError());
        if (o.Stepped != 0) Interlocked.Increment(ref Steps);
        if (o.FirstSnap != 0)
        {
            // BeadStep.h NeedsFirstSnap (leafcore ABI 11): a rig made while paused / LOD-skipped hangs at rest from the hip first; the plugin then
            // forgets the wearer's motion track
            Wind.Forget(ref _air);
            Interlocked.Increment(ref FirstSnaps);
            Leaf.LogRule("beads first snap", Strings.Format("beads.first_snap", BeadItems.Name(info.Kind), Who));
        }
        if (o.Placed == 0)
        {
            if (_placed) Interlocked.Increment(ref Hidden);
            _placed = false;   // leafcore keeps the chain through a hide (and snaps it at the next reset / freeze)
            Collapse(seg, bones, previous);
            return;
        }
        if (action == 3) { Interlocked.Increment(ref Snaps); Leaf.LogRule("beads reset", Strings.Format("beads.reset", BeadItems.Name(info.Kind), Who, rebased ? "scene re-base" : Cloth.Rule.Name(gate.Rule))); }
        if (o.BlendBegan != 0) Leaf.LogRule("beads inertia", Strings.Format("beads.inertia", Who, CauseName(o.Cause, gate)));
        if (info.Kind == BeadKind.Prayer)
        {
            if (MathF.Abs(o.Lift - _lift) > 0.02f * wpm) Leaf.LogRule("beads lift", Strings.Format("beads.lift", (o.Lift / wpm).ToString("0.00", Inv)));
            _lift = o.Lift;
        }
        _spacing = o.Spacing;

        // beads on points 1..NBeads, the medallion from its frame
        int nb = info.Beads;
        if (o.NBeads != nb) throw new InvalidOperationException($"leaf_beads_step gave {o.NBeads} beads, the strand has {nb}");
        var qi = Quaternion.Inverse(wRot);
        var beadRot = Matrix4x4.CreateFromQuaternion(qi);   // model rotation that leaves the bead's WORLD orientation fixed
        Matrix4x4.Invert(Matrix4x4.CreateFromQuaternion(wRot), out var wRotInv);
        var medWorld = new Matrix4x4(o.MedX[0], o.MedX[1], o.MedX[2], 0, o.MedY[0], o.MedY[1], o.MedY[2], 0, o.MedZ[0], o.MedZ[1], o.MedZ[2], 0, 0, 0, 0, 1);
        var medRot = medWorld * wRotInv;
        var medPos = new Vector3(o.Med[0], o.Med[1], o.Med[2]);
        float groundY = float.IsNaN(f.TerrainY) ? nodeP.Y : MathF.Min(f.TerrainY, nodeP.Y);
        float* a = stackalloc float[3]; float* b = stackalloc float[3];   // capsule ends (leaf_beads_cap), reused below
        for (int i = 0; i <= nb; i++)
        {
            var pScene = i < nb ? new Vector3(o.Points[3 * (i + 1)], o.Points[3 * (i + 1) + 1], o.Points[3 * (i + 1) + 2]) : medPos;
            var pm = Vector3.Transform(pScene, wInv);
            var skin = Matrix4x4.CreateTranslation(-info.Bind[i]) * (i < nb ? beadRot : medRot) * Matrix4x4.CreateTranslation(pm);
            if (!float.IsFinite(skin.M41 + skin.M42 + skin.M43 + skin.M11 + skin.M22 + skin.M33))
            {
                Interlocked.Increment(ref NonFinite); _placed = false; Collapse(seg, bones, previous); return;
            }
            bones[_base + i] = skin;
            if (snap) previous[_base + i] = skin;
            if (i < nb)
            {   // the falsifiers: no bead inside a body capsule, none under the ground line
                float gg = pScene.Y - BeadRadius * wpm - groundY; if (gg < _minGroundGap) _minGroundGap = gg;
                if (gg < 1e-4f) _groundHits++;
                for (int k = 0; k < o.NumCaps; k++)
                {
                    float r, br, fb; int kind;
                    if (LeafCore.leaf_beads_cap(_h, k, a, b, &r, &kind, &br, &fb) != LeafCore.Ok) break;
                    if (info.Kind == BeadKind.Prayer && kind is not (CkLUpper or CkRUpper or CkLFore or CkRFore)) continue;   // the necklace collides with the arms only
                    float g = CapGap(pScene, new Vector3(a[0], a[1], a[2]), new Vector3(b[0], b[1], b[2]), r) - BeadRadius * wpm;
                    if (g < _minCapGap) _minCapGap = g;
                }
            }
        }
        if (!_placed)
        {   // first placement: from now on drawn (until now every bead handle had scale 0)
            if (_firstHidden > 1) Interlocked.Increment(ref FirstHides);
            _placed = true;
            Leaf.LogRule("beads placed " + BeadItems.Name(info.Kind), Strings.Format("beads.placed", BeadItems.Name(info.Kind), Who, _firstHidden));
        }
        LastMedallionWorld = medPos + _origin;

        // the Light of Okran onto the medallion (Radiant only; the lamp's attach entry, which CollectLamps reads x World)
        if (info.Kind == BeadKind.Radiant) MoveLamp(state, Vector3.Transform(medPos, wInv));
        Report();
    }

    /// <summary>ChainRig.cpp SafeReadBulk / BulkFromWeight: extra capsule radius per slot from the worn item's weight (model units): body 0.50,
    /// shirt 0.12, legs 0.30, boots 0.25 at 20 kg and more, 15% of that for anything worn; a backpack worn. Meitou: the look's skinned parts by
    /// slot, the record's "weight kg" (the plugin reads Kenshi's item weight, which quality can change: an approximation). Once per look.</summary>
    (float Body, float Shirt, float Legs, float Boots, bool Pack) BulkOf()
    {
        if (_bulk is { } b) return b;
        float body = -1, shirt = -1, legs = -1, boots = -1; bool pack = false;
        if (GameAccess.CharacterAsset.IsInstanceOfType(Asset) && GameAccess.AssetAppearance(Asset) is { } look)
            foreach (var part in look.Parts)
            {
                if (part.Mode != global::Meitou.Data.Characters.AttachMode.SharedSkeleton || part.Record is null) continue;
                float kg = part.Record.GetFloat("weight kg");
                switch (part.Slot)
                {
                    case global::Meitou.Data.Characters.AttachSlot.Body: body = MathF.Max(body, kg); break;
                    case global::Meitou.Data.Characters.AttachSlot.Shirt: shirt = MathF.Max(shirt, kg); break;
                    case global::Meitou.Data.Characters.AttachSlot.Legs: legs = MathF.Max(legs, kg); break;
                    case global::Meitou.Data.Characters.AttachSlot.Boots: boots = MathF.Max(boots, kg); break;
                    case global::Meitou.Data.Characters.AttachSlot.Backpack: pack = true; break;
                }
            }
        static float B(float kg, float max) { if (!(kg > 0)) return 0f; float t = MathF.Min(kg / 20f, 1f); return 0.15f * max + 0.85f * max * t; }
        _bulk = (B(body, 0.50f), B(shirt, 0.12f), B(legs, 0.30f), B(boots, 0.25f), pack);
        var v = _bulk.Value;
        Leaf.LogRule("beads bulk", Strings.Format("beads.bulk", BeadItems.Name(Info.Kind), Who, v.Body.ToString("0.00", Inv), v.Shirt.ToString("0.00", Inv),
            v.Legs.ToString("0.00", Inv), v.Boots.ToString("0.00", Inv), v.Pack ? 1 : 0));
        return v;
    }
    (float Body, float Shirt, float Legs, float Boots, bool Pack)? _bulk;

    static string CauseName(int cause, ClothGate gate) => cause switch
    {
        1 => Cloth.Rule.Name(gate.Rule), 2 => "PrayerModel switch", 3 => "chain jump guard", 4 => "spring jump guard", _ => "?",
    };

    static float CapGap(Vector3 p, Vector3 a, Vector3 b, float r)
    {
        var ab = b - a; float d2 = Vector3.Dot(ab, ab);
        float t = d2 > 1e-8f ? Math.Clamp(Vector3.Dot(p - a, ab) / d2, 0f, 1f) : 0f;
        return Vector3.Distance(p, a + ab * t) - r;
    }

    void MoveLamp(object state, Vector3 medModel)
    {
        if (BeadPatches.StateAttach is null || BeadPatches.AssetLamps is null) return;
        // the field refs read raw memory: only on Meitou's own types (the offline check passes stand-in objects)
        if (!GameAccess.CharacterAsset.IsInstanceOfType(Asset) || !GameAccess.CharState.IsInstanceOfType(state)) return;
        if (_lamp == -2)
        {
            _lamp = -1;
            var lamps = BeadPatches.AssetLamps(Asset);
            if (lamps is not null)
                for (int i = 0; i < lamps.Count; i++)
                    if (lamps[i].Light.BuildingId == Info.RecordId && lamps[i].Light.PlacementId.StartsWith("carried:", StringComparison.Ordinal)) { _lamp = lamps[i].AttachIndex; break; }
            Leaf.LogRule("beads lamp", _lamp >= 0 ? Strings.Format("beads.lamp", _lamp) : Strings.Get("beads.lamp_none"));
        }
        if (_lamp < 0) return;
        var attach = BeadPatches.StateAttach(state);
        if (attach is null || _lamp >= attach.Length) return;
        attach[_lamp] = Matrix4x4.CreateTranslation(medModel);
        Interlocked.Increment(ref LampMoves);
    }

    public LeafBeadsCounters Counters()
    {
        var c = new LeafBeadsCounters { Size = (uint)sizeof(LeafBeadsCounters) };
        LeafCore.leaf_beads_get_counters(_h, &c);
        return c;
    }

    // ---------------------------------------------------------------- the 5 s line (the falsifiers)
    double _nextReport;
    void Report()
    {
        double now = ClothClock.RealTime.Elapsed.TotalSeconds;
        if (now < _nextReport) return;
        _nextReport = now + 5;
        var c = Counters();
        Leaf.Log(Strings.Format("beads.five", BeadItems.Name(Info.Kind), Who, c.Steps, _spacing.ToString("0.000", Inv), c.Hides,
            _groundHits, (_minCapGap == float.MaxValue ? 0 : _minCapGap).ToString("0.000", Inv), (_minGroundGap == float.MaxValue ? 0 : _minGroundGap).ToString("0.000", Inv),
            c.ChainSnaps, c.ChainNanResets, c.ChainBadAnchors, c.ChainTargetClamps, c.SpringResets, c.SpringSoftPushes, c.BlendStarted, c.BlendSkippedBig,
            c.BlendSkippedStorm, c.FirstSnaps, LampMoves));
        _minCapGap = _minGroundGap = float.MaxValue;
    }

    static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
}
