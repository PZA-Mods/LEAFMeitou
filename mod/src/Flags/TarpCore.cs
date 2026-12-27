// LEAF for Meitou: a hung cloth on something that moves (2026-12-24, for Stobe's blast tarp; user: "LEAF?" / "Yes, build it"). Author: PZA. GPLv3 or later.
// The pure core, no game types. Beside FlagCore (a rectangle on a fixed pole) this one hangs from pins the caller moves every frame, bumps into the
// caller's capsules and can be thrown by a blast. Notes: docs/tarp.md.
//   Grid (Cols+1) x (Rows+1); row 0 is pinned. World units (10 a metre), kept relative to an origin near the cloth (a far world keeps its precision).
//   PBD at a fixed 120 Hz sub-step, as the flags: damping, gravity, wind along the cloth's normal (stable at any wind), then links, capsules, tether.
//   Pins and capsules move evenly from the last frame's place to this one's over the sub-steps, so a fast arm sweeps the cloth instead of jumping past it.
//   A capsule pushes a point out to its skin and drags it along (friction), so the cloth rides a shoulder instead of sliding off it.
//   Last in every sub-step: a point of row r is never farther from its own pin than r cell lengths (a little slack), so nothing tears it away.
//   Speeds are capped; a jump of the pins (a load, a teleport) hangs it afresh; bad input draws nothing and resets.
using System.Numerics;

namespace PZA.LEAF.Meitou.Flags;

/// <summary>A round bar the cloth cannot enter: from A to B, thick R (world).</summary>
public readonly record struct TarpCap(Vector3 A, Vector3 B, float R);

public sealed class TarpCloth
{
    public const float SubStep = 1f / 120f, MaxDt = 0.1f, Gravity = 98.1f, MaxWind = 1200f, Damp = 0.55f, Air = 0.10f, Slack = 1.03f, Rub = 0.45f, Over = 0.08f, Shaken = 5f;
    public const int MaxCols = 16, MaxRows = 16, MaxCaps = 12;
    const int Sweeps = 7, Settle = 240;

    public readonly int Cols, Rows;
    public readonly float Width, Length, Weight;
    readonly int _nc, _n;
    readonly float _dy, _maxSpeed;
    readonly Vector3[] _x, _p, _v, _nrm, _pinA, _pinB;
    readonly TarpCap[] _capA = new TarpCap[MaxCaps], _capB = new TarpCap[MaxCaps];
    readonly float[] _across;
    int _caps;
    float _acc, _phase;
    bool _placed;
    Vector3 _origin, _out;
    float _loose;   // seconds since a blast in which it slides freely
    (Vector3 At, float Reach, float Speed)? _push;

    /// <summary>A heavy cloth also hangs harder than true gravity (up to 4.9 x at weight 40): true to scale, a 30 m canvas floats for seconds after every bump.</summary>
    float Pull => Gravity * (1f + 0.1f * MathF.Max(0f, Weight - 1f));

    public long Steps, Resets, Hits, Tethered, Pushes, Held;

    /// <summary>Width along the pins, length from them to the hem (world units); weight 1 = the flags' cotton, heavier hangs more and answers less.</summary>
    public TarpCloth(int cols, int rows, float width, float length, float weight = 1f, float phase = 0f)
    {
        static float F(float v, float lo, float hi, float def) => float.IsFinite(v) ? Math.Clamp(v, lo, hi) : def;
        Cols = Math.Clamp(cols, 1, MaxCols); Rows = Math.Clamp(rows, 1, MaxRows);
        Width = F(width, 2f, 1000f, 100f); Length = F(length, 2f, 1000f, 100f); Weight = F(weight, 0.25f, 40f, 1f);
        _nc = Cols + 1; _n = _nc * (Rows + 1); _dy = Length / Rows;
        _maxSpeed = MathF.Max(400f, 6f * Length);
        _x = new Vector3[_n]; _p = new Vector3[_n]; _v = new Vector3[_n]; _nrm = new Vector3[_n]; _pinA = new Vector3[_nc]; _pinB = new Vector3[_nc]; _across = new float[Cols];
        _phase = float.IsFinite(phase) ? phase % MathF.Tau : 0f;
    }

