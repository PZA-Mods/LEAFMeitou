// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// A weapon sash's cord held at both ends (2026-12-22). A sash skeleton with bones named LEAF_cord_* (a line of joints from one ring to the
// other) is not swung link by link like a hanging sash: every joint of the cord, and of the LEAF_chain_* tassels that hang from one of its
// joints, is a point of one small rope net. The cord's first and last joint stay on the weapon, all lengths keep their modelled size, gravity
// is the game's, and a tassel pulls the cord it hangs from. (BodyChainDriver's links each spring toward their own rest direction from ONE held
// end: a cord drawn with it can only be stiff.)
//   Points live relative to the weapon, on the world's axes (not turning with it): a runner's steady speed is no motion to them, only the
//   changes of speed (every step's bounce), the weapon's turning, gravity, the wind and the air of the run move them.
using System.Numerics;

namespace PZA.LEAF.Meitou.Cloth;

public sealed class SashCord
{
    public const string Prefix = "LEAF_cord_";
    public const float SubStep = 1f / 240f, MaxDt = 0.1f, Gravity = 98.1f, RunAir = 0.5f, MaxJolt = 4f * Gravity, MaxSpeed = 90f, JumpDistance = 25f;
    public const float DampingDefault = 0.12f, DampingRate = 20f;
    const int Sweeps = 12, MaxCaps = 32;

    /// <summary>The net as the skeleton gives it (pure). Point: each bone's point (-1: not in the net; a chain's first joint shares its cord
    /// joint's point when it lies on it). Seg: the segment whose turn a bone's skin takes (-1: none). Held: points that stay on the weapon.</summary>
    public sealed record Net(int[] Point, int[] Seg, int[] Bone, bool[] Held, (int A, int B)[] Lines, int[] Strand);

    readonly Net _net; readonly Vector3[] _bind; readonly int _base;
    readonly Vector3 _sideAt, _sideOut;               // weapon frame: the plane through the nearest collider's axis, facing the cord
    readonly float _damp, _gravity, _wind, _radius;
    readonly Vector3[] _x, _v, _p, _held0, _held1; readonly float[] _rest;
    Vector3 _origin, _speed; bool _valid; double _tLast = double.NaN;
    public long Steps, Resets, Capped;
    public int Lines => _net.Lines.Length;

