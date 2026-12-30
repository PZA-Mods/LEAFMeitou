// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The garment's cloth rig and the character's extended rig.
//
// Which rig: leafcore's own auto-rig of the WORN mesh (leaf_rig_create = the plugin's acb::RunJob, the bone route). The plugin draws the poncho
// from its hand-made rig (leaf.json rig_mesh) with its cape solver (ChainRig.cpp UpdateCape, Ogre-bound); leafcore does not carry that solver,
// and no ABI addition can reach it without copying LEAF code. The bone route is the same acb::Driver the 46 game recordings replay bit-exactly
// through (W1), it needs no ABI change, and its rig mesh is made from the worn mesh, so its rest pose is the worn mesh's (F-b). Recorded in
// mod/W4-driver-glue.md.
//
// Extended rig (docs/rig-patch.md 1.7.2): a new OgreSkeleton holding the body skeleton's own bone objects (handles 0..nb-1, so the bind pose is
// exactly Meitou's), then the rig skeleton's cloth bones (nb..nb+nc-1), the body skeleton's own animations, and the body rig's linked animation
// sources (SkeletonRig._linked by reflection, so they are shared with Meitou's cache).
using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

/// <summary>One garment's cloth rig made by leafcore (shared by every wearer of that worn mesh on that body skeleton).</summary>
public sealed class ClothRig
{
    public required string WornName, WornPath, BodySkelName, BodySkelPath, Stem, RigMeshPath, RigSkeletonPath;
    public required nint Handle;   // leaf_rig*, kept for the session
    public required int Nb, Nc, Grids, Chains;
    public required float HangLen;
    public required string[] ClothNames;   // nc names, drive order = handles nb..nb+nc-1
    public required OgreSkeleton Skeleton;   // the rig's .skeleton (body bones, then cloth bones)
    public required LeafTuning Tuning;
    public required float Thigh;
    public FbMesh? WornMesh, RigMesh;   // for the F-b measurement (null: not read)
    public float CoverageMean = -1;     // mean cloth share of the rig mesh's vertices (-1: not measured)
    public int Kind;                    // leafcore's rig kind: 0 garment, 1 pack (strap tassels + bag colliders), 2 head (tails only; ABI 9)
    public int ArmourClass = -1, ArmourMaterial = -1;   // the item's class / material the rig was tuned with (-1 unknown)
    /// <summary>The drape recipe this rig was made with (leaf.json "drape", New cape rigs setting; 0 none).</summary>
    public int Drape;
    public bool Pack => Kind == LeafCore.KindPack;
    public bool Head => Kind == LeafCore.KindHead;
    public byte[] RigMeshBytes = [];    // the rig mesh as leafcore wrote it (cloth bones at nb..), for a shifted copy
    public readonly object CreateLock = new();   // leaf_driver_create shares the rig handle: one creator at a time
}

/// <summary>One garment inside an extended rig: its cloth bones sit at handles Base..Base+Cloth.Nc-1.</summary>
public sealed class Segment
{
    public required ClothRig Cloth;
    public required int Index, Base;
    public required string RigMeshPath;   // the rig mesh Meitou draws for it (a shifted copy when Base != nb)
    public FbMesh? RigMesh;               // that mesh for F-b (bones as in the extended rig)
}

/// <summary>One bone of a bead segment (WP-F): Ogre's bind convention, i.e. Position / Orientation LOCAL to the parent, which is a body bone
/// or an earlier bone of the same segment (by name).</summary>
public sealed record BeadBone(string Name, string Parent, Vector3 Position, Quaternion Orientation);

/// <summary>A bead segment as WP-F's provider hands it over (no rig job): the worn mesh it replaces (the R2 key: okranite_beads_m.mesh /
/// _f.mesh, or the Radiant's injected okr_hidden.mesh), its strand mesh made for handles from nb (shifted by MeshRemap when it sits later),
/// and its bones in drive order. Tag: WP-F's own data, carried untouched.</summary>
public sealed class BeadSpec
{
    public required string WornName, RigMeshPath, Kind;
    public required byte[] RigMeshBytes;
    public required BeadBone[] Bones;
    public object? Tag;
}

/// <summary>A bead segment inside an extended rig: its bones sit at handles Base..Base+Spec.Bones.Length-1; RigMeshPath is what R2 swaps in.</summary>
public sealed class BeadSegment
{
    public required BeadSpec Spec;
    public required int Index, Base;
    public required string RigMeshPath;
    public int Count => Spec.Bones.Length;
}

