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

public enum ClothKind { Skip, Cloth, Pack, Head, Cape, Strips }   // Strips (2026-11-21): armour the class rule keeps still, its strips swing

public sealed record ClothChoice(ClothKind Kind, string Why, int Class = -1, int Material = -1, float LoosePct = -1, string? RuleFrom = null, string? RigMesh = null, bool ForceSheet = false);

public static class ClothDecide
{
    public const float RigidShare = 0.85f;   // ChainRig.h CLOTH_RIGID_SHARE
    public const int CopyMinPct = 10;        // ChainRig.h CLOTH_COPY_MIN_PCT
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
    static IEnumerable<(Vector3[] Pos, List<OgreBoneAssignment> Asg)> Blocks(OgreMesh m)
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
    public static float LooseShare(OgreMesh m, Body body, float clothLoose)
    {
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
        return total > 0 ? (float)loose / total : 0;
    }

    // ---------------------------------------------------------------- the choice, once per (worn mesh, record, body skeleton)
    static readonly ConcurrentDictionary<string, ClothChoice> s_choice = new(StringComparer.OrdinalIgnoreCase);

    public static ClothChoice Of(CharacterPart part, string? wornPath, SkeletonRig body, string bodySkelName)
    {
        string key = (wornPath ?? part.Mesh) + "|" + part.Record?.StringId + "|" + bodySkelName + "|" + (Patches.Garments.Backpacks ? "p" : "-");
        return s_choice.GetOrAdd(key, _ =>
        {
            ClothChoice c;
            try { c = Decide(part, wornPath, body); }
            catch (Exception e) { c = new ClothChoice(ClothKind.Skip, "decision failed: " + e.GetType().Name + ": " + e.Message); }
            var inv = CultureInfo.InvariantCulture;
            Leaf.Log(Strings.Format("log.decide", Path.GetFileName(wornPath ?? part.Mesh), part.Record?.Name ?? "?", part.Slot?.ToString() ?? "none",
                c.Kind switch { ClothKind.Cloth => "CLOTH", ClothKind.Cape => "CAPE (hand rig)", ClothKind.Pack => "PACK (strap tassels)", ClothKind.Head => "HEAD (tails only, if leafcore finds any)", ClothKind.Strips => "STRIPS (armour still, its strips only, if leafcore finds any)", _ => "still" }, c.Why,
                c.LoosePct >= 0 ? (100 * c.LoosePct).ToString("0", inv) + "%" : "-"));
            return c;
        });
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
        byte[] meshBytes = File.ReadAllBytes(wornPath);
        var mesh = OgreMeshReader.Read(meshBytes);
        // 3. rigid accessory / pack
        var dom = DominanceOf(meshBytes, mesh);
        var inv = CultureInfo.InvariantCulture;
        string domText = string.Format(inv, "{0} bone(s), {1:0}% of the vertices on one bone, {2}", dom.BonesUsed, 100 * dom.TopShare, dom.Source);
        if (dom.Rigid)
        {
            if (IsPack(part) && rule?.RigMesh is null)
            {
                if (!Patches.Garments.Backpacks) return new(ClothKind.Skip, "rigid pack (" + domText + "); backpack tassels are off in the settings");
                if (!k.PackSway || !k.PackStraps) return new(ClothKind.Skip, "rigid pack (" + domText + "); PackSway / PackStraps off in LEAF.ini");
                return new(ClothKind.Pack, "rigid pack (" + domText + "): strap tassels (pack sway itself not yet in Meitou)");
            }
            if (rule?.RigMesh is null) return new(ClothKind.Skip, "rigid accessory (" + domText + ")");
        }
        // 4. armour class
        int cls = -1, mat = -1;
        if (part.Record?.Type == global::Meitou.Data.Fcs.FcsRecordType.Armour)
        {
            cls = Math.Clamp(part.Record.GetInt("class", 0), 0, 3);
            mat = Math.Clamp(part.Record.GetInt("material type", 0), 0, 3);
            if (k.AutoClothClass && (cls == 3 || cls == 2 || mat == 3) && rule?.RigMesh is null && !force)
                return new(ClothKind.Strips, (cls == 3 ? "armour class heavy" : cls == 2 ? "armour class medium" : "metal plate") + ": kept still, its strips only", cls, mat);
        }
        if (rule?.RigMesh is not null)   // the plugin's precedence: leaf.json > auto-cloth (a hand rig wins)
            return RigStore.HandRigReady
                ? new(ClothKind.Cape, $"leaf.json rig_mesh '{rule.RigMesh}': the hand rig, driven by the cape step", cls, mat, RuleFrom: from, RigMesh: rule.RigMesh)
                : new(ClothKind.Cloth, $"leaf.json rig_mesh '{rule.RigMesh}': the auto-rig stands in for the hand rig (cape step not ported yet)", cls, mat, RuleFrom: from, RigMesh: rule.RigMesh);
        // 5. looseness
        float share = LooseShare(mesh, BodyOf(body, k.Thigh), k.ClothLoose);
        if (share < 0) return new(ClothKind.Skip, "body bones missing (under 4 capsules)", cls, mat);
        if (share * 100 < CopyMinPct && !force) return new(ClothKind.Skip, $"under {CopyMinPct}% loose", cls, mat, share);
        bool feelOverride = false;
        if (rule?.Feel is { } rf)
        {
            int? fc = rf switch { "cloth" => 0, "light" => 1, "medium" => 2, "heavy" => 3, _ => null };
            if (fc is { } c) { cls = c; if (c <= 1) mat = 0; feelOverride = true; }
        }
        bool cloak = rule?.Cloak == true;
        string feel = cls switch { 0 => "cloth", 1 => "light", 2 => "medium", 3 => "heavy", _ => "unknown (light feel)" } + (mat == 2 ? ", chain" : "") + (feelOverride ? " (leaf.json)" : "") + (cloak ? ", cloak sheet" : "");
        return new(ClothKind.Cloth, (force ? "leaf.json says \"autocloth\": \"force\" (" + from + "); " : rule?.Use == "autocloth" ? "leaf.json asks for auto-cloth; " : "") + "loose garment, feel " + feel, cls, mat, share, from, ForceSheet: cloak);
    }

