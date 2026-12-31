// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The rig patch (docs/rig-patch.md section 6, R1-R6). Render side only, display-only, unhashed. Types by name (GameAccess), patched by name and
// parameter list; every patch catches its own exceptions (Leaf.Exception), so a bug here turns LEAF off, never the game.
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Characters;
using PZA.LEAF.Meitou.Cloth;
using PZA.LEAF.Meitou.Game;

namespace PZA.LEAF.Meitou.Patches;

/// <summary>What one CharacterContent.Build is doing (render thread; set by the Build prefix, cleared by its finalizer).</summary>
sealed class BuildContext
{
    public required CharacterAppearance Look;
    public int MessagesBefore;
    public bool BodyRigSeen;
    public SkeletonRig? BodyRig;
    public ExtRig? Ext;
    public string? WornName;   // the garments' worn mesh names, for the log
    public string? BodySkelPath;   // the body skeleton's file (the pack capsules read Spine2's bind z from it)
    public Dictionary<string, Segment> ByWorn = new(StringComparer.OrdinalIgnoreCase);   // worn mesh file name -> its segment (R2)
    public Dictionary<string, BeadSegment> BeadByWorn = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> GluteByWorn = new(StringComparer.OrdinalIgnoreCase);   // worn mesh file -> its glute copy (clothes follow the glutes)
    public bool WaitForHair;     // Build(c, waitForHair): a still or a portrait, which waits for everything
    public bool GluteRigidCap;   // rigid layer over the glutes caps the glute spring for this look
    public bool BellyRigidCap;   // rigid layer over the belly caps the belly spring for this look
    public int Swaps, Reduced, SwayOff, SwayKept;   // SwayOff / SwayKept: Meitou 0.22's gear sway bake taken off a LEAF mesh / a swayed pack kept at the full count
}

public static class RigPatches
{
    [ThreadStatic] static BuildContext? t_ctx;

    /// <summary>The extended rig of the CharacterContent.Build running on this thread (null: none, or not extended yet: it is set by the
    /// BodyRig postfix). For WP-F's AddItemParts prefix.</summary>
    public static ExtRig? CurrentExt => t_ctx?.Ext;
    /// <summary>The look the current Build is making (null outside a Build).</summary>
    public static CharacterAppearance? CurrentLook => t_ctx?.Look;

    /// <summary>WP-F: the bead segments a look wears (0-2), asked once per BodyRig postfix after the garment pick: (look, rigs, body rig,
    /// body skeleton name). Null = no beads module.</summary>
    public static Func<CharacterAppearance, CharacterRigs, SkeletonRig, string, IReadOnlyList<BeadSpec>>? BeadProvider;
    /// <summary>WP-F: one bead segment's step, called in the Repose postfix after the cloth drivers: (renderer state, asset, ext, segment,
    /// bones, previous, world). It writes the segment's handles in bones (and the Radiant lamp's attach entry).</summary>
    public delegate void BeadStepFn(object state, object asset, ExtRig ext, BeadSegment seg, Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world);
    public static BeadStepFn? BeadStep;
    /// <summary>The hand-rig cape step (CapeStep.h via leaf_cape_*), same shape as BeadStep; null until ported (RigStore.HandRigReady).</summary>
    public static BeadStepFn? CapeStep = CapeChar.StepFn;

    static FieldInfo? s_liveAsset;   // CharacterRenderer+Live.Asset, for the portrait prefix (boxed by Harmony's __args)
    static int s_builds, s_extBuilds, s_padHits, s_shortHits, s_portraitPads, s_reposes, s_written, s_swayPads;
    /// <summary>R7 (0.5.3): shapes padded before Meitou 0.22's HangSways / AddSwayColliders (0 on 0.20 / 0.21, where they don't exist).</summary>
    public static int SwayPads => s_swayPads;
    /// <summary>R7's targets found on this Meitou (0.22+: 2).</summary>
    public static int SwayTargets { get; private set; }
    public static int Builds => s_builds;
    public static int ExtBuilds => s_extBuilds;
    public static int PadHits => s_padHits;
    public static int ShortShapeHits => s_shortHits;
    public static int PortraitPads => s_portraitPads;
    public static int Reposes => s_reposes;
    public static int WrittenFrames => s_written;

    /// <summary>LEAF's extended rigs are on: cloth, capes, hair and beads. Off when Meitou's look building changed (2026-12-26): the springs on
    /// the body's own bones, the body chains, ropes and flags still run, since no rig is extended then.</summary>
    public static bool RigsOn { get; private set; }
    /// <summary>Why the rigs are off ("" while on).</summary>
    public static string RigsOff { get; private set; } = "";

