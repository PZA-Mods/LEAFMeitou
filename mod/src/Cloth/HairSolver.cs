// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// LEAF Hair, the solver (2026-12-04). Pure: System.Numerics only (the fuzz harness drives it).
//
// One particle per strand bone, in a "sim" frame: world axes, model units (10 per metre), the character's origin rebased away (the glue's
// job). Every step runs fixed 120 Hz substeps (at most MaxSub per call; time past that is dropped and counted):
//   - the root particle sits on its target (where the ORIGINAL skin puts that point: HairBuild's anchors), interpolated across the substeps;
//   - Verlet with air drag, gravity, and Carry: that share of the root's own motion is carried into every particle (so running hair lags
//     behind, but not by the whole stride);
//   - gravity, held off at rest: the authored shape already hangs, so each particle's target is lifted by exactly the sag its pull would
//     leave, along the HEAD's up (headUp). Upright: the style rests as made; head tilted or the character lying: the lift turns with the
//     head while gravity stays down, so the hair falls;
//   - wind: LEAF's shared world wind (the capes' push, gusts and storms included), capped at WindCap, felt more toward the tips;
//   - shape matching: each particle is pulled toward its target at a rate (1/s) that falls from the root to the tip (styles keep their look,
//     only the long free parts move); a styled-up strand (spikes, a bun) is held hard;
//   - follow-the-leader lengths (inextensible; the corrections become velocity, which the drag and the shape pull take away);
//   - a cone per link around the target direction (narrow at the root, wide at the tip), every clamp counted;
//   - the colliders (skull, face, neck, shoulders, upper back): a particle keeps at least its bind-pose clearance (capped at Margin), every
//     push counted.
// A non-finite value or a jump of the root past Teleport resets the strand onto its targets (counted). Nothing here allocates per step.
using System.Numerics;

namespace PZA.LEAF.Meitou.Cloth;

/// <summary>A class's feel: shape rates root / tip (1/s), cone root / tip (degrees), air drag (1/s), carry (0..1), gravity scale.</summary>
public readonly record struct HairFeel(float RootRate, float TipRate, float ConeRoot, float ConeTip, float Drag, float Carry, float Gravity)
{
    /// <summary>The feel of a class (and a styled-up strand). Natural = the default; Lively = softer tips, less carry.</summary>
    public static HairFeel Of(HairClass c, bool styledUp, string preset = "Natural")
    {
        var f = c switch
        {
            HairClass.Long => new HairFeel(60, 1.2f, 20, 75, 1.4f, 0.45f, 1f),
            HairClass.Ponytail => new HairFeel(45, 0.8f, 30, 85, 1.0f, 0.40f, 1f),
            HairClass.Braid => new HairFeel(45, 0.6f, 30, 85, 0.9f, 0.40f, 1f),
            HairClass.Beard => new HairFeel(140, 25f, 8, 18, 3.0f, 0.80f, 1f),
            _ => new HairFeel(90, 6f, 15, 45, 2.4f, 0.60f, 1f),   // Medium (0.6.15: firmer drag so bobs settle cleanly after turns)
        };
        if (styledUp) f = f with { TipRate = MathF.Max(f.TipRate, 45f), ConeTip = MathF.Min(f.ConeTip, 18f), ConeRoot = MathF.Min(f.ConeRoot, 10f) };
        if (preset == "Lively") f = f with { TipRate = f.TipRate * 0.6f, Carry = f.Carry * 0.8f, ConeTip = MathF.Min(f.ConeTip * 1.2f, 100f) };
        else if (preset == "Subtle") f = f with { TipRate = f.TipRate * 2.0f, RootRate = f.RootRate * 1.5f, ConeTip = f.ConeTip * 0.6f, Carry = MathF.Min(1f, f.Carry + 0.2f) };
        return f;
    }
}

/// <summary>A collider in the sim frame this step (A..B capsule, R radius).</summary>
public struct HairCap { public Vector3 A, B; public float R; }

public sealed class HairSim
{
    public const float Hz = 120f, H = 1f / Hz;
    public const int MaxSub = 8, Iter = 2;
    public const float Teleport = 6f;              // 60 cm in one step: a teleport, not motion
    public const float Margin = 0.08f;             // the clearance kept at most (hair thickness)
    public const float GravityModel = 98.1f;       // 9.81 m/s^2 in model units
    public const float MaxSpeed = 400f;            // model units / s (40 m/s): a guard, counted
    public const float WindCap = 1.5f * 98.1f;     // the wind's push never above 1.5 g (a storm must not blow the hair off the head)
    public const float WindShare = 0.6f;           // hair takes this much of the capes' push (thinner, held by its shape)

