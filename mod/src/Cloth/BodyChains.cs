// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Body chains (2026-11-27): a race or creature body mesh's own chain bones (Meitou's Sway_ convention,
// e.g. Sway_Tail_01..03 under Bip01 Pelvis) that a leaf.json "chains" rule names are LEAF's: LEAF finds them on the rig itself (ChainFind, the
// same rules as Meitou's body-chain finder: a chain starts at a Sway_ bone whose parent is a body bone, runs through the first Sway_ child, the
// last bone is the tip) and swings them with its own damped spring per link (BodyChainDriver), every drawn frame on the cloth clock.
//   Released Meitou (0.24.0, 0.24.1 nightly) has no body-chain sway, so nothing else moves these bones. The group's fork (MeitouClientSandbox
//   #123) adds one under the sway switch: where its chain list exists (CharacterAsset.Chains / ChainFollows), LEAF takes its claimed links off
//   that list before it drives them (MeitouChains.Take), and where taking fails it drives nothing, so the two never turn the same bone.
//   No "chains" rule: LEAF never touches a body's chain bones.
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Meitou.Data.Characters;
using PZA.LEAF.Meitou.Game;

namespace PZA.LEAF.Meitou.Cloth;

/// <summary>One link of a claimed chain: Bone turns so that its child Child follows the swing; Up is the link above (-1: the first, hanging
/// from the body bone Anchor); Length the bind-pose distance from Bone to Child; Chain the index of the rule's prefix that claimed it.</summary>
public readonly record struct ChainLink(int Bone, int Child, int Up, int Anchor, float Length, int Chain);

public static class ChainFind
{
    public const string Prefix = "Sway_";
    /// <summary>The most handles a rig may have for the finder (a guard: Meitou's human rigs have 30 + a few).</summary>
    public const int MaxBones = 1024;