/// <summary>A body rig extended by the cloth bones of every LEAF garment the look wears (the poncho, then a backpack, ...).</summary>
public sealed class ExtRig
{
    public required SkeletonRig Rig, Body;
    public required Segment[] Segments;
    /// <summary>Bead segments (WP-F), after the cloth segments' handles; empty when the look wears no beads.</summary>
    public BeadSegment[] Beads = [];
    public ClothRig Cloth => Segments[0].Cloth;
    public required int Nb, Nc;   // body bones; ALL cloth bones of all segments (the body extras included)
    /// <summary>Body extras (glutes, auto-tail; BodyExtras.cs): their bones sit at ExtrasBase.. (= Nb), before every garment's; null: none.</summary>
    public BodyExtrasSpec? Extras;
    public int ExtrasBase;
    /// <summary>Handle -> group index (grid / chain) and parent name, for the leaf-dump rows.</summary>
    public required int[] Group;
    public required string[] GroupName;
    public required string[] ParentName;
    public required bool[] Pinned;
    /// <summary>Bind rotation in model space of every handle (for world rotations in leaf-dump).</summary>
    public required Quaternion[] BindRotation;
}

public static class RigStore
{
    static readonly ConcurrentDictionary<string, Lazy<ClothRig?>> s_cloth = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConditionalWeakTable<SkeletonRig, ConcurrentDictionary<string, Lazy<ExtRig?>>> s_ext = new();
    /// <summary>Extended rig by its SkeletonRig (what the renderer's asset carries), for the Repose patches.</summary>
    public static readonly ConditionalWeakTable<SkeletonRig, ExtRig> ByRig = new();

    /// <summary>leafcore can make a head-tails rig (rig kind head, WP-0 from LEAF c98059c). False until that ABI lands and is wired here.</summary>
    public const bool HeadKindReady = true;   // leafcore ABI 9 (WP-0, a88064f)

    /// <summary>A leaf.json rig_mesh is drawn from its hand rig (HandRig) and driven by the cape step. False until CapeStep.h / leaf_cape_* and
    /// RigPatches.CapeStep exist: the game kept the auto-rig stand-in up to 0.4.6; on from 0.5.0. The offline check exercises the hand-rig path directly.</summary>
    public static bool HandRigReady = true;   // 0.5.0 (user 2026-11-17 "Yes, install"): CapeChar on leafcore ABI 15

    public static int ClothRigs => s_cloth.Count(p => p.Value.IsValueCreated && p.Value.Value is not null);

    /// <summary>During live gameplay (after initial load), warm unseen auto-rig garments on a single low-priority background thread
    /// instead of stalling the render/build thread for 40-250 ms per new mesh on large armor overhauls (e.g. KUO).
    /// Disabled automatically during title screen, initial save load, and offline checks (ClothClock.SetForCheck).</summary>
    public static bool AsyncDuringPlay = true;
    static readonly ConcurrentDictionary<string, byte> s_bgQueued = new(StringComparer.OrdinalIgnoreCase);
    static readonly BlockingCollection<Lazy<ClothRig?>> s_bgQueue = new(64);
    static int s_bgStarted;

    static void EnqueueBackground(string key, Lazy<ClothRig?> lazy, string wornPath)
    {
        if (!s_bgQueued.TryAdd(key, 0)) return;
        if (Interlocked.CompareExchange(ref s_bgStarted, 1, 0) == 0)
        {
            var th = new Thread(() =>
            {
                foreach (var item in s_bgQueue.GetConsumingEnumerable())
                {
                    try { _ = item.Value; }
                    catch (Exception e) { Leaf.Exception("autorig bg", e); }
                }
            })
            { Name = "LEAF-AutoRig-BG", IsBackground = true, Priority = ThreadPriority.BelowNormal };
            th.Start();
        }
        if (s_bgQueue.TryAdd(lazy))
            Leaf.LogRule("autorig bg", $"LEAF auto-rig: warming '{Path.GetFileName(wornPath)}' in the background (no frame hitch)");
        else s_bgQueued.TryRemove(key, out _);   // the queue is full: asked again at the next build (it stayed "queued" and was never rigged)
    }

    /// <summary>The garment's rig (made once per worn mesh + body skeleton; null when leafcore says no, logged).</summary>
    /// <summary>kind: LeafCore.KindGarment / KindPack / KindHead (leaf_settings_from_ini's kind, ABI 9).</summary>
    /// <param name="find">the game's resource lookup (CharacterRigs.Find) for the skeleton the worn mesh links; null = the garment's own folder only.</param>
    public static ClothRig? Cloth(string wornPath, string bodySkelName, string bodySkelPath, int kind = LeafCore.KindGarment, int armourClass = -1, int armourMaterial = -1,
                                  Func<string, string?>? find = null, bool forceSheet = false, int pinMode = 0, bool wrapGrids = false, LeafJsonRules.RuleRegion[]? regions = null, int drape = 0)
    {
        string key = wornPath + "|" + bodySkelName + "|k" + kind + "|" + armourClass + "|" + armourMaterial + (forceSheet ? "|fs" : "") + (pinMode > 0 ? "|p" + pinMode : "") + (wrapGrids ? "|wr" : "") + (regions is { Length: > 0 } ? "|rg" + regions.Length : "") + (drape > 0 ? "|dr" + drape : "");
        var lazy = s_cloth.GetOrAdd(key,
            _ => new Lazy<ClothRig?>(() => MakeCloth(wornPath, bodySkelName, bodySkelPath, kind, armourClass, armourMaterial, find, forceSheet, pinMode, wrapGrids, regions, drape)));
        if (lazy.IsValueCreated) return lazy.Value;
        if (!Patches.PrepareAhead.OnWorker && AsyncDuringPlay && ClothClock.Fed && !ClothClock.OnTitle && ClothClock.Frames > 30)
        {
            EnqueueBackground(key, lazy, wornPath);
            return null;
        }
        return lazy.Value;
    }

