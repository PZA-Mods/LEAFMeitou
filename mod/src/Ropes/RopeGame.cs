// LEAF for Meitou: ropes in the game (2026-12-04). Author: PZA. GPLv3 or later. Display only: nothing here changes the simulation.
// Three hooks of its own (none inside LEAF's other patches):
//   1. GameHost.FillDrawList / FillWorldDrawList prefix (render thread, once a frame, before the pose workers): the snapshot's facts -> RopeRules
//      -> the ropes wanted and the characters whose bones to sample.
//   2. CharacterRenderer.Repose postfix (pose workers, in parallel): for a wanted character, the world positions of its anchor bones.
//   3. CharacterRenderer.Update postfix (render thread, after every pose of this frame, before the objects are drawn): step each rope with this
//      frame's bones and draw it through Meitou's moving meshes (ModContext.Meshes, API 4, Meitou 0.25.0+), found by reflection because LEAF
//      builds against 0.20.1. An older Meitou: the ropes are off, one log line says why.
//   Lockpicking.StepShackles postfix (simulation thread): a failed or successful roll kicks that wearer's wrist chain (Shackle escape progress).
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Game.Host;
using PZA.LEAF.Meitou.Cloth;
using PZA.LEAF.Meitou.Game;

namespace PZA.LEAF.Meitou.Ropes;

public static class RopeGame
{
    public static volatile bool On = true;
    public static readonly RopeRuleParams Rules = new();
    public static Vector3 RopeTint = new(0.46f, 0.36f, 0.24f), ChainTint = new(0.30f, 0.30f, 0.32f);

    // ---- counters (the 60 s line, leaf-dump)
    public static long Frames, Drawn, Pieces, Sampled, MissingBone, Kicks, DrawErrors, Built, Dropped;
    public static string Why = "not started";

    // ---- the frame's plan (render thread)
    static readonly List<RopeSpec> s_emptyPlan = [];
    static readonly HashSet<long> s_emptyWanted = [];
    static readonly Dictionary<long, bool> s_kickMap = new();
    static readonly List<string> s_dropKeys = [];
    static object? s_lastSnap;
    static int s_lastMaxRopes;
    static bool s_lastNoCandidates;   // true only when the last full scan found zero candidates before s_eye / s_noAuto filtering
    static List<RopeSpec> s_plan = s_emptyPlan;
    static volatile HashSet<long> s_wanted = s_emptyWanted;
    static readonly Dictionary<long, RopeFacts> s_facts = new();
    static readonly Dictionary<string, Live> s_live = new(StringComparer.Ordinal);
    static double s_lastTime = double.NaN;
    static long s_lastLine;
    static bool s_diag;
    static Vector3 s_eye;

    sealed class Live
    {
        public required RopeSpec Spec;
        public required Rope Rope;
        public required string DrawKey;
        public int Count;       // drawn pieces (kept steady: a new count makes Meitou's instances again)
        public bool Seen;
    }

    // ---- the bones (pose workers write, render thread reads)
    sealed class Bones
    {
        public Vector3 L, R, Neck, Pelvis, Chest; public bool HasL, HasR, HasNeck, HasPelvis, HasChest;
        public Vector3 LThigh, LCalf, RThigh, RCalf, Front; public bool HasLegs;
        public Dictionary<string, Vector3>? Named;
        public long Frame;
    }
    static readonly ConcurrentDictionary<long, Bones> s_bones = new();
    static long s_frame;
    static readonly ConditionalWeakTable<object, StrongBox<long>> s_stateIds = new();
    static readonly ConditionalWeakTable<object, Handles> s_rigHandles = new();
    sealed class Handles { public int L = -1, R = -1, Neck = -1, Pelvis = -1, Chest = -1, LThigh = -1, LCalf = -1, RThigh = -1, RCalf = -1; public Dictionary<string, int> ByName = new(StringComparer.OrdinalIgnoreCase); }

