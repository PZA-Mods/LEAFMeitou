// LEAF for Meitou: ropes and chains between characters (2026-12-04). Author: PZA. Licence: GPLv3 or later.
// The pure core: one rope between two moving anchors, no game types. Maths and checks: docs/ropes.md.
//   Particles x_0..x_n, x_0 = A and x_n = B pinned (inverse mass 0), n links of rest length l = Leff / n.
//   Verlet at a fixed 120 Hz sub-step h, anchors interpolated across the sub-steps; gravity g down; drag k (1/s).
//   Constraints: |x_{i+1} - x_i| = l (XPBD with zero compliance = PBD), Gauss-Seidel sweeps forward then backward.
//   Ground: y >= ground(t_i) + r, ground linear between the anchors' foot heights; friction on contact.
//   Taut limit: with d = |B - A|, the rope can never be longer than Leff, so d >= Leff - eps lays it straight on AB.
//   Never stretches: Leff >= d always (a rope pulled past its length pays out: Leff = d), and reels back to its base length L at
//   ReelRate once the ends close. Past MaxLength the rope parts (hidden, reset). Speeds are capped, bad input hides it.
using System.Numerics;

namespace PZA.LEAF.Meitou.Ropes;

public enum RopeKind { Rope = 0, Chain = 1 }

/// <summary>A rope's tuning. Units: world (Meitou: 10 per metre, gravity 98.1).</summary>
public sealed class RopeParams
{
    public float Length = 15f;          // base length L (1.5 m)
    public int Links = 12;              // n, 2..MaxLinks
    public float Gravity = 98.1f;
    public float Drag = 1.2f;           // 1/s, velocity loss
    public float Radius = 0.12f;        // half thickness: ground clearance
    public int Iterations = 10;         // sweeps (forward + backward each) per sub-step
    public float MaxLength = 60f;       // anchors farther apart: parted (hidden)
    public float ReelRate = 15f;        // units/s the paid-out length returns toward L
    public float GroundFriction = 0.7f; // share of the sideways motion a ground contact keeps off per sub-step
    public float MaxSpeed = 400f;       // units/s cap on any particle (40 m/s)
    public float SnapDistance = 30f;    // an anchor moving farther than this in one step re-places the rope (teleport, load)

    public const int MaxLinks = 32, MinLinks = 2;
    public const float MinLink = 0.25f;
    public const float SubStep = 1f / 120f, MaxDt = 0.1f, StretchTolerance = 0.02f;

    public RopeParams Clone() => (RopeParams)MemberwiseClone();

    /// <summary>Every field inside its legal range (NaN and junk replaced by the defaults); the core never trusts its caller.</summary>
    public RopeParams Sane()
    {
        var d = new RopeParams();
        static float F(float v, float lo, float hi, float def) => float.IsFinite(v) ? Math.Clamp(v, lo, hi) : def;
        var s = Clone();
        s.Length = F(Length, 0.5f, 400f, d.Length);
        // links no shorter than MinLink: at 120 Hz gravity moves a particle g h^2 = 0.0068 units a sub-step, which a 7 mm link cannot hold
        s.Links = Math.Clamp(Math.Min(Links, (int)(s.Length / MinLink)), MinLinks, MaxLinks);
        s.Gravity = F(Gravity, 0f, 500f, d.Gravity);
        s.Drag = F(Drag, 0f, 30f, d.Drag);
        s.Radius = F(Radius, 0f, 5f, d.Radius);
        s.Iterations = Math.Clamp(Iterations, 1, 64);
        s.MaxLength = Math.Max(F(MaxLength, 1f, 4000f, d.MaxLength), s.Length);
        s.ReelRate = F(ReelRate, 0f, 1000f, d.ReelRate);
        s.GroundFriction = F(GroundFriction, 0f, 1f, d.GroundFriction);
        s.MaxSpeed = F(MaxSpeed, 1f, 10000f, d.MaxSpeed);
        s.SnapDistance = F(SnapDistance, 0.1f, 10000f, d.SnapDistance);
        return s;
    }
}

public enum RopeShow { Hidden = 0, Slack = 1, Taut = 2 }

/// <summary>A body part the rope drapes over: the segment A-B swept by radius R (world units). Front: where to push a point caught on the axis.</summary>
public readonly record struct RopeCapsule(Vector3 A, Vector3 B, float R, Vector3 Front)
{
    public bool Valid => float.IsFinite(A.X + A.Y + A.Z + B.X + B.Y + B.Z + R + Front.X + Front.Y + Front.Z) && R > 0 && R < 50
        && A.LengthSquared() < 1e14f && B.LengthSquared() < 1e14f && Vector3.DistanceSquared(A, B) < 1e6f && Front.LengthSquared() < 1e12f;
}

