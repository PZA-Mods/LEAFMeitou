// LEAF for Meitou: the rope and chain meshes LEAF makes itself, and where each piece goes (2026-12-04). Author: PZA. GPLv3 or later.
// Two static meshes, written once into <mod>\cache\meitou\ropes as Ogre MeshSerializer_v1.8 files (the format Meitou reads, OgreMeshReader):
//   leaf_rope_seg.mesh    a unit tube: radius 1, z from -0.5 to 0.5, 8 sides, capped (drawn scaled (r, r, length) along each piece)
//   leaf_chain_link.mesh  a stadium-shaped link: outer length 1 along z, width 0.62, wire radius 0.09 (drawn at a fixed size, never stretched)
// Layout (pure): rope pieces follow a Catmull-Rom curve through the solver's joints, 2 pieces per link, each a touch longer than its gap so the
// joints close; chain links sit at equal arc-length steps of the pitch along the same curve, every other one rolled 90 degrees.
using System.Numerics;
using System.Text;

namespace PZA.LEAF.Meitou.Ropes;

public static class RopeMesh
{
    public const string RopeFile = "leaf_rope_seg.mesh", ChainFile = "leaf_chain_link.mesh";
    public const int RopeSides = 8, MaxPieces = 96;
    public const float LinkWidth = 0.62f, LinkWire = 0.09f;
    /// <summary>The thickest rope / biggest link drawn (1 m) and the longest piece or chain (a rope is never 4 km long).</summary>
    public const float MaxSize = 10f, MaxSpan = 4000f;

    // ---------------------------------------------------------------- geometry
    public sealed record Geometry(Vector3[] Pos, Vector3[] Normal, Vector2[] Uv, ushort[] Index, string Material);

    /// <summary>The unit rope tube.</summary>
    public static Geometry Tube(int sides = RopeSides)
    {
        sides = Math.Clamp(sides, 3, 64);
        var p = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>(); var idx = new List<ushort>();
        for (int ring = 0; ring < 2; ring++)
            for (int k = 0; k <= sides; k++)
            {
                float a = 2 * MathF.PI * k / sides;
                var n = new Vector3(MathF.Cos(a), MathF.Sin(a), 0);
                p.Add(n + new Vector3(0, 0, ring == 0 ? -0.5f : 0.5f)); nrm.Add(n); uv.Add(new Vector2((float)k / sides, ring * 2f));
            }
        for (int k = 0; k < sides; k++)
        {
            ushort a0 = (ushort)k, a1 = (ushort)(k + 1), b0 = (ushort)(k + sides + 1), b1 = (ushort)(k + sides + 2);
            idx.AddRange([a0, a1, b1, a0, b1, b0]);
        }
        foreach (int end in new[] { -1, 1 })
        {
            ushort c = (ushort)p.Count;
            p.Add(new Vector3(0, 0, 0.5f * end)); nrm.Add(new Vector3(0, 0, end)); uv.Add(new Vector2(0.5f, 0.5f));
            for (int k = 0; k < sides; k++)
            {
                float a = 2 * MathF.PI * k / sides;
                p.Add(new Vector3(MathF.Cos(a), MathF.Sin(a), 0.5f * end)); nrm.Add(new Vector3(0, 0, end));
                uv.Add(new Vector2(0.5f + 0.5f * MathF.Cos(a), 0.5f + 0.5f * MathF.Sin(a)));
            }
            for (int k = 0; k < sides; k++)
            {
                ushort i0 = (ushort)(c + 1 + k), i1 = (ushort)(c + 1 + (k + 1) % sides);
                if (end > 0) idx.AddRange([c, i0, i1]); else idx.AddRange([c, i1, i0]);
            }
        }
        return new Geometry([.. p], [.. nrm], [.. uv], [.. idx], "leaf_rope");
    }

