// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// LEAF Hair, the game side (2026-12-04): a worn hair or beard (slot Hair / Beard) becomes a manual segment of the extended rig, the same path
// as the beads and the hand-rigged cape (BeadSpec, Kind "hair"): HairBuild finds its strands and writes a copy of the mesh whose free parts
// are skinned to LEAF_hair_* bones (all parented to Bip01 Head, so a frame LEAF does not write leaves the hair on the head as Kenshi has it);
// R2 draws that copy in place of the original. Every drawn frame HairChar.Step pins each strand's root where the ORIGINAL skin puts it, runs
// HairSim at 120 Hz in a world-axes frame (model units), and writes each strand bone's skin matrix as the original skin plus LEAF's motion.
// The setting (Hair: Off / Subtle / Natural / Lively, Beards on / off) is read when a look is built: re-equip or load after switching.
using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;

namespace PZA.LEAF.Meitou.Cloth;

public static class HairConfig
{
    public const string Off = "Off", Subtle = "Subtle", Natural = "Natural", Lively = "Lively";
    public static readonly string[] Presets = [Off, Subtle, Natural, Lively];
    static volatile string s_preset = Off;
    static volatile bool s_beards = true;
    static volatile bool s_curveUpgrade = true;
    static float s_cohesion = 0.35f, s_bangs = 0.50f, s_dragMul = 1.0f;
    public static string Preset => s_preset;
    public static bool On => s_preset != Off;
    public static bool Beards => s_beards;
    public static bool CurveUpgrade => s_curveUpgrade;
    public static float Cohesion => Volatile.Read(ref s_cohesion);
    public static float Bangs => Volatile.Read(ref s_bangs);
    public static float DragMul => Volatile.Read(ref s_dragMul);

    /// <summary>Copied from the Settings page once a frame on the render thread (HostPatches).</summary>
    public static void Set(string? preset, bool beards, float cohesion = 0.35f, float bangs = 0.50f, float dragMul = 1.0f, bool curveUpgrade = true)
    {
        s_preset = preset is Subtle or Natural or Lively ? preset : Off;
        s_beards = beards;
        s_curveUpgrade = curveUpgrade;
        Volatile.Write(ref s_cohesion, float.IsFinite(cohesion) ? Math.Clamp(cohesion, 0f, 1f) : 0.35f);
        Volatile.Write(ref s_bangs, float.IsFinite(bangs) ? Math.Clamp(bangs, 0f, 1f) : 0.50f);
        Volatile.Write(ref s_dragMul, float.IsFinite(dragMul) ? Math.Clamp(dragMul, 0.5f, 2.0f) : 1.0f);
    }
}

/// <summary>What a hair segment carries (BeadSpec.Tag): the plan, the body's colliders, the Head handle.</summary>
public sealed class HairRigData
{
    public required HairPlan Plan;
    public required HairCollider[] Colliders;
    public required int Head;
    public required string Summary;
}

public static class HairRig
{
    public const string Kind = "hair";
    static readonly ConcurrentDictionary<string, Lazy<(BeadSpec? Spec, string Why)>> s_cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<string, Lazy<(Vector3[] Skin, HairCollider[] Cols, string Why)>> s_bodies = new(StringComparer.OrdinalIgnoreCase);
    public static long Made, Refused, Swaps;

    /// <summary>The hair's segment on this body (cached per hair file + body file + bone count); null with the reason (logged once).</summary>
    public static BeadSpec? Spec(string wornPath, bool beard, SkeletonRig body, string bodyMeshFile, out string why, string? readPath = null)
    {
        readPath ??= wornPath;
        string key = wornPath + "|" + readPath + "|" + bodyMeshFile + "|" + body.BoneCount + "|" + (beard ? "b" : "h");
        var r = s_cache.GetOrAdd(key, _ => new Lazy<(BeadSpec?, string)>(() =>
        {
            try { return Make(wornPath, readPath, beard, body, bodyMeshFile); }
            catch (Exception e) { return (null, e.GetType().Name + ": " + e.Message); }
        })).Value;
        why = r.Why;
        // an unreadable body was logged once for that body (BodyOf); its hair falls back quietly, not once per attachment
        if (r.Spec is null && !r.Why.StartsWith(BodyUnreadable, StringComparison.Ordinal)) Leaf.LogRule("hair refused " + Path.GetFileName(wornPath), $"LEAF hair '{Path.GetFileName(wornPath)}': none ({r.Why}); Kenshi's own mesh");
        return r.Spec;
    }

