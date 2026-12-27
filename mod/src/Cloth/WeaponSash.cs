// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The weapon sash (2026-11-30, user: "I want LEAF to get to work on the code that hangs the sash!"; design: the ceremonial polearm doc,
// route A): a leaf.json rule on a WEAPON's mesh names "attach_rig", LEAF's own rig mesh (a "Root" knot bone + Rig Convention chains
// LEAF_chain_*, all in the weapon's frame: origin = the hand hold, the weapon mesh's own axes). The weapon stays a normal rigid Kenshi weapon.
//   Rig time (RigPatches' bead provider): the sash becomes a manual segment of the extended rig (Kind "sash"), its mesh renumbered onto the
//   extended rig's handles (MeshRemap) and drawn as an injected skinned part (BeadPatches' injection).
//   Each drawn frame, after Meitou's pose: Meitou has written every bone-attached part's model transform in CharState.Attach (Repose:
//   TagTransform(part.Bone, part.Offset)); the sash follows the weapon part that is SHOWN now (AssetPart.ShowsWith with the state's
//   WeaponDrawn / RangedDrawn / BackDrawn / WeaponsHidden: the renderer's own test), so it moves with the weapon from back to hands and back.
//   Every sash bone's skin = that transform (the rig is modelled in the weapon's frame, so at rest it sits exactly on the weapon), then the
//   chains swing with LEAF's body-chain spring plus a "hang" pull toward the world's down. No weapon part shown (dropped, stored, hidden):
//   the sash is folded to nothing. Every refusal and every state change logs.
using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;
using PZA.LEAF.Meitou.Game;

namespace PZA.LEAF.Meitou.Cloth;

/// <summary>What a sash segment carries (BeadSpec.Tag): the weapon record it follows, the rule, its links relative to the segment.</summary>
public sealed class SashInfo
{
    public required string WeaponName, RecordId, RigMeshFile, GamePath;
    public required LeafJsonRules.RuleSash Rule;
    public SashCord.Net? Cord;                    // a cord held at both ends (LEAF_cord_* bones): SashCord moves the whole sash
    public required ChainLink[] Links;            // Bone / Child / Anchor: segment-relative (k); Up: link index
    public required string[] LinkNames;           // per link: bone name in the sash skeleton (for per-link rule matching)
    public required int[] Follows;                // per segment bone: the link it follows (-1: none, the knot)
    public required Vector3[] Bind;               // per segment bone: its bind position in the weapon's frame
    public required HashSet<string> Labels;       // the weapon's asset-part labels ("{Type} '{Name}' .{field}")
    public LeafJsonRules.SashCollider[]? AutoColliders; // optional bounds-fitted weapon capsule when auto_collider is true
}

public static class WeaponSash
{
    public const string Kind = "sash";
    public const string ChainPrefix = "LEAF_chain_";
    public const int MaxBones = 64;
    static readonly ConcurrentDictionary<string, Lazy<(BeadSpec? Spec, string Why)>> s_cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<string, Lazy<LeafJsonRules.SashCollider[]?>> s_autoColCache = new(StringComparer.OrdinalIgnoreCase);
    public static long Specs, Refused;

