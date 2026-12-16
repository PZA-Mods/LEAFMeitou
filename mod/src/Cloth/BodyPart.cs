// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Body part, test step 2 (2026-12-12): a physics body part on the human male, built by LEAF itself (our own model, made in code: no asset
// from any other mod). It rides the body-extras route (BodyExtras.cs): its vertices are appended to submesh 0 of LEAF's body copy, so it
// draws with the character's own skin material; its texture coordinates sample bare belly skin of the same texture (skin tone and
// variants follow). Two bones of ours under Bip01 Pelvis, LEAF_part_tip and LEAF_part_sac, carry it; the chest spring (leafcore ABI 2,
// the glute route) moves them every drawn frame.
//   Test setting, Off by default; a size (Small / Medium / Large). The part implies the bare body (NudeBody.cs). A worn mesh in front of the
//   crotch keeps the part off for that look (a first coverage rule; the garment print is step 3, the censor step 5).
//   Not yet: the body's shape morphs (poses) do not move the part; the mesh's LOD levels do not carry it (it is not drawn at LOD distance).
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Data.Ogre;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

public static class PartConfig
{
    public const string Off = "Off", Small = "Small", Medium = "Medium", Large = "Large";
    public static readonly string[] Sizes = [Off, Small, Medium, Large];
    static volatile string s_size = Off;
    /// <summary>Censor (user 2026-12-12, "like Rust"): Pixel block (default) or Off. The part shows uncensored only once the player turns this
    /// Off themselves.</summary>
    public const string PixelBlock = "Pixel block", CensorOff = "Off";
    public static readonly string[] Censors = [PixelBlock, CensorOff];
    static volatile bool s_censor = true;
    public static bool Censored => s_censor;
    public static void SetCensor(string? censor) => s_censor = censor != CensorOff;   // anything but an explicit Off censors
    public static string Size => s_size;
    public static bool On => s_size != Off;
    /// <summary>The model's scale for a size (0: Off).</summary>
    public static float Scale(string size) => size switch { Small => 0.8f, Medium => 1.0f, Large => 1.25f, _ => 0f };
    public static float Scale() => Scale(s_size);
    public static void Set(string? size) => s_size = size is Small or Medium or Large ? size : Off;

    /// <summary>The spring (the chest spring's parameters), caps scaled with the size.</summary>
    public static LeafChestParams Params(float scale)
    {
        float s = Math.Clamp(scale, 0.5f, 1.5f);
        return new LeafChestParams { Size = (uint)Unsafe.SizeOf<LeafChestParams>(), Hz = 2.8f, Damp = 0.22f, Gain = 1.3f,
            MaxUp = 0.20f * s, MaxSide = 0.22f * s, MaxIn = 0.12f * s, SideGain = 0.30f, InGain = 0.30f };
    }
}

/// <summary>The part's geometry in model space (human male bind pose): positions, normals, texture coordinates, tangents, triangles, and
/// each vertex's shares on Pelvis / the tip bone / the sac bone (they add up to 1).</summary>
public sealed class PartGeometry
{
    public readonly List<Vector3> Pos = [], Nrm = [], Tan = [];
    public readonly List<Vector2> Uv = [];
    public readonly List<(float Pelvis, float Tip, float Sac)> W = [];
    public readonly List<int> Tris = [];
    public Vector3 Root, Tip, Sac;
    /// <summary>For the outward test: each vertex's spine point (the axis it was built around).</summary>
    public readonly List<Vector3> Axis = [];
    public int Count => Pos.Count;
}

public static class PartModel
{
    /// <summary>The model's version: part of the body copy's cache key.</summary>
    public const int Version = 3;   // 2: the censored form; 3: the darker skin patch
    /// <summary>Where the part leaves the body (human male, model units, +Z front): the front surface at y 9.1 is at z 0.35 (ray cast on
    /// human_male.mesh, 2026-12-12).</summary>
    public static readonly Vector3 HumanMaleRoot = new(0f, 9.12f, 0.36f);
    public const int Around = 12;
    // bare lower-belly skin beside the navel (u 0.458 - 0.472, v 0.352 - 0.366; the navel is at u 0.42, v 0.359; the painted briefs start
    // at v 0.381). 2026-12-12: about 6 % darker than the upper belly the part sampled first (texture means 191 / 127 / 98 against
    // 200 / 140 / 109): the part faces the light while the crotch around it sits in shade, so the same skin read lighter in the headless run
    public const float U0 = 0.458f, U1 = 0.472f, V0 = 0.352f, V1 = 0.366f;

