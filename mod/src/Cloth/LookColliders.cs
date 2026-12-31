// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Pack and weapon colliders for a look's garments (user 2026-11-17: on by default on Meitou, toggleable; "Cloth over packs" / "Cloth over
// weapons"). Per look (CharacterAsset), once, at Build: capsules carried by body bones, in the MODEL BIND frame (leafcore ABI 12,
// leaf_driver_set_extra_caps), at most 8:
// Since 0.4.5 the plugin's own rules (LEAF d6c2bac, through leafcore ABI 13), so both games shape the capsules the same:
//   - a worn pack (the backpack slot / a container / a pack name, AND rigid: the plugin's test): leaf::decide::PackBagCaps (leaf_pack_bag_caps):
//     only the main-bone vertices behind the back (the straps share the bone), a 3-97 percentile box, 1-2 upright capsules on the main bone;
//   - a stowed weapon at the back / back2 / hip point (sheath and blade parts): leaf::capemath::CapsuleFromBox on the mesh's box
//     (leaf_capsule_from_box; no collider when the box is not sane, F85), through the part's Offset and the attach bone's bind pose.
// Every garment driver of the look (not a pack's own tassel driver) gets them, filtered by LeafLive.Current.Backpack / Weapons, again whenever
// those change or the driver is new. Every rule logs (the look's capsule list once; a refusal; the 5 s pushes line).
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq.Expressions;
using System.Numerics;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

/// <summary>Value-type key for a look's extra capsule set and toggle state (avoids boxing tuples per frame).</summary>
public readonly record struct ExtraCapsKey(LookCaps? Caps, bool Backpack, bool Weapons, bool IsSet);

public sealed record LookCaps(LeafBoneCap[] Caps, string Summary)
{
    /// <summary>What is worn under a hand-made back cape (BackFit); only capes take these.</summary>
    public LeafBoneCap[] Clothes { get; init; } = [];
}

public static class LookColliders
{
    static readonly ConditionalWeakTable<object, LookCaps> s_byAsset = new();
    static readonly ConcurrentDictionary<string, byte[]?> s_skelCache = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<(string Path, string SkelPath, int Bones), (LeafBoneCap[] Caps, string Why)> s_packCache = new(PackKeyComparer.Instance);
    static readonly ConcurrentDictionary<string, WeaponBox?> s_weaponBoxCache = new(StringComparer.OrdinalIgnoreCase);
    static readonly string[] s_weaponPoints = ["back", "back2", "hip"];
    public static int Looks, Applied, Refused;

    internal readonly record struct WeaponBox(Vector3 Min, Vector3 Max);

