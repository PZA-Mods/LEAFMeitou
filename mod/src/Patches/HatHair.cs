// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// LEAF Hair under a hat (2026-12-24, for Meitou after 0.47.1, PR 3545). Meitou presses hair in under an open hat (or brings back the hair the hat
// hides) and, with a hood or crown, gives every covered vertex the hat's own bones, fading over 6 cm past the rim. Fed LEAF's strand copy in
// place of the hair file it does the same to it: what the hat covers stays with the hat, what hangs out keeps LEAF's strand bones and moves.
// Fitting takes a worker (its levels are made without a cache), so:
//   Build 1  the hair is not fitted: Meitou draws the look with the hair as it was and starts PrepareHair with the drawn asset's rig;
//   worker   PrepareHair (prefix): LEAF's copy is fitted too, then Meitou's own at the body's bone count;
//   Build 2  FittedHairMesh (prefix) takes the copy. When only Meitou's own is ready, HairReady (postfix) says "pending" and the worker runs again.
// Everything here is found by name; with any of it missing LEAF leaves fitted hair to Meitou.
using System.Collections.Concurrent;
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Characters;
using PZA.LEAF.Meitou.Cloth;

namespace PZA.LEAF.Meitou.Patches;

public static class HatHair
{
    public static MethodInfo? FittedHairMesh, TryHeadFrame, PrepareHair, HairReady;
    static MethodInfo? s_prepareFitted, s_isPrepared, s_fittedPart, s_lodScale, s_findMesh, s_peek;
    static PropertyInfo? s_fit, s_restored;
    public static bool Ready;
    public static string Missing = "";
    public static long Calls, Swapped, Copies, Vetoes;
    const int MaxAsks = 3;
    static readonly ConcurrentDictionary<(string, object), int> s_asks = new();

    static bool At(ParameterInfo[] ps, int i, string name, Type? type = null) => i < ps.Length && ps[i].Name == name && (type is null || ps[i].ParameterType == type);

    /// <summary>Finds Meitou's hair fitting. Nothing there (0.47.1 and older): not Ready, Missing empty. Only part of it: Missing names the rest.</summary>
    public static void Resolve(Type cc)
    {
        Ready = false; Missing = "";
        var all = AccessTools.GetDeclaredMethods(cc);
        MethodInfo? Find(string name, params string[] names) => all.FirstOrDefault(m => m.Name == name && m.GetParameters() is var ps
            && ps.Length == names.Length && names.Select((n, i) => At(ps, i, n)).All(x => x));
        var hf = cc.Assembly.GetType(cc.Namespace + ".HairFit");
        FittedHairMesh = Find("FittedHairMesh", "path", "boneCount", "lodScale", "limbs", "close", "worn", "hairFit");
        if (hf is null && FittedHairMesh is null) return;
        PrepareHair = Find("PrepareHair", "c", "rig", "decision", "limbs", "pixels", "close");
        HairReady = Find("HairReady", "c", "bodyPath", "close", "decision");
        s_prepareFitted = Find("PrepareFittedHair", "path", "boneCount", "lodScale", "pixelsPerRadian", "limbs", "close", "worn", "hairFit");
        s_isPrepared = Find("IsFittedHairPrepared", "path", "close", "fit");
        s_fittedPart = Find("FittedPart", "c", "decision");
        s_lodScale = Find("PartLodScale", "c", "part");
        s_findMesh = all.FirstOrDefault(m => m.Name == "FindMesh" && m.GetParameters() is { Length: 1 } ps && ps[0].ParameterType == typeof(string) && m.ReturnType == typeof(string));
        var hfm = hf is null ? [] : AccessTools.GetDeclaredMethods(hf);
        TryHeadFrame = hfm.FirstOrDefault(m => m.Name == "TryHeadFrame" && m.GetParameters() is { Length: 3 } ps
            && At(ps, 0, "rig", typeof(SkeletonRig)) && At(ps, 2, "headBones", typeof(ulong).MakeByRefType()));
        s_peek = hfm.FirstOrDefault(m => m.Name == "TryPeekDecision" && m.GetParameters() is { Length: 6 } ps
            && At(ps, 0, "c") && At(ps, 1, "headOrigin", typeof(Vector3)) && At(ps, 2, "headBones", typeof(ulong)) && At(ps, 3, "bodyPath") && At(ps, 4, "findMesh") && At(ps, 5, "decision"));
        var dec = hf?.GetNestedType("Decision", BindingFlags.NonPublic | BindingFlags.Public);
        s_fit = dec is null ? null : AccessTools.Property(dec, "Fit");
        s_restored = dec is null ? null : AccessTools.Property(dec, "RestoredPart");
        Missing = string.Join(", ", new (string N, object? V)[] { ("FittedHairMesh", FittedHairMesh), ("PrepareHair", PrepareHair), ("HairReady", HairReady),
            ("PrepareFittedHair", s_prepareFitted), ("IsFittedHairPrepared", s_isPrepared), ("FittedPart", s_fittedPart), ("PartLodScale", s_lodScale), ("FindMesh", s_findMesh),
            ("HairFit.TryHeadFrame", TryHeadFrame), ("HairFit.TryPeekDecision", s_peek), ("HairFit.Decision.Fit", s_fit), ("HairFit.Decision.RestoredPart", s_restored) }
            .Where(x => x.V is null).Select(x => x.N));
        if (Game.GameAccess.Gone("HairFit")) Missing = "HairFit (pretended)";
        Ready = Missing.Length == 0;
    }

