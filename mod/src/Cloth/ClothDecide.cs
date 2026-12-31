// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Which worn items become cloth: the RE_Kenshi plugin's choice, item by item, in its order (LEAF src: ChainRig.cpp AnalyseCloth with
// ClothIgnoresSlot / ClothIgnoresName / IsPackItem / BindBodyCaps, AutoClothDecide.h DominanceOf, AutoClothTuning.h ClassFeelFor, LeafJson.h
// FindRule + Decide; read, mirrored here, nothing copied):
//   1. ignored slot (hat, hair, beard, eyes, weapon; limb replacements) or, for a slotless part, an ignored name -> Kenshi's own mesh;
//   2. leaf.json: "use": "none" or "autocloth": false -> none; a "rig_mesh" (the plugin's hand rig) -> the auto-rig stands in (Meitou has
//      no cape solver), with the garment's own overrides (Garments: the poncho);
//   3. rigid accessory (<= 2 bones over 5%, or >= 85% of the vertices on one bone): a pack item -> pack mode (strap tassels), else still;
//   4. armour class: heavy, medium or metal plate -> its strips only (AutoClothClass=1; leaf.json "force" = full cloth; no looseness
//      gate; a strips-only rig with no strip leaves Kenshi's own mesh; LEAF 2026-11-21);
//   5. under 10% loose vertices (beyond the bind body's capsules by ClothLoosePct x race, x1.6 above the hips) -> still;
//   6. otherwise cloth, its feel by class (leafcore's GameTuning with the class / material).
using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;

namespace PZA.LEAF.Meitou.Cloth;

public enum ClothKind { Skip, Cloth, Pack, Head, Cape, Strips, Hair }   // Hair (2026-12-04): LEAF Hair, a hair / beard slot (HairRig)   // Strips (2026-11-21): armour the class rule keeps still, its strips swing

public sealed record ClothChoice(ClothKind Kind, string Why, int Class = -1, int Material = -1, float LoosePct = -1, string? RuleFrom = null, string? RigMesh = null, bool ForceSheet = false, int PinMode = 0, bool WrapGrids = false, LeafJsonRules.RuleRegion[]? Regions = null, int Drape = 0);

public static class ClothDecide
{
    public const float RigidShare = 0.85f;   // ChainRig.h CLOTH_RIGID_SHARE
    public const int CopyMinPct = 10;        // ChainRig.h CLOTH_COPY_MIN_PCT
    /// <summary>The looseness gate (pure; the fuzz drives it): CopyMinPct % loose, or "autocloth": "force". A share that is not finite never
    /// passes on its own. (B1b, a lower cut-off with enough loose vertices, was left out 2026-12-01: it moved fitted clothing.)</summary>
    public static bool LooseEnough(float share, bool force)
    {
        if (force) return true;
        return float.IsFinite(share) && share * 100 >= CopyMinPct;
    }
    const float HumanPelvisHeight = 9.95f, HumanThighLength = 4.47f, TorsoTopT = 0.4f;
    const float RTorso = 1.35f, RPelvis = 1.25f, RCalf = 0.50f, RUpperArm = 0.45f, RForearm = 0.38f;

    // ---------------------------------------------------------------- LEAF.ini keys the choice reads (the plugin's names and defaults)
    public sealed record Keys(float ClothLoose, float Thigh, bool AutoClothClass, bool PackSway, bool PackStraps, bool ClothCopy, int ClothCopyMethod, bool AutoClothRoute, bool HeadTails)
    {
        public bool BoneRoute => ClothCopy && ClothCopyMethod == 1 && AutoClothRoute;
        public override string ToString() => string.Format(CultureInfo.InvariantCulture,
            "ClothLoosePct {0:0}, LegThicknessPct {7:0}, AutoClothClass {1}, PackSway {2}, PackStraps {3}, ClothCopy {4}, ClothCopyMethod {5}, AutoClothRoute {6}, HeadTails {8}",
            ClothLoose * 100, AutoClothClass ? 1 : 0, PackSway ? 1 : 0, PackStraps ? 1 : 0, ClothCopy ? 1 : 0, ClothCopyMethod, AutoClothRoute ? "bones" : "off", Thigh * 100, HeadTails ? 1 : 0);
    }

    static Keys? s_keys;
    static int s_keysGen = -1;
    /// <summary>The keys from the ini copy, re-read when LeafLive publishes a new generation (the window / page rebuilt the copy: e.g.
    /// AutoClothRoute=off); the cached choices are dropped then, so the next look build decides again.</summary>
    public static Keys Ini
    {
        get
        {
            int gen = LeafLive.Current.Gen;
            var k = s_keys;
            if (k is not null && gen == s_keysGen) return k;
            k = ReadKeys(Leaf.IniFound ? Leaf.IniCopy : null);
            if (s_keysGen >= 0 && gen != s_keysGen) { s_choice.Clear(); Leaf.Log(Strings.Format("log.decide_reread", gen, k)); }
            s_keys = k; s_keysGen = gen;
            return k;
        }
    }

    public static Keys ReadKeys(string? path)
    {
        var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (path is not null && File.Exists(path))
        {
            bool inLeaf = false;
            foreach (var raw in File.ReadLines(path))
            {
                string l = raw.Trim();
                if (l.StartsWith('[')) { inLeaf = l.Equals("[LEAF]", StringComparison.OrdinalIgnoreCase); continue; }
                int eq = l.IndexOf('=');
                if (!inLeaf || eq <= 0 || l.StartsWith(';')) continue;
                kv.TryAdd(l[..eq].Trim(), l[(eq + 1)..].Trim());
            }
        }
        bool B(string k, bool d) => kv.TryGetValue(k, out var v) ? v is "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) : d;
        int I(string k, int d) => kv.TryGetValue(k, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) ? x : d;
        float loose = Math.Clamp(I("ClothLoosePct", 90) / 100f, 0.3f, 3.0f);
        bool route = kv.TryGetValue("AutoClothRoute", out var r) ? r.Equals("bones", StringComparison.OrdinalIgnoreCase) || r == "1" : true;
        float thigh = Math.Clamp(I("LegThicknessPct", 62) / 100f, 0.3f, 1.2f);
        return new Keys(loose, thigh, B("AutoClothClass", true), B("PackSway", true), B("PackStraps", true), B("ClothCopy", true),
            Math.Clamp(I("ClothCopyMethod", 1), 0, 2), route, B("HeadTails", true));
    }

    // ---------------------------------------------------------------- 1. slots and names (ChainRig.cpp ClothIgnoresSlot / ClothIgnoresName)
    static readonly string[] s_slotWords = ["hat", "hair", "beard", "eye", "weapon", "head", "limb"];
    static readonly string[] s_nameWords = ["moustache", "mustache", "brow", "robot", "prosthetic", "skeleton_arm", "skeleton_leg"];

    public static bool IgnoredSlot(AttachSlot s) => s is AttachSlot.Hat or AttachSlot.Hair or AttachSlot.Beard or AttachSlot.Eyes or AttachSlot.Weapon;

    public static bool IgnoredName(string mesh)
    {
        string l = mesh.ToLowerInvariant();
        return s_slotWords.Any(l.Contains) || s_nameWords.Any(l.Contains);
    }

    /// <summary>ChainRig.cpp IsPackItem: the backpack slot (Meitou: also a worn CONTAINER record), or a slotless part named like a pack.</summary>
    public static bool IsPack(CharacterPart part)
    {
        if (part.Slot == AttachSlot.Backpack || part.Record?.Type == global::Meitou.Data.Fcs.FcsRecordType.Container) return true;
        if (part.Slot is not null) return false;
        string l = Path.GetFileName(part.Mesh).ToLowerInvariant();
        return l.Contains("backpack") || l.Contains("_pack") || l.Contains("bag");
    }

