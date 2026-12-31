// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// One character's cloth: its leafcore driver and what the pose postfix needs between frames. Kept per CharacterRenderer.CharState in a
// ConditionalWeakTable (thread-safe; it goes when the renderer evicts the state), and only ever stepped by the pose worker that owns the state in
// this frame's Parallel.For (docs/rig-patch.md 3.3). The lock is there for the host thread's leaf-dump / .lrec dump and the guard-trip dump.
//
// Matrix convention (docs/rig-patch.md 4): leafcore takes rows 0-2 of an Ogre-style skin matrix (column vectors, translation in column 3);
// Meitou's palette is System.Numerics (row vectors, translation in M41..M43). Ogre m[r][c] = Numerics float at index 4c + r: a transpose.
using System.Numerics;
using System.Runtime.CompilerServices;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

public sealed unsafe class ClothChar
{
    public readonly ExtRig Ext;
    public readonly Segment Seg;      // the garment this driver moves (its cloth bones: Seg.Base..Seg.Base+Seg.Cloth.Nc-1)
    public readonly object Asset;   // the CharacterAsset it was made for: another one = a new look = a new driver
    public readonly DriverHandle Driver;
    public readonly long Key;
    public readonly string Id;
    public readonly bool Recording;
    public readonly object Lock = new();
    readonly int _nb, _nc, _base, _total;

    // per-step buffers (no allocation per frame)
    readonly float[] _body, _lastBody, _out, _pos, _prevPos;
    Matrix4x4 _lastWorld;
    bool _stepped, _haveOut;
    double _tLast;
    Vector3 _origin; bool _haveOrigin;

    // managed counters (the native ones come from leaf_driver_counters)
    public int Held, DtClamps, Refused, NonFiniteOut, Rebases, Written, Locked, BadWorld, NonUniform;
    public bool Off; public string OffWhy = "";
    public float LastDt;
    public bool GuardDumped;
    public string? FbLine;
    // the last step's world frame, for leaf-dump
    Matrix4x4 _dumpWorld;
    float _dumpDt;
    long _dumpTick;

    public static int Live, Evicted;
    static int s_recorders;
    /// <summary>When it was last drawn (GluteChar.Now ms): a full table takes the place of the one drawn longest ago (2026-12-06).</summary>
    public long DrawnMs = GluteChar.Now();
    int _counted = 1;   // 1 while it holds a place in Live (Retire or the finalizer gives it back, once)
    public bool Counted => Volatile.Read(ref _counted) == 1;

    /// <summary>Offline check only (tools/check): frees the recorder slots its convention tests used.</summary>
    public static void ResetRecordersForCheck() => s_recorders = 0;

    ClothChar(ExtRig ext, Segment seg, object asset, nint driver, long key, bool recording)
    {
        Ext = ext; Seg = seg; Asset = asset; Driver = new DriverHandle(driver); Key = key; Id = Game.GameAccess.IdText(key); Recording = recording;
        Book = Report.Cloth.Open(Id);
        _nb = ext.Nb; _nc = seg.Cloth.Nc; _base = seg.Base; _total = ext.Rig.BoneCount;
        _body = new float[_nb * 12]; _lastBody = new float[_nb * 12]; _out = new float[(_nb + _nc) * 12];
        _pos = new float[_nc * 3]; _prevPos = new float[_nc * 3];
        Interlocked.Increment(ref Live);
    }

    ~ClothChar() { if (Interlocked.Exchange(ref _counted, 0) == 1) Interlocked.Decrement(ref Live); Report.Cloth.Retire(Book); }   // a backstop: its counters fold once (managed only)

    /// <summary>This driver's book in the cloth ledger (counters in managed memory, written by its own step; 2026-12-04).</summary>
    public readonly CounterLedger.Entry Book;
    /// <summary>Its step time so far (ms) and the slowest step, copied by its own step: HostTick and the 5 s line read these, never native memory.</summary>
    public double MsSumSeen, MsMaxSeen;
    public bool Retired => Book.IsRetired;

    /// <summary>The driver leaves (a new look, its character dropped): its counters fold into the ledger once, then its native driver is freed
    /// NOW, under its lock (a step in flight holds the handle until it returns; later calls see Off). 0.6.3, the use-after-free TheIvoryDisaster
    /// found: drivers used to be freed only by the GC finalizer, underneath threads still reading them.</summary>
    public void Retire()
    {
        lock (Lock)
        {
            if (Book.IsRetired) return;
            Off = true; OffWhy = "retired";
            // 2026-12-06: Live went down only in the finalizer, so after 64 looks the driver cap refused every new cape (the glute bug)
            if (Interlocked.Exchange(ref _counted, 0) == 1) Interlocked.Decrement(ref Live);
            Report.Cloth.Retire(Book);
            Driver.Dispose();
        }
    }