    // ---- the API's ropes
    static readonly ConcurrentDictionary<string, RopeSpec> s_api = new(StringComparer.Ordinal);
    static readonly ConcurrentQueue<(long Id, bool Success)> s_kicks = new();
    static readonly ConcurrentDictionary<long, ConcurrentDictionary<string, byte>> s_noAuto = new();
    static global::Meitou.Data.GameDatabase? s_db;
    static readonly Dictionary<string, bool> s_restrains = new(StringComparer.Ordinal);
    static readonly Dictionary<string, global::Meitou.Data.GameRecord?> s_functions = new(StringComparer.Ordinal);
    static readonly List<RopeCage> s_cages = new();

    // ================================================================ start
    public static List<string> Start(object context, Harmony h)
    {
        var lines = new List<string>();
        s_db = (context as global::Meitou.Modding.ModContext)?.Data;   // the game's data: which cages restrain (the stake rule)
        try
        {
            var (rope, chain) = RopeMesh.Ensure(Path.Combine(Leaf.RigFilesDir, "ropes"));
            s_ropeMesh = rope; s_chainMesh = chain;
            lines.Add($"ropes: meshes {Path.GetFileName(rope)}, {Path.GetFileName(chain)}");
        }
        catch (Exception e) { Why = "meshes not written: " + e.Message; lines.Add("ropes OFF: " + Why); return lines; }

        if (!BindDraw(context, out string why)) { Why = why; On = false; lines.Add("ropes OFF: " + why); return lines; }

        void Patch(MethodBase? target, string? prefix, string? postfix, string name)
        {
            if (target is null) { lines.Add("ropes: MISSING " + name); return; }
            h.Patch(target, prefix is null ? null : new HarmonyMethod(AccessTools.Method(typeof(RopeGame), prefix)),
                postfix is null ? null : new HarmonyMethod(AccessTools.Method(typeof(RopeGame), postfix)));
            lines.Add("ropes: patched " + name);
        }
        Patch(GameAccess.FindFill("FillDrawList"), nameof(FillPrefix), null, "GameHost.FillDrawList prefix");
        Patch(GameAccess.FindFill("FillWorldDrawList"), nameof(FillPrefix), null, "GameHost.FillWorldDrawList prefix");
        var cr = GameAccess.CharacterRenderer;
        var live = AccessTools.Inner(cr, "Live");
        Patch(live is null ? null : AccessTools.Method(cr, "Repose", [live.MakeByRefType(), GameAccess.CharState]), null, nameof(ReposePostfix), "CharacterRenderer.Repose postfix");
        Patch(AccessTools.Method(cr, "Update", [typeof(Vector3)]), null, nameof(UpdatePostfix), "CharacterRenderer.Update postfix");
        var pick = AccessTools.TypeByName("Meitou.Simulation.Locks.Lockpicking");
        Patch(pick is null ? null : AccessTools.Method(pick, "StepShackles"), null, nameof(PickPostfix), "Lockpicking.StepShackles postfix (shackle escape)");
        if (lines.FirstOrDefault(l => l.Contains("MISSING", StringComparison.Ordinal) && !l.Contains("Lockpicking", StringComparison.Ordinal)) is { } miss)
        {
            On = false; Why = miss;
            lines.Add("ropes OFF: a hook is missing (the patched ones do nothing while off)");
            return lines;
        }
        Why = "on";
        return lines;
    }

    // ================================================================ draw binding (ModContext.Meshes public API)
    static string s_ropeMesh = "", s_chainMesh = "";
    static Action<string, string, Matrix4x4[], int, Vector3>? s_draw;

    /// <summary>
    /// Binds directly to <see cref="global::Meitou.Modding.ModContext.Meshes"/> and registers a frame callback via
    /// <see cref="global::Meitou.Modding.ModContext.AddFrame"/> so Meitou attaches its moving-mesh host.
    /// </summary>
    static bool BindDraw(object context, out string why)
    {
        why = "";
        if (context is not global::Meitou.Modding.ModContext ctx) { why = "context is not ModContext"; return false; }
        var meshes = ctx.Meshes;
        s_draw = (key, file, ts, count, tint) =>
        {
            var list = new List<global::Meitou.Modding.ModMesh>(count);
            for (int i = 0; i < count; i++) list.Add(new global::Meitou.Modding.ModMesh(file, ts[i]));
            meshes.Draw(key, list, tint);
        };
        ctx.AddFrame(_ => OnModFrame());
        return true;
    }