    /// <summary>The skeleton the worn mesh links, when it is not the body's: (link name, file bytes). The plugin (AutoClothBones.cpp) reads it
    /// through Kenshi's resource system and the sandbox from the garment's folder; leafcore then maps the garment's weights to the body by bone
    /// name (Manskin.mesh links Manskin.skeleton, 30 bones none of which is a body bone: without it the weights land on the wrong bones).
    /// Name only (no bytes) when the file is not found: leafcore then treats the indices as the body's, as before.</summary>
    public static (string? Name, byte[]? Bytes, string? Path) GarmentSkeleton(string wornPath, string? link, string bodySkelName, Func<string, string?>? find)
    {
        if (string.IsNullOrEmpty(link)) return (null, null, null);
        string bare = Path.GetFileName(link);
        if (string.Equals(bare, bodySkelName, StringComparison.OrdinalIgnoreCase)) return (link, null, null);
        string? path = null;
        try { path = find?.Invoke(link) ?? (bare != link ? find?.Invoke(bare) : null); } catch { path = null; }
        if (path is null || !File.Exists(path))
        {
            string here = Path.Combine(Path.GetDirectoryName(wornPath) ?? "", bare);
            path = File.Exists(here) ? here : null;
        }
        if (path is null) return (link, null, null);
        try { return (link, File.ReadAllBytes(path), path); } catch { return (link, null, null); }
    }

    public static int KindOf(ClothKind k) => k switch { ClothKind.Pack => LeafCore.KindPack, ClothKind.Head => LeafCore.KindHead, ClothKind.Strips => LeafCore.KindStrips, _ => LeafCore.KindGarment };

    /// <summary>The body rig extended by the garment's cloth bones (once per body rig object and rig); null with a logged reason.</summary>
    public static ExtRig? Extended(SkeletonRig body, ClothRig cloth) => Extended(body, [cloth]);

    /// <summary>The body rig extended by several garments' cloth bones, in this order (once per body rig object and stem list).</summary>
    public static ExtRig? Extended(SkeletonRig body, IReadOnlyList<ClothRig> cloths) => Extended(body, cloths, []);

    /// <summary>The body rig extended by garments' cloth bones, then bead segments' bones (once per body rig object, stem list and bead list).</summary>
    public static ExtRig? Extended(SkeletonRig body, IReadOnlyList<ClothRig> cloths, IReadOnlyList<BeadSpec> beads) => Extended(body, cloths, beads, null);

    /// <summary>The same, with the body extras' bones first (right after the body's own; every garment's bones move up by their count).</summary>
    public static ExtRig? Extended(SkeletonRig body, IReadOnlyList<ClothRig> cloths, IReadOnlyList<BeadSpec> beads, BodyExtrasSpec? extras)
    {
        var table = s_ext.GetValue(body, _ => new ConcurrentDictionary<string, Lazy<ExtRig?>>(StringComparer.Ordinal));
        var list = cloths.ToArray(); var bl = beads.ToArray();
        string key = string.Join("+", list.Select(c => c.Stem)) + "|" + string.Join("+", bl.Select(b => $"{b.Kind}:{b.RigMeshPath}:{b.Bones.Length}")) + "|" + (extras?.RigMeshPath ?? "");
        return table.GetOrAdd(key, _ => new Lazy<ExtRig?>(() => MakeExt(body, list, bl, extras))).Value;
    }