    /// <summary>The bead provider's share: one sash spec per worn weapon whose mesh has an "attach_rig" rule.</summary>
    public static IReadOnlyList<BeadSpec> For(CharacterAppearance c, CharacterRigs rigs, SkeletonRig body, string skelName)
    {
        List<BeadSpec>? list = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in c.Parts)
        {
            if (part.Mode != AttachMode.Bone || part.Slot != AttachSlot.Weapon) continue;
            string bare = Path.GetFileName(part.Mesh);
            if (LeafJsonRules.Find(bare, part.Record?.StringId, out string? from) is not { Sash: { } sr }) continue;
            string recId = part.Record?.StringId ?? bare;
            if (!seen.Add(recId)) continue;   // one sash per weapon record (its sheathed and drawn meshes are one weapon)
            if (rigs.FindMesh(sr.Rig) is not { } rigPath)
            { Refuse(bare, $"the rig mesh '{sr.Rig}' ({from}) is not in any active mod folder"); continue; }
            var spec = Spec(rigPath, sr, body, skelName, out string why);
            if (spec is null) { Refuse(bare, why); continue; }
            var labels = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in c.Parts)
                if (p.Mode == AttachMode.Bone && p.Record is { } r && part.Record is { } r0 && r.StringId == r0.StringId
                    && FollowsField(sr.FollowSheath, p.Field))
                    labels.Add($"{r.Type} '{r.Name}' .{p.Field}");
            LeafJsonRules.SashCollider[]? autoCol = null;
            if (sr.AutoCollider && sr.Colliders is not { Length: > 0 } && rigs.FindMesh(bare) is { } weapPath)
                autoCol = AutoColliderFor(weapPath);
            var info = (SashInfo)spec.Tag!;
            // the spec is cached per rig; the weapon's rule, labels and auto-collider belong to this look: a copy with them
            var mine = new BeadSpec { WornName = spec.WornName, Kind = Kind, RigMeshPath = spec.RigMeshPath, RigMeshBytes = spec.RigMeshBytes, Bones = spec.Bones,
                Tag = new SashInfo { WeaponName = part.Record?.Name ?? bare, RecordId = recId, RigMeshFile = info.RigMeshFile, GamePath = info.GamePath,
                    Rule = sr, Links = info.Links, Cord = info.Cord, LinkNames = info.LinkNames, Follows = info.Follows, Bind = info.Bind, Labels = labels, AutoColliders = autoCol } };
            (list ??= []).Add(mine);
            Leaf.LogRule("sash spec " + recId, Strings.Format("log.sash_spec", part.Record?.Name ?? bare, sr.Rig, spec.Bones.Length, info.Links.Length,
                string.Join(" | ", labels), sr.Hang.ToString("0.##", CultureInfo.InvariantCulture)));
        }
        return list is null ? [] : list;
    }

    /// <summary>Whether a sash may sit on the weapon part of this record field (pure; the fuzz drives it): a "follow": "sheath" sash never goes
    /// with the drawn blade, it stays on the scabbard (the worn mesh holds both, so it counts).</summary>
    public static bool FollowsField(bool sheath, string? field) => !(sheath && string.Equals(field, "bare sword", StringComparison.Ordinal));

    static LeafJsonRules.SashCollider[]? AutoColliderFor(string weaponMeshPath) =>
        s_autoColCache.GetOrAdd(weaponMeshPath, static p => new Lazy<LeafJsonRules.SashCollider[]?>(() =>
        {
            try
            {
                var fb = FbMesh.From(OgreMeshReader.ReadFile(p));
                return AutoFitCapsule(fb.Pos) is { } cap ? [cap] : null;
            }
            catch { return null; }
        })).Value;

    /// <summary>Fits one weapon-frame capsule to a mesh's vertex bounds along its longest axis (pure).</summary>
    public static LeafJsonRules.SashCollider? AutoFitCapsule(ReadOnlySpan<Vector3> positions)
    {
        if (positions.Length == 0) return null;
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        int count = 0;
        for (int i = 0; i < positions.Length; i++)
        {
            var p = positions[i];
            if (!float.IsFinite(p.X + p.Y + p.Z)) continue;
            min = Vector3.Min(min, p); max = Vector3.Max(max, p); count++;
        }
        if (count == 0) return null;
        var ext = max - min;
        var center = (min + max) * 0.5f;
        float ex = ext.X, ey = ext.Y, ez = ext.Z;
        float halfLen, radius;
        Vector3 axis;
        if (ex >= ey && ex >= ez) { axis = Vector3.UnitX; halfLen = ex * 0.5f; radius = MathF.Max(ey, ez) * 0.25f + MathF.Min(ey, ez) * 0.25f; }
        else if (ey >= ex && ey >= ez) { axis = Vector3.UnitY; halfLen = ey * 0.5f; radius = MathF.Max(ex, ez) * 0.25f + MathF.Min(ex, ez) * 0.25f; }
        else { axis = Vector3.UnitZ; halfLen = ez * 0.5f; radius = MathF.Max(ex, ey) * 0.25f + MathF.Min(ex, ey) * 0.25f; }
        radius = Math.Clamp(radius, 0.05f, 5f);
        float segHalf = MathF.Max(0f, halfLen - radius);
        return new LeafJsonRules.SashCollider(center - axis * segHalf, center + axis * segHalf, radius);
    }

    /// <summary>Resolves per-link physics configs for a sash rule in back or drawn state (pure).
    /// Precedence: rule -> state -> base prefix -> state prefix -> base exact -> state exact.</summary>
    public static ChainLinkConfig[] ResolveConfigs(LeafJsonRules.RuleSash rule, ReadOnlySpan<string> linkNames, bool drawn)
    {
        var state = drawn ? rule.Drawn : rule.Back;
        var result = new ChainLinkConfig[linkNames.Length];
        static LeafJsonRules.SashLinkRule? MatchPrefix(IReadOnlyDictionary<string, LeafJsonRules.SashLinkRule>? dict, string name)
        {
            if (dict is null) return null;
            LeafJsonRules.SashLinkRule? best = null;
            int bestLen = -1;
            foreach (var kv in dict)
            {
                if (kv.Key.Length < name.Length && kv.Key.Length > bestLen && name.StartsWith(kv.Key, StringComparison.OrdinalIgnoreCase))
                { best = kv.Value; bestLen = kv.Key.Length; }
            }
            return best;
        }
        static LeafJsonRules.SashLinkRule? MatchExact(IReadOnlyDictionary<string, LeafJsonRules.SashLinkRule>? dict, string name) =>
            dict is not null && dict.TryGetValue(name, out var v) ? v : null;

        for (int i = 0; i < linkNames.Length; i++)
        {
            string name = linkNames[i] ?? "";
            float hang = state?.Hang ?? rule.Hang;
            float? maxSwing = state?.MaxSwing ?? rule.MaxSwing;
            float? stiffness = state?.Stiffness ?? rule.Stiffness;
            float? damping = state?.Damping ?? rule.Damping;
            bool capPosed = state?.CapPosed ?? rule.CapPosed;
            float radius = rule.Radius;
            float wind = state?.Wind ?? rule.Wind;
            bool hasHinge = false;
            Vector3 hingeLocal = Vector3.Zero;
            bool twistToGrav = false;
            bool hasTwistAxis = false;
            Vector3 twistAxisLocal = Vector3.Zero;
            float maxTwistDeg = 180f;
            float twistStiff = 0.5f;

            void Apply(LeafJsonRules.SashLinkRule? o)
            {
                if (o is null) return;
                if (o.Hang is float h) hang = h;
                if (o.MaxSwing is float ms) maxSwing = ms;
                if (o.Stiffness is float st) stiffness = st;
                if (o.Damping is float dp) damping = dp;
                if (o.CapPosed is bool cp) capPosed = cp;
                if (o.Radius is float r) radius = r;
                if (o.Wind is float w) wind = w;
                if (o.Hinge is Vector3 hg) { hasHinge = true; hingeLocal = hg; }
                if (o.TwistToGravity is bool tg) twistToGrav = tg;
                if (o.TwistAxis is Vector3 ta) { hasTwistAxis = true; twistAxisLocal = ta; }
                if (o.MaxTwist is float mt) maxTwistDeg = mt;
                if (o.TwistStiffness is float ts) twistStiff = ts;
            }
            Apply(MatchPrefix(rule.Links, name));
            Apply(MatchPrefix(state?.Links, name));
            Apply(MatchExact(rule.Links, name));
            Apply(MatchExact(state?.Links, name));

            result[i] = new ChainLinkConfig(
                ChainSpring.ForSash(stiffness, damping, maxSwing),
                hang, capPosed, radius, wind,
                hasHinge, hingeLocal, twistToGrav, hasTwistAxis, twistAxisLocal,
                Math.Clamp(maxTwistDeg, 0f, 180f) * MathF.PI / 180f,
                Math.Clamp(twistStiff, 0f, 1f));
        }
        return result;
    }

    static void Refuse(string weapon, string why)
    {
        Interlocked.Increment(ref Refused);
        Leaf.LogRule("sash refused " + weapon, Strings.Format("log.sash_refused", weapon, why));
    }

    static BeadSpec? Spec(string rigPath, LeafJsonRules.RuleSash rule, SkeletonRig body, string skelName, out string why)
    {
        var r = s_cache.GetOrAdd(rigPath + "|" + skelName, _ => new Lazy<(BeadSpec?, string)>(() =>
        {
            try { return Make(rigPath, rule, body); }
            catch (Exception e) { return (null, e.GetType().Name + ": " + e.Message); }
        })).Value;
        why = r.Why;
        return r.Spec;
    }

    /// <summary>The sash rig as a segment: the knot ("Root", the one bone without a parent) and its LEAF_chain_* bones, in skeleton order.</summary>
    static (BeadSpec?, string) Make(string rigPath, LeafJsonRules.RuleSash rule, SkeletonRig body)
    {
        byte[] meshBytes = File.ReadAllBytes(rigPath);
        var mesh = OgreMeshReader.Read(meshBytes);
        if (string.IsNullOrEmpty(mesh.SkeletonName)) return (null, "the sash rig mesh links no skeleton");
        string skelPath = Path.Combine(Path.GetDirectoryName(rigPath)!, Path.GetFileName(mesh.SkeletonName));
        if (!File.Exists(skelPath)) return (null, $"sash skeleton {Path.GetFileName(mesh.SkeletonName)} not next to the rig mesh");
        var skel = OgreSkeletonReader.Read(File.ReadAllBytes(skelPath));
        var bones = skel.Bones.OrderBy(b => b.Handle).ToList();
        if (bones.Count is < 2 or > MaxBones) return (null, $"the sash skeleton has {bones.Count} bones (2..{MaxBones})");
        var roots = bones.Where(b => b.Parent is null).ToList();
        if (roots.Count != 1) return (null, $"the sash skeleton has {roots.Count} bones without a parent (one knot bone expected)");
        var rig = new SkeletonRig(skel);   // model-space bind = the weapon's frame
        int nb = body.BoneCount;
        var index = new Dictionary<int, int>();
        for (int k = 0; k < bones.Count; k++) index[bones[k].Handle] = k;
        string anchorBody = body.ByHandle[0]?.Name ?? "";
        if (anchorBody.Length == 0) return (null, "the body rig has no bone 0");
        string stem = Path.GetFileNameWithoutExtension(rigPath);
        string ExtName(OgreBone b) => b.Parent is null ? "LEAF_sash_" + stem + "_knot" : b.Name;
        var seg = new List<BeadBone>(bones.Count);
        var bind = new Vector3[bones.Count];
        var names = new string?[bones.Count]; var parent = new int[bones.Count];
        foreach (var b in bones)
        {
            int k = index[b.Handle];
            int? h = rig.Handle(b.Name);
            bind[k] = h is int hh ? rig.BindPosition[hh] : Vector3.Zero;
            names[k] = b.Name;
            parent[k] = b.Parent is { } p && index.TryGetValue(p, out int pk) ? pk : -1;
            if (b.Parent is { } bp && !index.ContainsKey(bp)) return (null, $"sash bone '{b.Name}' hangs from a bone outside the skeleton");
            // the knot hangs from body bone 0 in the extended rig (any body bone would do: every sash skin is written each frame)
            seg.Add(new BeadBone(ExtName(b), b.Parent is null ? anchorBody : ExtName(bones[parent[k]]), b.Position, b.Orientation));
        }
        var (links, follows) = Links(parent, names, bind);
        var cord = SashCord.Layout(parent, names, bind);
        if (links.Length == 0 && cord is null) return (null, $"no chain in the sash skeleton (bones named {ChainPrefix}..., each with a child)");
        var linkNames = new string[links.Length];
        for (int i = 0; i < links.Length; i++) linkNames[i] = names[links[i].Bone] ?? "";
        var (remapped, moved, kept) = MeshRemap.Map(meshBytes, i => index.TryGetValue(i, out int v) ? nb + v : throw new InvalidDataException($"the sash mesh weights bone {i}, unknown to its skeleton"));
        string outPath = Path.Combine(Leaf.RigFilesDir.Length > 0 ? Leaf.RigFilesDir : Path.GetTempPath(), stem + ".sash.mesh");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        if (!File.Exists(outPath) || !File.ReadAllBytes(outPath).AsSpan().SequenceEqual(remapped)) { File.WriteAllBytes(outPath + ".tmp", remapped); File.Move(outPath + ".tmp", outPath, overwrite: true); }
        string game = GamePathOf(rigPath);
        var info = new SashInfo { WeaponName = "", RecordId = "", RigMeshFile = Path.GetFileName(rigPath), GamePath = game, Rule = rule, Links = links, LinkNames = linkNames, Follows = follows,
            Bind = bind, Labels = [], Cord = cord };
        var spec = new BeadSpec { WornName = Path.GetFileName(rigPath), Kind = Kind, RigMeshPath = outPath, RigMeshBytes = remapped, Bones = [.. seg], Tag = info };
        Interlocked.Increment(ref Specs);
        return (spec, $"{Path.GetFileName(rigPath)} + {Path.GetFileName(skelPath)}: {bones.Count} bones, {(cord is null ? $"{links.Length} links" : $"a cord held at both ends, {cord.Lines.Length} lines")}, weights moved {moved} / kept {kept}");
    }

    /// <summary>A file under the Kenshi folder as the game's paths are written (.\mods\X\file.mesh); else the full path.</summary>
    static string GamePathOf(string full)
    {
        string k = Leaf.KenshiDir;
        if (k.Length > 0 && full.StartsWith(k, StringComparison.OrdinalIgnoreCase)) return "." + full[k.Length..].Replace('/', '\\');
        return full;
    }

    /// <summary>
    /// The sash's links (pure; the fuzz drives it): every bone named LEAF_chain_* (case ignored) whose parent is the knot or an earlier chain
    /// bone; a link per chain bone with a chain child (the tip follows the last link). Anchor = the chain's knot-side parent. Safe on any input:
    /// parents out of range or in a cycle make no link; a zero or non-finite bind length is no link (its bone follows the link above).
    /// </summary>
    public static (ChainLink[] Links, int[] Follows) Links(int[] parent, string?[] names, Vector3[] bind)
    {
        int n = Math.Min(Math.Min(parent.Length, names.Length), Math.Min(bind.Length, MaxBones));
        var follows = new int[Math.Max(n, 0)]; Array.Fill(follows, -1);
        if (n <= 0) return ([], follows);
        var depth = new int[n];
        for (int b = 0; b < n; b++)
        {
            int d = 0, p = parent[b];
            while (p >= 0 && p < n && d <= n) { d++; p = parent[p]; }
            depth[b] = p == -1 && d <= n ? d : -1;
        }
        bool IsChain(int b) => b >= 0 && b < n && depth[b] > 0 && names[b] is { } s && s.StartsWith(ChainPrefix, StringComparison.OrdinalIgnoreCase);
        var links = new List<ChainLink>();
        var claim = new int[n]; Array.Fill(claim, -1);
        int chains = 0;
        foreach (int b in Enumerable.Range(0, n).Where(b => depth[b] > 0).OrderBy(b => depth[b]).ThenBy(b => b))
        {
            if (!IsChain(b)) continue;
            int p = parent[b];
            bool first = !IsChain(p);
            int up = first ? -1 : follows[p];
            if (!first && up < 0) continue;
            claim[b] = first ? chains++ : claim[p];
            int child = -1;
            for (int h = 0; h < n; h++) if (parent[h] == b && IsChain(h)) { child = h; break; }
            float len = child >= 0 ? Vector3.Distance(bind[b], bind[child]) : 0f;
            if (child >= 0 && float.IsFinite(len) && len > 1e-4f)
            {
                follows[b] = links.Count;
                links.Add(new ChainLink(b, child, up, first ? p : links[up].Anchor, len, claim[b]));
            }
            else follows[b] = up;
        }
        return (links.ToArray(), follows);
    }

    /// <summary>The asset part a sash follows now (pure; the fuzz drives it): the first weapon part with one of the weapon's labels that the
    /// renderer shows and that has an attach slot; -1: none (dropped, stored, weapons hidden).</summary>
    public static int PickVisible(IReadOnlyList<(string Label, int AttachIndex, bool IsWeapon, bool Shows)> parts, IReadOnlySet<string> labels, int attachCount)
    {
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            if (p.IsWeapon && p.Shows && p.AttachIndex >= 0 && p.AttachIndex < attachCount && labels.Contains(p.Label)) return i;
        }
        return -1;
    }

    public static void ResetForCheck() { s_cache.Clear(); s_autoColCache.Clear(); }
}

