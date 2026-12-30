// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Body extras (the glute spring and auto-tails, 2026-11-27): LEAF adds bones of its own to a
// COPY of the body mesh - LEAF_glute_L / LEAF_glute_R under Bip01 Pelvis and LEAF_tail_01.. under the tail's anchor - and draws that copy in
// the body's place (R2). Where and with which weights: leafcore's leaf_bodyx_build (LEAF GluteRig.h). The bones sit right after the body's
// own (R1: before every garment's cloth bones, which move up by their count); the Repose postfix drives them every drawn frame: the glutes
// with the chest spring (leaf_chest_step, Pelvis as the frame, the rest blended 75 % Pelvis / 25 % the same side's Thigh), the tail with the
// body-chains spring ("tail" preset).
//   Both are settings, default Off (the user sees them in game first). Auto-tail steps aside where the body has its own Sway_ chains or a
//   leaf.json "chains" rule names it. Not yet: garments over the glutes do not follow them (tight pants: the skin can show through), so the
//   glute stays a test setting.
using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

public static class GluteConfig
{
    public const string Off = "Off", Firm = "Firm", Soft = "Soft", Loose = "Loose", Bouncy = "Bouncy", ExtraBoing = "Extra Boing";
    public static readonly string[] Presets = [Off, Firm, Soft, Loose, Bouncy, ExtraBoing];
    static volatile string s_preset = Off;
    static volatile bool s_tails;
    static volatile bool s_hivers;
    public static string Preset => s_preset;
    public static bool On => s_preset != Off;
    /// <summary>Extra Boing: the plateau blend on the body copy (leafcore glute mode 2) as well as its own spring. Like the preset, a body copy
    /// changes blend when the look is rigged again (re-equip or load).</summary>
    public static bool Boing => s_preset == ExtraBoing;
    public static bool AutoTails => s_tails;
    public static bool Hivers => s_hivers;

    /// <summary>Copied from the Settings page once a frame on the render thread (HostPatches), read by the look builder and the pose workers.</summary>
    public static void Set(string? preset, bool autoTails, bool hivers = false)
    {
        s_preset = preset is Firm or Soft or Loose or Bouncy or ExtraBoing ? preset : Off;
        s_tails = autoTails;
        s_hivers = hivers;
    }

    /// <summary>True when a body mesh or skeleton belongs to a Hive race (Hive Prince, Worker Drone, Soldier Drone, Queen, Fogmen).</summary>
    public static bool IsHiveBody(string? bodyPath, string? skelName = null)
    {
        static bool Match(string? s) => !string.IsNullOrEmpty(s)
            && (s.Contains("hive", StringComparison.OrdinalIgnoreCase)
                || s.Contains("fogm", StringComparison.OrdinalIgnoreCase)
                || s.Contains("stick_person", StringComparison.OrdinalIgnoreCase)
                || s.Contains("stick man", StringComparison.OrdinalIgnoreCase));
        return Match(bodyPath) || Match(skelName);
    }