    readonly int _n;
    readonly int[] _strandOf, _prevIdx, _depth;    // per particle: its strand, the particle before it (-1: a root), depth from root
    readonly float[] _len, _rate, _cosCone, _sinCone;
    readonly float[][] _floor;                      // [particle][collider]
    readonly Vector3[] _x, _xp, _t0, _t1, _ts, _disp, _bendLambda;   // position, previous, targets, cohesion scratch, XPBD bend lambda
    readonly Quaternion[] _frame;                   // parallel-transported rest-curvature frame per particle
    readonly int[] _nbrA, _nbrB;                         // adjacent-sector neighbor particle indices (-1: none), for cohesion
    readonly HairFeel[] _feel;
    readonly float[] _gscale, _windW;
    Vector3[] _cdA = [], _cdB = [];                 // this frame: how far each collider's ends move in one substep (the contact's own velocity)
    readonly float[] _touch;                       // seconds left: a collider pushed it (or a point above it on its strand) lately, so its cone gives way
                                                   // (cone and collider fought: each alone is smooth, together the tips flipped between them every frame)
    float _h = H, _hPrev = H;   // this frame's substep and the last one (time-corrected Verlet)
    float _dtAvg; int _subN;    // the frame time's running mean and the substeps a frame it holds (changed only past a margin)
    bool _ready, _capsKnown;
    HairCap[] _c0 = [], _cs = [];   // the colliders at the last frame / this substep (moved through the frame with the roots)
    Vector3 _up = Vector3.UnitY, _prevUp = Vector3.UnitY, _wind;
    float _quietSeconds;

    public const float SleepDelay = 0.25f;         // seconds of near-zero motion before idle hair sleeps
    public const float SleepSpeedSq = 1e-3f;       // (model units/s)^2 threshold for particle quietness
    public bool Awake { get; private set; } = true;
    public long Steps, Substeps, Dropped, ConeCaps, Pushes, Resets, NonFinite, SpeedCaps, WindCaps, SleepFrames;
    public int Count => _n;
    public ReadOnlySpan<Vector3> Positions => _x;

    public HairSim(HairPlan plan, string preset = "Natural", float cohesion = 0.35f, float bangs = 0.50f, float dragMul = 1.0f, float curvature = 0.35f, bool autoSleep = true)
    {
        _n = plan.Bones.Length;
        _strandOf = new int[_n]; _prevIdx = new int[_n]; _depth = new int[_n];
        _len = new float[_n]; _rate = new float[_n]; _cosCone = new float[_n]; _sinCone = new float[_n];
        _x = new Vector3[_n]; _xp = new Vector3[_n]; _t0 = new Vector3[_n]; _t1 = new Vector3[_n]; _ts = new Vector3[_n];
        _disp = new Vector3[_n]; _bendLambda = new Vector3[_n]; _frame = new Quaternion[_n];
        Array.Fill(_frame, Quaternion.Identity);
        _nbrA = new int[_n]; _nbrB = new int[_n]; Array.Fill(_nbrA, -1); Array.Fill(_nbrB, -1);
        _feel = new HairFeel[plan.Strands.Length]; _gscale = new float[_n]; _windW = new float[_n]; _touch = new float[_n];
        _floor = new float[_n][];
        _plan = plan;
        var secStrand = new int[HairBuild.Sectors]; Array.Fill(secStrand, -1);
        for (int s = 0; s < plan.Strands.Length; s++)
        {
            var st = plan.Strands[s];
            if (!st.Detached && (uint)st.Sector < (uint)HairBuild.Sectors) secStrand[st.Sector] = s;
            for (int k = 0; k < st.Count; k++)
            {
                int i = st.First + k;
                if ((uint)i >= (uint)_n) continue;
                _strandOf[i] = s;
                _prevIdx[i] = k == 0 ? -1 : i - 1;
                _depth[i] = k;
                float u = st.Count > 1 ? k / (float)(st.Count - 1) : 0;
                _len[i] = k == 0 ? 0 : Vector3.Distance(plan.Bones[i].Bind, plan.Bones[i - 1].Bind);
                _windW[i] = MathF.Sqrt(u) * (plan.Class == HairClass.Beard ? 0.3f : 1f);
            }
        }
        // 0.6.15: pair each non-root particle on a main-cut sector strand with the closest-s particle on its left/right neighbor sectors
        // so bobs and long sheets move cohesively instead of splitting into independently flicking wedges (detached ponytails/braids stay free).
        int MatchNeighbor(int ns, float targetS)
        {
            if (ns < 0) return -1;
            var nst = plan.Strands[ns];
            int best = -1; float bestD = HairBuild.Segment * 1.5f;
            for (int k = 1; k < nst.Count; k++)
            {
                int j = nst.First + k;
                if ((uint)j >= (uint)_n) continue;
                float d = MathF.Abs(plan.Bones[j].S - targetS);
                if (d < bestD) { bestD = d; best = j; }
            }
            return best;
        }
        for (int s = 0; s < plan.Strands.Length; s++)
        {
            var st = plan.Strands[s];
            if (st.Detached || (uint)st.Sector >= (uint)HairBuild.Sectors) continue;
            int sl = secStrand[(st.Sector + HairBuild.Sectors - 1) % HairBuild.Sectors];
            int sr = secStrand[(st.Sector + 1) % HairBuild.Sectors];
            for (int k = 1; k < st.Count; k++)
            {
                int i = st.First + k;
                if ((uint)i >= (uint)_n) continue;
                float si = plan.Bones[i].S;
                _nbrA[i] = MatchNeighbor(sl, si);
                _nbrB[i] = MatchNeighbor(sr, si);
            }
        }
        ApplyFeel(preset, cohesion, bangs, dragMul, curvature, autoSleep);
        for (int i = 0; i < _n; i++)
        {
            var rc = i < plan.RestClear.Length ? plan.RestClear[i] : [];
            _floor[i] = new float[rc.Length];
            for (int c = 0; c < rc.Length; c++) _floor[i][c] = float.IsFinite(rc[c]) ? MathF.Min(rc[c], Margin) : float.NegativeInfinity;
        }
    }