    /// <summary>ChainRig.cpp ConsiderHeadTails: a hat-slot item gets a rig for its free-hanging tails alone (a hachigane's, a bandana's). The
    /// gate is here (HeadTails=1 in LEAF.ini and the page, the bone route, no leaf.json hand rig, never heavy armour); whether it HAS tails is
    /// leafcore's rig job (HeadTails.h FindTails, kind head): none -> state 0, the item stays Kenshi's.</summary>
    static ClothChoice HeadChoice(CharacterPart part, string bare, Keys k)
    {
        if (!k.HeadTails || !Patches.Garments.HeadTails) return new(ClothKind.Skip, "slot Hat: head tails off (" + (k.HeadTails ? "the settings page" : "LEAF.ini HeadTails=0") + ")");
        if (!k.BoneRoute) return new(ClothKind.Skip, "slot Hat: not the bone route (" + k + ")");
        if (LeafJsonRules.Find(bare, part.Record?.StringId, out string? from) is { RigMesh: not null }) return new(ClothKind.Skip, "slot Hat: a leaf.json hand rig wins", RuleFrom: from);
        int cls = -1, mat = -1;
        if (part.Record?.Type == global::Meitou.Data.Fcs.FcsRecordType.Armour)
        {
            cls = Math.Clamp(part.Record.GetInt("class", 0), 0, 3);
            mat = Math.Clamp(part.Record.GetInt("material type", 0), 0, 3);
            if (cls == 3) return new(ClothKind.Skip, "slot Hat: heavy armour - kept still", cls, mat);
        }
        return new(ClothKind.Head, "slot Hat: the tail rig decides (leafcore HeadTails)", cls, mat);
    }

    /// <summary>For the offline check: forget every cached choice (and re-read LEAF.ini).</summary>
    public static void ResetForCheck() { s_choice.Clear(); s_keys = null; s_keysGen = -1; }
}

/// <summary>leaf.json rules of the active Kenshi mods (LeafJson.h: the last file with a match wins; in one file mesh + item id > item id > mesh).
/// Read once; only the keys the choice needs (mesh, item, use, autocloth, rig_mesh).</summary>
public static class LeafJsonRules
{
    /// <summary>Force: "autocloth": "force" (the whitelist, LeafJson.h AC_RULE_FORCE, 2026-11-21): past the armour-class rule and the 10% gate.
    /// Feel: optional "feel": "cloth" | "light" | "medium" | "heavy" overriding the FCS armour class tuning for forced-cloth garments.
    /// Cloak: optional "cloak": true (2026-11-24): whole-garment draped cloak sheet mode (leaf_rig_params.forceSheet).</summary>
    public sealed record Rule(string? Mesh, string? Item, string? Use, bool? AutoCloth, string? RigMesh, bool Force = false, string? Feel = null, bool Cloak = false);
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
                        rules.Add(new Rule(mesh, S("item"), use, auto, S("rig_mesh"), force, feel, cloak));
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
        string cfg = Path.Combine(Leaf.KenshiDir, "data", "mods.cfg");
        if (Leaf.KenshiDir.Length == 0 || !File.Exists(cfg)) yield break;
        string workshop = Path.GetFullPath(Path.Combine(Leaf.KenshiDir, "..", "..", "workshop", "content", "233860"));
        foreach (var line in File.ReadAllLines(cfg))
        {
            string name = Path.GetFileNameWithoutExtension(line.Trim());
            if (name.Length == 0 || name.Equals("LEAF", StringComparison.OrdinalIgnoreCase) || name.Equals("LEAFMeitou", StringComparison.OrdinalIgnoreCase)) continue;
            string local = Path.Combine(Leaf.KenshiDir, "mods", name, "leaf.json");
            if (File.Exists(local)) { yield return (name + "/leaf.json", local); continue; }
            if (!Directory.Exists(workshop)) continue;
            foreach (var dir in Directory.EnumerateDirectories(workshop))
                if (File.Exists(Path.Combine(dir, name + ".mod")) && File.Exists(Path.Combine(dir, "leaf.json"))) { yield return (name + "/leaf.json (Workshop)", Path.Combine(dir, "leaf.json")); break; }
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

    public static void ResetForCheck() => s_files = null;
}
