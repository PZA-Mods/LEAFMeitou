// LEAF for Meitou: flags on buildings (2026-12-23). Author: PZA. Licence: GPLv3 or later.
// The pure core: one rectangle of cloth held along its hoist (the pole side), no game types. Notes: docs/flags.md.
//   Grid (Cols+1) x (Rows+1), column 0 pinned on the pole, positions relative to the building (a far world keeps its precision).
//   PBD at a fixed 120 Hz sub-step: gravity, wind on each vertex along the cloth's normal (dv = w_n (1 - exp(-c |w_n| h)), stable at any wind),
//   a wave that travels down the cloth with the wind (the flutter), then edges, diagonals and a soft bend.
//   Last in every sub-step: a vertex of column c is never farther from its own hoist point than c cell widths, so the cloth cannot stretch
//   away from the pole whatever the wind does. Speeds are capped; bad input hides the cloth and resets it.
using System.Numerics;

namespace PZA.LEAF.Meitou.Flags;

/// <summary>A flag's shape and feel. World units (10 per metre).</summary>
public sealed record FlagShape(float Width, float Height, int Cols = 8, int Rows = 4, float Weight = 1f)
{
    public const int MaxCols = 12, MaxRows = 12;
    static float F(float v, float lo, float hi, float def) => float.IsFinite(v) ? Math.Clamp(v, lo, hi) : def;
    /// <summary>Every field inside its legal range (junk replaced): the core never trusts its caller.</summary>
    public FlagShape Sane() => new(F(Width, 0.5f, 120f, 20f), F(Height, 0.5f, 120f, 14f), Math.Clamp(Cols, 1, MaxCols), Math.Clamp(Rows, 1, MaxRows), F(Weight, 0.25f, 8f, 1f));
}

public sealed class FlagCloth
{
    public const float SubStep = 1f / 120f, MaxDt = 0.1f, Gravity = 98.1f, MaxSpeed = 400f, MaxWind = 600f;
    /// <summary>Air push per unit of cloth: 0.3 / unit gives a level flag at about 6 m/s and a half-hung one at 2 m/s.</summary>
    public const float Air = 0.3f, Wave = 0.35f, Damp = 0.6f;
    const int Sweeps = 6;

    public readonly FlagShape Shape;
    readonly int _nc, _n;
    readonly float _dx, _dy, _dd;
    readonly Vector3[] _x, _p, _v, _nrm;
    float _acc, _phase;
    bool _placed;
    Quaternion _rot; Vector3 _foot;
    Vector3 _origin, _prevFoot, _prevUp;
    bool _moving;

    public long Steps, Resets, Tethered;
    public Vector3 Origin => _origin;

    public FlagCloth(FlagShape shape, float phase = 0)
    {
        Shape = shape.Sane();
        _nc = Shape.Cols + 1; _n = _nc * (Shape.Rows + 1);
        _dx = Shape.Width / Shape.Cols; _dy = Shape.Height / Shape.Rows; _dd = MathF.Sqrt(_dx * _dx + _dy * _dy);
        _x = new Vector3[_n]; _p = new Vector3[_n]; _v = new Vector3[_n]; _nrm = new Vector3[_n];
        _phase = float.IsFinite(phase) ? phase % MathF.Tau : 0;
    }

    /// <summary>Row 0 = the top edge, column 0 = the pole; relative to the building.</summary>
    public ReadOnlySpan<Vector3> Points => _x;
    public int Index(int row, int col) => row * _nc + col;