    /// <summary>The ledger's cloth fields, from the driver's native counters (in Report.ClothFields order).</summary>
    void BookStep()
    {
        var c = LeafCore.Counters(Driver);
        Span<long> v = stackalloc long[14] { c.Steps, c.Paused, c.CapPushes, c.TetherClamps, c.LiftClamps, c.NonFinite, (long)c.ResetsJump + c.ResetsNaN,
            c.Faults, c.BadBody, double.IsFinite(c.MsSum) ? (long)(c.MsSum * 1000.0) : -1, c.RecordedFrames, c.PushByPack, c.PushByWeapon, c.ExtraInside };
        Report.Cloth.Update(Book, v);
        if (double.IsFinite(c.MsSum) && c.MsSum >= 0) Volatile.Write(ref MsSumSeen, c.MsSum);
        if (double.IsFinite(c.MsMax) && c.MsMax > MsMaxSeen && c.MsMax < 1e4) MsMaxSeen = c.MsMax;
    }

    /// <summary>A driver for one wearer; null (logged) when leafcore refuses.</summary>
    public static ClothChar? Create(ExtRig ext, object asset, long key) => Create(ext, ext.Segments[0], asset, key);

    public static ClothChar? Create(ExtRig ext, Segment seg, object asset, long key)
    {
        var cloth = seg.Cloth;
        nint d;
        lock (cloth.CreateLock) d = LeafCore.leaf_driver_create(cloth.Handle, cloth.Thigh);
        if (d == 0)
        {
            Leaf.LogRule("driver refused", Strings.Format("log.driver_failed", Game.GameAccess.IdText(key), cloth.WornName, LeafCore.LastError()));
            return null;
        }
        bool rec = false;
        if (Interlocked.Increment(ref s_recorders) <= Leaf.RecordWearers)
        {
            fixed (byte* g = LeafCore.Z(cloth.WornName), w = LeafCore.Z("meitou " + Game.GameAccess.IdText(key)), b = LeafCore.Z(cloth.BodySkelName))
                rec = LeafCore.leaf_driver_record_begin(d, Leaf.RecordFrames, g, w, b) == LeafCore.Ok;
        }
        var cc = new ClothChar(ext, seg, asset, d, key, rec);
        Leaf.LogRule("driver", Strings.Format("log.driver", cc.Id, cloth.WornName, ext.Nb, cloth.Nc, rec ? $"recording {Leaf.RecordFrames} frames from attach" : "not recorded"));
        return cc;
    }

    /// <summary>The pose postfix's work for one character. bones / previous: CharState.Bones / Previous after Meitou's pose.</summary>
    /// <summary>dtScale: WP-B's gate (S9: ClothSpeedCap 1.5 and the 10x cap), applied to the shown-clock dt BEFORE the MaxDt clamp.</summary>
    public void Step(Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world, float dtScale = 1f)
    {
        DrawnMs = GluteChar.Now();   // drawn this frame: it keeps its place in a full table
        if (Off) return;
        if (!Monitor.TryEnter(Lock)) { Locked++; WriteHeld(bones); return; }   // a dump holds it: keep last frame's cloth
        try { StepLocked(bones, previous, world, dtScale); }
        finally { Monitor.Exit(Lock); }
    }

    /// <summary>WP-B's Freeze: the last cloth written again, no step.
    /// A real freeze (LOD frozen, paused, storm, bed: the plugin's ACT_FREEZE, chainDt 0 + rate.Reset, ChainRig.cpp:2615) moves the clock base
    /// on, so the first step after it is one frame, not the frozen time. keepGap (a rate skip of the 30 / 15 Hz tiers): the base stays, and the
    /// next step takes the skipped frames' time (the plugin's RateAcc.Take), capped at <see cref="RateSkipMaxDt"/> instead of MaxDt.</summary>
    public void Hold(Matrix4x4[] bones, bool keepGap = false)
    {
        if (Off) return;
        if (!Monitor.TryEnter(Lock)) { Locked++; WriteHeld(bones); return; }
        try
        {
            WriteHeld(bones);
            if (keepGap) { _owedSkip = true; RateSkips++; }
            else { if (_stepped) _tLast = ClothClock.GameSeconds; _owedSkip = false; Frozen++; }
        }
        finally { Monitor.Exit(Lock); }
    }

