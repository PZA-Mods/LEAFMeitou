// LEAF for Meitou: offline check of leaf.json "trail" (hand-rigged strips that trail like a cape; author PZA, GPLv3 or later). Never shipped.
// The parameter blend itself (0 = untouched), then, when LEAF_CHECK_GARMENTS names a staged garment mod folder, each of its "trail" / "air" items
// through the real path (HandRig.Spec -> extended rig -> CapeChar -> leafcore): stand 2 s, run 11 m/s for 3 s with a static body, and compare how far
// the strips' free ends stream behind their pinned ends with the item's rule and with the same rule minus "trail" / "air".
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;
using PZA.LEAF.Meitou;
using PZA.LEAF.Meitou.Cloth;
using PZA.LEAF.Meitou.Native;

static partial class LeafCheck
{
    static void TrailCheck(string kenshi)
    {
        Console.WriteLine("== leaf.json \"trail\": strips that trail like a cape");
        var p0 = LeafCore.DefaultCapeParams();
        var same = CapeChar.TrailParams(p0, 0f); var full = CapeChar.TrailParams(p0, 1f); var over = CapeChar.TrailParams(p0, 9f);
        Check(same.StrandAirDrag == p0.StrandAirDrag && same.StrandMass == p0.StrandMass && same.StrandHoldBody == p0.StrandHoldBody, "trail 0 leaves the strip settings as they were");
        Check(Math.Abs(full.StrandAirDrag - 14) < 1e-5 && Math.Abs(full.StrandGravity - 0.55) < 1e-5 && Math.Abs(full.StrandMass - 1.2) < 1e-5
              && Math.Abs(full.StrandMaxBend - 42) < 1e-5 && Math.Abs(full.StrandHoldBody - 0.005) < 1e-5 && over.StrandAirDrag == full.StrandAirDrag
              && full.CapeDrag == p0.CapeDrag, "trail 1 = air 14, gravity 0.55, tip mass 1.2, max bend 42, hold 0.005; above 1 = 1");

        Check(CapeChar.TrailHold(-1, 0) == 0.05f && Math.Abs(CapeChar.TrailHold(-1, 1) - 0.005f) < 1e-6 && CapeChar.TrailHold(0, 1) == 0 && CapeChar.TrailHold(0.003f, 1) == 0.003f, "trail on a sheet: hold 0.05 -> 0.005, never above the player's own");

        string? dir = Environment.GetEnvironmentVariable("LEAF_CHECK_GARMENTS");
        if (string.IsNullOrEmpty(dir)) { Console.WriteLine("  (info) LEAF_CHECK_GARMENTS not set: no garment run"); return; }
        string tmp = Path.Combine(Path.GetTempPath(), "leafmeitou_check_trail.leaf.json");
        bool found0 = Leaf.IniFound; var src0 = LeafJsonRules.SourcesOverride;
        try
        {
            Leaf.IniFound = false; CapeChar.ResetSettingsForCheck();
            string own = Path.Combine(dir, "leaf.json");
            var doc = JsonNode.Parse(File.ReadAllText(own))!;
            var items = doc["items"]!.AsArray().Select(x => x!.AsObject()).Where(o => o.ContainsKey("trail") || ((string)o["mesh"]!).Contains("war_banner")).ToList();
            var work = items.Select(o => (Worn: (string)o["mesh"]!, Rig: (string)o["rig_mesh"]!, Strips: !((string)o["mesh"]!).Contains("war_banner"))).ToList();
            foreach (var o in items) { o.Remove("trail"); o.Remove("air"); }
            File.WriteAllText(tmp, doc.ToJsonString());
            if (Environment.GetEnvironmentVariable("LEAF_CHECK_FRONT") == "1") { FrontRun(kenshi, dir, own); return; }
            FrontRun(kenshi, dir, own, check: true);
            Check(work.Count > 0, $"garments with \"trail\" / the banner in {dir}: {work.Count}");
            if (Environment.GetEnvironmentVariable("LEAF_CHECK_TRAIL_SWEEP") == "1") TrailSweep(kenshi, dir);
            foreach (var (worn, rigMesh, strips) in work)
            {
                string sk = Path.GetFileNameWithoutExtension(rigMesh).EndsWith("_f", StringComparison.Ordinal) ? "female_skeleton" : "male_skeleton";
                string skel = Path.Combine(kenshi, "data", "character", "meshes", sk, sk + ".skeleton");
                var body = new SkeletonRig(OgreSkeletonReader.Read(File.ReadAllBytes(skel)));
                var spec = HandRig.Spec(worn, Path.Combine(dir, rigMesh), body, sk + ".skeleton", out string why);
                var ext = spec is null ? null : RigStore.Extended(body, [], [spec]);
                if (ext is null) { Check(false, $"{worn}: no extended rig ({why})"); continue; }
                CapeChar.NoteBodySkel(ext, skel);
                if (strips && Environment.GetEnvironmentVariable("LEAF_CHECK_STRIP_SWEEP") == "1")
                {
                    float keep = CapeChar.StripHold;
                    foreach (var h in new[] { 0.02f, 0.008f, 0.005f, 0.003f, 0.002f }) { CapeChar.StripHold = h; Console.WriteLine($"  (sweep) {worn} hold {h}: behind / farthest / wave at " + string.Join("; ", new[] { 1.5f, 4f, 7f, 11f, 14f }.Select(v => { double b = TrailRun(ext, own, out _, out _, out double o, v); return $"{v} m/s {b:0.0} / {o:0.0} / {s_wave:0.00}"; }))); }
                    CapeChar.StripHold = keep;
                }
                double before = TrailRun(ext, tmp, out bool ok0, out _, out double m0), after = TrailRun(ext, own, out bool ok1, out int n, out double m1);
                Check(ok0 && ok1 && double.IsFinite(after) && after > before + 0.8
                      && (strips ? m1 > 4 && m1 < 5 && m0 < 0.7 : after > 3 && after < 5.5), $"{worn}: {n} {(strips ? "strips" : "flag columns")}, free ends {after:0.0} units behind their pinned ends at 11 m/s (without the setting {before:0.0}), farthest from the modelled shape {m1:0.00} (without {m0:0.00}), all finite");
            }
        }
        finally
        {
            LeafJsonRules.SourcesOverride = src0; LeafJsonRules.ResetForCheck(); Leaf.IniFound = found0; CapeChar.ResetSettingsForCheck();
            try { File.Delete(tmp); } catch { }
        }
    }