    /// <summary>The model at a scale (1 = Medium), about the root. Pure.</summary>
    public static PartGeometry Build(Vector3 root, float scale)
    {
        var g = new PartGeometry { Root = root };
        float s = scale;
        // the shaft: a cubic Bezier in the YZ plane, out of the body and then hanging down; its base starts a little inside the body
        Vector3 d0 = Vector3.Normalize(new Vector3(0, -0.35f, 1f));
        Vector3 p0 = root - d0 * 0.06f, p1 = root + new Vector3(0, -0.05f, 0.30f) * s, p2 = root + new Vector3(0, -0.45f, 0.44f) * s, p3 = root + new Vector3(0, -0.92f, 0.42f) * s;
        const int Rings = 14;
        var rings = new List<(Vector3 C, Vector3 X, Vector3 B, float Rx, float Rb, Vector3 Axis, float T)>();
        for (int i = 0; i <= Rings; i++)
        {
            float t = i / (float)Rings;
            var c = Bezier(p0, p1, p2, p3, t);
            var tan = Vector3.Normalize(BezierD(p0, p1, p2, p3, t));
            var x = Vector3.UnitX; var b = Vector3.Normalize(Vector3.Cross(tan, x));
            float r = t < 0.74f ? 0.150f - 0.01f * t : t < 0.80f ? 0.150f + (t - 0.74f) / 0.06f * 0.028f   // the corona
                    : t < 0.86f ? 0.178f - (t - 0.80f) / 0.06f * 0.010f : 0.168f * MathF.Sqrt(MathF.Max(0f, 1f - MathF.Pow((t - 0.86f) / 0.14f, 2f)));
            if (i == Rings) r = 0.03f;
            rings.Add((c, x, b, r * s, r * s, c, t));
        }
        g.Tip = p3;
        Tube(g, rings, startPole: null, endPole: p3 + Vector3.Normalize(BezierD(p0, p1, p2, p3, 1f)) * 0.01f * s,
            t => { float w = MathF.Pow(Math.Clamp((t - 0.12f) / 0.88f, 0f, 1f), 1.5f); return (1f - w, w, 0f); });
        // the sac: two lobes below and behind the shaft's base, mostly between the thighs
        g.Sac = root + new Vector3(0, -0.48f, -0.10f) * s;
        foreach (float side in new[] { -1f, 1f })
        {
            var c = root + new Vector3(0.12f * side, -0.44f, -0.08f) * s;
            float rx = 0.19f * s, ry = 0.25f * s, rz = 0.19f * s;
            const int Lat = 9;
            var lr = new List<(Vector3, Vector3, Vector3, float, float, Vector3, float)>();
            for (int k = 1; k < Lat; k++)
            {
                float th = MathF.PI * k / Lat;   // from the top pole down
                var cc = c + new Vector3(0, ry * MathF.Cos(th), 0);
                lr.Add((cc, Vector3.UnitX, Vector3.UnitZ, rx * MathF.Sin(th), rz * MathF.Sin(th), c, k / (float)Lat));
            }
            float top = c.Y + ry * 0.6f, span = ry * 1.6f;
            Tube(g, lr, startPole: c + new Vector3(0, ry, 0), endPole: c - new Vector3(0, ry, 0),
                _ => (1f, 0f, 0f), p => { float w = Math.Clamp((top - p.Y) / span, 0f, 1f) * 0.8f; return (1f - w, 0f, w); }, axisCenter: c);
        }
        Normals(g);
        return g;
    }