    public static bool IsCord(string? name) => name is not null && name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads the net from a sash skeleton; null when it has no cord of at least three joints. Safe on any input (bad parents, cycles
    /// and non-finite binds leave a bone out).</summary>
    public static Net? Layout(int[] parent, string?[] names, Vector3[] bind)
    {
        int n = Math.Min(parent.Length, Math.Min(names.Length, bind.Length));
        var depth = new int[n];
        for (int b = 0; b < n; b++)
        {
            int d = 0, p = parent[b];
            while (p >= 0 && p < n && d <= n) { d++; p = parent[p]; }
            depth[b] = p == -1 && d <= n && float.IsFinite(bind[b].X + bind[b].Y + bind[b].Z) ? d : -1;
        }
        bool Chain(int b) => names[b] is { } s && s.StartsWith(WeaponSash.ChainPrefix, StringComparison.OrdinalIgnoreCase);
        var point = new int[n]; var seg = new int[n]; Array.Fill(point, -1); Array.Fill(seg, -1);
        var bone = new List<int>(); var held = new List<bool>(); var strand = new List<int>(); var lines = new List<(int, int)>();
        int strands = 0; bool any = false;
        foreach (int b in Enumerable.Range(0, n).Where(b => depth[b] > 0 && (IsCord(names[b]) || Chain(b))).OrderBy(b => depth[b]).ThenBy(b => b))
        {
            int p = parent[b]; bool cord = IsCord(names[b]);
            bool onLine = p >= 0 && p < n && point[p] >= 0 && (!cord || IsCord(names[p]));
            bool same = onLine && cord == IsCord(names[p]);           // goes on along its parent's own line
            if (onLine && Vector3.Distance(bind[b], bind[p]) < 1e-3f) { point[b] = point[p]; continue; }
            point[b] = bone.Count; bone.Add(b); held.Add(!onLine);
            strand.Add(onLine && same && bone[point[p]] == p ? strand[point[p]] : strands++);   // a tassel's first joint may be the cord's own point: a new strand
            if (!onLine) continue;
            lines.Add((point[p], point[b]));
            if (cord) any = true;
        }
        if (!any) return null;
        // the far end of every cord line is held too
        for (int b = 0; b < n; b++)
            if (point[b] >= 0 && IsCord(names[b]) && !Enumerable.Range(0, n).Any(c => parent[c] == b && point[c] >= 0 && IsCord(names[c]))) held[point[b]] = true;
        // a bone turns with the segment that leaves it on its own line, the last joint with the one that reaches it
        for (int b = 0; b < n; b++)
        {
            if (point[b] < 0) continue;
            bool cord = IsCord(names[b]); int child = -1;
            for (int c = 0; c < n && child < 0; c++) if (parent[c] == b && point[c] >= 0 && point[c] != point[b] && IsCord(names[c]) == cord) child = c;
            seg[b] = child >= 0 ? lines.IndexOf((point[b], point[child])) : lines.FindIndex(l => l.Item2 == point[b]);
        }
        return held.Count(h => !h) == 0 ? null : new Net(point, seg, [.. bone], [.. held], [.. lines], [.. strand]);
    }

    public SashCord(Net net, Vector3[] bind, int baseHandle, float hang, float? damping, float wind, float radius, ReadOnlySpan<(Vector3 A, Vector3 B)> side = default)
    {
        _net = net; _bind = bind; _base = baseHandle;
        _damp = Math.Clamp(damping ?? DampingDefault, 0.02f, 2f) * DampingRate;
        _gravity = Gravity * Math.Clamp(hang, 0f, 1f); _wind = wind; _radius = MathF.Max(0f, radius);
        int n = net.Bone.Length; _x = new Vector3[n]; _v = new Vector3[n]; _p = new Vector3[n]; _held0 = new Vector3[n]; _held1 = new Vector3[n]; _rest = new float[net.Lines.Length];
        var mid = Vector3.Zero; int nf = 0;
        for (int i = 0; i < n; i++) if (!net.Held[i] && IsCordPoint(i)) { mid += bind[net.Bone[i]]; nf++; }
        mid /= Math.Max(1, nf); float near = float.MaxValue; var wide = Vector3.Zero;
        foreach (var (a, b) in side)
        {
            var q = Closest(mid, a, b); float d = Vector3.Distance(mid, q);
            if (nf > 0 && d < near) { near = d; _sideAt = q; }
            foreach (var (a2, b2) in side) { var e = Closest(mid, a2, b2) - q; if (e.LengthSquared() > wide.LengthSquared()) wide = e; }
        }
        if (near < float.MaxValue)
        {   // colliders side by side make a flat scabbard: the plane lies along its width, however far off the middle the knot was modelled
            var o = mid - _sideAt; if (wide.LengthSquared() > 1e-4f) { wide = Vector3.Normalize(wide); o -= wide * Vector3.Dot(o, wide); }
            if (o.LengthSquared() > 1e-6f) _sideOut = Vector3.Normalize(o);
        }
        bool IsCordPoint(int i) => net.Lines.Any(l => (l.A == i || l.B == i) && net.Strand[l.A] == 0 && net.Strand[l.B] == 0);
    }

    public void Restart() { _valid = false; _tLast = double.NaN; }

    /// <summary>The points now, world space (for the overlay and the tests).</summary>
    public Vector3 PointAt(int i) => _origin + _x[i];
    public int Points => _x.Length;

    /// <summary>One drawn frame: <paramref name="attach"/> the weapon's own matrix (every sash bone's before the swing), then the swung palette.</summary>
    public void Step(Matrix4x4[] skin, in Matrix4x4 attach, in Matrix4x4 world, double t, ReadOnlySpan<BodyCapsule> caps, Vector3 windAccel = default)
    {
        var m = attach * world; int n = _x.Length;
        if (!Matrix4x4.Invert(world, out var toModel) || !float.IsFinite(m.M11 + m.M22 + m.M33 + m.M41 + m.M42 + m.M43)) return;
        if (!float.IsFinite(windAccel.X + windAccel.Y + windAccel.Z)) windAccel = Vector3.Zero;
        float dt = double.IsNaN(_tLast) ? 0f : (float)Math.Max(0, t - _tLast);
        if (double.IsNaN(_tLast) || t > _tLast) _tLast = t;
        // the weapon's place: the middle of the held joints
        var origin = Vector3.Zero; int nh = 0;
        for (int i = 0; i < n; i++) { _held1[i] = Vector3.Transform(_bind[_net.Bone[i]], m); if (_net.Held[i]) { origin += _held1[i]; nh++; } }
        origin /= Math.Max(1, nh);
        for (int i = 0; i < n; i++) _held1[i] -= origin;
        for (int l = 0; l < _rest.Length; l++) _rest[l] = Vector3.Distance(_held1[_net.Lines[l].A], _held1[_net.Lines[l].B]);

        if (!_valid || dt > 0.5f || Vector3.Distance(origin, _origin) > JumpDistance)
        {
            for (int i = 0; i < n; i++) { _x[i] = _held0[i] = _held1[i]; _v[i] = Vector3.Zero; }
            _speed = Vector3.Zero; _origin = origin; _valid = true; Resets++;
        }
        else if (dt > 0f)
        {
            float d = Math.Min(dt, MaxDt); int steps = Math.Max(1, (int)MathF.Ceiling(d / SubStep)); float h = d / steps;
            // the change of the weapon's speed, smoothed over about 40 ms (a drawn frame's place is a step function of the game's ticks)
            var before = _speed; _speed += ((origin - _origin) / dt - _speed) * (1f - MathF.Exp(-dt / 0.04f));
            var jolt = -(_speed - before) / d; float jl = jolt.Length(); if (jl > MaxJolt) { jolt *= MaxJolt / jl; Capped++; }
            var air = -_speed * RunAir; float al = air.Length(); if (al > Gravity) air *= Gravity / al;
            var acc = new Vector3(0, -_gravity, 0) + jolt + air + windAccel * _wind;
            _origin = origin;
            int nc = Math.Min(caps.Length, MaxCaps);
            var sideOut = _sideOut == Vector3.Zero ? Vector3.Zero : Vector3.TransformNormal(_sideOut, m);
            if (sideOut != Vector3.Zero) sideOut = Vector3.Normalize(sideOut);
            float sideMin = Vector3.Dot(Vector3.Transform(_sideAt, m) - origin, sideOut);
            float keep = MathF.Exp(-_damp * h);
            // no capsule pushes a point farther out than the modelled shape lies: a knot modelled against the scabbard or the back stays there
            Span<float> reach = stackalloc float[Math.Max(1, n * nc)];
            for (int i = 0; i < n; i++)
                for (int c = 0; c < nc; c++)
                    reach[i * nc + c] = MathF.Min(caps[c].Radius + _radius, Vector3.Distance(_held1[i], Closest(_held1[i], caps[c].A - origin, caps[c].B - origin)));
            for (int s = 1; s <= steps; s++)
            {
                float u = s / (float)steps;
                for (int i = 0; i < n; i++)
                {
                    _p[i] = _x[i];
                    if (_net.Held[i]) { _x[i] = Vector3.Lerp(_held0[i], _held1[i], u); continue; }
                    _v[i] = (_v[i] + acc * h) * keep; _x[i] += _v[i] * h;
                }
                for (int k = 0; k < Sweeps; k++)
                {
                    for (int l0 = 0; l0 < _rest.Length; l0++)
                    {
                        int l = (k & 1) == 0 ? l0 : _rest.Length - 1 - l0; var (a, b) = _net.Lines[l];
                        float wa = _net.Held[a] ? 0f : 1f, wb = _net.Held[b] ? 0f : 1f; if (wa + wb == 0f) continue;
                        var e = _x[b] - _x[a]; float len = e.Length(); if (len < 1e-6f) continue;
                        e *= (len - _rest[l]) / (len * (wa + wb)); _x[a] += e * wa; _x[b] -= e * wb;
                    }
                    if (_radius > 0f && k == 0) Apart();
                    if (sideOut != Vector3.Zero && (k & 3) == 3)
                        for (int i = 0; i < n; i++)
                            if (!_net.Held[i] && Vector3.Dot(_x[i], sideOut) - MathF.Min(sideMin, Vector3.Dot(_held1[i], sideOut)) is < 0f and var under) _x[i] -= sideOut * under;
                    if (nc > 0 && (k & 3) == 3)
                        for (int i = 0; i < n; i++)
                            if (!_net.Held[i])
                                for (int c = 0; c < nc; c++)
                                {
                                    var o = _x[i] - Closest(_x[i], caps[c].A - origin, caps[c].B - origin); float r = o.Length(), want = reach[i * nc + c];
                                    if (r < want && r > 1e-6f) _x[i] += o * ((want - r) / r);
                                }
                }
                for (int i = 0; i < n; i++)
                {
                    if (_net.Held[i]) { _v[i] = Vector3.Zero; continue; }
                    _v[i] = (_x[i] - _p[i]) / h; float sp = _v[i].Length(); if (sp > MaxSpeed) { _v[i] *= MaxSpeed / sp; Capped++; }
                    if (!float.IsFinite(_x[i].X + _x[i].Y + _x[i].Z + sp)) { _valid = false; return; }
                }
            }
            for (int i = 0; i < n; i++) _held0[i] = _held1[i];
            Steps++;
        }

        Span<Matrix4x4> move = stackalloc Matrix4x4[_rest.Length];
        for (int l = 0; l < _rest.Length; l++)
        {
            var (a, b) = _net.Lines[l];
            Vector3 posed = Vector3.Transform(_held1[a] + origin, toModel), swung = Vector3.Transform(_x[a] + origin, toModel);
            Vector3 pd = Vector3.TransformNormal(_held1[b] - _held1[a], toModel), sd = Vector3.TransformNormal(_x[b] - _x[a], toModel);
            move[l] = pd.LengthSquared() < 1e-12f || sd.LengthSquared() < 1e-12f ? Matrix4x4.CreateTranslation(swung - posed)
                : Matrix4x4.CreateTranslation(-posed) * Along(Vector3.Normalize(pd), Math.Clamp(sd.Length() / pd.Length(), 0.8f, 1.25f)) * Matrix4x4.CreateFromQuaternion(BodyChainDriver.FromTo(Vector3.Normalize(pd), Vector3.Normalize(sd))) * Matrix4x4.CreateTranslation(swung);
        }
        for (int b = 0; b < _net.Seg.Length && _base + b < skin.Length; b++) if (_net.Seg[b] >= 0) skin[_base + b] *= move[_net.Seg[b]];
    }

    /// <summary>A stretch along one direction: a line the solver left a hair long or short is still drawn from joint to joint.</summary>
    static Matrix4x4 Along(Vector3 u, float s)
    {
        float k = s - 1f; var m = Matrix4x4.Identity;
        m.M11 += k * u.X * u.X; m.M12 = k * u.X * u.Y; m.M13 = k * u.X * u.Z;
        m.M21 = k * u.Y * u.X; m.M22 += k * u.Y * u.Y; m.M23 = k * u.Y * u.Z;
        m.M31 = k * u.Z * u.X; m.M32 = k * u.Z * u.Y; m.M33 += k * u.Z * u.Z;
        return m;
    }

    /// <summary>Two tassels side by side keep a thread's width between them (joints of different free strands).</summary>
    void Apart()
    {
        float want = 2f * _radius;
        for (int i = 0; i < _x.Length; i++)
            for (int j = i + 1; j < _x.Length; j++)
            {
                if (_net.Held[i] || _net.Held[j] || _net.Strand[i] == _net.Strand[j]) continue;
                var e = _x[j] - _x[i]; float d = e.Length(), w = MathF.Min(want, Vector3.Distance(_held1[i], _held1[j]));
                if (d >= w || d < 1e-6f) continue;
                e *= (w - d) / d * 0.5f; _x[i] -= e; _x[j] += e;
            }
    }

    static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a; float l2 = ab.LengthSquared();
        return l2 < 1e-12f ? a : a + ab * Math.Clamp(Vector3.Dot(p - a, ab) / l2, 0f, 1f);
    }
}
