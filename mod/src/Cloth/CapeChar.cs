// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The hand-rigged cape on a wearer (the Drifter's Poncho's leaf.json rig_mesh; user 2026-11-17: "Yes, port the hand rig"): one leafcore cape
// in the palette form (leafcore ABI 15, WP-0 105d502: leaf_cape_*_palette over LEAF's CapeStep.h = the plugin's UpdateCape maths) per wearer
// and cape segment. Inside leafcore: the cape's body bones from the skin matrices, the shoulder line / pelvis / neck, the body capsules (the
// plugin's BuildBodyCapsules), the yoke, the pack / weapon capsules posed by their bones, the ground, the Inertia fade, the gear fit. Here:
// the scene frame (the world, re-based near the wearer), the settings (the user's LEAF.ini copy at the page's Liveliness, as the plugin
// folds it), the wind (the title's, or WP-C's world wind), the extra capsules (LookColliders) and the cloth rows written at the segment's
// handles. Body rows are never written back (Meitou's body pose stays the game's).
// Not yet: the coat measure (Coat -1, the hull fit), the bulk numbers (BulkFromWeight: 0 = bare), the terrain height (NaN = the feet).
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

public sealed unsafe class CapeChar
{
    public readonly object Lock = new();
    public readonly ExtRig Ext;
    public readonly BeadSegment Seg;
    public readonly object Asset;
    public readonly string Id;
    /// <summary>The renderer's key of the wearer (long.MinValue = unknown); Id is its c:slot.gen text then.</summary>
    public long Key = long.MinValue;
    readonly CapeHandle _h;
    readonly int _nb, _nc;
    readonly int[] _row;             // cloth row k -> extended-rig handle (Seg.Base + the HandRig index of the same bone name)
    readonly float[] _body, _out;
    readonly float[] _lastBody;   // the body of the last WRITTEN step (HeldCarry)
    readonly Matrix4x4[] _last;
    double _tLast; bool _stepped, _wroteOnce;
    Vector3 _origin; bool _haveOrigin;
    object? _extraKey;
    readonly ExtraCapsSlot _extraSlot = new();
    bool _extraHasPack;
    object? _state;
    bool _hasFlight;
    float _trail;            // leaf.json "trail" (0 = off): this item's strips trail like a cape (2026-12-23)
    bool _banner, _hang;    // leaf.json "preset": "banner", "when_down": "hang" (FreeHang)
    bool _hanging; FreeHang.Settle _settle; Vector3 _lastAt; float _mps; bool _haveAt; float _limp;
    float _airScale = 1f;   // leaf.json "air" (XPBD's air density x this; 2026-12-04)   // a grid has leaf.json flight poses (ABI 21): ask WasdLink each step
    LeafFlightAirTrack _air = FlightAir.NewTrack();   // 2026-11-30: the air of flight (ABI 23) for this wearer
    long _foldLogAt;
    int _solver = LeafCore.SolverLegacy;              // 2026-12-01: ABI 26 active solver on this cape handle (leafcore starts Legacy; Step syncs to Solver)
    public static volatile int Solver = LeafCore.SolverXpbd;
    /// <summary>2026-12-04: XPBD takes the whole game time (true); false = the 0.6.2 behaviour, for the offline loft table's "before" only.</summary>
    public static bool XpbdIgnoresSpeedCap = true;
    /// <summary>Offline loft table only: changes XPBD's parameters when a cape selects it (null in the game).</summary>
    public static Func<LeafXpbdParams, LeafXpbdParams>? XpbdForCheck;
    /// <summary>Hero folds (Settings > Mods, 2026-12-26): long folds down the back of a cape and a scalloped hem. 0 = Off (default).</summary>
    public static volatile float Folds;
    float _folds;
    public static float FoldsOf(string? choice) => choice switch { "Soft" => 0.55f, "Heroic" => 1f, _ => 0f };
    public static int SolverOf(string? choice) => string.Equals(choice, "Legacy", StringComparison.Ordinal) ? LeafCore.SolverLegacy : LeafCore.SolverXpbd;
    public bool Off; public string OffWhy = "";
    public int Steps, Written, Refused, Frozen, Carried;
    public LeafCapeOut LastOut;

    /// <summary>The in-game wind (WP-C): (world position, node scale) -> WORLD wind acceleration, scene units / s^2 (no body share); null = 0.</summary>
    public static Func<Vector3, float, Vector3>? WorldWind;
    /// <summary>The per-wearer form (WP-C: the plugin's indoor fade per wearer): (renderer CharState, world position, node scale) -> WORLD
    /// wind acceleration. Used instead of WorldWind when set.</summary>
    public static Func<object, Vector3, float, Vector3>? WorldWindFor;
    public static int Live;
    /// <summary>The 5 s line (Report): all capes' steps, steps fed a non-zero wind push, steps on the title.</summary>
    public static long TotalSteps, WindSteps, TitleSteps;

    CapeChar(ExtRig ext, BeadSegment seg, object asset, CapeHandle h, int nb, int nc, int[] row, string id)
    {
        Ext = ext; Seg = seg; Asset = asset; _h = h; _nb = nb; _nc = nc; _row = row; Id = id;
        _body = new float[nb * 12]; _lastBody = new float[nb * 12]; _out = new float[(nb + nc) * 12]; _last = new Matrix4x4[nc];
        Interlocked.Increment(ref Live);
        FindGrids();
    }

    // the body skeleton file an extended rig was made on (R1 notes it; the check too)
    static readonly ConditionalWeakTable<ExtRig, string> s_bodySkel = new();
    public static void NoteBodySkel(ExtRig ext, string? path) { if (!string.IsNullOrEmpty(path)) s_bodySkel.AddOrUpdate(ext, path); }