    /// <summary>The reason a hair is refused when its body cannot be read (logged once per body, not per hair).</summary>
    const string BodyUnreadable = "the body mesh cannot be read";

    static (Vector3[], HairCollider[], string) BodyOf(string bodyMeshFile, SkeletonRig body)
    {
        // Issue #2 (2026-12-19): read the body through the game's own mesh reader, not the disk. A body made in memory by another mod has a
        // virtual path with no file behind it; that mod serves it through OgreMeshReader.ReadFile, which File.ReadAllBytes never reaches.
        OgreMesh mesh;
        try { mesh = OgreMeshReader.ReadFile(bodyMeshFile); }
        catch (Exception e)
        {
            Leaf.LogRule("hair body unreadable " + bodyMeshFile, $"LEAF hair: body '{Path.GetFileName(bodyMeshFile)}' cannot be read ({e.GetType().Name}); hair and beards on it keep Kenshi's own mesh");
            return ([], [], BodyUnreadable);
        }
        var (pos, w, _, why) = ReadMesh(mesh, out _);
        if (why.Length > 0) return ([], [], "body mesh: " + why);
        int nb = body.BoneCount;
        var names = new string?[nb]; var parent = new int[nb]; var bind = new Vector3[nb];
        for (int h = 0; h < nb; h++) { names[h] = body.ByHandle[h]?.Name; parent[h] = body.Parent[h]; bind[h] = body.BindPosition[h]; }
        return HairBuild.BodyOf(pos, w, names, parent, bind);
    }

    /// <summary>Every submesh's vertices in order (no shared geometry), their weights, the triangles, the base of each submesh.</summary>
    internal static (Vector3[] Pos, HairVw[] W, int[] Tris, string Why) ReadMesh(string file) => ReadMesh(File.ReadAllBytes(file), out _);

    internal static (Vector3[] Pos, HairVw[] W, int[] Tris, string Why) ReadMesh(byte[] bytes, out List<int> baseOf) => ReadMesh(OgreMeshReader.Read(bytes), out baseOf);

    internal static (Vector3[] Pos, HairVw[] W, int[] Tris, string Why) ReadMesh(OgreMesh mesh, out List<int> baseOf)
    {
        baseOf = [];
        if (mesh.SharedVertexData is not null) return ([], [], [], "shared geometry");
        var pos = new List<Vector3>(); var w = new List<HairVw>(); var tris = new List<int>();
        foreach (var sm in mesh.SubMeshes)
        {
            int b0 = pos.Count; baseOf.Add(b0);
            var p = sm.VertexData?.ReadPositions() ?? [];
            pos.AddRange(p);
            var ww = new HairVw[p.Length];
            foreach (var a in sm.BoneAssignments) if (a.VertexIndex < p.Length) ww[a.VertexIndex].Add(a.BoneIndex, a.Weight);
            w.AddRange(ww);
            foreach (var ix in sm.Indices.Indices) tris.Add(b0 + (int)ix);
        }
        return ([.. pos], [.. w], [.. tris], "");
    }