/// <summary>One rope's state. Not thread-safe: one owner steps it.</summary>
public sealed class Rope
{
    RopeParams _p;
    Vector3[] _x, _prev;
    Vector3 _a, _b;
    bool _placed;
    float _lastH = RopeParams.SubStep, _banked;

    /// <summary>The effective length (base length, or longer while paid out).</summary>
    public float LengthNow { get; private set; }
    public RopeShow Show { get; private set; }
    public int Count => _p.Links + 1;
    public ReadOnlySpan<Vector3> Points => _x.AsSpan(0, Count);

    // counters (rule lines): every rule that fires counts
    public const int MaxCapsules = 8;
    readonly List<RopeCapsule> _caps = new();
    public long BodyPushes;
    public long Steps, SubSteps, Snaps, Parted, BadInput, TautSteps, PayOuts, GroundHits, SpeedCaps, StretchFixes, Straightened, Impulses;
    /// <summary>Worst polyline stretch seen since the last read ((S - Leff) / Leff); the falsifier for "never stretches".</summary>
    public float WorstStretch;

    public Rope(RopeParams p)
    {
        _p = p.Sane();
        _x = new Vector3[RopeParams.MaxLinks + 1];
        _prev = new Vector3[RopeParams.MaxLinks + 1];
        LengthNow = _p.Length;
    }

    public RopeParams Params => _p;

    /// <summary>New tuning (the base length or link count changed): re-placed at the next step.</summary>
    public void Retune(RopeParams p) { _p = p.Sane(); _placed = false; LengthNow = _p.Length; }

    public void Reset() { _placed = false; LengthNow = _p.Length; }

