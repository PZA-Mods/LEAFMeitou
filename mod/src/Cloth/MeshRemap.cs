// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Shifts the cloth-bone numbers of a rig mesh, so a SECOND garment's cloth bones can follow the first garment's in one extended rig.
// leafcore writes every rig mesh with its cloth bones at handles nb..nb+nc-1 (right after the body's); in a look that wears two LEAF
// garments (the poncho and a backpack) the second garment's bones live at nb+nc1.. instead. Every bone assignment with a bone >= nb
// gets + delta; body assignments (< nb) and everything else stay byte for byte.
//
// Ogre binary mesh (chunk = u16 id, u32 length INCLUDING the 6-byte header): M_HEADER 0x1000 + a '\n'-terminated version string, then
// M_MESH 0x3000 (1 byte "skeletally animated", then sub-chunks); M_SUBMESH 0x4000 (material '\n', bool shared, u32 index count, bool
// 32-bit, the indices, then sub-chunks); bone assignments M_SUBMESH_BONE_ASSIGNMENT 0x4100 and M_MESH_BONE_ASSIGNMENT 0x7000, each
// u32 vertex, u16 bone, f32 weight. Same layout as our Ogre .mesh reader tool reads.
using System.Buffers.Binary;

namespace PZA.LEAF.Meitou.Cloth;