    /// <summary>The in-game wind push for a wearer (WP-C's provider: (driver, world position, node scale) -> scene units / s^2); null = no wind
    /// (0 is fed, as before). The title has its own (TitleWind).</summary>
    public static Func<ClothChar, Vector3, float, Vector3>? WorldWind;
    LeafFlightAirTrack _air = FlightAir.NewTrack();   // 2026-11-30: the air of flight (ABI 23) for this wearer
    /// <summary>The character's id number ((slot &lt;&lt; 32) | generation) from the draw key, for WasdLink.</summary>
    long IdNum => Key == long.MinValue ? long.MinValue : Game.GameAccess.IdNumber(Game.GameAccess.KeyToId(Key).Slot, Game.GameAccess.KeyToId(Key).Gen);
    public static int WindSteps, WindNonZero;
    static float s_lastWind;
    public static float LastWind => Volatile.Read(ref s_lastWind);

    /// <summary>The look's pack / weapon capsules this driver has (LookColliders.Apply's key; null: none set yet).</summary>
    public object? ExtraKey;
    readonly ExtraCapsSlot _extraSlot = new();
    public int ExtraCount;

    /// <summary>Lock-free check for LookColliders.Apply: true when this typed key is already applied (and ExtraKey was not replaced externally).</summary>
    internal bool HasExtraCaps(ExtraCapsKey key)
    {
        var b = _extraSlot.Current;
        return b is not null && !b.IsLegacy && b.Key == key && ReferenceEquals(b.Published, ExtraKey);
    }

    /// <summary>Sets the driver's extra colliders (leafcore ABI 12, all or nothing), under the lock: never during its step. False: refused (logged;
    /// leafcore leaves the set empty), the key is still taken so the same set is not retried every frame.</summary>
    public unsafe bool SetExtraCaps(LeafBoneCap[] caps, object key)
    {
        bool hp = CapeChar.HasPackCaps(caps);
        ExtraCapsBox box = key switch
        {
            ExtraCapsKey ek => ExtraCapsBox.Typed(ek, hp, key),
            ValueTuple<LookCaps?, bool, bool> t => ExtraCapsBox.Typed(new ExtraCapsKey(t.Item1, t.Item2, t.Item3, true), hp, key),
            _ => ExtraCapsBox.Legacy(key, hp, key),
        };
        return SetExtraCapsImpl(caps, box, key);
    }

    /// <summary>Typed SetExtraCaps for LookColliders.Apply; publishes public ExtraKey as the baseline (Caps, Backpack, Weapons) tuple.</summary>
    internal unsafe bool SetExtraCapsCore(LeafBoneCap[] caps, ExtraCapsKey key)
    {
        object fieldVal = (key.Caps, key.Backpack, key.Weapons);
        return SetExtraCapsImpl(caps, ExtraCapsBox.Typed(key, CapeChar.HasPackCaps(caps), fieldVal), fieldVal);
    }

    unsafe bool SetExtraCapsImpl(LeafBoneCap[] caps, ExtraCapsBox box, object? fieldValue)
    {
        lock (Lock)
        {
            if (Off || Driver.IsClosed) return false;
            ExtraKey = fieldValue;
            _extraSlot.Publish(box);
            int rc;
            fixed (LeafBoneCap* p = caps) rc = LeafCore.leaf_driver_set_extra_caps(Driver, caps.Length == 0 ? null : p, caps.Length);
            if (rc != LeafCore.Ok)
            {
                ExtraCount = 0;
                Leaf.LogRule("extra caps refused", Strings.Format("log.extra_refused", Id, Seg.Cloth.WornName, caps.Length, LeafCore.LastError()));
                return false;
            }
            ExtraCount = caps.Length;
            Leaf.LogRule("extra caps", Strings.Format("log.extra_set", Id, Seg.Cloth.WornName, caps.Count(c => c.Kind == LeafCore.BoneCapPack),
                caps.Count(c => c.Kind == LeafCore.BoneCapWeapon)));
            return true;
        }
    }

    /// <summary>The plugin's cap on the time a step owes after rate skips (RateAcc, 0.25 s).</summary>
    public const float RateSkipMaxDt = 0.25f;
    bool _owedSkip;
    /// <summary>Frames held by a real freeze; frames skipped by a LOD rate tier (their time goes to the next step); catch-up steps above MaxDt.</summary>
    public int Frozen, RateSkips, SkipCatchUps;

