// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Falsifier F-b (port plan section 3): at rest the poncho LEAF draws (the rig mesh skinned with LEAF's palette) must sit within 0.05 units of the
// worn mesh skinned with the body's palette. The rig mesh is the worn mesh with new weights (leafcore's MeshWriter), so the two have the same
// vertex blocks; each vertex is skinned on the CPU the way Ogre / Meitou skin it (sum of weight x skin matrix x bind position), weights normalised.
using System.Numerics;
using Meitou.Data.Ogre;

namespace PZA.LEAF.Meitou.Cloth;

public sealed class FbMesh
{
    /// <summary>Bind positions per vertex block (the shared block first if any, then each submesh's own), flattened.</summary>
    public required Vector3[] Pos;
    /// <summary>Up to 4 (bone, weight) per vertex; weight 0 = unused.</summary>
    public required int[] Bone;
    public required float[] Weight;
    public required string Layout;   // block sizes, for the comparability check

    public static FbMesh From(OgreMesh m)
    {
        var pos = new List<Vector3>();
        var bone = new List<int>(); var weight = new List<float>();
        var layout = new List<string>();
        void Block(OgreVertexData? vd, List<OgreBoneAssignment> asg)
        {
            var p = vd?.ReadPositions();
            if (p is null) return;
            int start = pos.Count;
            pos.AddRange(p);
            for (int i = 0; i < p.Length * 4; i++) { bone.Add(0); weight.Add(0); }
            var fill = new int[p.Length];
            foreach (var a in asg)
            {
                if (a.VertexIndex >= p.Length) continue;
                int v = (int)a.VertexIndex;
                if (fill[v] >= 4) continue;
                int k = (start + v) * 4 + fill[v]++;
                bone[k] = a.BoneIndex; weight[k] = a.Weight;
            }
            layout.Add(p.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        Block(m.SharedVertexData, m.BoneAssignments);
        foreach (var s in m.SubMeshes)
            if (!s.UseSharedVertices) Block(s.VertexData, s.BoneAssignments);
        var w = weight.ToArray();
        for (int v = 0; v < pos.Count; v++)
        {
            float sum = w[v * 4] + w[v * 4 + 1] + w[v * 4 + 2] + w[v * 4 + 3];
            if (sum > 0) for (int k = 0; k < 4; k++) w[v * 4 + k] /= sum;
        }
        return new FbMesh { Pos = [.. pos], Bone = [.. bone], Weight = w, Layout = string.Join("+", layout) };
    }

    /// <summary>Share of vertices with any weight on a bone >= <paramref name="nb"/> (cloth), share mostly (>= 50%) cloth, mean cloth share.</summary>
    public (float Any, float Mostly, float Mean) Coverage(int nb)
    {
        int any = 0, mostly = 0; double sum = 0;
        for (int v = 0; v < Pos.Length; v++)
        {
            float c = 0;
            for (int k = 0; k < 4; k++) if (Weight[v * 4 + k] > 0 && Bone[v * 4 + k] >= nb) c += Weight[v * 4 + k];
            if (c > 0) any++;
            if (c >= 0.5f) mostly++;
            sum += c;
        }
        float n = Math.Max(1, Pos.Length);
        return (any / n, mostly / n, (float)(sum / n));
    }

    Vector3 Skin(int v, ReadOnlySpan<Matrix4x4> bones)
    {
        var p = Pos[v];
        Vector3 r = Vector3.Zero; float used = 0;
        for (int k = 0; k < 4; k++)
        {
            float w = Weight[v * 4 + k];
            if (w <= 0) continue;
            int b = Bone[v * 4 + k];
            if (b >= bones.Length) continue;
            r += w * Vector3.Transform(p, bones[b]);
            used += w;
        }
        return used > 0 ? r / used : p;
    }

    /// <summary>Max and mean distance between this mesh skinned with <paramref name="mine"/> and <paramref name="other"/> skinned with
    /// <paramref name="theirs"/>; null when the vertex blocks differ.</summary>
    public (float Max, float Mean, int Verts)? Compare(ReadOnlySpan<Matrix4x4> mine, FbMesh other, ReadOnlySpan<Matrix4x4> theirs)
    {
        if (other.Layout != Layout || other.Pos.Length != Pos.Length) return null;
        float max = 0; double sum = 0;
        for (int v = 0; v < Pos.Length; v++)
        {
            float d = Vector3.Distance(Skin(v, mine), other.Skin(v, theirs));
            if (!float.IsFinite(d)) d = float.MaxValue;
            max = MathF.Max(max, d); sum += d;
        }
        return (max, Pos.Length == 0 ? 0 : (float)(sum / Pos.Length), Pos.Length);
    }

    /// <summary>The same distance, split by THIS mesh's vertices: "body" ones carry no weight on a bone &gt;= <paramref name="clothFrom"/> (they must
    /// match the worn mesh in any pose: same body weights), "cloth" ones carry some (posed, they differ by design: the worn mesh's leg / hip
    /// weights are replaced by cloth bones resting on their anchors). Null when the vertex blocks differ.</summary>
    public ((float Max, float Mean, int Verts) Body, (float Max, float Mean, int Verts) Cloth)? CompareSplit(ReadOnlySpan<Matrix4x4> mine, FbMesh other,
        ReadOnlySpan<Matrix4x4> theirs, int clothFrom)
    {
        if (other.Layout != Layout || other.Pos.Length != Pos.Length) return null;
        float bMax = 0, cMax = 0; double bSum = 0, cSum = 0; int bN = 0, cN = 0;
        for (int v = 0; v < Pos.Length; v++)
        {
            bool cloth = false;
            for (int k = 0; k < 4; k++) if (Weight[v * 4 + k] > 0 && Bone[v * 4 + k] >= clothFrom) { cloth = true; break; }
            float d = Vector3.Distance(Skin(v, mine), other.Skin(v, theirs));
            if (!float.IsFinite(d)) d = float.MaxValue;
            if (cloth) { cMax = MathF.Max(cMax, d); cSum += d; cN++; }
            else { bMax = MathF.Max(bMax, d); bSum += d; bN++; }
        }
        return ((bMax, bN == 0 ? 0 : (float)(bSum / bN), bN), (cMax, cN == 0 ? 0 : (float)(cSum / cN), cN));
    }
}