    static (BeadSpec?, string) Make(string wornPath, string readPath, bool beard, SkeletonRig body, string bodyMeshFile)
    {
        string name = Path.GetFileName(wornPath);   // the R2 key: the mesh the look wears
        string src = Path.GetFileName(readPath);     // the mesh the strands are made from (the same, but for the headless test's switch)
        var bx = s_bodies.GetOrAdd(bodyMeshFile + "|" + body.BoneCount, _ => new Lazy<(Vector3[], HairCollider[], string)>(() => BodyOf(bodyMeshFile, body))).Value;
        if (bx.Why.Length > 0 || bx.Cols.Length == 0) { Interlocked.Increment(ref Refused); return (null, bx.Why == BodyUnreadable ? BodyUnreadable : "the body's head: " + (bx.Why.Length > 0 ? bx.Why : "no colliders")); }
        byte[] bytes = File.ReadAllBytes(readPath);
        var (pos, w, tris, why) = ReadMesh(bytes, out var baseOf);
        if (why.Length > 0) { Interlocked.Increment(ref Refused); return (null, why); }
        int nb = body.BoneCount;
        var plan = HairBuild.Build(new HairMeshIn { Pos = pos, Weights = w, Tris = tris, Beard = beard, Name = name }, new HairBodyIn { Skin = bx.Skin, Colliders = bx.Cols, FirstHair = nb });
        if (!plan.Any) { Interlocked.Increment(ref Refused); return (null, plan.Class + ": " + plan.Why); }
        int head = body.Handle("Bip01 Head") ?? -1;
        if (head < 0) { Interlocked.Increment(ref Refused); return (null, "no Bip01 Head"); }

        // the bones: all under the Head, LOCAL bind = the bind point in the Head's bind frame
        var headPos = body.BindPosition[head]; var headInv = body.BindRotationInverse[head];
        var bones = new BeadBone[plan.Bones.Length];
        for (int i = 0; i < bones.Length; i++)
        {
            var hb = plan.Bones[i];
            bones[i] = new BeadBone($"LEAF_hair_{hb.Strand:00}_{hb.Index}", "Bip01 Head", Vector3.Transform(hb.Bind - headPos, headInv), headInv);
        }
        // the copy: each submesh's assignments from the plan (a vertex with none stays without)
        int n = pos.Length;
        byte[] copy = MeshRemap.ReplaceAssignments(bytes, (sub, old) =>
        {
            var list = new List<(uint, ushort, float)>();
            if (sub >= baseOf.Count) return old;
            int b0 = baseOf[sub], cnt = (sub + 1 < baseOf.Count ? baseOf[sub + 1] : n) - b0;
            var had = new HashSet<uint>(old.Select(a => a.V));
            for (int v = 0; v < cnt; v++)
            {
                if (!had.Contains((uint)v)) continue;
                var x = plan.Weights[b0 + v];
                for (int k = 0; k < x.N && k < 4; k++)
                {
                    var (b, wt) = x.Get(k);
                    if (wt > 0 && b >= 0 && b <= ushort.MaxValue) list.Add(((uint)v, (ushort)b, wt));
                }
            }
            return list;
        });
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Convert.ToHexString(SHA256.HashData(bytes)) + "|" + nb + "|" + beard + "|" + HairBuild.Version)))[..12];
        Directory.CreateDirectory(Leaf.RigFilesDir.Length > 0 ? Leaf.RigFilesDir : Path.GetTempPath());
        string path = Path.Combine(Leaf.RigFilesDir.Length > 0 ? Leaf.RigFilesDir : Path.GetTempPath(), $"{Path.GetFileNameWithoutExtension(src)}.leafhair.{hash}.mesh");
        if (!File.Exists(path) || new FileInfo(path).Length != copy.Length) { File.WriteAllBytes(path + ".tmp", copy); File.Move(path + ".tmp", path, overwrite: true); }
        var inv = CultureInfo.InvariantCulture;
        string summary = $"{plan.Class}, {plan.Strands.Length} strand(s), {plan.Bones.Length} bones, longest {plan.MaxFree.ToString("0.0", inv)} (10 = 1 m), " +
                         $"{plan.Changed} of {n} vertices move" + (plan.Notes.Count > 0 ? " (" + string.Join("; ", plan.Notes) + ")" : "");
        Interlocked.Increment(ref Made);
        Leaf.LogRule("hair made " + name + src, $"LEAF hair '{src}'{(src == name ? "" : " (worn in place of '" + name + "')")}: {summary}; copy {Path.GetFileName(path)}");
        var data = new HairRigData { Plan = plan, Colliders = bx.Cols, Head = head, Summary = summary };
        return (new BeadSpec { WornName = name, Kind = Kind, RigMeshPath = path, RigMeshBytes = copy, Bones = bones, Tag = data }, summary);
    }

    public static void ResetForCheck() { s_cache.Clear(); s_bodies.Clear(); }

    // ---------------------------------------------------------------- the headless test's style switch (never set in a player's game)
    // LEAF_HAIR_TEST_F / LEAF_HAIR_TEST_M / LEAF_HAIR_TEST_BEARD: comma lists of hair mesh names. Only the headless runner sets them (in the
    // game's own environment); each look of that sex then wears the next listed style instead of its own (round-robin, fixed per look),
    // so the real game draws the styles the proof needs. Unset (every player's game): null, nothing changes.
    static readonly ConditionalWeakTable<object, StrongBox<int>> s_testPick = new();
    static int s_testNext;
    static string[]? TestList(string var) =>
        Environment.GetEnvironmentVariable(var) is { Length: > 0 } v ? v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : null;

    /// <summary>The test style for this look (a found mesh path), or null.</summary>
    public static string? TestStyle(object look, bool female, bool beard, Func<string, string?> find)
    {
        var list = TestList(beard ? "LEAF_HAIR_TEST_BEARD" : female ? "LEAF_HAIR_TEST_F" : "LEAF_HAIR_TEST_M");
        if (list is null || list.Length == 0) return null;
        int k = s_testPick.GetValue(look, _ => new StrongBox<int>(Interlocked.Increment(ref s_testNext) - 1)).Value;
        string name = list[(int)((uint)k % (uint)list.Length)];
        if (!name.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase)) name += ".mesh";
        var path = find(name);
        Leaf.LogRule("hair test " + k + name, $"LEAF hair TEST: look {k} wears '{name}' ({(path is null ? "NOT FOUND" : "found")}; the headless test's style switch)");
        return path;
    }

    // ---------------------------------------------------------------- per wearer
    static readonly ConditionalWeakTable<object, Dictionary<BeadSegment, HairChar?>> s_byState = new();

    /// <summary>RigPatches' bead-step dispatch for Kind "hair": the gate, then the hair's frame.</summary>
    public static void StepFn(object state, object asset, ExtRig ext, BeadSegment seg, Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world)
    {
        if (seg.Spec.Tag is not HairRigData data) return;
        // 0.6.10 (the user, 2026-12-07: "hair still looks like it's spasming"): the bead gate, not the cloth gate. The cloth gate only lets the
        // nearest few of the squad through (cloth candidates, 6); in the user's log the set changed +320 / -305 a minute and the squad's
        // hair was dropped and rebuilt at rest 463 times in one session. The bead gate has the same state rules and LOD, no candidate list.
        var gate = States.BeadGate(state);
        var table = s_byState.GetValue(state, _ => []);
        HairChar? hc;
        lock (table)
        {
            if (gate.Action == ClothAction.Reset && table.TryGetValue(seg, out var gone)) { table.Remove(seg); gone?.Retire(); }
            // 2026-12-06: a refused (null) entry is tried again (it used to stay refused until a reset), and a retired one is made again
            if (!table.TryGetValue(seg, out hc) || hc is null || hc.Retired || !ReferenceEquals(hc.Asset, asset))
            {
                bool wasNull = table.TryGetValue(seg, out var prev) && prev is null;
                if (prev is not null && !ReferenceEquals(prev, hc)) prev.Retire();
                if (hc is not null) hc.Retire();
                if (HairChar.Live >= HairChar.Max) HairChar.FreePlace();
                table[seg] = hc = HairChar.Live < HairChar.Max ? new HairChar(asset, seg, data) : null;
                if (wasNull && hc is null) return;   // still refused: tried again next frame, logged once
                var at = world.Translation;
                // 2026-12-20: once per style (LogRule), not per wearer: a session logged this line 3,700 times, a third of the whole log
                Leaf.LogRule((hc is null ? "hair refused " : "hair running ") + seg.Spec.WornName, string.Format(CultureInfo.InvariantCulture, "LEAF hair running: '{0}' at world {1:0} {2:0} {3:0} ({4})", seg.Spec.WornName, at.X, at.Y, at.Z,
                    hc is null ? "REFUSED: " + HairChar.Max + " characters already" : data.Summary));
            }
        }
        if (hc is null) return;
        // 0.6.13: a hidden frame (sped up, beyond the draw distance, LEAF off) un-steps it, so it starts again at rest when it comes back.
        // It kept its old clock and colliders, and the first frame back ran the whole hidden time (up to 0.5 s) from where it had been.
        if (gate.Action == ClothAction.Hide) { hc.Unstep(); return; }
        hc.DrawnMs = GluteChar.Now();   // drawn this frame: it keeps its place in a full table
        if (!HairConfig.On) { hc.Hold(bones, previous); return; }
        // 0.6.10b (the user: "HAIR IS STILL SPASMING ON ALL SETTINGS"; the log: 39,906 of 46,503 hair steps frozen): hair does not take the
        // LOD tier's freeze. The far tier flips with the camera, and every flip between frozen and moving stopped the strands while the body
        // kept moving (offline, 30% frozen frames while running: 10-80x the per-frame jump). Hair is cheap (~4 us a character), so it simply
        // keeps stepping; only a paused game holds it (a step with no time: the strands ride with the head, no speed gained). Hide (beyond
        // the draw distance, LEAF off, sped up) still hides it.
        bool paused = gate.Action == ClothAction.Freeze && gate.Rule == Rule.Paused;
        if (paused) Interlocked.Increment(ref HairChar.FrozenSteps);
        hc.Step(bones, previous, world, paused ? 0f : gate.DtScale, state);
        HairChar.FiveSecondLine();
    }
}