    /// <summary>True when a body mesh belongs to a Skeleton / robotic race (metal chassis — never rigged with soft glutes).</summary>
    public static bool IsSkeletonBody(string? bodyPath)
    {
        if (string.IsNullOrEmpty(bodyPath)) return false;
        string name = Path.GetFileName(bodyPath);
        return name.Contains("robot", StringComparison.OrdinalIgnoreCase)
            || name.Contains("skeleton_mk", StringComparison.OrdinalIgnoreCase)
            || name.Contains("screamer", StringComparison.OrdinalIgnoreCase)
            || name.Contains("soldierbot", StringComparison.OrdinalIgnoreCase)
            || name.Contains("thrall", StringComparison.OrdinalIgnoreCase)
            || name.Contains("whistler", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether the glute spring should rig this body (always skips Skeletons; skips Hivers unless <see cref="Hivers"/> is opted in).</summary>
    public static bool AppliesTo(string? bodyPath, string? skelName = null) =>
        On && !IsSkeletonBody(bodyPath) && (Hivers || !IsHiveBody(bodyPath, skelName));

    /// <summary>The scope's table (section 3): Hz, damping, max up / side / in (model units), side / in gain.</summary>
    public static LeafChestParams Params(string preset)
    {
        var p = new LeafChestParams { Size = (uint)Unsafe.SizeOf<LeafChestParams>(), Gain = 1f };
        // Firm / Soft / Loose: the 2026-11-30 values (0.6.3). User 2026-12-04, after the before / after clips: the 0.6.3 Loose "looks far more
        // realistic"; the livelier tune (gain 2, less damping, wider caps, with the plateau blend) is its own preset, Extra Boing.
        (p.Hz, p.Damp, p.Gain, p.MaxUp, p.MaxSide, p.MaxIn, p.SideGain, p.InGain) = preset switch
        {
            Firm => (4.2f, 0.40f, 1.0f, 0.22f, 0.12f, 0.07f, 0.18f, 0.22f),
            Loose => (2.6f, 0.25f, 1.0f, 0.48f, 0.20f, 0.10f, 0.22f, 0.32f),
            // Bouncy (user 2026-12-04, "Add Bouncy first"): between Loose and Extra Boing, on Loose's realistic 0.6.3 blend: a livelier spring
            // (gain 1.5, damping 0.20: a second wobble after a stop), caps half way; the region does not grow
            Bouncy => (3.0f, 0.20f, 1.5f, 0.58f, 0.21f, 0.15f, 0.26f, 0.43f),
            ExtraBoing => (3.2f, 0.16f, 2.0f, 0.70f, 0.22f, 0.20f, 0.30f, 0.55f),
            _ => (3.4f, 0.32f, 1.0f, 0.34f, 0.16f, 0.09f, 0.20f, 0.28f),   // Soft
        };
        return p;
    }
}

/// <summary>A body copy with LEAF's extra bones: the bones (model-space bind points, parents), the copy's file, what was found.</summary>
public sealed class BodyExtrasSpec
{
    public required string BodyMesh;              // the body mesh's file name (R2 matches it)
    public required string RigMeshPath;           // the copy Meitou draws in its place
    public required (string Name, int Parent, Vector3 Bind)[] Bones;   // Parent: a body handle, or -(1 + index) of an earlier extra
    public int Glute = -1;                        // index of LEAF_glute_L among Bones (R = +1); -1: none
    public int Tail = -1, TailBones;              // index of LEAF_tail_01; the tail's bone count (root .. tip)
    public int TailAnchor = -1;
    /// <summary>The body copy's glute vertices (bind, model space): where each sits, its weight on its glute bone, its side (0 L, 1 R). The
    /// garments over them take their glute weights from these (GluteTransfer).</summary>
    public Vector3[] GlutePos = []; public float[] GluteShare = []; public byte[] GluteSide = [];
    /// <summary>The belly spring (Belly.cs): index of LEAF_belly among Bones (-1: none) and its body vertices for snug-garment transfer.</summary>
    public int Belly = -1;
    public Vector3[] BellyPos = []; public float[] BellyShare = [];
    /// <summary>The body part (BodyPart.cs): index of LEAF_part_tip among Bones (LEAF_part_sac = +1); -1: none. Its scale and vertex count.</summary>
    public int Part = -1; public float PartScale; public int PartVerts; public bool PartCensored;
    public required string Summary;
    public int Count => Bones.Length;
}

public static class BodyExtras
{
    /// <summary>The generator's version: part of the copy's cache key (a new rule writes a new file).</summary>
    public const int Version = 1;
    static readonly ConcurrentDictionary<string, Lazy<BodyExtrasSpec?>> s_cache = new(StringComparer.OrdinalIgnoreCase);
    public static long Made, Refused, Swaps;

    /// <summary>The body copy for a body mesh on this rig (once per file and choice); null: nothing to add (logged once with the reasons).</summary>
    /// <param name="part">the body part's scale (PartConfig.Scale; 0: none). Human male only; the part implies the bare body.</param>
    public static BodyExtrasSpec? For(string bodyMeshFile, SkeletonRig body, bool glute, bool tail, float part = 0f, bool belly = false)
    {
        if (!(part > 0f) || !NudeBody.Applies(bodyMeshFile)) part = 0f;
        bool nude = (NudeConfig.On || part > 0f) && NudeBody.Applies(bodyMeshFile);
        if (!glute && !tail && !nude && !belly) return null;
        bool boing = glute && GluteConfig.Boing;   // Extra Boing: its own copy with the plateau blend (2026-12-04)
        bool bboing = belly && BellyConfig.Boing;
        bool censor = part > 0f && PartConfig.Censored;
        string key = CacheKey(bodyMeshFile, body.BoneCount, glute, tail, boing) + (belly ? (bboing ? "|yb" : "|y") : "") + (nude ? "|n" : "") + (part > 0f ? "|p" + part.ToString(System.Globalization.CultureInfo.InvariantCulture) + (censor ? "c" : "") : "");
        return s_cache.GetOrAdd(key, _ => new Lazy<BodyExtrasSpec?>(() => Make(bodyMeshFile, body, glute, tail, boing, nude, part, censor, belly, bboing))).Value;
    }

    /// <summary>The body copy's cache key: a different blend (Extra Boing) is a different copy; without glutes the blend does not count.</summary>
    public static string CacheKey(string bodyMeshFile, int boneCount, bool glute, bool tail, bool boing) =>
        bodyMeshFile + "|" + boneCount + "|" + (glute ? "g" : "") + (glute && boing ? "b" : "") + (tail ? "t" : "");

    static unsafe BodyExtrasSpec? Make(string bodyMeshFile, SkeletonRig body, bool glute, bool tail, bool boing = false, bool nude = false, float part = 0f, bool censor = false, bool belly = false, bool bboing = false)
    {
        string name = Path.GetFileName(bodyMeshFile);
        try
        {
            byte[] bytes = File.ReadAllBytes(bodyMeshFile);
            if (!glute && !tail && !belly && part <= 0f) return NudeBody.MakeOnly(name, bytes);   // the bare body alone: the body's copy with no bone of ours
            if (!glute && !tail && !belly) return PartOnly(name, bytes, body, part, censor);   // the part (and the bare body it implies), no glute, tail or belly
            if (!glute && !tail && belly) return BellyOnly(name, bytes, body, bboing, nude, part, censor);
            var mesh = OgreMeshReader.Read(bytes);
            // every submesh's own vertices, in order (a body has no shared geometry; a mesh with it is refused)
            if (mesh.SharedVertexData is not null) { Refuse(name, "shared geometry"); return null; }
            var pos = new List<float>(); var vw = new List<LeafBodyxVw>(); var tris = new List<uint>(); var baseOf = new List<int>();
            foreach (var sm in mesh.SubMeshes)
            {
                int b0 = vw.Count; baseOf.Add(b0);
                var p = sm.VertexData?.ReadPositions() ?? [];
                foreach (var v in p) { pos.Add(v.X); pos.Add(v.Y); pos.Add(v.Z); }
                var w = new LeafBodyxVw[p.Length];
                foreach (var a in sm.BoneAssignments)
                {
                    if (a.VertexIndex >= p.Length) continue;
                    ref var x = ref w[a.VertexIndex];
                    if (x.N < 4) { x.Bone[x.N] = a.BoneIndex; x.W[x.N] = a.Weight; x.N++; }
                }
                vw.AddRange(w);
                foreach (var ix in sm.Indices.Indices) tris.Add((uint)(b0 + ix));
            }
            int n = vw.Count, nb = body.BoneCount;
            var names = new byte[nb][]; var bind = new float[nb * 3];
            for (int h = 0; h < nb; h++)
            {
                names[h] = LeafCore.Z(body.ByHandle[h]?.Name ?? "");
                bind[3 * h] = body.BindPosition[h].X; bind[3 * h + 1] = body.BindPosition[h].Y; bind[3 * h + 2] = body.BindPosition[h].Z;
            }
            var namePtrs = new GCHandle[nb]; var ptrs = new nint[nb];
            for (int h = 0; h < nb; h++) { namePtrs[h] = GCHandle.Alloc(names[h], GCHandleType.Pinned); ptrs[h] = namePtrs[h].AddrOfPinnedObject(); }
            var outVw = new LeafBodyxVw[Math.Max(n, 1)];
            var o = new LeafBodyxOut { Size = (uint)sizeof(LeafBodyxOut) };
            int rc;
            try
            {
                var pa = pos.ToArray(); var va = vw.ToArray(); var ta = tris.ToArray(); var meshName = LeafCore.Z(name);
                fixed (float* pp = pa) fixed (LeafBodyxVw* pv = va) fixed (uint* pt = ta) fixed (float* pb = bind) fixed (nint* pn = ptrs) fixed (byte* pm = meshName)
                fixed (LeafBodyxVw* po = outVw)
                {
                    var i = new LeafBodyxIn { Size = (uint)sizeof(LeafBodyxIn), Verts = n, Pos = pp, Vw = pv, TriIndices = ta.Length, Tris = pt, Bones = nb,
                        Names = (byte**)pn, BindPos = pb, Mesh = pm, Glute = glute ? (boing ? 2 : 1) : 0, Tail = tail ? 1 : 0, FirstExtra = nb };
                    rc = LeafCore.leaf_bodyx_build(&i, &o, po);
                }
            }
            finally { foreach (var g in namePtrs) if (g.IsAllocated) g.Free(); }
            if (rc != LeafCore.Ok) { Refuse(name, "leafcore: " + LeafCore.LastError()); return part > 0f ? PartOnly(name, bytes, body, part, censor) : null; }
            string gWhy = Str(o.GluteWhy), tWhy = Str(o.TailWhy);
            if (o.Glute == 0 && o.Tail == 0)
            {
                if (belly) return BellyOnly(name, bytes, body, bboing, nude, part, censor);
                Refuse(name, (glute ? "glute: " + gWhy : "") + (glute && tail ? "; " : "") + (tail ? "tail: " + tWhy : ""));
                return part > 0f ? PartOnly(name, bytes, body, part, censor) : null;
            }
            // the bones: glutes under the Pelvis, the tail under its anchor then each under the one before
            var bones = new List<(string, int, Vector3)>();
            int gi = -1, ti = -1, pelvis = body.Handle("Bip01 Pelvis") ?? -1;
            if (o.Glute != 0)
            {
                gi = bones.Count;
                bones.Add(("LEAF_glute_L", pelvis, new Vector3(o.GluteBind[0], o.GluteBind[1], o.GluteBind[2])));
                bones.Add(("LEAF_glute_R", pelvis, new Vector3(o.GluteBind[3], o.GluteBind[4], o.GluteBind[5])));
            }
            if (o.Tail != 0)
            {
                ti = bones.Count;
                for (int k = 0; k < o.TailBones; k++)
                    bones.Add(($"LEAF_tail_{k + 1:00}", k == 0 ? o.TailAnchor : -(1 + ti + k - 1), new Vector3(o.TailBind[3 * k], o.TailBind[3 * k + 1], o.TailBind[3 * k + 2])));
            }
            // the copy: each submesh's assignments from the new weights
            byte[] copy = MeshRemap.ReplaceAssignments(bytes, (sub, old) =>
            {
                var list = new List<(uint, ushort, float)>();
                int b0 = baseOf[sub], cnt = (sub + 1 < baseOf.Count ? baseOf[sub + 1] : n) - b0;
                var had = new HashSet<uint>(old.Select(a => a.V));
                for (int v = 0; v < cnt; v++)
                {
                    if (!had.Contains((uint)v)) continue;   // a vertex with no assignment stays without one
                    var x = outVw[b0 + v];
                    for (int k = 0; k < x.N && k < 4; k++)
                        if (x.W[k] > 0 && x.Bone[k] >= 0 && x.Bone[k] <= ushort.MaxValue) list.Add(((uint)v, (ushort)x.Bone[k], x.W[k]));
                }
                return list;
            });
            int bi = -1, bellyChanged = 0;
            Vector3[] bellyPos = []; float[] bellyShare = [];
            if (belly)
            {
                var curMesh = OgreMeshReader.Read(copy);
                var subPos = curMesh.SubMeshes.Select(sm => (IReadOnlyList<Vector3>)(sm.VertexData?.ReadPositions() ?? [])).ToList();
                var subAsg = curMesh.SubMeshes.Select(sm => sm.BoneAssignments.Select(a => (a.VertexIndex, a.BoneIndex, a.Weight)).ToList()).ToList();
                ushort bHandle = (ushort)(nb + bones.Count);
                if (BellyRig.TryApply(subPos, subAsg, body, bHandle, bboing, out var bNew, out var bRes, out _))
                {
                    bi = bones.Count;
                    bones.Add(("LEAF_belly", bRes.ParentBone, bRes.BindPos));
                    copy = MeshRemap.ReplaceAssignments(copy, (sub, _) => bNew[sub]);
                    bellyPos = bRes.BellyPos; bellyShare = bRes.BellyShare; bellyChanged = bRes.Changed;
                }
            }
            int nudeVerts = 0;
            if (nude) { copy = NudeBody.Patch(copy, name, out nudeVerts); }
            int pi = -1, partVerts = 0;
            if (part > 0f) { pi = bones.Count; copy = AppendPart(copy, body, part, censor, nb, bones, out partVerts); }
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Convert.ToHexString(SHA256.HashData(bytes)) + key(glute, tail) + (boing ? "b" : "") + (bi >= 0 ? (bboing ? "yb" : "y") + BellyRig.Version : "") + (nude ? "n" + NudeBody.Version : "") + PartKey(part, censor) + Version)))[..12];   // Loose / Soft / Firm: the 0.6.3 name
            Directory.CreateDirectory(Leaf.RigFilesDir);
            string path = Path.Combine(Leaf.RigFilesDir, $"{Path.GetFileNameWithoutExtension(name)}.leafbody.{hash}.mesh");
            if (!File.Exists(path) || new FileInfo(path).Length != copy.Length) { File.WriteAllBytes(path + ".tmp", copy); File.Move(path + ".tmp", path, overwrite: true); }
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string summary = (o.Glute != 0 ? $"glutes L {o.GluteL} / R {o.GluteR} vertices" : glute ? "no glutes (" + gWhy + ")" : "")
                + (glute && tail ? "; " : "")
                + (o.Tail != 0 ? $"a tail{(o.TailStub != 0 ? " (stub)" : "")} of {o.TailBones - 1} link(s), {o.TailVerts} vertices, {o.TailLength.ToString("0.00", inv)} long on '{body.ByHandle[o.TailAnchor]?.Name}'"
                               : tail ? "no tail (" + tWhy + ")" : "")
                + (bi >= 0 ? $"; belly {bellyChanged} vertices" : "")
                + $"; {o.Changed} vertices reweighted" + (nude ? $"; bare body: {nudeVerts} vertices re-sampled" : "") + (pi >= 0 ? $"; body part{(censor ? " (censored: pixel block)" : "")}: {partVerts} vertices at scale {part:0.00}" : "");
            Interlocked.Increment(ref Made);
            Leaf.LogRule("body extras " + name + (boing ? " boing" : ""), $"LEAF body extras '{name}'{RaceTag(name)}{(boing ? " (Extra Boing blend)" : "")}: {summary}; {bones.Count} bone(s) after the body's {nb}; copy {Path.GetFileName(path)}");
            var gp = new List<Vector3>(); var gs = new List<float>(); var gd = new List<byte>();
            if (o.Glute != 0)
                for (int v = 0; v < n; v++)
                {
                    var x = outVw[v];
                    for (int k = 0; k < x.N && k < 4; k++)
                        if ((x.Bone[k] == nb || x.Bone[k] == nb + 1) && x.W[k] > 0)
                        { gp.Add(new Vector3(pos[3 * v], pos[3 * v + 1], pos[3 * v + 2])); gs.Add(x.W[k]); gd.Add((byte)(x.Bone[k] - nb)); break; }
                }
            return new BodyExtrasSpec { BodyMesh = name, RigMeshPath = path, Bones = [.. bones], Glute = gi, Tail = ti, TailBones = o.TailBones, TailAnchor = o.TailAnchor, Summary = summary,
                GlutePos = [.. gp], GluteShare = [.. gs], GluteSide = [.. gd], Belly = bi, BellyPos = bellyPos, BellyShare = bellyShare, Part = pi, PartScale = pi >= 0 ? part : 0f, PartVerts = partVerts, PartCensored = pi >= 0 && censor };
        }
        catch (Exception e) { Refuse(name, e.GetType().Name + ": " + e.Message); return null; }