    /// <summary>Patches the game; returns one line per target (what was patched or why not). "MISSING" = LEAF cannot run, "absent" = it runs
    /// without that part. The look-building targets stand or fall together: a half-patched build could hit the crash traps (docs/rig-patch.md).</summary>
    public static List<string> Apply(Harmony h)
    {
        var lines = new List<string>();
        var group = new List<MethodBase>();   // the look-building targets patched so far
        RigsOn = false; RigsOff = ""; FittedPatched = false; SwayTargets = 0;
        var self = typeof(RigPatches);
        HarmonyMethod M(string name) => new(AccessTools.Method(self, name));
        void Patch(Type t, string method, Type[]? args, string? prefix = null, string? postfix = null, string? finalizer = null)
        {
            var target = GameAccess.Gone(method) ? null : args is null ? AccessTools.Method(t, method) : AccessTools.Method(t, method, args);
            if (target is null) { lines.Add($"MISSING {t.Name}.{method}"); return; }
            group.Add(target);
            KeepHookable.Callees(target);   // before the patch compiles it: another mod may hook a small method it calls later on
            try { h.Patch(target, prefix is null ? null : M(prefix), postfix is null ? null : M(postfix), null, finalizer is null ? null : M(finalizer)); }
            catch (Exception e) { lines.Add($"MISSING {t.Name}.{method} (found, not patched: {(e.InnerException ?? e).Message})"); return; }
            lines.Add($"patched {t.Name}.{method}({string.Join(", ", target.GetParameters().Select(p => p.ParameterType.Name))})"
                      + $"{(prefix is null ? "" : " prefix")}{(postfix is null ? "" : " postfix")}{(finalizer is null ? "" : " finalizer")}");
        }

        var cc = GameAccess.CharacterContent;
        var cr = GameAccess.CharacterRenderer;
        var live = AccessTools.Inner(cr, "Live");
        s_liveAsset = live is null ? null : AccessTools.Field(live, "Asset");

        // the frame's pose first (R4 + R6): everything of LEAF's needs it
        if (live is null) lines.Add("MISSING CharacterRenderer+Live");
        else
        {
            Patch(cr, "Repose", [live.MakeByRefType(), GameAccess.CharState], prefix: nameof(ReposePrefix), postfix: nameof(ReposePostfix));   // R4 + R6
            Patch(cr, "PosePortrait", [live.MakeByRefType()], prefix: nameof(PortraitPrefix));   // R5 (an "in" parameter is a by-ref type)
            if (lines[^1].StartsWith("MISSING ", StringComparison.Ordinal)) lines[^1] = "absent " + lines[^1][8..] + ": Meitou pads short shapes itself since 0.26";
        }
        int rigLines = lines.Count;
        group.Clear();
        foreach (var m in GameAccess.MissingForRigs) lines.Add("MISSING " + m);

        // R3 (+ context): Build(CharacterAppearance c); after 0.47.1 (#3545, hair fitted under hats) Build(c, bool waitForHair). Found by its first
        // parameter: without this patch no look gets an extended rig, so nothing of LEAF's moves.
        var build = GameAccess.Gone("Build") ? null : FindBuild(cc);
        if (build is null) lines.Add("MISSING CharacterContent.Build(CharacterAppearance c, ...)");
        else Patch(cc, "Build", [.. build.GetParameters().Select(p => p.ParameterType)], prefix: nameof(BuildPrefix), postfix: nameof(BuildPostfix), finalizer: nameof(BuildFinalizer));
        Patch(cc, "BodyRig", [typeof(CharacterAppearance), typeof(string)], postfix: nameof(BodyRigPostfix));   // R1
        // R2: the private Mesh(string path, int? boneCount, float lodScale, bool shadowLevels, LimbHide? limbs, bool close, bool icon, string? partMap,
        // bool worn) (CharacterContent.cs:646, 0.20.1 / 0.21.0); Meitou 0.22 adds a 10th, GearSway.Bake? sway (:684, the optional "Gear sway"
        // switch bakes a backpack-slot mesh to swing). LimbHide and GearSway are private, so the overload is found by its parameter names.
        var mesh = GameAccess.Gone("Mesh") ? null : AccessTools.GetDeclaredMethods(cc).FirstOrDefault(m => m.Name == "Mesh" && m.GetParameters() is { Length: >= 9 } ps
            && ps[0].Name == "path" && ps[0].ParameterType == typeof(string) && ps[1].Name == "boneCount" && ps[1].ParameterType == typeof(int?)
            && ps[8].Name == "worn" && ps[8].ParameterType == typeof(bool) && (ps.Length == 9 || ps[9].Name == "sway"));   // whatever follows (2026-12-26)
        s_meshHasSway = mesh?.GetParameters().Length >= 10;
        if (mesh is null) lines.Add("MISSING CharacterContent.Mesh(path, boneCount, ..., worn)");
        else Patch(cc, "Mesh", [.. mesh.GetParameters().Select(p => p.ParameterType)], prefix: nameof(MeshPrefix), finalizer: nameof(MeshFinalizer));
        // R2 on the fitted path (2026-12-06): FittedMesh(string path, int? boneCount, float lodScale, LimbHide? limbs, bool close, bool worn,
        // GearSway.Bake? sway, ArmourClipFix.Spec fit), the same on Meitou 0.24.0 .. 0.27.0 (found by its names: two of the types are private).
        // Older Meitou has no armour clipping fix: nothing to patch. By 0.40 it had grown to 10 (MeshEdits fit, shadowLevels, partMap), the
        // first 8 in the same places: asking for exactly 8 left the fitted path unpatched there until 0.6.23.
        var fitted = GameAccess.Gone("FittedMesh") ? null : FindFitted(cc);
        FittedPatched = fitted is not null;
        if (fitted is not null) Patch(cc, "FittedMesh", [.. fitted.GetParameters().Select(p => p.ParameterType)], prefix: nameof(FittedPrefix), finalizer: nameof(MeshFinalizer));
        // Hair fitted under a hat (after Meitou 0.47.1, #3545): HatHair. Older Meitou: nothing to patch.
        HatHair.Resolve(cc);
        if (HatHair.Ready)
        {
            void P(System.Reflection.MethodInfo m, string? pre, string? post) =>
                Patch(m.DeclaringType!, m.Name, [.. m.GetParameters().Select(x => x.ParameterType)], prefix: pre, postfix: post);
            P(HatHair.FittedHairMesh!, nameof(FittedHairPrefix), null);
            P(HatHair.TryHeadFrame!, null, nameof(HeadFramePostfix));
            P(HatHair.PrepareHair!, nameof(PrepareHairPrefix), null);
            P(HatHair.HairReady!, null, nameof(HairReadyPostfix));
        }
        else if (HatHair.Missing.Length > 0) lines.Add("absent " + HatHair.Missing + ": hair fitted under hats keeps Meitou's own mesh");
        // LEAF's copies on a worker before the look is built (PrepareAhead)
        PrepareAhead.Resolve(cc);
        if (PrepareAhead.Fetched is { } fetched && PrepareAhead.Ready)
        {
            KeepHookable.Callees(fetched);
            try
            {
                h.Patch(fetched, postfix: new HarmonyMethod(AccessTools.Method(typeof(PrepareAhead), nameof(PrepareAhead.FetchedPostfix))));
                group.Add(fetched);
                lines.Add($"patched {cc.Name}.Fetched postfix (LEAF's mesh copies are prepared on a worker)");
            }
            catch (Exception e) { PrepareAhead.Ready = false; lines.Add($"absent prepare ahead (Fetched found, not patched: {(e.InnerException ?? e).Message})"); }
        }
        else lines.Add($"absent prepare ahead ({(PrepareAhead.Missing.Length > 0 ? PrepareAhead.Missing : "switched off")}): LEAF's mesh copies are made while a look is built");
        // R7 (0.5.3, Meitou 0.22's gear sway): Build calls HangSways(asset, rig) and AddSwayColliders(asset, rig) after AddItemParts, and with a
        // non-skinned sway point (a weapon at the hip or back) they pose the rig with asset.Shape, whose BoneSize is the body's 30 entries while the
        // extended rig has the cloth handles too: IndexOutOfRange in Build (docs/rig-patch.md, bench 2026-11-18). Pad the shape before each.
        // Not there on 0.20.1 / 0.21.0: nothing to patch.
        foreach (var name in new[] { "HangSways", "AddSwayColliders" })
        {
            var sway = AccessTools.GetDeclaredMethods(cc).FirstOrDefault(m => m.Name == name && m.GetParameters() is { Length: 2 } ps
                && ps[0].Name == "asset" && ps[1].Name == "rig" && ps[1].ParameterType == typeof(SkeletonRig));
            if (sway is null) { lines.Add($"absent {cc.Name}.{name} (Meitou before 0.22: no gear sway, nothing to pad)"); continue; }
            KeepHookable.Callees(sway);
            group.Add(sway);
            h.Patch(sway, M(nameof(SwayPrefix)));
            SwayTargets++;
            lines.Add($"patched {cc.Name}.{name}({string.Join(", ", sway.GetParameters().Select(p => p.ParameterType.Name))}) prefix (R7)");
        }
        var gone = lines.Skip(rigLines).Where(l => l.StartsWith("MISSING ", StringComparison.Ordinal)).Select(l => l[8..]).ToList();
        RigsOn = gone.Count == 0;
        if (!RigsOn)
        {   // all of the look building or none of it
            foreach (var m in group) h.Unpatch(m, HarmonyPatchType.All, h.Id);
            RigsOff = string.Join(", ", gone);
            FittedPatched = false; SwayTargets = 0; HatHair.Ready = false; PrepareAhead.Ready = false;
            lines.RemoveRange(rigLines, lines.Count - rigLines);
            lines.Add($"absent {RigsOff}: this Meitou builds its characters in a way this LEAF does not know, so cloth, capes, hair and beads keep Meitou's own drawing; body springs, body chains, ropes and flags run");
        }
        lines.Add(KeepHookable.Summary);
        return lines;
    }

    // ---------------------------------------------------------------- Build (context, R3, F-a)
    static void BuildPrefix(object __instance, CharacterAppearance c, object?[] __args)
    {
        t_ctx = null;
        t_buildStart = 0;
        if (!Leaf.On) return;
        t_buildStart = LeafTime.Start();
        try
        {
            var messages = (List<string>?)GameAccess.ContentMessages?.GetValue(__instance);
            t_ctx = new BuildContext { Look = c, MessagesBefore = messages?.Count ?? 0, WaitForHair = __args.Length > 1 && __args[1] is true };
            Interlocked.Increment(ref s_builds);
        }
        catch (Exception e) { Leaf.Exception("Build prefix", e); }
    }