/// <summary>One character's hair: the sim, its buffers, the sim frame's origin.</summary>
public sealed class HairChar
{
    public const int Max = 96;
    public static int Live, Evicted;
    public static long FrozenSteps;   // 0.6.10: frozen frames that kept the shape (a step with no time)
    /// <summary>When it was last drawn (GluteChar.Now ms): a full table takes the place of the one drawn longest ago (2026-12-06).</summary>
    public long DrawnMs = GluteChar.Now();
    int _counted = 1;   // 1 while it holds a place in Live (Retire or the finalizer gives it back, once)
    public bool Counted => Volatile.Read(ref _counted) == 1;
    public bool Retired => Volatile.Read(ref _counted) == 0;
    static readonly object s_reg = new();
    static readonly List<WeakReference<HairChar>> s_all = new();

    static void PruneDeadLocked()
    {
        for (int i = s_all.Count - 1; i >= 0; i--)
            if (!s_all[i].TryGetTarget(out var h) || h.Retired) s_all.RemoveAt(i);
    }

    static void RemoveAllLocked(HairChar target)
    {
        for (int i = s_all.Count - 1; i >= 0; i--)
            if (!s_all[i].TryGetTarget(out var h) || ReferenceEquals(h, target) || h.Retired) s_all.RemoveAt(i);
    }