    static bool Fin(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    Vector3 Hoist(int row) => Vector3.Transform(_foot + new Vector3(0, Shape.Height - row * _dy, 0), _rot);

    /// <summary>Advances by <paramref name="dt"/> game seconds. <paramref name="foot"/> = the hoist's lower end in the building's own space (the pole
    /// is its +Y), <paramref name="wind"/> = the air's velocity, units / s. False = bad input: draw nothing.</summary>
    public bool Step(Quaternion rot, Vector3 foot, Vector3 wind, float dt)
    {
        float ql = rot.Length();
        if (!float.IsFinite(ql) || ql < 1e-3f || !Fin(foot) || foot.LengthSquared() > 1e8f || !Fin(wind) || !float.IsFinite(dt) || dt < 0) { _placed = false; return false; }
        rot = Quaternion.Normalize(rot);
        float ws = wind.Length();
        if (ws > MaxWind) { wind *= MaxWind / ws; ws = MaxWind; }
        if (!_placed || MathF.Abs(Quaternion.Dot(rot, _rot)) < 0.9999f || Vector3.DistanceSquared(foot, _foot) > 1e-4f)
        {
            _rot = rot; _foot = foot;
            Place(wind, ws);
            for (int i = 0; i < 90; i++) Sub(wind, ws);
        }
        _acc += MathF.Min(dt, MaxDt);
        while (_acc >= SubStep) { _acc -= SubStep; Sub(wind, ws); }
        foreach (var q in _x) if (!Fin(q)) { _placed = false; return false; }
        return true;
    }

    /// <summary>Laid out down the wind (hanging a little), at rest.</summary>
    void Place(Vector3 wind, float ws)
    {
        _placed = true; Resets++; _acc = 0;
        var pole = Vector3.Transform(Vector3.UnitY, _rot);
        var fly = ws > 1e-3f ? wind / ws : Vector3.Transform(-Vector3.UnitX, _rot);
        fly -= Vector3.Dot(fly, pole) * pole;
        if (fly.LengthSquared() < 1e-4f) fly = Vector3.Transform(-Vector3.UnitX, _rot);
        fly = Vector3.Normalize(fly);
        for (int r = 0; r <= Shape.Rows; r++)
            for (int c = 0; c < _nc; c++) { _x[Index(r, c)] = Hoist(r) + fly * (_dx * c); _v[Index(r, c)] = Vector3.Zero; }
    }

    void Normals()
    {
        Array.Clear(_nrm);
        for (int r = 0; r < Shape.Rows; r++)
            for (int c = 0; c < Shape.Cols; c++)
            {
                int a = Index(r, c), b = a + 1, d = a + _nc, e = d + 1;
                var n = Vector3.Cross(_x[e] - _x[a], _x[d] - _x[b]);
                _nrm[a] += n; _nrm[b] += n; _nrm[d] += n; _nrm[e] += n;
            }
        for (int i = 0; i < _n; i++) { float l = _nrm[i].Length(); _nrm[i] = l > 1e-6f ? _nrm[i] / l : Vector3.Zero; }
    }

    void Sub(Vector3 wind, float ws)
    {
        const float h = SubStep;
        Steps++;
        Normals();
        Vector3 dir = ws > 1e-3f ? wind / ws : Vector3.UnitX;
        Vector3 side = Vector3.Cross(Vector3.UnitY, dir);
        side = side.LengthSquared() > 1e-6f ? Vector3.Normalize(side) : Vector3.UnitZ;
        float lambda = MathF.Max(Shape.Width * 1.1f, 4f);
        _phase = (_phase + MathF.Tau * h * MathF.Min(0.7f * ws / lambda, 9f)) % MathF.Tau;
        float keep = MathF.Exp(-Damp * h), air = Air / Shape.Weight;
        for (int r = 0; r <= Shape.Rows; r++)
        {
            int pin = Index(r, 0);
            _p[pin] = Hoist(r); _v[pin] = Vector3.Zero;
            for (int c = 1; c < _nc; c++)
            {
                int i = pin + c;
                var v = _v[i] * keep;
                v.Y -= Gravity * h;
                float a = _phase - MathF.Tau * (c * _dx) / lambda + 0.5f * r / Shape.Rows;
                var w = wind + side * (ws * Wave * MathF.Sin(a)) + Vector3.UnitY * (ws * 0.12f * MathF.Sin(0.61f * a + 1.3f)) - v;
                var n = _nrm[i];
                float wn = Vector3.Dot(w, n);
                v += n * (wn * (1 - MathF.Exp(-air * MathF.Abs(wn) * h)));
                v += (w - n * wn) * (1 - MathF.Exp(-0.02f * air * ws * h));
                float sp = v.Length();
                if (sp > MaxSpeed) v *= MaxSpeed / sp;
                _p[i] = _x[i] + v * h;
            }
        }
        for (int k = 0; k < Sweeps; k++)
        {
            for (int r = 0; r <= Shape.Rows; r++)
                for (int c = 0; c < _nc; c++)
                {
                    int i = Index(r, c);
                    if (c < Shape.Cols) Link(i, i + 1, _dx, 1f, c == 0, false);
                    if (r < Shape.Rows)
                    {
                        if (c > 0) Link(i, i + _nc, _dy, 1f, false, false);
                        if (c < Shape.Cols) { Link(i, i + _nc + 1, _dd, 0.4f, c == 0, false); Link(i + 1, i + _nc, _dd, 0.4f, false, c == 0); }
                    }
                    if (c + 2 < _nc) Link(i, i + 2, 2 * _dx, 0.04f, c == 0, false);
                }
        }
        for (int r = 0; r <= Shape.Rows; r++)
        {
            var o = _p[Index(r, 0)];
            for (int c = 1; c < _nc; c++)
            {
                int i = Index(r, c);
                var d = _p[i] - o; float l = d.Length(), max = c * _dx;
                if (l > max) { _p[i] = o + d * (max / l); Tethered++; }
            }
        }
        for (int i = 0; i < _n; i++) { _v[i] = (_p[i] - _x[i]) / h; _x[i] = _p[i]; }
    }

    /// <summary>Advances a flag attached to a moving vehicle/mast by <paramref name="dt"/> game seconds.
    /// Simulated in the mast's instantaneous rest frame (Galilean relativity: effective wind = <paramref name="wind"/> - <paramref name="velocity"/>,
    /// hoist pinned at local origin along <paramref name="mastUp"/>) so fast vehicle motion never causes hoist-vs-cloth lag or crumpling,
    /// and <see cref="Origin"/> is always <paramref name="footWorld"/> (zero detachment even on dt == 0 frames). False = bad input.</summary>
    public bool StepMoving(Vector3 footWorld, Vector3 mastUp, Vector3 velocity, Vector3 wind, float dt)
    {
        if (!Fin(footWorld) || !Fin(mastUp) || !Fin(velocity) || !Fin(wind) || !float.IsFinite(dt) || dt < 0) { _placed = false; return false; }
        float ul = mastUp.Length();
        if (ul < 1e-3f) { _placed = false; return false; }
        mastUp /= ul;

        // Effective airflow in the mast's rest frame: world wind minus vehicle velocity
        Vector3 effWind = wind - velocity;
        float ws = effWind.Length();
        if (ws > MaxWind) { effWind *= MaxWind / ws; ws = MaxWind; }

        _origin = footWorld;
        if (!_placed || !_moving || Vector3.DistanceSquared(footWorld, _prevFoot) > 60f * 60f)
        {
            _moving = true; _placed = true; Resets++; _acc = 0;
            _prevFoot = footWorld; _prevUp = mastUp;
            var fly = ws > 1e-3f ? effWind / ws : -Vector3.UnitZ;
            fly -= Vector3.Dot(fly, mastUp) * mastUp;
            if (fly.LengthSquared() < 1e-4f) fly = MathF.Abs(mastUp.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
            fly = Vector3.Normalize(fly);
            for (int r = 0; r <= Shape.Rows; r++)
            {
                var h0 = mastUp * (Shape.Height - r * _dy);
                for (int c = 0; c < _nc; c++) { _x[Index(r, c)] = h0 + fly * (_dx * c); _v[Index(r, c)] = Vector3.Zero; }
            }
            for (int i = 0; i < 40; i++) SubMoving(mastUp, effWind, ws);
        }
        else if (dt > 0f)
        {
            _acc += MathF.Min(dt, MaxDt);
            while (_acc >= SubStep) { _acc -= SubStep; SubMoving(mastUp, effWind, ws); }
            _prevFoot = footWorld; _prevUp = mastUp;
        }
        foreach (var q in _x) if (!Fin(q)) { _placed = false; return false; }
        return true;
    }

    void SubMoving(Vector3 mastUp, Vector3 effWind, float ws)
    {
        const float h = SubStep;
        Steps++;
        Normals();
        Vector3 dir = ws > 1e-3f ? effWind / ws : -Vector3.UnitZ;
        Vector3 side = Vector3.Cross(mastUp, dir);
        side = side.LengthSquared() > 1e-6f ? Vector3.Normalize(side) : Vector3.UnitX;
        float lambda = MathF.Max(Shape.Width * 1.15f, 2.2f);
        _phase = (_phase + MathF.Tau * h * MathF.Min(0.75f * ws / lambda, 10f)) % MathF.Tau;
        float keep = MathF.Exp(-1.6f * h), air = Air / Shape.Weight;
        for (int r = 0; r <= Shape.Rows; r++)
        {
            int pin = Index(r, 0);
            _p[pin] = mastUp * (Shape.Height - r * _dy);
            _v[pin] = Vector3.Zero;
            for (int c = 1; c < _nc; c++)
            {
                int i = pin + c;
                float u = (float)c / Shape.Cols;
                var v = _v[i] * keep;
                v.Y -= Gravity * 0.65f * h;
                float a = _phase - MathF.Tau * (c * _dx) / lambda + 0.35f * r / Shape.Rows;
                float env = u * (0.35f + 0.65f * u);
                var w = effWind + side * (ws * 0.22f * env * MathF.Sin(a)) + mastUp * (ws * 0.06f * env * MathF.Sin(0.73f * a + 1.1f)) - v;
                var n = _nrm[i];
                float wn = Vector3.Dot(w, n);
                v += n * (wn * (1 - MathF.Exp(-0.8f * air * MathF.Abs(wn) * h)));
                v += (w - n * wn) * (1 - MathF.Exp(-0.45f * air * ws * h));
                float sp = v.Length();
                if (sp > MaxSpeed) v *= MaxSpeed / sp;
                _p[i] = _x[i] + v * h;
            }
        }
        for (int k = 0; k < 10; k++)
        {
            for (int r = 0; r <= Shape.Rows; r++)
                for (int c = 0; c < _nc; c++)
                {
                    int i = Index(r, c);
                    if (c < Shape.Cols) Link(i, i + 1, _dx, 1f, c == 0, false);
                    if (r < Shape.Rows)
                    {
                        if (c > 0) Link(i, i + _nc, _dy, 1f, false, false);
                        if (c < Shape.Cols) { Link(i, i + _nc + 1, _dd, 0.55f, c == 0, false); Link(i + 1, i + _nc, _dd, 0.55f, false, c == 0); }
                    }
                    if (c + 2 < _nc) Link(i, i + 2, 2 * _dx, 0.18f, c == 0, false);
                }
        }
        for (int r = 0; r <= Shape.Rows; r++)
        {
            var o = _p[Index(r, 0)];
            for (int c = 1; c < _nc; c++)
            {
                int i = Index(r, c);
                var d = _p[i] - o; float l = d.Length(), max = c * _dx;
                if (l > max) { _p[i] = o + d * (max / l); Tethered++; }
            }
        }
        for (int i = 0; i < _n; i++) { _v[i] = (_p[i] - _x[i]) / h; _x[i] = _p[i]; }
    }

    void Link(int i, int j, float rest, float k, bool pinI, bool pinJ)
    {
        var d = _p[j] - _p[i]; float l = d.Length();
        if (l < 1e-6f) return;
        var m = d * (k * (l - rest) / l);
        if (pinI) _p[j] -= m; else if (pinJ) _p[i] += m; else { _p[i] += 0.5f * m; _p[j] -= 0.5f * m; }
    }
}

/// <summary>A flag seen this frame.</summary>
public readonly record struct FlagSeen(string Id, string Record, Vector3 Position, Quaternion Rotation);

public static class FlagRules
{
    public const float DrawDistance = 1500f;   // 150 m
    public const int MinCap = 1, MaxCap = 48, DefaultCap = 16;
    public static int Cap(float v) => float.IsFinite(v) ? Math.Clamp((int)MathF.Round(v), MinCap, MaxCap) : DefaultCap;

    /// <summary>The flags to fly: inside the draw distance, the nearest first, at most <paramref name="cap"/>, no id twice.</summary>
    public static List<FlagSeen> Pick(IEnumerable<FlagSeen> seen, Vector3 eye, int cap)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        return seen.Select(s => (s, d: Vector3.DistanceSquared(s.Position, eye))).Where(t => t.d <= DrawDistance * DrawDistance)   // NaN fails
            .OrderBy(t => t.d).ThenBy(t => t.s.Id, StringComparer.Ordinal).Select(t => t.s).Where(s => ids.Add(s.Id)).Take(Math.Clamp(cap, 0, MaxCap)).ToList();
    }

    /// <summary>A start phase from the building's id: neighbours do not flap in step, and every player sees the same flag start the same.</summary>
    public static float Phase(string id) { uint h = 2166136261; foreach (char c in id) h = unchecked((h ^ c) * 16777619); return (h % 6283) / 1000f; }
}