    static unsafe ClothRig? MakeCloth(string wornPath, string bodySkelName, string bodySkelPath, int kind, int armourClass, int armourMaterial, Func<string, string?>? find, bool forceSheet = false, int pinMode = 0, bool wrapGrids = false, LeafJsonRules.RuleRegion[]? regions = null, int drape = 0)
    {
        bool pack = kind == LeafCore.KindPack;
        string worn = Path.GetFileName(wornPath);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        byte[] mesh = File.ReadAllBytes(wornPath), skel = File.ReadAllBytes(bodySkelPath);
        OgreMesh? wornMesh = null;
        try { wornMesh = OgreMeshReader.Read(mesh); } catch { wornMesh = null; }   // a bad mesh: leafcore says why below
        var (gsName, gsBytes, gsPath) = GarmentSkeleton(wornPath, wornMesh?.SkeletonName, bodySkelName, find);
        if (gsName is not null && !string.Equals(Path.GetFileName(gsName), bodySkelName, StringComparison.OrdinalIgnoreCase))
            Leaf.LogRule("rig job garment skeleton", "  rig job " + worn + ": links its own skeleton " + gsName + (gsBytes is null ? " (NOT FOUND: weights read as body bones)" : " (" + gsBytes.Length + " bytes from " + gsPath + ")"));
        byte[] gsb = gsBytes ?? [];

        // The plugin's own settings: rig params, tuning and leg thickness from a copy of LEAF.ini; the feel by armour class / material (GameTuning).
        var prm = LeafCore.DefaultParams();
        var tun = LeafCore.DefaultTuning();
        float thigh = 0.62f;
        if (Leaf.IniFound)
        {
            fixed (byte* ini = LeafCore.Z(Leaf.IniCopy))
                if (LeafCore.leaf_settings_from_ini(ini, kind, armourClass, armourMaterial, &prm, &tun, &thigh) != LeafCore.Ok)
                {
                    Leaf.Log(Strings.Format("log.ini_failed", Leaf.IniCopy, LeafCore.LastError()));
                    prm = LeafCore.DefaultParams(); tun = LeafCore.DefaultTuning(); thigh = 0.62f;
                }
        }
        if (forceSheet) prm.ForceSheet = 1;
        if (pinMode > 0) prm.PinMode = pinMode;
        if (wrapGrids) prm.WrapGrids = 1;
        if (drape > 0) prm.Drape = drape;
        if (regions is { Length: > 0 })
        {
            int nr = Math.Min(regions.Length, LeafJsonRules.MaxRegions);
            prm.RegionCount = nr;
            for (int ri = 0; ri < nr; ri++)
            {
                var r = regions[ri];
                prm.Regions.Set(ri, new LeafRigRegion { Type = r.Type, Lo0 = r.Lo0, Lo1 = r.Lo1, Lo2 = r.Lo2, Hi0 = r.Hi0, Hi1 = r.Hi1, Hi2 = r.Hi2 });
            }
        }
        if (pack && prm.PackStraps == 0) { prm.PackStraps = 1; Leaf.Log(Strings.Format("log.rig_override", worn, "packStraps 0 -> 1 (a backpack: strap tassels only)")); }

        // Per-garment rig params (Garments.ParamOverride): the poncho is a shoulder garment, cloth from the chest down (fromY 6).
        if (Patches.Garments.ParamOverride(worn, ref prm) is { } why0) Leaf.Log(Strings.Format("log.rig_override", worn, why0));
        if (Patches.Garments.TuningOverride(worn, ref tun, drape) is { } why1) Leaf.Log(Strings.Format("log.rig_override", worn, why1));

        nint rig;
        fixed (byte* gf = LeafCore.Z(worn), bn = LeafCore.Z(bodySkelName), cd = LeafCore.Z(Leaf.CacheDir), pm = mesh, ps = skel,
               gn = gsName is null ? null : LeafCore.Z(gsName), pg = gsb)
        {
            var ci = new LeafRigCreateInfo
            {
                Size = (uint)sizeof(LeafRigCreateInfo), GarmentFile = gf, Mesh = pm, MeshLen = (nuint)mesh.Length, BodySkelName = bn,
                BodySkel = ps, BodySkelLen = (nuint)skel.Length, Params = &prm, CacheDir = cd,
                GarmentSkelName = gn, GarmentSkel = gsb.Length > 0 ? pg : null, GarmentSkelLen = (nuint)gsb.Length,
            };
            rig = LeafCore.leaf_rig_create(&ci);
        }
        if (rig == 0)
        {
            Leaf.Log(Strings.Format("log.rig_failed", worn, LeafCore.LastError()));
            return null;
        }
        var info = new LeafRigInfo { Size = (uint)sizeof(LeafRigInfo) };
        LeafCore.leaf_rig_get_info(rig, &info);
        string stem = new string((sbyte*)info.Stem), why = new string((sbyte*)info.Why);
        for (int i = 0; i < info.LogLines; i++) Leaf.LogRule("rig job " + worn, "  rig job: " + LeafCore.Str(LeafCore.leaf_rig_log_line(rig, i)));
        if (info.State != 1)
        {
            Leaf.Log(Strings.Format("log.rig_nothing", worn, info.State, why));
            LeafCore.leaf_rig_destroy(rig);
            return null;
        }

        byte[] RigFile(int which)
        {
            byte* data; nuint len;
            if (LeafCore.leaf_rig_file(rig, which, &data, &len) != LeafCore.Ok || len == 0) return [];
            return new ReadOnlySpan<byte>(data, checked((int)len)).ToArray();
        }
        byte[] rigMesh = RigFile(LeafCore.FileMesh), rigSkel = RigFile(LeafCore.FileSkeleton);
        if (rigMesh.Length == 0 || rigSkel.Length == 0)
        {
            Leaf.Log(Strings.Format("log.rig_nofiles", worn, stem));
            LeafCore.leaf_rig_destroy(rig);
            return null;
        }
        // The files Meitou reads (its mesh reader takes a path); rewritten only when they differ.
        string meshPath = Path.Combine(Leaf.RigFilesDir, stem + ".mesh"), skelPath = Path.Combine(Leaf.RigFilesDir, stem + ".skeleton");
        WriteIfChanged(meshPath, rigMesh);
        WriteIfChanged(skelPath, rigSkel);

        var names = new string[info.ClothBones];
        for (int i = 0; i < names.Length; i++) names[i] = LeafCore.Str(LeafCore.leaf_rig_bone_name(rig, info.BodyBones + i));
        var skeleton = OgreSkeletonReader.Read(rigSkel);

        FbMesh? fbWorn = null, fbRig = null;
        try
        {
            fbWorn = FbMesh.From(wornMesh ?? OgreMeshReader.Read(mesh));
            fbRig = FbMesh.From(OgreMeshReader.Read(rigMesh));
        }
        catch (Exception e) { Leaf.Log(Strings.Format("log.fb_read", worn, e.GetType().Name + ": " + e.Message)); }

        var cr = new ClothRig
        {
            WornName = worn, WornPath = wornPath, BodySkelName = bodySkelName, BodySkelPath = bodySkelPath, Stem = stem, RigMeshPath = meshPath,
            RigSkeletonPath = skelPath, Handle = rig, Nb = info.BodyBones, Nc = info.ClothBones, Grids = info.Grids, Chains = info.Chains,
            HangLen = info.HangLen, ClothNames = names, Skeleton = skeleton, Tuning = tun, Thigh = thigh, WornMesh = fbWorn, RigMesh = fbRig,
            Kind = kind, ArmourClass = armourClass, ArmourMaterial = armourMaterial, RigMeshBytes = rigMesh, Drape = drape,
        };
        Leaf.Log(Strings.Format("log.rig_made", worn, stem, info.BodyBones, info.ClothBones, info.Grids, info.Chains, info.FromCache != 0 ? "cache" : "generated",
            info.MsTotal.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture),
            watch.Elapsed.TotalMilliseconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture), Leaf.IniFound ? "LEAF.ini copy" : "defaults (no LEAF.ini)"));
        if (fbRig is not null)
        {
            var (any, mostly, mean) = fbRig.Coverage(info.BodyBones);
            cr.CoverageMean = mean;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            Leaf.Log(Strings.Format("log.rig_coverage", worn, (100 * any).ToString("0.0", inv), (100 * mostly).ToString("0.0", inv), mean.ToString("0.000", inv),
                mostly < 0.10f ? " WARNING: under 10% of the garment is mostly cloth (only strips / the hem will move)" : ""));
        }
        return cr;
    }

    static void WriteIfChanged(string path, byte[] bytes)
    {
        if (File.Exists(path) && new FileInfo(path).Length == bytes.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) return;
        string tmp = path + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, path, overwrite: true);
    }

    static readonly Lazy<System.Reflection.MethodInfo?> s_withExtraBones = new(() => typeof(SkeletonRig).GetMethod("WithExtraBones", [typeof(IReadOnlyList<OgreBone>)]));
    /// <summary>Extended rigs made by Meitou's WithExtraBones / by hand (the 5 s line's proof of which path runs).</summary>
    public static int ExtByMeitou, ExtByHand;

    static ExtRig? MakeExt(SkeletonRig body, ClothRig[] cloths, BeadSpec[] beads, BodyExtrasSpec? extras = null)
    {
        string who = string.Join(" + ", cloths.Select(c => c.WornName).Concat(beads.Select(b => b.WornName))) + " on " + (cloths.Length > 0 ? cloths[0].BodySkelName : "the body skeleton");
        int nb = cloths.Length > 0 ? cloths[0].Nb : body.BoneCount, nc = cloths.Sum(c => c.Nc) + beads.Sum(b => b.Bones.Length) + (extras?.Count ?? 0);
        string Skip(string why)
        {
            Leaf.Log(Strings.Format("log.rig_skip", who, why));
            return why;
        }
        if (cloths.Any(c => c.Nb != nb)) { Skip("the garments' rigs were made on different body skeletons"); return null; }
        if (body.BoneCount != nb) { Skip($"body rig has {body.BoneCount} bones, the cloth rig was made for {nb}"); return null; }
        if (nb + nc > Leaf.MaxBones) { Skip($"{nb}+{nc} bones >= 256"); return null; }

        var clothBones = new List<OgreBone>(nc);
        var segs = new Segment[cloths.Length];
        int baseH = nb, match = 0;
        if (extras is not null)
        {   // the body extras first: local bind = the parent's model-space bind undone (the extras' own model rotation is the identity)
            var model = new Vector3[extras.Count];
            for (int i = 0; i < extras.Count; i++)
            {
                var (name, par, bind) = extras.Bones[i];
                int p = par >= 0 ? par : nb + (-par - 1);
                if (p < 0 || p >= nb + i) { Skip($"body extra '{name}' has parent {par} (must be a body bone or an earlier extra)"); return null; }
                Vector3 pPos = p < nb ? body.BindPosition[p] : model[p - nb];
                Quaternion pRot = p < nb ? Quaternion.Inverse(body.BindRotationInverse[p]) : Quaternion.Identity;
                var undo = Quaternion.Inverse(pRot);
                model[i] = bind;
                clothBones.Add(new OgreBone { Name = name, Handle = (ushort)(nb + i), Parent = (ushort)p, Position = Vector3.Transform(bind - pPos, undo),
                    Orientation = undo, Scale = Vector3.One, HasScale = false });
            }
            baseH = nb + extras.Count;   // every garment's cloth bones move up by the extras' count (MeshRemap.Shift below)
        }
        float dpos = 0, drot = 0;
        for (int si = 0; si < cloths.Length; si++)
        {
            var cloth = cloths[si];
            var gen = cloth.Skeleton;
            var genByHandle = new Dictionary<int, OgreBone>();
            foreach (var b in gen.Bones) genByHandle[b.Handle] = b;
            int m = 0;
            for (int h = 0; h < nb; h++)
                if (body.ByHandle[h] is { } bb && genByHandle.TryGetValue(h, out var gb) && gb.Name == bb.Name) m++;
            if (m != nb) { Skip($"{cloth.WornName}: names-match={m}/{nb}"); return null; }
            match = m;
            int delta = baseH - nb;
            for (int i = 0; i < cloth.Nc; i++)
            {
                if (!genByHandle.TryGetValue(nb + i, out var b)) { Skip($"{cloth.WornName}: rig skeleton has no handle {nb + i}"); return null; }
                if (b.Name != cloth.ClothNames[i]) { Skip($"{cloth.WornName}: handle {nb + i} is '{b.Name}', the drive data says '{cloth.ClothNames[i]}'"); return null; }
                if (b.Parent is not { } p || p >= nb + i) { Skip($"{cloth.WornName}: cloth bone '{b.Name}' has parent {b.Parent?.ToString() ?? "none"} (must be an earlier handle)"); return null; }
                // a second garment's bones move up by delta; a parent that is a cloth bone of the same garment moves with them
                ushort parent = (ushort)(p >= nb ? p + delta : p);
                clothBones.Add(new OgreBone { Name = b.Name, Handle = (ushort)(b.Handle + delta), Parent = parent, Position = b.Position,
                    Orientation = b.Orientation, Scale = b.Scale, HasScale = b.HasScale });
            }
            // Bind check: the rig skeleton's body bones against Meitou's body bind (above 1e-3 the rig was made on another bind: F-b would fail).
            var genRig = new SkeletonRig(gen);
            for (int h = 0; h < nb; h++)
            {
                dpos = MathF.Max(dpos, Vector3.Distance(genRig.BindPosition[h], body.BindPosition[h]));
                var q = genRig.BindRotationInverse[h] * Quaternion.Inverse(body.BindRotationInverse[h]);
                drot = MathF.Max(drot, 2 * MathF.Acos(Math.Clamp(MathF.Abs(q.W), 0, 1)));
            }
            // the mesh Meitou draws for this garment: leafcore's own when it sits right after the body, else a copy with the bones shifted
            string meshPath = cloth.RigMeshPath;
            FbMesh? fb = cloth.RigMesh;
            if (delta != 0)
            {
                try
                {
                    var (shifted, moved, kept) = MeshRemap.Shift(cloth.RigMeshBytes, nb, delta);
                    meshPath = Path.Combine(Leaf.RigFilesDir, $"{cloth.Stem}.at{baseH}.mesh");
                    WriteIfChanged(meshPath, shifted);
                    fb = FbMesh.From(OgreMeshReader.Read(shifted));
                    Leaf.Log(Strings.Format("log.rig_shift", cloth.WornName, baseH, moved, kept));
                }
                catch (Exception e) { Skip($"{cloth.WornName}: bone shift of its rig mesh failed ({e.GetType().Name}: {e.Message})"); return null; }
            }
            segs[si] = new Segment { Cloth = cloth, Index = si, Base = baseH, RigMeshPath = meshPath, RigMesh = fb };
            baseH += cloth.Nc;
        }

        // Bead segments (WP-F): no rig job, no generated skeleton to match; their bones are appended as given (parents by name: a body bone
        // or an earlier bone of the same segment), and their strand mesh is shifted like a later garment's.
        var bsegs = new BeadSegment[beads.Length];
        var bodyHandle = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int h = 0; h < nb; h++) if (body.ByHandle[h] is { } bb) bodyHandle.TryAdd(bb.Name, h);
        for (int bi = 0; bi < beads.Length; bi++)
        {
            var bs = beads[bi];
            var own = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < bs.Bones.Length; i++)
            {
                var b = bs.Bones[i];
                int parent = own.TryGetValue(b.Parent, out int op) ? op : bodyHandle.TryGetValue(b.Parent, out int bp) ? bp : -1;
                if (parent < 0) { Skip($"{bs.WornName}: bead bone '{b.Name}' has parent '{b.Parent}', neither a body bone nor an earlier bead bone"); return null; }
                if (own.ContainsKey(b.Name) || bodyHandle.ContainsKey(b.Name)) { Skip($"{bs.WornName}: bead bone name '{b.Name}' used twice"); return null; }
                own[b.Name] = baseH + i;
                clothBones.Add(new OgreBone { Name = b.Name, Handle = (ushort)(baseH + i), Parent = (ushort)parent, Position = b.Position,
                    Orientation = b.Orientation, Scale = Vector3.One, HasScale = false });
            }
            string meshPath = bs.RigMeshPath;
            int delta = baseH - nb;
            if (delta != 0)
            {
                try
                {
                    var (shifted, moved, kept) = MeshRemap.Shift(bs.RigMeshBytes, nb, delta);
                    meshPath = Path.Combine(Leaf.RigFilesDir, $"{Path.GetFileNameWithoutExtension(bs.RigMeshPath)}.at{baseH}.mesh");
                    WriteIfChanged(meshPath, shifted);
                    Leaf.Log(Strings.Format("log.rig_shift", bs.WornName, baseH, moved, kept));
                }
                catch (Exception e) { Skip($"{bs.WornName}: bone shift of its bead mesh failed ({e.GetType().Name}: {e.Message})"); return null; }
            }
            bsegs[bi] = new BeadSegment { Spec = bs, Index = bi, Base = baseH, RigMeshPath = meshPath };
            baseH += bs.Bones.Length;
        }

        // Every added bone needs a name of its own (2026-12-21, a player's log): hair and beard both began at LEAF_hair_00_0, so Meitou's
        // WithExtraBones refused every long hair + beard and the hand-made rig (no linked animations: the A-pose) stood in. Bones go by handle,
        // so a new name changes nothing else; the convention's own name still tells the group and the pinned row.
        var ownNames = clothBones.Select(b => b.Name).ToArray();
        int renamed = UniqueNames(clothBones, bodyHandle.Keys);
        var ext = new OgreSkeleton { Version = body.Skeleton.Version, StoredBlendMode = body.Skeleton.StoredBlendMode };
        ext.Bones.AddRange(body.Skeleton.Bones);
        ext.Bones.AddRange(clothBones);
        ext.Animations.AddRange(body.Skeleton.Animations);
        ext.AnimationLinks.AddRange(body.Skeleton.AnimationLinks);
        IReadOnlyList<Lazy<OgreSkeleton?>>? linked = null;
        string linkedHow = "reflection";
        try { linked = Game.GameAccess.RigLinked?.GetValue(body) as IReadOnlyList<Lazy<OgreSkeleton?>>; } catch { linked = null; }
        if (linked is null) { linkedHow = "NONE (SkeletonRig._linked not readable: clips only from the body skeleton itself)"; linked = []; }
        // 2026-12-21 (a player: every character LEAF acts on walks in A-pose on a mod's 60-bone finger skeletons): a rig made by hand here
        // lost the body rig's link reader and preprocess flags (private; only _linked was copied). A skeleton whose FILE links its animations
        // (Meitou follows those since 2026-11-25: finger skeletons have 3 clips of their own and link the rest) then found no clip on the
        // extended rig: no posture layer re-resolved (R3: 0/3), no walk, the bind pose. Meitou's own SkeletonRig.WithExtraBones (2026-12-01)
        // keeps all three; the hand-made rig stays for an older Meitou, or when it refuses our bones (logged).
        SkeletonRig? made = null;
        if (s_withExtraBones.Value is { } web)
        {
            try { made = web.Invoke(body, [clothBones]) as SkeletonRig; if (made is not null) { linkedHow = "Meitou's WithExtraBones: links, link reader and preprocess flags kept"; Interlocked.Increment(ref ExtByMeitou); } }
            catch (Exception e) { Leaf.LogRule("with extra bones", $"LEAF rig: Meitou's WithExtraBones refused {who} ({(e.InnerException ?? e).Message}): the hand-made rig stands in (a skeleton file's own animation links are not followed)"); }
        }
        else linkedHow += "; no SkeletonRig.WithExtraBones on this Meitou: a skeleton file's own animation links are not followed";
        if (made is null) Interlocked.Increment(ref ExtByHand);
        var rig = made ?? new SkeletonRig(ext, linked);
        if (rig.BoneCount != nb + nc) { Skip($"extended rig has {rig.BoneCount} bones, expected {nb + nc}"); return null; }

        // leaf-dump labels: group (grid / chain) by the Rig Convention name without its _r<row>_c<col> / _<link> tail.
        var group = new int[nb + nc]; var groupName = new List<string>(); var parentName = new string[nb + nc]; var pinned = new bool[nb + nc];
        var bindRot = new Quaternion[nb + nc];
        for (int h = 0; h < nb + nc; h++)
        {
            bindRot[h] = Quaternion.Inverse(rig.BindRotationInverse[h]);
            int p = rig.Parent[h];
            parentName[h] = p >= 0 ? rig.ByHandle[p]!.Name : "";
            // pinned = the bones that hang the cloth on the body: a grid's row 0, a chain's first link (by the Rig Convention name; the
            // generated skeleton parents every cloth bone to its anchor body bone, so the parent cannot tell)
            pinned[h] = h >= nb && IsPinnedName(ownNames[h - nb]);
            if (h < nb) { group[h] = -1; continue; }
            string g = GroupOf(ownNames[h - nb]);
            int gi = groupName.IndexOf(g);
            if (gi < 0) { gi = groupName.Count; groupName.Add(g); }
            group[h] = gi;
        }

        foreach (var bsg in bsegs) for (int h = bsg.Base; h < bsg.Base + bsg.Count; h++) pinned[h] = false;   // WP-F: no bead bone is pinned
        var er = new ExtRig { Rig = rig, Body = body, Segments = segs, Beads = bsegs, Nb = nb, Nc = nc, Group = group, GroupName = [.. groupName], ParentName = parentName,
            Pinned = pinned, BindRotation = bindRot, Extras = extras, ExtrasBase = nb };
        ByRig.AddOrUpdate(rig, er);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        Leaf.Log(Strings.Format("log.rig_ext", cloths.Length > 0 ? cloths[0].BodySkelName : "body", string.Join(" + ", cloths.Select(c => Path.GetFileName(c.RigSkeletonPath)).Concat(bsegs.Select(b => b.Spec.Kind + " beads"))), nb, nc, nb + nc,
            match, dpos.ToString("0.######", inv), (drot * 180 / MathF.PI).ToString("0.####", inv), body.Skeleton.Animations.Count, linked.Count, linkedHow + (renamed > 0 ? $"; {renamed} bone(s) renamed, their names were taken" : ""),
            dpos > 1e-3f || drot > 1e-3f ? " WARNING: bind differs above 1e-3 (F-b will fail)" : ""));
        return er;
    }

    /// <summary>Gives a bone whose name is taken (by the body or an earlier bone) the first free "name~2", "name~3"...; returns how many.</summary>
    internal static int UniqueNames(List<OgreBone> bones, IEnumerable<string> taken)
    {
        var used = new HashSet<string>(taken, StringComparer.Ordinal);
        int renamed = 0;
        for (int i = 0; i < bones.Count; i++)
        {
            var b = bones[i];
            if (used.Add(b.Name)) continue;
            int n = 2;
            while (!used.Add($"{b.Name}~{n}")) n++;
            bones[i] = new OgreBone { Name = $"{b.Name}~{n}", Handle = b.Handle, Parent = b.Parent, Position = b.Position, Orientation = b.Orientation,
                Scale = b.Scale, HasScale = b.HasScale };
            renamed++;
        }
        return renamed;
    }

    /// <summary>A grid bone of row 0 ("..._r0_c&lt;n&gt;") or a chain's first link ("..._00" / "..._01").</summary>
    internal static bool IsPinnedName(string name) =>
        System.Text.RegularExpressions.Regex.IsMatch(name, @"_r0_c\d+$") || System.Text.RegularExpressions.Regex.IsMatch(name, @"^LEAF_chain_.*_0[01]$");

    /// <summary>"LEAF_cloth_back_r2_c3" -> "LEAF_cloth_back"; "LEAF_chain_x_4" -> "LEAF_chain_x".</summary>
    internal static string GroupOf(string name)
    {
        var m = System.Text.RegularExpressions.Regex.Match(name, @"^(.*?)(_r\d+_c\d+|_\d+)$");
        return m.Success ? m.Groups[1].Value : name;
    }

    /// <summary>A body shape padded to the rig's handle count (size and positional size 1 for the extra handles, docs/rig-patch.md 1.7.4).</summary>
    static readonly ConditionalWeakTable<BodyShapeData, ConcurrentDictionary<int, BodyShapeData>> s_padded = new();

    /// <summary>R7 (0.5.3): the shape a pose of a count-handle rig can read: the same one when long enough, else padded (null stays null:
    /// Meitou poses without a shape then).</summary>
    public static BodyShapeData? PadFor(BodyShapeData? shape, int count) =>
        shape is not null && (shape.BoneSize.Length < count || shape.PositionalSize.Length < count) ? Padded(shape, count) : shape;

    public static BodyShapeData Padded(BodyShapeData shape, int count)
    {
        var byCount = s_padded.GetValue(shape, _ => new ConcurrentDictionary<int, BodyShapeData>());
        return byCount.GetOrAdd(count, n =>
        {
            var size = new Vector3[n]; var pos = new Vector3[n];
            Array.Fill(size, Vector3.One); Array.Fill(pos, Vector3.One);
            shape.BoneSize.AsSpan(0, Math.Min(n, shape.BoneSize.Length)).CopyTo(size);
            shape.PositionalSize.AsSpan(0, Math.Min(n, shape.PositionalSize.Length)).CopyTo(pos);
            return new BodyShapeData(size, pos, shape.MovementScale);
        });
    }
}