    /// <summary>Leaves its place now (a new look, a reset, or a full table took it). 2026-12-06: Live went down only in the finalizer.</summary>
    public void Retire()
    {
        if (Interlocked.Exchange(ref _counted, 0) == 1) { Interlocked.Decrement(ref Live); lock (s_reg) RemoveAllLocked(this); }
    }

    /// <summary>A full table: the hair drawn longest ago (not for GluteChar.IdleMs) gives its place; its wearer makes it again when drawn.</summary>
    public static void FreePlace()
    {
        HairChar? victim = null;
        lock (s_reg)
        {
            PruneDeadLocked();
            var live = new List<HairChar>(s_all.Count);
            for (int i = 0; i < s_all.Count; i++)
                if (s_all[i].TryGetTarget(out var h) && !h.Retired) live.Add(h);
            if (live.Count > 0)
            {
                var times = new long[live.Count];
                for (int i = 0; i < live.Count; i++) times[i] = live[i].DrawnMs;
                int v = GluteChar.PickVictim(times, GluteChar.Now(), GluteChar.IdleMs);
                if (v >= 0) victim = live[v];
            }
        }
        if (victim is not null) { victim.Retire(); Interlocked.Increment(ref Evicted); }
    }
    public static long WindSteps, Steps, Writes, Holds, Faults, NonFinite, ConeCaps, Pushes, Resets, Dropped;
    public readonly object Asset;
    readonly BeadSegment _seg;
    readonly HairRigData _d;
    readonly HairSim _sim;
    readonly Vector3[] _tgM, _tgS, _pm;
    readonly Matrix4x4[] _anchor;
    readonly HairCap[] _caps;
    Vector3 _origin; bool _haveOrigin;
    double _tLast; bool _stepped;
    HairAirflow _air;   // 0.6.21: the headwind from the character's own speed (HairAirflow)
    long _cone0, _push0, _reset0, _drop0;