/// <summary>One wielder's sash: the chain driver, and what it followed last.</summary>
public sealed class SashChar
{
    static readonly ConditionalWeakTable<object, Dictionary<int, SashChar>> s_byState = new();
    public static long Steps, Shown, Folded, Faults, Rigid;
    readonly SashAccess.Rows _rows = new();
    public static int Live;
    BodyChainDriver? _drv; SashCord? _cord;
    ChainLinkConfig[]? _cfgBack, _cfgDrawn;
    bool _hasWind, _lastDrawn;
    int _lastPart = -2;
    public int Links => _drv?.Links ?? _cord?.Lines ?? 0;

    SashChar() => Interlocked.Increment(ref Live);
    ~SashChar() => Interlocked.Decrement(ref Live);

    public static IEnumerable<SashChar> All() { foreach (var kv in s_byState) foreach (var c in kv.Value.Values) yield return c; }

    /// <summary>RigPatches' step for a Kind "sash" segment (the BeadStepFn shape).</summary>
    public static void StepFn(object state, object asset, ExtRig ext, BeadSegment seg, Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world)
    {
        if (seg.Spec.Tag is not SashInfo info || !SashAccess.Ready) return;
        var map = s_byState.GetOrCreateValue(state);
        SashChar sc;
        lock (map) if (!map.TryGetValue(seg.Base, out sc!)) map[seg.Base] = sc = new SashChar();
        sc.Step(state, asset, ext, seg, info, bones, previous, world);
    }

