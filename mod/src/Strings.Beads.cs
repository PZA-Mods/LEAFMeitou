// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// WP-F's strings (the bead chains; docs/beads-route.md section 6). Keys start with beads. (Strings.cs, the PARTIAL note).
// The wording follows the plugin's bead lines where one exists (ChainRig.cpp: "Prayer Beads: necklace sized to this wearer ...").
namespace PZA.LEAF.Meitou;

public static partial class Strings
{
    static partial void AddBeads(Table t)
    {
        t.Add("beads.spec", "LEAF beads: {0} segment for '{1}': {2} beads + medallion on their own bones, strand {3} (body skeleton {4})");
        t.Add("beads.mesh", "LEAF beads: {0} strand mesh made by leafcore: {1} beads, {2} copies, {3} submesh(es), {4} vertices, {5} triangles, bones from handle {6}{7}");
        t.Add("beads.refused", "LEAF beads: no {0} beads: {1} (the item keeps Meitou's own look)");
        t.Add("beads.inject", "LEAF beads: Radiant stand-in part added ({0} -> {1}, {2} bones at handle {3}; material {4})");
        t.Add("beads.inject_none", "LEAF beads: the Radiant record '{0}' is not in the database: no stand-in part");
        t.Add("beads.cap", "LEAF beads: {0} wearers already: no more chains this session (the rest keep Meitou's look)");
        t.Add("beads.new_radiant", "LEAF beads: new Radiant Beads wearer - chain created (9 beads + medallion from the hip; handles {0}, {1} bones)");
        t.Add("beads.new_prayer", "LEAF beads: new Prayer Beads wearer - necklace created (a V held at both sides of the neck, 22 beads + medallion; handles {0}, {1} bones)");
        t.Add("beads.sized", "LEAF Prayer Beads: necklace sized to this wearer (spine scale {0}, link {1} units)");
        t.Add("beads.skinned", "LEAF Prayer Beads: rest shape skinned like Kenshi's necklace (Spine2, both clavicles, Neck)");
        t.Add("beads.skin_fallback", "LEAF Prayer Beads: skin bones missing - rest shape from the chest frame (fallback)");
        t.Add("beads.lift", "LEAF Prayer Beads: necklace lifted {0} units over what is worn on the chest (torso layer + PrayerLift; per-bead coat lift waits for the hull fit, B5)");
        t.Add("beads.reset", "LEAF beads {0} '{1}': {2} -> reset (snapped to rest at the hang point)");
        t.Add("beads.freeze_snap", "LEAF beads {0} '{1}': frozen before its first step ({2}): hung at rest from the hang point");
        t.Add("beads.inertia", "LEAF inertia '{0}': beads snapped ({1}) -> faded");
        t.Add("beads.placed", "LEAF beads: {0} '{1}' placed after {2} frame(s) hidden (never drawn before its first placement)");
        t.Add("beads.lamp", "LEAF beads: Light of Okran moved onto the medallion (lamp slot {0})");
        t.Add("beads.lamp_none", "LEAF beads: Light of Okran lamp not found on this look (it stays where Meitou put it)");
        t.Add("beads.five", "LEAF beads {0} '{1}': steps {2}, link {3}, hides {4}, ground hits {5}, min capsule gap {6}, min ground gap {7}; chain snaps {8}, NaN resets {9}, bad anchors {10}, home clamps {11}; spring resets {12}, soft pushes {13}; fades {14} (too big {15}, storms {16}); first snaps {17}; lamp moves {18}");
        t.Add("beads.bulk", "LEAF beads {0} '{1}': armour bulk from the worn items' weights (model units): body {2}, shirt {3}, legs {4}, boots {5}, backpack {6} (the hull fit, B5, is not on Meitou yet)");
        t.Add("beads.first_snap", "LEAF beads {0} '{1}': made without game time (paused / LOD-skipped): hung at rest from the hip before drawing (BeadStep.h first snap)");
    }
}