        static string key(bool g, bool t) => (g ? "g" : "") + (t ? "t" : "");
    }

    static string PartKey(float part, bool censor) => part > 0f ? "p" + part.ToString(System.Globalization.CultureInfo.InvariantCulture) + (censor ? "c" : "") + "v" + PartModel.Version : "";

    /// <summary>Appends the part to the copy and its two bones (LEAF_part_tip, LEAF_part_sac under Bip01 Pelvis) to the list; their handles
    /// are nb + their index. Throws when the body has no Pelvis or the mesh layout is unknown (the caller refuses the copy).</summary>
    static byte[] AppendPart(byte[] copy, SkeletonRig body, float part, bool censor, int nb, List<(string, int, Vector3)> bones, out int verts)
    {
        int pelvis = body.Handle("Bip01 Pelvis") ?? throw new InvalidDataException("no Bip01 Pelvis");
        var g = censor ? PartModel.BuildCensored(PartModel.HumanMaleRoot, part) : PartModel.Build(PartModel.HumanMaleRoot, part);
        int tip = nb + bones.Count;
        if (tip + 1 > ushort.MaxValue) throw new InvalidDataException("bone handles out of range");
        bones.Add(("LEAF_part_tip", pelvis, g.Tip));
        bones.Add(("LEAF_part_sac", pelvis, g.Sac));
        verts = g.Count;
        return PartMesh.Append(copy, g, (ushort)pelvis, (ushort)tip, (ushort)(tip + 1), out _);
    }

    /// <summary>The body copy with belly spring (plus optional bare body / body part), without glute or tail.</summary>
    static BodyExtrasSpec? BellyOnly(string name, byte[] bytes, SkeletonRig body, bool bboing, bool nude, float part, bool censor)
    {
        var mesh = OgreMeshReader.Read(bytes);
        if (mesh.SharedVertexData is not null) { Refuse(name, "shared geometry"); return part > 0f ? PartOnly(name, bytes, body, part, censor) : nude ? NudeBody.MakeOnly(name, bytes) : null; }
        var subPos = mesh.SubMeshes.Select(sm => (IReadOnlyList<Vector3>)(sm.VertexData?.ReadPositions() ?? [])).ToList();
        var subAsg = mesh.SubMeshes.Select(sm => sm.BoneAssignments.Select(a => (a.VertexIndex, a.BoneIndex, a.Weight)).ToList()).ToList();
        int nb = body.BoneCount;
        if (!BellyRig.TryApply(subPos, subAsg, body, (ushort)nb, bboing, out var bNew, out var bRes, out string why))
        {
            Refuse(name, "belly: " + why);
            return part > 0f ? PartOnly(name, bytes, body, part, censor) : nude ? NudeBody.MakeOnly(name, bytes) : null;
        }
        var bones = new List<(string, int, Vector3)> { ("LEAF_belly", bRes.ParentBone, bRes.BindPos) };
        byte[] copy = MeshRemap.ReplaceAssignments(bytes, (sub, _) => bNew[sub]);
        int nudeVerts = 0;
        if (nude) copy = NudeBody.Patch(copy, name, out nudeVerts);
        int pi = -1, partVerts = 0;
        if (part > 0f) { pi = bones.Count; copy = AppendPart(copy, body, part, censor, nb, bones, out partVerts); }
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Convert.ToHexString(SHA256.HashData(bytes)) + (bboing ? "yb" : "y") + BellyRig.Version + (nude ? "n" + NudeBody.Version : "") + PartKey(part, censor) + Version)))[..12];
        Directory.CreateDirectory(Leaf.RigFilesDir);
        string path = Path.Combine(Leaf.RigFilesDir, $"{Path.GetFileNameWithoutExtension(name)}.leafbelly.{hash}.mesh");
        if (!File.Exists(path) || new FileInfo(path).Length != copy.Length) { File.WriteAllBytes(path + ".tmp", copy); File.Move(path + ".tmp", path, overwrite: true); }
        Interlocked.Increment(ref Made);
        string summary = $"belly {bRes.Changed} vertices" + (nude ? $"; bare body: {nudeVerts} vertices re-sampled" : "") + (pi >= 0 ? $"; body part{(censor ? " (censored: pixel block)" : "")}: {partVerts} vertices at scale {part:0.00}" : "");
        Leaf.LogRule("body extras " + name + " belly", $"LEAF body extras '{name}'{RaceTag(name)}: {summary}; {bones.Count} bone(s) after the body's {nb}; copy {Path.GetFileName(path)}");
        return new BodyExtrasSpec { BodyMesh = name, RigMeshPath = path, Bones = [.. bones], Belly = 0, BellyPos = bRes.BellyPos, BellyShare = bRes.BellyShare, Summary = summary, Part = pi, PartScale = pi >= 0 ? part : 0f, PartVerts = partVerts, PartCensored = pi >= 0 && censor };
    }

    /// <summary>The body copy with the part and the bare body, no glute or tail.</summary>
    static BodyExtrasSpec? PartOnly(string name, byte[] bytes, SkeletonRig body, float part, bool censor)
    {
        byte[] copy = NudeBody.Patch(bytes, name, out int nudeVerts);
        var bones = new List<(string, int, Vector3)>();
        copy = AppendPart(copy, body, part, censor, body.BoneCount, bones, out int partVerts);
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Convert.ToHexString(SHA256.HashData(bytes)) + "n" + NudeBody.Version + PartKey(part, censor) + Version)))[..12];
        Directory.CreateDirectory(Leaf.RigFilesDir);
        string path = Path.Combine(Leaf.RigFilesDir, $"{Path.GetFileNameWithoutExtension(name)}.leafpart.{hash}.mesh");
        if (!File.Exists(path) || new FileInfo(path).Length != copy.Length) { File.WriteAllBytes(path + ".tmp", copy); File.Move(path + ".tmp", path, overwrite: true); }
        Interlocked.Increment(ref Made);
        string summary = $"body part{(censor ? " (censored: pixel block)" : "")}: {partVerts} vertices at scale {part:0.00}; bare body: {nudeVerts} vertices re-sampled";
        Leaf.LogRule("body extras " + name + " part", $"LEAF body extras '{name}'{RaceTag(name)}: {summary}; {bones.Count} bone(s) after the body's {body.BoneCount}; copy {Path.GetFileName(path)}");
        return new BodyExtrasSpec { BodyMesh = name, RigMeshPath = path, Bones = [.. bones], Summary = summary, Part = 0, PartScale = part, PartVerts = partVerts, PartCensored = censor };
    }

    static unsafe string Str(byte* p) { int n = 0; while (n < 96 && p[n] != 0) n++; return Encoding.UTF8.GetString(p, n); }

    /// <summary>The race a vanilla body mesh belongs to, for the log (2026-12-13: a user's Shek showed no glutes and the log never said
    /// "Shek": Kenshi's Shek wear bone_male / bone_female, which leafcore before LEAF 3154b28 refused as a Skeleton robot).</summary>
    public static string RaceTag(string bodyMesh)
    {
        string f = Path.GetFileName(bodyMesh ?? "");
        return f.StartsWith("bone_", StringComparison.OrdinalIgnoreCase) ? " (Shek body)" : "";
    }

    static void Refuse(string name, string why)
    {
        Interlocked.Increment(ref Refused);
        Leaf.LogRule("body extras refused " + name, $"LEAF body extras '{name}'{RaceTag(name)}: none ({why}); the body stays Meitou's own");
    }
}