    static void BuildPostfix(object __instance, object? __result)
    {
        var ctx = t_ctx;
        if (ctx is null || !Leaf.On) return;
        try
        {
            if (!ctx.BodyRigSeen) { Leaf.LogRule("R1 silent", Strings.Get("log.r1_silent")); return; }
            if (ctx.Ext is not { } ext || __result is null) return;
            Interlocked.Increment(ref s_extBuilds);
            var rigs = (CharacterRigs)GameAccess.ContentRigs.GetValue(__instance)!;

            GluteTransfer.SetCap(__result, ctx.GluteRigidCap);   // the rigid-layer cap belongs to this look (its asset), not to the shared rig
            BellyTransfer.SetCap(__result, ctx.BellyRigidCap);

            // R3: the posture layers were compiled on the 30-bone setup rig; re-resolve them by name on the extended rig.
            var fixedList = GameAccess.AssetFixed(__result);
            int total = fixedList.Count, done = 0;
            for (int i = fixedList.Count - 1; i >= 0; i--)
            {
                var (def, time) = fixedList[i];
                string? name = null;
                foreach (var n in (string[])["postures", "neck set", "shoulder set"])
                    if (ReferenceEquals(ext.Body.Layer(rigs.Database, n), def)) { name = n; break; }
                if (name is not null && ext.Rig.Layer(rigs.Database, name) is { } mine) { fixedList[i] = (mine, time); done++; }
                else fixedList.RemoveAt(i);   // a layer we cannot re-resolve would index Tracks[30..] (the crash trap): dropped, logged
            }
            Leaf.LogRule("R3", Strings.Format("log.r3", done, total, ctx.WornName));

            // the look's pack / weapon colliders (LookColliders: once per asset; the drivers take them in the Repose postfix)
            try { LookColliders.Build(__result, ctx.Look, rigs, ext, ctx.BodySkelPath); }
            catch (Exception e) { Leaf.Exception("look colliders", e); }

            // R4 early: pad the asset's shape now as well (the Repose prefix keeps it padded when the build reshapes it).
            if (GameAccess.AssetShape(__result) is { } shape && shape.BoneSize.Length < ext.Rig.BoneCount)
                GameAccess.AssetShape(__result) = RigStore.Padded(shape, ext.Rig.BoneCount);

            // R2 must have fired for the worn mesh; F-a: no "dropped" warning for the rig mesh.
            if (ctx.Swaps < ext.Segments.Length + ext.Beads.Length) Leaf.LogRule("R2 silent", Strings.Format("log.r2_silent", ctx.WornName));
            else Leaf.LogRule("R2", Strings.Format("log.r2", ctx.WornName, string.Join(" + ", ext.Segments.Select(sg => Path.GetFileName(sg.RigMeshPath)).Concat(ext.Beads.Select(b => Path.GetFileName(b.RigMeshPath)))),
                ext.Rig.BoneCount, ctx.Reduced, ext.Nb));
            if (ctx.SwayOff + ctx.SwayKept > 0)
                Leaf.LogRule("R2 sway", $"R2 sway: Meitou's gear sway bake taken off {ctx.SwayOff} LEAF mesh(es), {ctx.SwayKept} swayed pack(s) kept at {ext.Rig.BoneCount} bones");
            var messages = (List<string>?)GameAccess.ContentMessages?.GetValue(__instance);
            foreach (var stem in ext.Segments.Select(sg => Path.GetFileName(sg.RigMeshPath)).Concat(ext.Beads.Select(b => Path.GetFileName(b.RigMeshPath))))
            {
                string? dropped = null;
                if (messages is not null)
                    for (int i = Math.Min(ctx.MessagesBefore, messages.Count); i < messages.Count; i++)
                        if (messages[i].Contains("dropped", StringComparison.OrdinalIgnoreCase) && messages[i].Contains(stem, StringComparison.OrdinalIgnoreCase)) dropped = messages[i];
                Leaf.LogRule("F-a", dropped is null ? Strings.Format("log.fa_pass", stem) : Strings.Format("log.fa_fail", dropped));
            }
        }
        catch (Exception e) { Leaf.Exception("Build postfix", e); }
    }

    [ThreadStatic] static long t_buildStart;   // LeafTime: the whole look build (Meitou's work and LEAF's in it)

    static Exception? BuildFinalizer(Exception? __exception)
    {
        if (t_buildStart != 0) { LeafTime.Add(LeafTime.Part.Build, t_buildStart); t_buildStart = 0; }
        if (t_ctx is { } done) PrepareAhead.Built(done.Look);
        t_ctx = null;
        return __exception;
    }

    // ---------------------------------------------------------------- R1: the extended rig
    /// <summary>R1 pick filter: only a non-skip decision on a worn mesh that is a file on disk (run-time mesh names stay as their mod draws them).</summary>
    internal static bool PickableWorn(ClothChoice choice, string? wornPath) =>
        choice.Kind != ClothKind.Skip && RunTimeMesh.OnDisk(wornPath) is not null;