    static void OnModFrame() => Interlocked.Increment(ref Frames);

    // ================================================================ 1: the plan
    static readonly List<RopeFacts> s_factList = new();

    /// <summary>True when the snapshot has any rope candidate BEFORE s_eye / s_noAuto filtering: an occupied cage, or a non-animal
    /// shackled or carried character. Index loops over IReadOnlyList (no boxed enumerators, zero allocation).</summary>
    internal static bool HasAnyCandidate(global::Meitou.Simulation.WorldSnapshot snap)
    {
        var cages = snap.Cages;
        for (int i = 0; i < cages.Count; i++)
            if (!cages[i].Occupant.IsNone) return true;
        var chars = snap.Characters;
        for (int i = 0; i < chars.Count; i++)
        {
            var c = chars[i];
            if (!c.Animal && (c.Shackled || !c.CarriedBy.IsNone)) return true;
        }
        return false;
    }

    static void FillPrefix(object __instance)
    {
        if (!On || !Leaf.On) return;
        try
        {
            if (GameAccess.HostOf(__instance) is not { } hostObj) return;   // the host, or (Meitou 0.26.3 nightly .2) the character feed that holds it
            __instance = hostObj;
            if (!SessionView.TryRead(GameAccess.HostSession(__instance), out var session)) return;   // a WorldSession or a replica (multiplayer pass)
            s_hostRef = __instance;
            // the page's switch and cap (read here, on the render thread, once a frame)
            if (LeafMod.Settings is { } st)
            {
                Rules.MaxRopes = SettingsCap(st.MaxRopes);
                if (!st.Ropes) { s_plan = s_emptyPlan; s_wanted = s_emptyWanted; s_lastSnap = null; s_lastNoCandidates = false; return; }
            }
            var snap = session.CurrentSnapshot;
            if (GameAccess.HostCamera?.Invoke(__instance) is { } cam && GameAccess.CameraEye is { } eyeOf) s_eye = eyeOf(cam);
            // Reuse the world-empty plan on an unchanged snapshot only when the world scan itself found zero candidates (s_lastNoCandidates).
            // A plan that is empty only because s_eye or s_noAuto filtered candidates (s_lastNoCandidates == false) falls through to re-plan,
            // so a paused camera pan, Auto(..., true) or an s_noAuto toggle never reuses a stale empty plan.
            if (ReferenceEquals(snap, s_lastSnap) && s_lastNoCandidates && s_api.IsEmpty && s_lastMaxRopes == Rules.MaxRopes)
            {
                Interlocked.Increment(ref s_frame);
                return;
            }
            if (s_api.IsEmpty && !HasAnyCandidate(snap))
            {
                s_plan = s_emptyPlan;
                s_wanted = s_emptyWanted;
                s_lastSnap = snap;
                s_lastMaxRopes = Rules.MaxRopes;
                s_lastNoCandidates = true;   // set only in this genuine zero-candidate branch
                Interlocked.Increment(ref s_frame);
                return;
            }
            s_lastNoCandidates = false;      // candidates (or API ropes) exist: rebuild the full plan below
            s_factList.Clear(); s_facts.Clear();
            var chars = snap.Characters;
            for (int i = 0; i < chars.Count; i++)
            {
                var c = chars[i];
                var f = new RopeFacts
                {
                    Id = GameAccess.IdNumber(c.Id.Slot, unchecked((uint)c.Id.Generation)), Squad = c.SquadId, Faction = c.Faction,
                    Shackled = c.Shackled, Locked = c.ShacklesLocked, Down = c.Down, Dead = c.Body is { Dead: true }, Ragdoll = c.Ragdoll is not null,
                    Animal = c.Animal, Position = c.Position, IsPlayer = c.IsPlayer,
                    CarriedBy = c.CarriedBy.IsNone ? -1 : GameAccess.IdNumber(c.CarriedBy.Slot, unchecked((uint)c.CarriedBy.Generation)),
                };
                s_factList.Add(f); s_facts[f.Id] = f;
            }
            s_cages.Clear();
            var cages = snap.Cages;
            for (int i = 0; i < cages.Count; i++)
            {
                var cg = cages[i];
                if (!cg.Occupant.IsNone)
                    s_cages.Add(new RopeCage(GameAccess.IdNumber(cg.Occupant.Slot, unchecked((uint)cg.Occupant.Generation)), cg.Position, cg.Yaw, Restrains(cg.Record)));
            }
            HashSet<long>? noAuto = s_noAuto.IsEmpty ? null : s_noAuto.Where(kv => !kv.Value.IsEmpty).Select(kv => kv.Key).ToHashSet();
            s_plan = RopeRules.Decide(s_factList, s_api.Values, s_eye, Rules, out var anchors, s_cages, noAuto);
            s_wanted = anchors.Count == 0 ? s_emptyWanted : new HashSet<long>(anchors);
            s_lastSnap = snap;
            s_lastMaxRopes = Rules.MaxRopes;
            Interlocked.Increment(ref s_frame);
        }
        catch (Exception e) { Leaf.Exception("ropes plan", e); }
    }