    /// <summary>G5, ChainRig.cpp AnalyseCloth: a "dog" body mesh, or a body skeleton without "male" in its name (male / female_skeleton,
    /// AOM_ANIMATION_male...), is an animal: no cloth.</summary>
    public static bool IsAnimal(string bodyMesh, string bodySkelName) =>
        Path.GetFileName(bodyMesh).Contains("dog", StringComparison.OrdinalIgnoreCase) || !bodySkelName.Contains("male", StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- 3. dominance (AutoClothDecide.h DominanceOf)
    public readonly record struct Dominance(int BonesUsed, int TopBone, float TopShare, bool? CoreRigid = null, string Source = "C# mirror")
    {
        public bool Rigid => CoreRigid ?? (BonesUsed <= 2 || TopShare >= RigidShare);
    }

    /// <summary>G3: the plugin's own DominanceOf through leafcore (leaf_decide_mesh, ABI 3, WP-0 slice 1); the C# mirror only when the call
    /// fails (logged), so the rule cannot drift from the plugin.</summary>
    public static Dominance DominanceOf(byte[] meshBytes, OgreMesh mesh)
    {
        if (Native.LeafCore.Decide(meshBytes, null, out var d, out string err))
            return new Dominance(d.BonesUsed, d.TopBone, d.TopShare, d.Rigid != 0, "leafcore");
        Leaf.LogRule("decide fallback", Strings.Format("log.rig_skip", "rigid test", "leaf_decide_mesh failed (" + err + "): the C# mirror decides"));
        return DominanceOf(mesh);
    }

    /// <summary>A worn mesh's vertex blocks with their raw bone assignments (the shared block, then each submesh's own; as MeshFile.h).</summary>
    internal static IEnumerable<(Vector3[] Pos, List<OgreBoneAssignment> Asg)> Blocks(OgreMesh m)
    {
        if (m.SharedVertexData?.ReadPositions() is { } sp) yield return (sp, m.BoneAssignments);
        foreach (var s in m.SubMeshes)
            if (!s.UseSharedVertices && s.VertexData?.ReadPositions() is { } p) yield return (p, s.BoneAssignments);
    }

    public static Dominance DominanceOf(OgreMesh m)
    {
        var used = new HashSet<int>();
        var count = new Dictionary<int, int>();
        int total = 0;
        foreach (var (pos, asg) in Blocks(m))
        {
            var bestW = new float[pos.Length]; var bestB = new int[pos.Length];
            Array.Fill(bestB, -1);
            foreach (var a in asg)
            {
                if (a.Weight > 0.05f) used.Add(a.BoneIndex);
                if (a.VertexIndex < pos.Length && a.Weight > bestW[a.VertexIndex]) { bestW[a.VertexIndex] = a.Weight; bestB[a.VertexIndex] = a.BoneIndex; }
            }
            foreach (int b in bestB)
                if (b >= 0) { count[b] = count.GetValueOrDefault(b) + 1; total++; }
        }
        int top = -1, topN = 0;
        foreach (var (b, n) in count.OrderBy(p => p.Key)) if (n > topN) { topN = n; top = b; }
        return new Dominance(used.Count, top, total > 0 ? (float)topN / total : 1f);
    }

    // ---------------------------------------------------------------- 5. looseness against the bind body (ChainRig.cpp BindBodyCaps)
    public sealed record Body(List<(Vector3 A, Vector3 B, float R)> Caps, float Race, float PelvisY, int Bones);

    static readonly ConditionalWeakTable<SkeletonRig, Body> s_bodies = new();

    public static Body BodyOf(SkeletonRig rig, float thighRadius) => s_bodies.GetValue(rig, r => MakeBody(r, thighRadius));

    static Body MakeBody(SkeletonRig rig, float leg)
    {
        var at = new Dictionary<string, Vector3>(StringComparer.Ordinal);
        for (int h = 0; h < rig.BoneCount; h++) if (rig.ByHandle[h] is { } b) at.TryAdd(b.Name, rig.BindPosition[h]);
        bool Has(string n, out Vector3 p) => at.TryGetValue("Bip01 " + n, out p);
        float race = 1;
        if (Has("L Thigh", out var lt) && Has("L Calf", out var lc)) race = Vector3.Distance(lc, lt) / HumanThighLength;
        if (!(race > 0.5f)) race = 0.5f;
        if (race > 2f) race = 2f;
        float pelvisY = Has("Pelvis", out var pv) ? pv.Y : HumanPelvisHeight * race;
        var caps = new List<(Vector3, Vector3, float)>();
        void C(string a, string b, float r) { if (Has(a, out var pa) && Has(b, out var pb)) caps.Add((pa, pb, r * race)); }
        if (Has("Spine1", out var s1) && Has("Spine2", out var s2) && Has("Neck", out var nk)) caps.Add((s1, s2 + (nk - s2) * TorsoTopT, RTorso * race));
        C("L Thigh", "R Thigh", RPelvis);
        C("L Thigh", "L Calf", leg); C("R Thigh", "R Calf", leg);
        C("L Calf", "L Foot", RCalf); C("R Calf", "R Foot", RCalf);
        C("L UpperArm", "L Forearm", RUpperArm); C("R UpperArm", "R Forearm", RUpperArm);
        C("L Forearm", "L Hand", RForearm); C("R Forearm", "R Hand", RForearm);
        C("L Foot", "L Toe0", RCalf * 1.1f); C("R Foot", "R Toe0", RCalf * 1.1f);
        return new Body(caps, race, pelvisY, rig.BoneCount);
    }

    static float DistToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        float l2 = ab.LengthSquared(), t = l2 > 0 ? Math.Clamp(Vector3.Dot(p - a, ab) / l2, 0, 1) : 0;
        return Vector3.Distance(p, a + ab * t);
    }

    /// <summary>Share (0..1) of the weighted vertices farther from the body than the loose distance; -1 when the body has under 4 capsules.</summary>
    public static float LooseShare(OgreMesh m, Body body, float clothLoose) => LooseShare(m, body, clothLoose, out _);

    public static float LooseShare(OgreMesh m, Body body, float clothLoose, out int looseVerts)
    {
        looseVerts = 0;
        if (body.Caps.Count < 4) return -1;
        float low = clothLoose * body.Race, high = 1.6f * clothLoose * body.Race;
        int total = 0, loose = 0;
        foreach (var (pos, asg) in Blocks(m))
        {
            var weighted = new bool[pos.Length];
            foreach (var a in asg) if (a.VertexIndex < pos.Length && a.BoneIndex < body.Bones && a.Weight > 0) weighted[a.VertexIndex] = true;
            for (int v = 0; v < pos.Length; v++)
            {
                if (!weighted[v]) continue;
                total++;
                float d = float.MaxValue;
                foreach (var (a, b, r) in body.Caps) d = MathF.Min(d, DistToSegment(pos[v], a, b) - r);
                if (d > (pos[v].Y < body.PelvisY ? low : high)) loose++;
            }
        }
        looseVerts = loose;
        return total > 0 ? (float)loose / total : 0;
    }

    // ---------------------------------------------------------------- the choice, once per (worn mesh, record, body skeleton)
    static readonly ConcurrentDictionary<string, ClothChoice> s_choice = new(StringComparer.OrdinalIgnoreCase);

    public static ClothChoice Of(CharacterPart part, string? wornPath, SkeletonRig body, string bodySkelName)
    {
        // Another code mod may draw a worn part with a mesh it made at run time: part.Mesh is then that mod's own name (no resource lookup
        // finds it), not the record's file. LEAF cannot rig a mesh that is not a file, so the part stays as that mod draws it. Not cached
        // (such names are often new per character and per wound) and logged as one counted rule line, not one line per mesh.
        // The lookup may answer with that mod's own name too (2026-12-21): what counts is whether there is a file.
        // OnDisk is checked BEFORE s_choice so a cached key can never answer for a run-time path that is not on disk.
        if (RunTimeMesh.OnDisk(wornPath) is null)
        {
            if (GeneratedBy(part) is { } own)
            {
                Interlocked.Increment(ref s_generated);
                var g = new ClothChoice(ClothKind.Skip, GeneratedWhy(part.Mesh, own));
                Leaf.LogRule("cloth choice generated", Strings.Format("log.decide", part.Mesh, part.Record?.Name ?? "?", part.Slot?.ToString() ?? "none", "still", g.Why, "-"));
                return g;
            }
            if (wornPath is not null)
            {
                Interlocked.Increment(ref s_generated);
                var m = new ClothChoice(ClothKind.Skip, "its mesh file is not on disk (another mod's run-time mesh?): LEAF leaves it as it is drawn");
                Leaf.LogRule("cloth choice no file", Strings.Format("log.decide", Path.GetFileName(wornPath), part.Record?.Name ?? "?", part.Slot?.ToString() ?? "none", "still", m.Why, "-"));
                return m;
            }
            // wornPath == null (lookup found no mesh): decide uncached so Hat/Hair choices made without a file are never cached under
            // bare part.Mesh where they could collide across wearers/slots or with a non-null wornPath. Decide with wornPath == null reads no mesh file.
            return DecideLogged(part, wornPath, body, out _);
        }
        string key = (wornPath ?? part.Mesh) + "|" + part.Record?.StringId + "|" + bodySkelName + "|" + (Patches.Garments.Backpacks ? "p" : "-") + (Patches.Garments.NewCapes ? "|d" : "");
        if (s_choice.TryGetValue(key, out var cached)) return cached;
        bool noFile = false;
        var choice = s_choice.GetOrAdd(key, _ => DecideLogged(part, wornPath, body, out noFile));
        if (noFile) s_choice.TryRemove(key, out _);
        return choice;
    }

