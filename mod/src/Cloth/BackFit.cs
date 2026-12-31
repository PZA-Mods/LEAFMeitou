// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// What is worn under a back cape, as shapes for the cape to lie over (2026-12-26: trousers showed through a cape that stood still). The cape's
// own body capsules are a bare body's; a wide pair of trousers or a coat stands out further than those. Per look, from the meshes in their bind
// pose (vertices whose strongest bone is the pelvis, the spine or a thigh): four cross bars (seat, belt, loins, back) one bar down each thigh and, for wide clothes, one beside it, each
// placed so that its back lies on the clothes' back (the 95 % depth). The solver pushes a cape only outward from them (LEAF_BONE_CAP_CLOTHES).
using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

public static class BackFit
{
    /// <summary>For comparisons in the sandbox and the check; always on in the game.</summary>
    public static bool On = true;
    public const int MinVertices = 12;
    /// <summary>A back further out than this (x the trunk's height, thigh to neck) is not clothing on a back. Dropped, logged.</summary>
    public const float MaxDepth = 0.75f;
    static readonly string[] s_trunk = ["Bip01 Pelvis", "Bip01 Spine", "Bip01 Spine1", "Bip01 Spine2"];
    static readonly ConcurrentDictionary<(string Path, int BoneCount), (Vector3 P, int Bone)[]> s_points = new(PointsKeyComparer.Instance);