    /// <summary>The censored form ("Pixel block", like Rust): the model voxelised into cubes of Cell x scale, each cube flat-shaded with one
    /// skin sample and moving as one piece (its shares are the mean of the model vertices inside it), so the block follows the part's swing.
    /// The cubes grow by Grow so neighbours overlap and nothing of the model shows between them. Same root / tip / sac (same bones). Pure.</summary>
    public const float Cell = 0.17f, Grow = 1.06f;
    public static PartGeometry BuildCensored(Vector3 root, float scale)
    {
        var m = Build(root, scale);
        var g = new PartGeometry { Root = m.Root, Tip = m.Tip, Sac = m.Sac };
        float c = Cell * scale;
        var cells = new SortedDictionary<(int X, int Y, int Z), (Vector3 W, int N)>();
        for (int v = 0; v < m.Count; v++)
        {
            var q = (m.Pos[v] - root) / c;
            var key = ((int)MathF.Floor(q.X), (int)MathF.Floor(q.Y), (int)MathF.Floor(q.Z));
            var (wp, wt, ws) = m.W[v];
            cells[key] = cells.TryGetValue(key, out var e) ? (e.W + new Vector3(wp, wt, ws), e.N + 1) : (new Vector3(wp, wt, ws), 1);
        }
        Vector3[] faceN = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ];
        foreach (var ((x, y, z), (wsum, n)) in cells)
        {
            var w = wsum / n; float s = w.X + w.Y + w.Z; w /= s;
            var centre = root + new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) * c;
            float h = 0.5f * c * Grow;
            // one skin sample per cube, spread over the belly patch by a hash of the cell: the mosaic
            uint hh = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(z * 83492791);
            var uv = new Vector2(U0 + (U1 - U0) * ((hh & 0xFF) / 255f), V0 + (V1 - V0) * (((hh >> 8) & 0xFF) / 255f));
            foreach (var nrm in faceN)
            {
                // the face's two in-plane axes, a x b = nrm (counter-clockwise seen from outside)
                var a = MathF.Abs(nrm.Y) > 0.5f ? Vector3.UnitZ : Vector3.UnitY;
                var b = Vector3.Cross(nrm, a);
                a = Vector3.Cross(b, nrm);
                int b0 = g.Count;
                foreach (var (sa, sb) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) })
                {
                    g.Pos.Add(centre + (nrm + a * sa + b * sb) * h); g.Nrm.Add(nrm); g.Tan.Add(a); g.Uv.Add(uv);
                    g.W.Add((w.X, w.Y, w.Z)); g.Axis.Add(centre);
                }
                g.Tris.AddRange([b0, b0 + 1, b0 + 2, b0, b0 + 2, b0 + 3]);
            }
        }
        return g;
    }

    static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    { float u = 1 - t; return u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d; }
    static Vector3 BezierD(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    { float u = 1 - t; return 3 * u * u * (b - a) + 6 * u * t * (c - b) + 3 * t * t * (d - c); }

    /// <summary>Rings (centre, X, B with X x B = the spine's direction, radii along X / B) joined into a tube, outward faces counter-clockwise
    /// (Ogre's front); optional poles close either end. weightAt gives the shares by the ring's t, or weightAtPos by the vertex's position.</summary>
    static void Tube(PartGeometry g, List<(Vector3 C, Vector3 X, Vector3 B, float Rx, float Rb, Vector3 Axis, float T)> rings, Vector3? startPole, Vector3? endPole,
        Func<float, (float, float, float)> weightAt, Func<Vector3, (float, float, float)>? weightAtPos = null, Vector3? axisCenter = null)
    {
        int b0 = g.Count, S = Around;
        (float, float, float) Wt(Vector3 p, float t) => weightAtPos is not null ? weightAtPos(p) : weightAt(t);
        for (int i = 0; i < rings.Count; i++)
        {
            var r = rings[i];
            for (int j = 0; j < S; j++)
            {
                float a = 2 * MathF.PI * j / S;
                var p = r.C + r.X * (r.Rx * MathF.Cos(a)) + r.B * (r.Rb * MathF.Sin(a));
                g.Pos.Add(p); g.Nrm.Add(Vector3.Zero); g.Tan.Add(Vector3.Normalize(-MathF.Sin(a) * r.X + MathF.Cos(a) * r.B));
                g.Uv.Add(new Vector2(U0 + (U1 - U0) * j / S, V0 + (V1 - V0) * Math.Clamp(r.T, 0f, 1f)));
                g.W.Add(Wt(p, r.T)); g.Axis.Add(axisCenter ?? r.Axis);
            }
        }
        for (int i = 0; i + 1 < rings.Count; i++)
            for (int j = 0; j < S; j++)
            {
                int a = b0 + i * S + j, b = b0 + i * S + (j + 1) % S, c = b0 + (i + 1) * S + j, d = b0 + (i + 1) * S + (j + 1) % S;
                g.Tris.AddRange([a, b, c, b, d, c]);
            }
        if (startPole is { } sp)
        {
            int pi = g.Count; g.Pos.Add(sp); g.Nrm.Add(Vector3.Zero); g.Tan.Add(rings[0].X); g.Uv.Add(new Vector2(U0, V0)); g.W.Add(Wt(sp, 0f)); g.Axis.Add(axisCenter ?? rings[0].C);
            for (int j = 0; j < S; j++) g.Tris.AddRange([pi, b0 + (j + 1) % S, b0 + j]);
        }
        if (endPole is { } ep)
        {
            int pi = g.Count, L = b0 + (rings.Count - 1) * S; g.Pos.Add(ep); g.Nrm.Add(Vector3.Zero); g.Tan.Add(rings[^1].X); g.Uv.Add(new Vector2(U1, V1)); g.W.Add(Wt(ep, 1f));
            g.Axis.Add(axisCenter ?? rings[^1].C - (ep - rings[^1].C));
            for (int j = 0; j < S; j++) g.Tris.AddRange([L + j, L + (j + 1) % S, pi]);
        }
    }

    /// <summary>Smooth normals: the area-weighted face normals around each vertex; tangents made orthogonal to them.</summary>
    static void Normals(PartGeometry g)
    {
        var n = new Vector3[g.Count];
        for (int t = 0; t + 2 < g.Tris.Count; t += 3)
        {
            int a = g.Tris[t], b = g.Tris[t + 1], c = g.Tris[t + 2];
            var f = Vector3.Cross(g.Pos[b] - g.Pos[a], g.Pos[c] - g.Pos[a]);
            n[a] += f; n[b] += f; n[c] += f;
        }
        for (int v = 0; v < g.Count; v++)
        {
            var nv = n[v].LengthSquared() > 1e-20f ? Vector3.Normalize(n[v]) : Vector3.UnitZ;
            g.Nrm[v] = nv;
            var tv = g.Tan[v] - Vector3.Dot(g.Tan[v], nv) * nv;
            g.Tan[v] = tv.LengthSquared() > 1e-12f ? Vector3.Normalize(tv) : Vector3.Normalize(Vector3.Cross(nv, Vector3.UnitY) + new Vector3(1e-3f, 0, 0));
        }
    }
}

