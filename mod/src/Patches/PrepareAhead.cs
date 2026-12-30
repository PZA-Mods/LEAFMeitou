// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// LEAF's mesh copies, made ready on a worker before a look is built (2026-12-25, the user's flight over crowded land).
//
// Meitou prepares a new look's meshes on a worker (CharacterContent.Fetched) and builds the look on the render thread once they are there, so
// Build only uploads. LEAF swaps its own copies in during Build, and those no worker had prepared: reading the file, its curvature and its
// generated levels then ran on the render thread (look builds of 400-1000 ms in that flight's log, LEAF's own choice about 25 ms of them).
// Here Fetched's "ready" (postfix) is held back until a worker has chosen the look's rig (CharacterContent.BodyRig with LEAF's postfix, on the
// worker's own context) and prepared every copy Build will ask for, under the same key (RigPatches.Swap decides both). Found by name; with
// anything missing, or for a close-up, Build does what it did before. Render thread, except Work.
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Characters;
using PZA.LEAF.Meitou.Cloth;
using PZA.LEAF.Meitou.Game;

namespace PZA.LEAF.Meitou.Patches;

public static class PrepareAhead
{
    public static bool Ready;
    public static string Missing = "";
    public static long Jobs, Copies, Held, Failed, TimedOut;
    /// <summary>Copies still made on the render thread and their time: 0 once the worker's keys match Build's.</summary>
    public static long Late, LateTicks;
    [ThreadStatic] public static bool OnWorker;
    public static MethodInfo? Fetched;

    /// <summary>LEAF_PREPARE_AHEAD=0 (tests only): off, to measure the same build without it.</summary>
    static readonly bool s_off = Environment.GetEnvironmentVariable("LEAF_PREPARE_AHEAD") == "0";
    static readonly int s_limit = Math.Clamp(Environment.ProcessorCount / 4, 1, 4);
    const long GiveUpMs = 15000;
    static int s_running;

    sealed class Job { public required Task Task; public long Started = Environment.TickCount64; }
    static readonly ConditionalWeakTable<CharacterAppearance, Job> s_jobs = new();

    static MethodInfo? s_prepare, s_prepareFitted, s_findMesh, s_bodyRig, s_limbs, s_partMap, s_lodScale, s_packSways, s_packBake, s_armourFit, s_armBones;
    static ConstructorInfo? s_edits;
    static PropertyInfo? s_pixels;
    static FieldInfo? s_closeUp;

    public static void Resolve(Type cc)
    {
        Ready = false;
        var all = AccessTools.GetDeclaredMethods(cc);
        MethodInfo? M(string name, params string[] first) => GameAccess.Gone(name) ? null : all.FirstOrDefault(m => m.Name == name && m.GetParameters() is var ps
            && ps.Length >= first.Length && first.Select((n, i) => ps[i].Name == n).All(x => x));
        Fetched = M("Fetched", "c", "urgent");
        s_prepare = M("Prepare", "path", "boneCount", "lodScale", "shadowLevels", "pixelsPerRadian", "limbs", "close", "icon", "partMap", "worn", "sway");
        s_prepareFitted = M("PrepareFitted", "path", "boneCount", "lodScale", "pixelsPerRadian", "limbs", "close", "worn", "sway", "fit", "shadowLevels", "partMap");
        s_findMesh = all.FirstOrDefault(m => m.Name == "FindMesh" && m.GetParameters() is { Length: 1 } ps && ps[0].ParameterType == typeof(string));
        s_bodyRig = M("BodyRig", "c", "bodyPath");
        s_limbs = all.FirstOrDefault(m => m.Name == "LimbHideOf" && !m.IsStatic && m.GetParameters().Length == 2);
        s_partMap = M("PartMapPath", "c");
        s_lodScale = M("PartLodScale", "c", "part");
        s_packSways = M("PackSways", "c", "part");
        s_packBake = M("PackBake", "rig");
        s_armBones = M("ArmBones", "bodyPath");
        s_armourFit = cc.Assembly.GetType(cc.Namespace + ".ArmourClipFix") is { } acf
            ? AccessTools.GetDeclaredMethods(acf).FirstOrDefault(m => m.Name == "ForPart" && m.GetParameters().Length == 5) : null;
        s_edits = cc.Assembly.GetType(cc.Namespace + ".MeshEdits")?.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .FirstOrDefault(k => k.GetParameters().Length == 1 && k.GetParameters()[0].Name == "Fit");
        s_pixels = AccessTools.Property(cc, "LodPixelsPerRadian");
        s_closeUp = AccessTools.Field(cc, "_closeUp");
        Missing = string.Join(", ", new (string N, object? V)[] { ("Fetched", Fetched), ("Prepare", s_prepare), ("PrepareFitted", s_prepareFitted), ("FindMesh", s_findMesh),
            ("BodyRig", s_bodyRig), ("LimbHideOf", s_limbs), ("PartMapPath", s_partMap), ("PartLodScale", s_lodScale), ("PackSways", s_packSways), ("PackBake", s_packBake),
            ("ArmBones", s_armBones), ("ArmourClipFix.ForPart", s_armourFit), ("MeshEdits", s_edits), ("LodPixelsPerRadian", s_pixels), ("_closeUp", s_closeUp) }
            .Where(x => x.V is null).Select(x => x.N));
        Ready = Missing.Length == 0 && !s_off;
    }

    static object? Call(MethodInfo m, object content, params object?[] a) => m.Invoke(m.IsStatic ? null : content, a);