/// <summary>Clothes follow the glutes (scope section 2): a snug lower-body garment gets a copy whose vertices on the pelvis / thighs and near a
/// body glute vertex share in that glute bone, scaled by the garment's class (cloth / light 1, medium 0.5, heavy or plate 0). Garments LEAF
/// rigs as cloth are left alone (their panels move on their own; and no cloth and glute bones in one copy). A plate layer over the glutes
/// caps the body's glute spring per look (the rigid-layer cap) so nothing pokes through.</summary>
public static class GluteTransfer
{
    public const float Reach = 0.8f, MinShare = 0.01f, RigidCap = 0.03f;
    static readonly ConcurrentDictionary<string, Lazy<string?>> s_copies = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConditionalWeakTable<object, StrongBox<bool>> s_capped = new();
    public static long Copies, Moved, Capped;

    /// <summary>The garment's class factor: cloth / light 1, medium 0.5, heavy or a plate material 0.</summary>
    public static float Factor(int cls, int mat) => mat == 3 || cls >= 3 ? 0f : cls == 2 ? 0.5f : 1f;

    public static void SetCap(object asset, bool on) { if (on) { s_capped.AddOrUpdate(asset, new StrongBox<bool>(true)); Interlocked.Increment(ref Capped); } }
    public static bool CapOf(object asset) => s_capped.TryGetValue(asset, out var b) && b.Value;