    readonly HairPlan _plan;
    /// <summary>The preset and live tuning the feel was made for.</summary>
    public string Preset { get; private set; } = "";
    public float Cohesion { get; private set; }
    public float Bangs { get; private set; }
    public float DragMul { get; private set; } = 1f;
    /// <summary>Parallel-transported XPBD rest-curvature strength (0 = off, 1 = strong sculpted curve retention while swinging).</summary>
    public float Curvature { get; private set; } = 0.35f;
    /// <summary>Whether idle hair sleeps after SleepDelay seconds of quietness.</summary>
    public bool AutoSleep { get; private set; } = true;

    /// <summary>The strands' feel (rates, cones, gravity, bangs damping, drag, cohesion, curvature, auto-sleep) for a preset + live tuning. 0.6.13 / 0.6.15: called
    /// again when any setting changes, so new tuning reaches the hair already running. Particles keep their places and speeds: no pop.</summary>
    public void ApplyFeel(string preset, float cohesion = 0.35f, float bangs = 0.50f, float dragMul = 1.0f, float curvature = 0.35f, bool autoSleep = true)
    {
        Preset = preset;
        Cohesion = float.IsFinite(cohesion) ? Math.Clamp(cohesion, 0f, 1f) : 0.35f;
        Bangs = float.IsFinite(bangs) ? Math.Clamp(bangs, 0f, 1f) : 0.50f;
        DragMul = float.IsFinite(dragMul) ? Math.Clamp(dragMul, 0.5f, 2.0f) : 1.0f;
        Curvature = float.IsFinite(curvature) ? Math.Clamp(curvature, 0f, 1f) : 0.35f;
        AutoSleep = autoSleep;
        Awake = true; _quietSeconds = 0f;
        var plan = _plan;
        for (int s = 0; s < plan.Strands.Length; s++)
        {
            var st = plan.Strands[s];
            var f = HairFeel.Of(plan.Class, st.StyledUp, preset);
            // 0.6.15: front face-arc sectors (0 and Sectors-1 = +/-30 deg around +Z) get gentler bangs motion so they don't flip off the face
            bool isFront = !st.Detached && plan.Class != HairClass.Beard && (st.Sector == 0 || st.Sector == HairBuild.Sectors - 1);
            if (isFront && Bangs < 0.999f)
            {
                float stiff = 1f - Bangs;
                f = f with
                {
                    TipRate = MathF.Max(f.TipRate, f.TipRate + (60f - f.TipRate) * stiff * stiff),
                    ConeTip = f.ConeTip * (0.25f + 0.75f * Bangs),
                    ConeRoot = f.ConeRoot * (0.35f + 0.65f * Bangs),
                    Carry = MathF.Min(1f, f.Carry + (0.90f - f.Carry) * stiff * 0.5f),
                };
            }
            f = f with { Drag = f.Drag * DragMul };
            _feel[s] = f;
            for (int k = 0; k < st.Count; k++)
            {
                int i = st.First + k;
                if ((uint)i >= (uint)_n) continue;
                float u = st.Count > 1 ? k / (float)(st.Count - 1) : 0;
                float shape = MathF.Pow(u, 0.6f);
                _rate[i] = f.RootRate + (f.TipRate - f.RootRate) * shape;
                float cone = (f.ConeRoot + (f.ConeTip - f.ConeRoot) * u) * MathF.PI / 180f;
                _cosCone[i] = MathF.Cos(cone); _sinCone[i] = MathF.Sin(cone);
                _gscale[i] = f.Gravity;
            }
        }
    }