    static ClothChoice DecideLogged(CharacterPart part, string? wornPath, SkeletonRig body, out bool noFile)
    {
        noFile = false;
        ClothChoice c;
        try { c = Decide(part, wornPath, body); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {   // 2026-12-21 (a Linux player's log): the game's lookup named a file that is not on disk (another mod's run-time mesh under a
            // folder that was never made). Like a generated mesh: it stays as that mod draws it; one counted line, not cached.
            noFile = true;
            Interlocked.Increment(ref s_generated);
            var m = new ClothChoice(ClothKind.Skip, "its mesh file is not on disk (another mod's run-time mesh?): LEAF leaves it as it is drawn");
            Leaf.LogRule("cloth choice no file", Strings.Format("log.decide", Path.GetFileName(wornPath ?? part.Mesh), part.Record?.Name ?? "?", part.Slot?.ToString() ?? "none", "still", m.Why, "-"));
            return m;
        }
        catch (Exception e) { c = new ClothChoice(ClothKind.Skip, "decision failed: " + e.GetType().Name + ": " + e.Message); }
        var inv = CultureInfo.InvariantCulture;
        string msg = Strings.Format("log.decide", Path.GetFileName(wornPath ?? part.Mesh), part.Record?.Name ?? "?", part.Slot?.ToString() ?? "none",
            c.Kind switch { ClothKind.Cloth => "CLOTH", ClothKind.Cape => "CAPE (hand rig)", ClothKind.Pack => "PACK (strap tassels)", ClothKind.Head => "HEAD (tails only, if leafcore finds any)", ClothKind.Strips => "STRIPS (armour still, its strips only, if leafcore finds any)", ClothKind.Hair => "HAIR (LEAF Hair strands, when the Hair setting is on)", _ => "still" }, c.Why,
            c.LoosePct >= 0 ? (100 * c.LoosePct).ToString("0", inv) + "%" : "-");
        if (wornPath is null) Leaf.LogRule("cloth choice uncached " + part.Mesh, msg);
        else Leaf.Log(msg);
        return c;
    }

    static ClothChoice Decide(CharacterPart part, string? wornPath, SkeletonRig body)
    {
        var k = Ini;
        string bare = Path.GetFileName(part.Mesh);
        // 1. slots / names
        // the Prayer necklace (ChainRig.h PRAYER_MESH_PREFIX): WP-F's bead segment takes it through R2, never the auto-rig
        if (bare.StartsWith("okranite_beads_", StringComparison.OrdinalIgnoreCase)) return new(ClothKind.Skip, "Okranite Prayer Beads: the bead segment draws it (WP-F)");
        if (part.Record?.Type == global::Meitou.Data.Fcs.FcsRecordType.LimbReplacement) return new(ClothKind.Skip, "limb replacement: part of the body");
        if (part.Slot == AttachSlot.Hat) return HeadChoice(part, bare, k);   // ChainRig.cpp IsHeadwearSlot -> ConsiderHeadTails (LEAF c98059c)
        if (part.Slot is AttachSlot.Hair or AttachSlot.Beard) return new(ClothKind.Hair, $"slot {part.Slot}: LEAF Hair finds its strands (HairBuild)");
        if (part.Slot is { } slot && IgnoredSlot(slot)) return new(ClothKind.Skip, $"slot {slot}: Kenshi draws it");
        if (part.Slot is null && IgnoredName(bare)) return new(ClothKind.Skip, "slotless part named like hair / beard / a limb");
        // 2. leaf.json
        var rule = LeafJsonRules.Find(bare, part.Record?.StringId, out string? from);
        if (rule is { Use: "none" }) return new(ClothKind.Skip, "leaf.json says \"use\": \"none\"", RuleFrom: from);
        if (rule is { AutoCloth: false } && rule.RigMesh is null && rule.Use is not "autocloth") return new(ClothKind.Skip, "leaf.json opts this item out of auto-cloth", RuleFrom: from);
        var word = LeafJsonRules.WordOf(rule);
        if (word == LeafJsonRules.Word.Off && rule?.RigMesh is null) return new(ClothKind.Skip, "leaf.json switches auto-cloth off (\"use\": \"" + (rule?.Use ?? "") + "\")", RuleFrom: from);
        bool force = word == LeafJsonRules.Word.Force;
        if (!k.BoneRoute) return new(ClothKind.Skip, "LEAF.ini: not the bone route (" + k + ")");
        if (wornPath is null) return new(ClothKind.Skip, "worn mesh file not found");
        // 2b. leaf.json "drape": active when New cape rigs is on, or when the entry also sets "autocloth": true (graduated from the test toggle,
        // 2026-12-30, Wheatstraw Cape): the named capes get the drape recipe, always as cloth (rigid test, armour class and 10% gate are for today's rig)
        int drape = (Patches.Garments.NewCapes || rule?.AutoCloth == true) ? LeafJsonRules.DrapeOf(rule) : 0;
        if (drape > 0) return new(ClothKind.Cloth, $"leaf.json \"drape\": \"{rule!.Drape}\"" + (rule.AutoCloth == true ? ": drape recipe" : ": the new cape rig (Settings > Mods, New cape rigs)") + ", feel cloth, " + (drape == 4 ? "rides the legs" : "cloak sheet"), 0, 0, RuleFrom: from, ForceSheet: drape != 4, Drape: drape);
        byte[] meshBytes = File.ReadAllBytes(wornPath);
        var mesh = OgreMeshReader.Read(meshBytes);
        // 3. rigid accessory / pack
        var dom = DominanceOf(meshBytes, mesh);
        var inv = CultureInfo.InvariantCulture;
        string domText = string.Format(inv, "{0} bone(s), {1:0}% of the vertices on one bone, {2}", dom.BonesUsed, 100 * dom.TopShare, dom.Source);
        int pinMode = LeafJsonRules.PinModeOf(rule);
        bool wrapGrids = rule?.Wrap == true;
        var regions = rule?.Regions;
        bool isPack = IsPack(part);
        if ((dom.Rigid || isPack) && pinMode == 0)
        {
            if (isPack && rule?.RigMesh is null)
            {
                if (!Patches.Garments.Backpacks) return new(ClothKind.Skip, (dom.Rigid ? "rigid pack (" : "multi-bone pack (") + domText + "); backpack tassels are off in the settings");
                if (!k.PackSway || !k.PackStraps) return new(ClothKind.Skip, (dom.Rigid ? "rigid pack (" : "multi-bone pack (") + domText + "); PackSway / PackStraps off in LEAF.ini");
                if (!dom.Rigid && (regions is null || regions.Length == 0)) return new(ClothKind.Skip, "multi-bone pack (" + domText + "): kept still (not cloth)");
                return new(ClothKind.Pack, (dom.Rigid ? "rigid pack (" : "multi-bone pack (") + domText + "): strap tassels" + (regions is { Length: > 0 } ? $" + {regions.Length} leaf.json region(s)" : ""), RuleFrom: from, Regions: regions);
            }
            if (rule?.RigMesh is null) return new(ClothKind.Skip, "rigid accessory (" + domText + ")");
        }
        // 4. armour class
        int cls = -1, mat = -1;
        if (part.Record?.Type == global::Meitou.Data.Fcs.FcsRecordType.Armour)
        {
            cls = Math.Clamp(part.Record.GetInt("class", 0), 0, 3);
            mat = Math.Clamp(part.Record.GetInt("material type", 0), 0, 3);
            if (k.AutoClothClass && (cls == 3 || cls == 2 || mat == 3) && rule?.RigMesh is null && !force && pinMode == 0)
                return new(ClothKind.Strips, (cls == 3 ? "armour class heavy" : cls == 2 ? "armour class medium" : "metal plate") + ": kept still, its strips only", cls, mat);
        }
        if (rule?.RigMesh is not null)   // the plugin's precedence: leaf.json > auto-cloth (a hand rig wins)
            return RigStore.HandRigReady
                ? new(ClothKind.Cape, $"leaf.json rig_mesh '{rule.RigMesh}': the hand rig, driven by the cape step", cls, mat, RuleFrom: from, RigMesh: rule.RigMesh)
                : new(ClothKind.Cloth, $"leaf.json rig_mesh '{rule.RigMesh}': the auto-rig stands in for the hand rig (cape step not ported yet)", cls, mat, RuleFrom: from, RigMesh: rule.RigMesh);
        // 5. looseness
        float share = LooseShare(mesh, BodyOf(body, k.Thigh), k.ClothLoose);
        if (share < 0 && pinMode == 0) return new(ClothKind.Skip, "body bones missing (under 4 capsules)", cls, mat);
        if (pinMode == 0 && !LooseEnough(share, force)) return new(ClothKind.Skip, $"under {CopyMinPct}% loose", cls, mat, share);
        bool feelOverride = false;
        if (rule?.Feel is { } rf)
        {
            int? fc = rf switch { "cloth" => 0, "light" => 1, "medium" => 2, "heavy" => 3, _ => null };
            if (fc is { } c) { cls = c; if (c <= 1) mat = 0; feelOverride = true; }
        }
        bool cloak = rule?.Cloak == true;
        string feel = cls switch { 0 => "cloth", 1 => "light", 2 => "medium", 3 => "heavy", _ => "unknown (light feel)" } + (mat == 2 ? ", chain" : "") + (feelOverride ? " (leaf.json)" : "") + (cloak ? ", cloak sheet" : "") + (pinMode > 0 ? $", pin={rule?.Pin}" : "") + (wrapGrids ? ", wrap" : "");
        return new(ClothKind.Cloth, (force ? "leaf.json says \"autocloth\": \"force\" (" + from + "); " : rule?.Use == "autocloth" ? "leaf.json asks for auto-cloth; " : "") + "loose garment, feel " + feel, cls, mat, share, from, ForceSheet: cloak, PinMode: pinMode, WrapGrids: wrapGrids, Regions: regions);
    }

    /// <summary>ChainRig.cpp ConsiderHeadTails: a hat-slot item gets a rig for its free-hanging tails alone (a hachigane's, a bandana's). The
    /// gate is here (HeadTails=1 in LEAF.ini and the page, the bone route, no leaf.json hand rig, never heavy armour); whether it HAS tails is
    /// leafcore's rig job (HeadTails.h FindTails, kind head): none -> state 0, the item stays Kenshi's.</summary>
    static ClothChoice HeadChoice(CharacterPart part, string bare, Keys k)
    {
        var rule = LeafJsonRules.Find(bare, part.Record?.StringId, out string? from);
        int cls = -1, mat = -1;
        if (part.Record?.Type == global::Meitou.Data.Fcs.FcsRecordType.Armour)
        {
            cls = Math.Clamp(part.Record.GetInt("class", 0), 0, 3);
            mat = Math.Clamp(part.Record.GetInt("material type", 0), 0, 3);
        }
        int pin = LeafJsonRules.PinModeOf(rule);
        var word = LeafJsonRules.WordOf(rule);
        bool optOut = (rule is { AutoCloth: false } && rule.Use is not "autocloth") || word == LeafJsonRules.Word.Off;
        var kind = HatKind(rule?.RigMesh is not null, rule?.Use == "none", k.HeadTails && Patches.Garments.HeadTails, k.BoneRoute, cls, RigStore.HandRigReady,
                           optOut, pin > 0, word == LeafJsonRules.Word.Force);
        return kind switch
        {
            ClothKind.Cape => new(ClothKind.Cape, $"slot Hat: leaf.json rig_mesh '{rule!.RigMesh}': the hand rig, driven by the cape step", cls, mat, RuleFrom: from, RigMesh: rule.RigMesh),
            ClothKind.Cloth when rule?.RigMesh is not null => new(ClothKind.Cloth, $"slot Hat: leaf.json rig_mesh '{rule.RigMesh}': the auto-rig stands in for the hand rig", cls, mat, RuleFrom: from, RigMesh: rule.RigMesh),
            ClothKind.Cloth => new(ClothKind.Cloth, $"slot Hat: leaf.json pin={rule?.Pin} auto-rig", cls, mat, RuleFrom: from, ForceSheet: rule?.Cloak == true, PinMode: pin, WrapGrids: rule?.Wrap == true),
            ClothKind.Head => new(ClothKind.Head, "slot Hat: the tail rig decides (leafcore HeadTails)", cls, mat),
            _ => new(ClothKind.Skip, rule?.Use == "none" ? "slot Hat: leaf.json says \"use\": \"none\""
                : !k.BoneRoute ? "slot Hat: not the bone route (" + k + ")"
                : optOut ? "slot Hat: leaf.json opts this item out of auto-cloth"
                : rule?.RigMesh is null && pin == 0 && !(k.HeadTails && Patches.Garments.HeadTails) ? "slot Hat: head tails off (" + (k.HeadTails ? "the settings page" : "LEAF.ini HeadTails=0") + ")"
                : "slot Hat: medium/heavy armour - kept still", cls, mat, RuleFrom: from),
        };
    }

    /// <summary>The hat slot's route (pure; the fuzz drives it). 2026-11-30 (user: "The Horn Ribbons - not moving AT ALL."): a leaf.json hand
    /// rig (rig_mesh) on a hat-slot item was sent to Skip ("a hand rig wins", but nothing started it), so hand-rigged headwear (the Shek Horn
    /// Ribbons, the Dust Rag Hood, a hand-rigged mane) never moved since 5a8b61b. Now a hand rig takes the hand-rig path (Cape, or the
    /// auto-rig stand-in), whatever the head-tails switch or the armour class, as on every other slot; "use": "none" still keeps it still.
    /// 2026-12-01 (auto-rig v2, merged from 9cdda1f): after the hand rig, a leaf.json opt-out ("autocloth": false, or a "use" that switches
    /// auto-cloth off) keeps it still; a leaf.json "pin" auto-rigs the hat item with that pin (a headband ribbon), whatever the head-tails
    /// switch; else the head-tails gate as before ("autocloth": "force" lets heavy armour's tails through).</summary>
    public static ClothKind HatKind(bool handRig, bool useNone, bool tailsOn, bool boneRoute, int armourClass, bool handRigReady,
                                    bool optOut = false, bool pinned = false, bool force = false)
    {
        if (useNone || !boneRoute) return ClothKind.Skip;
        if (handRig) return handRigReady ? ClothKind.Cape : ClothKind.Cloth;
        if (optOut) return ClothKind.Skip;
        if (pinned) return ClothKind.Cloth;
        if (!tailsOn || (armourClass >= 2 && !force)) return ClothKind.Skip;
        return ClothKind.Head;
    }

    /// <summary>For the offline check: forget every cached choice (and re-read LEAF.ini).</summary>
    public static void ResetForCheck() { s_choice.Clear(); s_keys = null; s_keysGen = -1; s_generated = 0; }

    // ---------------------------------------------------------------- parts another mod draws with its own generated mesh (2026-12-05)
    static int s_generated;

    /// <summary>Worn parts seen drawn with another mod's generated mesh (counted, for the check and the log).</summary>
    public static int GeneratedSeen => Volatile.Read(ref s_generated);

    /// <summary>The record's own mesh file when <paramref name="part"/> is drawn with something else (another mod swapped part.Mesh for a
    /// mesh it made); null when the part draws its record's file, or the record names none (a check's stand-in part).</summary>
    public static string? GeneratedBy(CharacterPart part)
    {
        string own;
        try { own = part.Record?.GetPath(part.Field) ?? ""; } catch { return null; }
        return DrawsOtherFile(own, part.Mesh) ? own : null;
    }

    /// <summary>Whether a part drawn as <paramref name="drawn"/> draws something other than its record's own file <paramref name="own"/>.
    /// Pure (the fuzz target decide.generated). Slashes, case and outer spaces do not make two paths differ; an empty side never counts.</summary>
    public static bool DrawsOtherFile(string? own, string? drawn)
    {
        if (string.IsNullOrWhiteSpace(own) || string.IsNullOrWhiteSpace(drawn)) return false;
        return !string.Equals(NormPath(own), NormPath(drawn), StringComparison.OrdinalIgnoreCase);
    }

    public static string GeneratedWhy(string drawn, string own) =>
        $"drawn with another mod's generated mesh '{drawn}' in place of its own {Path.GetFileName(own)}; LEAF cannot rig a mesh that is not a file, so it stays as that mod draws it";

    static string NormPath(string p) => p.Trim().Replace('\\', '/');
}

/// <summary>leaf.json rules of the active Kenshi mods (LeafJson.h: the last file with a match wins; in one file mesh + item id > item id > mesh).
/// Read once; only the keys the choice needs (mesh, item, use, autocloth, rig_mesh).</summary>
public static class LeafJsonRules
{
    /// <summary>Force: "autocloth": "force" (the whitelist, LeafJson.h AC_RULE_FORCE, 2026-11-21): past the armour-class rule and the 10% gate.
    /// Feel: optional "feel": "cloth" | "light" | "medium" | "heavy" overriding the FCS armour class tuning for forced-cloth garments.
    /// Cloak: optional "cloak": true (2026-11-24): whole-garment draped cloak sheet mode (leaf_rig_params.forceSheet).</summary>
    public sealed record RuleRegion(int Type, float Lo0, float Lo1, float Lo2, float Hi0, float Hi1, float Hi2);
    public const int RegionPendulum = 1, RegionSheet = 2, MaxRegions = 8;

