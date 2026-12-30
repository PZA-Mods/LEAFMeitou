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
        catch (Exception e) { lines.Add("absent CharState.Attach (" + e.GetType().Name + "): the Light of Okran stays on the pelvis"); }
        try { AssetLamps = AccessTools.FieldRefAccess<List<(int Bone, Matrix4x4 Offset, int AttachIndex, WorldLight Light)>>(GameAccess.CharacterAsset, "Lamps"); }
        catch (Exception e) { lines.Add("absent CharacterAsset.Lamps (" + e.GetType().Name + "): the Light of Okran stays on the pelvis"); }
        try { s_parts = AccessTools.FieldRefAccess<CharacterAppearance, List<CharacterPart>>("<Parts>k__BackingField"); }
        catch (Exception e) { lines.Add("absent CharacterAppearance.Parts backing field (" + e.GetType().Name + "): no Radiant beads"); }

        RigPatches.BeadProvider = null;
        if (!RigPatches.RigsOn) { lines.Add("absent beads and weapon sashes: they need LEAF's rigs"); return lines; }
        var add = GameAccess.Gone("AddItemParts") ? null : AccessTools.Method(GameAccess.CharacterContent, "AddItemParts");
        bool standIns = add is not null && s_parts is not null;   // the Radiant and the sashes are drawn as parts added here: without it, no bones for them either
        if (add is null || s_parts is null) lines.Add("absent CharacterContent.AddItemParts: no Radiant beads and no weapon sashes (the Prayer Beads still work)");
        else
        {
            KeepHookable.Callees(add);
            h.Patch(add, prefix: new HarmonyMethod(AccessTools.Method(typeof(BeadPatches), nameof(AddItemPartsPrefix))),
                finalizer: new HarmonyMethod(AccessTools.Method(typeof(BeadPatches), nameof(AddItemPartsFinalizer))));
            lines.Add($"patched CharacterContent.AddItemParts({string.Join(", ", add.GetParameters().Select(p => p.ParameterType.Name))}) prefix finalizer (the Radiant's stand-in part)");
        }
        RigPatches.BeadProvider = (look, rigs, body, skel) =>
        {   // the beads, then the weapon sashes (WeaponSash, 2026-11-30): both are manual segments of the extended rig
            var beads = BeadSpecs.For(look, rigs, body, skel);
            if (!standIns) return [.. beads.Where(b => b.Tag is not BeadInfo { Kind: BeadKind.Radiant })];
            IReadOnlyList<BeadSpec> sashes;
            try { sashes = WeaponSash.For(look, rigs, body, skel); }
            catch (Exception e) { Leaf.Exception("weapon sash provider", e); sashes = []; }
            return sashes.Count == 0 ? beads : [.. beads, .. sashes];
        };
        RigPatches.BeadStep = BeadChar.StepFn;
        lines.Add("beads: provider and step hooked into the rig patch (Radiant 10 bones, Prayer 23)");
        return lines;
    }

    static void AddItemPartsPrefix(object __instance, CharacterAppearance c)
    {
        t_saved = null; t_look = null;
        if (!Leaf.On || s_parts is null) return;   // BeadConfig.On gates the Radiant below, not the weapon sashes
        try
        {
            if (RigPatches.CurrentExt is not { } ext || !ReferenceEquals(RigPatches.CurrentLook, c)) return;
            var rigs = (CharacterRigs)GameAccess.ContentRigs.GetValue(__instance)!;
            var db = rigs.Database;
            var add = new List<CharacterPart>();
            // the weapon sashes (2026-11-30): each sash segment's rig mesh as a skinned part of the weapon's record (R2 swaps the file name for the
            // extended rig's copy); the leaf.json rule's own material, else the mesh's
            foreach (var ss in ext.Beads)
                if (ss.Spec.Tag is SashInfo si && db.Find(si.RecordId) is { } wrec)
                {
                    add.Add(new CharacterPart { Record = wrec, Mesh = si.GamePath, Field = "mesh", Mode = AttachMode.SharedSkeleton, Slot = AttachSlot.Belt,
                        Material = si.Rule.Material is { } mid ? db.Find(mid) : null });
                    Leaf.LogRule("sash inject " + si.RecordId, Strings.Format("log.sash_inject", si.WeaponName, si.RigMeshFile, ss.Count, ss.Base, si.Rule.Material ?? "the mesh's own"));
                }
            var seg = BeadConfig.On ? ext.Beads.FirstOrDefault(b => b.Spec.Tag is BeadInfo { Kind: BeadKind.Radiant }) : null;
            if (seg?.Spec.Tag is not BeadInfo info || db.Find(info.RecordId) is not { } record)
            {
                if (seg?.Spec.Tag is BeadInfo bi) { Interlocked.Increment(ref InjectSkipped); Leaf.LogRule("beads inject", Strings.Format("beads.inject_none", bi.RecordId)); }
                if (add.Count > 0) { var o = s_parts(c); s_parts(c) = [.. o, .. add]; t_saved = o; t_look = c; }
                return;
            }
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
            s_parts(c) = [.. old, stand, .. add];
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