    /// <summary>The new assignments of one submesh (pure). A vertex keeps its own unless it is >= 50 % on Pelvis / Thighs and within Reach of a
    /// body glute vertex: then share = body share x (1 - distance / Reach) x factor is taken from its hip weights in proportion, the glute bone
    /// of that side added, 1 glute + 2 body slots, renormalised. near: some vertex qualified (the garment covers the glutes).</summary>
    public static List<(uint V, ushort B, float W)> Blend(IReadOnlyList<Vector3> pos, List<(uint V, ushort B, float W)> old, Vector3[] bPos, float[] bShare, byte[] bSide,
        float factor, int pelvis, int thighL, int thighR, int gl, int gr, out int changed, out bool near)
    {
        changed = 0; near = false;
        var byV = new SortedDictionary<uint, List<(ushort B, float W)>>();
        foreach (var (v, b, w) in old) { if (!byV.TryGetValue(v, out var l)) byV[v] = l = []; l.Add((b, w)); }
        var outList = new List<(uint, ushort, float)>(old.Count + 64);
        foreach (var (v, list) in byV)
        {
            float tot = 0, hip = 0;
            foreach (var (b, w) in list) { if (!(w > 0) || !float.IsFinite(w)) continue; tot += w; if (b == pelvis || b == thighL || b == thighR) hip += w; }
            float share = 0; int side = -1;
            if (tot > 1e-6f && hip / tot >= 0.5f && v < pos.Count && float.IsFinite(pos[(int)v].X + pos[(int)v].Y + pos[(int)v].Z))
            {
                var p = pos[(int)v]; float best = Reach * Reach; int bi = -1;
                for (int i = 0; i < bPos.Length; i++) { float d = Vector3.DistanceSquared(p, bPos[i]); if (d < best) { best = d; bi = i; } }
                if (bi >= 0)
                {
                    near = true;
                    share = bShare[bi] * (1f - MathF.Sqrt(best) / Reach) * factor;
                    side = bSide[bi];
                }
            }
            if (!(share >= MinShare) || side < 0)
            {
                foreach (var (b, w) in list) outList.Add((v, b, w));
                continue;
            }
            share = MathF.Min(share, 0.95f);   // GluteRig.h GLUTE_PEAK
            var ws = new List<(int B, float W)>();
            foreach (var (b, w) in list)
            {
                if (!(w > 0) || !float.IsFinite(w)) continue;
                float x = w / tot;
                if (b == pelvis || b == thighL || b == thighR) x -= share * (w / hip);
                if (x > 0) ws.Add((b, x));
            }
            ws.Sort((a, c) => c.W.CompareTo(a.W));
            if (ws.Count > 2) ws.RemoveRange(2, ws.Count - 2);
            float s = ws.Sum(t => t.W);
            if (!(s > 1e-6f)) { foreach (var (b, w) in list) outList.Add((v, b, w)); continue; }
            // the glute keeps exactly its share; the (at most two) body weights fill the rest
            foreach (var (b, w) in ws) outList.Add((v, (ushort)b, w / s * (1f - share)));
            outList.Add((v, (ushort)(side == 0 ? gl : gr), share));
            changed++;
        }
        return outList;
    }