public static class MeshRemap
{
    /// <summary>A copy of <paramref name="mesh"/> whose submesh bone assignments are replaced: <paramref name="make"/>(submesh index, its old
    /// assignments) gives the new list, written one assignment per 0x4100 chunk (Ogre's own form). The walk reads as Ogre's MeshSerializer
    /// does: inside M_MESH and M_SUBMESH it takes child chunks while their ids belong there, each by its OWN length, and does not trust the
    /// enclosing lengths (Kenshi's human_female.mesh declares its submesh 6 bytes short, cutting the last assignment in half; bench
    /// 2026-11-27). The copy's lengths are always written right; everything else stays byte for byte. Throws on a malformed file (the
    /// caller keeps the original body).</summary>
    public static byte[] ReplaceAssignments(byte[] mesh, Func<int, List<(uint V, ushort B, float W)>, List<(uint V, ushort B, float W)>> make)
    {
        var d = mesh;
        ushort U16(int at) => at >= 0 && at + 2 <= d.Length ? BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at, 2)) : throw new InvalidDataException("short read");
        uint U32(int at) => at >= 0 && at + 4 <= d.Length ? BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(at, 4)) : throw new InvalidDataException("short read");
        int Str(int at) { int e = Array.IndexOf(d, (byte)'\n', at); if (e < 0) throw new InvalidDataException("unterminated string"); return e + 1; }
        int Child(int at, string what)
        {
            uint len = U32(at + 2);
            if (len < 6 || (long)at + len > d.Length) throw new InvalidDataException($"{what} chunk 0x{U16(at):X4} at {at} overruns the file");
            return (int)len;
        }
        // M_MESH's children and M_SUBMESH's children (Ogre 1.8 / 1.10 serializer ids)
        static bool InMesh(ushort id) => id is 0x4000 or 0x5000 or 0x6000 or 0x7000 or 0x8000 or 0x9000 or 0xA000 or 0xB000 or 0xC000 or 0xD000 or 0xE000;
        static bool InSub(ushort id) => id is 0x4010 or 0x4100 or 0x4200 or 0x5000;
        var o = new MemoryStream(d.Length + 4096);
        var b4 = new byte[4]; var b2 = new byte[2];
        void W16(ushort v) { BinaryPrimitives.WriteUInt16LittleEndian(b2, v); o.Write(b2); }
        void W32(uint v) { BinaryPrimitives.WriteUInt32LittleEndian(b4, v); o.Write(b4); }
        void Fix(long at) { long end = o.Position; o.Position = at + 2; W32((uint)(end - at)); o.Position = end; }
        if (U16(0) != MHeader) throw new InvalidDataException("not an Ogre mesh");
        int p = Str(2);
        o.Write(d, 0, p);
        int sub = 0;
        while (p + 6 <= d.Length)
        {
            ushort id = U16(p);
            if (id != MMesh) { int l = Child(p, "top"); o.Write(d, p, l); p += l; continue; }
            long meshAt = o.Position; W16(id); W32(0);
            if (p + 6 >= d.Length) throw new InvalidDataException("M_MESH without its flag");
            o.WriteByte(d[p + 6]);
            int q = p + 7;
            while (q + 6 <= d.Length && InMesh(U16(q)))
            {
                ushort cid = U16(q);
                if (cid != MSubmesh) { int l = Child(q, "mesh"); o.Write(d, q, l); q += l; continue; }
                long subAt = o.Position; W16(cid); W32(0);
                int r = Str(q + 6); r += 1;
                uint n = U32(r); r += 4;
                if (r >= d.Length) throw new InvalidDataException("submesh header overruns");
                bool i32 = d[r] != 0; r += 1;
                long ixEnd = r + (long)n * (i32 ? 4 : 2);
                if (ixEnd > d.Length) throw new InvalidDataException("submesh indices overrun the file");
                r = (int)ixEnd;
                o.Write(d, q + 6, r - (q + 6));
                var old = new List<(uint V, ushort B, float W)>();
                bool had = false;
                int k = r;
                while (k + 6 <= d.Length && InSub(U16(k)))
                {
                    ushort sid = U16(k);
                    if (sid == MSubBone)
                    {
                        uint slen = U32(k + 2);
                        if (slen != 16 || k + 16 > d.Length) throw new InvalidDataException($"bone assignment chunk at {k} of length {slen}");
                        had = true;
                        old.Add((U32(k + 6), U16(k + 10), BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(k + 12, 4))));
                        k += 16;
                        continue;
                    }
                    int l = Child(k, "submesh");
                    o.Write(d, k, l); k += l;
                }
                if (had)
                {
                    var fb = new byte[4];
                    foreach (var (v, b, w) in make(sub, old))
                    {
                        if (!float.IsFinite(w)) throw new InvalidDataException("a non-finite weight");
                        W16(MSubBone); W32(16); W32(v); W16(b); BinaryPrimitives.WriteSingleLittleEndian(fb, w); o.Write(fb);
                    }
                }
                Fix(subAt);
                sub++;
                q = k;
            }
            Fix(meshAt);
            p = q;
        }
        if (p < d.Length) o.Write(d, p, d.Length - p);   // trailing bytes past the last chunk, kept as they were
        return o.ToArray();
    }

    const ushort MHeader = 0x1000, MMesh = 0x3000, MSubmesh = 0x4000, MSubBone = 0x4100, MMeshBone = 0x7000;

    /// <summary>A copy of <paramref name="mesh"/> with bone indices >= nb moved by delta; the number of assignments moved. Throws on a
    /// malformed file (the caller refuses the garment).</summary>
    public static (byte[] Mesh, int Moved, int Kept) Shift(byte[] mesh, int nb, int delta) => Map(mesh, b => b >= nb ? b + delta : b);

    /// <summary>A copy of <paramref name="mesh"/> with every bone assignment's bone index replaced by <paramref name="map"/>(index) (moved = the
    /// assignments whose index changed). A map result outside 0..65535 throws (the caller refuses the garment). The hand rig (0.5.x): its own
    /// skeleton's numbering -> the extended rig's (body bones by name, cloth bones after the body's).</summary>
    public static (byte[] Mesh, int Moved, int Kept) Map(byte[] mesh, Func<int, int> map)
    {
        var d = (byte[])mesh.Clone();
        int p = 0, moved = 0, kept = 0;
        ushort U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at, 2));
        uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(at, 4));
        int Str(int at) { int e = Array.IndexOf(d, (byte)'\n', at); if (e < 0) throw new InvalidDataException("unterminated string"); return e + 1; }

        void Assignments(int from, int end)
        {
            if ((end - from) % 10 != 0) throw new InvalidDataException("bone assignment chunk of odd size");
            for (int q = from; q < end; q += 10)
            {
                int b = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(q + 4, 2));
                int nbI = map(b);
                if (nbI != b)
                {
                    if (nbI > ushort.MaxValue || nbI < 0) throw new InvalidDataException($"bone index {b} maps out of range ({nbI})");
                    BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(q + 4, 2), (ushort)nbI);
                    moved++;
                }
                else kept++;
            }
        }

        void Chunks(int from, int end, bool inMesh)
        {
            int q = from;
            while (q + 6 <= end)
            {
                ushort id = U16(q); uint len = U32(q + 2);
                if (len < 6 || q + len > end) throw new InvalidDataException($"chunk 0x{id:X4} at {q} overruns");
                int body = q + 6, cend = q + (int)len;
                if (id == MSubBone || id == MMeshBone) Assignments(body, cend);
                else if (id == MSubmesh && inMesh)
                {
                    int r = Str(body);            // material
                    r += 1;                        // shared vertices
                    uint n = U32(r); r += 4;
                    bool i32 = d[r] != 0; r += 1;
                    r += (int)n * (i32 ? 4 : 2);
                    Chunks(r, cend, false);
                }
                q = cend;
            }
        }

        if (U16(0) != MHeader) throw new InvalidDataException("not an Ogre mesh");
        p = Str(2);
        while (p + 6 <= d.Length)
        {
            ushort id = U16(p); uint len = U32(p + 2);
            if (len < 6 || p + len > d.Length) throw new InvalidDataException($"top chunk 0x{id:X4} overruns");
            if (id == MMesh) Chunks(p + 6 + 1, p + (int)len, true);
            p += (int)len;
        }
        return (d, moved, kept);
    }
}
