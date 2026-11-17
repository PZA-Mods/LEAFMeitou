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