    /// <summary>The glute copy of a worn garment on this look's body copy (cached); null: nothing moved (not over the glutes, or plate).
    /// rigid: a plate / heavy garment covers the glutes (the caller caps the spring).</summary>
    public static string? CopyFor(string wornFile, BodyExtrasSpec spec, ExtRig ext, float factor, out bool rigid)
    {
        rigid = false;
        if (spec.Glute < 0 || spec.GlutePos.Length == 0) return null;
        var rig = ext.Rig;
        int pelvis = rig.Handle("Bip01 Pelvis") ?? -1, tl = rig.Handle("Bip01 L Thigh") ?? -1, tr = rig.Handle("Bip01 R Thigh") ?? -1;
        int gl = ext.ExtrasBase + spec.Glute, gr = gl + 1;
        string key = wornFile + "|" + spec.RigMeshPath + "|" + factor.ToString(System.Globalization.CultureInfo.InvariantCulture);
        bool nearAny = false;
        var path = s_copies.GetOrAdd(key, _ => new Lazy<string?>(() =>
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(wornFile);
                var mesh = OgreMeshReader.Read(bytes);
                if (mesh.SharedVertexData is not null) return null;
                var subPos = mesh.SubMeshes.Select(sm => (IReadOnlyList<Vector3>)(sm.VertexData?.ReadPositions() ?? [])).ToList();
                int changed = 0;
                byte[] copy = MeshRemap.ReplaceAssignments(bytes, (sub, old) =>
                {
                    var neu = Blend(sub < subPos.Count ? subPos[sub] : [], old, spec.GlutePos, spec.GluteShare, spec.GluteSide, factor, pelvis, tl, tr, gl, gr, out int c, out bool near);
                    changed += c; nearAny |= near;
                    return neu;
                });
                if (changed == 0) return nearAny ? "" : null;   // "" = over the glutes but nothing moved (plate)
                string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Convert.ToHexString(SHA256.HashData(bytes)) + key + BodyExtras.Version)))[..12];
                string outPath = Path.Combine(Leaf.RigFilesDir, $"{Path.GetFileNameWithoutExtension(wornFile)}.leafglute.{hash}.mesh");
                if (!File.Exists(outPath) || new FileInfo(outPath).Length != copy.Length) { File.WriteAllBytes(outPath + ".tmp", copy); File.Move(outPath + ".tmp", outPath, overwrite: true); }
                Interlocked.Increment(ref Copies); Interlocked.Add(ref Moved, changed);
                Leaf.LogRule("glute garment " + Path.GetFileName(wornFile), $"LEAF glute garment '{Path.GetFileName(wornFile)}': {changed} vertices follow the glutes (class factor {factor:0.0}); copy {Path.GetFileName(outPath)}");
                return outPath;
            }
            catch (Exception e) { Leaf.LogRule("glute garment refused " + Path.GetFileName(wornFile), $"LEAF glute garment '{Path.GetFileName(wornFile)}': none ({e.GetType().Name}: {e.Message})"); return null; }
        })).Value;
        if (path == "") { rigid = factor <= 0; return null; }
        if (path is null && factor <= 0)
        {   // plate: Blend moved nothing; still tell the caller whether it covers the glutes (a cheap re-check of nearness)
            rigid = Covers(wornFile, spec, pelvis, tl, tr);
        }
        return string.IsNullOrEmpty(path) ? null : path;
    }

    static bool Covers(string wornFile, BodyExtrasSpec spec, int pelvis, int tl, int tr)
    {
        try
        {
            var mesh = OgreMeshReader.Read(File.ReadAllBytes(wornFile));
            foreach (var sm in mesh.SubMeshes)
            {
                var p = sm.VertexData?.ReadPositions() ?? [];
                var old = sm.BoneAssignments.Select(a => (a.VertexIndex, a.BoneIndex, a.Weight)).ToList();
                Blend(p, old, spec.GlutePos, spec.GluteShare, spec.GluteSide, 1f, pelvis, tl, tr, 0, 1, out _, out bool near);
                if (near) return true;
            }
        }
        catch { }
        return false;
    }
}

/// <summary>One character's glute spring (the chest spring with Pelvis as the frame).</summary>
public sealed unsafe class GluteChar
{
    public const int Max = 64;
    public static int Live, Writes, Releases, Faults, Held, NonFinite, Evicted, Refused;
    /// <summary>A spring not drawn for this long may give its place to a new character when the table is full (2026-12-06).</summary>
    public const long IdleMs = 2000;
    /// <summary>The clock the cap reads (ms); the fuzz harness sets its own.</summary>
    public static Func<long> Now = () => Environment.TickCount64;
    long _drawnMs;
    int _counted = 1;   // 1 while it holds a place in Live (Retire or the finalizer gives it back, once)
    /// <summary>Characters whose last step was capped by a rigid layer over the glutes (RigidCap), for the 5 s line.</summary>
    public bool Capped => _capped;
    public bool Off => _off;
    bool _capped;
    readonly ChestHandle _h;
    readonly object _state, _asset;
    readonly int _l, _r, _pelvis, _thighL, _thighR;
    readonly Vector3 _bindL, _bindR, _up, _in;
    readonly Quaternion _pelvisBind;
    bool _stepped, _released, _haveOrigin, _off;
    double _tLast; Vector3 _origin;
    readonly float[] _offs = new float[6];

    GluteChar(object state, object asset, ExtRig ext, int l, nint h)
    {
        _state = state; _asset = asset; _h = new ChestHandle(h);
        var rig = ext.Rig;
        _l = l; _r = l + 1;
        _pelvis = rig.Handle("Bip01 Pelvis") ?? 0; _thighL = rig.Handle("Bip01 L Thigh") ?? _pelvis; _thighR = rig.Handle("Bip01 R Thigh") ?? _pelvis;
        _bindL = rig.BindPosition[_l]; _bindR = rig.BindPosition[_r];
        _pelvisBind = Quaternion.Inverse(rig.BindRotationInverse[_pelvis]);
        var invBind = Quaternion.Inverse(_pelvisBind);
        _up = Vector3.Normalize(Vector3.Transform(Vector3.UnitY, invBind));   // world up at bind, in Pelvis space
        _in = Vector3.Normalize(Vector3.Transform(Vector3.UnitZ, invBind));   // into the body (model +Z = front), in Pelvis space
        _drawnMs = Now();
        Interlocked.Increment(ref Live);
    }
    ~GluteChar() { if (Interlocked.Exchange(ref _counted, 0) == 1) Interlocked.Decrement(ref Live); Report.Glute.Retire(Book); }
    static int s_serial;
    /// <summary>Its book in the glute ledger (0.6.3: counters in managed memory, written by its own step).</summary>
    public readonly CounterLedger.Entry Book = Report.Glute.Open("glute " + Interlocked.Increment(ref s_serial));
    public float OffMaxSeen;
    public bool Retired => Book.IsRetired;