    public static bool IsChainName(string? name) => name is not null && name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>The index of the first prefix the name starts with (case ignored, like Meitou's Sway_), or -1.</summary>
    public static int PrefixOf(string? name, IReadOnlyList<string> prefixes)
    {
        if (name is null) return -1;
        for (int i = 0; i < prefixes.Count; i++)
            if (prefixes[i].Length > 0 && name.StartsWith(prefixes[i], StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>
    /// The claimed chains of a rig: links (parents first) and, per handle, the link whose swing the bone follows (-1: none; a link's own bone,
    /// and a chain's tip, which follows the last link). Only chains whose FIRST bone's name starts with one of <paramref name="prefixes"/> are
    /// claimed. Safe on any input: parents out of range or in a cycle make their bones no chain; a chain whose first bone has no body-bone parent
    /// is not claimed; nothing past the shortest of the three arrays (or <see cref="MaxBones"/>) is read or claimed.
    /// </summary>
    public static (ChainLink[] Links, int[] Follows) Find(int[] parent, string?[] names, Vector3[] bind, IReadOnlyList<string> prefixes)
    {
        int n = Math.Min(Math.Min(parent.Length, names.Length), Math.Min(bind.Length, MaxBones));
        var follows = new int[Math.Max(n, 0)];
        Array.Fill(follows, -1);
        if (n <= 0 || prefixes.Count == 0) return ([], follows);

        // depth from the root (-1: a parent out of range or a cycle); the walk is bounded by n steps
        var depth = new int[n];
        for (int b = 0; b < n; b++)
        {
            int d = 0, p = parent[b];
            while (p >= 0 && p < n && d <= n) { d++; p = parent[p]; }
            depth[b] = (p == -1 && d <= n) ? d : -1;
        }
        bool Chain(int b) => b >= 0 && b < n && depth[b] >= 0 && IsChainName(names[b]);

        // which chain each chain bone belongs to (the rule prefix its first bone matched; -1: not claimed), parents first
        var order = Enumerable.Range(0, n).Where(b => depth[b] >= 0).OrderBy(b => depth[b]).ThenBy(b => b).ToArray();
        var claim = new int[n];
        Array.Fill(claim, -1);
        var links = new List<ChainLink>();
        foreach (int b in order)
        {
            if (!Chain(b)) continue;
            int p = parent[b];
            bool first = !Chain(p);
            if (first)
            {
                if (p < 0) continue;                       // a chain needs a body bone to hang from
                claim[b] = PrefixOf(names[b], prefixes);
            }
            else claim[b] = claim[p];
            if (claim[b] < 0) continue;

            int up = first ? -1 : follows[p];
            if (!first && up < 0) { claim[b] = -1; continue; }   // the link above is broken (a bad bind place): the rest of the chain stays the game's
            int child = -1;
            for (int h = 0; h < n; h++) if (parent[h] == b && Chain(h)) { child = h; break; }
            float len = child >= 0 ? Vector3.Distance(bind[b], bind[child]) : 0f;
            if (child >= 0 && float.IsFinite(len) && len > 1e-4f)
            {
                follows[b] = links.Count;
                int anchor = first ? p : links[up].Anchor;
                links.Add(new ChainLink(b, child, up, anchor, len, claim[b]));
            }
            else follows[b] = up;                          // the tip (or a zero-length link) moves with the link above
        }
        return (links.ToArray(), follows);
    }
}

/// <summary>A chain's spring: the "tail" preset is Meitou's own body-chain spring (1.8 Hz, damping ratio 0.35, 40 degree cap), so swapping LEAF
/// in looks the same at first; "cable" is lighter and quicker. leaf.json "max_swing" overrides the cap (1..90 degrees).</summary>
public readonly record struct ChainSpring(float Stiffness, float Damping, float MaxAngle)
{
    public static ChainSpring Of(float hz, float zeta, float maxDeg)
    {
        float w = 2 * MathF.PI * hz;
        return new(w * w, 2 * zeta * w, maxDeg * MathF.PI / 180f);
    }
    public static readonly ChainSpring Tail = Of(1.8f, 0.35f, 40f);
    public static readonly ChainSpring Cable = Of(2.6f, 0.45f, 35f);
    public static ChainSpring ForRule(string? preset, float? maxSwingDeg)
    {
        var s = preset == "cable" ? Cable : Tail;
        if (maxSwingDeg is float m && float.IsFinite(m)) s = s with { MaxAngle = Math.Clamp(m, 1f, 90f) * MathF.PI / 180f };
        return s;
    }
}

/// <summary>One character's claimed chains: tips and their speeds in the world, stepped on the cloth clock (every drawn frame).</summary>
public sealed class BodyChainDriver
{
    public const float SubStep = 1f / 120f, MaxDt = 0.1f, JumpLinks = 4f;
    readonly ChainLink[] _links; readonly int[] _follows; readonly Vector3[] _bind; readonly ChainSpring _spring;
    readonly Vector3[] _tip, _vel, _goal;
    readonly float _hang;
    bool _valid; double _tLast = double.NaN;
    public long Steps, Resets, Capped;

    /// <param name="hang">0..1 (2026-11-30, the weapon sash): how far each link's rest direction bends from its posed line toward the world's
    /// down (<see cref="Hang"/>), so a sash on a raised weapon hangs instead of pointing along the shaft; 0 (body chains, tails) = unchanged.</param>
    public BodyChainDriver(ChainLink[] links, int[] follows, Vector3[] bind, ChainSpring spring, float hang = 0f)
    {
        (_links, _follows, _bind, _spring) = (links, follows, bind, spring);
        _hang = float.IsFinite(hang) ? Math.Clamp(hang, 0f, 1f) : 0f;
        _tip = new Vector3[links.Length]; _vel = new Vector3[links.Length]; _goal = new Vector3[links.Length];
    }

    public int Links => _links.Length;

    /// <summary>Forget the swing: the next Step starts the links at rest on their posed line (a sash moved between back and hands, or shown
    /// again: no whip from the old place).</summary>
    public void Restart() { _valid = false; _tLast = double.NaN; }

    /// <summary>Swings the claimed bones in <paramref name="skin"/> (the palette: mesh to model space) for the character at
    /// <paramref name="world"/>; game time <paramref name="t"/> in seconds (a step back or a paused frame is a dt of 0).</summary>
    public void Step(Matrix4x4[] skin, in Matrix4x4 world, double t)
    {
        int nl = _links.Length;
        if (nl == 0 || !Matrix4x4.Invert(world, out var toModel)) return;
        foreach (var l in _links) if (l.Bone >= skin.Length || l.Child >= skin.Length || l.Bone >= _bind.Length || l.Child >= _bind.Length) return;

        // way: each link's rest direction (the spring's goal and the cap's axis), bent toward down by the hang; posed: the bone's own line as
        // the animation drew it (unbent). The turn below rotates the bone from POSED onto its swung line: from the bent way instead, a sash
        // settled on its hang turned by nothing and stayed along the shaft (0.6.4 sash proof run, 2026-12-04).
        Span<Vector3> head = stackalloc Vector3[nl], way = stackalloc Vector3[nl], posed = stackalloc Vector3[nl];
        for (int i = 0; i < nl; i++)
        {
            var m = skin[_links[i].Bone] * world;
            head[i] = Vector3.Transform(_bind[_links[i].Bone], m);
            var d = Vector3.Transform(_bind[_links[i].Child], m) - head[i];
            posed[i] = d.LengthSquared() > 1e-12f && float.IsFinite(d.X + d.Y + d.Z) ? Vector3.Normalize(d) : -Vector3.UnitY;
            way[i] = _hang > 0f ? Hang(posed[i], _hang) : posed[i];
        }

        float dt = double.IsNaN(_tLast) ? 0f : (float)Math.Max(0, t - _tLast);
        if (double.IsNaN(_tLast) || t > _tLast) _tLast = t;
        bool reset = !_valid || dt > 0.5f;
        for (int i = 0; i < nl && !reset; i++)
            if (_links[i].Up < 0 && Vector3.Distance(head[i], _goal[i] - way[i] * _links[i].Length) > JumpLinks * _links[i].Length) reset = true;
        if (reset)
        {
            for (int i = 0; i < nl; i++) { _goal[i] = head[i] + way[i] * _links[i].Length; _tip[i] = _goal[i]; _vel[i] = Vector3.Zero; }
            _valid = true; Resets++;
        }
        else if (dt > 0)
        {
            dt = Math.Min(dt, MaxDt);
            int steps = Math.Max(1, (int)MathF.Ceiling(dt / SubStep));
            float h = dt / steps, cap = MathF.Cos(_spring.MaxAngle), sin = MathF.Sin(_spring.MaxAngle);
            Span<Vector3> goalVel = stackalloc Vector3[nl];
            for (int i = 0; i < nl; i++)
            {
                var g = head[i] + way[i] * _links[i].Length;
                goalVel[i] = (g - _goal[i]) / dt;
                _goal[i] = g;
            }
            for (int k = 0; k < steps; k++)
                for (int i = 0; i < nl; i++)
                {
                    var from = _links[i].Up < 0 ? head[i] : _tip[_links[i].Up];
                    float len = _links[i].Length;
                    var goal = from + way[i] * len;
                    _vel[i] += (_spring.Stiffness * (goal - _tip[i]) + _spring.Damping * (goalVel[i] - _vel[i])) * h;
                    _tip[i] += _vel[i] * h;
                    var dir = _tip[i] - from;
                    dir = dir.LengthSquared() > 1e-10f && float.IsFinite(dir.X + dir.Y + dir.Z) ? Vector3.Normalize(dir) : way[i];
                    float c = Vector3.Dot(dir, way[i]);
                    if (c < cap)
                    {
                        var side = dir - way[i] * c;
                        side = side.LengthSquared() > 1e-10f ? Vector3.Normalize(side) : Vector3.Zero;
                        dir = way[i] * cap + side * sin;
                        _vel[i] = goalVel[i] + (_vel[i] - goalVel[i]) * 0.5f;
                        Capped++;
                    }
                    _tip[i] = from + dir * len;
                    _vel[i] -= dir * Vector3.Dot(_vel[i] - goalVel[i], dir);
                    if (!float.IsFinite(_tip[i].X + _tip[i].Y + _tip[i].Z + _vel[i].X + _vel[i].Y + _vel[i].Z)) { _valid = false; return; }
                }
            Steps++;
        }

        // the turn into the palette, model space: each link's bone about its posed head onto its swung head and tip; its followers likewise
        Span<Matrix4x4> move = stackalloc Matrix4x4[nl];
        for (int i = 0; i < nl; i++)
        {
            var posedHead = Vector3.Transform(head[i], toModel);
            var posedWay = Vector3.TransformNormal(posed[i], toModel);
            var swungHead = Vector3.Transform(_links[i].Up < 0 ? head[i] : _tip[_links[i].Up], toModel);
            var swungWay = Vector3.Transform(_tip[i], toModel) - swungHead;
            if (posedWay.LengthSquared() < 1e-12f || swungWay.LengthSquared() < 1e-12f) { move[i] = Matrix4x4.Identity; continue; }
            var q = FromTo(Vector3.Normalize(posedWay), Vector3.Normalize(swungWay));
            move[i] = Matrix4x4.CreateTranslation(-posedHead) * Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(swungHead);
        }
        for (int b = 0; b < _follows.Length && b < skin.Length; b++)
            if (_follows[b] >= 0 && _follows[b] < nl) skin[b] *= move[_follows[b]];
    }

    /// <summary>A unit rest direction bent toward the world's down by <paramref name="hang"/> (0 = as posed, 1 = straight down; pure, the fuzz
    /// drives it). Always unit length and finite; a direction straight up with hang 0.5 still bends (to the side it leans, else +X).</summary>
    public static Vector3 Hang(Vector3 way, float hang)
    {
        if (!float.IsFinite(way.X + way.Y + way.Z) || way.LengthSquared() < 1e-12f) return -Vector3.UnitY;
        way = Vector3.Normalize(way);
        if (!float.IsFinite(hang) || hang <= 0f) return way;
        if (hang >= 1f) return -Vector3.UnitY;
        var d = way * (1f - hang) - Vector3.UnitY * hang;
        if (d.LengthSquared() < 1e-8f)
        {   // straight up, half way: lean off the vertical rather than vanish
            var side = new Vector3(way.X, 0f, way.Z);
            d = side.LengthSquared() > 1e-12f ? Vector3.Normalize(side) : Vector3.UnitX;
        }
        return Vector3.Normalize(d);
    }

    static Quaternion FromTo(Vector3 a, Vector3 b)
    {
        float d = Vector3.Dot(a, b);
        if (d > 0.999999f) return Quaternion.Identity;
        if (d < -0.999999f)
        {
            var axis = Vector3.Cross(Vector3.UnitX, a);
            if (axis.LengthSquared() < 1e-6f) axis = Vector3.Cross(Vector3.UnitY, a);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }
        var c = Vector3.Cross(a, b);
        return Quaternion.Normalize(new Quaternion(c, 1 + d));
    }
}

/// <summary>The group fork's body-chain list (MeitouClientSandbox #123: CharacterAsset.Chains, ChainFollows), found by name at run time.
/// Released Meitou has none: then there is nothing to take and nothing else moves the chain bones.</summary>
public static class MeitouChains
{
    static bool s_tried; static MemberInfo? s_chains, s_follows;
    public static bool Present { get { Bind(); return s_chains is not null && s_follows is not null; } }
    public static long Taken, Left, Refused;

    static void Bind()
    {
        if (s_tried) return;
        s_tried = true;
        var t = GameAccess.CharacterAsset;
        if (t is null) return;
        const BindingFlags f = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        s_chains = (MemberInfo?)t.GetField("Chains", f) ?? t.GetProperty("Chains", f);
        s_follows = (MemberInfo?)t.GetField("ChainFollows", f) ?? t.GetProperty("ChainFollows", f);
        Leaf.Log(Present ? "LEAF body chains: Meitou's body-chain list found (CharacterAsset.Chains / ChainFollows): claimed chains are taken off it"
                         : "LEAF body chains: this Meitou has no body-chain list (released Meitou has no body-chain sway): LEAF drives the claimed chains alone");
    }

    /// <summary>Meitou's per-handle follows: every claimed handle's entry cleared (-1), so Meitou's spring no longer turns that bone.</summary>
    public static void ClearFollows(int[] follows, bool[] claimed)
    {
        for (int b = 0; b < follows.Length && b < claimed.Length; b++)
            if (claimed[b]) follows[b] = -1;
    }

    static object? Get(MemberInfo m, object o) => m is FieldInfo fi ? fi.GetValue(o) : ((PropertyInfo)m).GetValue(o);
    static bool Set(MemberInfo m, object o, object? v)
    {
        if (m is FieldInfo fi) { if (fi.IsInitOnly && fi.IsLiteral) return false; fi.SetValue(o, v); return true; }
        var p = (PropertyInfo)m;
        if (p.SetMethod is null) return false;
        p.SetValue(o, v); return true;
    }

    /// <summary>Takes the claimed bones off the asset's Meitou chain list: links whose Bone is claimed are removed and the claimed handles'
    /// follows cleared (-1). True: taken (or no list in this Meitou); false: a list is there but could not be changed, so LEAF must not drive.</summary>
    public static bool Take(object asset, bool[] claimed)
    {
        if (!Present) return true;
        try
        {
            if (Get(s_follows!, asset) is int[] fol) ClearFollows(fol, claimed);
            if (Get(s_chains!, asset) is Array arr)
            {
                var et = arr.GetType().GetElementType()!;
                var bone = (MemberInfo?)et.GetProperty("Bone") ?? et.GetField("Bone");
                if (bone is null) { Refused++; return false; }
                var keep = new List<object>();
                int taken = 0;
                foreach (var l in arr)
                {
                    int bh = Convert.ToInt32(Get(bone, l!));
                    if (bh >= 0 && bh < claimed.Length && claimed[bh]) taken++; else keep.Add(l!);
                }
                if (taken > 0)
                {
                    var na = Array.CreateInstance(et, keep.Count);
                    for (int i = 0; i < keep.Count; i++) na.SetValue(keep[i], i);
                    if (!Set(s_chains!, asset, na)) { Refused++; return false; }
                }
                Interlocked.Add(ref Taken, taken); Interlocked.Add(ref Left, keep.Count);
            }
            return true;
        }
        catch (Exception e) { Refused++; Leaf.Exception("body chains take", e); return false; }
    }
}

/// <summary>The Repose hook: per asset the claim (rule + finder + take, once), per character state its driver.</summary>
public static class BodyChains
{
    sealed class Claim
    {
        public ChainLink[] Links = []; public int[] Follows = []; public Vector3[] Bind = []; public ChainSpring Spring; public bool Drive;
    }
    static readonly ConditionalWeakTable<object, Claim> s_assets = new();
    static readonly ConditionalWeakTable<object, BodyChainDriver> s_states = new();
    public static long Looks, Drivers, Steps;

    /// <summary>Physics while sped up (SpeedCut): the driver is let go; the chain rests on its bind and a fresh driver starts at 1x.</summary>
    public static void Drop(object state) { if (s_states.TryGetValue(state, out _)) s_states.Remove(state); }

    public static void Step(object state, object asset, SkeletonRig rig, Matrix4x4[] skin, in Matrix4x4 world)
    {
        if (!s_assets.TryGetValue(asset, out var claim))
        {
            claim = Make(asset, rig);
            s_assets.AddOrUpdate(asset, claim);
        }
        if (!claim.Drive) return;
        if (!s_states.TryGetValue(state, out var drv))
        {
            drv = new BodyChainDriver(claim.Links, claim.Follows, claim.Bind, claim.Spring);
            s_states.AddOrUpdate(state, drv);
            Interlocked.Increment(ref Drivers);
        }
        drv.Step(skin, world, ClothClock.GameSeconds);
        Interlocked.Increment(ref Steps);
    }

    static Claim Make(object asset, SkeletonRig rig)
    {
        var c = new Claim();
        string body;
        try { body = Path.GetFileName(GameAccess.AssetAppearance(asset)?.BodyMesh ?? ""); } catch { body = ""; }
        if (body.Length == 0) return c;
        var rule = LeafJsonRules.FindChains(body, out string? from);
        if (rule?.Chains is not { Length: > 0 } prefixes) return c;
        int n = Math.Min(rig.BoneCount, Math.Min(rig.Parent.Length, rig.BindPosition.Length));
        var names = new string?[n];
        for (int h = 0; h < n; h++) names[h] = h < rig.ByHandle.Length ? rig.ByHandle[h]?.Name : null;
        var (links, follows) = ChainFind.Find(rig.Parent[..n], names, rig.BindPosition[..n], prefixes);
        var claimed = new bool[n];
        for (int h = 0; h < n; h++) claimed[h] = follows[h] >= 0 || links.Any(l => l.Bone == h);
        int sway = 0; for (int h = 0; h < n; h++) if (ChainFind.IsChainName(names[h])) sway++;
        int taken = claimed.Count(x => x);
        bool ok = links.Length > 0 && MeitouChains.Take(asset, claimed);
        (c.Links, c.Follows, c.Bind, c.Spring, c.Drive) = (links, follows, rig.BindPosition, ChainSpring.ForRule(rule.Preset, rule.MaxSwing), ok);
        Interlocked.Increment(ref Looks);
        Leaf.LogRule("body chains", $"LEAF body chains '{body}' ({from}): [{string.Join(", ", prefixes)}] preset {rule.Preset ?? "tail"}: {taken} bone(s) in {links.Length} link(s) taken, {sway - taken} Sway_ bone(s) left to the game; "
            + (links.Length == 0 ? "nothing to drive" : ok ? (MeitouChains.Present ? "taken off Meitou's list, LEAF drives them" : "LEAF drives them (no Meitou body-chain sway here)")
                                                          : "Meitou's list could not be changed: LEAF leaves them to Meitou"));
        return c;
    }
}