    public HairChar(object asset, BeadSegment seg, HairRigData d)
    {
        Asset = asset; _seg = seg; _d = d;
        _sim = new HairSim(d.Plan, HairConfig.Preset, HairConfig.Cohesion, HairConfig.Bangs, HairConfig.DragMul,
            HairConfig.CurveUpgrade ? 0.35f : 0f, HairConfig.CurveUpgrade);
        int n = d.Plan.Bones.Length;
        _tgM = new Vector3[n]; _tgS = new Vector3[n]; _pm = new Vector3[n]; _anchor = new Matrix4x4[n];
        _caps = new HairCap[d.Colliders.Length];
        Interlocked.Increment(ref Live);
        lock (s_reg) { PruneDeadLocked(); s_all.Add(new WeakReference<HairChar>(this)); }
    }
    ~HairChar() { if (Interlocked.Exchange(ref _counted, 0) == 1) Interlocked.Decrement(ref Live); }

    bool Anchors(Matrix4x4[] bones)
    {
        var bs = _d.Plan.Bones;
        for (int i = 0; i < bs.Length; i++)
        {
            var m = new Matrix4x4();
            var ab = bs[i].AnchorBone; var aw = bs[i].AnchorW;
            for (int k = 0; k < ab.Length; k++)
            {
                if ((uint)ab[k] >= (uint)bones.Length) return false;
                m += bones[ab[k]] * aw[k];
            }
            _anchor[i] = m;
            _tgM[i] = Vector3.Transform(bs[i].Bind, m);
        }
        return true;
    }

    /// <summary>A frame LEAF does not move: every strand bone exactly at its anchor (the original look).</summary>
    public void Hold(Matrix4x4[] bones, Matrix4x4[] previous)
    {
        int n = _d.Plan.Bones.Length, b0 = _seg.Base;
        if (bones.Length < b0 + n || !Anchors(bones)) return;
        bool snap = previous.Length == bones.Length && previous[_d.Head].Equals(bones[_d.Head]);
        for (int i = 0; i < n; i++) { bones[b0 + i] = _anchor[i]; if (snap) previous[b0 + i] = _anchor[i]; }
        _stepped = false;
        Interlocked.Increment(ref Holds);
    }

    /// <summary>Its next step starts again at rest (a hidden frame).</summary>
    public void Unstep() => _stepped = false;