    public sealed record Rule(string? Mesh, string? Item, string? Use, bool? AutoCloth, string? RigMesh, bool Force = false, string? Feel = null, bool Cloak = false,
                              string[]? Chains = null, string? Preset = null, float? MaxSwing = null,
                              RuleTuning? Tuning = null, IReadOnlyDictionary<string, RuleTuning>? Rigs = null, RuleSpread? Spread = null, RuleFlight? Flight = null,
                              string? Pin = null, bool Wrap = false, float? Air = null, RuleSash? Sash = null, RuleRegion[]? Regions = null, float? Trail = null, string? Drape = null, string? WhenDown = null);

    /// <summary>leaf.json "air" (2026-12-04, the poncho's loft; the user: "I LIKED when it got full loft"): how strongly the XPBD cape solver's
    /// air acts on this item's hand rig (its air density x air), AirMin..AirMax; none = 1 (XPBD's default). The legacy solver ignores it.</summary>
    public const float AirMin = 0.1f, AirMax = 20f;
    /// <summary>leaf.json "trail" (2026-12-23, the user: the hood strips, horn ribbons "should act like the cape"): how much this item's strips
    /// (hand-rigged chains) trail behind a running wearer, 0 (none, as before) .. 1; on a grid (a flag) it eases the pull back to the modelled shape. CapeChar.TrailParams / TrailHold.</summary>
    public const float TrailMin = 0f, TrailMax = 1f;


    /// <summary>Weapon-frame capsule collider for an "attach_rig" sash rule (Batch 1, 2026-12-20).</summary>
    public readonly record struct SashCollider(System.Numerics.Vector3 A, System.Numerics.Vector3 B, float Radius);