    /// <summary>Case-insensitive path comparison on the tuple key without allocating a concatenated string per lookup.</summary>
    sealed class PointsKeyComparer : IEqualityComparer<(string Path, int BoneCount)>, System.Collections.IEqualityComparer
    {
        public static readonly PointsKeyComparer Instance = new();
        public bool Equals((string Path, int BoneCount) x, (string Path, int BoneCount) y) =>
            x.BoneCount == y.BoneCount && string.Equals(x.Path, y.Path, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((string Path, int BoneCount) obj) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Path), obj.BoneCount);
        bool System.Collections.IEqualityComparer.Equals(object? x, object? y) => x is ValueTuple<string, int> a && y is ValueTuple<string, int> b && Equals((a.Item1, a.Item2), (b.Item1, b.Item2));
        int System.Collections.IEqualityComparer.GetHashCode(object obj) => obj is ValueTuple<string, int> k ? GetHashCode((k.Item1, k.Item2)) : 0;
    }

    /// <summary>The shapes for these worn meshes on this body; empty (why) when the skeleton or the meshes do not allow it.</summary>
    public static LeafBoneCap[] Of(IEnumerable<string> paths, SkeletonRig body, out string why)
    {
        var inv = CultureInfo.InvariantCulture;
        var trunk = s_trunk.Select(body.Handle).ToArray();
        if (trunk.Any(b => b is null) || body.Handle("Bip01 Neck") is not { } neck || body.Handle("Bip01 L Thigh") is not { } lt || body.Handle("Bip01 R Thigh") is not { } rt
            || body.Handle("Bip01 L Calf") is not { } lc || body.Handle("Bip01 R Calf") is not { } rc) { why = "not a human skeleton"; return []; }
        var points = new List<(Vector3 P, int Bone)>();
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase)) points.AddRange(PointsCached(path, body.BoneCount));
        float hip = 0.5f * (body.BindPosition[lt].Y + body.BindPosition[rt].Y), tall = body.BindPosition[neck].Y - hip;
        if (!(tall > 0.5f && tall < 100f)) { why = "no trunk"; return []; }
        var caps = new List<LeafBoneCap>(); var notes = new List<string>();
        float r = 0.2f * tall, slab = tall / 6f;
        (string Name, int Bone, float At, float Slab)[] bars = [("seat", trunk[0]!.Value, 0f, slab), ("belt", trunk[0]!.Value, tall / 6f, 0.5f * slab), ("loins", trunk[1]!.Value, tall / 3f, slab), ("back", trunk[3]!.Value, tall * 2f / 3f, slab)];
        for (int k = 0; k < bars.Length; k++)
        {
            float y = hip + bars[k].At, within = bars[k].Slab;
            var at = points.Where(p => MathF.Abs(p.P.Y - y) <= within && p.P.Z < 0 && (trunk.Contains(p.Bone) || p.Bone == lt || p.Bone == rt)).Select(p => p.P).ToArray();
            if (at.Length < MinVertices) { notes.Add($"{bars[k].Name}: {at.Length} vertices"); continue; }
            float deep = Part(at.Select(p => -p.Z), 0.95f), half = Part(at.Select(p => MathF.Abs(p.X)), 0.9f);
            if (!(deep <= MaxDepth * tall)) { notes.Add($"{bars[k].Name}: {deep.ToString("0.0", inv)} deep"); continue; }
            float x = MathF.Max(0.01f, 0.7f * half - 0.3f * r), z = -(deep - r);
            caps.Add(Cap(bars[k].Bone, new(-x, y, z), new(x, y, z), r)); notes.Add($"{bars[k].Name} {deep.ToString("0.00", inv)}");
        }
        foreach (var (bone, end, name) in ((int, int, string)[])[(lt, lc, "left thigh"), (rt, rc, "right thigh")])
        {
            Vector3 a = body.BindPosition[bone], b = body.BindPosition[end], ab = b - a; float l2 = ab.LengthSquared(), rl = 0.7f * r;
            var mine = l2 > 1e-4f ? points.Where(p => p.Bone == bone).Select(p => (p.P, T: Vector3.Dot(p.P - a, ab) / l2)).Where(p => p.T is > 0.05f and < 1f && p.P.Z < a.Z + ab.Z * p.T).ToArray() : [];
            Vector3? End(float lo, float hi, float t)
            {
                var part = mine.Where(p => p.T >= lo && p.T < hi).ToArray(); if (part.Length < MinVertices) return null;
                var on = a + ab * t; float deep = Part(part.Select(p => a.Z + ab.Z * p.T - p.P.Z), 0.95f);
                return deep <= MaxDepth * tall ? new(on.X, on.Y, on.Z - (deep - rl)) : null;
            }
            if (End(0.05f, 0.45f, 0.25f) is { } top && End(0.45f, 1f, 0.75f) is { } low) caps.Add(Cap(bone, top, low + (low - top) * 0.3f, rl));
            else notes.Add(name + ": too few vertices");
            // Wide trousers and armour skirts stand out beside the leg too: a second bar along the outer side, as deep as the clothes are there.
            float side = MathF.Sign(a.X), wide = mine.Length < MinVertices ? 0f : Part(mine.Select(p => side * (p.P.X - (a.X + ab.X * p.T))), 0.9f);
            if (!(wide > rl)) continue;
            Vector3? Outer(float lo, float hi, float t)
            {
                var part = mine.Where(p => p.T >= lo && p.T < hi && side * (p.P.X - (a.X + ab.X * p.T)) > 0.5f * wide).ToArray(); if (part.Length < MinVertices) return null;
                var on = a + ab * t; float deep = Part(part.Select(p => a.Z + ab.Z * p.T - p.P.Z), 0.9f), ro = 0.7f * rl;
                return deep <= MaxDepth * tall && wide <= MaxDepth * tall ? new(on.X + side * (wide - ro), on.Y, on.Z - (deep - ro)) : null;
            }
            if (Outer(0.05f, 0.5f, 0.25f) is { } otop && Outer(0.4f, 1f, 0.75f) is { } olow)
            {
                caps.Add(Cap(bone, otop, olow + (olow - otop) * 0.3f, 0.7f * rl)); notes.Add($"{name} {wide.ToString("0.00", inv)} wide");
            }
        }
        why = string.Join(", ", notes);
        return [.. caps];
    }

    static float Part(IEnumerable<float> v, float q) { var s = v.Order().ToArray(); return s[(int)(q * (s.Length - 1))]; }

    /// <summary>Cached points for an on-disk mesh only: OnDisk is checked BEFORE s_points so unique run-time mesh names never enter the cache.</summary>
    internal static (Vector3 P, int Bone)[] PointsCached(string path, int boneCount)
    {
        if (RunTimeMesh.OnDisk(path) is null) return Points(path);   // uncached; Points returns [] for non-disk paths
        var key = (Path: path, BoneCount: boneCount);
        if (s_points.TryGetValue(key, out var hit)) return hit;
        return s_points.GetOrAdd(key, static k => Points(k.Path));
    }

    static (Vector3, int)[] Points(string path)
    {
        if (RunTimeMesh.OnDisk(path) is null) return [];
        try
        {
            var to = new List<(Vector3, int)>();
            foreach (var (pos, asg) in ClothDecide.Blocks(OgreMeshReader.Read(File.ReadAllBytes(path))))
            {
                var w = new float[pos.Length]; var bone = new int[pos.Length]; Array.Fill(bone, -1);
                foreach (var a in asg) if (a.VertexIndex < w.Length && a.Weight > w[a.VertexIndex]) (w[a.VertexIndex], bone[a.VertexIndex]) = (a.Weight, a.BoneIndex);
                for (int v = 0; v < pos.Length; v++) if (bone[v] >= 0 && float.IsFinite(pos[v].LengthSquared())) to.Add((pos[v], bone[v]));
            }
            return [.. to];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or IndexOutOfRangeException or EndOfStreamException) { return []; }
    }

    static unsafe LeafBoneCap Cap(int bone, Vector3 a, Vector3 b, float r)
    {
        var cap = new LeafBoneCap { Size = (uint)sizeof(LeafBoneCap), Bone = bone, R = r, Kind = LeafCore.BoneCapClothes };
        cap.A[0] = a.X; cap.A[1] = a.Y; cap.A[2] = a.Z; cap.B[0] = b.X; cap.B[1] = b.Y; cap.B[2] = b.Z;
        return cap;
    }
}