    /// <summary>Puts every particle on its target, at rest.</summary>
    public void Reset(ReadOnlySpan<Vector3> targets)
    {
        for (int i = 0; i < _n; i++) { var t = i < targets.Length ? targets[i] : Vector3.Zero; _x[i] = _xp[i] = _t0[i] = _t1[i] = t; }
        Array.Clear(_touch, 0, _n);
        Array.Clear(_bendLambda, 0, _n);
        Array.Fill(_frame, Quaternion.Identity);
        _ready = true; _capsKnown = false;
        Awake = true; _quietSeconds = 0f;
        Resets++;
    }

    /// <summary>One frame: targets (sim frame) and colliders now; dt in seconds (game time: 0 = paused). Returns the substeps run.</summary>
    public int Step(ReadOnlySpan<Vector3> targets, ReadOnlySpan<HairCap> caps, float dt) => Step(targets, caps, dt, Vector3.UnitY);

    /// <summary>One frame with the head's up direction (sim frame; the bind's +Y under the head's skin rotation).</summary>
    public int Step(ReadOnlySpan<Vector3> targets, ReadOnlySpan<HairCap> caps, float dt, Vector3 headUp) => Step(targets, caps, dt, headUp, Vector3.Zero);

    /// <summary>One frame with the wind's push (sim frame, model units / s^2; capped at WindCap).</summary>
    public int Step(ReadOnlySpan<Vector3> targets, ReadOnlySpan<HairCap> caps, float dt, Vector3 headUp, Vector3 wind)
    {
        float wl = wind.Length();
        _wind = !float.IsFinite(wl) ? Vector3.Zero : wl > WindCap ? wind * (WindCap / wl) : wind;
        if (wl > WindCap) WindCaps++;
        float hl = headUp.Length();
        _up = hl > 1e-4f && float.IsFinite(hl) ? headUp / hl : Vector3.UnitY;   // 0.6.13: was > 0.5, which a small head bone scale could trip
        if (targets.Length < _n) return 0;
        for (int i = 0; i < _n; i++) if (!Finite(targets[i])) { NonFinite++; return 0; }
        if (!_ready) { Reset(targets); return 0; }
        Steps++;
        // a teleport (a load, a fast travel): start again on the targets
        for (int i = 0; i < _n; i++)
            if (_prevIdx[i] < 0 && Vector3.DistanceSquared(targets[i], _t1[i]) > Teleport * Teleport) { Reset(targets); return 0; }
        bool moved = Vector3.DistanceSquared(_up, _prevUp) > 1e-6f || _wind.LengthSquared() > 1e-6f || _c0.Length != caps.Length || !_capsKnown;
        _prevUp = _up;
        for (int i = 0; i < _n; i++)
        {
            _t0[i] = _t1[i]; _t1[i] = targets[i];
            if (!moved && Vector3.DistanceSquared(_t0[i], _t1[i]) > 1e-8f) moved = true;
        }
        if (!moved)
        {
            for (int c = 0; c < caps.Length; c++)
                if (Vector3.DistanceSquared(caps[c].A, _c0[c].A) > 1e-8f || Vector3.DistanceSquared(caps[c].B, _c0[c].B) > 1e-8f || MathF.Abs(caps[c].R - _c0[c].R) > 1e-5f)
                { moved = true; break; }
        }
        if (!(dt > 0) || !float.IsFinite(dt)) { HoldRoots(); KeepCaps(caps); return 0; }   // 0.6.10b: the colliders are where the head is now, too
        if (AutoSleep && !Awake && !moved) { SleepFrames++; return 0; }
        Awake = true;
        if (moved) _quietSeconds = 0f;
        // Frame-exact steps (2026-12-06, the user's clip "not smooth at all"): every frame runs its own time in equal substeps of at most 1/Hz.
        // The fixed 120 Hz grid gave some frames no substep (the strands dragged stiffly by the lengths) and the next ones two or three: a
        // jump in shape at every frame rate, worse at 144 fps than at 60. More than MaxSub substeps' worth of time is dropped (counted).
        // The count is held steady (a running mean with a quarter-step margin): flipping 1 <-> 2 substeps on uneven frame times changed how
        // hard the limits held from frame to frame (584 units/s^2 at 130 fps with 16% jitter). A single long frame still gets enough substeps
        // to keep each under 1.6 / Hz.
        float run = MathF.Min(dt, 0.5f);
        _dtAvg = _subN == 0 ? run : _dtAvg + (run - _dtAvg) * 0.1f;
        float avgW = _dtAvg * Hz;
        if (_subN == 0) _subN = Math.Clamp((int)MathF.Ceiling(avgW - 1e-4f), 1, MaxSub);
        else if (avgW > _subN + 0.25f) _subN = Math.Min(_subN + 1, MaxSub);
        else if (_subN > 1 && avgW < _subN - 1.25f) _subN--;
        int sub = Math.Max(_subN, (int)MathF.Ceiling(run * Hz / 1.6f - 1e-4f));
        if (sub > MaxSub) { Dropped += sub - MaxSub; sub = MaxSub; run = MathF.Min(run, MaxSub * 1.6f * H); }
        _h = run / sub;
        // the colliders go through the frame with the roots: held at the frame's end while the roots were mid-way, the skull and the back
        // shoved the hair at every substep (16 pushes a substep at 60 fps on Haircut_Female17, offline 2026-12-06)
        if (_c0.Length != caps.Length) { _c0 = new HairCap[caps.Length]; _cs = new HairCap[caps.Length]; _capsKnown = false; }
        if (!_capsKnown) { caps.CopyTo(_c0); _capsKnown = true; }
        if (_cdA.Length != caps.Length) { _cdA = new Vector3[caps.Length]; _cdB = new Vector3[caps.Length]; }
        for (int c = 0; c < caps.Length; c++) { _cdA[c] = (caps[c].A - _c0[c].A) / sub; _cdB[c] = (caps[c].B - _c0[c].B) / sub; }   // each substep's collider move
        for (int j = 0; j < sub; j++)
        {
            float a = (j + 1) / (float)sub;
            for (int i = 0; i < _n; i++) _ts[i] = Vector3.Lerp(_t0[i], _t1[i], a);
            for (int c = 0; c < caps.Length; c++)
                _cs[c] = new HairCap { A = Vector3.Lerp(_c0[c].A, caps[c].A, a), B = Vector3.Lerp(_c0[c].B, caps[c].B, a), R = caps[c].R };
            Substep(_cs);
            Substeps++;
        }
        caps.CopyTo(_c0);
        for (int i = 0; i < _n; i++)
            if (!Finite(_x[i])) { NonFinite++; Reset(targets); break; }
        // Quiet-time auto-sleep: skip solving idle hair when head, colliders, wind, and particles are all at rest.
        if (AutoSleep && !moved && _up.Y > 0.999f)
        {
            float invH2 = 1f / (_h * _h);
            bool quiet = true;
            for (int i = 0; i < _n; i++)
            {
                if (_prevIdx[i] < 0) continue;
                if (Vector3.DistanceSquared(_x[i], _xp[i]) * invH2 > SleepSpeedSq || _touch[i] > 0f)
                { quiet = false; break; }
            }
            if (quiet)
            {
                _quietSeconds += run;
                if (_quietSeconds >= SleepDelay) Awake = false;
            }
            else _quietSeconds = 0f;
        }
        return sub;
    }