    static readonly ConditionalWeakTable<SkeletonRig, SashBodyMap> s_bodyCaps = new();

    sealed class SashBodyMap
    {
        public readonly (int A, int B, float R)[] Specs;
        public readonly Vector3[] Bind;
        public SashBodyMap(SkeletonRig body)
        {
            int n = Math.Min(body.BoneCount, Math.Min(body.ByHandle.Length, body.BindPosition.Length));
            Bind = body.BindPosition;
            int Find(string name)
            {
                for (int h = 0; h < n; h++)
                    if (string.Equals(body.ByHandle[h]?.Name, name, StringComparison.OrdinalIgnoreCase)) return h;
                return -1;
            }
            int pel = Find("Bip01 Pelvis"), s1 = Find("Bip01 Spine1"), s2 = Find("Bip01 Spine2"), nk = Find("Bip01 Neck");
            int lt = Find("Bip01 L Thigh"), lc = Find("Bip01 L Calf"), lf = Find("Bip01 L Foot");
            int rt = Find("Bip01 R Thigh"), rc = Find("Bip01 R Calf"), rf = Find("Bip01 R Foot");
            int lu = Find("Bip01 L UpperArm"), la = Find("Bip01 L Forearm");
            int ru = Find("Bip01 R UpperArm"), ra = Find("Bip01 R Forearm");
            float race = 1f;
            if (lt >= 0 && lc >= 0) race = Math.Clamp(Vector3.Distance(Bind[lc], Bind[lt]) / 4.47f, 0.5f, 2f);
            var list = new List<(int, int, float)>(11);
            void Add(int a, int b, float r) { if (a >= 0 && b >= 0 && a != b) list.Add((a, b, r * race)); }
            // Mirrors LEAF AutoClothBones.h / AutoRig.h body capsules with slight cloth-clearance padding
            Add(s1, s2 >= 0 ? s2 : nk, 1.35f);
            Add(s2, nk, 1.20f);
            Add(lt, rt, 1.25f);
            Add(pel, s1, 1.30f);
            Add(lt, lc, 0.72f); Add(rt, rc, 0.72f);
            Add(lc, lf, 0.56f); Add(rc, rf, 0.56f);
            Add(lu, la, 0.50f); Add(ru, ra, 0.50f);
            Add(lu, ru, 0.85f);
            Specs = [.. list];
        }
    }