    static void BodyRigPostfix(object __instance, CharacterAppearance c, string bodyPath, ref SkeletonRig? __result)
    {
        var ctx = t_ctx;
        if (ctx is null || !Leaf.On) return;
        ctx.BodyRigSeen = true;
        if (__result is null || !ReferenceEquals(ctx.Look, c)) return;
        long rigT0 = LeafTime.Start();
        try
        {
            var rigs = (CharacterRigs)GameAccess.ContentRigs.GetValue(__instance)!;
            string? skelName = rigs.BodySkeletonName(bodyPath);
            string? skelPath = skelName is null ? null : rigs.Find(skelName);
            if (skelName is null || skelPath is null) { Leaf.LogRule("R1 skip", Strings.Format("log.rig_skip", bodyPath, $"body skeleton not found ({skelName ?? "?"})")); return; }
            // G5, ChainRig.cpp AnalyseCloth: animals do not fit the human body model. Every humanoid race uses a male / female skeleton; a "dog"
            // body (bulls passed the old name test) or a skeleton without "male" in its name is skipped.
            if (ClothDecide.IsAnimal(bodyPath, skelName))
            { Leaf.LogRule("R1 animal", Strings.Format("log.rig_skip", bodyPath, $"animal body (skeleton {skelName}): no cloth, as in the plugin")); return; }
            string bodyFound = rigs.FindMesh(bodyPath) ?? bodyPath, realBody = RunTimeMesh.RealBody(__result, bodyFound);   // another mod's run-time body: the real one behind it
            // Every worn part on the body's skeleton, chosen the plugin's way (ClothDecide); garments first, packs after (the bone budget).
            var picked = new List<(CharacterPart Part, string WornPath, ClothChoice Choice)>();
            var worn = HairConfig.On && HatHair.HiddenHair(__instance, c, __result, bodyPath) is { } under ? c.Parts.Append(under) : c.Parts;   // hair a hat hides and Meitou fits under it
            foreach (var part in worn)
            {
                if (part.Mode != AttachMode.SharedSkeleton) continue;
                string? wornPath = rigs.FindMesh(part.Mesh);
                var choice = ClothDecide.Of(part, wornPath, __result, skelName);
                if (!PickableWorn(choice, wornPath)) continue;
                if (picked.Any(p => string.Equals(Path.GetFileName(p.WornPath), Path.GetFileName(wornPath), StringComparison.OrdinalIgnoreCase))) continue;   // one rig per mesh
                picked.Add((part, wornPath!, choice));
            }
            // body extras (glutes, auto-tail; default Off): a body copy with LEAF's own bones, first after the body's. A body's own Sway_ chains
            // or a leaf.json "chains" rule win over auto-tail.
            BodyExtrasSpec? extras = null;
            if (GluteConfig.On || BellyConfig.On || GluteConfig.AutoTails || NudeConfig.On || PartConfig.On)
            {
                string bodyFile = realBody;
                bool tail = GluteConfig.AutoTails;
                var bodyRigNow = __result;
                if (tail && Enumerable.Range(0, bodyRigNow.BoneCount).Any(h => ChainFind.IsChainName(bodyRigNow.ByHandle[h]?.Name)))
                { tail = false; Leaf.LogRule("auto-tail aside " + Path.GetFileName(bodyPath), $"LEAF auto-tail: '{Path.GetFileName(bodyPath)}' has its own Sway_ chains: they win"); }
                if (tail && LeafJsonRules.FindChains(Path.GetFileName(bodyPath), out string? cf) is not null)
                { tail = false; Leaf.LogRule("auto-tail aside " + Path.GetFileName(bodyPath), $"LEAF auto-tail: a leaf.json \"chains\" rule ({cf}) names '{Path.GetFileName(bodyPath)}': it wins"); }
                // the body part (test, 2026-12-12): human male only, and only while no worn mesh sits in front of the crotch (PartCover)
                float part = 0f;
                if (PartConfig.On && NudeBody.Applies(bodyFile))
                {
                    string? cover = null;
                    foreach (var cp in c.Parts)
                    {
                        if (cp.Mode != AttachMode.SharedSkeleton) continue;
                        string? wp = RunTimeMesh.OnDisk(rigs.FindMesh(cp.Mesh));
                        if (wp is null || string.Equals(Path.GetFileName(wp), Path.GetFileName(bodyFile), StringComparison.OrdinalIgnoreCase)) continue;
                        if (PartCover.Covers(wp)) { cover = Path.GetFileName(wp); break; }
                    }
                    if (cover is null) part = PartConfig.Scale();
                    else { Interlocked.Increment(ref PartCover.Covered); Leaf.LogRule("part covered " + cover, $"LEAF body part: '{cover}' covers the crotch: no part on looks wearing it"); }
                }
                bool glute = GluteConfig.AppliesTo(bodyFile, skelName) && GluteConfig.AppliesTo(bodyPath, skelName);
                bool belly = BellyConfig.AppliesTo(bodyFile, skelName) && BellyConfig.AppliesTo(bodyPath, skelName);
                if (GluteConfig.On && !glute)
                {
                    string bname = Path.GetFileName(bodyPath);
                    if (GluteConfig.IsSkeletonBody(bodyFile) || GluteConfig.IsSkeletonBody(bodyPath))
                        Leaf.LogRule("glute skeleton skip " + bname, $"LEAF glute: skipping Skeleton body '{bname}' (metal chassis)");
                    else
                        Leaf.LogRule("glute hiver skip " + bname, $"LEAF glute: skipping Hive body '{bname}' (enable 'Glute spring on Hivers' in Settings > Mods to opt in)");
                }
                if (File.Exists(bodyFile) && string.Equals(bodyFile, bodyFound, System.StringComparison.OrdinalIgnoreCase)) extras = BodyExtras.For(bodyFile, __result, glute, tail, part, belly);
                if (extras is not null && __result.BoneCount + extras.Count > Leaf.MaxBones) extras = null;
            }
            if (picked.Count == 0 && BeadProvider is null && extras is null) return;
            picked = [.. picked.OrderBy(p => p.Choice.Kind switch { ClothKind.Cape => 0, ClothKind.Cloth => 0, ClothKind.Head => 1, ClothKind.Strips => 1, _ => 2 })];   // stable: garments (hand rigs too), head tails, packs
            if (picked.Count > Garments.MaxPerLook) { Leaf.LogRule("garment cap", Strings.Format("log.garment_cap", picked.Count, Garments.MaxPerLook)); picked.RemoveRange(Garments.MaxPerLook, picked.Count - Garments.MaxPerLook); }
            var cloths = new List<ClothRig>(); var names = new List<string>(); var budget = new List<string>();
            var beadSpecs = new List<BeadSpec>();
            int used = __result.BoneCount + (extras?.Count ?? 0);
            bool beadsAsked = false;
            var bodyRig = __result;   // a ref parameter cannot be used in the local function (and the hand rig's body)
            void AskBeads()
            {   // WP-F's bead segments, budgeted after the garments and head tails, before the packs
                if (beadsAsked) return;
                beadsAsked = true;
                if (BeadProvider is null) return;
                IReadOnlyList<BeadSpec> specs;
                try { specs = BeadProvider(c, rigs, bodyRig, skelName) ?? []; }
                catch (Exception e) { Leaf.Exception("bead provider", e); return; }
                foreach (var bs in specs)
                {
                    if (used + bs.Bones.Length > Leaf.MaxBones)
                    {
                        budget.Add($"{bs.WornName} {bs.Bones.Length} OVER");
                        Leaf.LogRule("bone budget", Strings.Format("log.budget_over", bs.WornName, bs.Bones.Length, used, Leaf.MaxBones));
                        continue;
                    }
                    used += bs.Bones.Length;
                    beadSpecs.Add(bs); names.Add(bs.WornName); budget.Add($"{bs.Kind} beads {bs.Bones.Length}");
                }
            }
            foreach (var (part, wornPath, choice) in picked)
            {
                if (choice.Kind == ClothKind.Hair)
                {   // LEAF Hair (HairRig): a manual segment like the beads, budgeted here; off / refused -> Kenshi's own mesh (logged)
                    bool beard = part.Slot == AttachSlot.Beard;
                    if (!HairConfig.On || (beard && !HairConfig.Beards)) continue;
                    bool female = bodyPath.Contains("female", StringComparison.OrdinalIgnoreCase);
                    string? testStyle = HairRig.TestStyle(c, female, beard, rigs.FindMesh);   // headless test only (env); null in a player's game
                    if (HairRig.Spec(wornPath, beard, bodyRig, realBody, out _, testStyle) is not { } hs2) continue;
                    if (used + hs2.Bones.Length > Leaf.MaxBones)
                    {
                        budget.Add($"{hs2.WornName} (hair) {hs2.Bones.Length} OVER");
                        Leaf.LogRule("bone budget", Strings.Format("log.budget_over", hs2.WornName + " (hair)", hs2.Bones.Length, used, Leaf.MaxBones));
                        continue;
                    }
                    used += hs2.Bones.Length;
                    beadSpecs.Add(hs2); names.Add(hs2.WornName); budget.Add($"{hs2.WornName} (hair) {hs2.Bones.Length}");
                    continue;
                }
                if (choice.Kind == ClothKind.Pack) AskBeads();
                if (choice.Kind == ClothKind.Cape)
                {   // a leaf.json hand rig: a manual segment (HandRig), budgeted like the garments; refused -> the auto-rig stands in (logged)
                    string hwhy = choice.RigMesh is null ? "the rule has no rig_mesh" : $"rig mesh '{choice.RigMesh}' was not found in any loaded mod";
                    if (choice.RigMesh is { } rm && rigs.FindMesh(rm) is { } rmPath && HandRig.Spec(Path.GetFileName(wornPath), rmPath, bodyRig, skelName, out hwhy) is { } hs)
                    {
                        if (used + hs.Bones.Length > Leaf.MaxBones)
                        {
                            budget.Add($"{hs.WornName} (hand rig) {hs.Bones.Length} OVER");
                            Leaf.LogRule("bone budget", Strings.Format("log.budget_over", hs.WornName + " (hand rig)", hs.Bones.Length, used, Leaf.MaxBones));
                            continue;
                        }
                        used += hs.Bones.Length;
                        beadSpecs.Add(hs); names.Add(hs.WornName); budget.Add($"{hs.WornName} (hand rig) {hs.Bones.Length}");
                        continue;
                    }
                    Leaf.LogRule("hand rig refused " + Path.GetFileName(wornPath), Strings.Format("log.rig_skip", Path.GetFileName(wornPath), "hand rig: " + hwhy + "; the auto-rig stands in"));
                }
                if (choice.Kind == ClothKind.Head && !RigStore.HeadKindReady)
                {   // the gate is ready; the tail rig needs leafcore's rig kind head (WP-0, LEAF c98059c): until then the item stays Kenshi's
                    Leaf.LogRule("head tails waiting", Strings.Format("log.rig_skip", Path.GetFileName(wornPath), "head tails: this leafcore has no rig kind head yet"));
                    continue;
                }
                if (RigStore.Cloth(wornPath, skelName, skelPath, RigStore.KindOf(choice.Kind), choice.Class, choice.Material, rigs.Find, choice.ForceSheet, choice.PinMode, choice.WrapGrids, choice.Regions, choice.Drape) is not { } cloth) continue;
                if (used + cloth.Nc > Leaf.MaxBones)
                {   // the extended rig holds at most 255 skin matrices: a garment that does not fit keeps Kenshi's still mesh (logged)
                    budget.Add($"{cloth.WornName} {cloth.Nc} OVER");
                    Leaf.LogRule("bone budget", Strings.Format("log.budget_over", cloth.WornName, cloth.Nc, used, Leaf.MaxBones));
                    continue;
                }
                used += cloth.Nc;
                cloths.Add(cloth); names.Add(cloth.WornName); budget.Add($"{cloth.WornName} {cloth.Nc}");
            }
            AskBeads();
            Leaf.LogRule("bone budget " + string.Join("+", picked.Select(p => Path.GetFileName(p.WornPath)).Concat(beadSpecs.Select(b => b.WornName))),
                Strings.Format("log.budget", __result.BoneCount, string.Join(" + ", budget), used, Leaf.MaxBones));
            if (cloths.Count == 0 && beadSpecs.Count == 0 && extras is null) return;
            var ext = RigStore.Extended(__result, cloths, beadSpecs, extras);
            if (ext is null) return;
            ctx.BodyRig = __result;
            ctx.Ext = ext;
            ctx.WornName = string.Join(" + ", names);
            ctx.BodySkelPath = skelPath;
            CapeChar.NoteBodySkel(ext, skelPath);   // the hand-rig cape's palette form needs the body skeleton file
            foreach (var sg in ext.Segments) ctx.ByWorn[sg.Cloth.WornName] = sg;
            foreach (var bsg in ext.Beads) ctx.BeadByWorn[bsg.Spec.WornName] = bsg;
            // clothes follow the glutes / belly: every worn part on the body's skeleton that LEAF does not rig as cloth gets a transfer copy
            // where it covers the glutes or belly (class-scaled); a plate / heavy one over them sets the look's rigid-layer cap
            if (extras is { Glute: >= 0 } || extras is { Belly: >= 0 })
                foreach (var part in c.Parts)
                {
                    if (part.Mode != AttachMode.SharedSkeleton || RunTimeMesh.OnDisk(rigs.FindMesh(part.Mesh)) is not { } wp) continue;
                    string file = Path.GetFileName(wp);
                    if (ctx.ByWorn.ContainsKey(file) || ctx.BeadByWorn.ContainsKey(file) || string.Equals(file, extras.BodyMesh, StringComparison.OrdinalIgnoreCase)) continue;
                    int cls = part.Record is null ? 0 : Math.Clamp(part.Record.GetInt("class", 0), 0, 3), mat = part.Record is null ? 0 : Math.Clamp(part.Record.GetInt("material type", 0), 0, 3);
                    float factor = GluteTransfer.Factor(cls, mat);
                    string curPath = wp;
                    if (extras.Glute >= 0)
                    {
                        if (GluteTransfer.CopyFor(curPath, extras, ext, factor, out bool rigid) is { } gpath) { ctx.GluteByWorn[file] = gpath; curPath = gpath; }
                        if (rigid) { ctx.GluteRigidCap = true; Leaf.LogRule("glute rigid " + file, $"LEAF glute: rigid layer '{file}' over the glutes (class {cls}, material {mat}): the spring capped at {GluteTransfer.RigidCap} for this look"); }
                    }
                    if (extras.Belly >= 0)
                    {
                        if (BellyTransfer.CopyFor(curPath, extras, ext, factor, out bool bRigid) is { } bpath) ctx.GluteByWorn[file] = bpath;
                        if (bRigid) { ctx.BellyRigidCap = true; Leaf.LogRule("belly rigid " + file, $"LEAF belly: rigid layer '{file}' over the belly (class {cls}, material {mat}): the spring capped at {BellyTransfer.RigidCap} for this look"); }
                    }
                }
            __result = ext.Rig;
            Leaf.LogRule("R1", Strings.Format("log.r1", ctx.WornName, skelName, ext.Nb, ext.Nc, ext.Rig.BoneCount));
        }
        catch (Exception e) { Leaf.Exception("BodyRig postfix", e); }
        finally { if (!PrepareAhead.OnWorker) LeafTime.Add(LeafTime.Part.Rig, rigT0); }
    }

