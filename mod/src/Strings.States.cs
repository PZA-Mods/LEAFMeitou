// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// WP-B's strings (state rules, LOD, safety; parity checklist 2026-11-16). Keys start with state. / lod. (Strings.cs, the PARTIAL note).
// The log lines follow the plugin's wording (ChainRig.cpp: "state '<who>': <rule> -> <action>", "LOD '<who>': a -> b", the 60 s lines).
namespace PZA.LEAF.Meitou;

public static partial class Strings
{
    static partial void AddStates(Table t)
    {
        t.Add("state.on", "LEAF state rules {0}, LOD {1} (LodMaxChars {2}; full / 30 Hz / 15 Hz / drawn to {3} / {4} / {5} / {6} m; budget {7} ms; ClothSpeedCap {8}x); cloth for {9}, the nearest 6 (kept up to 9, 15 s); from {10}");
        t.Add("state.reader_off", "LEAF state rules OFF: Meitou members not found ({0}); the cloth runs without them (every wearer simulated)");
        t.Add("state.rule", "LEAF state '{0}': {1} -> {2}");
        t.Add("state.rule_beads", "LEAF beads state '{0}': {1} -> {2}");
        t.Add("state.minute_beads", "LEAF bead state rules (session): {0}; bead gates {1}");
        t.Add("state.candidate", "LEAF cloth candidate '{0}': {1}");
        t.Add("state.epoch", "LEAF state: world epoch {0} -> {1} (a save load or a new world): {2} driver(s) of the old world still alive; they are never stepped (the new world's characters have new keys)");
        t.Add("state.minute", "LEAF state rules (session): {0}; gates {1}, no host frame {2}, old-world keys {3}, world changes {4}, old drivers after a change {5}, rebuilds refused {6}, characters in the snapshot {7}; decided by leafcore {8}, by the C# mirror {9}");
        t.Add("state.rebuild_guard", "LEAF rebuild guard: '{0}' had {1} driver builds (all wearers {2}) in {3} s, the limit is {4} per wearer / {5} in all: no new drivers until the window clears (it keeps its still mesh)");
        t.Add("state.chest_release", "LEAF chest spring released: {0} (the bones follow Meitou's own pose until the rule clears)");
        t.Add("state.native_refused", "LEAF state rules: leafcore refused leaf_attach for '{0}' ({1}); the C# mirror of AttachState.h decides for it");
        t.Add("lod.native_refused", "LEAF LOD: leafcore refused leaf_lod ({0}); the C# mirror of LodPolicy.h decides");
        t.Add("lod.tier", "LEAF LOD '{0}': {1} -> {2} ({3} m)");
        t.Add("log.stop_motion", "LEAF cloth motion: {0} (Stop-motion: {1:0} steps per game second; Stepped with distance: the 30 / 15 Hz LOD frame skipping; Smooth: every drawn frame) ({2})");
        t.Add("lod.minute", "LEAF LOD (60 s): {0} of {1} wearers simulated, cap {2} (budget {3}), LEAF {4} ms/frame (minute avg {5}, peak {6} over {7} frames); counters: capCount {8}, capBudget {9}, held {10}, badDist {11}, overflow {12}, budget -{13}/+{14}, rate skips {15}; candidates {16} (+{17} / -{18}, {19}); LOD {20} ({21}); cloth motion: {22}");
    }
}