    void StepLocked(Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world, float dtScale)
    {
        if (Off || Driver.IsClosed) return;   // retired while this frame waited
        int nb = _nb, n = nb + _nc;   // the driver's own frame: body + this garment's cloth
        // Meitou 0.22+'s GearSway doubles the palette (2 * _total) when a character wears a swayed backpack (asset.SwayPalette):
        // the rig's own bones sit in 0.._total-1 and the swung backpack copies sit in _total..2*_total-1. Accept both.
        if (bones.Length != _total && bones.Length != _total * 2) { Refused++; Leaf.LogRule("palette size", Strings.Format("log.palette_size", Id, bones.Length, _total)); return; }

        // A first pose or a snap copied Bones into Previous before this postfix (Repose 1577-1581): the body range is then bitwise equal.
        bool snap = previous.Length == bones.Length && SameBody(bones, previous, nb);

        // body palette -> Ogre rows (transpose)
        fixed (Matrix4x4* src = bones)
        fixed (float* dst = _body)
        {
            float* s = (float*)src;
            for (int b = 0; b < nb; b++)
                for (int r = 0; r < 3; r++)
                    for (int c = 0; c < 4; c++)
                        dst[b * 12 + r * 4 + c] = s[b * 16 + c * 4 + r];
        }

        double t = ClothClock.GameSeconds;
        float dt, gameDt = 0f;
        if (!_stepped) { dt = 0; _tLast = t; }
        else
        {
            double d = t - _tLast;
            if (d > 0) _tLast = t; else d = 0;
            gameDt = (float)d;   // unscaled game seconds: the flight air measures the wearer's speed over these
            dt = (float)d * (dtScale > 0 && float.IsFinite(dtScale) ? dtScale : 1f);
            float cap = _owedSkip ? RateSkipMaxDt : Leaf.MaxDt;   // after rate skips: the plugin's RateAcc cap (WP-B, 2026-11-17)
            _owedSkip = false;
            if (dt > Leaf.MaxDt && dt <= cap)
            {
                SkipCatchUps++;
                Leaf.LogRule("rate catch-up", Strings.Format("log.rate_catchup", Id, dt, Leaf.MaxDt, RateSkipMaxDt));
            }
            else if (dt > cap) { DtClamps++; Leaf.LogRule("dt clamp", Strings.Format("log.dt_clamp", Id, dt, cap)); dt = cap; }
        }

        // Nothing moved (paused, or a frame between ticks with the same snapshot): keep the last cloth exactly, no step.
        if (_stepped && _haveOut && dt == 0 && world.Equals(_lastWorld) && _body.AsSpan().SequenceEqual(_lastBody))
        {
            Held++;
            WriteOut(bones, previous, snap);
            return;
        }

        if (!Matrix4x4.Decompose(world, out var scale, out var rot, out var trans) || !float.IsFinite(trans.X + trans.Y + trans.Z + scale.X))
        {
            BadWorld++;
            Leaf.LogRule("bad world", Strings.Format("log.bad_world", Id));
            return;
        }
        float sc = (scale.X + scale.Y + scale.Z) / 3;
        if (MathF.Abs(scale.X - scale.Y) > 1e-3f * sc || MathF.Abs(scale.X - scale.Z) > 1e-3f * sc) { NonUniform++; Leaf.LogRule("non-uniform", Strings.Format("log.nonuniform", Id, scale)); }
        if (!_haveOrigin || Vector3.Distance(trans, _origin) > Leaf.RebaseDistance)
        {
            if (_haveOrigin) { Rebases++; Leaf.LogRule("rebase", Strings.Format("log.rebase", Id)); }
            _origin = new Vector3(MathF.Round(trans.X), MathF.Round(trans.Y), MathF.Round(trans.Z));
            _haveOrigin = true;
        }
        var p = trans - _origin;

        var si = new LeafStepIn { Size = (uint)sizeof(LeafStepIn), Dt = dt, S = sc, Clock = (float)t };
        si.P[0] = p.X; si.P[1] = p.Y; si.P[2] = p.Z;
        si.Q[0] = rot.W; si.Q[1] = rot.X; si.Q[2] = rot.Y; si.Q[3] = rot.Z;   // in game the wind stays 0 until W6
        if (ClothClock.OnTitle)
        {   // the title only: 20 mph screen-right (TitleWind); a game frame clears OnTitle, so it never reaches the world
            Interlocked.Increment(ref TitleWind.Steps);
            var tw = TitleWind.Push(t, sc);
            si.Wind[0] = tw.X; si.Wind[1] = tw.Y; si.Wind[2] = tw.Z;
        }
        else if (WorldWind is { } ww)
        {   // in game: the world's wind push for this wearer (WP-C sets the provider; scene units / s^2, the plugin's bone-route formula there)
            Vector3 w;
            try { w = ww(this, trans, sc); } catch (Exception e) { w = Vector3.Zero; Leaf.Exception("world wind", e); }
            if (float.IsFinite(w.X + w.Y + w.Z))
            {
                si.Wind[0] = w.X; si.Wind[1] = w.Y; si.Wind[2] = w.Z;
                Interlocked.Increment(ref WindSteps);
                if (w != Vector3.Zero) Interlocked.Increment(ref WindNonZero);
                Volatile.Write(ref s_lastWind, w.Length());
            }
        }
        if (!ClothClock.OnTitle)
        {   // 2026-11-30: the air of flight while WASD says this wearer flies or glides (the user: the Warlord's cloak "droops down")
            var (fm, fmps) = WasdLink.ModeForIdNum(IdNum);
            var air = FlightAir.Push(ref _air, fm, fmps, trans, rot, 10f * sc, gameDt);
            if (air != Vector3.Zero) { si.Wind[0] += air.X; si.Wind[1] += air.Y; si.Wind[2] += air.Z; }
        }
        // WP-I (adeb3e8, kind overload 8b5a94f): the window's and the page's settings, re-read exactly per rig kind (garment / pack / head),
        // class, material and worn mesh after a change (the rig's own tuning bit for bit until then). The .lrec header takes the last step's
        // tuning, so replays stay exact.
        var gc = Seg.Cloth;
        var tuning = LeafLive.Tuning(gc.Tuning, gc.Kind, gc.ArmourClass, gc.ArmourMaterial, gc.WornName, gc.Drape);
        if (_air.Weight > 0f) tuning.MaxLiftDeg = FlightAir.LiftCap(tuning.MaxLiftDeg, _air.Weight);   // flying: the cloth may trail level (2026-11-30)
        int rc;
        try
        {
            fixed (float* body = _body, o = _out)
                rc = LeafCore.leaf_driver_step(Driver, body, nb, &si, &tuning, o, n);
        }
        catch (ObjectDisposedException) { Off = true; OffWhy = "retired"; return; }
        _stepped = true;
        BookStep();
        LastDt = dt;
        if (rc == LeafCore.EFaulted)
        {
            Off = true; OffWhy = "fault: " + LeafCore.LastError();
            Leaf.Fault(Id, OffWhy);
            GuardDump("fault");
            return;
        }
        if (rc != LeafCore.Ok)
        {
            Refused++;
            Leaf.LogRule("step refused", Strings.Format("log.step_refused", Id, rc, LeafCore.LastError()));
            if (Refused == 1) GuardDump("refused");
            return;   // Meitou's parent-follow cloth bones stay this frame
        }
        // Every float must be finite before it reaches the palette.
        for (int i = nb * 12; i < n * 12; i++)
            if (!float.IsFinite(_out[i]))
            {
                NonFiniteOut++;
                Leaf.LogRule("non-finite out", Strings.Format("log.nonfinite_out", Id));
                GuardDump("non-finite");
                return;
            }
        _body.AsSpan().CopyTo(_lastBody);
        _lastWorld = world;
        _haveOut = true;
        _pos.AsSpan().CopyTo(_prevPos);
        fixed (float* xyz = _pos) LeafCore.leaf_driver_cloth_positions(Driver, xyz, _nc);
        _dumpWorld = world; _dumpDt = dt; _dumpTick = ClothClock.Tick;
        WriteOut(bones, previous, snap);

        if (FbLine is null) FbLine = MeasureFb(bones);
    }