    static int BuildCapsules(ExtRig ext, Matrix4x4[] bones, in Matrix4x4 world, Span<BodyCapsule> dst)
    {
        var bm = s_bodyCaps.GetValue(ext.Body, static b => new SashBodyMap(b));
        if (bm.Specs.Length == 0) return 0;
        float wScale = MathF.Sqrt(world.M21 * world.M21 + world.M22 * world.M22 + world.M23 * world.M23);
        if (!(wScale > 1e-4f) || !float.IsFinite(wScale)) wScale = 1f;
        int n = 0;
        for (int i = 0; i < bm.Specs.Length && n < dst.Length; i++)
        {
            var (a, b, r) = bm.Specs[i];
            if (a >= bones.Length || b >= bones.Length || a >= bm.Bind.Length || b >= bm.Bind.Length) continue;
            var pa = Vector3.Transform(bm.Bind[a], bones[a] * world);
            var pb = Vector3.Transform(bm.Bind[b], bones[b] * world);
            if (!float.IsFinite(pa.X + pa.Y + pa.Z + pb.X + pb.Y + pb.Z)) continue;
            dst[n++] = new BodyCapsule(pa, pb, r * wScale);
        }
        return n;
    }

    static int AppendWeaponColliders(LeafJsonRules.SashCollider[]? colliders, in Matrix4x4 weaponAttach, in Matrix4x4 world, float wScale, Span<BodyCapsule> dst, int n)
    {
        if (colliders is not { Length: > 0 }) return n;
        var m = weaponAttach * world;
        for (int i = 0; i < colliders.Length && n < dst.Length; i++)
        {
            var c = colliders[i];
            var pa = Vector3.Transform(c.A, m);
            var pb = Vector3.Transform(c.B, m);
            float r = c.Radius * wScale;
            if (!float.IsFinite(pa.X + pa.Y + pa.Z + pb.X + pb.Y + pb.Z + r) || !(r > 0f)) continue;
            dst[n++] = new BodyCapsule(pa, pb, r);
        }
        return n;
    }