    /// <summary>After Meitou's own "the look can be built": not before LEAF's copies are prepared as well.</summary>
    public static void FetchedPostfix(object __instance, CharacterAppearance c, ref bool __result)
    {
        if (!__result || !Leaf.On || !Ready || c.Animal is not null) return;
        try
        {
            if (s_jobs.TryGetValue(c, out var job))
            {
                if (job.Task.IsCompleted) return;
                if (Environment.TickCount64 - job.Started > GiveUpMs) { Interlocked.Increment(ref TimedOut); return; }   // drawn late is worse than a hitch
                Held++;
                __result = false;
                return;
            }
            if (s_closeUp!.GetValue(__instance) is HashSet<CharacterAppearance> close && close.Contains(c)) return;
            if (Volatile.Read(ref s_running) >= s_limit) { Held++; __result = false; return; }
            float pixels = (float)s_pixels!.GetValue(__instance)!;
            Interlocked.Increment(ref s_running);
            Jobs++;
            s_jobs.Add(c, new Job { Task = Task.Run(() => Work(__instance, c, pixels)) });
            Held++;
            __result = false;
        }
        catch (Exception e) { Leaf.Exception("prepare ahead", e); }
    }

    /// <summary>The look is built: the next time it is asked for (Meitou lets go of meshes nobody wears) its copies are looked at again.</summary>
    public static void Built(CharacterAppearance c) => s_jobs.Remove(c);

    static void Work(object content, CharacterAppearance c, float pixels)
    {
        OnWorker = true;
        try
        {
            if (Call(s_findMesh!, content, c.BodyMesh) is not string bodyPath) return;
            var ctx = RigPatches.OpenWorker(c);
            if (Call(s_bodyRig!, content, c, bodyPath) is not SkeletonRig rig || ctx.Ext is null) return;   // nothing of LEAF's in this look
            object? limbs = Call(s_limbs!, content, c, rig), partMap = Call(s_partMap!, content, c);

            // the body: Mesh(bodyPath, rig.BoneCount, shadowLevels: true, limbs, partMap) in Build
            Prepare(content, [bodyPath, (int?)rig.BoneCount, 1f, true, limbs, false, false, partMap, false, null], pixels);

            var bones = s_armBones!.CreateDelegate(s_armourFit!.GetParameters()[4].ParameterType, content);
            Func<string, string?> find = m => (string?)Call(s_findMesh!, content, m);
            foreach (var part in RigPatches.WorkerParts(c, ctx))
            {
                if (part.Mode != AttachMode.SharedSkeleton || Call(s_findMesh!, content, part.Mesh) is not string path) continue;
                object? sway = Call(s_packSways!, content, c, part) is true ? Call(s_packBake!, content, rig) : null;
                float scale = (float)Call(s_lodScale!, content, c, part)!;
                object? fit = s_armourFit.Invoke(null, [c, part, find, partMap, bones]);
                if (fit is null) Prepare(content, [path, (int?)rig.BoneCount, scale, false, limbs, false, false, null, true, sway], pixels);
                else PrepareFitted(content, [path, (int?)rig.BoneCount, scale, limbs, false, true, sway, s_edits!.Invoke([fit]), false, null], pixels);
            }
        }
        catch (Exception e)
        {
            Interlocked.Increment(ref Failed);   // Build makes them itself then, as before
            Leaf.LogRule("prepare ahead", "LEAF prepare ahead: " + (e.InnerException ?? e));
        }
        finally
        {
            RigPatches.CloseWorker();
            OnWorker = false;
            Interlocked.Decrement(ref s_running);
        }
    }

    // a: Mesh's arguments (path, boneCount, lodScale, shadowLevels, limbs, close, icon, partMap, worn, sway), through the swap Build uses.
    static void Prepare(object content, object?[] a, float pixels)
    {
        if (!RigPatches.SwapOnWorker(a, 8, 9, "Mesh")) return;   // Meitou's own mesh: its worker has it
        Value(Call(s_prepare!, content, a[0], a[1], a[2], a[3], pixels, a[4], a[5], a[6], a[7], a[8], a[9]));
    }

    // a: FittedMesh's arguments (path, boneCount, lodScale, limbs, close, worn, sway, fit, shadowLevels, partMap)
    static void PrepareFitted(object content, object?[] a, float pixels)
    {
        if (!RigPatches.SwapOnWorker(a, 5, 6, "FittedMesh")) return;
        Value(Call(s_prepareFitted!, content, a[0], a[1], a[2], pixels, a[3], a[4], a[5], a[6], a[7], a[8], a[9]));
    }

    static PropertyInfo? s_lazyValue;

    static void Value(object? lazy)
    {
        if (lazy is not null)
        {
            var prop = s_lazyValue;
            if (prop is null || prop.DeclaringType != lazy.GetType())
                s_lazyValue = prop = lazy.GetType().GetProperty("Value");
            _ = prop?.GetValue(lazy);
        }
        Interlocked.Increment(ref Copies);
    }

    /// <summary>For the 5 s report; "" while it did nothing.</summary>
    public static string Line()
    {
        long j = Interlocked.Exchange(ref Jobs, 0), n = Interlocked.Exchange(ref Copies, 0), h = Interlocked.Exchange(ref Held, 0),
            late = Interlocked.Exchange(ref Late, 0), lt = Interlocked.Exchange(ref LateTicks, 0), f = Interlocked.Exchange(ref Failed, 0), to = Interlocked.Exchange(ref TimedOut, 0);
        if (j + n + late + f + to == 0) return "";
        return string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "LEAF prepare ahead {0}: {1} look(s), {2} mesh copies on a worker, looks waited {3} frame-asks; on the render thread {4} in {5:0.0} ms; failed {6}, given up {7}",
            Ready ? "on" : "off", j, n, h, late, lt * 1000.0 / System.Diagnostics.Stopwatch.Frequency, f, to);
    }
}