    static bool SameBody(Matrix4x4[] a, Matrix4x4[] b, int nb)
    {
        var sa = MemoryMarshal(a, nb); var sb = MemoryMarshal(b, nb);
        return sa.SequenceEqual(sb);
    }

    static ReadOnlySpan<byte> MemoryMarshal(Matrix4x4[] m, int count) =>
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(m.AsSpan(0, count));

    void WriteHeld(Matrix4x4[] bones)
    {
        if (!_haveOut || (bones.Length != _total && bones.Length != _total * 2)) return;
        WriteOut(bones, null, false);
        _carry ??= HeldCarry.Of(Ext, _base, _nc);
        _written ??= h => HeldOut(h - _base);
        if (_carry.Apply(bones, _lastBody, _written)) Carried++;   // the held cloth goes along with the body
    }
    HeldCarry? _carry; Func<int, Matrix4x4>? _written;
    public int Carried;
    Matrix4x4 HeldOut(int k)
    {
        int o = (_nb + k) * 12;
        return new(_out[o], _out[o + 4], _out[o + 8], 0, _out[o + 1], _out[o + 5], _out[o + 9], 0, _out[o + 2], _out[o + 6], _out[o + 10], 0, _out[o + 3], _out[o + 7], _out[o + 11], 1);
    }