    /// <summary>The chain link: a wire of radius <see cref="LinkWire"/> swept along a stadium in the x-z plane, outer size 1 x <see cref="LinkWidth"/>.</summary>
    public static Geometry Link(int along = 20, int around = 6)
    {
        along = Math.Clamp(along, 8, 64) & ~1; around = Math.Clamp(around, 3, 16);
        float w = LinkWire, rx = LinkWidth / 2 - w, half = 0.5f - w - rx;   // bend radius, half of the straight part
        float perim = 2 * MathF.PI * rx + 4 * half;
        Vector3 Centre(float s, out Vector3 tangent)
        {
            // s in [0, perim): right straight (+x), top bend, left straight, bottom bend
            float t = s;
            if (t < 2 * half) { tangent = new(0, 0, 1); return new(rx, 0, -half + t); }
            t -= 2 * half;
            if (t < MathF.PI * rx) { float a = t / rx; tangent = new(-MathF.Sin(a), 0, MathF.Cos(a)); return new(rx * MathF.Cos(a), 0, half + rx * MathF.Sin(a)); }
            t -= MathF.PI * rx;
            if (t < 2 * half) { tangent = new(0, 0, -1); return new(-rx, 0, half - t); }
            t -= 2 * half;
            { float a = MathF.PI + t / rx; tangent = new(-MathF.Sin(a), 0, MathF.Cos(a)); return new(rx * MathF.Cos(a), 0, -half + rx * MathF.Sin(a)); }
        }
        var p = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>(); var idx = new List<ushort>();
        for (int i = 0; i < along; i++)
        {
            var c = Centre(perim * i / along, out _);
            // outward in the link's plane: sideways on the straights, away from the bend's centre on the bends
            var outward = MathF.Abs(c.Z) <= half + 1e-5f ? new Vector3(MathF.Sign(c.X), 0, 0)
                                                         : Vector3.Normalize(c - new Vector3(0, 0, MathF.Sign(c.Z) * half));
            for (int k = 0; k < around; k++)
            {
                float a = 2 * MathF.PI * k / around;
                var n = MathF.Cos(a) * outward + MathF.Sin(a) * Vector3.UnitY;
                p.Add(c + w * n); nrm.Add(n); uv.Add(new Vector2((float)i / along, (float)k / around));
            }
        }
        for (int i = 0; i < along; i++)
            for (int k = 0; k < around; k++)
            {
                ushort a0 = (ushort)(i * around + k), a1 = (ushort)(i * around + (k + 1) % around);
                ushort b0 = (ushort)((i + 1) % along * around + k), b1 = (ushort)((i + 1) % along * around + (k + 1) % around);
                idx.AddRange([a0, b0, b1, a0, b1, a1]);
            }
        return new Geometry([.. p], [.. nrm], [.. uv], [.. idx], "leaf_chain");
    }

    // ---------------------------------------------------------------- the Ogre file (MeshSerializer_v1.8: one submesh, own geometry)
    const ushort Header = 0x1000, MMesh = 0x3000, MSubMesh = 0x4000, MSubMeshOp = 0x4010, MGeometry = 0x5000, MDecl = 0x5100,
                 MElement = 0x5110, MBuffer = 0x5200, MBufferData = 0x5210, MBounds = 0x9000;