    void Step(object state, object asset, ExtRig ext, BeadSegment seg, SashInfo info, Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world)
    {
        int nb = seg.Count, b0 = seg.Base;
        if (b0 < 0 || b0 + nb > bones.Length) return;
        var attach = SashAccess.Attach(state);
        bool isDrawn = false;
        int pick = attach is null ? -1 : SashAccess.Pick(state, asset, info.Labels, attach.Length, _rows, out isDrawn);
        if (pick != _lastPart)
        {
            Leaf.LogRule("sash part " + info.RecordId + " " + (pick >= 0 ? "on" : "off"), Strings.Format(pick >= 0 ? "log.sash_on" : "log.sash_off", info.WeaponName,
                pick >= 0 ? _rows.Items[pick].Label : "none shown"));
        }
        bool changed = pick != _lastPart; _lastPart = pick;
        if (changed)
        {
            _cord?.Restart();
            if (pick >= 0 && info.Rule.Settle > 0f) _drv?.SoftRestart(info.Rule.Settle);
            else _drv?.Restart();   // (b) back <-> hands, or shown again: start at rest, no whip from the old place
        }
        if (pick < 0)
        {   // no weapon part shown: fold the sash to nothing at the model origin
            var zero = Matrix4x4.CreateScale(0f);
            for (int k = 0; k < nb; k++) { bones[b0 + k] = zero; if (changed) previous[b0 + k] = zero; }
            Interlocked.Increment(ref Folded);
            return;
        }
        var weaponAttach = attach![_rows.Items[pick].AttachIndex];
        var a = Matrix4x4.CreateTranslation(info.Rule.At) * weaponAttach;
        if (!float.IsFinite(a.M11 + a.M22 + a.M33 + a.M41 + a.M42 + a.M43)) { Interlocked.Increment(ref Faults); return; }
        for (int k = 0; k < nb; k++) bones[b0 + k] = a;
        // (c) the cloth's gate (distance / LOD, the Cloth on setting, paused, ragdoll ...). Hide: the sash rigid on the weapon (its modelled
        // shape), never at the rig's bind pose. Every other frame steps the chains: a Freeze (paused, a LOD rate skip) on the game clock is a
        // dt of 0 or a short one, so the sash HOLDS its hang. Until 0.6.4 a Freeze drew it rigid: on a paused or rate-skipped frame (nearly
        // every bench frame: +3 steps per 5 s) the tails snapped back along the shaft (the 0.6.4 proof runs, 2026-12-04).
        var gate = States.Gate(state);
        if (!Swings(gate.Action))
        {
            if (changed) for (int k = 0; k < nb; k++) previous[b0 + k] = bones[b0 + k];
            Interlocked.Increment(ref Rigid);
            return;
        }
        if (gate.Action == ClothAction.Reset) { _drv?.Restart(); _cord?.Restart(); }
        if (info.Cord is { } net)
        {
            if (_cord is null)
            {
                _cord = new SashCord(net, info.Bind, b0, info.Rule.Hang, info.Rule.Damping, info.Rule.Wind, info.Rule.Radius,
                    info.Rule.KeepSide && info.Rule.Colliders is { } sc ? sc.Select(c => (c.A, c.B)).ToArray() : default);
                Leaf.LogRule("sash running " + info.RecordId, $"LEAF weapon sash on '{info.WeaponName}': a cord held at both ends, {net.Bone.Length} joints, {net.Held.Count(h => h)} held");
            }
            float ws = MathF.Sqrt(world.M21 * world.M21 + world.M22 * world.M22 + world.M23 * world.M23);
            if (!(ws > 1e-4f) || !float.IsFinite(ws)) ws = 1f;
            Span<BodyCapsule> cc = stackalloc BodyCapsule[11 + LeafJsonRules.SashMaxColliders];
            int nBody = info.Rule.CollideBody ? BuildCapsules(ext, bones, world, cc) : 0;
            int nAll = AppendWeaponColliders(info.Rule.Colliders ?? info.AutoColliders, weaponAttach, world, ws, cc, nBody);
            _cord.Step(bones, a, world, ClothClock.GameSeconds, cc[..nAll], info.Rule.Wind > 0f && States.WorldWind(state) ? Wind.Push(world.Translation, ws, info.RecordId) : Vector3.Zero);
            if (changed) for (int k = 0; k < nb; k++) previous[b0 + k] = bones[b0 + k];
            Interlocked.Increment(ref Steps); Interlocked.Increment(ref Shown);
            return;
        }
        if (_drv is null)
        {   // links on the extended rig's handles; the bind table: the weapon-frame binds at the sash's handles (what its skins map from)
            var links = info.Links.Select(l => new ChainLink(l.Bone + b0, l.Child + b0, l.Up, l.Anchor + b0, l.Length, l.Chain)).ToArray();
            var follows = new int[bones.Length]; Array.Fill(follows, -1);
            for (int k = 0; k < info.Follows.Length && b0 + k < follows.Length; k++) follows[b0 + k] = info.Follows[k];
            var bind = new Vector3[bones.Length];
            for (int k = 0; k < info.Bind.Length && b0 + k < bind.Length; k++) bind[b0 + k] = info.Bind[k];
            _cfgBack = WeaponSash.ResolveConfigs(info.Rule, info.LinkNames, drawn: false);
            _cfgDrawn = WeaponSash.ResolveConfigs(info.Rule, info.LinkNames, drawn: true);
            _hasWind = _cfgBack.Any(c => c.Wind > 0f) || _cfgDrawn.Any(c => c.Wind > 0f);
            _lastDrawn = isDrawn;
            _drv = new BodyChainDriver(links, follows, bind, ChainSpring.ForSash(info.Rule.Stiffness, info.Rule.Damping, info.Rule.MaxSwing), info.Rule.Hang);
            _drv.SetConfig(isDrawn ? _cfgDrawn : _cfgBack, info.Rule.UseLinkCollision);
            Leaf.LogRule("sash running " + info.RecordId, Strings.Format("log.sash_running", info.WeaponName, links.Length, info.Rule.Hang.ToString("0.##", CultureInfo.InvariantCulture)));
        }
        else if (isDrawn != _lastDrawn)
        {
            _lastDrawn = isDrawn;
            _drv.SetConfig(isDrawn ? _cfgDrawn! : _cfgBack!, info.Rule.UseLinkCollision);
        }
        float wScale = MathF.Sqrt(world.M21 * world.M21 + world.M22 * world.M22 + world.M23 * world.M23);
        if (!(wScale > 1e-4f) || !float.IsFinite(wScale)) wScale = 1f;
        Span<BodyCapsule> caps = stackalloc BodyCapsule[11 + LeafJsonRules.SashMaxColliders];
        int bodyCapCount = info.Rule.CollideBody ? BuildCapsules(ext, bones, world, caps) : 0;
        int capCount = AppendWeaponColliders(info.Rule.Colliders ?? info.AutoColliders, weaponAttach, world, wScale, caps, bodyCapCount);
        Vector3 windAccel = _hasWind && States.WorldWind(state) ? Wind.Push(world.Translation, wScale, info.RecordId) : Vector3.Zero;
        _drv.Step(bones, world, ClothClock.GameSeconds, caps[..capCount], windAccel);
        if (SashDebugOverlay.Enabled)
        {
            Span<(Vector3 From, Vector3 Tip, Vector3 CapAxis, float MaxAngle)> dbgLinks = stackalloc (Vector3, Vector3, Vector3, float)[Math.Min(_drv.Links, WeaponSash.MaxBones)];
            int nDbg = _drv.CopyDebugLinks(a, world, dbgLinks);
            SashDebugOverlay.Record(dbgLinks[..nDbg], caps[..bodyCapCount], caps[bodyCapCount..capCount]);
        }
        if (changed) for (int k = 0; k < nb; k++) previous[b0 + k] = bones[b0 + k];   // a jump between back and hands: no smear
        Interlocked.Increment(ref Steps); Interlocked.Increment(ref Shown);
    }

