// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// WP-F (docs/beads-route.md section 2): which bead item a look wears, its chain bones and its strand mesh, handed to W4's extended rig as a
// BeadSpec (RigPatches.BeadProvider).
//   - Prayer Beads: an ARMOUR with a skinned worn mesh (okranite_beads_m/_f.mesh): the R2 swap replaces it with the strand (this also hides
//     Kenshi's rigid necklace, the plugin's PrayerHideWorn).
//   - Radiant Beads: a belt ITEM with no worn mesh; Meitou keeps it in Loadout.Carried and draws only its light (MeitouClient ae1a402,
//     src/Meitou.Data/Characters/Loadout.cs:126). Found through its carried light (CharacterAppearance.Lights, Light.BuildingId = the item's
//     id); BeadPatches injects a stand-in part (okr_hidden.mesh) during AddItemParts, and R2 swaps that.
// Bones: LEAF_chain_okr_<kind>_01 .. _NN (beads), the last one the medallion; bind spots = the plugin's rest pose (Radiant) or
// NecklaceShape.h's BIND (Prayer, from leafcore). Every copy in the strand is weighted 1.0 to its bone, so the skin matrix carries all motion.
using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data.Characters;
using Meitou.Data;
using PZA.LEAF.Meitou.Cloth;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Beads;

/// <summary>What BeadChar needs about one bead segment (BeadSpec.Tag).</summary>
public sealed class BeadInfo
{
    public required BeadKind Kind;
    public required int Beads;                 // drawn beads (9 / 22); bones = Beads + 1 (the medallion last)
    public required Vector3[] Bind;            // Beads + 1 bind spots, model space (what the strand mesh's copies sit on)
    public required string RecordId;
}

public static class BeadSpecs
{
    static readonly ConcurrentDictionary<string, Lazy<byte[]?>> s_mesh = new(StringComparer.OrdinalIgnoreCase);
    public static int Made, Refused;