/// <summary>Appends the part to submesh 0 of a body mesh: its vertices after the body's (every vertex buffer; elements it does not write are
/// copied from the body vertex nearest the root), its triangles after the body's indices, its bone assignments after the body's. Every
/// other chunk stays byte for byte (the poses keep indexing the body's own vertices). Throws on a layout it does not know.</summary>
public static class PartMesh
{
    const ushort MHeader = 0x1000, MMesh = 0x3000, MSubmesh = 0x4000, MOp = 0x4010, MSubBone = 0x4100, MGeometry = 0x5000, MDecl = 0x5100, MElem = 0x5110,
        MBuffer = 0x5200, MBufferData = 0x5210;
    const int TFloat2 = 1, TFloat3 = 2, TFloat4 = 3, SPos = 1, SNrm = 4, SUv = 7, SBinormal = 8, STangent = 9;

    public static byte[] Append(byte[] mesh, PartGeometry g, ushort pelvis, ushort tip, ushort sac, out int baseVertex)
    {
        var d = mesh; baseVertex = -1;
        ushort U16(int at) => at >= 0 && at + 2 <= d.Length ? BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at, 2)) : throw new InvalidDataException("short read");
        uint U32(int at) => at >= 0 && at + 4 <= d.Length ? BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(at, 4)) : throw new InvalidDataException("short read");
        int Str(int at) { int e = Array.IndexOf(d, (byte)'\n', at); if (e < 0) throw new InvalidDataException("unterminated string"); return e + 1; }
        int Len(int at) { uint l = U32(at + 2); if (l < 6 || (long)at + l > d.Length) throw new InvalidDataException($"chunk 0x{U16(at):X4} at {at} overruns the file"); return (int)l; }
        static bool InMesh(ushort id) => id is 0x4000 or 0x5000 or 0x6000 or 0x7000 or 0x8000 or 0x9000 or 0xA000 or 0xB000 or 0xC000 or 0xD000 or 0xE000;
        static bool InSub(ushort id) => id is 0x4010 or 0x4100 or 0x4200 or 0x5000;
        var o = new MemoryStream(d.Length + g.Count * 128 + g.Tris.Count * 4 + 65536);
        var b4 = new byte[4]; var b2 = new byte[2];
        void W16(ushort v) { BinaryPrimitives.WriteUInt16LittleEndian(b2, v); o.Write(b2); }
        void W32(uint v) { BinaryPrimitives.WriteUInt32LittleEndian(b4, v); o.Write(b4); }
        void WF(float v) { BinaryPrimitives.WriteSingleLittleEndian(b4, v); o.Write(b4); }
        void Fix(long at) { long end = o.Position; o.Position = at + 2; W32((uint)(end - at)); o.Position = end; }
        if (U16(0) != MHeader) throw new InvalidDataException("not an Ogre mesh");
        int p = Str(2); o.Write(d, 0, p);
        int sub = 0; bool done = false;
        while (p + 6 <= d.Length)
        {
            if (U16(p) != MMesh) { int l = Len(p); o.Write(d, p, l); p += l; continue; }
            long meshAt = o.Position; W16(MMesh); W32(0); o.WriteByte(d[p + 6]);
            int q = p + 7;
            while (q + 6 <= d.Length && InMesh(U16(q)))
            {
                if (U16(q) != MSubmesh || sub++ != 0) { int l = Len(q); o.Write(d, q, l); q += l; continue; }
                // submesh 0: header, then its children (each by its own length, as MeshRemap reads them)
                int r = Str(q + 6);
                if (d[r] != 0) throw new InvalidDataException("submesh 0 uses shared geometry");
                int idxCount = (int)U32(r + 1); bool i32 = d[r + 5] != 0; int idxAt = r + 6, idxEnd = idxAt + idxCount * (i32 ? 4 : 2);
                if (idxEnd > d.Length) throw new InvalidDataException("index list overruns the file");
                var kids = new List<(int At, int Len)>();
                int k = idxEnd;
                while (k + 6 <= d.Length && InSub(U16(k))) { int l = Len(k); kids.Add((k, l)); k += l; }
                var geo = kids.FirstOrDefault(c => U16(c.At) == MGeometry);
                if (geo.Len == 0) throw new InvalidDataException("submesh 0 has no geometry of its own");
                var op = kids.FirstOrDefault(c => U16(c.At) == MOp);
                if (op.Len != 0 && U16(op.At + 6) != 4) throw new InvalidDataException("submesh 0 is not a triangle list");
                int nOld = (int)U32(geo.At + 6), nNew = nOld + g.Count;
                baseVertex = nOld;
                bool out32 = i32 || nNew > 65535;
                long subAt = o.Position; W16(MSubmesh); W32(0);
                o.Write(d, q + 6, r - (q + 6)); o.WriteByte(0);
                W32((uint)(idxCount + g.Tris.Count)); o.WriteByte(out32 ? (byte)1 : (byte)0);
                for (int i = 0; i < idxCount; i++) { uint ix = i32 ? U32(idxAt + 4 * i) : U16(idxAt + 2 * i); if (out32) W32(ix); else W16((ushort)ix); }
                foreach (int t in g.Tris) { uint ix = (uint)(nOld + t); if (out32) W32(ix); else W16((ushort)ix); }
                foreach (var (at, l) in kids)
                {
                    if (U16(at) != MGeometry) { o.Write(d, at, l); continue; }
                    WriteGeometry(at, l, nOld);
                }
                for (int v = 0; v < g.Count; v++)
                {
                    var (wp, wt, ws) = g.W[v];
                    if (wp > 0) Assign(v, pelvis, wp);
                    if (wt > 0) Assign(v, tip, wt);
                    if (ws > 0) Assign(v, sac, ws);
                }
                Fix(subAt);
                q = k; done = true;

                void Assign(int v, ushort bone, float w) { W16(MSubBone); W32(16); W32((uint)(nOld + v)); W16(bone); WF(w); }
            }
            Fix(meshAt);
            p = q;
            if (p + 6 <= d.Length) { o.Write(d, p, d.Length - p); p = d.Length; }   // whatever follows M_MESH, as it was
        }
        if (!done) throw new InvalidDataException("no submesh 0");
        return o.ToArray();

        void WriteGeometry(int at, int len, int nOld)
        {
            long gAt = o.Position; W16(MGeometry); W32(0); W32((uint)(nOld + g.Count));
            var elems = new List<(int Src, int Type, int Sem, int Off, int Idx)>();
            int r = at + 10, end = at + len;
            // the template: the body vertex nearest the root (diffuse and any element the part does not write)
            int tpl = 0;
            while (r + 6 <= end)
            {
                ushort id = U16(r); int l = Len(r);
                if (id == MDecl)
                {
                    for (int e = r + 6; e + 6 <= r + l && U16(e) == MElem; e += Len(e))
                        elems.Add((U16(e + 6), U16(e + 8), U16(e + 10), U16(e + 12), U16(e + 14)));
                    var pe = elems.FirstOrDefault(x => x.Sem == SPos);
                    if (pe.Type != TFloat3) throw new InvalidDataException("positions are not float3");
                    tpl = Nearest(at, len, pe, nOld);
                    o.Write(d, r, l);
                }
                else if (id == MBuffer)
                {
                    int bind = U16(r + 6), size = U16(r + 8), c = r + 10;
                    if (U16(c) != MBufferData) throw new InvalidDataException("vertex buffer without data");
                    int dl = Len(c) - 6;
                    if ((long)nOld * size > dl) throw new InvalidDataException("vertex buffer smaller than its count");
                    long bAt = o.Position; W16(MBuffer); W32(0); W16((ushort)bind); W16((ushort)size);
                    long cAt = o.Position; W16(MBufferData); W32(0);
                    o.Write(d, c + 6, nOld * size);
                    var rec = new byte[size];
                    for (int v = 0; v < g.Count; v++)
                    {
                        Array.Copy(d, c + 6 + tpl * size, rec, 0, size);
                        foreach (var e in elems)
                        {
                            if (e.Src != bind) continue;
                            if (e.Sem == SPos) Put3(rec, e.Off, g.Pos[v]);
                            else if (e.Sem == SNrm && e.Type == TFloat3) Put3(rec, e.Off, g.Nrm[v]);
                            else if (e.Sem == SUv && e.Idx == 0 && e.Type == TFloat2) { Put(rec, e.Off, g.Uv[v].X); Put(rec, e.Off + 4, g.Uv[v].Y); }
                            else if (e.Sem == STangent && (e.Type == TFloat3 || e.Type == TFloat4)) Put3(rec, e.Off, g.Tan[v]);   // float4: w kept from the template
                            else if (e.Sem == SBinormal && e.Type == TFloat3) Put3(rec, e.Off, Vector3.Cross(g.Nrm[v], g.Tan[v]));
                            else if (e.Sem is SNrm or STangent or SBinormal || (e.Sem == SUv && e.Idx == 0)) throw new InvalidDataException($"element {e.Sem} of type {e.Type} not supported");
                        }
                        o.Write(rec);
                    }
                    Fix(cAt); Fix(bAt);
                }
                else o.Write(d, r, l);
                r += l;
            }
            Fix(gAt);
        }

        int Nearest(int at, int len, (int Src, int Type, int Sem, int Off, int Idx) pe, int nOld)
        {
            for (int r = at + 10; r + 6 <= at + len; r += Len(r))
            {
                if (U16(r) != MBuffer || U16(r + 6) != pe.Src) continue;
                int size = U16(r + 8), data = r + 16; float best = float.MaxValue; int bi = 0;
                for (int v = 0; v < nOld; v++)
                {
                    int a = data + v * size + pe.Off;
                    var pv = new Vector3(BitConverter.ToSingle(d, a), BitConverter.ToSingle(d, a + 4), BitConverter.ToSingle(d, a + 8));
                    float dd = Vector3.DistanceSquared(pv, g.Root);
                    if (dd < best) { best = dd; bi = v; }
                }
                return bi;
            }
            return 0;
        }
        static void Put(byte[] b, int at, float v) => BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(at, 4), v);
        static void Put3(byte[] b, int at, Vector3 v) { Put(b, at, v.X); Put(b, at + 4, v.Y); Put(b, at + 8, v.Z); }
    }
}

