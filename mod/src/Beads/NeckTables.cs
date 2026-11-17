// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// WP-F: the Prayer necklace's tables (NecklaceShape.h BIND / W / SKIN_BONES / SPACING), read from leafcore once (never a C# copy of the numbers):
// the strand's bind spots (BeadSpecs) and the skinned home spots BeadChar hands leaf_beads_step.
using System.Numerics;
using PZA.LEAF.Meitou.Native;
using static PZA.LEAF.Meitou.Beads.BeadConst;

namespace PZA.LEAF.Meitou.Beads;

/// <summary>The necklace's tables, read from leafcore once (never a C# copy of NecklaceShape.h's numbers).</summary>
public static unsafe class NeckTables
{
    public static readonly float Spacing, SpineLen;
    public static readonly Vector3[] Bind = new Vector3[NeckN];
    public static readonly float[,] W = new float[NeckN, 4];
    public static readonly string[] SkinBones = new string[4];
    static NeckTables()
    {
        float sp, sl; float* bind = stackalloc float[3 * NeckN]; float* w = stackalloc float[4 * NeckN];
        LeafCore.leaf_necklace_tables(&sp, &sl, null, bind, w);
        Spacing = sp; SpineLen = sl;
        for (int i = 0; i < NeckN; i++) { Bind[i] = new(bind[3 * i], bind[3 * i + 1], bind[3 * i + 2]); for (int k = 0; k < 4; k++) W[i, k] = w[4 * i + k]; }
        for (int k = 0; k < 4; k++) SkinBones[k] = LeafCore.Str(LeafCore.leaf_necklace_skin_bone(k));
    }
    public static float SpacingFor(Vector3[] t)
    {
        float* p = stackalloc float[3 * NeckN];
        for (int i = 0; i < NeckN; i++) { p[3 * i] = t[i].X; p[3 * i + 1] = t[i].Y; p[3 * i + 2] = t[i].Z; }
        return LeafCore.leaf_necklace_spacing_for(p);
    }
}