    static bool Fin(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && v.LengthSquared() < 1e14f;

    /// <summary>
    /// One step: anchors <paramref name="a"/>, <paramref name="b"/> now, the ground's height under each (NaN: no ground), game seconds
    /// <paramref name="dt"/> (0: paused, drawn as is). Returns what to draw.
    /// </summary>
    public RopeShow Step(Vector3 a, Vector3 b, float groundA, float groundB, float dt) => Step(a, b, groundA, groundB, dt, default);

    /// <summary>The same with body capsules the rope drapes over (at most <see cref="MaxCapsules"/>; invalid ones skipped).</summary>
    public RopeShow Step(Vector3 a, Vector3 b, float groundA, float groundB, float dt, ReadOnlySpan<RopeCapsule> capsules)
    {
        _caps.Clear();
        foreach (var c in capsules) if (c.Valid && _caps.Count < MaxCapsules) _caps.Add(c);
        Steps++;
        if (!Fin(a) || !Fin(b) || float.IsNaN(dt) || dt < 0) { BadInput++; _placed = false; LengthNow = _p.Length; return Show = RopeShow.Hidden; }
        if (!float.IsFinite(groundA)) groundA = float.NegativeInfinity;
        if (!float.IsFinite(groundB)) groundB = float.NegativeInfinity;
        // a sliver of a frame is banked for the next one: a tiny sub-step would turn the solver's leftovers into a speed
        if (dt > 0 && dt + _banked < RopeParams.SubStep / 8) { _banked += dt; dt = 0; }
        else if (dt > 0) { dt += _banked; _banked = 0; }
        dt = Math.Min(dt, RopeParams.MaxDt);
        int n = _p.Links;
        float d = Vector3.Distance(a, b);
        if (d > _p.MaxLength) { if (_placed) Parted++; _placed = false; LengthNow = _p.Length; return Show = RopeShow.Hidden; }

        if (_placed && (Vector3.Distance(a, _a) > _p.SnapDistance || Vector3.Distance(b, _b) > _p.SnapDistance)) _placed = false;

        // the length: pay out at once when pulled past it, reel back slowly toward the base length
        float target = Math.Max(_p.Length, d);
        if (d > LengthNow) { LengthNow = d; PayOuts++; }
        else if (LengthNow > target) LengthNow = Math.Max(target, LengthNow - _p.ReelRate * dt);

        if (!_placed)
        {
            Place(a, b, groundA, groundB);
            _placed = true; Snaps++;
        }
        else if (dt > 0)
        {
            int subs = Math.Max(1, (int)MathF.Ceiling(dt / RopeParams.SubStep - 1e-4f));
            float h = dt / subs;
            float l = LengthNow / n;
            float keep = MathF.Max(0f, 1f - _p.Drag * h);
            Vector3 gStep = new(0, -_p.Gravity * h * h, 0);
            float vmax = _p.MaxSpeed * h;
            for (int s = 1; s <= subs; s++)
            {
                float carry = Math.Clamp(h / _lastH, 0.5f, 2f);   // time-corrected Verlet: the last sub-step's displacement rescaled to this one's length
                _lastH = h;
                float u = (float)s / subs;
                Vector3 aS = Vector3.Lerp(_a, a, u), bS = Vector3.Lerp(_b, b, u);
                // integrate the free particles
                for (int i = 1; i < n; i++)
                {
                    Vector3 v = (_x[i] - _prev[i]) * (keep * carry);
                    float vl = v.Length();
                    if (vl > vmax) { v *= vmax / vl; SpeedCaps++; }
                    _prev[i] = _x[i];
                    _x[i] += v + gStep;
                }
                _prev[0] = _x[0]; _prev[n] = _x[n];
                _x[0] = aS; _x[n] = bS;
                Solve(l, n, _p.Iterations, groundA, groundB);
                SubSteps++;
            }
        }
        else if (Vector3.DistanceSquared(a, _a) + Vector3.DistanceSquared(b, _b) > 1e-8f)
        {
            // paused, but an anchor moved (photo mode, a teleport within reach): follow without time passing
            _x[0] = a; _x[n] = b; Solve(LengthNow / n, n, _p.Iterations, groundA, groundB);
            for (int i = 0; i <= n; i++) _prev[i] = _x[i];
        }

        _a = a; _b = b;

        // the taut limit: a rope as long as the gap is straight
        if (d >= LengthNow * (1f - 1e-4f))
        {
            for (int i = 0; i <= n; i++) { _x[i] = Vector3.Lerp(a, b, (float)i / n); _prev[i] = _x[i]; }
            TautSteps++;
            return Show = RopeShow.Taut;
        }

        // the guard: never longer than allowed (extra sweeps, then re-placed as a last resort)
        float stretch = Stretch(n);
        if (stretch > RopeParams.StretchTolerance)
        {
            StretchFixes++;
            // the extra sweeps are a shape fix, not a push: what they move keeps its velocity
            Span<Vector3> before = stackalloc Vector3[n + 1];
            _x.AsSpan(0, n + 1).CopyTo(before);
            Solve(LengthNow / n, n, 64, groundA, groundB);
            for (int i = 1; i < n; i++) _prev[i] += _x[i] - before[i];
            stretch = Stretch(n);
            if (stretch > RopeParams.StretchTolerance) { Straighten(a, b, n); stretch = Stretch(n); Straightened++; }
        }
        if (stretch > WorstStretch) WorstStretch = stretch;
        return Show = RopeShow.Slack;
    }

    /// <summary>
    /// The exact guard: x_i(alpha) = line_i + alpha (x_i - line_i), line_i on AB. At alpha 0 the polyline is the straight gap (d &lt;= Leff), its
    /// length is continuous in alpha, so bisection finds the largest alpha with length &lt;= Leff (1 + tolerance / 2). The motion is kept.
    /// </summary>
    void Straighten(Vector3 a, Vector3 b, int n)
    {
        float limit = LengthNow * (1f + RopeParams.StretchTolerance * 0.5f);
        float Len(float al)
        {
            float s = 0; Vector3 prev = a;
            for (int i = 1; i <= n; i++)
            {
                Vector3 line = Vector3.Lerp(a, b, (float)i / n), q = line + al * (_x[i] - line);
                s += Vector3.Distance(prev, q); prev = q;
            }
            return s;
        }
        float lo = 0f, hi = 1f;
        for (int k = 0; k < 24; k++) { float mid = 0.5f * (lo + hi); if (Len(mid) <= limit) lo = mid; else hi = mid; }
        for (int i = 1; i < n; i++)
        {
            Vector3 line = Vector3.Lerp(a, b, (float)i / n), q = line + lo * (_x[i] - line);
            _prev[i] += q - _x[i];   // keep the velocity
            _x[i] = q;
        }
        _x[0] = a; _x[n] = b;
    }

    float Stretch(int n)
    {
        float s = 0;
        for (int i = 0; i < n; i++) s += Vector3.Distance(_x[i], _x[i + 1]);
        return LengthNow > 0 ? (s - LengthNow) / LengthNow : 0;
    }

    /// <summary>Gauss-Seidel PBD sweeps (forward, then backward) over the links, then the ground. Ends pinned.</summary>
    void Solve(float l, int n, int iterations, float groundA, float groundB)
    {
        iterations = Math.Max(iterations, (n + 2) / 3);   // a long chain needs more sweeps for the same stiffness
        for (int it = 0; it < iterations; it++)
        {
            for (int i = 0; i < n; i++) Link(i, l, n);
            for (int i = n - 1; i >= 0; i--) Link(i, l, n);
            Tethers(l, n);
            Bodies(n);
            Ground(n, groundA, groundB);
        }
    }

    /// <summary>Pushes the free joints out of the body capsules (radially; a joint on the axis goes to the capsule's front).</summary>
    void Bodies(int n)
    {
        foreach (var c in _caps)
        {
            Vector3 ab = c.B - c.A;
            float len2 = ab.LengthSquared();
            for (int i = 1; i < n; i++)
            {
                float t = len2 > 1e-8f ? Math.Clamp(Vector3.Dot(_x[i] - c.A, ab) / len2, 0f, 1f) : 0f;
                Vector3 axis = c.A + t * ab, d = _x[i] - axis;
                float dl = d.Length();
                if (dl >= c.R) continue;
                // the front across the capsule (its part along the axis taken off)
                Vector3 f = c.Front - (len2 > 1e-8f ? Vector3.Dot(c.Front, ab) / len2 * ab : Vector3.Zero);
                bool hasFront = f.LengthSquared() > 1e-8f;
                if (hasFront) f = Vector3.Normalize(f);
                Vector3 dir;
                if (dl > 0.2f * c.R) dir = d / dl;
                else dir = hasFront ? f : dl > 1e-7f ? d / dl : Vector3.UnitX;   // on the axis: out through the front
                // a rope drapes over the FRONT of a body (headless 2026-12-04: left free, a wrist chain went round the back and hid):
                // a push that would leave behind is mirrored to the front
                if (hasFront && Vector3.Dot(dir, f) < 0) dir = Vector3.Normalize(dir - 2 * Vector3.Dot(dir, f) * f + 1e-4f * f);
                _x[i] = axis + dir * c.R;
                BodyPushes++;
            }
        }
    }

    /// <summary>
    /// Long-range tethers: joint i can be no farther than i l from A and (n - i) l from B (the rope between them, straight). Unilateral, so a
    /// slack rope is untouched; they remove the slow stretch of a long Gauss-Seidel chain in one pass (doc 2.4).
    /// </summary>
    void Tethers(float l, int n)
    {
        Vector3 a = _x[0], b = _x[n];
        for (int i = 1; i < n; i++)
        {
            float ra = i * l, rb = (n - i) * l;
            Vector3 e = _x[i] - a; float da = e.Length();
            if (da > ra && da > 1e-7f) _x[i] = a + e * (ra / da);
            e = _x[i] - b; float db = e.Length();
            if (db > rb && db > 1e-7f) _x[i] = b + e * (rb / db);
        }
    }

    void Link(int i, float l, int n)
    {
        float wi = i == 0 ? 0f : 1f, wj = i + 1 == n ? 0f : 1f;
        float w = wi + wj;
        if (w <= 0) return;
        Vector3 e = _x[i + 1] - _x[i];
        float len = e.Length();
        if (len < 1e-7f) return;
        Vector3 corr = e * ((len - l) / (len * w));
        _x[i] += wi * corr;
        _x[i + 1] -= wj * corr;
    }

    void Ground(int n, float groundA, float groundB)
    {
        if (float.IsNegativeInfinity(groundA) && float.IsNegativeInfinity(groundB)) return;
        float ga = float.IsNegativeInfinity(groundA) ? groundB : groundA, gb = float.IsNegativeInfinity(groundB) ? groundA : groundB;
        for (int i = 1; i < n; i++)
        {
            float floor = ga + (gb - ga) * i / n + _p.Radius;
            if (_x[i].Y >= floor) continue;
            _x[i].Y = floor;
            // friction: the sideways motion of this sub-step shrinks
            Vector3 slide = _x[i] - _prev[i];
            _prev[i] += new Vector3(slide.X, 0, slide.Z) * _p.GroundFriction;
            GroundHits++;
        }
    }

    /// <summary>The rest shape to start from: a parabola with the sag of a rope of length Leff over the gap (or straight), above the ground.</summary>
    void Place(Vector3 a, Vector3 b, float groundA, float groundB)
    {
        int n = _p.Links;
        float d = Vector3.Distance(a, b);
        float sag = RopeMaths.ParabolaSag(d, LengthNow);
        for (int i = 0; i <= n; i++)
        {
            float t = (float)i / n;
            _x[i] = Vector3.Lerp(a, b, t) - new Vector3(0, 4 * sag * t * (1 - t), 0);
            _prev[i] = _x[i];
        }
        Solve(LengthNow / n, n, 64, float.IsFinite(groundA) ? groundA : float.NegativeInfinity, float.IsFinite(groundB) ? groundB : float.NegativeInfinity);
        for (int i = 0; i <= n; i++) _prev[i] = _x[i];
    }

    /// <summary>A kick (world units/s) to the free particles, strongest mid-rope (sin shape): a lockpick try, a jerk.</summary>
    public void Kick(Vector3 dv)
    {
        if (!_placed || !Fin(dv)) return;
        int n = _p.Links;
        float cap = _p.MaxSpeed;
        if (dv.Length() > cap) dv = Vector3.Normalize(dv) * cap;
        for (int i = 1; i < n; i++)
            _prev[i] -= dv * (MathF.Sin(MathF.PI * i / n) * _lastH);
        Impulses++;
    }

    /// <summary>The largest particle speed now (units/s, from the last sub-step).</summary>
    public float MaxSpeedNow()
    {
        float m = 0; int n = _p.Links;
        for (int i = 1; i < n; i++) m = MathF.Max(m, Vector3.Distance(_x[i], _prev[i]) / _lastH);
        return m;
    }
}

/// <summary>Closed forms and reference solutions the checks compare the solver with (doc section 2).</summary>
public static class RopeMaths
{
    /// <summary>
    /// Sag of a parabola of arc length <paramref name="length"/> over a level span <paramref name="span"/> (the small-sag closed form
    /// L ~ d + 8 s^2 / (3 d), so s = sqrt(3 d (L - d) / 8)), capped at L / 2 (a rope hanging double). 0 when taut.
    /// </summary>
    public static float ParabolaSag(float span, float length)
    {
        if (!(length > span) || !float.IsFinite(span) || !float.IsFinite(length)) return 0;
        if (span < 1e-4f) return length / 2;
        return MathF.Min(MathF.Sqrt(3f * span * (length - span) / 8f), length / 2);
    }