    /// <summary>LEAF_CHECK_TRAIL_SWEEP=1: the banner's mean hem (below / behind its pins) by "air" and "trail", to set against the LEAF Sandbox. Info only.</summary>
    static void TrailSweep(string kenshi, string dir)
    {
        string skel = Path.Combine(kenshi, "data", "character", "meshes", "male_skeleton", "male_skeleton.skeleton");
        var body = new SkeletonRig(OgreSkeletonReader.Read(File.ReadAllBytes(skel)));
        var spec = HandRig.Spec("pza_war_banner_worn.mesh", Path.Combine(dir, "pza_war_banner.mesh"), body, "male_skeleton.skeleton", out _);
        var ext = spec is null ? null : RigStore.Extended(body, [], [spec]); if (ext is null) return;
        CapeChar.NoteBodySkel(ext, skel);
        string tmp = Path.Combine(Path.GetTempPath(), "leafmeitou_check_trail_sweep.leaf.json");
        foreach (var v in new[] { 6f, 11f }) foreach (var trail in new[] { "0", "0.6", "0.75", "0.9", "1" }) foreach (var air in new[] { "0.3", "0.45", "0.6", "0.8", "1", "11" })
        {
            File.WriteAllText(tmp, "{\"leaf\":1,\"items\":[{\"mesh\":\"pza_war_banner_worn.mesh\",\"rig_mesh\":\"pza_war_banner.mesh\",\"air\":" + air + ",\"trail\":" + trail + "}]}");
            double behind = TrailRun(ext, tmp, out _, out _, out double off, v);
            Console.WriteLine($"  (sweep) banner {v} m/s, trail {trail}, air {air}: behind {behind:0.00}, below {s_below:0.00}, spread over time {s_wave:0.00}, off the shape {off:0.00}");
        }
        try { File.Delete(tmp); } catch { }
    }
    /// <summary>LEAF_CHECK_FRONT=1: where the Wayfarer's Cape goes when the wearer moves forward, sideways or back first (a board in a skid), alone and
    /// with the hood in either order. Info only. front = share of the cloth's bones further than 1 unit (10 cm) in front of the neck (+Z = the way the body faces).</summary>
    static void FrontRun(string kenshi, string dir, string own, bool check = false)
    {
        string skel = Path.Combine(kenshi, "data", "character", "meshes", "male_skeleton", "male_skeleton.skeleton");
        var body = new SkeletonRig(OgreSkeletonReader.Read(File.ReadAllBytes(skel)));
        var cape = HandRig.Spec("pza_wayfarer_cape_worn.mesh", Path.Combine(dir, "pza_wayfarer_cape.mesh"), body, "male_skeleton.skeleton", out _);
        var hood = HandRig.Spec("pza_dust_rag_hood_worn.mesh", Path.Combine(dir, "pza_dust_rag_hood.mesh"), body, "male_skeleton.skeleton", out _);
        if (check) { if (cape is not null) TurnRun(body, cape, skel, true); return; }
        if (cape is null || hood is null) { Console.WriteLine("  (front) no rig"); return; }
        LeafJsonRules.SourcesOverride = () => [("check", own)]; LeafJsonRules.ResetForCheck();
        bool tilts = Environment.GetEnvironmentVariable("LEAF_CHECK_FRONT_TILT") == "1";   // the cape alone on a body leaning forward / to its side (a board on a slope)
        if (Environment.GetEnvironmentVariable("LEAF_CHECK_FRONT_TURN") == "1") { TurnRun(body, cape, skel); return; }
        foreach (var (name, set, lean, roll) in tilts
            ? new[] { (0f, 0f), (30f, 0f), (57f, 0f), (-30f, 0f), (-57f, 0f), (0f, 57f), (40f, 40f), (90f, 0f) }.Select(t => ($"lean {t.Item1} roll {t.Item2}", new[] { cape }, t.Item1, t.Item2)).ToArray()
            : new[] { ("alone", new[] { cape }, 0f, 0f), ("cape, hood", new[] { cape, hood }, 0f, 0f), ("hood, cape", new[] { hood, cape }, 0f, 0f) })
        {
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, lean * MathF.PI / 180) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, roll * MathF.PI / 180);
            var ext = RigStore.Extended(body, [], set); if (ext is null) { Console.WriteLine($"  (front) {name}: no extended rig"); continue; }
            CapeChar.NoteBodySkel(ext, skel);
            foreach (var (way, deg) in new[] { ("forward", 0f), ("left", 90f), ("back-left", 135f), ("back first", 180f) }) foreach (float mps in new[] { 0f, 4f, 8f, 14f, 22f })
            {
                if (mps == 0 && deg != 0) continue;
                var cs = ext.Beads.Select(b => CapeChar.Create(ext, b, new object(), "check-front")!).ToArray();
                var bones = new Matrix4x4[ext.Rig.BoneCount]; var prev = new Matrix4x4[ext.Rig.BoneCount]; var at = Vector3.Zero;
                int ci = Enumerable.Range(0, set.Length).First(i => set[i] == cape); var seg = ext.Beads[ci];
                int n = 0, front = 0; double z = 0, top = 0, last = 0; int after = 0;
                for (int f = 0; f < 540; f++)
                {
                    ClothClock.SetForCheck(8000 + f / 60.0, 120000 + f, false); Array.Fill(bones, Matrix4x4.Identity);
                    float r = deg * MathF.PI / 180; if (f >= 60 && f < 300) at += new Vector3(MathF.Sin(r), 0, MathF.Cos(r)) * (mps * 10f / 60f * MathF.Min(1, (f - 60) / 60f));
                    foreach (var c in cs) c.Step(bones, prev, Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(at), 1f, null);
                    if (f is >= 180 and < 300 or >= 480) for (int h = seg.Base; h < seg.Base + seg.Count; h++)
                    {
                        var q = Vector3.Transform(ext.Rig.BindPosition[h], bones[h]); bool fr = q.Z > 1f;
                        if (f < 300) { n++; if (fr) front++; z += q.Z; top = Math.Max(top, q.Z); } else { after++; if (fr) last++; }
                    }
                }
                Console.WriteLine($"  (front) {name,-16} {way,-10} {mps,2} m/s: {100.0 * front / n,3:0}% in front while moving (mean {z / n:0.0}, farthest {top:0.0}); 3 s after stopping {100.0 * last / after:0}%");
            }
        }
    }
    /// <summary>LEAF_CHECK_FRONT_TURN=1: the body turned in its POSE (the bones) while the character's heading stays: standing, lying as in a ragdoll (on its
    /// back / its face), and after it stands up again. front: the share of the cloth's bones over 1 unit (10 cm) before the neck, in the body's own frame.</summary>
    static void TurnRun(SkeletonRig body, BeadSpec cape, string skel, bool check = false)
    {
        double worst = 0; int cases = 0;
        var ext = RigStore.Extended(body, [], new[] { cape })!; CapeChar.NoteBodySkel(ext, skel); var seg = ext.Beads[0];
        foreach (float turnDeg in check ? new[] { 0f, 120f, 180f } : new[] { 0f, 45f, 70f, 90f, 120f, 150f, 180f }) foreach (var (what, pitch) in new[] { ("stands", 0f), ("on its face", 90f), ("on its back", -90f) }) foreach (float mps in new[] { 0f, 8f })
        {
            if (pitch != 0 && mps != 0) continue;
            var c = CapeChar.Create(ext, seg, new object(), "check-turn")!; var bones = new Matrix4x4[ext.Rig.BoneCount]; var prev = new Matrix4x4[ext.Rig.BoneCount]; var at = Vector3.Zero;
            int n = 0, front = 0, n2 = 0, back = 0; double z = 0;
            for (int f = 0; f < 420; f++)
            {
                ClothClock.SetForCheck(9000 + f / 60.0, 150000 + f, false);
                float k = Math.Clamp((f - 60) / 30f, 0, 1) * Math.Clamp((270 - f) / 30f, 0, 1);   // turned from 0.5 s on for 2.5 s, then back up in half a second
                var r = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turnDeg * MathF.PI / 180 * k) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch * MathF.PI / 180 * k);
                Array.Copy(bones, prev, bones.Length); Array.Fill(bones, Matrix4x4.CreateFromQuaternion(r) * Matrix4x4.CreateTranslation(0, pitch != 0 ? 3 * k : 0, 0));
                if (f >= 60) at += new Vector3(0, 0, mps * 10f / 60f * MathF.Min(1, (f - 60) / 60f));
                c.Step(bones, prev, Matrix4x4.CreateTranslation(at), 1f, null);
                if (f is >= 180 and < 240 or >= 360) for (int h = seg.Base; h < seg.Base + seg.Count; h++)
                {
                    var q = Vector3.Transform(Vector3.Transform(ext.Rig.BindPosition[h], bones[h]) - new Vector3(0, pitch != 0 ? 3 * k : 0, 0), Quaternion.Conjugate(r));
                    if (f < 240) { n++; if (q.Z > 1f) front++; z += q.Z; } else { n2++; if (q.Z > 1f) back++; }
                }
            }
            worst = Math.Max(worst, Math.Max((double)front / n, (double)back / n2)); cases++;
            if (!check) Console.WriteLine($"  (front) {what,-11} turned {turnDeg,3:0} {mps,2} m/s: {100.0 * front / n,3:0}% in front (mean {z / n:0.0}); 2 s after it is back {100.0 * back / n2,3:0}%");
        }
        if (check) Check(worst == 0, $"cape front: with the pose turned from the heading, standing and lying, {100 * worst:0}% of the Wayfarer's Cape comes in front of the neck ({cases} cases, 0% wanted)");
    }
    static double s_below, s_wave;

    /// <summary>A static body keeps strips close: until 2026-12-25 trail 1 left a hold of 0.02 per frame, about 72 units/s2 per unit off the modelled shape, against
    /// the air's 264..660 at 11 m/s: 1 to 2 units (the running animation's lean and bounce add the rest). Now 0.005: 4.4..4.5 off the shape. With 0.02 the LEAF Sandbox StaticPose=1 is the reference:
    /// ribbons 1.47..1.50 (without 0.43..0.44), hood 1.46..1.49 (0.20..0.42), hood F 1.31..1.45 (0.13..0.41); the approved
    /// War Banner clip's hem 3.98 behind at 11 m/s, 2.23 at 6 (2026-12-23).
    /// The mean distance (model units, -Z = behind) of the segment's leaf bones behind the root bone of their own chain / column over the last 2 s.</summary>
    static double TrailRun(ExtRig ext, string leafJson, out bool ok, out int ends, out double maxOff, float mps = 11f)
    {
        maxOff = 0;
        LeafJsonRules.SourcesOverride = () => [("check", leafJson)]; LeafJsonRules.ResetForCheck();
        ok = false; ends = 0;
        var cc = CapeChar.Create(ext, ext.Beads[0], new object(), "check-trail");
        if (cc is null) return double.NaN;
        // names: LEAF_chain_<name>_<k> (strips), LEAF_cloth_<name>_r<row>_c<col> (grids): one line per strip / column, first and last bone
        var seg = ext.Beads[0];
        var lines = Enumerable.Range(0, seg.Count).Select(k => (Name: seg.Spec.Bones[k].Name, H: seg.Base + k)).Select(b =>
        {
            var m = System.Text.RegularExpressions.Regex.Match(b.Name, @"^(.*)_r(\d+)_c(\d+)$");
            if (m.Success) return (Line: m.Groups[1].Value + "/c" + m.Groups[3].Value, K: int.Parse(m.Groups[2].Value), b.H);
            m = System.Text.RegularExpressions.Regex.Match(b.Name, @"^(.*)_(\d+)$");
            return m.Success ? (Line: m.Groups[1].Value, K: int.Parse(m.Groups[2].Value), b.H) : (Line: b.Name, K: 0, b.H);
        }).GroupBy(x => x.Line).Where(g => g.Count() > 1).Select(g => (Root: g.MinBy(x => x.K).H, Tip: g.MaxBy(x => x.K).H)).ToList();
        ends = lines.Count;
        var bones = new Matrix4x4[ext.Rig.BoneCount]; var prev = new Matrix4x4[ext.Rig.BoneCount];
        double sum = 0, below = 0, sq = 0; int n = 0; float z = 0; bool finite = true;
        for (int f = 0; f < 300; f++)
        {
            ClothClock.SetForCheck(8000 + f / 60.0, 120000 + f, false);
            Array.Fill(bones, Matrix4x4.Identity);
            if (f >= 120) z += mps * 10f / 60f;   // 11 m/s, the LEAF Sandbox clips' run
            cc.Step(bones, prev, Matrix4x4.CreateTranslation(0, 0, z), 1f, null);
            for (int h = seg.Base; h < ext.Rig.BoneCount; h++) finite &= float.IsFinite(bones[h].M41 + bones[h].M42 + bones[h].M43 + bones[h].M11);
            if (f >= 180) foreach (var (root, tip) in lines)
            {
                sum -= Vector3.Transform(ext.Rig.BindPosition[tip], bones[tip]).Z - Vector3.Transform(ext.Rig.BindPosition[root], bones[root]).Z; n++;
                double bz = ext.Rig.BindPosition[root].Z - Vector3.Transform(ext.Rig.BindPosition[tip], bones[tip]).Z; sq += bz * bz; below += ext.Rig.BindPosition[root].Y - Vector3.Transform(ext.Rig.BindPosition[tip], bones[tip]).Y;
                maxOff = Math.Max(maxOff, Vector3.Distance(Vector3.Transform(ext.Rig.BindPosition[tip], bones[tip]), ext.Rig.BindPosition[tip]));
            }
        }
        s_below = n > 0 ? below / n : 0; s_wave = n > 0 ? Math.Sqrt(Math.Max(0, sq / n - sum / n * (sum / n))) : 0;
        ok = finite && !cc.Off && cc.Steps > 250 && n > 0;
        return n > 0 ? sum / n : double.NaN;
    }
}