    /// <summary>The cloth bones' skin matrices into the palette (Ogre rows -> Numerics); on a first pose / snap into Previous too.</summary>
    void WriteOut(Matrix4x4[] bones, Matrix4x4[]? previous, bool snap)
    {
        int nb = _nb, n = nb + _nc;
        fixed (float* o = _out)
        fixed (Matrix4x4* dst = bones)
        {
            float* d = (float*)dst;
            for (int b = nb; b < n; b++)
            {
                float* m = d + (_base + b - nb) * 16;   // this garment's cloth bones sit at Seg.Base.. in the extended rig
                for (int r = 0; r < 3; r++)
                    for (int c = 0; c < 4; c++)
                        m[c * 4 + r] = o[b * 12 + r * 4 + c];
                m[3] = 0; m[7] = 0; m[11] = 0; m[15] = 1;
            }
        }
        Written++;
        if (ClothClock.OnTitle) Interlocked.Increment(ref TitleWind.Writes);
        if (snap && previous is not null && previous.Length == bones.Length) bones.AsSpan(_base, _nc).CopyTo(previous.AsSpan(_base, _nc));
    }

    string MeasureFb(Matrix4x4[] bones)
    {
        var c = Seg.Cloth; var rm = Seg.RigMesh;
        if (c.WornMesh is null || rm is null) return "F-b: not measured (meshes not read)";
        try
        {
            // Split (2026-11-17, WP-B's report of the female Dustcoat in the character editor: max 0.73 posed, 2e-6 at bind offline): vertices
            // without cloth weight must match the worn mesh in ANY pose (pass / FAIL); cloth vertices differ by design once the legs leave the
            // bind pose (their thigh weights are replaced by cloth bones resting on their anchors), so they are reported, not judged. The
            // bind-pose F-b of the whole rig mesh is the offline check's (LeafCheck: every Test Squad rig, <= 4e-6).
            var r = rm.CompareSplit(bones, c.WornMesh, bones, _nb);
            if (r is not { } v) return $"F-b: not comparable (rig blocks {rm.Layout}, worn blocks {c.WornMesh.Layout})";
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string F(float x) => x.ToString("0.#####", inv);
            string line = $"F-b: body vertices max |d|={F(v.Body.Max)} mean={F(v.Body.Mean)} over {v.Body.Verts} -> {(v.Body.Max <= 0.05f ? "pass" : "FAIL")} (<= 0.05); "
                + $"cloth vertices (info, posed) max {F(v.Cloth.Max)} mean {F(v.Cloth.Mean)} over {v.Cloth.Verts} (first LEAF step, at rest)";
            Leaf.LogRule("F-b", "LEAF " + Id + " " + c.WornName + " " + line);
            return line;
        }
        catch (Exception e) { return "F-b: error " + e.GetType().Name + ": " + e.Message; }
    }

    // ---- reading (host thread, under the lock)
    public LeafCounters Counters() => LeafCore.Counters(Driver);

    public readonly record struct BoneRow(int Group, int Order, string Bone, string Parent, bool Pinned, Vector3 Pos, Quaternion Rot, Vector3 Vel);