    /// <summary>A cage record restrains its occupant: its functionality is function 8 (a cage) with "restrains movement" (pole, stake, Pyre).</summary>
    static bool Restrains(string record)
    {
        if (s_restrains.TryGetValue(record, out bool known)) return known;
        bool r = false;
        var b = s_db?.Find(record);
        if (b is not null && global::Meitou.Data.World.TownBuildings.FunctionOf(s_db!, b, s_functions) is { } f)
            r = f.GetInt("function") == 8 && f.GetBool("restrains movement");
        s_restrains[record] = r;
        if (r) Leaf.Log($"LEAF ropes: cage '{b?.Name}' ({record}) restrains movement: its occupant is tied to the stake");
        return r;
    }

    // ================================================================ 2: the bones
    static void ReposePostfix(object __instance, object state)
    {
        if (!On) return;
        try
        {
            var wanted = s_wanted;
            if (wanted.Count == 0) return;
            long id = IdOf(__instance, state);
            if (id == long.MinValue || !wanted.Contains(id)) return;
            var asset = GameAccess.StateAsset(state);
            if (asset is null) return;
            var rig = GameAccess.AssetRig(asset);
            var skin = GameAccess.StateBones(state);
            var world = GameAccess.StateWorld(state);
            var hd = s_rigHandles.GetValue(rig, r => MakeHandles((SkeletonRig)r));
            var b = s_bones.GetOrAdd(id, _ => new Bones());
            lock (b)
            {
                b.HasL = At(rig, skin, world, hd.L, out b.L);
                b.HasR = At(rig, skin, world, hd.R, out b.R);
                b.HasNeck = At(rig, skin, world, hd.Neck, out b.Neck);
                b.HasPelvis = At(rig, skin, world, hd.Pelvis, out b.Pelvis);
                b.HasChest = At(rig, skin, world, hd.Chest, out b.Chest);
                b.HasLegs = At(rig, skin, world, hd.LThigh, out b.LThigh) & At(rig, skin, world, hd.LCalf, out b.LCalf)
                          & At(rig, skin, world, hd.RThigh, out b.RThigh) & At(rig, skin, world, hd.RCalf, out b.RCalf);
                // the wearer's front: model +Z (LEAF's bead convention), level
                var fz = Vector3.TransformNormal(Vector3.UnitZ, world); fz.Y = 0;
                b.Front = fz.LengthSquared() > 1e-8f ? Vector3.Normalize(fz) : Vector3.UnitZ;
                var plan = s_plan;
                foreach (var s in plan)
                    foreach (var e in new[] { s.A, s.B })
                        if (e.Character == id && e.Bone == RopeBone.Named && e.BoneName is { } n && hd.ByName.TryGetValue(n, out int h)
                            && At(rig, skin, world, h, out var p))
                            (b.Named ??= new(StringComparer.OrdinalIgnoreCase))[n] = p;
                b.Frame = Interlocked.Read(ref s_frame);
            }
            Interlocked.Increment(ref Sampled);
        }
        catch (Exception e) { Leaf.Exception("ropes bones", e); }
    }