    // ---------------------------------------------------------------- R2: worn mesh -> rig mesh (and no second copy of the others)
    /// <summary>Meitou's Mesh has the 0.22 sway parameter (index 9).</summary>
    static bool s_meshHasSway;

    // Every argument goes through __args (read and written): Harmony copies __args back after the prefix, so mixing it with ref parameters
    // could put an old value back.
    [ThreadStatic] static long t_copyStart;   // a swapped mesh is being fetched (Build): over 1 ms = made here, not by a worker

    static Exception? MeshFinalizer(Exception? __exception)
    {
        if (t_copyStart == 0) return __exception;
        long d = System.Diagnostics.Stopwatch.GetTimestamp() - t_copyStart;
        t_copyStart = 0;
        if (d * 1000 > System.Diagnostics.Stopwatch.Frequency) { Interlocked.Increment(ref PrepareAhead.Late); Interlocked.Add(ref PrepareAhead.LateTicks, d); }
        return __exception;
    }

    // ---- PrepareAhead's worker: a context of its own (t_ctx is per thread), the same choice and the same swap as in Build
    internal static BuildContext OpenWorker(CharacterAppearance c) => t_ctx = new BuildContext { Look = c };
    internal static void CloseWorker() => t_ctx = null;
    /// <summary>The look's parts and the stand-ins BeadPatches adds in AddItemParts (their mesh is the segment's worn name).</summary>
    internal static IEnumerable<CharacterPart> WorkerParts(CharacterAppearance c, BuildContext ctx) => c.Parts;
    /// <summary>True: a[0] / a[1] now name LEAF's copy, as Build will ask for it.</summary>
    internal static bool SwapOnWorker(object?[] a, int wornAt, int swayAt, string via)
    {
        string? before = a[0] as string;
        Swap(a, wornAt, swayAt, via);
        // or a pack Meitou bakes to swing: its own file, but at the extended count, which Meitou's worker did not make
        return !string.Equals(before, a[0] as string, StringComparison.Ordinal) || a[swayAt] is not null;
    }

    static void MeshPrefix(object?[] __args) => Swap(__args, 8, s_meshHasSway ? 9 : -1, "Mesh");

    /// <summary>R2 on Meitou's fitted path (2026-12-06): with the armour clipping fix on (Meitou's Fixes page, on by default since 2026-11-30)
    /// a part Meitou fits (trousers under a top, a woman's armour that reuses the male mesh, 0.27's leg prosthetics under trousers) loads
    /// through FittedMesh(path, boneCount, lodScale, limbs, close, worn, sway, fit), not Mesh: LEAF's swap never ran there, so those parts
    /// kept no glute copy, no cloth and no strand. The same swap, here; Meitou's fit then moves the copy's vertices, which sit where the
    /// original's do.</summary>
    static void FittedPrefix(object?[] __args)
    {
        if (t_ctx?.Ext is not null) Interlocked.Increment(ref FittedCalls);
        Swap(__args, 5, 6, "FittedMesh");
    }
    public static long FittedCalls;
    /// <summary>The fitted path was found and patched (Meitou 0.24+).</summary>
    public static bool FittedPatched;