    /// <summary>0.6.10b: a frame with no time records the colliders where they are, or the next moving frame sweeps them from where they were
    /// (through the strands that rode along with the head) and the pushes kick the hair.</summary>
    void KeepCaps(ReadOnlySpan<HairCap> caps)
    {
        if (_c0.Length != caps.Length) { _c0 = new HairCap[caps.Length]; _cs = new HairCap[caps.Length]; }
        caps.CopyTo(_c0); _capsKnown = true;
    }

    /// <summary>A frame with no time to run (paused, or under one substep): the roots follow their targets and the strands keep their lengths,
    /// with no dynamics (the motion carried along, no velocity gained).</summary>
    void HoldRoots()
    {
        for (int i = 0; i < _n; i++) _ts[i] = _t1[i];
        // 0.6.10b (the user's 0.6.10 log: 39,906 of 46,503 hair steps frozen, the far LOD tier flipping with the camera): the whole strand rides
        // with its root, position AND previous position, so the frame moves the hair without giving it a speed. 0.6.10 moved the roots only
        // and let the lengths drag the rest without touching their previous positions: the drag came back as a velocity kick on the next
        // moving frame (offline: 30% frozen frames while running, 1.3 units of jump a frame instead of 0.017; cone caps 34 a substep).
        Vector3 d = default;
        for (int i = 0; i < _n; i++)
        {
            if (_prevIdx[i] < 0) d = _t1[i] - _x[i];
            _x[i] += d; _xp[i] += d;
        }
        Span<Vector3> before = _n <= 256 ? stackalloc Vector3[_n] : new Vector3[_n];
        _x.AsSpan(0, _n).CopyTo(before);
        Lengths();
        for (int i = 0; i < _n; i++) _xp[i] += _x[i] - before[i];   // what the lengths move keeps no speed either
    }