    /// <summary>Case-insensitive path comparison on the tuple key without allocating lowercased strings.</summary>
    sealed class PackKeyComparer : IEqualityComparer<(string Path, string SkelPath, int Bones)>, System.Collections.IEqualityComparer
    {
        public static readonly PackKeyComparer Instance = new();
        public bool Equals((string Path, string SkelPath, int Bones) x, (string Path, string SkelPath, int Bones) y) =>
            string.Equals(x.Path, y.Path, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.SkelPath, y.SkelPath, StringComparison.OrdinalIgnoreCase)
            && x.Bones == y.Bones;
        public int GetHashCode((string Path, string SkelPath, int Bones) obj) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Path), StringComparer.OrdinalIgnoreCase.GetHashCode(obj.SkelPath), obj.Bones);
        bool System.Collections.IEqualityComparer.Equals(object? x, object? y) => x is ValueTuple<string, string, int> a && y is ValueTuple<string, string, int> b && Equals((a.Item1, a.Item2, a.Item3), (b.Item1, b.Item2, b.Item3));
        int System.Collections.IEqualityComparer.GetHashCode(object obj) => obj is ValueTuple<string, string, int> k ? GetHashCode((k.Item1, k.Item2, k.Item3)) : 0;
    }

    public static LookCaps? Of(object asset) => s_byAsset.TryGetValue(asset, out var c) ? c : null;

    internal static byte[]? ReadSkelCached(string? bodySkelPath)
    {
        // OnDisk BEFORE the cache: non-disk / run-time skeleton names never enter the long-lived cache.
        if (RunTimeMesh.OnDisk(bodySkelPath) is not { } path) return null;
        if (s_skelCache.TryGetValue(path, out var hit)) return hit;
        byte[]? bytes = null;
        try { bytes = File.ReadAllBytes(path); } catch { bytes = null; }
        if (bytes is null) return null;
        return s_skelCache.GetOrAdd(path, bytes);
    }

    internal static (LeafBoneCap[] Caps, string Why) PackCapsCached(string path, string? bodySkelPath, byte[]? skelBytes, int boneCount)
    {
        // Non-disk mesh names are never put into s_packCache (they compute directly; PackCaps returns empty for non-disk paths).
        if (RunTimeMesh.OnDisk(path) is not { } diskPath)
        {
            var uncached = PackCaps(path, skelBytes, boneCount, out string whyU);
            return (uncached, whyU);
        }
        string skelKey = skelBytes is not null ? (RunTimeMesh.OnDisk(bodySkelPath) ?? "") : "";
        var key = (Path: diskPath, SkelPath: skelKey, Bones: boneCount);
        if (s_packCache.TryGetValue(key, out var hit)) return hit;
        var got = PackCaps(diskPath, skelBytes, boneCount, out string why);
        return s_packCache.GetOrAdd(key, (got, why));
    }

    /// <summary>Build postfix (render thread): the look's capsules, from its parts (CharacterAppearance) and the asset's bone-attached parts.</summary>
    public static void Build(object asset, CharacterAppearance look, CharacterRigs rigs, ExtRig ext, string? bodySkelPath)
    {
        byte[]? skelBytes = ReadSkelCached(bodySkelPath);
        var caps = new List<LeafBoneCap>();
        var notes = new List<string>();
        var inv = CultureInfo.InvariantCulture;
        var body = ext.Body;
        // packs
        foreach (var part in look.Parts)
        {
            if (caps.Count >= LeafCore.MaxExtraCaps) break;
            if (part.Mode != AttachMode.SharedSkeleton || !ClothDecide.IsPack(part)) continue;
            string file = Path.GetFileName(part.Mesh);
            if (rigs.FindMesh(part.Mesh) is not { } path) { notes.Add($"pack {file}: mesh not found"); continue; }
            var (got, why) = PackCapsCached(path, bodySkelPath, skelBytes, body.BoneCount);
            if (got.Length == 0) { notes.Add($"pack {file}: none ({why})"); continue; }
            foreach (var pc in got) if (caps.Count < LeafCore.MaxExtraCaps) caps.Add(pc);
            notes.Add($"pack {file}: {got.Length} on {Bone(body, got[0].Bone)}, r {string.Join("/", got.Select(g => g.R.ToString("0.##", inv)))}");
        }
        // stowed weapons
        var assetParts = AssetParts(asset);
        var used = new HashSet<object>();
        foreach (var part in look.Parts)
        {
            if (part.Mode != AttachMode.Bone || part.Point is not { } pt || !s_weaponPoints.Contains(pt)) continue;
            if (part.Record.Type is not (global::Meitou.Data.Fcs.FcsRecordType.Weapon or global::Meitou.Data.Fcs.FcsRecordType.Crossbow)) continue;
            string label = $"{part.Record.Type} '{part.Record.Name}' .{part.Field}";
            var ap = assetParts.FirstOrDefault(a => !used.Contains(a.Obj) && a.Label == label);
            if (ap.Obj is null) { notes.Add($"weapon {label}: no drawn part"); continue; }
            used.Add(ap.Obj);
            if (caps.Count >= LeafCore.MaxExtraCaps) { notes.Add($"weapon {label}: over the {LeafCore.MaxExtraCaps}-capsule limit"); continue; }
            if (ap.Bone < 0 || ap.Bone >= body.BoneCount || rigs.FindMesh(part.Mesh) is not { } wpath) { notes.Add($"weapon {label}: bone {ap.Bone} / mesh not found"); continue; }
            if (WeaponCap(wpath, ap.Bone, ap.Offset, body) is not { } w) { notes.Add($"weapon {label}: mesh unreadable"); continue; }
            caps.Add(w.Cap);
            notes.Add($"weapon {part.Record.Name} .{part.Field} at {pt} on {Bone(body, ap.Bone)}: length {w.Len.ToString("0.#", inv)}, r {w.Cap.R.ToString("0.##", inv)}");
        }
        // Body Sliders / LookBulge integration: inflate torso & pelvis colliders when a look has outward bulges
        var bulges = LookBulgeLink.Build(asset, look, body);
        foreach (var bc in bulges.ClothCaps) if (caps.Count < LeafCore.MaxExtraCaps) caps.Add(bc);
        if (bulges.ClothCaps.Length > 0) notes.Add($"bulges: {bulges.Summary}");
        var clothesUnder = ClothesUnder(look, rigs, ext);
        if (bulges.BackCaps.Length > 0) clothesUnder = [.. clothesUnder, .. bulges.BackCaps];
        var lc = new LookCaps([.. caps], notes.Count == 0 ? "none" : string.Join("; ", notes)) { Clothes = clothesUnder };
        s_byAsset.AddOrUpdate(asset, lc);
        Interlocked.Increment(ref Looks);
        Leaf.LogRule("look colliders", Strings.Format("log.look_caps", ext.Segments.Length > 0 ? string.Join(" + ", ext.Segments.Select(s => s.Cloth.WornName)) : "-",
            caps.Count(c => c.Kind == LeafCore.BoneCapPack), caps.Count(c => c.Kind == LeafCore.BoneCapWeapon), lc.Summary));
    }

    /// <summary>The clothes under a hand-made cape, as shapes for it to lie over (BackFit); none without such a cape.</summary>
    public static LeafBoneCap[] ClothesUnder(CharacterAppearance look, CharacterRigs rigs, ExtRig ext)
    {
        var capes = ext.Beads.Where(b => b.Spec.Kind == HandRig.Kind).Select(b => b.Spec.WornName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (capes.Count == 0 || !BackFit.On) return [];
        var caps = BackFit.Of(look.Parts.Where(p => p.Mode == AttachMode.SharedSkeleton && !(p.Slot is { } slot && ClothDecide.IgnoredSlot(slot)) && !ClothDecide.IsPack(p) && !capes.Contains(Path.GetFileName(p.Mesh)))
            .Select(p => rigs.FindMesh(p.Mesh)).OfType<string>(), ext.Body, out string fit);
        Leaf.LogRule("clothes under a cape", $"LEAF cape {string.Join(" + ", capes)}: {caps.Length} shape(s) of the clothes under it ({fit})");
        return caps;
    }

    /// <summary>Repose postfix: the look's capsules (filtered by the two switches) on every garment driver that does not have this set yet.</summary>
    public static void Apply(object asset, ClothChar?[] drivers)
    {
        var lc = Of(asset);
        var feel = LeafLive.Current;
        var key = new ExtraCapsKey(lc, feel.Backpack, feel.Weapons, true);
        foreach (var cc in drivers)
        {
            if (cc is null || cc.Seg.Cloth.Pack) continue;   // a pack's tassels already collide with their own bag
            if (cc.HasExtraCaps(key)) continue;
            var want = lc is null ? [] : lc.Caps.Where(c => c.Kind == LeafCore.BoneCapClothes || (c.Kind == LeafCore.BoneCapPack ? feel.Backpack : feel.Weapons)).ToArray();
            if (cc.SetExtraCapsCore(want, key)) Interlocked.Increment(ref Applied); else Interlocked.Increment(ref Refused);
        }
    }

    static string Bone(SkeletonRig r, int h) => h >= 0 && h < r.BoneCount && r.ByHandle[h] is { } b ? b.Name : "#" + h;

    /// <summary>The plugin's pack capsules for one worn pack (leaf_pack_bag_caps = PackBagCaps), only for a rigid pack (DominanceOf), as the plugin.</summary>
    public static unsafe LeafBoneCap[] PackCaps(string path, byte[]? bodySkel, int nb, out string why)
    {
        if (RunTimeMesh.OnDisk(path) is null) { why = "mesh file not on disk"; return []; }
        byte[] bytes = File.ReadAllBytes(path);
        if (!LeafCore.Decide(bytes, null, out var info, out string err)) { why = "mesh: " + err; return []; }
        if (info.Rigid == 0) { why = "not rigid (the plugin's pack test)"; return []; }
        var o = stackalloc LeafBoneCap[2];
        for (int k = 0; k < 2; k++) o[k].Size = (uint)sizeof(LeafBoneCap);
        int n;
        fixed (byte* m = bytes) fixed (byte* sk = bodySkel)
            n = LeafCore.leaf_pack_bag_caps(m, (nuint)bytes.Length, bodySkel is { Length: > 0 } ? sk : null, (nuint)(bodySkel?.Length ?? 0), o, 2);
        if (n <= 0) { why = n < 0 ? "leafcore: " + LeafCore.LastError() : "no bag behind the back"; return []; }
        var list = new List<LeafBoneCap>();
        for (int k = 0; k < n && k < 2; k++) if (o[k].Bone >= 0 && o[k].Bone < nb) list.Add(o[k]);
        why = list.Count == n ? "" : "bone outside the body";
        return [.. list];
    }

    static IEnumerable<(Vector3[] Pos, List<OgreBoneAssignment> Asg)> Blocks(OgreMesh m)
    {
        if (m.SharedVertexData?.ReadPositions() is { } sp) yield return (sp, m.BoneAssignments);
        foreach (var s in m.SubMeshes)
            if (!s.UseSharedVertices && s.VertexData?.ReadPositions() is { } p) yield return (p, s.BoneAssignments);
    }

    /// <summary>A pack without a tassel rig: one upright capsule round the vertices whose strongest bone is the mesh's main bone (bind frame).</summary>
    public static unsafe LeafBoneCap? PackBox(string path, int nb)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (!LeafCore.Decide(bytes, null, out var info, out _) || info.TopBone < 0 || info.TopBone >= nb) return null;
        var m = OgreMeshReader.Read(bytes);
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue); int n = 0;
        foreach (var (pos, asg) in Blocks(m))
        {
            var bw = new float[pos.Length]; var bb = new int[pos.Length]; Array.Fill(bb, -1);
            foreach (var a in asg) if (a.VertexIndex < pos.Length && a.Weight > bw[a.VertexIndex]) { bw[a.VertexIndex] = a.Weight; bb[a.VertexIndex] = a.BoneIndex; }
            for (int v = 0; v < pos.Length; v++) if (bb[v] == info.TopBone) { lo = Vector3.Min(lo, pos[v]); hi = Vector3.Max(hi, pos[v]); n++; }
        }
        if (n < 8) return null;
        var size = hi - lo; var c = (lo + hi) / 2;
        float r = Math.Clamp(0.5f * MathF.Min(size.X, size.Z), 0.1f, 99f);
        float half = MathF.Max(0, size.Y / 2 - r);
        var cap = new LeafBoneCap { Size = (uint)sizeof(LeafBoneCap), Bone = info.TopBone, R = r, Kind = LeafCore.BoneCapPack };
        cap.A[0] = c.X; cap.A[1] = c.Y - half; cap.A[2] = c.Z;
        cap.B[0] = c.X; cap.B[1] = c.Y + half; cap.B[2] = c.Z;
        return cap;
    }

    /// <summary>A stowed weapon: the mesh's box, its longest axis as the capsule, through the part Offset and the bone's bind pose (model bind).</summary>
    internal static WeaponBox? WeaponBoxCached(string path)
    {
        // OnDisk BEFORE the cache: unique run-time mesh names are computed directly (uncached) and never stored in s_weaponBoxCache.
        if (RunTimeMesh.OnDisk(path) is not { } diskPath) return BoxOfFile(path);
        if (s_weaponBoxCache.TryGetValue(diskPath, out var hit)) return hit;
        var box = BoxOfFile(diskPath);
        return s_weaponBoxCache.GetOrAdd(diskPath, box);
    }

    static WeaponBox? BoxOfFile(string path)
    {
        try
        {
            if (RunTimeMesh.OnDisk(path) is null) return null;
            var m = OgreMeshReader.Read(File.ReadAllBytes(path));
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue); int n = 0;
            foreach (var (pos, _) in Blocks(m)) foreach (var v in pos) { lo = Vector3.Min(lo, v); hi = Vector3.Max(hi, v); n++; }
            return n == 0 ? null : new WeaponBox(lo, hi);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or IndexOutOfRangeException or EndOfStreamException or OgreFormatException) { return null; }
    }

    public static unsafe (LeafBoneCap Cap, float Len)? WeaponCap(string path, int bone, Matrix4x4 offset, SkeletonRig body)
    {
        if (WeaponBoxCached(path) is not { } bx) return null;
        // the plugin's rule (CapsuleFromBox): ends on the box faces along its longest side, r = half the middle side clamped to [0.4, 2.0];
        // not sane (NaN, inverted, > 100 units, a point) -> no collider (F85). Ends come back in the mesh's own frame.
        float* bmin = stackalloc float[3], bmax = stackalloc float[3], ea = stackalloc float[3], eb = stackalloc float[3]; float r;
        bmin[0] = bx.Min.X; bmin[1] = bx.Min.Y; bmin[2] = bx.Min.Z; bmax[0] = bx.Max.X; bmax[1] = bx.Max.Y; bmax[2] = bx.Max.Z;
        if (LeafCore.leaf_capsule_from_box(bmin, bmax, ea, eb, &r) != LeafCore.Ok) return null;
        var bind = Matrix4x4.CreateScale(body.BindScale[bone]) * Matrix4x4.CreateFromQuaternion(Quaternion.Inverse(body.BindRotationInverse[bone]))
                   * Matrix4x4.CreateTranslation(body.BindPosition[bone]);
        var toModel = offset * bind;
        var a = Vector3.Transform(new Vector3(ea[0], ea[1], ea[2]), toModel); var b = Vector3.Transform(new Vector3(eb[0], eb[1], eb[2]), toModel);
        float scale = new Vector3(toModel.M11, toModel.M12, toModel.M13).Length();   // the offset's / bind's uniform scale
        if (!(scale > 0) || !float.IsFinite(scale)) scale = 1;
        var cap = new LeafBoneCap { Size = (uint)sizeof(LeafBoneCap), Bone = bone, R = Math.Clamp(r * scale, 0.05f, 99f), Kind = LeafCore.BoneCapWeapon };
        cap.A[0] = a.X; cap.A[1] = a.Y; cap.A[2] = a.Z;
        cap.B[0] = b.X; cap.B[1] = b.Y; cap.B[2] = b.Z;
        return (cap, Vector3.Distance(a, b));
    }

    // CharacterAsset.Parts (internal AssetPart: Label, Bone, Offset), compiled once per type to avoid per-part FieldInfo boxing.
    static PartAccess? s_parts;
    sealed record PartAccess(
        Func<object, System.Collections.IEnumerable?> Parts,
        Func<object, string?> Label,
        Func<object, int> Bone,
        Func<object, Matrix4x4> Offset);

    static Func<object, T> FieldGetter<T>(Type owner, System.Reflection.FieldInfo? field, T fallback)
    {
        if (field is null) return _ => fallback;   // missing field: safe fallback once, never re-compile or throw on every look build
        var p = Expression.Parameter(typeof(object), "o");
        Expression body = Expression.Field(Expression.Convert(p, owner), field);
        if (body.Type != typeof(T)) body = Expression.Convert(body, typeof(T));
        return Expression.Lambda<Func<object, T>>(body, p).Compile();
    }

    static List<(object Obj, string Label, int Bone, Matrix4x4 Offset)> AssetParts(object asset)
    {
        var list = new List<(object, string, int, Matrix4x4)>();
        try
        {
            if (s_parts is null)
            {
                var assetType = asset.GetType();
                var pf = AccessTools.Field(assetType, "Parts");
                var apType = pf?.FieldType.GetGenericArguments().FirstOrDefault();
                if (pf is null || apType is null) return list;
                s_parts = new PartAccess(
                    FieldGetter<System.Collections.IEnumerable?>(assetType, pf, null),
                    FieldGetter<string?>(apType, AccessTools.Field(apType, "Label"), null),
                    FieldGetter<int>(apType, AccessTools.Field(apType, "Bone"), -1),
                    FieldGetter<Matrix4x4>(apType, AccessTools.Field(apType, "Offset"), Matrix4x4.Identity));
            }
            if (s_parts.Parts(asset) is { } parts)
                foreach (var ap in parts)
                    if (ap is not null)
                        list.Add((ap, s_parts.Label(ap)!, s_parts.Bone(ap), s_parts.Offset(ap)));
        }
        catch (Exception e) { Leaf.Exception("look colliders: asset parts", e); }
        return list;
    }
}