    /// <summary>Leaves its table: counters folded once, the native spring freed now (0.6.3; was: only by the GC finalizer).</summary>
    public void Retire()
    {
        if (Book.IsRetired) return;
        _off = true;
        // 2026-12-06 (user: "glutes doing literally nothing even on Bouncy"): Live went down only in the finalizer, so after 64 looks a
        // session refused every new spring, silently, the player's own included; a retired spring gives its place back now
        if (Interlocked.Exchange(ref _counted, 0) == 1) Interlocked.Decrement(ref Live);
        Report.Glute.Retire(Book);
        _h.Dispose();
    }

    void BookStep()
    {
        var n = Counters();
        Span<long> v = stackalloc long[7] { n.Steps, n.Resets, n.UpCaps, n.SideCaps, n.InCaps, n.OffN, float.IsFinite(n.OffSum) ? (long)(n.OffSum * 1e6) : -1 };
        Report.Glute.Update(Book, v);
        if (float.IsFinite(n.OffMax) && n.OffMax > OffMaxSeen && n.OffMax < 100f) OffMaxSeen = n.OffMax;
    }

    static readonly ConditionalWeakTable<object, GluteChar> s_byState = new();
    static readonly object s_create = new();

    public static IEnumerable<GluteChar> All() { foreach (var kv in s_byState) if (!kv.Value.Retired) yield return kv.Value; }

    public LeafChestCounters Counters()
    {
        var n = new LeafChestCounters { Size = (uint)sizeof(LeafChestCounters) };
        try { if (_h.IsClosed || LeafCore.leaf_chest_get_counters(_h, &n) != LeafCore.Ok) n = new LeafChestCounters { Size = (uint)sizeof(LeafChestCounters) }; }
        catch (ObjectDisposedException) { n = new LeafChestCounters { Size = (uint)sizeof(LeafChestCounters) }; }
        return n;
    }

    /// <summary>The spring to give up its place (pure): the one drawn longest ago, if that was at least minIdle ago; -1 when every one was
    /// drawn more recently (they are all on screen). Ties: the first.</summary>
    public static int PickVictim(long[] drawnMs, long now, long minIdle)
    {
        int best = -1; long bestT = long.MaxValue;
        for (int i = 0; i < drawnMs.Length; i++)
            if (now - drawnMs[i] >= minIdle && drawnMs[i] < bestT) { bestT = drawnMs[i]; best = i; }
        return best;
    }

    /// <summary>Its place in the table: true while it holds one (for the checks).</summary>
    public bool Counted => Volatile.Read(ref _counted) == 1;

    /// <summary>Lets a character's spring go (physics while sped up): its place is given back; a fresh one starts at rest when it is asked again.</summary>
    public static void Drop(object state)
    {
        if (!s_byState.TryGetValue(state, out _)) return;
        lock (s_create) if (s_byState.TryGetValue(state, out var c)) { s_byState.Remove(state); c.Retire(); }
    }

    public static GluteChar? For(object state, object asset, ExtRig ext, int l)
    {
        if (s_byState.TryGetValue(state, out var c) && ReferenceEquals(c._asset, asset)) return c;
        lock (s_create)
        {
            if (s_byState.TryGetValue(state, out c)) { if (ReferenceEquals(c._asset, asset)) return c; s_byState.Remove(state); c.Retire(); }
            if (Live >= Max)
            {   // full: the spring drawn longest ago (not drawn for IdleMs) gives its place, so characters on screen always get one
                var list = All().ToList();
                long now = Now();
                int v = PickVictim(list.Select(x => x._drawnMs).ToArray(), now, IdleMs);
                if (v >= 0)
                {
                    var old = list[v]; s_byState.Remove(old._state); old.Retire(); Interlocked.Increment(ref Evicted);
                    Leaf.LogRule("glute evict", $"LEAF glute spring table full ({Max}): the one drawn longest ago gives its place (further ones counted in the 5 s line)");
                }
                if (Live >= Max)
                {
                    Interlocked.Increment(ref Refused);
                    Leaf.LogRule("glute full", $"LEAF glute spring refused: {Max} springs all drawn in the last {IdleMs / 1000.0:0.#} s (further ones counted in the 5 s line)");
                    return null;
                }
            }
            nint h = LeafCore.leaf_chest_create();
            if (h == 0) { Leaf.LogRule("glute refused", "LEAF glute spring refused: " + LeafCore.LastError()); return null; }
            c = new GluteChar(state, asset, ext, l, h);
            s_byState.AddOrUpdate(state, c);
            Leaf.LogRule("glute running", $"LEAF glute spring running on a character (preset {GluteConfig.Preset})");
            return c;
        }
    }

    /// <summary>The rest point of a glute bone in model space: 75 % as the Pelvis carries it, 25 % as the same side's Thigh carries it.</summary>
    public static Vector3 Rest(in Vector3 bind, in Matrix4x4 pelvisSkin, in Matrix4x4 thighSkin) =>
        Vector3.Transform(bind, pelvisSkin) * 0.75f + Vector3.Transform(bind, thighSkin) * 0.25f;