    /// <summary>The last step's cloth bones in world units (position, rotation, velocity), in drive order.</summary>
    public List<BoneRow> Rows()
    {
        var rows = new List<BoneRow>(_nc);
        lock (Lock)
        {
            if (!_haveOut) return rows;
            var world = _dumpWorld;
            Matrix4x4.Decompose(world, out _, out var worldRot, out _);
            for (int i = 0; i < _nc; i++)
            {
                int h = _nb + i, he = _base + i;   // h: in the driver's output, he: in the extended rig
                var pm = new Vector3(_pos[i * 3], _pos[i * 3 + 1], _pos[i * 3 + 2]);
                var pw = Vector3.Transform(pm, world);
                var vel = Vector3.Zero;
                if (_dumpDt > 0)
                {
                    var pp = Vector3.Transform(new Vector3(_prevPos[i * 3], _prevPos[i * 3 + 1], _prevPos[i * 3 + 2]), world);
                    vel = (pw - pp) / _dumpDt;
                }
                // the bone's model rotation = skin rotation x bind rotation (the skin matrix's 3x3, scale removed)
                var m = new Matrix4x4(
                    _out[h * 12 + 0], _out[h * 12 + 4], _out[h * 12 + 8], 0,
                    _out[h * 12 + 1], _out[h * 12 + 5], _out[h * 12 + 9], 0,
                    _out[h * 12 + 2], _out[h * 12 + 6], _out[h * 12 + 10], 0,
                    0, 0, 0, 1);
                var q = Matrix4x4.Decompose(m, out _, out var skinRot, out _) ? Quaternion.Normalize(worldRot * skinRot * Ext.BindRotation[he]) : Quaternion.Identity;
                rows.Add(new BoneRow(Ext.Group[he], i, Ext.Rig.ByHandle[he]!.Name, Ext.ParentName[he], Ext.Pinned[he], pw, q, vel));
            }
        }
        return rows;
    }

    public long DumpTick => _dumpTick;

    /// <summary>Writes the recorder ring as a .lrec (host thread or a worker task; takes the lock).</summary>
    public string? DumpLrec(string path, string reason)
    {
        if (!Recording) return "not recording (only the first " + Leaf.RecordWearers + " wearers record from attach)";
        lock (Lock)
        {
            int rc;
            fixed (byte* p = LeafCore.Z(path), r = LeafCore.Z(reason))
                rc = LeafCore.leaf_driver_record_dump(Driver, p, r);
            return rc == LeafCore.Ok ? null : LeafCore.LastError();
        }
    }

    /// <summary>A guard tripped: dump this wearer's recording once, off the pose worker.</summary>
    void GuardDump(string reason)
    {
        Interlocked.Increment(ref Leaf.GuardTrips);
        if (GuardDumped || !Recording) return;
        GuardDumped = true;
        string path = Path.Combine(Leaf.RecordDir, $"{DateTime.Now:yyyyMMdd-HHmmss}_{Id.Replace(':', '_')}_{reason}.lrec");
        Task.Run(() =>
        {
            string? err = DumpLrec(path, "guard " + reason);
            Leaf.Log(err is null ? Strings.Format("log.lrec_written", Id, path, "guard " + reason) : Strings.Format("log.lrec_failed", Id, err));
        });
    }
}

/// <summary>The drivers by CharState: one per LEAF garment (segment) of the state's look.</summary>
public static class ClothTable
{
    public static readonly ConditionalWeakTable<object, ClothChar?[]> ByState = new();
    static readonly object s_create = new();

    public static IEnumerable<ClothChar> All()
    {
        foreach (var kv in ByState)
            foreach (var c in kv.Value)
                if (c is not null && !c.Retired) yield return c;
    }

    /// <summary>The state's drivers for this asset (made on first need; an entry stays null when capped or refused). Pose workers call it.</summary>
    public static ClothChar?[] For(object state, object asset, ExtRig ext, Func<long> key) =>
        ForCore(state, asset, ext, key, null, null);

    /// <summary>Allocation-free overload passing <paramref name="renderer"/> and <paramref name="keyOf"/> only when creating drivers.</summary>
    public static ClothChar?[] For(object state, object asset, ExtRig ext, object renderer, Func<object, object, long> keyOf) =>
        ForCore(state, asset, ext, null, renderer, keyOf);