    void Substep(ReadOnlySpan<HairCap> caps)
    {
        float h = _h, hh = h * h, ratio = _hPrev > 0 ? h / _hPrev : 1f;   // time-corrected Verlet: the carried velocity scales with the step
        _hPrev = h;
        var g = new Vector3(0, -GravityModel * hh, 0);
        // roots: onto their targets; carry: a share of each strand root's motion goes into its strand
        for (int i = 0; i < _n; i++)
        {
            if (_prevIdx[i] >= 0) continue;
            var move = _ts[i] - _x[i];
            _x[i] = _ts[i]; _xp[i] += move;   // the root carries its whole motion
            var f = _feel[_strandOf[i]];
            for (int k = i + 1; k < _n && _prevIdx[k] >= 0 && _strandOf[k] == _strandOf[i]; k++) { _x[k] += move * f.Carry; _xp[k] += move * f.Carry; }
        }
        // Verlet, drag, gravity, shape
        for (int i = 0; i < _n; i++)
        {
            if (_prevIdx[i] < 0) continue;
            var f = _feel[_strandOf[i]];
            var v = (_x[i] - _xp[i]) * (ratio * MathF.Exp(-f.Drag * h));
            float sp = v.Length() / h;
            if (sp > MaxSpeed) { v *= MaxSpeed / sp; SpeedCaps++; }
            _xp[i] = _x[i];
            _x[i] += v + g * _gscale[i] + _wind * (WindShare * _windW[i] * hh);
            float alpha = 1f - MathF.Exp(-_rate[i] * h);
            // the pull to the target, plus the rest sag held off along the head's up (0.6.13: was a lift / alpha then * alpha, the same
            // maths with a 0 / 0 waiting at a zero rate)
            _x[i] += (_ts[i] - _x[i]) * alpha + _up * (GravityModel * hh * _gscale[i]);
        }
        // 0.6.15: light neighbor-sector cohesion (symmetric, frame-rate independent, zero at rest, runs before cones/colliders/lengths)
        if (Cohesion > 1e-4f)
        {
            for (int i = 0; i < _n; i++) _disp[i] = _x[i] - _ts[i];
            float ca = 1f - MathF.Exp(-Cohesion * 24f * h);
            for (int i = 0; i < _n; i++)
            {
                int a = _nbrA[i], b = _nbrB[i];
                if (a < 0 && b < 0) continue;
                var avg = a >= 0 && b >= 0 ? (_disp[a] + _disp[b]) * 0.5f : a >= 0 ? _disp[a] : _disp[b];
                _x[i] += (avg - _disp[i]) * ca;
            }
        }
        // cones and colliders first, the lengths LAST: the follow-the-leader pass is exact, so no strand ever ends a substep stretched
        for (int i = 0; i < _n; i++)
        {
            int p = _prevIdx[i];
            float t = MathF.Max(_touch[i] - h, 0);
            if (p >= 0) t = MathF.Max(t, _touch[p]);   // parents come first: a touched point frees the cones below it on its strand
            _touch[i] = t;
        }
        Array.Clear(_bendLambda, 0, _n);
        for (int it = 0; it < Iter; it++)
        {
            if (Curvature > 1e-4f) CurvaturePass(h);
            Cones(caps);
            Collide(caps);
            Lengths();
        }
    }