/// <summary>Coverage, first rule (step 4 will refine it): a worn mesh with vertices in the box in front of the crotch keeps the part off.</summary>
public static class PartCover
{
    static readonly ConcurrentDictionary<string, bool> s_covers = new(StringComparer.OrdinalIgnoreCase);
    public static long Covered;

    /// <summary>A point in the box in front of the human male's crotch (model units): |x| < 0.7, y 8.0 - 9.8, z -0.3 - 1.8. Pure.</summary>
    public static bool InBox(Vector3 p) => MathF.Abs(p.X) < 0.7f && p.Y > 8.0f && p.Y < 9.8f && p.Z > -0.3f && p.Z < 1.8f;

    /// <summary>Whether this worn mesh covers the crotch (cached per file; an unreadable mesh counts as covering).</summary>
    public static bool Covers(string wornFile) => s_covers.GetOrAdd(wornFile, f =>
    {
        try
        {
            var mesh = OgreMeshReader.Read(File.ReadAllBytes(f));
            if (mesh.SharedVertexData?.ReadPositions() is { } sp && sp.Any(InBox)) return true;
            foreach (var sm in mesh.SubMeshes) if ((sm.VertexData?.ReadPositions() ?? []).Any(InBox)) return true;
            return false;
        }
        catch { return true; }
    });
}