    public void Step(Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world, bool ragdoll)
    {
        if (_off || !GluteConfig.On || _h.IsClosed) return;
        if (bones.Length <= Math.Max(_r, Math.Max(_pelvis, Math.Max(_thighL, _thighR)))) return;
        if (ragdoll || States.ChestRelease(_state, out _))
        {
            if (!_released) { _released = true; Interlocked.Increment(ref Releases); }
            LeafCore.leaf_chest_reset(_h); _stepped = false;
            return;
        }
        _released = false;
        // stepping this frame: it keeps its place in a full table. Not before the release above (0.6.6, the user's 0.27.0 log 2026-12-06):
        // NPCs the state rules hide were marked drawn every frame without moving, filled the table and the player's spring was refused
        _drawnMs = Now();
        bool snap = previous.Length == bones.Length && previous[_pelvis].Equals(bones[_pelvis]) && previous[_l].Equals(bones[_l]);
        var restL = Rest(_bindL, bones[_pelvis], bones[_thighL]);
        var restR = Rest(_bindR, bones[_pelvis], bones[_thighR]);
        double t = ClothClock.GameSeconds; float dt;
        if (!_stepped) { dt = 0; _tLast = t; } else { double d = t - _tLast; if (d > 0) _tLast = t; else d = 0; dt = (float)d; }
        if (dt > 0 || !_stepped)
        {
            if (!Matrix4x4.Decompose(world, out _, out var qWorld, out var pWorld)) return;
            if (!_haveOrigin || Vector3.Distance(pWorld, _origin) > Leaf.RebaseDistance)
            {
                if (_haveOrigin) LeafCore.leaf_chest_reset(_h);
                _origin = new Vector3(MathF.Round(pWorld.X), MathF.Round(pWorld.Y), MathF.Round(pWorld.Z)); _haveOrigin = true;
            }
            var w = world; w.Translation -= _origin;
            var pl = Vector3.Transform(restL, w); var pr = Vector3.Transform(restR, w);
            if (!Matrix4x4.Decompose(bones[_pelvis], out _, out var qSkin, out _)) return;
            var qPelvisWorld = Quaternion.Normalize(qWorld * Quaternion.Normalize(qSkin * _pelvisBind));
            var m = Matrix4x4.CreateFromQuaternion(qPelvisWorld);   // world -> Pelvis-local (the spring's frame)
            float* pW = stackalloc float[6] { pl.X, pl.Y, pl.Z, pr.X, pr.Y, pr.Z };
            float* rinv = stackalloc float[9] { m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33 };
            float* up = stackalloc float[3] { _up.X, _up.Y, _up.Z };
            float* inn = stackalloc float[3] { _in.X, _in.Y, _in.Z };
            var prm = GluteConfig.Params(GluteConfig.Preset);
            float gluteScale = LookBulgeLink.Of(_asset).GluteScale;
            if (MathF.Abs(gluteScale - 1f) > 1e-3f)
            {
                prm.Gain *= gluteScale; prm.MaxUp *= gluteScale; prm.MaxSide *= gluteScale; prm.MaxIn *= MathF.Min(gluteScale, 1.35f);
            }
            _capped = GluteTransfer.CapOf(_asset);
            if (_capped)
            {   // the rigid-layer cap: a plate layer over the glutes; the body moves at most RigidCap so nothing pokes through
                prm.MaxUp = MathF.Min(prm.MaxUp, GluteTransfer.RigidCap); prm.MaxSide = MathF.Min(prm.MaxSide, GluteTransfer.RigidCap); prm.MaxIn = MathF.Min(prm.MaxIn, GluteTransfer.RigidCap);
            }
            int rc;
            try { fixed (float* off = _offs) rc = LeafCore.leaf_chest_step(_h, &prm, pW, rinv, up, inn, dt, off); }
            catch (ObjectDisposedException) { _off = true; return; }   // retired while this frame ran
            _stepped = true;
            if (rc != LeafCore.Ok) { _off = true; Interlocked.Increment(ref Faults); Leaf.Fault("glute", LeafCore.LastError()); return; }
            BookStep();
        }
        else Interlocked.Increment(ref Held);
        if (!Matrix4x4.Decompose(bones[_pelvis], out var sSkin, out var qS, out _)) return;
        var qDer = Quaternion.Normalize(qS * _pelvisBind);
        float sc = sSkin.Y;
        var dl = Vector3.Transform(new Vector3(_offs[0], _offs[1], _offs[2]) * sc, qDer) + (restL - Vector3.Transform(_bindL, bones[_l]));
        var dr = Vector3.Transform(new Vector3(_offs[3], _offs[4], _offs[5]) * sc, qDer) + (restR - Vector3.Transform(_bindR, bones[_r]));
        if (!float.IsFinite(dl.X + dl.Y + dl.Z + dr.X + dr.Y + dr.Z)) { Interlocked.Increment(ref NonFinite); return; }
        bones[_l].Translation += dl; bones[_r].Translation += dr;
        if (snap) { previous[_l] = bones[_l]; previous[_r] = bones[_r]; }
        Interlocked.Increment(ref Writes);
    }

    public (Vector3 L, Vector3 R) LastOffsets => (new Vector3(_offs[0], _offs[1], _offs[2]), new Vector3(_offs[3], _offs[4], _offs[5]));
}

/// <summary>The extras' Repose step: the glute spring and the tail (the body-chains spring, "tail" preset).</summary>
public static class BodyExtrasDrive
{
    static readonly ConditionalWeakTable<object, BodyChainDriver> s_tails = new();
    public static long TailSteps;

    /// <summary>The tail's links on the extended rig (bone k -> k + 1; the tip follows the last link).</summary>
    public static (ChainLink[] Links, int[] Follows) TailLinks(ExtRig ext)
    {
        var x = ext.Extras!; var rig = ext.Rig;
        int first = ext.ExtrasBase + x.Tail, nbn = x.TailBones;
        var links = new List<ChainLink>(); var follows = new int[rig.BoneCount]; Array.Fill(follows, -1);
        for (int k = 0; k + 1 < nbn; k++)
        {
            float len = Vector3.Distance(rig.BindPosition[first + k], rig.BindPosition[first + k + 1]);
            follows[first + k] = links.Count;
            links.Add(new ChainLink(first + k, first + k + 1, k - 1, x.TailAnchor, len, 0));
        }
        if (nbn >= 2) follows[first + nbn - 1] = links.Count - 1;
        return (links.ToArray(), follows);
    }

    public static void Step(object state, object asset, ExtRig ext, Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world, bool ragdoll)
    {
        var x = ext.Extras;
        if (x is null) return;
        if (SpeedCut.Off)
        {   // physics while sped up: the glute / belly springs and the tail driver let go (their bones rest on the bind); fresh ones at 1x
            GluteChar.Drop(state);
            BellyChar.Drop(state);
            PartChar.Drop(state);
            if (s_tails.TryGetValue(state, out _)) s_tails.Remove(state);
            return;
        }
        if (x.Glute >= 0) GluteChar.For(state, asset, ext, ext.ExtrasBase + x.Glute)?.Step(bones, previous, world, ragdoll);
        if (x.Belly >= 0) BellyChar.For(state, asset, ext, ext.ExtrasBase + x.Belly)?.Step(bones, previous, world, ragdoll);
        if (x.Part >= 0) PartChar.For(state, asset, ext, ext.ExtrasBase + x.Part, x.PartScale)?.Step(bones, previous, world, ragdoll);
        if (x.Tail >= 0 && x.TailBones >= 2 && !ragdoll)
        {
            if (!s_tails.TryGetValue(state, out var drv))
            {
                var (links, follows) = TailLinks(ext);
                drv = new BodyChainDriver(links, follows, ext.Rig.BindPosition, ChainSpring.Tail);
                s_tails.AddOrUpdate(state, drv);
                Leaf.LogRule("auto-tail running " + x.BodyMesh, $"LEAF auto-tail running on a '{x.BodyMesh}' character: {links.Length} link(s), the tail spring, every drawn frame");
            }
            drv.Step(bones, world, ClothClock.GameSeconds);
            Interlocked.Increment(ref TailSteps);
        }
    }
}