    public void Step(Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world, float dtScale, object? state = null)
    {
        if (HairConfig.On && (_sim.Preset != HairConfig.Preset || _sim.Cohesion != HairConfig.Cohesion || _sim.Bangs != HairConfig.Bangs || _sim.DragMul != HairConfig.DragMul || _sim.AutoSleep != HairConfig.CurveUpgrade))
            _sim.ApplyFeel(HairConfig.Preset, HairConfig.Cohesion, HairConfig.Bangs, HairConfig.DragMul,
                HairConfig.CurveUpgrade ? 0.35f : 0f, HairConfig.CurveUpgrade);   // 0.6.13 / 0.6.15: live preset & tuning
        int n = _d.Plan.Bones.Length, b0 = _seg.Base;
        if (bones.Length < b0 + n || (uint)_d.Head >= (uint)bones.Length) { Interlocked.Increment(ref Faults); return; }
        if (!Anchors(bones)) { Interlocked.Increment(ref Faults); return; }
        bool snap = previous.Length == bones.Length && previous[_d.Head].Equals(bones[_d.Head]);
        if (!Matrix4x4.Decompose(world, out var ws, out var qW, out var tW) || !(ws.Y > 1e-6f)) return;
        var qInv = Quaternion.Inverse(qW);
        float sc = ws.Y;

        // the sim frame: world axes, model units, origin rebased away
        var at = tW / sc;
        if (!_haveOrigin || Vector3.Distance(at, _origin) > Leaf.RebaseDistance / MathF.Max(sc, 1e-3f))
        {
            _origin = new Vector3(MathF.Round(at.X), MathF.Round(at.Y), MathF.Round(at.Z)); _haveOrigin = true; _stepped = false;
        }
        var off = at - _origin;
        for (int i = 0; i < n; i++) _tgS[i] = Vector3.Transform(_tgM[i], qW) + off;
        var cols = _d.Colliders;
        for (int c = 0; c < cols.Length; c++)
        {
            var ma = bones[Math.Clamp(cols[c].BoneA, 0, bones.Length - 1)]; var mb = bones[Math.Clamp(cols[c].BoneB, 0, bones.Length - 1)];
            float rs = Vector3.TransformNormal(Vector3.UnitY, ma).Length();
            _caps[c] = new HairCap { A = Vector3.Transform(Vector3.Transform(cols[c].A, ma), qW) + off, B = Vector3.Transform(Vector3.Transform(cols[c].B, mb), qW) + off,
                R = cols[c].R * (float.IsFinite(rs) && rs > 0.2f && rs < 5f ? rs : 1f) };
        }
        var up = Vector3.Transform(Vector3.TransformNormal(Vector3.UnitY, bones[_d.Head]), qW);

        // game time (paused = 0), scaled by the gate (the speed cap)
        double t = ClothClock.GameSeconds; float dt; double gd = 0;
        if (!_stepped) { _sim.Reset(_tgS); dt = 0; _tLast = t; _stepped = true; _air.Restart(); }
        else { double d = t - _tLast; _tLast = t; gd = d; dt = d > 0 ? (float)d * dtScale : 0; }
        // the world's wind as the capes feel it (gusts, storms, the indoor fade), world units / s^2 -> model units / s^2
        var wind = Vector3.Zero;
        if (state is not null && !ClothClock.OnTitle)
        {
            try { wind = Wind.CapePushFor(state, tW, sc) / sc; } catch { Interlocked.Increment(ref Faults); }
            if (!float.IsFinite(wind.X + wind.Y + wind.Z)) wind = Vector3.Zero;
            if (wind.LengthSquared() > 0) Interlocked.Increment(ref WindSteps);
        }
        wind += _air.Update(at, gd);
        HairAirflow.Lean(_tgS, _d.Plan.Strands, _air.Velocity, _d.Plan.Class == HairClass.Beard ? HairAirflow.LeanBeard : HairAirflow.LeanMax);
        _sim.Step(_tgS, _caps, dt > 0 ? dt : 0, up, wind);
        Interlocked.Increment(ref Steps);

        // back to model space, then each bone's turn toward its next particle
        var xs = _sim.Positions;
        for (int i = 0; i < n; i++) _pm[i] = Vector3.Transform(xs[i] - off, qInv);
        foreach (var st in _d.Plan.Strands)
        {
            var turn = Quaternion.Identity;
            for (int k = 0; k < st.Count; k++)
            {
                int i = st.First + k;
                if (k + 1 < st.Count) turn = HairSim.FromTo(_tgM[i + 1] - _tgM[i], _pm[i + 1] - _pm[i]);
                var m = HairSim.Skin(_anchor[i], _tgM[i], turn, _pm[i]);
                if (!float.IsFinite(m.M11 + m.M22 + m.M33 + m.M41 + m.M42 + m.M43)) { Interlocked.Increment(ref NonFinite); _stepped = false; return; }
                bones[b0 + i] = m;
                if (snap) previous[b0 + i] = m;
            }
        }
        Interlocked.Increment(ref Writes);
        Interlocked.Add(ref ConeCaps, _sim.ConeCaps - _cone0); _cone0 = _sim.ConeCaps;
        Interlocked.Add(ref Pushes, _sim.Pushes - _push0); _push0 = _sim.Pushes;
        Interlocked.Add(ref Resets, _sim.Resets - _reset0); _reset0 = _sim.Resets;
        Interlocked.Add(ref Dropped, _sim.Dropped - _drop0); _drop0 = _sim.Dropped;
    }

    static long s_lastLine;
    /// <summary>The 5 s hair line (every rule's count; a rule that never logs is a failed test).</summary>
    public static void FiveSecondLine()
    {
        long now = Environment.TickCount64;
        long last = Interlocked.Read(ref s_lastLine);
        if (now - last < 5000 || Interlocked.CompareExchange(ref s_lastLine, now, last) != last) return;
        Leaf.Log($"LEAF hair 5s: live={Live} steps={Steps} writes={Writes} holds={Holds} wind steps={WindSteps} airflow steps={HairAirflow.Steps} leans={HairAirflow.Leans} airflow max={HairAirflow.Max:0} cone caps={ConeCaps} collider pushes={Pushes} resets={Resets} " +
                 $"dropped substeps={Dropped} faults={Faults} non-finite={NonFinite} made={HairRig.Made} refused={HairRig.Refused} frozen-kept={FrozenSteps} preset={HairConfig.Preset} beards={HairConfig.Beards}");
        HairAirflow.Max = 0;   // the highest headwind push since the last line
    }
}