    // ---- the targets, found by shape (shared with tools/check, which must not repeat a parameter count here)
    static bool At(System.Reflection.ParameterInfo[] ps, int i, string name, Type? type = null) =>
        i < ps.Length && ps[i].Name == name && (type is null || ps[i].ParameterType == type);

    /// <summary>CharacterContent.Build: the one overload that starts with the look, whatever follows it.</summary>
    public static System.Reflection.MethodInfo? FindBuild(Type cc) => AccessTools.GetDeclaredMethods(cc)
        .Where(m => m.Name == "Build" && At(m.GetParameters(), 0, "c", typeof(CharacterAppearance))).OrderByDescending(m => m.GetParameters().Length).FirstOrDefault();

    /// <summary>CharacterContent.FittedMesh: path, boneCount, .., worn (5), sway (6), fit (7), whatever follows.</summary>
    public static System.Reflection.MethodInfo? FindFitted(Type cc) => AccessTools.GetDeclaredMethods(cc).FirstOrDefault(m => m.Name == "FittedMesh"
        && m.GetParameters() is var ps && At(ps, 0, "path", typeof(string)) && At(ps, 1, "boneCount", typeof(int?)) && At(ps, 5, "worn", typeof(bool))
        && At(ps, 6, "sway") && At(ps, 7, "fit"));

    // ---------------------------------------------------------------- hair fitted under a hat (HatHair.cs has the how)
    /// <summary>The fitted hair of a look with LEAF strands: LEAF's copy, fitted by Meitou, once a worker has it (or in a still, which waits); until
    /// then, and for every other fitted hair, Meitou's own at the body's bone count, the one its worker made.</summary>
    static void FittedHairPrefix(object __instance, object?[] __args)
    {
        var ctx = t_ctx;
        if (ctx?.Ext is not { } ext || (int?)__args[1] != ext.Rig.BoneCount) return;
        try
        {
            Interlocked.Increment(ref HatHair.Calls);
            if (__args[0] is string path && (bool)__args[5]! && HatHair.Segment(ext, path) is { } seg)
            {
                ctx.Swaps++;   // one of LEAF's segments, met here: not "R2 silent"
                if (ctx.WaitForHair || HatHair.Prepared(__instance, seg.RigMeshPath, (bool)__args[4]!, __args[6]!))
                {
                    __args[0] = seg.RigMeshPath;
                    Interlocked.Increment(ref HatHair.Swapped);
                    Leaf.LogRule("R2 hat hair " + seg.Spec.WornName, $"LEAF R2: '{seg.Spec.WornName}' under a hat -> {Path.GetFileName(seg.RigMeshPath)}: Meitou's fit kept, what hangs below the hat moves");
                    return;
                }
            }
            __args[1] = (int?)ext.Nb;
            ctx.Reduced++;
        }
        catch (Exception e) { Leaf.Exception("FittedHairMesh prefix", e); }
    }

    /// <summary>LEAF's hair and head-tail bones hang from the head, so on an extended rig they join the head's bone mask, which Meitou's hair fit is
    /// cached by. Only the body's bones count, on every thread: Meitou's worker fits with the drawn asset's rig, the extended one, and with
    /// another mask its fit was never found again and the look was built for ever.</summary>
    static void HeadFramePostfix(SkeletonRig rig, ref ulong headBones)
    {
        if (RigStore.ByRig.TryGetValue(rig, out var ext)) headBones = HatHair.BodyBonesOnly(headBones, ext.Nb);
    }

    /// <summary>Meitou's worker fits the hair of a drawn look (any thread): LEAF's copy first, then Meitou's own at the body's bone count.</summary>
    static void PrepareHairPrefix(object __instance, object?[] __args)
    {
        if (__args[1] is not SkeletonRig rig || !RigStore.ByRig.TryGetValue(rig, out var ext)) return;
        __args[1] = ext.Body;
        try { HatHair.PrepareCopy(__instance, ext, __args); }
        catch (Exception e) { Leaf.Exception("PrepareHair prefix", e); }
    }

    /// <summary>A look whose hair Meitou has ready but whose LEAF copy is not fitted yet is still "pending": Meitou then runs its worker and builds
    /// the look again. It is drawn with Meitou's fitted hair meanwhile. Asked a few times at most per copy and fit.</summary>
    static void HairReadyPostfix(object __instance, object?[] __args, ref bool __result)
    {
        if (!__result || t_ctx is not { WaitForHair: false, Ext: { } ext } || __args[2] is true) return;
        try { if (HatHair.CopyMissing(__instance, ext, __args)) __result = false; }
        catch (Exception e) { Leaf.Exception("HairReady postfix", e); }
    }

    /// <summary>The swap both loaders share: argument 0 the path, 1 the bone count, <paramref name="wornAt"/> worn, <paramref name="swayAt"/> the
    /// gear-sway bake (-1: none).</summary>
    static void Swap(object?[] __args, int wornAt, int swayAt, string via)
    {
        var ctx = t_ctx;
        if (ctx?.Ext is not { } ext || (int?)__args[1] != ext.Rig.BoneCount) return;
        string? before = __args[0] as string;
        try
        {
            string path = (string)__args[0]!;
            bool worn = (bool)__args[wornAt]!;
            bool sway = swayAt >= 0 && __args[swayAt] is not null;
            if (worn && ctx.GluteByWorn is { Count: > 0 } gbw && gbw.TryGetValue(Path.GetFileName(path), out var gpath))
            {   // a garment over the glutes: its glute copy, at the full count (its weights reach the glute bones)
                __args[0] = gpath;
                __args[1] = (int?)(ext.Nb + (ext.Extras?.Count ?? 0));   // the bones it can name: one mesh for every skeleton size
                Leaf.LogRule("R2 glute garment " + Path.GetFileName(path), $"LEAF R2 glute garment: '{Path.GetFileName(path)}' -> {Path.GetFileName(gpath)}");
                return;
            }
            if (ext.Extras is { } bx && string.Equals(Path.GetFileName(path), bx.BodyMesh, StringComparison.OrdinalIgnoreCase))
            {   // the body copy with LEAF's extra bones, at the full count
                __args[0] = bx.RigMeshPath;
                __args[1] = (int?)(ext.Nb + bx.Count);
                ctx.Swaps++;
                Interlocked.Increment(ref BodyExtras.Swaps);
                Leaf.LogRule("R2 body swap " + bx.BodyMesh, $"LEAF R2 body swap: '{bx.BodyMesh}' -> {Path.GetFileName(bx.RigMeshPath)} ({bx.Summary})");
                if (sway) { __args[swayAt] = null; ctx.SwayOff++; }
                return;
            }
            if (worn && ctx.ByWorn.TryGetValue(Path.GetFileName(path), out var sg))
            {
                __args[0] = sg.RigMeshPath;   // keyed under the rig mesh's own path (a shifted copy for a second garment), up to its own last bone (F-a)
                __args[1] = (int?)(sg.Base + sg.Cloth.Nc);
                ctx.Swaps++;
                if (sway) { __args[swayAt] = null; ctx.SwayOff++; }   // LEAF moves this mesh: Meitou's gear sway must not swing it too
            }
            else if (worn && ctx.BeadByWorn.TryGetValue(Path.GetFileName(path), out var bsg))
            {
                __args[0] = bsg.RigMeshPath;   // WP-F's strand mesh (shifted when it sits after the garments)
                __args[1] = (int?)(bsg.Base + bsg.Count);
                ctx.Swaps++;
                if (sway) { __args[swayAt] = null; ctx.SwayOff++; }
            }
            else if (sway)
                ctx.SwayKept++;   // a backpack Meitou bakes to swing: its bake is sized for this full count, so it stays as Meitou made it
            else
            {
                __args[1] = (int?)ext.Nb;   // the body and other worn meshes weight only body bones: the 30-bone copy Meitou already has
                ctx.Reduced++;
            }
        }
        catch (Exception e) { Leaf.Exception(via + " prefix", e); }
        finally
        {
            if (!PrepareAhead.OnWorker && !string.Equals(__args[0] as string, before, StringComparison.Ordinal)) t_copyStart = System.Diagnostics.Stopwatch.GetTimestamp();
            if (via == "FittedMesh" && __args[0] is string now && before is not null && !string.Equals(now, before, StringComparison.Ordinal))
                Leaf.LogRule("R2 fitted " + Path.GetFileName(before), $"LEAF R2 on Meitou's armour-fit path: '{Path.GetFileName(before)}' -> {Path.GetFileName(now)} (Meitou's clipping fit kept)");
        }
    }