    /// <summary>Parallel-transported XPBD rest-curvature pass: transports each parent link's actual deflection
    /// into its child's rest edge so wavy/curly/ponytail strands preserve their sculpted curve even while swinging,
    /// while softening progressively toward the tips (1 + depth^2) and introducing zero drift at rest.</summary>
    void CurvaturePass(float h)
    {
        float invH2 = 1f / (h * h);
        float baseCompliance = 0.002f + (1f - Curvature) * 0.04f;
        for (int i = 0; i < _n; i++)
        {
            int p = _prevIdx[i];
            if (p < 0) { _frame[i] = Quaternion.Identity; continue; }
            var restEdge = _ts[i] - _ts[p];
            var curEdge = _x[i] - _x[p];
            var transported = Vector3.Transform(restEdge, _frame[p]);
            _frame[i] = Quaternion.Normalize(FromTo(transported, curEdge) * _frame[p]);

            // Only apply bend curvature on child links below the root link so the root stays free to swing.
            if (_prevIdx[p] < 0 || _touch[i] > 0f) continue;

            float alpha = baseCompliance * (1f + _depth[i] * _depth[i]) * invH2;
            const float wI = 1f, wP = 0.25f;
            var c = curEdge - transported;
            var dl = (-c - alpha * _bendLambda[i]) / (wI + wP + alpha);
            _bendLambda[i] += dl;
            _x[i] += wI * dl;
            _x[p] -= wP * dl;
        }
    }

    void Lengths()
    {
        // follow the leader: each child onto its length from its parent
        for (int i = 0; i < _n; i++)
        {
            int p = _prevIdx[i];
            if (p < 0) continue;
            var d = _x[i] - _x[p];
            float l = d.Length();
            var want = l > 1e-6f ? _x[p] + d * (_len[i] / l) : _x[p] + Vector3.Normalize(_ts[i] - _ts[p] + new Vector3(0, -1e-4f, 0)) * _len[i];
            _x[i] = want;
        }
    }

    // A pushed point takes on half the collider surface's speed into it, not all: all of it launched the tips off the back at every footfall
    // while running (offline, Haircut_Female17: 45 against 17 for 0.6.11); none (0.6.11) kept the hair driving into a torso that turned under
    // it while standing. Half: standing 13 (0.6.11: 559), running 20.
    const float SurfaceShare = 0.5f;
    const float TouchHold = 0.15f;                 // s a contact keeps the cones below it off, so contact that comes and goes cannot flip them on and off
    const float TouchFade = 0.10f;                 // s over which the cone eases back in as _touch decays to 0 (prevents single-frame snaps)
    const float ContactMargin = 0.10f;             // model units (10 mm): hysteresis band outside need so a strand resting on a capsule stays touched
    void Cones(ReadOnlySpan<HairCap> caps)
    {
        for (int i = 0; i < _n; i++)
        {
            int p = _prevIdx[i];
            if (p < 0 || _len[i] <= 1e-6f) continue;
            if (_touch[p] > _touch[i]) _touch[i] = _touch[p];   // 0.6.13: a push in this substep's first pass frees the cones below it in the next
            if (_touch[i] >= TouchFade) continue;
            var want = _ts[i] - _ts[p]; float wl = want.Length();
            var d = _x[i] - _x[p]; float dl = d.Length();
            if (wl <= 1e-6f || dl <= 1e-6f) continue;
            var w = want / wl; var u = d / dl;
            float c = Vector3.Dot(w, u);
            if (c >= _cosCone[i]) continue;
            // onto the cone's edge in the plane of w and u
            var side = u - w * c; float sl = side.Length();
            var sideN = sl > 1e-6f ? side / sl : AnyPerp(w);
            var onCone = w * _cosCone[i] + sideN * _sinCone[i];
            var to = _x[p] + onCone * dl;
            // 2026-12-31: never shove a particle back into a collider when the cone boundary itself lies inside a capsule
            if (InsideCollider(i, to, caps)) { _touch[i] = TouchHold; continue; }
            if (_touch[i] > 0f)
            {
                float ramp = 1f - _touch[i] / TouchFade;
                float alpha = ramp * (1f - MathF.Exp(-12f * _h));
                var next = Vector3.Lerp(_x[i], to, alpha);
                _xp[i] += next - _x[i];   // ease back into the cone without injecting a Verlet launch kick
                _x[i] = next;
                // Keep easing gently until within 1 mm of the cone boundary so _touch never drops off a cliff into a single-frame snap
                if (Vector3.DistanceSquared(_x[i], to) > 1e-4f) _touch[i] = MathF.Max(_touch[i], _h * 1.5f);
                ConeCaps++;
                continue;
            }
            Inelastic(i, _x[p] - _xp[p], to, sideN);   // the limit takes the position and the velocity past it (outward from the cone); the rest of the motion stays
            ConeCaps++;
        }
    }