/// <summary>0.6.21 (the user, a rider in a VehicleFramework car: "the game thinks the character is sitting on a static chair so their hair
/// doesn't seem to move"): the air a moving character goes through pushes its hair back. LEAF gave the hair only the world's wind, so at a
/// steady speed the head carried the hair along with nothing to push it, and a driver's hair hung as on a chair. The push is the headwind's
/// drag, Drag x v^2 against the way it goes (model units / s^2), held under the solver's WindCap with the world wind: walking (15 units/s)
/// about 1% of the cap, running (70) about 12%, a vehicle at 20 m/s and up the full cap. The velocity is the drawn position's change over
/// game time, smoothed over Smooth s; a jump past Jump units in one step (a load, a fast travel) or a frame with no time leaves it as it
/// was.</summary>
public struct HairAirflow
{
    public const float Drag = 0.0037f, Smooth = 0.15f, Jump = 60f, MinSpeed = 5f;
    /// <summary>The lean: each strand's rest shape turns about its root toward the airflow, by up to LeanMax degrees (a beard LeanBeard) at
    /// LeanFull units/s and up, as v^2 below. A push alone bent only the last segment of a strand (the solver keeps the style: a full 1.5 g
    /// trailed the tips 1.2 cm), so steady airflow leans the shape the hair swings to.</summary>
    public const float LeanMax = 35f, LeanBeard = 12f, LeanFull = 200f;
    public static long Leans;
    public static long Steps;
    public static float Max;
    Vector3 _prev, _vel;
    bool _have;

    public void Restart() { _have = false; _vel = Vector3.Zero; }
    public readonly Vector3 Velocity => _vel;

    /// <summary>One frame: <paramref name="at"/> the character's position (model units, any fixed origin), <paramref name="gd"/> the game
    /// seconds since the last frame. Returns the headwind's push (model units / s^2).</summary>
    public Vector3 Update(Vector3 at, double gd)
    {
        if (!(gd > 0) || !double.IsFinite(gd) || !float.IsFinite(at.X + at.Y + at.Z)) return Push();
        var step = at - _prev; _prev = at;
        if (!_have) { _have = true; _vel = Vector3.Zero; return Vector3.Zero; }
        if (!(step.Length() <= Jump)) return Push();
        var v = step / (float)gd;
        float a = 1f - MathF.Exp(-(float)gd / Smooth);
        _vel += (v - _vel) * a;
        return Push();
    }

    /// <summary>Turns every strand's targets (k >= 1) about its root toward the airflow (against <paramref name="vel"/>) by up to
    /// <paramref name="maxDeg"/>, never past the flow's own direction. Roots stay where they are.</summary>
    public static void Lean(Vector3[] tg, HairStrand[] strands, Vector3 vel, float maxDeg)
    {
        float sp = vel.Length();
        if (!(sp > MinSpeed) || !float.IsFinite(sp)) return;
        float k = MathF.Min(1f, sp * sp / (LeanFull * LeanFull));
        float want = maxDeg * k * MathF.PI / 180f;
        if (!(want > 1e-3f)) return;
        var flow = -vel / sp;
        bool any = false;
        foreach (var st in strands)
        {
            if (st.Count < 2 || st.First < 0 || st.First + st.Count > tg.Length) continue;
            var root = tg[st.First];
            var along = tg[st.First + st.Count - 1] - root;
            float len = along.Length();
            if (!(len > 1e-4f)) continue;
            var dir = along / len;
            var axis = Vector3.Cross(dir, flow);
            float s = axis.Length();
            if (!(s > 1e-4f)) continue;   // already along the flow, or straight into it
            float between = MathF.Atan2(s, Vector3.Dot(dir, flow));
            var q = Quaternion.CreateFromAxisAngle(axis / s, MathF.Min(want, between));
            for (int k2 = 1; k2 < st.Count; k2++) tg[st.First + k2] = root + Vector3.Transform(tg[st.First + k2] - root, q);
            any = true;
        }
        if (any) Interlocked.Increment(ref Leans);
    }

    readonly Vector3 Push()
    {
        float sp = _vel.Length();
        if (!(sp > MinSpeed) || !float.IsFinite(sp)) return Vector3.Zero;
        float push = MathF.Min(Drag * sp * sp, HairSim.WindCap);
        Interlocked.Increment(ref Steps);
        if (push > Max) Max = push;
        return -_vel / sp * push;
    }
}
