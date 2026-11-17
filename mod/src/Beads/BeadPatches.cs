// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// WP-F: wires the beads into W4's rig patch (RigPatches.BeadProvider / BeadStep) and adds the one Harmony patch the beads need themselves:
// the Radiant's stand-in part during CharacterContent.AddItemParts (MeitouClient ae1a402, Rendering/Characters/CharacterContent.cs:1588-1625:
// it loops over the look's parts and loads each skinned one with Mesh(path, rig.BoneCount, ..., worn: true), where W4's R2 prefix swaps a
// BeadSpec.WornName for its strand mesh). The look itself is never changed: for the length of that one call the look's Parts backing field
// points at a COPY of the list with the stand-in added (a worker enumerating the original list is unaffected), then the original comes back.
// Also resolved here: CharState.Attach and CharacterAsset.Lamps, for the Light of Okran (CharacterRenderer.cs:1573 writes the lamp's attach
// entry in Repose; CollectLamps reads it x World, :1085-1094).
using System.Numerics;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Data;
using Meitou.Data.World;
using PZA.LEAF.Meitou.Cloth;
using PZA.LEAF.Meitou.Game;
using PZA.LEAF.Meitou.Patches;

namespace PZA.LEAF.Meitou.Beads;

public static class BeadPatches
{
    public static AccessTools.FieldRef<object, Matrix4x4[]>? StateAttach;
    public static AccessTools.FieldRef<object, List<(int Bone, Matrix4x4 Offset, int AttachIndex, WorldLight Light)>>? AssetLamps;
    static AccessTools.FieldRef<CharacterAppearance, List<CharacterPart>>? s_parts;
    [ThreadStatic] static List<CharacterPart>? t_saved;
    [ThreadStatic] static CharacterAppearance? t_look;
    public static int Injected, InjectSkipped;

    /// <summary>Patches and hooks; one line per item (what was done or why not). Call after RigPatches.Apply.</summary>
    public static List<string> Apply(Harmony h)
    {
        var lines = new List<string>();
        BeadConfig.FromIni(Leaf.IniFound ? Leaf.IniCopy : null);
        lines.Add("beads: " + BeadConfig.Source + $"; PrayerBeads {(BeadConfig.Prayer ? 1 : 0)}");

        try { StateAttach = AccessTools.FieldRefAccess<Matrix4x4[]>(GameAccess.CharState, "Attach"); }
        catch (Exception e) { lines.Add("MISSING CharState.Attach (" + e.GetType().Name + "): the Light of Okran stays on the pelvis"); }
        try { AssetLamps = AccessTools.FieldRefAccess<List<(int Bone, Matrix4x4 Offset, int AttachIndex, WorldLight Light)>>(GameAccess.CharacterAsset, "Lamps"); }
        catch (Exception e) { lines.Add("MISSING CharacterAsset.Lamps (" + e.GetType().Name + "): the Light of Okran stays on the pelvis"); }
        try { s_parts = AccessTools.FieldRefAccess<CharacterAppearance, List<CharacterPart>>("<Parts>k__BackingField"); }
        catch (Exception e) { lines.Add("MISSING CharacterAppearance.Parts backing field (" + e.GetType().Name + "): no Radiant beads"); }

        var add = AccessTools.Method(GameAccess.CharacterContent, "AddItemParts");
        if (add is null || s_parts is null) lines.Add("MISSING CharacterContent.AddItemParts: no Radiant beads (the Prayer Beads still work)");
        else
        {
            h.Patch(add, prefix: new HarmonyMethod(AccessTools.Method(typeof(BeadPatches), nameof(AddItemPartsPrefix))),
                finalizer: new HarmonyMethod(AccessTools.Method(typeof(BeadPatches), nameof(AddItemPartsFinalizer))));
            lines.Add($"patched CharacterContent.AddItemParts({string.Join(", ", add.GetParameters().Select(p => p.ParameterType.Name))}) prefix finalizer (the Radiant's stand-in part)");
        }
        RigPatches.BeadProvider = BeadSpecs.For;
        RigPatches.BeadStep = BeadChar.StepFn;
        lines.Add("beads: provider and step hooked into the rig patch (Radiant 10 bones, Prayer 23)");
        return lines;
    }

    static void AddItemPartsPrefix(object __instance, CharacterAppearance c)
    {
        t_saved = null; t_look = null;
        if (!Leaf.On || !BeadConfig.On || s_parts is null) return;
        try
        {
            if (RigPatches.CurrentExt is not { } ext || !ReferenceEquals(RigPatches.CurrentLook, c)) return;
            var seg = ext.Beads.FirstOrDefault(b => b.Spec.Tag is BeadInfo { Kind: BeadKind.Radiant });
            if (seg?.Spec.Tag is not BeadInfo info) return;
            var rigs = (CharacterRigs)GameAccess.ContentRigs.GetValue(__instance)!;
            var db = rigs.Database;
            if (db.Find(info.RecordId) is not { } record) { Interlocked.Increment(ref InjectSkipped); Leaf.LogRule("beads inject", Strings.Format("beads.inject_none", info.RecordId)); return; }
            // the item's own clothing material: its physics attachment's material (Okranite rosary mat: okranite_beads_d / _n.dds)
            GameRecord? mat = null;
            if (record.GetReferences("physics attachment") is [var pa, ..] && db.Find(pa.TargetStringId) is { } att && att.GetReferences("material") is [var mr, ..])
                mat = db.Find(mr.TargetStringId);
            var stand = new CharacterPart
            {
                Record = record, Mesh = BeadItems.ModFolder + BeadItems.RadiantStandIn, Field = "mesh", Mode = AttachMode.SharedSkeleton,
                Slot = AttachSlot.Belt, Material = mat,
            };
            var old = s_parts(c);
            s_parts(c) = [.. old, stand];
            t_saved = old; t_look = c;
            Interlocked.Increment(ref Injected);
            Leaf.LogRule("beads inject", Strings.Format("beads.inject", BeadItems.RadiantStandIn, Path.GetFileName(seg.RigMeshPath), seg.Count, seg.Base, mat?.Name ?? "none"));
        }
        catch (Exception e) { Leaf.Exception("beads AddItemParts prefix", e); }
    }

    static Exception? AddItemPartsFinalizer(Exception? __exception)
    {
        try { if (t_saved is { } old && t_look is { } c && s_parts is not null) s_parts(c) = old; }
        catch (Exception e) { Leaf.Exception("beads AddItemParts finalizer", e); }
        t_saved = null; t_look = null;
        return __exception;
    }
}