    /// <summary>The page's "Most ropes drawn" as a cap: 4..48, junk -> the default 24.</summary>
    public static int SettingsCap(float v) => float.IsFinite(v) ? Math.Clamp((int)MathF.Round(v), 4, 48) : 24;

    static Handles MakeHandles(SkeletonRig rig)
    {
        var hd = new Handles();
        int n = Math.Min(rig.BoneCount, rig.ByHandle.Length);
        for (int h = 0; h < n; h++)
        {
            string? name = rig.ByHandle[h]?.Name;
            if (name is null) continue;
            hd.ByName.TryAdd(name, h);
        }
        int F(params string[] names) { foreach (var nm in names) if (hd.ByName.TryGetValue(nm, out int h)) return h; return -1; }
        hd.L = F("Bip01 L Hand", "Bip01 L Forearm"); hd.R = F("Bip01 R Hand", "Bip01 R Forearm");
        hd.Neck = F("Bip01 Neck", "Bip01 Head"); hd.Pelvis = F("Bip01 Pelvis"); hd.Chest = F("Bip01 Spine2", "Bip01 Spine1");
        hd.LThigh = F("Bip01 L Thigh"); hd.LCalf = F("Bip01 L Calf"); hd.RThigh = F("Bip01 R Thigh"); hd.RCalf = F("Bip01 R Calf");
        return hd;
    }

    /// <summary>A bone's world position: its bind place through its skin matrix (mesh to model), then the character's world.</summary>
    static bool At(SkeletonRig rig, Matrix4x4[] skin, in Matrix4x4 world, int h, out Vector3 p)
    {
        p = default;
        if (h < 0 || h >= skin.Length || h >= rig.BindPosition.Length) return false;
        p = Vector3.Transform(Vector3.Transform(rig.BindPosition[h], skin[h]), world);
        return float.IsFinite(p.X + p.Y + p.Z);
    }

    static long IdOf(object renderer, object state)
    {
        if (s_stateIds.TryGetValue(state, out var box)) return box.Value;
        long key = long.MinValue;
        foreach (System.Collections.DictionaryEntry e in GameAccess.RendererStates(renderer))
            if (ReferenceEquals(e.Value, state)) { key = (long)e.Key; break; }
        if (key == long.MinValue) return long.MinValue;
        var (sl, g) = GameAccess.KeyToId(key);
        long id = GameAccess.IdNumber(sl, g);
        s_stateIds.AddOrUpdate(state, new StrongBox<long>(id));
        return id;
    }

    // ================================================================ 3: step and draw
    static readonly List<Matrix4x4> s_pieces = new();
    static Matrix4x4[] s_buf = new Matrix4x4[RopeMesh.MaxPieces];