    /// <summary>Which gate actions step the sash's chains (pure; the fuzz drives it): every one but Hide. A paused or rate-skipped frame
    /// (Freeze) holds the hang through a dt of 0; only Hide draws the modelled shape.</summary>
    public static bool Swings(ClothAction a) => a != ClothAction.Hide;

    public (long Steps, long Resets, long Capped) Counters() => _cord is not null ? (_cord.Steps, _cord.Resets, _cord.Capped) : _drv is null ? (0, 0, 0) : (_drv.Steps, _drv.Resets, _drv.Capped);
}

/// <summary>The renderer's members the sash reads, found by name (CharState.Attach and its weapon flags, CharacterAsset.Parts, AssetPart).
/// 2026-12-01 (Gemini's review): bound ONCE as typed delegates (expression trees), and each wearer keeps its asset's weapon parts in a Rows
/// cache, so a drawn frame reads four flags and calls ShowsWith on the weapon's own parts only: no reflection, no boxing, no allocation.</summary>
public static class SashAccess
{
    static bool s_tried;
    static Func<object, System.Collections.IList?>? s_parts;
    static Func<object, string>? s_label;
    static Func<object, int>? s_attachIndex;
    static Func<object, bool>? s_isWeapon, s_drawn, s_ranged, s_back, s_hidden;
    static Func<object, bool, bool, int, bool, bool, bool>? s_shows;
    public static bool Ready { get { Bind(); return s_parts is not null && s_shows is not null && Beads.BeadPatches.StateAttach is not null; } }

    /// <summary>One wearer's weapon parts of its current asset (built when the asset changes; read by the pick every frame).</summary>
    public sealed class Rows
    {
        public object? Asset;
        public (string Label, int AttachIndex, bool IsWeapon, bool Shows)[] Items = [];
        public object[] Parts = [];
    }

    static System.Linq.Expressions.Expression Cast(System.Linq.Expressions.Expression e, Type t) => System.Linq.Expressions.Expression.Convert(e, t);

    static Func<object, T>? Getter<T>(Type? owner, string name)
    {
        const BindingFlags f = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var fi = owner?.GetField(name, f);
        if (fi is null || !typeof(T).IsAssignableFrom(fi.FieldType) && !(typeof(T) == typeof(object))) return null;
        var o = System.Linq.Expressions.Expression.Parameter(typeof(object), "o");
        var body = System.Linq.Expressions.Expression.Field(Cast(o, owner!), fi);
        return System.Linq.Expressions.Expression.Lambda<Func<object, T>>(typeof(T) == fi.FieldType ? body : Cast(body, typeof(T)), o).Compile();
    }