    public static ulong BodyBonesOnly(ulong mask, int bodyBones) => bodyBones >= 64 ? mask : mask & ((1UL << Math.Max(bodyBones, 0)) - 1);

    /// <summary>LEAF's strand segment for this hair file on an extended rig, or null.</summary>
    public static BeadSegment? Segment(ExtRig ext, string path)
    {
        string file = Path.GetFileName(path);
        foreach (var b in ext.Beads)
            if (b.Spec.Kind == HairRig.Kind && string.Equals(b.Spec.WornName, file, StringComparison.OrdinalIgnoreCase)) return b;
        return null;
    }

    static object? Call(MethodInfo m, object content, params object?[] a) => m.Invoke(m.IsStatic ? null : content, a);

    public static bool Prepared(object content, string path, bool close, object fit) => (bool)Call(s_isPrepared!, content, path, close, fit)!;

    /// <summary>The part the decision fits and LEAF's segment for it; null when it fits none or LEAF has no strands in it.</summary>
    static (CharacterPart Part, BeadSegment Seg, object Fit)? Of(object content, ExtRig ext, object c, object? decision)
    {
        if (decision is null || s_fit!.GetValue(decision) is not { } fit || Call(s_fittedPart!, content, c, decision) is not CharacterPart part) return null;
        if (part.Mode != AttachMode.SharedSkeleton || Call(s_findMesh!, content, part.Mesh) is not string path) return null;
        return Segment(ext, path) is { } seg ? (part, seg, fit) : null;
    }

    /// <summary>PrepareHair(c, rig, decision, limbs, pixels, close) on Meitou's worker: the same work for LEAF's copy.</summary>
    public static void PrepareCopy(object content, ExtRig ext, object?[] a)
    {
        if (Of(content, ext, a[0]!, a[2]) is not { } x) return;
        var lazy = Call(s_prepareFitted!, content, x.Seg.RigMeshPath, (int?)ext.Rig.BoneCount, Call(s_lodScale!, content, a[0], x.Part), a[4], a[3], a[5], true, x.Fit)!;
        _ = lazy.GetType().GetProperty("Value")!.GetValue(lazy);
        Interlocked.Increment(ref Copies);
    }

    /// <summary>HairReady(c, bodyPath, close, out decision) said yes: is LEAF's copy of that hair still to be fitted?</summary>
    public static bool CopyMissing(object content, ExtRig ext, object?[] a)
    {
        if (Of(content, ext, a[0]!, a[3]) is not { } x || Prepared(content, x.Seg.RigMeshPath, false, x.Fit)) return false;
        if (s_asks.Count > 4096) s_asks.Clear();
        if (s_asks.AddOrUpdate((x.Seg.RigMeshPath, x.Fit), 1, (_, n) => n + 1) > MaxAsks)
        {
            Leaf.LogRule("hat hair given up " + x.Seg.Spec.WornName, $"LEAF hair '{x.Seg.Spec.WornName}' under a hat: its copy was not fitted after {MaxAsks} tries; Meitou's own fitted hair stays, without motion");
            return false;
        }
        Interlocked.Increment(ref Vetoes);
        return true;
    }

    /// <summary>The hair this look's hat hides and Meitou draws fitted under it (not in the look's Parts), once Meitou knows it will; else null.</summary>
    public static CharacterPart? HiddenHair(object content, CharacterAppearance c, SkeletonRig body, string bodyPath)
    {
        if (!Ready || c.Hair is not null) return null;
        try
        {
            object?[] f = [body, null, null];
            if (TryHeadFrame!.Invoke(null, f) is not true) return null;
            object?[] p = [c, f[1], f[2], bodyPath, (Func<string, string?>)(m => (string?)Call(s_findMesh!, content, m)), null];
            return s_peek!.Invoke(null, p) is true && p[5] is { } d ? s_restored!.GetValue(d) as CharacterPart : null;
        }
        catch (Exception e) { Leaf.Exception("hidden hair", e); return null; }
    }
}