    /// <summary>Per-link or per-chain-prefix override inside a sash rule's "links" (or state's "links") block.</summary>
    public sealed record SashLinkRule(float? Hang = null, float? MaxSwing = null, float? Stiffness = null, float? Damping = null,
                                      bool? CapPosed = null, float? Radius = null, float? Wind = null,
                                      System.Numerics.Vector3? Hinge = null, bool? TwistToGravity = null,
                                      System.Numerics.Vector3? TwistAxis = null, float? MaxTwist = null, float? TwistStiffness = null)
    {
        public bool Any => Hang is not null || MaxSwing is not null || Stiffness is not null || Damping is not null
                        || CapPosed is not null || Radius is not null || Wind is not null
                        || Hinge is not null || TwistToGravity is not null || TwistAxis is not null
                        || MaxTwist is not null || TwistStiffness is not null;
    }

    /// <summary>State-specific ("back" or "drawn") override on an "attach_rig" sash rule.</summary>
    public sealed record SashStateRule(float? Hang = null, float? MaxSwing = null, float? Stiffness = null, float? Damping = null,
                                       bool? CapPosed = null, float? Wind = null, IReadOnlyDictionary<string, SashLinkRule>? Links = null)
    {
        public bool Any => Hang is not null || MaxSwing is not null || Stiffness is not null || Damping is not null
                        || CapPosed is not null || Wind is not null || Links is { Count: > 0 };
    }

    /// <summary>leaf.json "attach_rig" (2026-11-30, the weapon sash; extended 2026-12-20 Batch 1+2): on a rule whose "mesh" is a WEAPON's mesh,
    /// LEAF's own rig mesh hung on that weapon (its skeleton: a "Root" knot bone and Rig Convention chains LEAF_chain_*, all in the weapon's
    /// frame); "hang" 0..1 how much the tails hang with gravity instead of keeping their modelled line along the weapon (default 0.6);
    /// "max_swing" 1..175 degrees; "at" [x, y, z] moves the knot in the weapon's frame (each within +-50 units); "material" (optional) the
    /// string id of a material record for its texture; optional "cap_axis" ("hang" | "posed"), "stiffness" 0..1, "damping" 0.05..2, "radius"
    /// 0..5, "collide_links" bool, "colliders" weapon-frame capsules, "auto_collider" bool, "wind" 0..4, "settle" 0..2 seconds, "links"
    /// per-link/prefix overrides (including "hinge", "twist_to_gravity", "twist_axis", "max_twist", "twist_stiffness"), and "back" / "drawn"
    /// state overrides; "follow": "sheath" (2026-12-22) keeps the sash on the scabbard when the blade is drawn (default "weapon": it goes
    /// with the blade into the hand); "collide_body": false (2026-12-22) lets it ignore the body's capsules (a small tassel on a scabbard worn
    /// against the back or hip lies inside them and would be pushed out sideways for good), its own "colliders" still count.
    /// "keep_side": true, for a cord held at both ends (LEAF_cord_* bones, SashCord): it and its tassels stay on the side of the "colliders" they
    /// were modelled on, never between a scabbard and the wearer. Such a cord reads hang, damping (default 0.12), wind, radius and colliders;
    /// max_swing, stiffness and links are for hanging chains.</summary>
    public sealed record RuleSash(string Rig, float Hang, float? MaxSwing, System.Numerics.Vector3 At, string? Material = null,
                                  bool CapPosed = false, float? Stiffness = null, float? Damping = null, float Radius = 0f,
                                  bool? CollideLinks = null, SashCollider[]? Colliders = null, bool AutoCollider = false, float Wind = 0f,
                                  IReadOnlyDictionary<string, SashLinkRule>? Links = null, SashStateRule? Back = null, SashStateRule? Drawn = null,
                                  float Settle = 0f, bool FollowSheath = false, bool CollideBody = true, bool KeepSide = false)
    {
        public bool UseLinkCollision => CollideLinks ?? ((Colliders is { Length: > 0 }) || AutoCollider || Radius > 0f);
    }
    public const float SashHangDefault = 0.6f, SashAtMax = 50f, SashMaxSwing = 175f, SashRadiusMax = 5f, SashWindMax = 4f,
                       SashDampingMin = 0.05f, SashDampingMax = 2f, SashColliderCoordMax = 200f, SashColliderRadiusMin = 0.01f, SashColliderRadiusMax = 20f,
                       SashMaxTwist = 180f, SashSettleMax = 2f;
    public const int SashMaxColliders = 16, SashMaxLinkRules = 64;

    static float? SashNum(JsonElement o, string key, float lo, float hi) =>
        o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && double.IsFinite(v.GetDouble())
            ? Math.Clamp((float)v.GetDouble(), lo, hi) : null;

    static bool TryVec3(JsonElement o, string key, float limit, out System.Numerics.Vector3 v)
    {
        v = System.Numerics.Vector3.Zero;
        if (!o.TryGetProperty(key, out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != 3) return false;
        float x = 0, y = 0, z = 0; int i = 0;
        foreach (var e in a.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Number || !double.IsFinite(e.GetDouble())) return false;
            float f = Math.Clamp((float)e.GetDouble(), -limit, limit);
            if (i == 0) x = f; else if (i == 1) y = f; else z = f;
            i++;
        }
        v = new System.Numerics.Vector3(x, y, z);
        return true;
    }

    static bool TryCapAxis(JsonElement o, out bool? capPosed, out string? why)
    {
        capPosed = null; why = null;
        if (!o.TryGetProperty("cap_axis", out var c)) return true;
        if (c.ValueKind != JsonValueKind.String) { why = "\"cap_axis\" must be \"hang\" or \"posed\""; return false; }
        string s = (c.GetString() ?? "").Trim();
        if (s.Equals("hang", StringComparison.OrdinalIgnoreCase)) { capPosed = false; return true; }
        if (s.Equals("posed", StringComparison.OrdinalIgnoreCase)) { capPosed = true; return true; }
        why = "\"cap_axis\" must be \"hang\" or \"posed\"";
        return false;
    }

    static SashCollider[]? ParseSashColliders(JsonElement it, out string? why)
    {
        why = null;
        if (!it.TryGetProperty("colliders", out var arr)) return null;
        if (arr.ValueKind != JsonValueKind.Array) { why = "\"colliders\" must be an array"; return null; }
        var list = new List<SashCollider>();
        foreach (var e in arr.EnumerateArray())
        {
            if (list.Count >= SashMaxColliders) break;
            if (e.ValueKind != JsonValueKind.Object) continue;
            if (!TryVec3(e, "a", SashColliderCoordMax, out var a) || !TryVec3(e, "b", SashColliderCoordMax, out var b)) continue;
            if (SashNum(e, "r", SashColliderRadiusMin, SashColliderRadiusMax) is not float r) continue;
            list.Add(new SashCollider(a, b, r));
        }
        return list.Count > 0 ? list.ToArray() : null;
    }

    static bool TryUnitAxis(JsonElement o, string key, out System.Numerics.Vector3? axis, out string? why)
    {
        axis = null; why = null;
        if (!o.TryGetProperty(key, out _)) return true;
        if (!TryVec3(o, key, 100f, out var v) || v.LengthSquared() < 1e-6f)
        { why = $"\"{key}\" must be a non-zero [x, y, z] vector"; return false; }
        axis = System.Numerics.Vector3.Normalize(v);
        return true;
    }

    static IReadOnlyDictionary<string, SashLinkRule>? ParseSashLinks(JsonElement parent, out string? why)
    {
        why = null;
        if (!parent.TryGetProperty("links", out var obj)) return null;
        if (obj.ValueKind != JsonValueKind.Object) { why = "\"links\" must be an object"; return null; }
        var d = new Dictionary<string, SashLinkRule>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in obj.EnumerateObject())
        {
            if (d.Count >= SashMaxLinkRules) break;
            if (p.Name.Length == 0 || p.Name.StartsWith('_') || p.Value.ValueKind != JsonValueKind.Object) continue;
            if (!TryCapAxis(p.Value, out var cp, out why)) return null;
            if (!TryUnitAxis(p.Value, "hinge", out var hinge, out why)) return null;
            if (!TryUnitAxis(p.Value, "twist_axis", out var twistAxis, out why)) return null;
            bool? twistToGrav = p.Value.TryGetProperty("twist_to_gravity", out var tg) && tg.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? tg.GetBoolean() : null;
            var lr = new SashLinkRule(
                SashNum(p.Value, "hang", 0f, 1f),
                SashNum(p.Value, "max_swing", 1f, SashMaxSwing),
                SashNum(p.Value, "stiffness", 0f, 1f),
                SashNum(p.Value, "damping", SashDampingMin, SashDampingMax),
                cp,
                SashNum(p.Value, "radius", 0f, SashRadiusMax),
                SashNum(p.Value, "wind", 0f, SashWindMax),
                hinge,
                twistToGrav,
                twistAxis,
                SashNum(p.Value, "max_twist", 0f, SashMaxTwist),
                SashNum(p.Value, "twist_stiffness", 0f, 1f));
            if (lr.Any) d[p.Name] = lr;
        }
        return d.Count > 0 ? d : null;
    }