    /// <summary>Row 0 = the pinned edge; relative to <see cref="Origin"/>.</summary>
    public ReadOnlySpan<Vector3> Points => _x;
    public Vector3 Origin => _origin;
    public int Index(int row, int col) => row * _nc + col;
    static bool Fin(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    /// <summary>A shock wave from <paramref name="at"/> (world): at the next step every loose point within <paramref name="reach"/> is thrown away from it,
    /// at up to <paramref name="speed"/> units a second beside it and nothing at the edge.</summary>
    public void Push(Vector3 at, float reach, float speed)
    {
        if (!Fin(at) || !(reach > 0f) || !float.IsFinite(reach) || !(speed > 0f) || !float.IsFinite(speed)) return;
        if (_push is { } old && old.Speed > speed) return;   // two at once: the harder one
        _push = (at, reach, MathF.Min(speed, _maxSpeed));
    }

    /// <summary>Advances by <paramref name="dt"/> game seconds. <paramref name="pins"/>: Cols + 1 world places of the pinned edge;
    /// <paramref name="fall"/>: the way it is laid out when hung afresh; <paramref name="wind"/>: the air's velocity, units / s.
    /// False = bad input: draw nothing.</summary>
    public bool Step(ReadOnlySpan<Vector3> pins, ReadOnlySpan<TarpCap> caps, Vector3 fall, Vector3 wind, float dt)
    {
        bool ok = pins.Length == _nc && caps.Length <= MaxCaps && Fin(fall) && fall.LengthSquared() > 1e-6f && Fin(wind) && float.IsFinite(dt) && dt >= 0f;
        if (ok) foreach (var p in pins) ok &= Fin(p) && p.LengthSquared() < 1e12f;
        if (ok) foreach (var c in caps) ok &= Fin(c.A) && Fin(c.B) && c.A.LengthSquared() < 1e12f && c.B.LengthSquared() < 1e12f && float.IsFinite(c.R) && c.R >= 0f;
        if (ok) for (int c = 1; c < _nc; c++) ok &= Vector3.Distance(pins[c], pins[c - 1]) < 4f * Width;
        if (!ok) { _placed = false; _push = null; return false; }
        float ws = wind.Length();
        if (ws > MaxWind) { wind *= MaxWind / ws; ws = MaxWind; }

        bool fresh = !_placed || caps.Length != _caps && _caps == 0;
        if (_placed)
            for (int c = 0; c < _nc; c++) fresh |= Vector3.DistanceSquared(pins[c] - _origin, _pinB[c]) > Length * Length;   // farther than its own length in one frame: a jump
        if (fresh) _origin = pins[0];
        else if (Vector3.DistanceSquared(pins[0], _origin) > 1e6f)   // the origin follows, the cloth stays where it is
        {
            var d = pins[0] - _origin; _origin = pins[0];
            for (int i = 0; i < _n; i++) _x[i] -= d;
            for (int c = 0; c < _nc; c++) _pinB[c] -= d;
            for (int i = 0; i < _caps; i++) _capB[i] = new(_capB[i].A - d, _capB[i].B - d, _capB[i].R);
        }
        for (int c = 0; c < _nc; c++) { _pinA[c] = fresh ? pins[c] - _origin : _pinB[c]; _pinB[c] = pins[c] - _origin; }
        for (int i = 0; i < caps.Length; i++)
        {
            var now = new TarpCap(caps[i].A - _origin, caps[i].B - _origin, caps[i].R);
            _capA[i] = fresh || i >= _caps ? now : _capB[i]; _capB[i] = now;
        }
        _caps = caps.Length;
        _out = new Vector3(fall.X, 0f, fall.Z);
        _out = _out.LengthSquared() > 0.09f * fall.LengthSquared() ? Vector3.Normalize(_out) : Vector3.Zero;   // laid out straight down: it has no wrong side
        for (int c = 0; c < Cols; c++) _across[c] = MathF.Max(Vector3.Distance(_pinB[c], _pinB[c + 1]), 0.4f * Width / Cols);
        if (fresh)
        {
            Place(Vector3.Normalize(fall));
            for (int i = 0; i < Settle; i++) Sub(1f, 0f, wind, ws, 8f);   // a heavy hand while it settles: a 30 m cloth needs seconds to fall, and it must not be seen doing so
            Array.Clear(_v);
        }
        if (_push is { } b && dt > 0f)
        {
            _push = null; Pushes++;
            _loose = Shaken;   // no grip on the bars until it has slid down again: friction held the folds up beside his head as a stiff arch (user's picture, 2026-12-24)
            var at = b.At - _origin;
            for (int i = _nc; i < _n; i++)
            {
                var d = _x[i] - at; float l = d.Length();
                if (l < b.Reach) { float k = 1f - l / b.Reach; _v[i] += (l > 1e-3f ? d / l : Vector3.UnitY) * (b.Speed * k) + Vector3.UnitY * (0.25f * b.Speed * k); }
            }
        }
        _acc += MathF.Min(dt, MaxDt);
        int steps = (int)(_acc / SubStep);
        _acc -= steps * SubStep;
        for (int s = 1; s <= steps; s++) Sub(s / (float)steps, 1f / steps, wind, ws);
        for (int c = 0; c < _nc; c++) _x[c] = _pinB[c];   // the edge is drawn where it is now, even in a frame too short for a sub-step
        foreach (var q in _x) if (!Fin(q)) { _placed = false; return false; }
        return true;
    }

    void Place(Vector3 fall)
    {
        _placed = true; Resets++; _acc = 0f;
        for (int r = 0; r <= Rows; r++)
            for (int c = 0; c < _nc; c++) { _x[Index(r, c)] = _pinB[c] + fall * (_dy * r); _v[Index(r, c)] = Vector3.Zero; }
    }

    void Normals()
    {
        Array.Clear(_nrm);
        for (int r = 0; r < Rows; r++)
            for (int c = 0; c < Cols; c++)
            {
                int a = Index(r, c), b = a + 1, d = a + _nc, e = d + 1;
                var n = Vector3.Cross(_x[e] - _x[a], _x[d] - _x[b]);
                _nrm[a] += n; _nrm[b] += n; _nrm[d] += n; _nrm[e] += n;
            }
        for (int i = 0; i < _n; i++) { float l = _nrm[i].Length(); _nrm[i] = l > 1e-6f ? _nrm[i] / l : Vector3.Zero; }
    }

    /// <summary><paramref name="u"/>: how far into the frame (0..1] this sub-step ends; <paramref name="du"/>: its share of the frame.</summary>
    void Sub(float u, float du, Vector3 wind, float ws, float heavy = 1f)
    {
        const float h = SubStep;
        Steps++;
        _loose = MathF.Max(0f, _loose - SubStep);
        Normals();
        Vector3 dir = ws > 1e-3f ? wind / ws : Vector3.UnitX, side = Vector3.Cross(Vector3.UnitY, dir);
        side = side.LengthSquared() > 1e-6f ? Vector3.Normalize(side) : Vector3.UnitZ;
        float lambda = MathF.Max(Length * 0.9f, 8f), keep = MathF.Exp(-(Damp + 0.08f * MathF.Max(0f, Weight - 1f)) * h), air = Air / Weight;
        _phase = (_phase + MathF.Tau * h * MathF.Min(0.7f * ws / lambda, 9f)) % MathF.Tau;
        for (int c = 0; c < _nc; c++) { _p[c] = Vector3.Lerp(_pinA[c], _pinB[c], u); _v[c] = Vector3.Zero; }
        for (int r = 1; r <= Rows; r++)
            for (int c = 0; c < _nc; c++)
            {
                int i = Index(r, c);
                var v = _v[i] * keep;
                v.Y -= heavy * Pull * h;
                float a = _phase - MathF.Tau * (r * _dy) / lambda + 1.7f * c / Cols;
                var w = wind + side * (ws * 0.35f * MathF.Sin(a)) + Vector3.UnitY * (ws * 0.12f * MathF.Sin(0.61f * a + 1.3f)) - v;
                var n = _nrm[i];
                float wn = Vector3.Dot(w, n);
                v += n * (wn * (1f - MathF.Exp(-air * MathF.Abs(wn) * h)));
                v += (w - n * wn) * (1f - MathF.Exp(-0.02f * air * w.Length() * h));
                float sp = v.Length();
                if (sp > _maxSpeed) v *= _maxSpeed / sp;
                _p[i] = _x[i] + v * h;
            }
        for (int k = 0; k < Sweeps; k++)
        {
            for (int r = 0; r <= Rows; r++)
                for (int c = 0; c < _nc; c++)
                {
                    int i = Index(r, c); bool pin = r == 0;
                    if (r < Rows) Link(i, i + _nc, _dy, 1f, pin);
                    if (c < Cols && r > 0) Link(i, i + 1, _across[c], 0.9f, false);
                    if (r < Rows && c < Cols)
                    {
                        float dd = MathF.Sqrt(_across[c] * _across[c] + _dy * _dy);
                        Link(i, i + _nc + 1, dd, 0.25f, pin); Link(i + 1, i + _nc, dd, 0.25f, pin);
                    }
                    if (r + 2 <= Rows) Link(i, i + 2 * _nc, 2 * _dy, 0.03f, pin);
                    if (c + 2 < _nc && r > 0) Link(i, i + 2, _across[c] + _across[c + 1], 0.03f, false);
                }
            if ((k & 1) == 1 || k == Sweeps - 1) Collide(u, du);
        }
        Back();
        for (int r = 1; r <= Rows; r++)
            for (int c = 0; c < _nc; c++)
            {
                int i = Index(r, c); var o = _p[c]; var d = _p[i] - o; float l = d.Length(), max = r * _dy * Slack;
                if (l > max) { _p[i] = o + d * (max / l); Tethered++; }
            }
        for (int i = 0; i < _n; i++) { _v[i] = (_p[i] - _x[i]) / h; _x[i] = _p[i]; }
    }

    /// <summary>It may billow up from its pins, never flip over to their other side (a blast threw Stobe's canvas over his collar, where it stayed): beyond a
    /// little slack a point is held back and loses the speed that carried it there; inside the slack it is drawn home.</summary>
    void Back()
    {
        if (_out == Vector3.Zero) return;
        float slack = Over * Length;
        for (int i = _nc; i < _n; i++)
        {
            float d = Vector3.Dot(_p[i] - _p[i % _nc], _out);
            if (d >= 0f) continue;
            if (d < -slack)
            {
                _p[i] -= _out * (d + slack); Held++;
                _x[i] -= _out * Vector3.Dot(_x[i] - _p[i], _out);
            }
            _p[i] += _out * MathF.Min(Pull * SubStep * SubStep, -Vector3.Dot(_p[i] - _p[i % _nc], _out));
        }
    }

    void Collide(float u, float du)
    {
        for (int k = 0; k < _caps; k++)
        {
            float w = MathF.Max(0f, u - du);
            Vector3 a = Vector3.Lerp(_capA[k].A, _capB[k].A, u), b = Vector3.Lerp(_capA[k].B, _capB[k].B, u), ab = b - a;
            Vector3 a0 = Vector3.Lerp(_capA[k].A, _capB[k].A, w), b0 = Vector3.Lerp(_capA[k].B, _capB[k].B, w);
            float r = _capB[k].R, l2 = ab.LengthSquared();
            for (int i = _nc; i < _n; i++)
            {
                float t = l2 > 1e-6f ? Math.Clamp(Vector3.Dot(_p[i] - a, ab) / l2, 0f, 1f) : 0f;
                var q = a + ab * t; var d = _p[i] - q; float l = d.Length();
                if (l >= r) continue;
                var n = l > 1e-4f ? d / l : Vector3.UnitY;
                _p[i] = q + n * r; Hits++;
                _x[i] += n * (r - l);   // no bounce: a bar moves the cloth out of its way, it does not throw it (a walking giant's arm flung the canvas up at every step)
                // friction: against the skin it moves with the bar, not with its own slide
                var slide = _p[i] - _x[i] - (q - Vector3.Lerp(a0, b0, t));
                slide -= n * Vector3.Dot(slide, n);
                _p[i] -= slide * (_loose > 0f ? 0f : Rub / 3f);   // Collide runs about four times in a sub-step
            }
        }
    }

    void Link(int i, int j, float rest, float k, bool pinI)
    {
        var d = _p[j] - _p[i]; float l = d.Length();
        if (l < 1e-6f) return;
        var m = d * (k * (l - rest) / l);
        if (pinI) _p[j] -= m; else { _p[i] += 0.5f * m; _p[j] -= 0.5f * m; }
    }
}
