// LEAF for Meitou: how a flag is drawn (2026-12-23). Author: PZA. GPLv3 or later.
// Meitou moves whole meshes, it does not bend them. So each triangle of the cloth is its own small mesh with its own piece of the picture, and
// any triangle can be laid exactly on any other by one matrix: the cloth bends with no gap between the pieces.
// The mesh: (0,0) (1,0) (0,1), a face on each side (z = +-0.5, the matrix makes that a few millimetres), so culling and lighting are right from both.
using System.Globalization;
using System.Numerics;
using PZA.LEAF.Meitou.Ropes;

namespace PZA.LEAF.Meitou.Flags;

public static class FlagMesh
{
    /// <summary>The cloth's thickness, world units (5 mm).</summary>
    public const float Thick = 0.05f;

    public static int Count(FlagShape s) => s.Cols * s.Rows * 2;

    /// <summary>The picture's place for column c, row r (row 0 on top). A mirrored picture is half an emblem: it runs out from the middle to both edges.</summary>
    public static Vector2 Uv(FlagDef d, FlagShape s, int row, int col)
    {
        float a = (float)col / s.Cols;
        if (d.Mirror) a = MathF.Abs(2 * a - 1);
        return new(d.U0 + (d.U1 - d.U0) * a, d.V0 + (d.V1 - d.V0) * row / s.Rows);
    }

    /// <summary>The grid corners (a, b, c) of triangle <paramref name="t"/>: b is the neighbour across the width, c the one along the height.</summary>
    public static ((int R, int C) A, (int R, int C) B, (int R, int C) C) Corners(FlagShape s, int t)
    {
        int cell = t / 2, r = cell / s.Cols, c = cell % s.Cols;
        return (t & 1) == 0 ? ((r, c), (r, c + 1), (r + 1, c)) : ((r + 1, c + 1), (r + 1, c), (r, c + 1));
    }

    public static RopeMesh.Geometry Triangle(FlagDef d, FlagShape s, int t)
    {
        var (a, b, c) = Corners(s, t);
        Vector2 ua = Uv(d, s, a.R, a.C), ub = Uv(d, s, b.R, b.C), uc = Uv(d, s, c.R, c.C);
        Vector3 F(float x, float y, float z) => new(x, y, z);
        return new([F(0, 0, .5f), F(1, 0, .5f), F(0, 1, .5f), F(0, 0, -.5f), F(1, 0, -.5f), F(0, 1, -.5f)],
            [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, -Vector3.UnitZ, -Vector3.UnitZ, -Vector3.UnitZ], [ua, ub, uc, ua, ub, uc], [0, 1, 2, 3, 5, 4], d.Material);
    }

    /// <summary>Writes the flag's triangles (once; a file with the same bytes is kept). Their full paths, in triangle order.</summary>
    public static string[] Ensure(string dir, FlagDef d, FlagShape s)
    {
        Directory.CreateDirectory(dir);
        var paths = new string[Count(s)];
        string stem = "leaf_flag_" + string.Concat(d.Building.Select(ch => char.IsAsciiLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : '_'));
        for (int t = 0; t < paths.Length; t++)
        {
            var bytes = RopeMesh.Write(Triangle(d, s, t));
            paths[t] = Path.Combine(dir, stem + "_" + t.ToString("000", CultureInfo.InvariantCulture) + ".mesh");
            if (!File.Exists(paths[t]) || !File.ReadAllBytes(paths[t]).AsSpan().SequenceEqual(bytes)) File.WriteAllBytes(paths[t], bytes);
        }
        return paths;
    }

    /// <summary>Where each triangle goes: the matrix that lays (0,0) (1,0) (0,1) on its three points. z does not move the flat piece, but Meitou
    /// lights it by z (the normal is the matrix times (0,0,1)): it is the mean of the cloth's smooth normals at the three corners, so the light
    /// runs over the cloth instead of jumping at every triangle (seen headless 2026-12-23: a plain red flag came out patchy).</summary>
    public static void Matrices(ReadOnlySpan<Vector3> pts, FlagShape s, Vector3 origin, Span<Matrix4x4> into)
    {
        int nc = s.Cols + 1, n = nc * (s.Rows + 1);
        Span<Vector3> smooth = n <= 1024 ? stackalloc Vector3[n] : new Vector3[n];
        smooth.Clear();
        for (int t = 0; t < Count(s); t++)
        {
            var (ia, ib, ic) = Corners(s, t);
            int a = ia.R * nc + ia.C, b = ib.R * nc + ib.C, c = ic.R * nc + ic.C;
            var face = Vector3.Cross(pts[b] - pts[a], pts[c] - pts[a]);   // as long as twice the area: big pieces count for more
            smooth[a] += face; smooth[b] += face; smooth[c] += face;
        }
        for (int i = 0; i < n; i++) smooth[i] = Unit(smooth[i]);
        for (int t = 0; t < Count(s); t++)
        {
            var (ia, ib, ic) = Corners(s, t);
            int ja = ia.R * nc + ia.C, jb = ib.R * nc + ib.C, jc = ic.R * nc + ic.C;
            Vector3 a = pts[ja], x = pts[jb] - a, y = pts[jc] - a, face = Unit(Vector3.Cross(x, y));
            Vector3 z = Unit(smooth[ja] + smooth[jb] + smooth[jc]);
            if (Vector3.Dot(z, face) < 0.2f) z = face;   // a sharp fold: its own face, never the far side's light
            if (z == Vector3.Zero) z = Vector3.UnitY;    // folded flat on itself: nothing to see, but the matrix stays usable
            z *= Thick;
            var o = origin + a;
            into[t] = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, o.X, o.Y, o.Z, 1);
        }
    }

    static Vector3 Unit(Vector3 v) => v.Length() is > 1e-6f and var l && float.IsFinite(l) ? v / l : Vector3.Zero;
}