    // ---------------------------------------------------------------- R7: Meitou 0.22's HangSways / AddSwayColliders (inside Build)
    static void SwayPrefix(object asset, SkeletonRig rig)
    {
        try
        {
            if (asset is null || rig is null) return;
            var shape = GameAccess.AssetShape(asset);
            var padded = RigStore.PadFor(shape, rig.BoneCount);
            if (!ReferenceEquals(padded, shape) && shape is not null)
            {
                GameAccess.AssetShape(asset) = padded;
                int n = Interlocked.Increment(ref s_swayPads);
                Leaf.LogRule("sway pad", Strings.Format("log.sway_pad", shape.BoneSize.Length, rig.BoneCount, n));
            }
        }
        catch (Exception e) { Leaf.Exception("sway prefix", e); }
    }

    // ---------------------------------------------------------------- R4 + R6: Repose
    static void ReposePrefix(object state)
    {
        try
        {
            var asset = GameAccess.StateAsset(state);
            if (asset is null) return;
            var rig = GameAccess.AssetRig(asset);
            if (GameAccess.AssetShape(asset) is { } shape && shape.BoneSize.Length < rig.BoneCount)
            {
                // Derive would read BoneSize[h] past its end for the cloth handles (docs/rig-patch.md 1.3): the crash trap.
                Interlocked.Increment(ref s_shortHits);
                GameAccess.AssetShape(asset) = RigStore.Padded(shape, rig.BoneCount);
                Interlocked.Increment(ref s_padHits);
            }
        }
        catch (Exception e) { Leaf.Exception("Repose prefix", e); }
    }

    static void ReposePostfix(object __instance, object state)
    {
        if (!Leaf.On) return;
        try
        {
            var asset = GameAccess.StateAsset(state);
            if (asset is null) return;
            var rig = GameAccess.AssetRig(asset);
            var world = GameAccess.StateWorld(state);
            if (RigStore.ByRig.TryGetValue(rig, out var ext))
            {
                Interlocked.Increment(ref s_reposes);
                var bones = GameAccess.StateBones(state); var previous = GameAccess.StatePrevious(state);
                // WP-B's gate (States.Gate: leafcore leaf_attach_* / leaf_lod_*, cached per CharState per frame): simulate / freeze / hide / reset
                long t0 = LeafTime.Start();
                var gate = States.Gate(state);
                if (gate.Action == ClothAction.Reset) ClothTable.Drop(state);
                if (gate.Action != ClothAction.Hide && ext.Segments.Length > 0)   // Hide: nothing written, Meitou's still mesh; no drivers made
                {
                    var drivers = ClothTable.For(state, asset, ext, __instance, s_keyOf);
                    LookColliders.Apply(asset, drivers);   // pack / weapon capsules (ClothOverPacks / ClothOverWeapons), set once per driver and switch change
                    foreach (var cc in drivers)
                    {
                        if (cc is null) continue;
                        if (gate.Action == ClothAction.Freeze) cc.Hold(bones, keepGap: gate.Rule == Rule.RateSkip);   // a rate skip carries its time
                        else cc.Step(bones, previous, world, gate.DtScale);
                        if (cc.Written > 0) Interlocked.Increment(ref s_written);
                    }
                }
                t0 = LeafTime.Add(LeafTime.Part.Cloth, t0);
                if (ext.Beads.Length > 0)
                {
                    CapeChar.KeyOfState = null; CapeChar.KeyRenderer = __instance; CapeChar.KeyOfWithRenderer = s_keyOf;   // the hand-rig cape's c:slot.gen id
                    try
                    {
                        foreach (var bsg in ext.Beads)
                        {
                            var step = bsg.Spec.Kind == HandRig.Kind ? CapeStep : bsg.Spec.Kind == WeaponSash.Kind ? SashChar.StepFn : bsg.Spec.Kind == HairRig.Kind ? HairRig.StepFn : BeadStep;   // hand-rig capes: the cape step; weapon sashes; LEAF Hair; beads: WP-F's
                            if (step is null) continue;
                            try { step(state, asset, ext, bsg, bones, previous, world); }
                            catch (Exception e) { Leaf.Exception(bsg.Spec.Kind + " step", e); }
                            t0 = LeafTime.Add(bsg.Spec.Kind == HandRig.Kind ? LeafTime.Part.Cape : bsg.Spec.Kind == WeaponSash.Kind ? LeafTime.Part.Sash : bsg.Spec.Kind == HairRig.Kind ? LeafTime.Part.Hair : LeafTime.Part.Beads, t0);
                        }
                    }
                    finally { CapeChar.KeyRenderer = null; CapeChar.KeyOfWithRenderer = null; }   // never pin a renderer on this worker thread across frames/worlds
                }
            }
            else ClothTable.Drop(state);
            // a posed ragdoll stops the springs, unless PZA's Active Ragdoll says it is only an upright hit reaction (2026-12-10): then
            // they keep running on the posed bones. Uses States.IsRagdoll (snapshot f.Ragdoll) because Meitou 0.33+ writes any IPoseModifier
            // ResolveBonePose output into CharState.PosedRagdoll even for standing characters.
            long t1 = LeafTime.Start();
            bool posed = States.IsRagdoll(state);
            bool activePose = posed && ActiveRagdollLink.IsActivePose(KeyOf(__instance, state));
            bool ragdoll = ActiveRagdollLink.TreatAsRagdoll(posed, activePose);
            bool gluteRuns = ext?.Extras is not null && LeafLive.Current.Enabled;
            if (gluteRuns)
            {
                if (activePose && ext!.Extras!.Glute >= 0) Interlocked.Increment(ref ActiveRagdollLink.GluteKept);
                BodyExtrasDrive.Step(state, asset, ext!, GameAccess.StateBones(state), GameAccess.StatePrevious(state), world, ragdoll);
            }

            t1 = LeafTime.Add(LeafTime.Part.Glute, t1);
            // the chest spring: any rig with the female chest bones (body handles; independent of the cloth)
            if (ChestConfig.On && !SpeedCut.Off && ChestRig.Of(rig) is { } chestRig)   // sped up: let go (Kenshi's own chest pose), a fresh spring at 1x
            {
                if (activePose) Interlocked.Increment(ref ActiveRagdollLink.ChestKept);
                ChestChar.For(state, asset, chestRig)?.Step(GameAccess.StateBones(state), GameAccess.StatePrevious(state), world, ragdoll);
            }
            else ChestChar.Drop(state);
            t1 = LeafTime.Add(LeafTime.Part.Chest, t1);

            // body chains (2026-11-27): a body mesh's own Sway_ chains that a leaf.json "chains" rule names, every drawn frame
            if (LeafLive.Current.Enabled) { if (SpeedCut.Off) BodyChains.Drop(state); else BodyChains.Step(state, asset, rig, GameAccess.StateBones(state), world); }
            LeafTime.Add(LeafTime.Part.Chains, t1);
        }
        catch (Exception e) { Leaf.Exception("Repose postfix", e); }
    }

    static readonly ConditionalWeakTable<object, StrongBox<long>> s_stateKeys = new();
    static readonly Func<object, object, long> s_keyOf = KeyOf;