    /// <summary>A cape for one wearer and cape segment (its BeadSpec.Tag is the rig skeleton's path); null with the reason (logged).</summary>
    public static CapeChar? Create(ExtRig ext, BeadSegment seg, object asset, string id)
    {
        try
        {
            if (seg.Spec.Tag is not string skelPath || !File.Exists(skelPath)) { Leaf.LogRule("cape refused", Strings.Format("log.cape_refused", id, seg.Spec.WornName, "rig skeleton missing")); return null; }
            if (!s_bodySkel.TryGetValue(ext, out var bodyPath) || !File.Exists(bodyPath)) { Leaf.LogRule("cape refused", Strings.Format("log.cape_refused", id, seg.Spec.WornName, "body skeleton file unknown")); return null; }
            byte[] rig = File.ReadAllBytes(skelPath), body = File.ReadAllBytes(bodyPath);
            nint c;
            fixed (byte* r = rig, b = body) c = LeafCore.leaf_cape_create_palette(r, (nuint)rig.Length, b, (nuint)body.Length);
            if (c == 0) { Leaf.LogRule("cape refused", Strings.Format("log.cape_refused", id, seg.Spec.WornName, LeafCore.LastError())); return null; }
            var h = new CapeHandle(c);
            int nb, nc;
            LeafCore.leaf_cape_palette_size(c, &nb, &nc);
            string? bad = nb != ext.Nb ? $"leafcore's body palette {nb}, the extended rig's {ext.Nb}" : nc != seg.Count ? $"leafcore's cloth rows {nc}, the segment's {seg.Count}" : null;
            // cloth row k -> the rig bone (by handle) -> its name -> the segment's index of that name
            var rigNames = OgreSkeletonReader.Read(rig).Bones.ToDictionary(x => (int)x.Handle, x => x.Name);
            var segIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int k = 0; k < seg.Count; k++) segIndex[seg.Spec.Bones[k].Name] = k;
            var row = new int[Math.Max(0, nc)];
            int moved = 0;
            for (int k = 0; bad is null && k < nc; k++)
            {
                int rb = LeafCore.leaf_cape_palette_bone(c, k);
                if (!rigNames.TryGetValue(rb, out var nm) || !segIndex.TryGetValue(nm, out int sk)) { bad = $"cloth row {k} (rig bone {rb}) not in the segment"; break; }
                row[k] = seg.Base + sk; if (sk != k) moved++;
            }
            if (bad is not null) { h.Dispose(); Leaf.LogRule("cape refused", Strings.Format("log.cape_refused", id, seg.Spec.WornName, bad)); return null; }
            var ini = Settings(out _);
            LeafCore.leaf_cape_set_inertia(c, ini.Inertia, ini.InertiaTime);
            var info = new LeafCapeInfo { Size = (uint)sizeof(LeafCapeInfo) };
            LeafCore.leaf_cape_get_info(c, &info);
            var cc = new CapeChar(ext, seg, asset, h, nb, nc, row, id);
            cc._hasFlight = ApplyLeafJson(c, info.Grids, seg.Spec.WornName, id);
            if (LeafJsonRules.Find(seg.Spec.WornName, null, out var airFrom)?.Air is float air && float.IsFinite(air))
            {
                cc._airScale = Math.Clamp(air, LeafJsonRules.AirMin, LeafJsonRules.AirMax);
                Leaf.LogRule("cape air " + seg.Spec.WornName, $"LEAF cape '{seg.Spec.WornName}': leaf.json air x{cc._airScale:0.##} for the XPBD solver ({airFrom})");
            }
            if (LeafJsonRules.Find(seg.Spec.WornName, null, out var trailFrom)?.Trail is float trail && float.IsFinite(trail) && trail > 0f)
            {
                cc._trail = Math.Clamp(trail, LeafJsonRules.TrailMin, LeafJsonRules.TrailMax);
                Leaf.LogRule("cape trail " + seg.Spec.WornName, $"LEAF cape '{seg.Spec.WornName}': leaf.json trail {cc._trail:0.##}, {info.Chains} strip(s) and {info.Grids} sheet(s) trail like a cape ({trailFrom})");
            }
            if (LeafJsonRules.Find(seg.Spec.WornName, null, out var hangFrom) is { } hr)
            {
                cc._banner = hr.Preset == FreeHang.Banner; cc._hang = hr.WhenDown == FreeHang.Hang;
                if (cc._banner && hr.Air is null) cc._airScale = FreeHang.Air;
                if (cc._banner || cc._hang) Leaf.LogRule("cape free " + seg.Spec.WornName, $"LEAF cape '{seg.Spec.WornName}': leaf.json {(cc._banner ? "preset banner " : "")}{(cc._hang ? "when_down hang " : "")}({hangFrom})");
            }
            Leaf.LogRule("cape up", Strings.Format("log.cape_up", id, seg.Spec.WornName, nb + nc, info.Grids, info.Chains, nc, info.Body == 1 ? "BODY" : "LOCAL"));
            string left = System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)info.Why) ?? "";   // the grids and chains leafcore left out, with why
            if (left.Length > 0) Leaf.LogRule("cape left out " + seg.Spec.WornName, $"LEAF cape '{seg.Spec.WornName}': part of the hand rig is not used: {left}");
            if (moved > 0) Leaf.Log(Strings.Format("log.cape_rows", id, seg.Spec.WornName, moved));
            return cc;
        }
        catch (Exception e) { Leaf.Exception("cape create", e); return null; }
    }

    // ---- leaf.json on the cape's grids (ABI 19, 2026-11-28, PZA's Valkyrie Harness: the wings "flapping around too much" at Lively,
    // and should "fan out like an angel" on a run): the rule's tuning per grid (item keys, then "rigs"."*", then the grid's own) and
    // its spread, given to leafcore; the step puts them on top of the player's settings (CapeStep.h ApplyFeel / SpreadUpdate).
    // 2026-11-29: + the flight poses (leaf.json "flight", ABI 21) on the spreading grids; true when any grid got them (the step then asks
    // WasdLink for the wearer's flight mode).
    static bool ApplyLeafJson(nint c, int grids, string worn, string id)
    {
        var rule = LeafJsonRules.Find(worn, null, out var from);
        float* st = stackalloc float[3];
        bool anyFlight = false;
        if (rule is null || (rule.Tuning is null && rule.Rigs is null && rule.Spread is null)) return false;
        for (int g = 0; g < grids; g++)
        {
            string name = System.Runtime.InteropServices.Marshal.PtrToStringAnsi(LeafCore.leaf_cape_grid_name(c, g)) ?? "";
            var t = LeafJsonRules.RuleTuning.Merge(rule.Tuning, rule.Rigs?.GetValueOrDefault("*"), rule.Rigs?.GetValueOrDefault(name));
            System.Numerics.Vector3 dir = default;
            bool spread = rule.Spread is { } sp0 && sp0.Rigs.TryGetValue(name, out dir);
            if (!t.Any && !spread) continue;
            var cfg = new LeafCapeGridCfg { Size = (uint)sizeof(LeafCapeGridCfg) };
            if (t.Stiffness is { } s) { cfg.Has |= LeafCore.FeelStiff; cfg.Stiffness = s; }
            if (t.Looseness is { } l) { cfg.Has |= LeafCore.FeelLoose; cfg.Looseness = l; }
            if (t.WindDrag is { } w) { cfg.Has |= LeafCore.FeelDrag; cfg.WindDrag = w; }
            if (t.MaxSwing is { } m) { cfg.Has |= LeafCore.FeelSwing; cfg.MaxSwing = m; }
            if (t.Gravity is { } gr) { cfg.Has |= LeafCore.FeelGravity; cfg.Gravity = gr; }
            if (spread && rule.Spread is { } sp)
            {
                cfg.Spread = 1; cfg.Dir[0] = dir.X; cfg.Dir[1] = dir.Y; cfg.Dir[2] = dir.Z;
                cfg.HoldSpread = sp.Hold; cfg.FromMps = sp.FromMps; cfg.FullMps = sp.FullMps; cfg.EaseS = sp.EaseS;
            }
            int rc = LeafCore.leaf_cape_set_grid(c, g, &cfg);
            LeafCore.leaf_cape_spread_state(c, g, st);
            var inv = CultureInfo.InvariantCulture;
            string feel = string.Join(", ", new[] { t.Stiffness is { } a ? "stiffness " + a.ToString("0.##", inv) : null, t.Looseness is { } b ? "looseness " + b.ToString("0.##", inv) : null,
                t.MaxSwing is { } e ? "max_swing " + e.ToString("0", inv) : null, t.Gravity is { } f ? "gravity " + f.ToString("0.##", inv) : null, t.WindDrag is { } h ? "wind_drag " + h.ToString("0.##", inv) : null }.Where(x => x is not null));
            string spr = !spread ? "-" : rc == LeafCore.Ok ? $"on, full turn {st[2].ToString("0", inv)} deg, {rule.Spread!.FromMps.ToString("0.#", inv)}-{rule.Spread.FullMps.ToString("0.#", inv)} m/s" : "REFUSED: " + LeafCore.LastError();
            Leaf.LogRule("cape leaf.json", Strings.Format("log.cape_grid", id, worn, name, from ?? "?", feel.Length > 0 ? feel : "-", spr));
            if (spread && rc == LeafCore.Ok && rule.Flight is { } fl)
            {
                var fc = new LeafCapeFlightCfg { Size = (uint)sizeof(LeafCapeFlightCfg), EaseS = fl.EaseS, HoverHz = fl.HoverHz, HoverDeg = fl.HoverDeg,
                                                 CruiseHz = fl.CruiseHz, CruiseDeg = fl.CruiseDeg, FadeFromMps = fl.FadeFromMps, FadeToMps = fl.FadeToMps };
                if (fl.Cruise.TryGetValue(name, out var cv)) { fc.HasCruise = 1; fc.Cruise[0] = cv.X; fc.Cruise[1] = cv.Y; fc.Cruise[2] = cv.Z; }
                if (fl.Dive.TryGetValue(name, out var dv)) { fc.HasDive = 1; fc.Dive[0] = dv.X; fc.Dive[1] = dv.Y; fc.Dive[2] = dv.Z; }
                int frc = LeafCore.leaf_cape_set_grid_flight(c, g, &fc);
                if (frc == LeafCore.Ok) anyFlight = true;
                string fs = frc == LeafCore.Ok
                    ? $"on (cruise {(fc.HasCruise == 1 ? "own" : "= open")}, dive {(fc.HasDive == 1 ? "own" : "= cruise")}; hover {fl.HoverHz.ToString("0.#", inv)} Hz x {fl.HoverDeg.ToString("0", inv)} deg, cruise {fl.CruiseHz.ToString("0.#", inv)} Hz x {fl.CruiseDeg.ToString("0", inv)} deg)"
                    : "REFUSED: " + LeafCore.LastError();
                Leaf.LogRule("cape flight", Strings.Format("log.cape_flight", id, worn, name, fs));
            }
        }
        return anyFlight;
    }

    // ---- settings: the user's LEAF.ini copy at the page's Liveliness (as the plugin's CapeParams), re-read on a new LeafLive generation
    static (int Gen, LeafCapeParams P, LeafCapeIni I)? s_settings;
    static readonly object s_settingsLock = new();

    public static LeafCapeIni Settings(out LeafCapeParams p)
    {
        var feel = LeafLive.Current;
        var s = s_settings;
        if (s is { } v && v.Gen == feel.Gen) { p = v.P; return v.I; }
        lock (s_settingsLock)
        {
            s = s_settings;
            if (s is { } v2 && v2.Gen == feel.Gen) { p = v2.P; return v2.I; }
            var prm = LeafCore.DefaultCapeParams();
            var ini = new LeafCapeIni { Size = (uint)sizeof(LeafCapeIni), CapeWind = 2.5f, CapeHold = -1, Inertia = 1, InertiaTime = 0.2f, GroundCollision = 1, LegCollision = 1, ThighRadius = 0.62f, BeadLayer = 2 };
            string why = "Settings.h defaults (no LEAF.ini copy)";
            if (Leaf.IniFound && !string.IsNullOrEmpty(Leaf.IniCopy) && File.Exists(Leaf.IniCopy))
            {
                var tryP = prm; var tryI = ini;
                int rc;
                fixed (byte* path = LeafCore.Z(Path.GetFullPath(Leaf.IniCopy))) rc = LeafCore.leaf_cape_params_from_ini(path, Math.Clamp(LevelForCheck ?? feel.Level, 0, 5), &tryP, &tryI);
                if (rc == LeafCore.Ok) { prm = tryP; ini = tryI; why = $"the LEAF.ini copy at Liveliness {LevelForCheck ?? feel.Level}"; }
                else why = "Settings.h defaults (leaf_cape_params_from_ini: " + LeafCore.LastError() + ")";
            }
            s_settings = (feel.Gen, prm, ini);
            var inv = CultureInfo.InvariantCulture;
            Leaf.Log(Strings.Format("log.cape_settings", why, prm.CapeDrag.ToString("0.###", inv), prm.CapeGravity.ToString("0.###", inv), ini.CapeWind.ToString("0.##", inv),
                ini.Inertia, ini.InertiaTime.ToString("0.##", inv), ini.LegCollision, ini.ThighRadius.ToString("0.##", inv)));
            p = prm;
            return ini;
        }
    }
    /// <summary>The pull back to the modelled shape left at trail 1, per 1/60 s.
    /// 2026-12-25 (the hood in PZA's Sandboard clips): 0.02 is about 72 units/s2 per unit off the shape and beat the
    /// air: the hood's strips stood 2.0 units behind at 14 m/s under a cape that streamed out; 0.005 (the banner's) gives 4.4.</summary>
    public static float StripHold = 0.005f;
    /// <summary>Strips that trail like a cape: the running air lifts them behind the wearer, instead of the hold keeping their modelled shape
    /// (which hung in front of a leaning runner). t 0 = the settings unchanged, 1 = air drag 6, tip mass 2.5, hold StripHold (LEAF CapeStep.h
    /// strandTrail, the LEAF Sandbox's CapeStrandTrail). Only this item's copy of the settings; grids do not read these.</summary>
    public static LeafCapeParams TrailParams(LeafCapeParams p, float t)
    {
        if (!(t > 0f)) return p;
        if (t > 1f) t = 1f;
        p.StrandAirDrag += (14f - p.StrandAirDrag) * t;
        p.StrandGravity += (0.55f - p.StrandGravity) * t;
        p.StrandMass += (1.2f - p.StrandMass) * t;
        p.StrandMaxBend += (42f - p.StrandMaxBend) * t;
        p.StrandHoldBody += (StripHold - p.StrandHoldBody) * t;
        return p;
    }
    /// <summary>The same for a grid (a flag): its pull back to the modelled shape (hold &lt; 0 = LEAF's body default, 0.05) eased to 0.005, the
    /// approved War Banner clip's CapeHold. Never above the player's own hold.</summary>
    public static float TrailHold(float hold, float t)
    {
        float h = hold < 0f ? 0.05f : hold;
        return h > 0.005f ? h + (0.005f - h) * Math.Clamp(t, 0f, 1f) : h;
    }
    void TrackSpeed(Vector3 at, float scale, float dt)
    {
        if (_haveAt && dt > 1e-4f)
        {
            var d = at - _lastAt; d.Y = 0; float v = d.Length() / dt / (10f * MathF.Max(scale, 1e-3f));
            if (v < 60f) _mps += (v - _mps) * MathF.Min(1f, dt / 0.25f);   // a jump of the node (teleport) is not a speed
        }
        if (dt > 0f || !_haveAt) { _lastAt = at; _haveAt = true; }
    }

    /// <summary>"when_down": "hang": one frame of a wearer whose cloth the state rules put away. False = this item does not hang (or cannot yet).</summary>
    public bool HangStep(Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world, int rule, bool simulated, float dtScale, LeafBoneCap[]? extra, object? extraKey)
    {
        if (!_hang || Off || !FreeHang.Covers(rule)) return false;
        _hanging = true;
        double was = _tLast; float dt = _stepped ? (float)Math.Clamp(ClothClock.GameSeconds - was, 0, 0.5) : 0f;
        bool limp = FreeHang.Limp(rule);
        _limp = limp ? MathF.Min(1f, _limp + dt) : MathF.Max(0f, _limp - dt);
        if (!limp) _settle = default;
        int a = _row.Length > 0 ? AnchorOf(_row[0]) : 0;
        Vector3 At(int h, Matrix4x4 w) => Vector3.Transform(Vector3.Transform(Ext.Rig.BindPosition[h], bones[h]), w);
        bool paused = _stepped && dt <= 0f;
        if (_wroteOnce && (!simulated || paused || (_settle.Asleep && _settle.Step(At(a, world), At(0, world), 0f, dt)) || !FreeHang.Take(Lod.Frame)))
        { Hold(bones); Carry(bones); return true; }
        if (!simulated) return false;
        Span<Vector3> before = stackalloc Vector3[_nc];
        for (int k = 0; k < _nc; k++) before[k] = Vector3.Transform(Ext.Rig.BindPosition[_row[k]], _last[k]);
        bool had = _wroteOnce;
        Step(bones, previous, world, dtScale, extra, extraKey);
        Interlocked.Increment(ref FreeHang.Hung);
        if (limp && had && !Off)
        {
            float move = 0f;
            for (int k = 0; k < _nc; k++) move = MathF.Max(move, Vector3.Distance(before[k], Vector3.Transform(Ext.Rig.BindPosition[_row[k]], _last[k])));
            if (_settle.Step(At(a, world), At(0, world), move, dt)) Interlocked.Increment(ref FreeHang.Slept);
        }
        Leaf.LogRule("cape hang " + Seg.Spec.WornName, $"LEAF cape '{Seg.Spec.WornName}': hangs on while the wearer is {Rule.Name(rule)} (when_down)");
        return true;
    }
    /// <summary>True once after a hang: the cloth goes on from where it is instead of starting from rest.</summary>
    public bool EndHang() { bool h = _hanging; _hanging = false; _limp = 0f; _settle = default; return h; }
    public bool AsleepForCheck => _settle.Asleep;
    int AnchorOf(int h) { while (h >= _nb) h = Ext.Rig.Parent[h]; return Math.Max(h, 0); }

    public static void ResetSettingsForCheck() => s_settings = null;
    /// <summary>The offline check: a Liveliness other than the page's (null = the page's).</summary>
    public static int? LevelForCheck;

    /// <summary>True when the last applied native capsule set contains a backpack capsule (pure, no allocation).</summary>
    internal static bool HasPackCaps(LeafBoneCap[]? caps)
    {
        if (caps is null) return false;
        for (int i = 0; i < caps.Length; i++)
            if (caps[i].Kind == LeafCore.BoneCapPack) return true;
        return false;
    }

    /// <summary>Decides whether native extra capsules must be set now and the applied pack state after this step (pure; called by Step).
    /// Accepts a cached ExtraCapsBox (zero-alloc steady-state path from StepFn), a published legacy _extraKey reference (external re-step callers
    /// such as Sashimono's HeldCloth), a boxed ExtraCapsKey, or any legacy key object. Never gates on ExtraCapsKey.IsSet.</summary>
    internal static bool ExtraCapsNeedSet(ExtraCapsBox? applied, object? extraKey, LeafBoneCap[]? extra, out bool hasPack, out ExtraCapsBox? nextBox, bool externalChange = false)
    {
        if (!externalChange && applied is not null
            && (ReferenceEquals(extraKey, applied) || (!applied.IsLegacy && extraKey is not null && ReferenceEquals(extraKey, applied.Published))))
        {
            if (extra is null || applied.HasPack == HasPackCaps(extra))
            {
                hasPack = applied.HasPack;
                nextBox = null;
                return false;
            }
        }

        if (extraKey is ExtraCapsBox prebuilt && !prebuilt.IsLegacy)
        {
            bool need = externalChange || applied is null || applied.IsLegacy || applied.Key != prebuilt.Key
                || (extra is not null && applied.HasPack != HasPackCaps(extra));
            if (need)
            {
                hasPack = HasPackCaps(extra);
                nextBox = prebuilt.HasPack == hasPack ? prebuilt : ExtraCapsBox.Typed(prebuilt.Key, hasPack, prebuilt.Published);
                return true;
            }
            hasPack = applied!.HasPack;
            nextBox = null;
            return false;
        }

        if (extraKey is ExtraCapsKey ek)
        {
            bool need = externalChange || applied is null || applied.IsLegacy || applied.Key != ek
                || (extra is not null && applied.HasPack != HasPackCaps(extra));
            if (need)
            {
                hasPack = HasPackCaps(extra);
                nextBox = ExtraCapsBox.Typed(ek, hasPack, (ek.Caps, ek.Backpack, ek.Weapons));
                return true;
            }
            hasPack = applied!.HasPack;
            nextBox = null;
            return false;
        }

        {
            bool need = externalChange || applied is null || !applied.IsLegacy || !Equals(applied.LegacyKey, extraKey)
                || (extra is not null && applied.HasPack != HasPackCaps(extra));
            if (need)
            {
                hasPack = HasPackCaps(extra);
                nextBox = ExtraCapsBox.Legacy(extraKey, hasPack, extraKey);
                return true;
            }
            hasPack = applied!.HasPack;
            nextBox = null;
            return false;
        }
    }

    /// <summary>Lock-free check used by StepFn: returns the already-published ExtraCapsBox when native capsules are unchanged (zero allocation).</summary>
    internal bool TryReuseExtraBox(ExtraCapsKey key, out ExtraCapsBox? box)
    {
        var b = _extraSlot.Current;
        if (b is not null && !b.IsLegacy && b.Key == key && ReferenceEquals(b.Published, Volatile.Read(ref _extraKey)))
        {
            box = b;
            return true;
        }
        box = null;
        return false;
    }

    /// <summary>One frame. bones / previous: CharState.Bones / Previous (Meitou's skin matrices, model space); world: the character's world.
    /// extra: the look's pack / weapon capsules (model bind, by bone), set again only when extraKey changes.
    /// Single entry point for both StepFn and HangStep so Harmony patches on CapeChar.Step always run.</summary>
    public void Step(Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world, float dtScale, LeafBoneCap[]? extra, object? extraKey = null)
    {
        if (Off) return;
        lock (Lock)
        {
            if (bones.Length < _nb || bones.Length < Seg.Base + _nc) { Refused++; return; }
            if (!Matrix4x4.Decompose(world, out var wsc, out var wrot, out var wtrans) || !float.IsFinite(wtrans.X + wtrans.Y + wtrans.Z + wsc.Y)) { Refused++; return; }
            double t = ClothClock.GameSeconds;
            float dt, gameDt = 0f;
            if (!_stepped) { dt = 0; _tLast = t; }
            else
            {
                double d = t - _tLast; if (d > 0) _tLast = t; else d = 0;
                gameDt = (float)d;   // unscaled game seconds: the flight air measures the wearer's speed over these
                // dtScale = WP-B's cloth speed cap. 2026-12-04 (the user: full loft "ONLY ... at 5x speed"): the cap shrank cloth time at high game
                // speed while the pins still moved the full game distance, so the cape saw ~3x the real speed at 5x. XPBD substeps itself (small,
                // capped steps), so it takes the whole game time; the legacy solver keeps the cap.
                float scale = Solver == LeafCore.SolverXpbd && XpbdIgnoresSpeedCap ? 1f : (dtScale > 0 && float.IsFinite(dtScale) ? dtScale : 1f);
                dt = MathF.Min((float)d * scale, Leaf.MaxDt);
            }
            if (!_haveOrigin || Vector3.Distance(wtrans, _origin) > Leaf.RebaseDistance)
            { _origin = new Vector3(MathF.Round(wtrans.X), MathF.Round(wtrans.Y), MathF.Round(wtrans.Z)); _haveOrigin = true; }
            var p = wtrans - _origin;

            // the pack / weapon capsules: set again only when the look's set or a switch changed (or default/unset key changed, or _extraKey was replaced externally)
            var curBox = _extraSlot.Current;
            bool extChange = curBox is not null && !ReferenceEquals(curBox.Published, Volatile.Read(ref _extraKey));
            if (ExtraCapsNeedSet(curBox, extraKey, extra, out bool hasPack, out var nextBox, extChange))
            {
                var ex = extra ?? [];
                int erc;
                fixed (LeafBoneCap* e = ex) erc = LeafCore.leaf_cape_set_extra_caps(_h, ex.Length == 0 ? null : e, ex.Length);
                _extraHasPack = hasPack;
                Volatile.Write(ref _extraKey, nextBox!.Published);
                _extraSlot.Publish(nextBox!);
                if (erc != LeafCore.Ok) Leaf.LogRule("cape extra refused", Strings.Format("log.extra_refused", Id, Seg.Spec.WornName, ex.Length, LeafCore.LastError()));
                else
                {
                    int packs = 0, weapons = 0;
                    for (int i = 0; i < ex.Length; i++)
                    {
                        if (ex[i].Kind == LeafCore.BoneCapPack) packs++;
                        else if (ex[i].Kind == LeafCore.BoneCapWeapon) weapons++;
                    }
                    Leaf.LogRule("cape extra", Strings.Format("log.extra_set", Id, Seg.Spec.WornName, packs, weapons));
                }
            }
            bool pack = _extraHasPack;

            // body palette (Numerics, row vectors) -> Ogre rows (12 floats): the transpose, as ClothChar
            fixed (Matrix4x4* src = bones) fixed (float* dst = _body)
            {
                float* s = (float*)src;
                for (int b = 0; b < _nb; b++) for (int r = 0; r < 3; r++) for (int c = 0; c < 4; c++) dst[b * 12 + r * 4 + c] = s[b * 16 + c * 4 + r];
            }
            var ini = Settings(out var prm);
            if (_trail > 0f) prm = TrailParams(prm, _trail);
            if (_banner) { TrackSpeed(wtrans, wsc.Y, gameDt); prm = TrailParams(prm, 1f); }
            var inp = new LeafCapePaletteIn
            {
                Size = (uint)sizeof(LeafCapePaletteIn), Dt = dt, S = wsc.Y, CapeWind = LeafLive.Current.Gen > 0 ? LeafLive.Current.CapeWind : ini.CapeWind, CapeHold = _trail > 0f ? TrailHold(ini.CapeHold, _trail) : ini.CapeHold, Coat = -1,
                PackWorn = pack ? 1 : 0, BulkPack = pack ? 1 : 0, Ground = ini.GroundCollision, GroundY = float.NaN, UseCaps = ini.LegCollision,
                ThighRadius = ini.ThighRadius, BeadLayer = ini.BeadLayer, Clock = (float)t,
            };
            inp.P[0] = p.X; inp.P[1] = p.Y; inp.P[2] = p.Z; inp.Q[0] = wrot.W; inp.Q[1] = wrot.X; inp.Q[2] = wrot.Y; inp.Q[3] = wrot.Z;
            // wind: the title's own (TitleWind), else the world's (WP-C, per wearer with the indoor fade), else none
            bool onTitleNow = ClothClock.OnTitle;
            Vector3 wind = onTitleNow ? TitleWind.Push(t, wsc.Y)
                         : WorldWindFor is { } wf && _state is not null ? wf(_state, wtrans, wsc.Y)
                         : WorldWind is { } ww ? ww(wtrans, wsc.Y) : Vector3.Zero;
            if (!float.IsFinite(wind.X + wind.Y + wind.Z)) wind = Vector3.Zero;
            int flyMode = LeafCore.FlyGround; float flyMps = 0f;
            if (!onTitleNow && _state is not null) (flyMode, flyMps) = WasdLink.ModeFor(_state);
            if (!onTitleNow)
            {   // 2026-11-30: the air of flight while WASD says this wearer flies or glides (/ CapeWind: the step multiplies it back)
                var air = FlightAir.Push(ref _air, flyMode, flyMps, wtrans, wrot, 10f * wsc.Y, gameDt, inp.CapeWind);
                if (air != Vector3.Zero) wind += air;
            }
            if (_banner && !onTitleNow)
            {   // a strong wind takes a flag further than a cape; the shape's pull is gone in it and on the move
                float push = wind.Length() / MathF.Max(wsc.Y, 1e-3f), gain = FreeHang.WindGain(push), hold = FreeHang.Hold(_mps, push);
                wind *= gain; inp.CapeHold = hold; prm.StrandHoldBody = MathF.Min(prm.StrandHoldBody, hold); prm.StrandHold = MathF.Min(prm.StrandHold, hold);
            }
            if (_limp > 0f) wind *= 1f - _limp;   // on the ground the wind lets go within a second, so the cloth can come to rest
            inp.Wind[0] = wind.X; inp.Wind[1] = wind.Y; inp.Wind[2] = wind.Z;
            bool windFed = wind != Vector3.Zero, onTitle = ClothClock.OnTitle;
            var info = new LeafCapeOut { Size = (uint)sizeof(LeafCapeOut) };
            int rc;
            int wantSolver = Solver;
            if (wantSolver != _solver)
            {
                int src;
                if (wantSolver == LeafCore.SolverXpbd && (_airScale != 1f || XpbdForCheck is not null))
                {   // XPBD with this item's leaf.json air (and the offline table's own change)
                    var xp = LeafCore.DefaultXpbdParams();
                    xp.AirDensity *= _airScale;
                    if (XpbdForCheck is { } xf) xp = xf(xp);
                    src = LeafCore.leaf_cape_set_solver(_h, wantSolver, &xp);
                }
                else src = LeafCore.leaf_cape_set_solver(_h, wantSolver, null);
                if (src == LeafCore.Ok) _solver = wantSolver;
            }
            float wantFolds = Folds;
            if (wantFolds != _folds && LeafCore.leaf_cape_set_folds(_h, wantFolds) == LeafCore.Ok) { _folds = wantFolds; _foldLogAt = Steps + 240; }
            if (_folds > 0 && _foldLogAt > 0 && Steps >= _foldLogAt)
            {
                _foldLogAt = 0; int fw; float fh; LeafCore.leaf_cape_get_folds(_h, &fw, &fh);
                Leaf.LogRule("cape folds " + Seg.Spec.WornName, $"LEAF cape '{Seg.Spec.WornName}': hero folds {_folds:0.##}: " + (fw > 0 ? $"{fw} fold(s), hem depth {fh * 100:0.#}% of its width" : "none (the XPBD solver and a back sheet of five columns or more needed)"));
            }
            if (_hasFlight)   // 2026-11-29: the wearer's flight mode from PZA's WASD & Controller Support (ground when it is missing / the wearer walks)
                LeafCore.leaf_cape_set_flight(_h, flyMode, flyMps);
            fixed (float* body = _body, o = _out) rc = LeafCore.leaf_cape_step_palette(_h, &prm, body, _nb, &inp, o, _nb + _nc, &info);
            if (rc != LeafCore.Ok)
            {
                Refused++;
                Leaf.LogRule("cape step refused", Strings.Format("log.cape_refused", Id, Seg.Spec.WornName, $"step {rc}: {LeafCore.LastError()}"));
                if (rc == LeafCore.EFaulted) { Off = true; OffWhy = "fault"; Leaf.Fault(Id, "cape: " + LeafCore.LastError()); }
                return;
            }
            if (PoseArmed) RecordPose(bones, t, wtrans, wrot);
            LastOut = info; _stepped = true; Steps++;
            Interlocked.Increment(ref TotalSteps); if (windFed) Interlocked.Increment(ref WindSteps); if (onTitle) Interlocked.Increment(ref TitleSteps);
            if (info.Inflate > 1.0001f) Leaf.LogRule("cape inflate", Strings.Format("log.cape_inflate", Id, Seg.Spec.WornName, info.Inflate.ToString("0.###", CultureInfo.InvariantCulture)));
            // the cloth rows (Ogre rows) -> Numerics skin matrices at the segment's handles
            for (int k = 0; k < _nc; k++)
            {
                int o = (_nb + k) * 12;
                var m = new Matrix4x4(_out[o], _out[o + 4], _out[o + 8], 0, _out[o + 1], _out[o + 5], _out[o + 9], 0, _out[o + 2], _out[o + 6], _out[o + 10], 0,
                                      _out[o + 3], _out[o + 7], _out[o + 11], 1);
                if (!float.IsFinite(m.M11 + m.M12 + m.M13 + m.M21 + m.M22 + m.M23 + m.M31 + m.M32 + m.M33 + m.M41 + m.M42 + m.M43))
                { Off = true; OffWhy = "non-finite cape output"; Leaf.Fault(Id, OffWhy); return; }
                int e = _row[k];
                bones[e] = m; _last[k] = m;
                if (!_wroteOnce && previous is not null && e < previous.Length) previous[e] = m;   // first write: no one-frame smear
            }
            _body.AsSpan().CopyTo(_lastBody);
            _wroteOnce = true; Written++;
        }
    }

    // ---- the body pose recorder (0.5.2, leaf-dump --pose; user 2026-11-18 "Yes, build it"): the game's body bones at each cape step as an
    // LPR1 file (the LEAF pose-record format) the LEAF Sandbox replays with PoseFile=: bone names, then per sample the time,
    // the scene node (world position, rotation w x y z) and each body bone's model-space position / rotation (w x y z) / scale. The question it
    // answers: the poncho's lift in game (back 41 / front 9) against RE_Kenshi's (55.8 / 30.0): Meitou's run animation, or this driver?
    // Off until a leaf-dump call arms it (the bench dumps every frame); a ring of the last PoseRing steps.
    public static volatile bool PoseArmed;
    public const int PoseRing = 600;
    Matrix4x4[]? _poseBones; double[]? _poseT; float[]? _poseNode; int _poseN, _poseHead;

    void RecordPose(Matrix4x4[] bones, double t, Vector3 pos, Quaternion rot)
    {
        _poseBones ??= new Matrix4x4[PoseRing * _nb]; _poseT ??= new double[PoseRing]; _poseNode ??= new float[PoseRing * 7];
        int i = _poseHead;
        Array.Copy(bones, 0, _poseBones, i * _nb, _nb);
        _poseT[i] = t;
        _poseNode[i * 7] = pos.X; _poseNode[i * 7 + 1] = pos.Y; _poseNode[i * 7 + 2] = pos.Z;
        _poseNode[i * 7 + 3] = rot.W; _poseNode[i * 7 + 4] = rot.X; _poseNode[i * 7 + 5] = rot.Y; _poseNode[i * 7 + 6] = rot.Z;
        _poseHead = (i + 1) % PoseRing; if (_poseN < PoseRing) _poseN++;
    }

    public int PoseSamples { get { lock (Lock) return _poseN; } }

    /// <summary>The recorded body poses as an LPR1 file; null = written (samples = the count), else the reason. A bone's model transform is
    /// its bind (scale, rotation, position) times its skin matrix (row vectors: skin = inverse bind x model).</summary>
    public string? WritePose(string path, out int samples)
    {
        lock (Lock)
        {
            samples = _poseN;
            if (_poseN == 0 || _poseBones is null || _poseT is null || _poseNode is null) return "no pose samples yet (the recorder starts at the first leaf-dump call)";
            var inv = CultureInfo.InvariantCulture;
            var rig = Ext.Rig;
            var bind = new Matrix4x4[_nb];
            for (int h = 0; h < _nb; h++)
                bind[h] = Matrix4x4.CreateScale(rig.BindScale[h]) * Matrix4x4.CreateFromQuaternion(Quaternion.Inverse(rig.BindRotationInverse[h])) * Matrix4x4.CreateTranslation(rig.BindPosition[h]);
            var sb = new System.Text.StringBuilder();
            sb.Append("LPR1 ").Append(_nb.ToString(inv)).Append(' ').Append(_poseN.ToString(inv)).Append(' ').Append(Id).Append(' ').Append(Seg.Spec.WornName).Append(" (LEAF for Meitou ").Append(Leaf.ModVersion).Append(")\n");
            for (int h = 0; h < _nb; h++) sb.Append(rig.ByHandle[h]?.Name ?? "bone" + h.ToString(inv)).Append('\n');
            int start = (_poseHead - _poseN + PoseRing) % PoseRing;
            double t0 = _poseT[start];
            static string F(float v, string f) => float.IsFinite(v) ? v.ToString(f, CultureInfo.InvariantCulture) : "0";
            for (int s = 0; s < _poseN; s++)
            {
                int i = (start + s) % PoseRing;
                sb.Append("t ").Append((_poseT[i] - t0).ToString("F4", inv)).Append(" node");
                for (int k = 0; k < 7; k++) sb.Append(' ').Append(F(_poseNode[i * 7 + k], "F5"));
                sb.Append('\n');
                for (int h = 0; h < _nb; h++)
                {
                    var m = bind[h] * _poseBones[i * _nb + h];
                    if (!Matrix4x4.Decompose(m, out var sc, out var q, out var p)) { p = m.Translation; q = Quaternion.Identity; sc = Vector3.One; }
                    q = Quaternion.Normalize(q);
                    sb.Append(F(p.X, "F5")).Append(' ').Append(F(p.Y, "F5")).Append(' ').Append(F(p.Z, "F5")).Append(' ')
                      .Append(F(q.W, "F6")).Append(' ').Append(F(q.X, "F6")).Append(' ').Append(F(q.Y, "F6")).Append(' ').Append(F(q.Z, "F6")).Append(' ')
                      .Append(F(sc.X, "F5")).Append(' ').Append(F(sc.Y, "F5")).Append(' ').Append(F(sc.Z, "F5")).Append('\n');
                }
            }
            File.WriteAllText(path, sb.ToString(), new System.Text.UTF8Encoding(false));
            return null;
        }
    }

    /// <summary>WP-B's Freeze: the last cape output written again (else Meitou's parent-follow pose would show for that frame).</summary>
    public void Hold(Matrix4x4[] bones)
    {
        if (Off || !_wroteOnce) return;
        lock (Lock)
        {
            for (int k = 0; k < _nc; k++) if (_row[k] < bones.Length) bones[_row[k]] = _last[k];
            if (_stepped) _tLast = ClothClock.GameSeconds;
            Frozen++;
        }
    }

    HeldCarry? _carry; Func<int, Matrix4x4>? _written;
    /// <summary>After a Hold: the held cloth goes along with the body (HeldCarry). A step of its own, so a mod that patches Hold and moves its cloth
    /// itself (Sashimono's banners) keeps doing that, once.</summary>
    public void Carry(Matrix4x4[] bones)
    {
        if (Off || !_wroteOnce) return;
        lock (Lock)
        {
            if (_written is null)
            {
                var at = new int[Seg.Count];
                for (int k = 0; k < _nc; k++) at[_row[k] - Seg.Base] = k;
                _written = h => _last[at[h - Seg.Base]];
            }
            _carry ??= HeldCarry.Of(Ext, Seg.Base, Seg.Count);
            if (_carry.Apply(bones, _lastBody, _written)) Carried++;
        }
    }

    public LeafCapeCounters Counters()
    {
        var c = new LeafCapeCounters { Size = (uint)sizeof(LeafCapeCounters) };
        LeafCore.leaf_cape_get_counters(_h, &c);
        return c;
    }

    /// <summary>Grid g's rows x cols (from the Rig Convention cell names "..._r<row>_c<col>", grids in the order their cells first appear).</summary>
    public (int Rows, int Cols) GridShape(int g) => g >= 0 && g < _grids.Count ? _grids[g] : (0, 0);
    public int Grids => _grids.Count;
    readonly List<(int Rows, int Cols)> _grids = [];
    readonly Dictionary<(int G, int R, int C), string> _cellName = [];

    void FindGrids()
    {
        var order = new List<string>(); var rows = new Dictionary<string, int>(); var cols = new Dictionary<string, int>();
        foreach (var b in Seg.Spec.Bones)
        {
            var m = System.Text.RegularExpressions.Regex.Match(b.Name, @"^(.*)_r(\d+)_c(\d+)$");
            if (!m.Success) continue;
            string g = m.Groups[1].Value; int r = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), c = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            if (!rows.ContainsKey(g)) { order.Add(g); rows[g] = 0; cols[g] = 0; }
            rows[g] = Math.Max(rows[g], r + 1); cols[g] = Math.Max(cols[g], c + 1);
        }
        foreach (var g in order) _grids.Add((rows[g], cols[g]));
        foreach (var b in Seg.Spec.Bones)
        {
            var m = System.Text.RegularExpressions.Regex.Match(b.Name, @"^(.*)_r(\d+)_c(\d+)$");
            if (m.Success) _cellName[(order.IndexOf(m.Groups[1].Value), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture))] = b.Name;
        }
    }

    /// <summary>leaf-dump rows (W5's hem-angle metric): every grid particle in world space, chain = the grid index, the bone = the cell's Rig
    /// Convention name (..._r&lt;row&gt;_c&lt;col&gt;), parent = the cell one row up, pinned = row 0. No rotation / velocity (identity, 0).</summary>
    public List<(int Group, int Order, string Bone, string Parent, bool Pinned, Vector3 Pos)> DumpRows()
    {
        var l = new List<(int, int, string, string, bool, Vector3)>();
        if (Off) return l;
        lock (Lock)
            for (int g = 0; g < _grids.Count; g++)
            {
                var (rows, cols) = _grids[g];
                var pts = GridPoints(g);
                if (pts.Count != rows * cols) continue;
                for (int i = 0; i < pts.Count; i++)
                {
                    int r = i / cols, c = i % cols;
                    string name = _cellName.GetValueOrDefault((g, r, c)) ?? $"grid{g}_r{r}_c{c}";
                    string parent = r == 0 ? "" : _cellName.GetValueOrDefault((g, r - 1, c)) ?? $"grid{g}_r{r - 1}_c{c}";
                    l.Add((g, i, name, parent, r == 0, pts[i]));
                }
            }
        return l;
    }

    /// <summary>Every live cape (leaf-dump).</summary>
    public static IEnumerable<CapeChar> All()
    {
        foreach (var kv in s_byState)
        {
            CapeChar?[] arr;
            lock (kv.Value) arr = [.. kv.Value.Values];
            foreach (var c in arr) if (c is not null) yield return c;
        }
    }

    /// <summary>RigPatches sets the renderer before the cape steps of a wearer (its key gives the c:slot.gen id), on the pose worker's thread.</summary>
    [ThreadStatic] public static Func<object, long>? KeyOfState;
    [ThreadStatic] internal static object? KeyRenderer;
    [ThreadStatic] internal static Func<object, object, long>? KeyOfWithRenderer;

    /// <summary>Grid g's particles in world space (leaf-dump / checks), row-major (row 0 = the pins); empty when refused.</summary>
    public List<Vector3> GridPoints(int grid)
    {
        var (r, c) = GridShape(grid);
        var l = new List<Vector3>();
        if (r * c == 0) return l;
        var buf = new float[r * c * 3];
        int rc;
        fixed (float* b = buf) rc = LeafCore.leaf_cape_grid_points(_h, grid, b, buf.Length);
        if (rc != LeafCore.Ok) return l;
        for (int i = 0; i < r * c; i++) l.Add(new Vector3(buf[i * 3], buf[i * 3 + 1], buf[i * 3 + 2]) + _origin);
        return l;
    }

    // ---- per wearer: one CapeChar per cape segment, keyed by the renderer state (dropped with a new look, as ClothTable)
    static readonly ConditionalWeakTable<object, Dictionary<BeadSegment, CapeChar?>> s_byState = new();

    /// <summary>RigPatches.CapeStep: the gate (States.Gate), then the cape's frame.</summary>
    public static void StepFn(object state, object asset, ExtRig ext, BeadSegment seg, Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world)
    {
        var gate = States.Gate(state);
        var table = s_byState.GetValue(state, _ => new Dictionary<BeadSegment, CapeChar?>());
        CapeChar? cc;
        lock (table)
        {
            if (gate.Action == ClothAction.Reset && !(gate.Rule == Rule.BackFromHide && table.TryGetValue(seg, out var hung) && hung is not null && hung.EndHang())) table.Remove(seg);
            if (!table.TryGetValue(seg, out cc) || (cc is not null && !ReferenceEquals(cc.Asset, asset)))
            {
                long key = KeyOfState is { } kf ? kf(state)
                    : KeyOfWithRenderer is { } kr && KeyRenderer is { } r ? kr(r, state)
                    : long.MinValue;
                string id = key != long.MinValue ? Game.GameAccess.IdText(key) : "cape:" + RuntimeHelpers.GetHashCode(state).ToString("x", CultureInfo.InvariantCulture);
                table[seg] = cc = Create(ext, seg, asset, id);
                if (cc is not null) cc.Key = key;
            }
        }
        if (cc is null) return;
        bool put = gate.Action == ClothAction.Hide;
        if (put && !cc._hang) return;
        cc._state = state;
        if (gate.Action == ClothAction.Freeze) { cc.Hold(bones); cc.Carry(bones); return; }
        var lc = LookColliders.Of(asset);
        var feel = LeafLive.Current;
        var extraKey = new ExtraCapsKey(lc, feel.Backpack, feel.Weapons, true);
        LeafBoneCap[]? extra = null;
        object? keyObj;
        if (cc.TryReuseExtraBox(extraKey, out var reused))
            keyObj = reused;
        else
        {
            extra = lc is null ? [] : lc.Caps.Where(c => c.Kind == LeafCore.BoneCapClothes || (c.Kind == LeafCore.BoneCapPack ? feel.Backpack : feel.Weapons)).Concat(lc.Clothes).Take(LeafCore.MaxCapeExtraCaps).ToArray();   // the clothes last (the per-capsule counters)
            keyObj = ExtraCapsBox.Typed(extraKey, HasPackCaps(extra), (extraKey.Caps, extraKey.Backpack, extraKey.Weapons));
        }
        if (put) cc.HangStep(bones, previous, world, gate.Rule, States.Simulated(state), gate.DtScale, extra, keyObj);
        else cc.Step(bones, previous, world, gate.DtScale, extra, keyObj);
    }
}