    public static byte[] Write(Geometry g)
    {
        int nv = g.Pos.Length;
        if (nv == 0 || nv > ushort.MaxValue || g.Normal.Length != nv || g.Uv.Length != nv || g.Index.Length % 3 != 0) throw new ArgumentException("bad geometry");
        foreach (var i in g.Index) if (i >= nv) throw new ArgumentException("index past the vertices");
        using var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(Header); w.Write(Encoding.ASCII.GetBytes("[MeshSerializer_v1.8]\n"));
        Chunk(w, MMesh, b =>
        {
            b.Write((byte)0);   // not skeletally animated
            Chunk(b, MSubMesh, s =>
            {
                s.Write(Encoding.ASCII.GetBytes(g.Material + "\n"));
                s.Write((byte)0);                       // own vertices
                s.Write((uint)g.Index.Length); s.Write((byte)0);   // 16-bit
                foreach (var i in g.Index) s.Write(i);
                Chunk(s, MGeometry, gg =>
                {
                    gg.Write((uint)nv);
                    Chunk(gg, MDecl, d =>
                    {
                        // source, type (2 = float3, 1 = float2), semantic (1 position, 4 normal, 7 uv), offset, index
                        Chunk(d, MElement, e => { e.Write((ushort)0); e.Write((ushort)2); e.Write((ushort)1); e.Write((ushort)0); e.Write((ushort)0); });
                        Chunk(d, MElement, e => { e.Write((ushort)0); e.Write((ushort)2); e.Write((ushort)4); e.Write((ushort)12); e.Write((ushort)0); });
                        Chunk(d, MElement, e => { e.Write((ushort)0); e.Write((ushort)1); e.Write((ushort)7); e.Write((ushort)24); e.Write((ushort)0); });
                    });
                    Chunk(gg, MBuffer, vb =>
                    {
                        vb.Write((ushort)0); vb.Write((ushort)32);
                        Chunk(vb, MBufferData, data =>
                        {
                            for (int v = 0; v < nv; v++)
                            {
                                data.Write(g.Pos[v].X); data.Write(g.Pos[v].Y); data.Write(g.Pos[v].Z);
                                data.Write(g.Normal[v].X); data.Write(g.Normal[v].Y); data.Write(g.Normal[v].Z);
                                data.Write(g.Uv[v].X); data.Write(g.Uv[v].Y);
                            }
                        });
                    });
                });
                Chunk(s, MSubMeshOp, o => o.Write((ushort)4));   // triangle list
            });
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var q in g.Pos) { lo = Vector3.Min(lo, q); hi = Vector3.Max(hi, q); }
            float rad = 0; foreach (var q in g.Pos) rad = MathF.Max(rad, q.Length());
            Chunk(b, MBounds, bb => { bb.Write(lo.X); bb.Write(lo.Y); bb.Write(lo.Z); bb.Write(hi.X); bb.Write(hi.Y); bb.Write(hi.Z); bb.Write(rad); });
        });
        return ms.ToArray();
    }

    static void Chunk(BinaryWriter w, ushort id, Action<BinaryWriter> body)
    {
        using var inner = new MemoryStream();
        using (var iw = new BinaryWriter(inner, Encoding.ASCII, leaveOpen: true)) body(iw);
        w.Write(id); w.Write((uint)(6 + inner.Length)); w.Write(inner.ToArray());
    }

    /// <summary>Writes both meshes into <paramref name="dir"/> (once; an existing file with the same bytes is kept). The two full paths.</summary>
    public static (string Rope, string Chain) Ensure(string dir)
    {
        Directory.CreateDirectory(dir);
        string Put(string name, byte[] bytes)
        {
            var path = Path.Combine(dir, name);
            if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) File.WriteAllBytes(path, bytes);
            return path;
        }
        return (Put(RopeFile, Write(Tube())), Put(ChainFile, Write(Link())));
    }

    // ---------------------------------------------------------------- layout
    /// <summary>A point on the centripetal-free (uniform) Catmull-Rom curve through the joints, segment i at u in [0,1]; ends clamped.</summary>
    static Vector3 Curve(ReadOnlySpan<Vector3> p, int i, float u)
    {
        int n = p.Length - 1;
        Vector3 p0 = p[Math.Max(i - 1, 0)], p1 = p[i], p2 = p[Math.Min(i + 1, n)], p3 = p[Math.Min(i + 2, n)];
        float u2 = u * u, u3 = u2 * u;
        return 0.5f * (2 * p1 + (p2 - p0) * u + (2 * p0 - 5 * p1 + 4 * p2 - p3) * u2 + (3 * p1 - p0 - 3 * p2 + p3) * u3);
    }

    /// <summary>The curve resampled: <paramref name="per"/> points per joint gap, the joints themselves included.</summary>
    public static Vector3[] Smooth(ReadOnlySpan<Vector3> joints, int per = 2)
    {
        if (joints.Length < 2) return joints.ToArray();
        per = Math.Clamp(per, 1, 8);
        int n = joints.Length - 1;
        var r = new Vector3[n * per + 1];
        for (int i = 0; i < n; i++)
            for (int k = 0; k < per; k++) r[i * per + k] = Curve(joints, i, (float)k / per);
        r[^1] = joints[n];
        return r;
    }

    /// <summary>The turn taking +z to <paramref name="dir"/> (unit), with +x kept as level as it can be; <paramref name="roll"/> turns it about z.</summary>
    public static Quaternion Facing(Vector3 dir, float roll = 0)
    {
        Vector3 z = dir;
        Vector3 up = MathF.Abs(z.Y) > 0.98f ? Vector3.UnitX : Vector3.UnitY;
        Vector3 x = Vector3.Normalize(Vector3.Cross(up, z)), y = Vector3.Cross(z, x);
        var m = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        var q = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
        return roll == 0 ? q : Quaternion.Normalize(q * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, roll));
    }

    static bool Fin(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    /// <summary>
    /// Rope pieces for the tube: one per curve step, scaled (r, r, step + r) so the joints overlap, at most <see cref="MaxPieces"/>.
    /// Skips zero-length or non-finite steps.
    /// </summary>
    public static int RopePieces(ReadOnlySpan<Vector3> joints, float radius, List<Matrix4x4> into)
    {
        int start = into.Count;
        if (joints.Length < 2 || !(radius > 0) || !(radius <= MaxSize)) return 0;
        int per = joints.Length > 24 ? 1 : 2;
        var c = Smooth(joints, per);
        for (int i = 0; i + 1 < c.Length && into.Count - start < MaxPieces; i++)
        {
            Vector3 a = c[i], b = c[i + 1], e = b - a;
            float len = e.Length();
            if (!(len > 1e-5f) || !float.IsFinite(len) || len > MaxSpan || !Fin(a) || !Fin(b)) continue;
            var q = Facing(e / len);
            into.Add(Matrix4x4.CreateScale(radius, radius, len + radius) * Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation((a + b) * 0.5f));
        }
        return into.Count - start;
    }

    /// <summary>
    /// Chain links along the curve at arc-length steps of <paramref name="pitch"/> (a link's inner length: each link overlaps the next by its
    /// wire), sized <paramref name="size"/> (outer length), every other rolled 90 degrees; at most <see cref="MaxPieces"/>.
    /// </summary>
    public static int ChainPieces(ReadOnlySpan<Vector3> joints, float size, List<Matrix4x4> into)
    {
        int start = into.Count;
        if (joints.Length < 2 || !(size > 0) || !(size <= MaxSize)) return 0;
        var c = Smooth(joints, 3);
        var cum = new float[c.Length];
        for (int i = 1; i < c.Length; i++)
        {
            float d = Vector3.Distance(c[i - 1], c[i]);
            cum[i] = cum[i - 1] + (float.IsFinite(d) ? d : 0);
        }
        float total = cum[^1];
        float pitch = size * (1 - 2 * LinkWire);   // centre to centre: one link's inside length
        if (!(total > 0) || !(total <= MaxSpan)) return 0;
        int links = Math.Clamp((int)MathF.Round(total / pitch), 1, MaxPieces);
        float step = total / links;
        int seg = 0;
        for (int k = 0; k < links; k++)
        {
            float s = (k + 0.5f) * step;
            while (seg + 2 < c.Length && cum[seg + 1] < s) seg++;
            float span = cum[seg + 1] - cum[seg];
            float u = span > 1e-6f ? (s - cum[seg]) / span : 0;
            Vector3 at = Vector3.Lerp(c[seg], c[seg + 1], u), e = c[seg + 1] - c[seg];
            float len = e.Length();
            if (!(len > 1e-6f) || !float.IsFinite(len) || !Fin(at)) continue;
            var q = Facing(e / len, (k & 1) == 1 ? MathF.PI / 2 : 0);
            into.Add(Matrix4x4.CreateScale(size) * Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(at));
        }
        return into.Count - start;
    }
}