    static ClothChar?[] ForCore(object state, object asset, ExtRig ext, Func<long>? key, object? renderer, Func<object, object, long>? keyOf)
    {
        if (ByState.TryGetValue(state, out var arr) && arr.Length == ext.Segments.Length)
        {
            int use = Usable(arr, asset);
            if (use > 0) return arr;
            if (use == 0 && Waiting(state, asset)) { Interlocked.Increment(ref EmptyWaits); return arr; }   // no driver for this look: asked again in a second
        }
        lock (s_create)
        {
            if (ByState.TryGetValue(state, out arr))
            {
                if (arr.Length == ext.Segments.Length && Usable(arr, asset) > 0) return arr;
                ByState.Remove(state);   // a new look: the old drivers go (reset to bind with the new asset, docs/rig-patch.md 5)
                foreach (var oc in arr) oc?.Retire();   // 0.6.3: freed now, their counters folded once (never by the finalizer under a reader)
                var old = arr.FirstOrDefault(c => c is not null);
                if (old is not null) Leaf.LogRule("new look", Strings.Format("log.new_look", old.Id));
            }
            arr = new ClothChar?[ext.Segments.Length];
            // a look that got no driver a moment ago (after a reset dropped its empty entry): no new try before its second is over
            if (Waiting(state, asset)) { Interlocked.Increment(ref EmptyWaits); ByState.AddOrUpdate(state, arr); return arr; }
            long k = key is not null ? key() : keyOf!(renderer!, state);
            if (!States.MayBuild(k)) { ByState.AddOrUpdate(state, arr); Wait(state, asset); return arr; }   // WP-B S11: the rebuild guard (arr all null, logged there)
            if (ClothChar.Live + arr.Length > Leaf.MaxDrivers) FreePlaces(state, arr.Length);
            bool any = false;
            for (int i = 0; i < arr.Length; i++)
            {
                if (ClothChar.Live >= Leaf.MaxDrivers) { Leaf.LogRule("driver cap", Strings.Format("log.driver_cap", Leaf.MaxDrivers)); break; }
                arr[i] = ClothChar.Create(ext, ext.Segments[i], asset, k);
                any |= arr[i] is not null;
            }
            ByState.AddOrUpdate(state, arr);
            if (!any) Wait(state, asset);
            return arr;
        }
    }

    // 2026-12-20 (a player: hitching in the Hub): a look that ended with NO driver (the table full, the rebuild guard, leafcore refusing)
    // came back to the slow path on EVERY frame, for every such character on screen: the one lock all pose workers share, the renderer's whole
    // state list walked for the key (a boxed entry each), the whole table listed for a place to free, a native create tried again, and
    // every try counted against the rebuild guard's 120 builds, which then refused real ones. Now it is asked again once a second.
    public const long EmptyRetryMs = 1000;
    /// <summary>Frames a character without a driver waited instead of trying again (the 5 s line).</summary>
    public static long EmptyWaits;
    sealed class EmptyMark { public object? Asset; public long Until; }
    static readonly ConditionalWeakTable<object, EmptyMark> s_empty = new();

    /// <summary>Drivers in the array usable for this asset: more than 0 = use it; 0 = none at all; -1 = another look's (rebuild).</summary>
    static int Usable(ClothChar?[] arr, object asset)
    {
        int n = 0;
        foreach (var c in arr)
        {
            if (c is null) continue;
            if (!ReferenceEquals(c.Asset, asset)) return -1;
            n++;
        }
        return n;
    }

    static bool Waiting(object state, object asset) =>
        s_empty.TryGetValue(state, out var m) && ReferenceEquals(Volatile.Read(ref m.Asset), asset) && GluteChar.Now() < Volatile.Read(ref m.Until);

    static void Wait(object state, object asset)
    {
        var m = s_empty.GetValue(state, _ => new EmptyMark());
        Volatile.Write(ref m.Until, GluteChar.Now() + EmptyRetryMs);
        Volatile.Write(ref m.Asset, asset);
    }

    public static void Drop(object state)
    {
        if (!ByState.TryGetValue(state, out _)) return;
        lock (s_create)
            if (ByState.TryGetValue(state, out var arr)) { ByState.Remove(state); foreach (var c in arr) c?.Retire(); }
    }

    /// <summary>A full table (2026-12-06): the characters whose drivers were drawn longest ago (none for GluteChar.IdleMs) give their places,
    /// one whole character at a time, until <paramref name="need"/> fit or none is idle. Caller holds s_create.</summary>
    static void FreePlaces(object except, int need)
    {
        while (ClothChar.Live + need > Leaf.MaxDrivers)
        {
            var owners = new List<(object State, ClothChar?[] Arr, long Drawn)>();
            foreach (var kv in ByState)
            {
                if (ReferenceEquals(kv.Key, except)) continue;
                long last = long.MinValue; bool any = false;
                foreach (var c in kv.Value) if (c is not null && !c.Retired) { any = true; if (c.DrawnMs > last) last = c.DrawnMs; }
                if (any) owners.Add((kv.Key, kv.Value, last));
            }
            int v = GluteChar.PickVictim(owners.Select(o => o.Drawn).ToArray(), GluteChar.Now(), GluteChar.IdleMs);
            if (v < 0) return;
            ByState.Remove(owners[v].State);
            foreach (var c in owners[v].Arr) c?.Retire();
            Interlocked.Increment(ref ClothChar.Evicted);
            Leaf.LogRule("driver evict", $"LEAF cloth: driver table full ({Leaf.MaxDrivers}): the character drawn longest ago gives its places (further ones not logged)");
        }
    }
}