    static void Bind()
    {
        if (s_tried) return;
        s_tried = true;
        const BindingFlags f = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var missing = new List<string>();
        try
        {
            var at = GameAccess.CharacterAsset;
            var pf = at?.GetField("Parts", f);
            var pt = pf?.FieldType.IsGenericType == true ? pf.FieldType.GetGenericArguments()[0] : null;
            if (pf is not null && typeof(System.Collections.IList).IsAssignableFrom(pf.FieldType)) s_parts = Getter<System.Collections.IList>(at, "Parts");
            if (pt is not null)
            {
                s_label = Getter<string>(pt, "Label"); s_attachIndex = Getter<int>(pt, "AttachIndex"); s_isWeapon = Getter<bool>(pt, "IsWeapon");
                var m = pt.GetMethod("ShowsWith", f);
                // Meitou 0.47: both moved into AssetPart.Showing (PartShowing: IsWeapon, With(...) with the same five arguments)
                var sf = pt.GetField("Showing", f);
                if (m is null && sf is not null)
                {
                    m = sf.FieldType.GetMethod("With", f);
                    if (s_isWeapon is null && sf.FieldType.GetProperty("IsWeapon", f) is { } wp && wp.PropertyType == typeof(bool))
                    {
                        var o = System.Linq.Expressions.Expression.Parameter(typeof(object), "p");
                        s_isWeapon = System.Linq.Expressions.Expression.Lambda<Func<object, bool>>(
                            System.Linq.Expressions.Expression.Property(System.Linq.Expressions.Expression.Field(Cast(o, pt), sf), wp), o).Compile();
                    }
                }
                var ps = m?.GetParameters();
                if (m is not null && m.ReturnType == typeof(bool) && ps!.Length == 5 && ps[0].ParameterType == typeof(bool) && ps[1].ParameterType == typeof(bool)
                    && ps[2].ParameterType == typeof(int) && ps[3].ParameterType == typeof(bool) && ps[4].ParameterType == typeof(bool))
                {
                    var o = System.Linq.Expressions.Expression.Parameter(typeof(object), "p");
                    var a = ps.Select(p => System.Linq.Expressions.Expression.Parameter(p.ParameterType, p.Name)).ToArray();
                    s_shows = System.Linq.Expressions.Expression.Lambda<Func<object, bool, bool, int, bool, bool, bool>>(
                        System.Linq.Expressions.Expression.Call(m.DeclaringType == pt || m.DeclaringType!.IsAssignableFrom(pt)
                            ? Cast(o, pt) : System.Linq.Expressions.Expression.Field(Cast(o, pt), sf!), m, a), [o, .. a]).Compile();
                }
            }
            var st = GameAccess.CharState;
            s_drawn = Getter<bool>(st, "WeaponDrawn"); s_ranged = Getter<bool>(st, "RangedDrawn"); s_back = Getter<bool>(st, "BackDrawn"); s_hidden = Getter<bool>(st, "WeaponsHidden");
        }
        catch (Exception e) { missing.Add("binding (" + e.GetType().Name + ": " + e.Message + ")"); }
        foreach (var (n, m) in new (string, object?)[] { ("CharacterAsset.Parts", s_parts), ("AssetPart.Label", s_label), ("AssetPart.AttachIndex", s_attachIndex),
                     ("AssetPart.IsWeapon / Showing.IsWeapon", s_isWeapon), ("AssetPart.ShowsWith / Showing.With(bool, bool, int, bool, bool)", s_shows), ("CharState.WeaponDrawn", s_drawn),
                     ("CharState.RangedDrawn", s_ranged), ("CharState.BackDrawn", s_back), ("CharState.WeaponsHidden", s_hidden) })
            if (m is null) missing.Add(n);
        if (missing.Count > 0) { s_parts = null; s_shows = null; }
        Leaf.Log(missing.Count == 0 ? "LEAF weapon sash: the renderer's weapon parts and flags found (CharState.Attach, AssetPart.ShowsWith or Showing.With; typed delegates)"
                                    : "LEAF weapon sash: OFF, missing " + string.Join(", ", missing));
    }

    public static Matrix4x4[]? Attach(object state) => Beads.BeadPatches.StateAttach is { } r ? r(state) : null;

    /// <summary>The wearer's rows for this asset: its weapon parts with one of <paramref name="labels"/> (rebuilt only when the asset changes).</summary>
    static void Fill(Rows rows, object asset, IReadOnlySet<string> labels)
    {
        var items = new List<(string, int, bool, bool)>(); var parts = new List<object>();
        if (s_parts!(asset) is { } list)
            foreach (var p in list)
            {
                if (p is null || !s_isWeapon!(p)) continue;
                string label = s_label!(p) ?? "";
                if (!labels.Contains(label)) continue;
                items.Add((label, s_attachIndex!(p), true, false)); parts.Add(p);
            }
        rows.Items = [.. items]; rows.Parts = [.. parts]; rows.Asset = asset;
    }

    /// <summary>The weapon part the renderer shows now (WeaponSash.PickVisible over the wearer's cached rows); an index into rows.Items.</summary>
    public static int Pick(object state, object asset, IReadOnlySet<string> labels, int attachCount, Rows rows) =>
        Pick(state, asset, labels, attachCount, rows, out _);

    /// <summary>The weapon part the renderer shows now, plus whether that specific part is drawn in hand (true) or sheathed on the back (false).</summary>
    public static int Pick(object state, object asset, IReadOnlySet<string> labels, int attachCount, Rows rows, out bool isDrawn)
    {
        if (!ReferenceEquals(rows.Asset, asset)) Fill(rows, asset, labels);
        bool drawn = s_drawn!(state), ranged = s_ranged!(state), back = s_back!(state), hidden = s_hidden!(state);
        var items = rows.Items;
        for (int i = 0; i < items.Length; i++) items[i].Shows = s_shows!(rows.Parts[i], drawn, ranged, 1, back, hidden);
        int pick = WeaponSash.PickVisible(items, labels, attachCount);
        isDrawn = pick >= 0 && (drawn || ranged) && !s_shows!(rows.Parts[pick], false, false, 1, true, false);
        return pick;
    }
}