    /// <summary>
    /// The static shape of a discrete chain: n equal links of length l, equal weights at the n - 1 free joints, from (0,0) to (dx,dy) in a
    /// vertical plane. Link k leaves at angle atan((k w - V) / H): its direction is (H, k w - V) / |(H, k w - V)| (w = 1, the joint weight;
    /// H the horizontal tension, V the downward pull of the first link at the left end). Solved by Newton on (H, V) with a bisection fallback. Returns the
    /// joint positions (n + 1), or null if no solution (span longer than the chain).
    /// </summary>
    public static Vector2[]? DiscreteCatenary(int n, double l, double dx, double dy)
    {
        if (n < 2 || !(l > 0) || dx < 0 || Math.Sqrt(dx * dx + dy * dy) >= n * l * (1 - 1e-9)) return null;
        // end point as a function of (H, V)
        (double X, double Y) End(double H, double V)
        {
            double x = 0, y = 0;
            for (int k = 0; k < n; k++)
            {
                double vy = k - V, r = Math.Sqrt(H * H + vy * vy);
                x += l * H / r; y += l * vy / r;
            }
            return (x, y);
        }
        // symmetric start guess: V = (n - 1) / 2 (half the weight), H from the span
        double h = Math.Max(1e-3, 1.0), v = (n - 1) / 2.0;
        for (int iter = 0; iter < 200; iter++)
        {
            var (x, y) = End(h, v);
            double fx = x - dx, fy = y - dy;
            if (Math.Abs(fx) < 1e-11 && Math.Abs(fy) < 1e-11) break;
            double eps = 1e-7 * Math.Max(1, Math.Abs(h));
            var (xh, yh) = End(h + eps, v); var (xv, yv) = End(h, v + eps);
            double a11 = (xh - x) / eps, a12 = (xv - x) / eps, a21 = (yh - y) / eps, a22 = (yv - y) / eps;
            double det = a11 * a22 - a12 * a21;
            if (Math.Abs(det) < 1e-30) break;
            double dh = (fx * a22 - fy * a12) / det, dv = (a11 * fy - a21 * fx) / det;
            // damped: H stays positive
            double step = 1;
            while (h - step * dh <= 0) step *= 0.5;
            h -= step * dh; v -= step * dv;
        }
        var pts = new Vector2[n + 1];
        double px = 0, py = 0;
        pts[0] = Vector2.Zero;
        for (int k = 0; k < n; k++)
        {
            double vy = k - v, r = Math.Sqrt(h * h + vy * vy);
            px += l * h / r; py += l * vy / r;
            pts[k + 1] = new Vector2((float)px, (float)py);
        }
        return Math.Abs(px - dx) < 1e-5 * n * l && Math.Abs(py - dy) < 1e-5 * n * l ? pts : null;
    }
}
