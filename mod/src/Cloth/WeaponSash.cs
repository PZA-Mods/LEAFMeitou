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
    public required ChainLink[] Links;            // Bone / Child / Anchor: segment-relative (k); Up: link index
    public required int[] Follows;                // per segment bone: the link it follows (-1: none, the knot)
    public required Vector3[] Bind;               // per segment bone: its bind position in the weapon's frame
    public required HashSet<string> Labels;       // the weapon's asset-part labels ("{Type} '{Name}' .{field}")
}

public static class WeaponSash
{
    public const string Kind = "sash";
    public const string ChainPrefix = "LEAF_chain_";
    public const int MaxBones = 64;
    static readonly ConcurrentDictionary<string, Lazy<(BeadSpec? Spec, string Why)>> s_cache = new(StringComparer.OrdinalIgnoreCase);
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
                if (p.Mode == AttachMode.Bone && p.Record is { } r && part.Record is { } r0 && r.StringId == r0.StringId)
                    labels.Add($"{r.Type} '{r.Name}' .{p.Field}");
            var info = (SashInfo)spec.Tag!;
            // the spec is cached per rig; the weapon's labels belong to this look: a copy with them
            var mine = new BeadSpec { WornName = spec.WornName, Kind = Kind, RigMeshPath = spec.RigMeshPath, RigMeshBytes = spec.RigMeshBytes, Bones = spec.Bones,
                Tag = new SashInfo { WeaponName = part.Record?.Name ?? bare, RecordId = recId, RigMeshFile = info.RigMeshFile, GamePath = info.GamePath,
                    Rule = info.Rule, Links = info.Links, Follows = info.Follows, Bind = info.Bind, Labels = labels } };
            (list ??= []).Add(mine);
            Leaf.LogRule("sash spec " + recId, Strings.Format("log.sash_spec", part.Record?.Name ?? bare, sr.Rig, spec.Bones.Length, info.Links.Length,
                string.Join(" | ", labels), sr.Hang.ToString("0.##", CultureInfo.InvariantCulture)));
        }
        return list is null ? [] : list;
    }

    static void Refuse(string weapon, string why)
    {
        Interlocked.Increment(ref Refused);
        Leaf.LogRule("sash refused " + weapon, Strings.Format("log.sash_refused", weapon, why));
    }

    static BeadSpec? Spec(string rigPath, LeafJsonRules.RuleSash rule, SkeletonRig body, string skelName, out string why)
    {
        var r = s_cache.GetOrAdd(rigPath + "|" + skelName + "|" + rule, _ => new Lazy<(BeadSpec?, string)>(() =>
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
        if (links.Length == 0) return (null, $"no chain in the sash skeleton (bones named {ChainPrefix}..., each with a child)");
        var (remapped, moved, kept) = MeshRemap.Map(meshBytes, i => index.TryGetValue(i, out int v) ? nb + v : throw new InvalidDataException($"the sash mesh weights bone {i}, unknown to its skeleton"));
        string outPath = Path.Combine(Leaf.RigFilesDir.Length > 0 ? Leaf.RigFilesDir : Path.GetTempPath(), stem + ".sash.mesh");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        if (!File.Exists(outPath) || !File.ReadAllBytes(outPath).AsSpan().SequenceEqual(remapped)) { File.WriteAllBytes(outPath + ".tmp", remapped); File.Move(outPath + ".tmp", outPath, overwrite: true); }
        string game = GamePathOf(rigPath);
        var info = new SashInfo { WeaponName = "", RecordId = "", RigMeshFile = Path.GetFileName(rigPath), GamePath = game, Rule = rule, Links = links, Follows = follows,
            Bind = bind, Labels = [] };
        var spec = new BeadSpec { WornName = Path.GetFileName(rigPath), Kind = Kind, RigMeshPath = outPath, RigMeshBytes = remapped, Bones = [.. seg], Tag = info };
        Interlocked.Increment(ref Specs);
        return (spec, $"{Path.GetFileName(rigPath)} + {Path.GetFileName(skelPath)}: {bones.Count} bones, {links.Length} links, weights moved {moved} / kept {kept}");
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

    public static void ResetForCheck() => s_cache.Clear();
}

/// <summary>One wielder's sash: the chain driver, and what it followed last.</summary>
public sealed class SashChar
{
    static readonly ConditionalWeakTable<object, Dictionary<int, SashChar>> s_byState = new();
    public static long Steps, Shown, Folded, Faults, Rigid;
    readonly SashAccess.Rows _rows = new();
    public static int Live;
    BodyChainDriver? _drv;
    int _lastPart = -2;
    public int Links => _drv?.Links ?? 0;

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
        sc.Step(state, asset, seg, info, bones, previous, world);
    }

    void Step(object state, object asset, BeadSegment seg, SashInfo info, Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world)
    {
        int nb = seg.Count, b0 = seg.Base;
        if (b0 < 0 || b0 + nb > bones.Length) return;
        var attach = SashAccess.Attach(state);
        int pick = attach is null ? -1 : SashAccess.Pick(state, asset, info.Labels, attach.Length, _rows);
        if (pick != _lastPart)
        {
            Leaf.LogRule("sash part " + info.RecordId + " " + (pick >= 0 ? "on" : "off"), Strings.Format(pick >= 0 ? "log.sash_on" : "log.sash_off", info.WeaponName,
                pick >= 0 ? _rows.Items[pick].Label : "none shown"));
        }
        bool changed = pick != _lastPart; _lastPart = pick;
        if (changed) _drv?.Restart();   // (b) back <-> hands, or shown again: start at rest, no whip from the old place
        if (pick < 0)
        {   // no weapon part shown: fold the sash to nothing at the model origin
            var zero = Matrix4x4.CreateScale(0f);
            for (int k = 0; k < nb; k++) { bones[b0 + k] = zero; if (changed) previous[b0 + k] = zero; }
            Interlocked.Increment(ref Folded);
            return;
        }
        var a = Matrix4x4.CreateTranslation(info.Rule.At) * attach![_rows.Items[pick].AttachIndex];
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
        if (gate.Action == ClothAction.Reset) _drv?.Restart();
        if (_drv is null)
        {   // links on the extended rig's handles; the bind table: the weapon-frame binds at the sash's handles (what its skins map from)
            var links = info.Links.Select(l => new ChainLink(l.Bone + b0, l.Child + b0, l.Up, l.Anchor + b0, l.Length, l.Chain)).ToArray();
            var follows = new int[bones.Length]; Array.Fill(follows, -1);
            for (int k = 0; k < info.Follows.Length && b0 + k < follows.Length; k++) follows[b0 + k] = info.Follows[k];
            var bind = new Vector3[bones.Length];
            for (int k = 0; k < info.Bind.Length && b0 + k < bind.Length; k++) bind[b0 + k] = info.Bind[k];
            _drv = new BodyChainDriver(links, follows, bind, ChainSpring.ForRule("cable", info.Rule.MaxSwing), info.Rule.Hang);
            Leaf.LogRule("sash running " + info.RecordId, Strings.Format("log.sash_running", info.WeaponName, links.Length, info.Rule.Hang.ToString("0.##", CultureInfo.InvariantCulture)));
        }
        _drv.Step(bones, world, ClothClock.GameSeconds);
        if (changed) for (int k = 0; k < nb; k++) previous[b0 + k] = bones[b0 + k];   // a jump between back and hands: no smear
        Interlocked.Increment(ref Steps); Interlocked.Increment(ref Shown);
    }

    /// <summary>Which gate actions step the sash's chains (pure; the fuzz drives it): every one but Hide. A paused or rate-skipped frame
    /// (Freeze) holds the hang through a dt of 0; only Hide draws the modelled shape.</summary>
    public static bool Swings(ClothAction a) => a != ClothAction.Hide;

    public (long Steps, long Resets, long Capped) Counters() => _drv is null ? (0, 0, 0) : (_drv.Steps, _drv.Resets, _drv.Capped);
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
                var ps = m?.GetParameters();
                if (m is not null && m.ReturnType == typeof(bool) && ps!.Length == 5 && ps[0].ParameterType == typeof(bool) && ps[1].ParameterType == typeof(bool)
                    && ps[2].ParameterType == typeof(int) && ps[3].ParameterType == typeof(bool) && ps[4].ParameterType == typeof(bool))
                {
                    var o = System.Linq.Expressions.Expression.Parameter(typeof(object), "p");
                    var a = ps.Select(p => System.Linq.Expressions.Expression.Parameter(p.ParameterType, p.Name)).ToArray();
                    s_shows = System.Linq.Expressions.Expression.Lambda<Func<object, bool, bool, int, bool, bool, bool>>(
                        System.Linq.Expressions.Expression.Call(Cast(o, pt), m, a), [o, .. a]).Compile();
                }
            }
            var st = GameAccess.CharState;
            s_drawn = Getter<bool>(st, "WeaponDrawn"); s_ranged = Getter<bool>(st, "RangedDrawn"); s_back = Getter<bool>(st, "BackDrawn"); s_hidden = Getter<bool>(st, "WeaponsHidden");
        }
        catch (Exception e) { missing.Add("binding (" + e.GetType().Name + ": " + e.Message + ")"); }
        foreach (var (n, m) in new (string, object?)[] { ("CharacterAsset.Parts", s_parts), ("AssetPart.Label", s_label), ("AssetPart.AttachIndex", s_attachIndex),
                     ("AssetPart.IsWeapon", s_isWeapon), ("AssetPart.ShowsWith(bool, bool, int, bool, bool)", s_shows), ("CharState.WeaponDrawn", s_drawn),
                     ("CharState.RangedDrawn", s_ranged), ("CharState.BackDrawn", s_back), ("CharState.WeaponsHidden", s_hidden) })
            if (m is null) missing.Add(n);
        if (missing.Count > 0) { s_parts = null; s_shows = null; }
        Leaf.Log(missing.Count == 0 ? "LEAF weapon sash: the renderer's weapon parts and flags found (CharState.Attach, AssetPart.ShowsWith; typed delegates)"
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
    public static int Pick(object state, object asset, IReadOnlySet<string> labels, int attachCount, Rows rows)
    {
        if (!ReferenceEquals(rows.Asset, asset)) Fill(rows, asset, labels);
        bool drawn = s_drawn!(state), ranged = s_ranged!(state), back = s_back!(state), hidden = s_hidden!(state);
        var items = rows.Items;
        for (int i = 0; i < items.Length; i++) items[i].Shows = s_shows!(rows.Parts[i], drawn, ranged, 1, back, hidden);
        return WeaponSash.PickVisible(items, labels, attachCount);
    }
}