    /// <summary>RigPatches.BeadProvider: 0-2 bead segments for this look.</summary>
    public static IReadOnlyList<BeadSpec> For(CharacterAppearance look, CharacterRigs rigs, SkeletonRig body, string skelName)
    {
        if (!BeadConfig.On) return [];
        var list = new List<BeadSpec>();
        if (IsRadiantLook(look, rigs) is { } rid && Make(BeadKind.Radiant, RadiantStandInKey, rid, rigs, body, skelName) is { } r) list.Add(r);
        if (BeadConfig.Prayer)
            foreach (var part in look.Parts)
            {
                if (part.Mode != AttachMode.SharedSkeleton || !IsPrayerRecord(part.Record)) continue;
                string? worn = rigs.FindMesh(part.Mesh) is { } wp ? Path.GetFileName(wp) : null;
                if (worn is null || !worn.StartsWith(BeadItems.PrayerMeshPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                if (Make(BeadKind.Prayer, worn, part.Record.StringId, rigs, body, skelName) is { } p) list.Add(p);
                break;
            }
        return list;
    }

    public const string RadiantStandInKey = BeadItems.RadiantStandIn;

    static bool IsPrayerRecord(GameRecord? r) => r is not null && (r.StringId == BeadItems.PrayerId || r.Name == BeadItems.PrayerName);

    /// <summary>The Radiant record's id when the look carries its light (Meitou's only trace of a worn belt ITEM); null otherwise.</summary>
    public static string? IsRadiantLook(CharacterAppearance look, CharacterRigs rigs)
    {
        foreach (var cl in look.Lights)
        {
            string id = cl.Light.BuildingId;
            if (id == BeadItems.RadiantId) return id;
            if (rigs.Database.Find(id) is { Name: BeadItems.RadiantName }) return id;
        }
        return null;
    }

    /// <summary>One bead segment (also the offline check's entry): the strand mesh, the bones, the bind spots.</summary>
    public static BeadSpec? Make(BeadKind kind, string wornName, string recordId, CharacterRigs rigs, SkeletonRig body, string skelName)
    {
        string kn = BeadItems.Name(kind);
        int n = BeadItems.Beads(kind), nb = body.BoneCount;
        string parentName = kind == BeadKind.Prayer ? "Bip01 Spine2" : "Bip01 Pelvis";
        if (body.Handle(parentName) is not int parent) { Refuse(kind, $"the body skeleton {skelName} has no {parentName}"); return null; }

        // bind spots (model space)
        var bind = new Vector3[n + 1];
        if (kind == BeadKind.Radiant)
        {
            var hip = body.BindPosition[parent] + new Vector3(BeadConst.HipX, BeadConst.HipY, BeadConst.HipZ);
            for (int i = 0; i < n; i++) bind[i] = hip + new Vector3(0, -BeadConst.BeadSpacing * (i + 1), 0);
            bind[n] = bind[n - 1] + new Vector3(0, -BeadConst.MedallionGap, 0);
        }
        else
        {
            for (int i = 0; i < n; i++) bind[i] = NeckTables.Bind[i + 1];   // particles 1..22 (0 and 23 are the pins)
            bind[n] = (NeckTables.Bind[11] + NeckTables.Bind[12]) * 0.5f + new Vector3(0, -BeadConst.MedallionGap, 0);
        }

        byte[]? mesh = s_mesh.GetOrAdd(kn + "|" + nb + "|" + skelName, _ => new Lazy<byte[]?>(() => StrandMesh(kind, rigs, nb, skelName, bind))).Value;
        if (mesh is null) return null;
        string meshPath = Path.Combine(Leaf.RigFilesDir, $"leaf_beads_{kn}_{nb}.mesh");
        try { WriteIfChanged(meshPath, mesh); }
        catch (Exception e) { Refuse(kind, $"cannot write {meshPath}: {e.GetType().Name}: {e.Message}"); return null; }

        // bones: every bead bone on the parent, at its bind spot, model bind rotation identity (local = the parent's bind inverse)
        var pRotInv = body.BindRotationInverse[parent];
        var pPos = body.BindPosition[parent];
        var pScale = body.BindScale[parent];
        var bones = new BeadBone[n + 1];
        for (int i = 0; i <= n; i++)
        {
            var local = Vector3.Transform(bind[i] - pPos, pRotInv) / pScale;
            bones[i] = new BeadBone($"LEAF_chain_okr_{kn}_{i + 1:00}", parentName, local, pRotInv);
        }
        Interlocked.Increment(ref Made);
        Leaf.LogRule("beads spec " + kn, Strings.Format("beads.spec", kn, wornName, n, Path.GetFileName(meshPath), skelName));
        return new BeadSpec
        {
            WornName = wornName, Kind = kn, RigMeshPath = meshPath, RigMeshBytes = mesh, Bones = bones,
            Tag = new BeadInfo { Kind = kind, Beads = n, Bind = bind, RecordId = recordId },
        };
    }

    static byte[]? StrandMesh(BeadKind kind, CharacterRigs rigs, int firstHandle, string skelName, Vector3[] bind)
    {
        byte[]? Read(string name)
        {
            string? p = rigs.FindMesh(BeadItems.ModFolder + name) ?? rigs.FindMesh(name);
            return p is not null && File.Exists(p) ? File.ReadAllBytes(p) : null;
        }
        var a = Read(BeadItems.MeshBeadA);
        if (a is null) { Refuse(kind, $"{BeadItems.MeshBeadA} not found (the Okranite Radiant Beads mod must be in the load order)"); return null; }
        var b = Read(BeadItems.MeshBeadB); var m = Read(BeadItems.MeshMedallion);
        if (m is null) { Refuse(kind, $"{BeadItems.MeshMedallion} not found"); return null; }
        var xyz = new float[3 * bind.Length];
        for (int i = 0; i < bind.Length; i++) { xyz[3 * i] = bind[i].X; xyz[3 * i + 1] = bind[i].Y; xyz[3 * i + 2] = bind[i].Z; }
        var bytes = LeafCore.BeadsMesh((int)kind, a, b, m, firstHandle, skelName, xyz, null, 1f, out var info, out var err);
        if (bytes is null) { Refuse(kind, "leaf_beads_mesh: " + err); return null; }
        Leaf.Log(Strings.Format("beads.mesh", BeadItems.Name(kind), info.Beads, info.Copies, info.Subs, info.Vertices, info.Triangles, firstHandle, b is null ? " (no ochre mesh: all bone beads)" : ""));
        return bytes;
    }

    static void Refuse(BeadKind k, string why)
    {
        Interlocked.Increment(ref Refused);
        Leaf.LogRule("beads refused " + BeadItems.Name(k), Strings.Format("beads.refused", BeadItems.Name(k), why));
    }

    static void WriteIfChanged(string path, byte[] bytes)
    {
        if (File.Exists(path) && new FileInfo(path).Length == bytes.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, path, overwrite: true);
    }
}
