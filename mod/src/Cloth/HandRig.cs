// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The hand-rigged poncho (user 2026-11-17: "Yes, port the hand rig"; parity G8 / G9): the garment's leaf.json rig_mesh and its skeleton, as
// RE_Kenshi draws it, instead of the auto-rig. This file is the part that needs no cape solver: it loads the rig skeleton (Kenshi's body bones
// + the LEAF_cloth_* grid bones, Rig Convention names) and the rig mesh, and turns them into a manual segment of the extended rig (the same
// path as the beads, BeadSpec Kind "cape"): the cloth bones in skeleton order with their parent names and LOCAL bind pose, and the mesh's
// bone indices renumbered from the rig skeleton's own numbering to the extended rig's (body bones by NAME, cloth bones nb + k; MeshRemap.Map).
// The cape step (CapeStep.h -> leafcore leaf_cape_*, then RigPatches.CapeStep) drives the bones; until it exists RigStore.HandRigReady is
// false and the game keeps the auto-rig (0.4.6). Every refusal names its reason.
using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;

namespace PZA.LEAF.Meitou.Cloth;

public static class HandRig
{
    public const string Kind = "cape";
    static readonly ConcurrentDictionary<string, Lazy<(BeadSpec? Spec, string Why)>> s_cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The worn mesh's hand rig as a manual segment (cached per rig mesh + body skeleton); null with the reason.</summary>
    public static BeadSpec? Spec(string wornName, string rigMeshPath, SkeletonRig body, string bodySkelName, out string why)
    {
        var r = s_cache.GetOrAdd(rigMeshPath + "|" + bodySkelName, _ => new Lazy<(BeadSpec?, string)>(() =>
        {
            try { return Make(wornName, rigMeshPath, body); }
            catch (Exception e) { return (null, e.GetType().Name + ": " + e.Message); }
        })).Value;
        why = r.Why;
        return r.Spec;
    }

    static (BeadSpec?, string) Make(string wornName, string rigMeshPath, SkeletonRig body)
    {
        byte[] meshBytes = File.ReadAllBytes(rigMeshPath);
        var mesh = OgreMeshReader.Read(meshBytes);
        string? skelName = mesh.SkeletonName;
        if (string.IsNullOrEmpty(skelName)) return (null, "the rig mesh links no skeleton");
        string skelPath = Path.Combine(Path.GetDirectoryName(rigMeshPath)!, Path.GetFileName(skelName));
        if (!File.Exists(skelPath)) return (null, $"rig skeleton {Path.GetFileName(skelName)} not next to the rig mesh");
        var skel = OgreSkeletonReader.Read(File.ReadAllBytes(skelPath));

        int nb = body.BoneCount;
        var bodyByName = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int h = 0; h < nb; h++) if (body.ByHandle[h] is { } b) bodyByName.TryAdd(b.Name, h);
        var byHandle = skel.Bones.ToDictionary(b => (int)b.Handle);
        var cloth = skel.Bones.Where(b => !bodyByName.ContainsKey(b.Name)).OrderBy(b => b.Handle).ToList();
        if (cloth.Count == 0) return (null, "the rig skeleton has no bones beyond the body's");
        // the bind check: the rig skeleton's body bones must sit where Meitou's body bind puts them (else the cloth hangs off by that much)
        var rigBind = new SkeletonRig(skel);
        float dpos = 0;
        foreach (var b in skel.Bones)
            if (bodyByName.TryGetValue(b.Name, out int bh) && rigBind.Handle(b.Name) is int rh)
                dpos = MathF.Max(dpos, Vector3.Distance(rigBind.BindPosition[rh], body.BindPosition[bh]));
        if (dpos > 0.05f) return (null, $"the rig skeleton's body bones sit up to {dpos.ToString("0.###", CultureInfo.InvariantCulture)} units off Meitou's body bind");

        var clothIndex = new Dictionary<int, int>();
        var bones = new List<BeadBone>(cloth.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in cloth)
        {
            if (b.Parent is not { } ph || !byHandle.TryGetValue(ph, out var pb)) return (null, $"cloth bone '{b.Name}' has no parent");
            if (!bodyByName.ContainsKey(pb.Name) && !seen.Contains(pb.Name)) return (null, $"cloth bone '{b.Name}' hangs from '{pb.Name}', not a body bone or an earlier cloth bone");
            clothIndex[b.Handle] = bones.Count;
            bones.Add(new BeadBone(b.Name, pb.Name, b.Position, b.Orientation));
            seen.Add(b.Name);
        }
        // the mesh: rig-skeleton handles -> extended-rig handles (body by name, cloth after the body: nb + k; a later segment base is MeshRemap.Shift's)
        var map = new Dictionary<int, int>();
        foreach (var b in skel.Bones)
            map[b.Handle] = bodyByName.TryGetValue(b.Name, out int h) ? h : clothIndex.TryGetValue(b.Handle, out int k) ? nb + k : -1;
        var (remapped, moved, kept) = MeshRemap.Map(meshBytes, i => map.TryGetValue(i, out int v) && v >= 0 ? v : throw new InvalidDataException($"the rig mesh weights bone {i}, unknown to its skeleton"));
        string outPath = Path.Combine(Leaf.RigFilesDir.Length > 0 ? Leaf.RigFilesDir : Path.GetTempPath(), Path.GetFileNameWithoutExtension(rigMeshPath) + ".hand.mesh");
        WriteIfChanged(outPath, remapped);
        var spec = new BeadSpec { WornName = wornName, Kind = Kind, RigMeshPath = outPath, RigMeshBytes = remapped, Bones = [.. bones], Tag = skelPath };
        string note = $"{Path.GetFileName(rigMeshPath)} + {Path.GetFileName(skelPath)}: {bones.Count} cloth bones, mesh weights moved {moved} / kept {kept}, " +
                      $"body bind within {dpos.ToString("0.#####", CultureInfo.InvariantCulture)}";
        Leaf.Log(Strings.Format("log.hand_rig", wornName, note));
        return (spec, note);
    }

    static void WriteIfChanged(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path) && new FileInfo(path).Length == bytes.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) return;
        string tmp = path + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, path, overwrite: true);
    }

    public static void ResetForCheck() => s_cache.Clear();
}
