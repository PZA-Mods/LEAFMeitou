// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Bare body, test step 1 (2026-12-09): the human male's skin texture has the briefs
// painted in. LEAF already draws a copy of the body mesh; on that copy the vertices that sit on the painted briefs get texture
// coordinates that sample bare belly / back skin of the SAME texture instead. Skin colour, skin variants and mods that retexture the body
// all follow, nothing new is shipped. Only the human male body (human_male.mesh) for now; every other body stays as it is.
// The briefs' shape is NudeMask.g.cs (tools/nude_mask.py reads the vanilla texture once; the table of rows is what ships). The patch is in
// place: the copy's bytes keep their size, only the UV floats of the covered vertices change.
using System.Buffers.Binary;

namespace PZA.LEAF.Meitou.Cloth;

public static class NudeConfig
{
    static volatile bool s_on;
    public static bool On => s_on;
    public static void Set(bool on) => s_on = on;
}

public static class NudeBody
{
    /// <summary>The patch's version: part of the copy's cache key (a new rule writes a new file).</summary>
    public const int Version = 2;   // 2: triangles across the briefs' edge take their outside corner's skin (the thigh band, 2026-12-12)
    public static long Made, Patched, EdgeFixed;

    const int Tex = 2048, Step = 4, UvSemantic = 7, UvFloat2 = 1;
    // where the briefs are re-sampled from: bare belly (above the navel) for the front, the bare back for the back (v of the 2048 texture)
    const float FrontV0 = 0.255f, FrontV1 = 0.335f, BackV0 = 0.245f, BackV1 = 0.335f;

    static readonly Dictionary<int, (int X0, int X1)> s_front = Index(NudeMaskData.HumanMaleFront), s_back = Index(NudeMaskData.HumanMaleBack);
    static readonly (int Top, int Bottom) s_frontY = Span(NudeMaskData.HumanMaleFront), s_backY = Span(NudeMaskData.HumanMaleBack);

    public static bool Applies(string bodyMeshFile) => string.Equals(Path.GetFileName(bodyMeshFile), "human_male.mesh", StringComparison.OrdinalIgnoreCase);

    static Dictionary<int, (int, int)> Index(ushort[] rows)
    {
        var d = new Dictionary<int, (int, int)>();
        for (int i = 0; i + 2 < rows.Length; i += 3) d[rows[i] / Step] = (rows[i + 1], rows[i + 2]);
        return d;
    }
    static (int, int) Span(ushort[] rows) => (rows[0], rows[^3] + Step);

    /// <summary>The new (u, v) for a vertex of the human male body, or null when it is not on the painted briefs (pure).</summary>
    public static (float U, float V)? Remap(float u, float v)
    {
        if (!(u >= 0f && u <= 1f && v >= 0f && v <= 1f)) return null;   // also false for NaN
        float x = u * Tex, y = v * Tex;
        int row = (int)(y / Step);
        if (s_front.TryGetValue(row, out var f) && x >= f.X0 && x <= f.X1) return (u, Lerp(FrontV0, FrontV1, y, s_frontY));
        if (s_back.TryGetValue(row, out var b) && x >= b.X0 && x <= b.X1) return (u, Lerp(BackV0, BackV1, y, s_backY));
        return null;
    }
    static float Lerp(float v0, float v1, float y, (int Top, int Bottom) span)
    {
        float t = Math.Clamp((y - span.Top) / Math.Max(1, span.Bottom - span.Top), 0f, 1f);
        return v0 + t * (v1 - v0);
    }