    bool InsideCollider(int i, Vector3 p, ReadOnlySpan<HairCap> caps)
    {
        var fl = _floor[i];
        for (int c = 0; c < caps.Length && c < fl.Length; c++)
        {
            float floor = fl[c];
            if (!float.IsFinite(floor)) continue;
            var cap = caps[c];
            var ab = cap.B - cap.A; float l2 = ab.LengthSquared();
            float t = l2 > 1e-12f ? Math.Clamp(Vector3.Dot(p - cap.A, ab) / l2, 0, 1) : 0;
            var q = cap.A + ab * t;
            float need = cap.R + floor;
            if (Vector3.DistanceSquared(p, q) < need * need) return true;
        }
        return false;
    }

    void Collide(ReadOnlySpan<HairCap> caps)
    {
        for (int i = 0; i < _n; i++)
        {
            if (_prevIdx[i] < 0) continue;
            var fl = _floor[i];
            for (int c = 0; c < caps.Length && c < fl.Length; c++)
            {
                float floor = fl[c];
                if (!float.IsFinite(floor)) continue;
                var cap = caps[c];
                var ab = cap.B - cap.A; float l2 = ab.LengthSquared();
                float t = l2 > 1e-12f ? Math.Clamp(Vector3.Dot(_x[i] - cap.A, ab) / l2, 0, 1) : 0;
                var q = cap.A + ab * t;
                var n = _x[i] - q; float dist = n.Length();
                float need = cap.R + floor;
                if (dist >= need)
                {
                    // 2026-12-31: contact hysteresis — a strand settled right on the capsule surface keeps _touch armed
                    // instead of timing out after 0.15 s and getting slammed back into the capsule by Cones().
                    if (_touch[i] > 0f && dist < need + ContactMargin) _touch[i] = TouchHold;
                    continue;
                }
                if (dist < 1e-6f) continue;   // on the bone line itself: no direction to push (and inside a rest floor far below)
                var to = q + n * (need / dist);
                var vs = _cdA[c] + (_cdB[c] - _cdA[c]) * t;
                Inelastic(i, vs * SurfaceShare, to, -n / dist); _touch[i] = TouchHold;   // contact takes the position and the velocity into the body; sliding along it stays
                Pushes++;
            }
        }
    }

    /// <summary>Moves particle i onto a limit and removes only the velocity that drove it past: the part along `into` (a unit
    /// direction pointing past the limit). Moving the previous position with the particle kept ALL the velocity, so a tip leaning on
    /// a shoulder kept driving in and slid sideways after every push (the 0.6.11 standing shake); leaving it all in the
    /// velocity bounced the tip back out. The velocity is taken against what the limit rides on (the cone: the parent point; a collider:
    /// its surface), so the motion a tip shares with a running body stays: taken in the world it stripped that too, and the tips
    /// dropped behind and snapped back.</summary>
    void Inelastic(int i, Vector3 vRef, Vector3 to, Vector3 into)
    {
        var v = _x[i] - _xp[i];
        float vin = Vector3.Dot(v - vRef, into);
        if (vin > 0) v -= into * vin;
        _x[i] = to;
        _xp[i] = to - v;
    }

    static Vector3 AnyPerp(Vector3 w) => MathF.Abs(w.Y) < 0.9f ? Vector3.Normalize(Vector3.Cross(w, Vector3.UnitY)) : Vector3.Normalize(Vector3.Cross(w, Vector3.UnitX));
    static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    /// <summary>The shortest rotation taking direction a onto b (identity when either is too short).</summary>
    public static Quaternion FromTo(Vector3 a, Vector3 b)
    {
        float la = a.Length(), lb = b.Length();
        if (la < 1e-6f || lb < 1e-6f || !float.IsFinite(la + lb)) return Quaternion.Identity;
        a /= la; b /= lb;
        float d = Vector3.Dot(a, b);
        if (d > 0.999999f) return Quaternion.Identity;
        if (d < -0.999999f) return Quaternion.CreateFromAxisAngle(AnyPerp(a), MathF.PI);
        var axis = Vector3.Cross(a, b);
        return Quaternion.Normalize(new Quaternion(axis, 1 + d));
    }

    /// <summary>A strand bone's skin matrix (row vectors, model space): the anchor's skin, then a turn by `turn` about the target point, then
    /// the move from the target to the particle. At rest (particle on target, no turn) it is exactly the anchor's skin.</summary>
    public static Matrix4x4 Skin(in Matrix4x4 anchor, Vector3 target, Quaternion turn, Vector3 pos) =>
        anchor * Matrix4x4.CreateTranslation(-target) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(pos);
}