    static void UpdatePostfix()
    {
        if (!On || !Leaf.On || s_draw is null) return;
        try
        {
            double now = ClothClock.GameSeconds;
            float dt = double.IsNaN(s_lastTime) ? 0f : (float)Math.Clamp(now - s_lastTime, 0.0, 0.25);
            if (SpeedCut.Off) dt = 0f;   // physics while sped up: the ropes follow their ends with no time passing (one sweep, no velocity: no snap at 1x)
            s_lastTime = now;
            long frame = Interlocked.Read(ref s_frame);
            if (s_plan.Count == 0 && s_live.Count == 0 && s_bones.IsEmpty && s_kicks.IsEmpty) return;

            if (s_kickMap.Count > 0) s_kickMap.Clear();
            while (s_kicks.TryDequeue(out var k)) s_kickMap[k.Id] = s_kickMap.GetValueOrDefault(k.Id) || k.Success;
            var kicks = s_kickMap;

            foreach (var l in s_live.Values) l.Seen = false;
            foreach (var spec in s_plan)
            {
                if (!Anchor(spec.A, frame, out var a, out float ga) || !Anchor(spec.B, frame, out var b, out float gb)) { MissingBone++; continue; }
                if (!s_live.TryGetValue(spec.Key, out var live) || live.Spec != spec)
                {
                    live = new Live { Spec = spec, Rope = new Rope(RopeRules.ParamsFor(spec)), DrawKey = "rope/" + spec.Key };
                    s_live[spec.Key] = live; Built++;
                }
                live.Seen = true;
                if (spec.Rule == 'W' && kicks.TryGetValue(spec.A.Character, out bool ok))
                {
                    // a pick roll: the chain jumps up and toward the face; a success jumps harder
                    live.Rope.Kick(new Vector3(0, ok ? 90f : 45f, 0) + 15f * Jitter(frame, spec.A.Character));
                    Kicks++;
                }
                s_capBuf.Clear();
                AddBody(spec.A, frame); if (spec.B.Character != spec.A.Character) AddBody(spec.B, frame);
                var show = live.Rope.Step(a, b, ga, gb, dt, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(s_capBuf));
                if (show == RopeShow.Hidden) continue;
                s_pieces.Clear();
                int n = spec.Kind == RopeKind.Chain
                    ? RopeMesh.ChainPieces(live.Rope.Points, spec.Thickness, s_pieces)
                    : RopeMesh.RopePieces(live.Rope.Points, spec.Thickness, s_pieces);
                if (n == 0) continue;
                // a steady count (Meitou makes its instances again for a new list): grow at once, shrink only by a quarter
                if (live.Count == 0 || n > live.Count || n < live.Count * 3 / 4) live.Count = n;
                for (int i = 0; i < live.Count; i++) s_buf[i] = i < n ? s_pieces[i] : s_pieces[n - 1];
                if (!s_diag)
                {
                    s_diag = true;
                    var t0 = s_buf[0].Translation;
                    Leaf.Log($"LEAF ropes first draw: {spec.Key} A {a} B {b} ground {ga:F1}/{gb:F1}, {live.Count} pieces, first at {t0}, scale {new Vector3(s_buf[0].M11, s_buf[0].M12, s_buf[0].M13).Length():F3} x {new Vector3(s_buf[0].M31, s_buf[0].M32, s_buf[0].M33).Length():F3}; mod frames seen {Frames}; mesh {(spec.Kind == RopeKind.Chain ? s_chainMesh : s_ropeMesh)} exists {File.Exists(spec.Kind == RopeKind.Chain ? s_chainMesh : s_ropeMesh)}");
                }
                try
                {
                    s_draw(live.DrawKey, spec.Kind == RopeKind.Chain ? s_chainMesh : s_ropeMesh, s_buf, live.Count,
                        spec.Kind == RopeKind.Chain ? ChainTint : RopeTint);
                    Interlocked.Increment(ref Drawn); Interlocked.Add(ref Pieces, live.Count);
                }
                catch (Exception e) { Interlocked.Increment(ref DrawErrors); if (DrawErrors < 5) Leaf.Exception("ropes draw", e); }
            }
            s_dropKeys.Clear();
            foreach (var kv in s_live)
                if (!kv.Value.Seen) s_dropKeys.Add(kv.Key);
            for (int i = 0; i < s_dropKeys.Count; i++) { s_live.Remove(s_dropKeys[i]); Dropped++; }
            // every 10 s of real time while ropes are about: one line (what the rules fired, what was drawn, the solver's falsifiers)
            long ms = Environment.TickCount64;
            if (ms - s_lastLine > 10_000 && (s_live.Count > 0 || Built > 0))
            {
                s_lastLine = ms; Leaf.Log("LEAF " + Line());
                if (s_live.Values.FirstOrDefault() is { } l0 && l0.Rope.Count > 2)
                {
                    var pts = l0.Rope.Points;
                    Leaf.Log($"LEAF ropes geometry {l0.Spec.Key}: ends {pts[0]} {pts[^1]}, middle {pts[pts.Length / 2]} (show {l0.Rope.Show}), eye {s_eye}, moving sets {MovingSets()}");
                }
            }
            if (!s_bones.IsEmpty)
                foreach (var kv in s_bones)
                    if (!s_wanted.Contains(kv.Key)) s_bones.TryRemove(kv.Key, out _);
        }
        catch (Exception e) { Leaf.Exception("ropes step", e); }
    }