/// <summary>One character's part spring: the chest spring with Pelvis as the frame, point 0 the tip, point 1 the sac.</summary>
public sealed unsafe class PartChar
{
    public const int Max = 64;
    public static int Live, Writes, Faults, NonFinite, Refused;
    readonly ChestHandle _h;
    readonly object _asset;
    readonly int _tip, _sac, _pelvis;
    readonly Vector3 _bindT, _bindS, _up, _in;
    readonly Quaternion _pelvisBind;
    readonly float _scale;
    bool _stepped, _haveOrigin, _off;
    int _counted = 1;   // 1 while it holds a place in Live (Retire or the finalizer gives it back, once: the glute lesson of 2026-12-06)
    double _tLast; Vector3 _origin;
    readonly float[] _offs = new float[6];

    PartChar(object asset, ExtRig ext, int tip, float scale, nint h)
    {
        _asset = asset; _h = new ChestHandle(h); _scale = scale;
        var rig = ext.Rig;
        _tip = tip; _sac = tip + 1;
        _pelvis = rig.Handle("Bip01 Pelvis") ?? 0;
        _bindT = rig.BindPosition[_tip]; _bindS = rig.BindPosition[_sac];
        _pelvisBind = Quaternion.Inverse(rig.BindRotationInverse[_pelvis]);
        var invBind = Quaternion.Inverse(_pelvisBind);
        _up = Vector3.Normalize(Vector3.Transform(Vector3.UnitY, invBind));
        _in = Vector3.Normalize(Vector3.Transform(Vector3.UnitZ, invBind));
        Interlocked.Increment(ref Live);
    }
    ~PartChar() { if (Interlocked.Exchange(ref _counted, 0) == 1) Interlocked.Decrement(ref Live); }
    void Retire() { _off = true; if (Interlocked.Exchange(ref _counted, 0) == 1) Interlocked.Decrement(ref Live); _h.Dispose(); }
    public bool Counted => Volatile.Read(ref _counted) == 1;