    /// <summary>The body copy with no bone of ours, only the re-sampled coordinates (the setting on with glutes and tails off).</summary>
    public static BodyExtrasSpec? MakeOnly(string name, byte[] bytes)
    {
        byte[] copy = Patch(bytes, name, out int n);
        if (n == 0) { BodyExtrasRefused(name, "no vertex on the painted briefs"); return null; }
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(copy))[..12];
        Directory.CreateDirectory(Leaf.RigFilesDir);
        string path = Path.Combine(Leaf.RigFilesDir, $"{Path.GetFileNameWithoutExtension(name)}.leafnude.{hash}.mesh");
        if (!File.Exists(path) || new FileInfo(path).Length != copy.Length) { File.WriteAllBytes(path + ".tmp", copy); File.Move(path + ".tmp", path, overwrite: true); }
        Interlocked.Increment(ref Made);
        string summary = $"bare body: {n} vertices re-sampled";
        Leaf.LogRule("bare body " + name, $"LEAF bare body '{name}': {summary}; copy {Path.GetFileName(path)}");
        return new BodyExtrasSpec { BodyMesh = name, RigMeshPath = path, Bones = [], Summary = summary };
    }
    static void BodyExtrasRefused(string name, string why) => Leaf.LogRule("bare body refused " + name, $"LEAF bare body '{name}': none ({why}); the body stays Meitou's own");

    /// <summary>A copy of the mesh bytes whose briefs vertices have the new coordinates; <paramref name="changed"/> counts them. The mesh is
    /// walked as Ogre does (each chunk by its own length). Not the human male, or a layout it does not know: the bytes come back unchanged.</summary>
    public static byte[] Patch(byte[] mesh, string name, out int changed)
    {
        changed = 0;
        if (!Applies(name)) return mesh;
        var d = (byte[])mesh.Clone();
        try { changed = Walk(d); }
        catch (Exception e) when (e is InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException)
        { Leaf.LogRule("bare body walk " + name, $"LEAF bare body '{name}': the mesh walk failed ({e.Message}); unchanged"); changed = 0; return mesh; }
        Interlocked.Add(ref Patched, changed);
        return d;
    }

    static ushort U16(byte[] d, int at) => at >= 0 && at + 2 <= d.Length ? BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at, 2)) : throw new InvalidDataException("short read");
    static uint U32(byte[] d, int at) => at >= 0 && at + 4 <= d.Length ? BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(at, 4)) : throw new InvalidDataException("short read");
    static int Child(byte[] d, int at)
    {
        uint len = U32(d, at + 2);
        if (len < 6 || (long)at + len > d.Length) throw new InvalidDataException($"chunk 0x{U16(d, at):X4} at {at} overruns the file");
        return (int)len;
    }

    static int Walk(byte[] d)
    {
        if (U16(d, 0) != 0x1000) throw new InvalidDataException("not an Ogre mesh");
        int p = Array.IndexOf(d, (byte)'\n', 2) + 1;
        if (p <= 0) throw new InvalidDataException("unterminated version");
        int total = 0;
        while (p + 6 <= d.Length)
        {
            int len = Child(d, p);
            if (U16(d, p) == 0x3000)
            {
                int q = p + 7;   // after the "skeletally animated" byte
                while (q + 6 <= p + len)
                {
                    int cl = Child(d, q);
                    if (U16(d, q) == 0x4000) total += Submesh(d, q, cl);
                    q += cl;
                }
            }
            p += len;
        }
        return total;
    }

    static int Submesh(byte[] d, int at, int len)
    {
        int r = Array.IndexOf(d, (byte)'\n', at + 6) + 1;          // material name
        r += 1;                                                    // use shared vertices
        uint n = U32(d, r); r += 4; bool i32 = d[r] != 0; r += 1;  // index count, 32-bit
        if ((long)r + (long)n * (i32 ? 4 : 2) > d.Length) throw new InvalidDataException("index list overruns the file");
        var idx = new uint[n];
        for (int i = 0; i < n; i++) idx[i] = i32 ? U32(d, r + 4 * i) : U16(d, r + 2 * i);
        r += (int)n * (i32 ? 4 : 2);
        int total = 0, end = at + len;
        while (r + 6 <= end)
        {
            int cl = Child(d, r);
            if (U16(d, r) == 0x5000) total += Geometry(d, r, cl, idx);
            r += cl;
        }
        return total;
    }

    static int Geometry(byte[] d, int at, int len, uint[] idx)
    {
        int count = (int)U32(d, at + 6), r = at + 10, end = at + len;
        int src = -1, off = -1;
        var bufs = new Dictionary<int, (int Size, int Data, int Len)>();
        while (r + 6 <= end)
        {
            int cl = Child(d, r); ushort id = U16(d, r);
            if (id == 0x5100)
            {
                for (int e = r + 6; e + 6 <= r + cl;)
                {
                    int el = Child(d, e);
                    if (U16(d, e) == 0x5110 && U16(d, e + 6 + 2) == UvFloat2 && U16(d, e + 6 + 4) == UvSemantic && U16(d, e + 6 + 8) == 0)
                    { src = U16(d, e + 6); off = U16(d, e + 6 + 6); }
                    e += el;
                }
            }
            else if (id == 0x5200)
            {
                int bind = U16(d, r + 6), size = U16(d, r + 8);
                int c = r + 10;
                if (c + 6 <= r + cl && U16(d, c) == 0x5210) bufs[bind] = (size, c + 6, Child(d, c) - 6);
            }
            r += cl;
        }
        if (src < 0 || !bufs.TryGetValue(src, out var b)) throw new InvalidDataException("no texture-coordinate buffer");
        if (b.Size < off + 8 || (long)count * b.Size > b.Len) throw new InvalidDataException("vertex buffer smaller than its count");
        var uv = new (float U, float V)[count]; var nu = new (float U, float V)?[count];
        for (int v = 0; v < count; v++)
        {
            int pos = b.Data + v * b.Size + off;
            uv[v] = (BitConverter.ToSingle(d, pos), BitConverter.ToSingle(d, pos + 4));
            nu[v] = Remap(uv[v].U, uv[v].V);
        }
        Edge(uv, nu, idx);
        int changed = 0;
        for (int v = 0; v < count; v++)
        {
            if (nu[v] is not { } nv) continue;
            int pos = b.Data + v * b.Size + off;
            BinaryPrimitives.WriteSingleLittleEndian(d.AsSpan(pos, 4), nv.U);
            BinaryPrimitives.WriteSingleLittleEndian(d.AsSpan(pos + 4, 4), nv.V);
            changed++;
        }
        return changed;
    }

    /// <summary>The briefs' edge (pure; 2026-12-12, the pale band the headless run showed at the leg openings): a triangle with corners both
    /// on and off the briefs would stretch its texture from belly skin to the thigh, across the whole texture between them. Its corners on
    /// the briefs take the skin of its nearest corner off them instead (texture space), so it draws as plain skin. A vertex that is also in a
    /// triangle wholly on the briefs keeps the belly sample (the human male is a triangle soup: none is). Counts stay in EdgeFixed.</summary>
    public static int Edge((float U, float V)[] uv, (float U, float V)?[] nu, uint[] idx)
    {
        int n = uv.Length, fixedN = 0;
        var inner = new bool[n];   // in some triangle with every corner on the briefs
        for (int t = 0; t + 2 < idx.Length; t += 3)
        {
            uint a = idx[t], b = idx[t + 1], c = idx[t + 2];
            if (a >= n || b >= n || c >= n) continue;
            if (nu[a] is not null && nu[b] is not null && nu[c] is not null) inner[a] = inner[b] = inner[c] = true;
        }
        Span<uint> tri = stackalloc uint[3];
        for (int t = 0; t + 2 < idx.Length; t += 3)
        {
            tri[0] = idx[t]; tri[1] = idx[t + 1]; tri[2] = idx[t + 2];
            if (tri[0] >= n || tri[1] >= n || tri[2] >= n) continue;
            int on = 0; foreach (var v in tri) if (Remap(uv[v].U, uv[v].V) is not null) on++;
            if (on == 0 || on == 3) continue;
            foreach (var v in tri)
            {
                if (Remap(uv[v].U, uv[v].V) is null || inner[v]) continue;
                float best = float.MaxValue; (float U, float V) pick = uv[v];
                foreach (var o in tri)
                {
                    if (Remap(uv[o].U, uv[o].V) is not null) continue;
                    float du = uv[o].U - uv[v].U, dv = uv[o].V - uv[v].V, dd = du * du + dv * dv;
                    if (dd < best) { best = dd; pick = uv[o]; }
                }
                nu[v] = pick; fixedN++;
            }
        }
        Interlocked.Add(ref EdgeFixed, fixedN);
        return fixedN;
    }
}