    // body capsules (world units: torso 2.6 = 26 cm, just inside where the hands hang, thighs 1.0)
    public static float TorsoRadius = 2.6f, ThighRadius = 1.0f, TorsoDown = 4f;   // clothed: a skirt or coat drapes past the bare hips (headless 2026-12-04: at 1.5 the chain hid under a waist wrap, at 2.2 it showed through it)
    static readonly List<RopeCapsule> s_capBuf = new();
    static void AddBody(RopeEnd e, long frame)
    {
        if (e.IsPoint || !s_bones.TryGetValue(e.Character, out var b)) return;
        lock (b)
        {
            if (frame - b.Frame > 1) return;
            // the torso reaches down past the pelvis to mid-thigh: a skirt or coat hangs there, and a sagging chain lies on it, not under it
            // (headless 2026-12-04: a capsule ending at the pelvis let a wrist chain drop between the thighs, behind the hem)
            if (b.HasPelvis && b.HasNeck)
            {
                var up = b.Neck - b.Pelvis;
                var down = up.LengthSquared() > 1e-6f ? -Vector3.Normalize(up) : -Vector3.UnitY;
                s_capBuf.Add(new RopeCapsule(b.Pelvis + TorsoDown * down, b.Neck, TorsoRadius, b.Front));
            }
            if (b.HasLegs)
            {
                s_capBuf.Add(new RopeCapsule(b.LThigh, b.LCalf, ThighRadius, b.Front));
                s_capBuf.Add(new RopeCapsule(b.RThigh, b.RCalf, ThighRadius, b.Front));
            }
        }
    }

    static object? s_hostRef;
    /// <summary>Diagnostic: how many moving-mesh sets Meitou's object renderer holds (host.Gpu.Objects.Moving.Count), -1 unknown.</summary>
    static int MovingSets()
    {
        try
        {
            var host = s_hostRef;
            var gpu = host is null ? null : AccessTools.Field(host.GetType(), "Gpu")?.GetValue(host) ?? AccessTools.Property(host.GetType(), "Gpu")?.GetValue(host);
            var objects = gpu is null ? null : AccessTools.Field(gpu.GetType(), "Objects")?.GetValue(gpu) ?? AccessTools.Property(gpu.GetType(), "Objects")?.GetValue(gpu);
            if (objects is null) return -2;
            var moving = AccessTools.Field(objects.GetType(), "Moving")?.GetValue(objects) ?? AccessTools.Property(objects.GetType(), "Moving")?.GetValue(objects);
            return moving is null ? -3 : (int)(AccessTools.Property(moving.GetType(), "Count")?.GetValue(moving) ?? -4);
        }
        catch { return -1; }
    }

    static Vector3 Jitter(long frame, long id)
    {
        uint h = unchecked((uint)(frame * 2654435761L ^ id * 40503L));
        return new Vector3((h & 1023) / 511.5f - 1f, 0, ((h >> 10) & 1023) / 511.5f - 1f);
    }

    /// <summary>An end's position this frame (bones sampled this frame or the one before), and the ground under it (its character's feet).</summary>
    static bool Anchor(RopeEnd e, long frame, out Vector3 p, out float ground)
    {
        p = e.Point; ground = float.NaN;
        if (e.IsPoint) { ground = e.Point.Y - 1000f; return float.IsFinite(p.X + p.Y + p.Z); }
        if (!s_bones.TryGetValue(e.Character, out var b)) return false;
        lock (b)
        {
            if (frame - b.Frame > 1) return false;
            switch (e.Bone)
            {
                case RopeBone.LeftHand: if (!b.HasL) return false; p = b.L; break;
                case RopeBone.RightHand: if (!b.HasR) return false; p = b.R; break;
                case RopeBone.Neck: if (!b.HasNeck) return false; p = b.Neck; break;
                case RopeBone.Pelvis: if (!b.HasPelvis) return false; p = b.Pelvis; break;
                case RopeBone.Chest: if (!b.HasChest) return false; p = b.Chest; break;
                case RopeBone.Named: if (e.BoneName is null || b.Named is null || !b.Named.TryGetValue(e.BoneName, out p)) return false; break;
                default: if (!b.HasL || !b.HasR) return false; p = 0.5f * (b.L + b.R); break;
            }
        }
        if (s_facts.TryGetValue(e.Character, out var f) && f.CarriedBy < 0) ground = f.Position.Y;
        return true;
    }