    static readonly ConditionalWeakTable<object, PartChar> s_byState = new();
    static readonly object s_create = new();

    public static void Drop(object state) { lock (s_create) if (s_byState.TryGetValue(state, out var c)) { s_byState.Remove(state); c.Retire(); } }

    public static PartChar? For(object state, object asset, ExtRig ext, int tip, float scale)
    {
        if (s_byState.TryGetValue(state, out var c) && ReferenceEquals(c._asset, asset)) return c;
        lock (s_create)
        {
            if (s_byState.TryGetValue(state, out c)) { if (ReferenceEquals(c._asset, asset)) return c; s_byState.Remove(state); c.Retire(); }
            if (Live >= Max) { Interlocked.Increment(ref Refused); Leaf.LogRule("part full", $"LEAF body part spring refused: {Max} springs live"); return null; }
            nint h = LeafCore.leaf_chest_create();
            if (h == 0) { Leaf.LogRule("part refused", "LEAF body part spring refused: " + LeafCore.LastError()); return null; }
            c = new PartChar(asset, ext, tip, scale, h);
            s_byState.AddOrUpdate(state, c);
            Leaf.LogRule("part running", $"LEAF body part spring running on a character (size {PartConfig.Size})");
            return c;
        }
    }

    public (Vector3 Tip, Vector3 Sac) LastOffsets => (new Vector3(_offs[0], _offs[1], _offs[2]), new Vector3(_offs[3], _offs[4], _offs[5]));