    static SashStateRule? ParseSashState(JsonElement it, string key, out string? why)
    {
        why = null;
        if (!it.TryGetProperty(key, out var o)) return null;
        if (o.ValueKind != JsonValueKind.Object) { why = $"\"{key}\" must be an object"; return null; }
        if (!TryCapAxis(o, out var cp, out why)) return null;
        var links = ParseSashLinks(o, out why);
        if (why is not null) return null;
        var st = new SashStateRule(
            SashNum(o, "hang", 0f, 1f),
            SashNum(o, "max_swing", 1f, SashMaxSwing),
            SashNum(o, "stiffness", 0f, 1f),
            SashNum(o, "damping", SashDampingMin, SashDampingMax),
            cp,
            SashNum(o, "wind", 0f, SashWindMax),
            links);
        return st.Any ? st : null;
    }

    /// <summary>The "attach_rig" block of one leaf.json item (pure; the fuzz drives it). Null + why = the rule is dropped; null + no why = none.
    /// It needs "mesh" (the weapon's) and goes without rig_mesh / chains / use / "autocloth": "force"; the rig name is a .mesh file name.</summary>
    public static RuleSash? ParseSash(JsonElement it, out string? why)
    {
        why = null;
        if (it.ValueKind != JsonValueKind.Object || !it.TryGetProperty("attach_rig", out var r)) return null;
        if (r.ValueKind != JsonValueKind.String) { why = "\"attach_rig\" must be a string (the sash rig's .mesh file name)"; return null; }
        string rig = Path.GetFileName(r.GetString() ?? "");
        if (rig.Length is < 6 or > 120 || !rig.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase) || rig.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        { why = "\"attach_rig\" must name a .mesh file (6..120 characters)"; return null; }
        if (!it.TryGetProperty("mesh", out var m) || m.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(m.GetString()))
        { why = "\"attach_rig\" needs \"mesh\" (the weapon's mesh)"; return null; }
        foreach (var k in new[] { "rig_mesh", "chains", "use" })
            if (it.TryGetProperty(k, out _)) { why = $"\"attach_rig\" goes without \"{k}\""; return null; }
        if (it.TryGetProperty("autocloth", out var ac) && ac.ValueKind == JsonValueKind.String) { why = "\"attach_rig\" goes without \"autocloth\": \"force\""; return null; }
        float hang = SashHangDefault;
        if (it.TryGetProperty("hang", out var h))
        {
            if (h.ValueKind != JsonValueKind.Number || !double.IsFinite(h.GetDouble())) { why = "\"hang\" must be a number 0..1"; return null; }
            hang = Math.Clamp((float)h.GetDouble(), 0f, 1f);
        }
        float? swing = SashNum(it, "max_swing", 1f, SashMaxSwing);
        var at = System.Numerics.Vector3.Zero;
        if (it.TryGetProperty("at", out var a))
        {
            if (a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != 3 || a.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.Number || !double.IsFinite(e.GetDouble())))
            { why = "\"at\" must be [x, y, z] numbers"; return null; }
            var v = a.EnumerateArray().Select(e => Math.Clamp((float)e.GetDouble(), -SashAtMax, SashAtMax)).ToArray();
            at = new System.Numerics.Vector3(v[0], v[1], v[2]);
        }
        if (!TryCapAxis(it, out var capPosed, out why)) return null;
        var colliders = ParseSashColliders(it, out why);
        if (why is not null) return null;
        var links = ParseSashLinks(it, out why);
        if (why is not null) return null;
        var back = ParseSashState(it, "back", out why);
        if (why is not null) return null;
        var drawn = ParseSashState(it, "drawn", out why);
        if (why is not null) return null;
        float? stiffness = SashNum(it, "stiffness", 0f, 1f);
        float? damping = SashNum(it, "damping", SashDampingMin, SashDampingMax);
        float radius = SashNum(it, "radius", 0f, SashRadiusMax) ?? 0f;
        bool? collideLinks = it.TryGetProperty("collide_links", out var cl) && cl.ValueKind is JsonValueKind.True or JsonValueKind.False ? cl.GetBoolean() : null;
        bool autoCol = it.TryGetProperty("auto_collider", out var au) && au.ValueKind == JsonValueKind.True;
        float wind = SashNum(it, "wind", 0f, SashWindMax) ?? 0f;
        float settle = SashNum(it, "settle", 0f, SashSettleMax) ?? 0f;
        string? mat = it.TryGetProperty("material", out var mt) && mt.ValueKind == JsonValueKind.String && mt.GetString() is { Length: > 0 and <= 200 } ms2 ? ms2 : null;
        bool sheath = false;
        if (it.TryGetProperty("follow", out var fo))
        {
            string? fs = fo.ValueKind == JsonValueKind.String ? fo.GetString() : null;
            if (string.Equals(fs, "sheath", StringComparison.OrdinalIgnoreCase)) sheath = true;
            else if (!string.Equals(fs, "weapon", StringComparison.OrdinalIgnoreCase)) { why = "\"follow\" must be \"weapon\" or \"sheath\""; return null; }
        }
        return new RuleSash(rig, hang, swing, at, mat, capPosed ?? false, stiffness, damping, radius, collideLinks, colliders, autoCol, wind, links, back, drawn, settle, sheath,
            !(it.TryGetProperty("collide_body", out var cb) && cb.ValueKind == JsonValueKind.False),
            it.TryGetProperty("keep_side", out var ks) && ks.ValueKind == JsonValueKind.True);
    }

    /// <summary>leaf.json "chains" (body chains, LeafJson.h): 1..8 bone-name prefixes, each 1..47 characters from A-Z a-z 0-9 _ -, case ignored, no
    /// duplicates (lower-cased). Null + why: the rule is dropped (as LeafJson.h drops the item).</summary>
    public static string[]? ParseChains(JsonElement v, out string? why)
    {
        why = null;
        if (v.ValueKind != JsonValueKind.Array) { why = "\"chains\" must be an array"; return null; }
        int n = v.GetArrayLength();
        if (n == 0) { why = "\"chains\" is empty"; return null; }
        if (n > MaxChains) { why = $"\"chains\" has more than {MaxChains} prefixes"; return null; }
        var list = new List<string>();
        foreach (var e in v.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.String) { why = "a chain prefix must be a string"; return null; }
            string p = e.GetString() ?? "";
            if (p.Length is 0 or > 47 || !p.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-'))
            { why = $"chain prefix \"{p}\" must be 1..47 characters from A-Z a-z 0-9 _ -"; return null; }
            p = p.ToLowerInvariant();
            if (list.Contains(p)) { why = $"chain prefix \"{p}\" is listed twice (case is ignored)"; return null; }
            list.Add(p);
        }
        return list.ToArray();
    }
    public const int MaxChains = 8;
    /// <summary>leaf.json tuning keys (LeafJson.h Tuning, clamped to its ranges); null = not set. 2026-11-28: read for hand rigs.</summary>
    public sealed record RuleTuning(float? Stiffness, float? Looseness, float? WindDrag, float? MaxSwing, float? Gravity)
    {
        public bool Any => Stiffness is not null || Looseness is not null || WindDrag is not null || MaxSwing is not null || Gravity is not null;
        /// <summary>LeafJson.h RigTuningFor: later wins per key.</summary>
        public static RuleTuning Merge(params RuleTuning?[] layers)
        {
            float? s = null, l = null, w = null, m = null, g = null;
            foreach (var t in layers) { if (t is null) continue; s = t.Stiffness ?? s; l = t.Looseness ?? l; w = t.WindDrag ?? w; m = t.MaxSwing ?? m; g = t.Gravity ?? g; }
            return new RuleTuning(s, l, w, m, g);
        }
    }
    /// <summary>"spread" (LeafJson.h SpreadRule): per grid, the open direction (model space); the speeds (m/s), the ease (s), the hold while open.</summary>
    public sealed record RuleSpread(float FromMps, float FullMps, float EaseS, float Hold, IReadOnlyDictionary<string, System.Numerics.Vector3> Rigs);

    static float? Num(JsonElement o, string key, float lo, float hi) =>
        o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? Math.Clamp((float)v.GetDouble(), lo, hi) : null;
    static RuleTuning? TuningOf(JsonElement o)
    {
        var t = new RuleTuning(Num(o, "stiffness", 0, 1), Num(o, "looseness", 0, 1), Num(o, "wind_drag", 0, 4), Num(o, "max_swing", 0, 180), Num(o, "gravity", 0, 4));
        return t.Any ? t : null;
    }
    static IReadOnlyDictionary<string, RuleTuning>? RigsOf(JsonElement it)
    {
        if (!it.TryGetProperty("rigs", out var r) || r.ValueKind != JsonValueKind.Object) return null;
        var d = new Dictionary<string, RuleTuning>(StringComparer.Ordinal);
        foreach (var p in r.EnumerateObject()) if (!p.Name.StartsWith('_') && p.Value.ValueKind == JsonValueKind.Object && TuningOf(p.Value) is { } t) d[p.Name] = t;
        return d.Count > 0 ? d : null;
    }
    static RuleSpread? SpreadOf(JsonElement it, string label)
    {
        if (!it.TryGetProperty("spread", out var s) || s.ValueKind != JsonValueKind.Object) return null;
        if (!s.TryGetProperty("rigs", out var r) || r.ValueKind != JsonValueKind.Object) { Leaf.Log(Strings.Format("log.spread_bad", label, "no \"rigs\"")); return null; }
        var d = new Dictionary<string, System.Numerics.Vector3>(StringComparer.Ordinal);
        foreach (var p in r.EnumerateObject())
        {
            if (p.Name.StartsWith('_')) continue;
            if (p.Value.ValueKind != JsonValueKind.Array || p.Value.GetArrayLength() != 3 || p.Value.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.Number))
            { Leaf.Log(Strings.Format("log.spread_bad", label, $"\"{p.Name}\" is not [x, y, z]")); return null; }
            var a = p.Value.EnumerateArray().Select(e => Math.Clamp((float)e.GetDouble(), -1f, 1f)).ToArray();
            var v = new System.Numerics.Vector3(a[0], a[1], a[2]);
            if (v.LengthSquared() < 1e-4f) { Leaf.Log(Strings.Format("log.spread_bad", label, $"\"{p.Name}\" is a zero direction")); return null; }
            d[p.Name] = v;
        }
        if (d.Count == 0) return null;
        float from = Num(s, "from_speed", 0, 30) ?? 3.5f, full = Num(s, "full_speed", 0, 30) ?? 6f;
        if (full < from + 0.05f) full = from + 0.5f;
        return new RuleSpread(from, full, Num(s, "ease", 0.02f, 10) ?? 0.4f, Num(s, "hold", 0, 1) ?? 0.5f, d);
    }
    /// <summary>"flight" (LeafJson.h FlightRule, 2026-11-29): the cruise / dive directions per grid (model space), the ease (s), the hover and
    /// cruise beats (Hz, degrees each way), the flight speeds (m/s) over which the cruise beat fades out.</summary>
    public sealed record RuleFlight(float EaseS, float HoverHz, float HoverDeg, float CruiseHz, float CruiseDeg, float FadeFromMps, float FadeToMps,
                                    IReadOnlyDictionary<string, System.Numerics.Vector3> Cruise, IReadOnlyDictionary<string, System.Numerics.Vector3> Dive);

    static Dictionary<string, System.Numerics.Vector3>? DirsOf(JsonElement o, string label, string where)
    {
        var d = new Dictionary<string, System.Numerics.Vector3>(StringComparer.Ordinal);
        if (!o.TryGetProperty("rigs", out var r)) return d;
        if (r.ValueKind != JsonValueKind.Object) { Leaf.Log(Strings.Format("log.flight_bad", label, $"\"{where}\".\"rigs\" is not an object")); return null; }
        foreach (var p in r.EnumerateObject())
        {
            if (p.Name.StartsWith('_')) continue;
            if (p.Name == "*" || p.Value.ValueKind != JsonValueKind.Array || p.Value.GetArrayLength() != 3 || p.Value.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.Number))
            { Leaf.Log(Strings.Format("log.flight_bad", label, $"\"{where}\".\"{p.Name}\" is not [x, y, z]")); return null; }
            var a = p.Value.EnumerateArray().Select(e => Math.Clamp((float)e.GetDouble(), -1f, 1f)).ToArray();
            var v = new System.Numerics.Vector3(a[0], a[1], a[2]);
            if (!float.IsFinite(v.X + v.Y + v.Z) || v.LengthSquared() < 1e-4f) { Leaf.Log(Strings.Format("log.flight_bad", label, $"\"{where}\".\"{p.Name}\" is a zero direction")); return null; }
            d[p.Name] = v;
        }
        return d;
    }
    /// <summary>A bad "flight" (or one without a "spread") is logged and ignored; the item and its spread stay (as LeafJson.h).</summary>
    internal static RuleFlight? FlightOf(JsonElement it, string label, RuleSpread? spread)
    {
        if (!it.TryGetProperty("flight", out var f)) return null;
        if (f.ValueKind != JsonValueKind.Object) { Leaf.Log(Strings.Format("log.flight_bad", label, "not an object")); return null; }
        if (spread is null) { Leaf.Log(Strings.Format("log.flight_bad", label, "it moves the grids \"spread\" names; there is no spread")); return null; }
        float hoverHz = 4f, hoverDeg = 25f, cruiseHz = 2f, cruiseDeg = 8f, from = 10f, to = 20f;
        Dictionary<string, System.Numerics.Vector3>? cruise = new(StringComparer.Ordinal), dive = new(StringComparer.Ordinal);
        if (f.TryGetProperty("hover", out var h))
        {
            if (h.ValueKind != JsonValueKind.Object) { Leaf.Log(Strings.Format("log.flight_bad", label, "\"hover\" is not an object")); return null; }
            hoverHz = Num(h, "flap_hz", 0, 6) ?? hoverHz; hoverDeg = Num(h, "flap_deg", 0, 45) ?? hoverDeg;
        }
        if (f.TryGetProperty("cruise", out var c))
        {
            if (c.ValueKind != JsonValueKind.Object) { Leaf.Log(Strings.Format("log.flight_bad", label, "\"cruise\" is not an object")); return null; }
            cruiseHz = Num(c, "flap_hz", 0, 6) ?? cruiseHz; cruiseDeg = Num(c, "flap_deg", 0, 45) ?? cruiseDeg;
            from = Num(c, "fade_from", 0, 100) ?? from; to = Num(c, "fade_to", 0, 100) ?? to;
            if (to < from + 0.1f) to = from + 5f;
            cruise = DirsOf(c, label, "cruise"); if (cruise is null) return null;
        }
        if (f.TryGetProperty("dive", out var dv))
        {
            if (dv.ValueKind != JsonValueKind.Object) { Leaf.Log(Strings.Format("log.flight_bad", label, "\"dive\" is not an object")); return null; }
            dive = DirsOf(dv, label, "dive"); if (dive is null) return null;
        }
        return new RuleFlight(Num(f, "ease", 0.02f, 10) ?? 0.3f, hoverHz, hoverDeg, cruiseHz, cruiseDeg, from, to, cruise, dive);
    }
    /// <summary>leaf.json "drape" (AutoRig.h DrapeRecipeOf): 1 straw, 2 cape, 3 overlay, 4 skirt; 0 = none, and never for an item with a hand rig
    /// (the user, 2026-12-23: what is hand-rigged stays as it is).</summary>
    public static int DrapeOf(Rule? r) => r is null || r.RigMesh is not null ? 0 : r.Drape switch { "straw" => 1, "cape" => 2, "overlay" => 3, "skirt" => 4, _ => 0 };
    /// <summary>The word of one item, lower-cased; null when it is missing, not a string or unknown (pure; the fuzz drives it).</summary>
    public static string? DrapeWord(JsonElement it) =>
        it.ValueKind == JsonValueKind.Object && it.TryGetProperty("drape", out var d) && d.ValueKind == JsonValueKind.String
            ? d.GetString()!.ToLowerInvariant() switch { "straw" => "straw", "cape" => "cape", "overlay" => "overlay", "skirt" => "skirt", _ => null } : null;

    /// <summary>leaf.json "pin" (auto-rig v2, LeafJson.h PinModeOf): 0 legacy, 1 auto, 2 top, 3 rigid.</summary>
    public static int PinModeOf(Rule? r) => r?.Pin switch { "auto" => 1, "top" => 2, "rigid" => 3, _ => 0 };

    /// <summary>"pin" / "wrap" of one leaf.json item, as LeafJson.h reads them (pure; the fuzz drives it): a pin must be a non-empty string,
    /// kept lower-cased when it is auto / top / rigid, else warned about and ignored; a wrap must be true or false. False = the item is
    /// dropped (why says it); an ignored pin comes back as null with a warning.</summary>
    static RuleRegion[]? RegionsOf(JsonElement it)
    {
        if (!it.TryGetProperty("regions", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        var list = new List<RuleRegion>();
        foreach (var e in arr.EnumerateArray())
        {
            if (list.Count >= MaxRegions || e.ValueKind != JsonValueKind.Object) continue;
            if (!e.TryGetProperty("type", out var tv) || tv.ValueKind != JsonValueKind.String) continue;
            int t = tv.GetString()!.ToLowerInvariant() switch { "pendulum" => RegionPendulum, "sheet" => RegionSheet, _ => 0 };
            if (t == 0) continue;
            if (!e.TryGetProperty("box", out var bv) || bv.ValueKind != JsonValueKind.Array || bv.GetArrayLength() != 6) continue;
            var vals = new float[6]; int vi = 0; bool ok = true;
            foreach (var b in bv.EnumerateArray())
            {
                if (b.ValueKind != JsonValueKind.Number) { ok = false; break; }
                vals[vi++] = Math.Clamp((float)b.GetDouble(), -1000f, 1000f);
            }
            if (!ok) continue;
            float x0 = Math.Min(vals[0], vals[3]), x1 = Math.Max(vals[0], vals[3]);
            float y0 = Math.Min(vals[1], vals[4]), y1 = Math.Max(vals[1], vals[4]);
            float z0 = Math.Min(vals[2], vals[5]), z1 = Math.Max(vals[2], vals[5]);
            if (!(x1 - x0 > 1e-3f && y1 - y0 > 1e-3f && z1 - z0 > 1e-3f)) continue;
            list.Add(new RuleRegion(t, x0, y0, z0, x1, y1, z1));
        }
        return list.Count > 0 ? list.ToArray() : null;
    }

    public static bool ParsePinWrap(JsonElement it, out string? pin, out bool wrap, out string? why, out string? warning)
    {
        pin = null; wrap = false; why = null; warning = null;
        if (it.ValueKind != JsonValueKind.Object) return true;
        if (it.TryGetProperty("pin", out var p))
        {
            if (p.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(p.GetString())) { why = "\"pin\" must be a non-empty string (auto, top or rigid)"; return false; }
            string v = p.GetString()!.ToLowerInvariant();
            if (v is "auto" or "top" or "rigid") pin = v;
            else warning = $"unknown pin \"{v}\" (known: auto, top, rigid); ignored";
        }
        if (it.TryGetProperty("wrap", out var w))
        {
            if (w.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) { why = "\"wrap\" must be true or false"; return false; }
            wrap = w.ValueKind == JsonValueKind.True;
        }
        return true;
    }

    public enum Word { None, Off, Ask, Force }
    /// <summary>LeafJson.h AutoClothRuleOf, mirrored: what a rule says about auto-cloth (a rig_mesh hand rig is decided before auto-cloth).</summary>
    public static Word WordOf(Rule? r)
    {
        if (r is null || r.RigMesh is not null) return Word.None;
        if (r.Use is "none" or "bones" or "attach" || r.AutoCloth == false) return Word.Off;
        if (r.Force) return Word.Force;
        if (r.Use == "autocloth" || r.AutoCloth == true) return Word.Ask;
        return Word.None;
    }
    sealed record FileRules(string Label, List<Rule> Rules);

    static List<FileRules>? s_files;
    public static Func<IEnumerable<(string Label, string Path)>>? SourcesOverride;   // the offline check's own files

    public static int Files => Load().Count;
    public static int RuleCount => Load().Sum(f => f.Rules.Count);

    static readonly object s_lock = new();

    static List<FileRules> Load()
    {
        if (s_files is not null) return s_files;
        lock (s_lock) return s_files ?? LoadLocked();
    }

    static List<FileRules> LoadLocked()
    {
        var list = new List<FileRules>();
        foreach (var (label, path) in SourcesOverride?.Invoke() ?? Sources())
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                var rules = new List<Rule>();
                if (doc.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                    foreach (var it in items.EnumerateArray())
                    {
                        string? S(string n) => it.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                        bool? auto = it.TryGetProperty("autocloth", out var a) ? a.ValueKind switch
                        { JsonValueKind.True => true, JsonValueKind.False => false, JsonValueKind.Number => a.GetDouble() != 0, _ => null } : null;
                        bool force = it.TryGetProperty("autocloth", out var af) && af.ValueKind == JsonValueKind.String && af.GetString() == "force";
                        if (force) auto = true;
                        string? use = S("use")?.ToLowerInvariant();
                        if (force && use is "none" or "bones" or "attach") continue;   // LeafJson.h drops it: "force" contradicts that "use"
                        string? mesh = S("mesh") is { } m ? Path.GetFileName(m).ToLowerInvariant() : null;
                        string? feel = S("feel")?.ToLowerInvariant();
                        bool cloak = it.TryGetProperty("cloak", out var cl) && cl.ValueKind == JsonValueKind.True;
                        string[]? chains = null;
                        if (it.TryGetProperty("chains", out var ch))
                        {
                            chains = ParseChains(ch, out string? why);
                            if (chains is null || mesh is null || S("rig_mesh") is not null || it.TryGetProperty("attach", out _) || use is not null || force)
                            {
                                Leaf.Log(Strings.Format("log.leafjson_chains_bad", label, why ?? "\"chains\" needs \"mesh\" (the body mesh) and goes without rig_mesh / attach / use / \"autocloth\": \"force\""));
                                continue;
                            }
                        }
                        float? maxSwing = it.TryGetProperty("max_swing", out var ms) && ms.ValueKind == JsonValueKind.Number ? (float)ms.GetDouble() : null;
                        var spread = SpreadOf(it, label);
                        var sash = ParseSash(it, out string? sashWhy);
                        if (sashWhy is not null) { Leaf.Log(Strings.Format("log.leafjson_sash_bad", label, sashWhy)); continue; }
                        if (!ParsePinWrap(it, out string? pin, out bool wrap, out string? pwWhy, out string? pwWarn))
                        { Leaf.Log(Strings.Format("log.leafjson_pin_bad", label, pwWhy ?? "")); continue; }
                        if (pwWarn is not null) Leaf.Log(Strings.Format("log.leafjson_pin_bad", label, pwWarn));
                        rules.Add(new Rule(mesh, S("item"), use, auto, S("rig_mesh"), force, feel, cloak, chains, S("preset")?.ToLowerInvariant(), maxSwing, TuningOf(it), RigsOf(it), spread, FlightOf(it, label, spread),
                                           pin, wrap, Num(it, "air", AirMin, AirMax), sash, RegionsOf(it), Num(it, "trail", TrailMin, TrailMax), DrapeWord(it), S("when_down")?.ToLowerInvariant()));
                    }
                list.Add(new FileRules(label, rules));
                Leaf.Log(Strings.Format("log.leafjson", label, rules.Count, rules.Count(r => r.RigMesh is not null)));
            }
            catch (Exception e) { Leaf.Log(Strings.Format("log.leafjson_bad", label, e.GetType().Name + ": " + e.Message)); }
        }
        return s_files = list;
    }

    /// <summary>Active Kenshi mods in load order (Kenshi\data\mods.cfg), each folder's leaf.json (Kenshi\mods\&lt;name&gt; or the Workshop).</summary>
    static IEnumerable<(string, string)> Sources()
    {
        // LEAF's own built-in list (the plugin's mods\LEAF\leaf.json, shipped in this mod's folder too) comes FIRST = lowest rank, like the
        // plugin (ChainRig.cpp LoadLeafFilesInner): a garment's own mod always wins. The LEAF / LEAFMeitou entries of mods.cfg are skipped.
        if (Leaf.Folder.Length > 0 && File.Exists(Path.Combine(Leaf.Folder, "leaf.json"))) yield return ("LEAF/leaf.json (built-in)", Path.Combine(Leaf.Folder, "leaf.json"));
        foreach (var f in ModFiles("leaf.json")) yield return f;
    }

    /// <summary>The file <paramref name="file"/> of every enabled mod that has one, in load order (label, path); LEAF's own folders are skipped.</summary>
    public static IEnumerable<(string, string)> ModFiles(string file)
    {
        string cfg = Path.Combine(Leaf.KenshiDir, "data", "mods.cfg");
        if (Leaf.KenshiDir.Length == 0 || !File.Exists(cfg)) yield break;
        string? workshop = KenshiFolder.Workshop(Leaf.KenshiDir, Leaf.Folder);
        foreach (var line in File.ReadAllLines(cfg))
        {
            string name = Path.GetFileNameWithoutExtension(line.Trim());
            if (name.Length == 0 || name.Equals("LEAF", StringComparison.OrdinalIgnoreCase) || name.Equals("LEAFMeitou", StringComparison.OrdinalIgnoreCase)) continue;
            string local = Path.Combine(Leaf.KenshiDir, "mods", name, file);
            if (File.Exists(local)) { yield return (name + "/" + file, local); continue; }
            if (workshop is null || !Directory.Exists(workshop)) continue;
            foreach (var dir in Directory.EnumerateDirectories(workshop))
                if (File.Exists(Path.Combine(dir, name + ".mod")) && File.Exists(Path.Combine(dir, file))) { yield return (name + "/" + file + " (Workshop)", Path.Combine(dir, file)); break; }
        }
    }

    public static Rule? Find(string meshFile, string? itemId, out string? from)
    {
        string m = Path.GetFileName(meshFile).ToLowerInvariant();
        var files = Load();
        for (int fi = files.Count - 1; fi >= 0; fi--)
        {
            Rule? best = null; int bestScore = 0;
            foreach (var r in files[fi].Rules)
            {
                if (r.Chains is not null) continue;   // a body-chain rule is about a body mesh, never a worn item (FindChains)
                if (r.Mesh is not null && r.Mesh != m) continue;
                if (r.Item is not null && (itemId is null || r.Item != itemId)) continue;
                int score = (r.Mesh is null ? 0 : 1) + (r.Item is null ? 0 : 2);
                if (score > bestScore) { best = r; bestScore = score; }
            }
            if (best is not null) { from = files[fi].Label; return best; }
        }
        from = null;
        return null;
    }

    /// <summary>The "chains" rule for a body mesh (file name, case ignored): the last mod in load order with one wins.</summary>
    public static Rule? FindChains(string bodyMesh, out string? from)
    {
        string m = Path.GetFileName(bodyMesh).ToLowerInvariant();
        var files = Load();
        for (int fi = files.Count - 1; fi >= 0; fi--)
            foreach (var r in files[fi].Rules)
                if (r.Chains is not null && r.Mesh == m) { from = files[fi].Label; return r; }
        from = null;
        return null;
    }

    public static void ResetForCheck() => s_files = null;
}