    /// <summary>The renderer's key for a state (cached per state so repeated lookups avoid scanning _states).</summary>
    static long KeyOf(object renderer, object state)
    {
        if (s_stateKeys.TryGetValue(state, out var cached)) return cached.Value;
        try
        {
            foreach (System.Collections.DictionaryEntry e in GameAccess.RendererStates(renderer))
            {
                if (ReferenceEquals(e.Value, state))
                {
                    long k = (long)e.Key;
                    s_stateKeys.AddOrUpdate(state, new StrongBox<long>(k));
                    return k;
                }
            }
        }
        catch (Exception e) { Leaf.Exception("state key", e); }
        return long.MinValue;
    }

    // ---------------------------------------------------------------- R5: the portrait pose
    static void PortraitPrefix(object[] __args)
    {
        try
        {
            if (s_liveAsset is null || __args.Length == 0 || __args[0] is null) return;
            var asset = s_liveAsset.GetValue(__args[0]);
            if (asset is null) return;
            var rig = GameAccess.AssetRig(asset);
            if (GameAccess.AssetShape(asset) is { } shape && shape.BoneSize.Length < rig.BoneCount)
            {
                GameAccess.AssetShape(asset) = RigStore.Padded(shape, rig.BoneCount);
                Interlocked.Increment(ref s_portraitPads);
            }
        }
        catch (Exception e) { Leaf.Exception("PosePortrait prefix", e); }
    }
}

/// <summary>Per-garment overrides and the look's caps. WHICH parts LEAF drives is ClothDecide's (the plugin's choice, 2026-11-17): every loose
/// garment, backpacks in pack mode (strap tassels). The PZA Drifter's Poncho keeps its own rig params / tuning here (its RE_Kenshi hand rig has
/// no Meitou solver; the auto-rig stands in).</summary>
public static class Garments
{
    /// <summary>Most LEAF garments in one look (each adds its own cloth bones to the rig; the 255-bone budget is the real cap, R1).</summary>
    public const int MaxPerLook = 8;

    static readonly HashSet<string> s_worn = new(StringComparer.OrdinalIgnoreCase)
    {
        PonchoWatchSystem.PonchoWornMesh, PonchoWatchSystem.PonchoWornMeshFemale,
    };

    public static bool IsLeaf(string? fcsPath) => s_worn.Contains(PonchoWatchSystem.BareName(fcsPath));


    /// <summary>Backpack tassels on / off (Settings > Mods, read on the render thread).</summary>
    public static volatile bool Backpacks = true;

    /// <summary>The New cape rigs setting (2026-12-24, off by default): a garment whose leaf.json rule has "drape" gets the drape recipe. Read when
    /// a look is built.</summary>
    public static volatile bool NewCapes;

    /// <summary>Head tails on / off (HeadTails, default on; the settings page sets it once WP-I adds it; LEAF.ini HeadTails=0 also turns it off).</summary>
    public static volatile bool HeadTails = true;

    public static string List => "every loose garment the plugin would rig (ClothDecide; own overrides for " + string.Join(", ", s_worn.Order(StringComparer.Ordinal)) + "), backpacks (strap tassels)";

    /// <summary>Loose height for the poncho's auto-rig (model units above the pelvis). The auto-rig counts a vertex as loose only below
    /// pelvis + fromY (AutoRig.h, LEAF.ini default 0): a shoulder poncho cut short then has 8.7% cloth vertices (only its strips move). At 6:
    /// 56.5% (108 cloth bones), against the hand rig's 51% (user's choice A, 2026-11-15). 5 since 2026-11-16 (user: the front "hangs too
    /// much, shoots out too much, you'd trip on it"): 99 cloth bones, the side panel's standing sag 0.30 -> 0.08 units in the sweep.</summary>
    public const float PonchoFromY = 5f;

    /// <summary>The poncho's own feel over LEAF.ini's (2026-11-16, same complaint): the hem may lift at most 40 deg from hanging (was 70: every
    /// hem rode that cap at a run / stop / turn, "shooting out" nearly flat). Leafcore sweep (the poncho front sweep):
    /// max hem lift moving 65-70 -> 44-52 deg.
    /// Hold 0 again since 2026-11-17 (user, 02:01 clip: "the back ... sorta pinned and can barely get lift/flutter"): the 0.03 shape hold of
    /// 11-16 pulls EVERY cloth bone of the rig (one tuning per rig, back grid included) toward its rest shape each step; the back's mean lift
    /// while running fell 44 -> 6 deg. Without it: 35 deg, the front's peak stays capped at 41 (liked build 47)
    /// (the poncho back sweep of 2026-11-17).</summary>
    public const float PonchoMaxLiftDeg = 40f, PonchoHold = 0f;

    /// <summary>Cape-level hem flutter for whole-garment draped cloaks (leaf.json "cloak": true, e.g. Warlord Cloak).
    /// Bone-route coats keep flutterGain 1.0 because split back grids can open a seam; a single back cloak sheet has no centre
    /// seam and needs CapeStep-like flutterGain (5.0-5.5) plus softer bend/damping so the bottom hem visibly ripples.</summary>
    public const float CloakFlutterGain = 5.5f, CloakBend = 0.03f, CloakDamp = 0.05f;

    /// <summary>A garment's own tuning over LEAF.ini's; returns what changed (null: nothing).</summary>
    public static string? TuningOverride(string wornName, ref Native.LeafTuning t, int drape = 0)
    {
        string bare = PonchoWatchSystem.BareName(wornName);
        if (s_worn.Contains(bare))
        {
            string was = string.Format(System.Globalization.CultureInfo.InvariantCulture, "maxLiftDeg {0} -> {1}, hold {2} -> {3}", t.MaxLiftDeg, PonchoMaxLiftDeg, t.Hold, PonchoHold);
            t.MaxLiftDeg = PonchoMaxLiftDeg;
            t.Hold = PonchoHold;
            return was + " (the poncho: a calmer front)";
        }
        if (drape == 4)
        {   // a skirt keeps the coat's feel; it leans on where the legs put it and never sinks inside that (AutoRig.h DrapeRecipeHold / DrapeRecipeBackstop)
            t.Hold = 0.15f;
            t.Backstop = 0.05f;
            return "hold 0.15, backstop 0.05 (skirt: rides the legs)";
        }
        if (drape > 0 || LeafJsonRules.Find(bare, null, out _) is { Cloak: true })
        {
            float fg = MathF.Max(t.FlutterGain, CloakFlutterGain);
            float bend = MathF.Min(t.Bend, CloakBend);
            float damp = MathF.Min(t.Damp, CloakDamp);
            string was = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "flutterGain {0} -> {1}, bend {2} -> {3}, damp {4} -> {5}", t.FlutterGain, fg, t.Bend, bend, t.Damp, damp);
            t.FlutterGain = fg;
            t.Bend = bend;
            t.Damp = damp;
            if (drape == 2) { t.CellCollide = 1; t.ArmFat = 0.7f; }   // the cape recipe meets the arms (AutoRig.h DrapeRecipeCells / DrapeRecipeArmFat)
            t.Backstop = drape == 3 ? 0.05f : -1f;   // the coat's floor is for coats: a cloak sheet hangs free of its skinned place; an overlay (drape 3, AutoRig.h DrapeRecipeBackstop) stays just off the layer under it
            return was + " (cloak sheet: cape-level hem flutter)";
        }
        return null;
    }

    /// <summary>A garment's own rig params over LEAF.ini's; returns what changed (null: nothing).</summary>
    public static string? ParamOverride(string wornName, ref Native.LeafRigParams p)
    {
        if (!s_worn.Contains(PonchoWatchSystem.BareName(wornName))) return null;
        float was = p.FromY;
        p.FromY = PonchoFromY;
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, "fromY {0} -> {1} (a shoulder garment: cloth from the chest down)", was, PonchoFromY);
    }
}