    // ================================================================ lockpicking
    static void PickPostfix(object __result, global::Meitou.Simulation.CharacterId wearer)
    {
        try
        {
            string r = __result?.ToString() ?? "";
            if (r is not ("Failed" or "Success")) return;
            if (wearer.IsNone) return;
            s_kicks.Enqueue((GameAccess.IdNumber(wearer.Slot, unchecked((uint)wearer.Generation)), r == "Success"));
        }
        catch (Exception e) { Leaf.Exception("ropes lockpick", e); }
    }

    // ================================================================ the API (LeafApi forwards here)
    public static bool Tie(string owner, string key, RopeEnd a, RopeEnd b, RopeKind kind, float length)
    {
        if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(key) || !float.IsFinite(length) || length <= 0) return false;
        if (s_api.Count >= 64 && !s_api.ContainsKey(owner + "/" + key)) return false;
        float thick = kind == RopeKind.Chain ? Rules.ChainSize : Rules.RopeThick;
        s_api[owner + "/" + key] = new RopeSpec("a:" + owner + "/" + key, 'A', a, b, kind, Math.Clamp(length, 0.5f, 400f), thick);
        return true;
    }

    public static bool Cut(string owner, string key) => s_api.TryRemove(owner + "/" + key, out _);

    /// <summary>Turns a character's automatic ropes off (on = false) or back on for <paramref name="owner"/>; off while any owner says off.</summary>
    public static void Auto(string owner, long id, bool on)
    {
        if (on) { if (s_noAuto.TryGetValue(id, out var set)) { set.TryRemove(owner, out _); if (set.IsEmpty) s_noAuto.TryRemove(id, out _); } }
        else s_noAuto.GetOrAdd(id, _ => new(StringComparer.Ordinal))[owner] = 0;
    }

    public static int CutAll(string owner)
    {
        int n = 0;
        foreach (var k in s_api.Keys) if (k.StartsWith(owner + "/", StringComparison.Ordinal) && s_api.TryRemove(k, out _)) n++;
        return n;
    }

    public static int LiveCount => s_live.Count;

    public static string Line() =>
        $"ropes {Why}: mod frames {Frames}, {s_live.Count} live ({string.Join(" ", s_live.Values.GroupBy(l => l.Spec.Rule).Select(g => g.Key + "=" + g.Count()))}), drawn {Drawn}, pieces {Pieces}, "
        + $"bones sampled {Sampled}, missing {MissingBone}, kicks {Kicks}, built {Built}, dropped {Dropped}, draw errors {DrawErrors}; rules W {RopeRules.Fired_W} G {RopeRules.Fired_G} "
        + $"P {RopeRules.Fired_P} (across squads {RopeRules.Fired_Px}) C {RopeRules.Fired_C} S {RopeRules.Fired_S} A {RopeRules.Fired_A}, capped {RopeRules.Capped}, too far {RopeRules.TooFar}; "
        + $"keys {string.Join(" ", s_live.Values.Where(l => l.Spec.Rule is 'P' or 'C' or 'S').Take(6).Select(l => l.Spec.Key))}; "
        + $"solver: {string.Join("; ", s_live.Values.Take(4).Select(l => $"{l.Spec.Key} L {l.Rope.LengthNow:F1} snaps {l.Rope.Snaps} taut {l.Rope.TautSteps} payouts {l.Rope.PayOuts} ground {l.Rope.GroundHits} body {l.Rope.BodyPushes} worst stretch {100 * l.Rope.WorstStretch:F2}%"))}";
}