    public void Step(Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world, bool ragdoll)
    {
        if (_off || _h.IsClosed) return;
        if (bones.Length <= Math.Max(_sac, _pelvis)) return;
        if (ragdoll) { LeafCore.leaf_chest_reset(_h); _stepped = false; return; }
        bool snap = previous.Length == bones.Length && previous[_pelvis].Equals(bones[_pelvis]) && previous[_tip].Equals(bones[_tip]);
        var restT = Vector3.Transform(_bindT, bones[_pelvis]);
        var restS = Vector3.Transform(_bindS, bones[_pelvis]);
        double t = ClothClock.GameSeconds; float dt;
        if (!_stepped) { dt = 0; _tLast = t; } else { double dd = t - _tLast; if (dd > 0) _tLast = t; else dd = 0; dt = (float)dd; }
        if (dt > 0 || !_stepped)
        {
            if (!Matrix4x4.Decompose(world, out _, out var qWorld, out var pWorld)) return;
            if (!_haveOrigin || Vector3.Distance(pWorld, _origin) > Leaf.RebaseDistance)
            {
                if (_haveOrigin) LeafCore.leaf_chest_reset(_h);
                _origin = new Vector3(MathF.Round(pWorld.X), MathF.Round(pWorld.Y), MathF.Round(pWorld.Z)); _haveOrigin = true;
            }
            var w = world; w.Translation -= _origin;
            var pt = Vector3.Transform(restT, w); var ps = Vector3.Transform(restS, w);
            if (!Matrix4x4.Decompose(bones[_pelvis], out _, out var qSkin, out _)) return;
            var qPelvisWorld = Quaternion.Normalize(qWorld * Quaternion.Normalize(qSkin * _pelvisBind));
            var m = Matrix4x4.CreateFromQuaternion(qPelvisWorld);
            float* pW = stackalloc float[6] { pt.X, pt.Y, pt.Z, ps.X, ps.Y, ps.Z };
            float* rinv = stackalloc float[9] { m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33 };
            float* up = stackalloc float[3] { _up.X, _up.Y, _up.Z };
            float* inn = stackalloc float[3] { _in.X, _in.Y, _in.Z };
            var prm = PartConfig.Params(_scale);
            int rc;
            try { fixed (float* off = _offs) rc = LeafCore.leaf_chest_step(_h, &prm, pW, rinv, up, inn, dt, off); }
            catch (ObjectDisposedException) { _off = true; return; }
            _stepped = true;
            if (rc != LeafCore.Ok) { _off = true; Interlocked.Increment(ref Faults); Leaf.Fault("body part", LeafCore.LastError()); return; }
        }
        if (!Matrix4x4.Decompose(bones[_pelvis], out var sSkin, out var qS, out _)) return;
        var qDer = Quaternion.Normalize(qS * _pelvisBind);
        float sc = sSkin.Y;
        var dt0 = Vector3.Transform(new Vector3(_offs[0], _offs[1], _offs[2]) * sc, qDer) + (restT - Vector3.Transform(_bindT, bones[_tip]));
        var ds0 = Vector3.Transform(new Vector3(_offs[3], _offs[4], _offs[5]) * sc, qDer) + (restS - Vector3.Transform(_bindS, bones[_sac]));
        if (!float.IsFinite(dt0.X + dt0.Y + dt0.Z + ds0.X + ds0.Y + ds0.Z)) { Interlocked.Increment(ref NonFinite); return; }
        bones[_tip].Translation += dt0; bones[_sac].Translation += ds0;
        if (snap) { previous[_tip] = bones[_tip]; previous[_sac] = bones[_sac]; }
        Interlocked.Increment(ref Writes);
    }
}
