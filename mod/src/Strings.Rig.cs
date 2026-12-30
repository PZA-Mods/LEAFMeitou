// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// W4 / WP-A's strings: the rig (R1-R6), the cloth choice (ClothDecide), the bone budget, leaf.json, the driver glue (Strings.cs, the PARTIAL note).
// Moved from Strings.cs unchanged (same keys, same text) on 2026-11-17; WP-I deletes the old copies there.
namespace PZA.LEAF.Meitou;

public static partial class Strings
{
    static partial void AddRig(Table t)
    {
        t.Add("log.ini_failed", "LEAF.ini copy {0} unreadable by leafcore ({1}): leafcore's defaults used");
        t.Add("log.rig_failed", "LEAF rig: {0}: leafcore's rig job failed: {1}; the garment keeps Meitou's drawing");
        t.Add("log.rig_nothing", "LEAF rig: {0}: nothing to rig (state {1}: {2}); the garment keeps Meitou's drawing");
        t.Add("log.rig_nofiles", "LEAF rig: {0}: rig {1} came without its mesh / skeleton bytes");
        t.Add("log.fb_read", "LEAF F-b: {0}: meshes not readable for the measurement ({1})");
        t.Add("log.rig_made", "LEAF rig job: {0} -> {1}: body {2} + cloth {3} bones, {4} grid(s), {5} chain(s), {6}, leafcore {7} ms, {8} ms in all; params from {9}");
        t.Add("log.decide", "LEAF cloth choice: {0} ({1}, slot {2}): {3} - {4}; loose {5}");
        t.Add("log.budget", "LEAF bone budget: body {0} + {1} = {2} / {3}");
        t.Add("log.budget_over", "LEAF bone budget: {0} needs {1} cloth bones, {2} of {3} are used: it stays still (Kenshi's mesh)");
        t.Add("log.kenshi", "LEAF Kenshi folder: {0} ({1})");
        t.Add("log.kenshi_missing", "LEAF Kenshi folder NOT FOUND ({0}): other mods' leaf.json files are not read");
        t.Add("log.leafjson", "LEAF leaf.json {0}: {1} rule(s), {2} with a rig_mesh");
        t.Add("log.leafjson_chains_bad", "LEAF leaf.json {0}: a \"chains\" rule dropped: {1}");
        t.Add("log.leafjson_bad", "LEAF leaf.json {0}: unreadable ({1}) - no rules from it");
        t.Add("log.rig_override", "LEAF rig params for {0}: {1}");
        t.Add("log.rig_coverage", "LEAF rig coverage {0}: {1}% of vertices carry cloth weight, {2}% mostly cloth, mean cloth share {3}{4}");
        t.Add("log.rig_shift", "LEAF rig: {0}: its cloth bones start at handle {1} in this look (after another LEAF garment): {2} bone weights moved, {3} body weights kept");
        t.Add("log.garment_cap", "LEAF: a look wears {0} LEAF garments; only the first {1} are driven");
        t.Add("log.rig_skip", "LEAF rig: skip {0}: {1}");
        t.Add("log.rig_ext", "LEAF rig: {0} + {1} body nb={2} cloth nc={3} handles={4}<256 yes names-match={5}/{2} bind-dpos={6} bind-drot={7} deg anim-own={8} linked={9} ({10}){11}");
        t.Add("log.r1", "LEAF R1: extended rig for a look wearing {0} on {1}: {2}+{3}={4} bones");
        t.Add("log.r1_silent", "LEAF R1 did not fire inside CharacterContent.Build (BodyRig inlined or renamed?): no extended rigs (docs/rig-patch.md falsifier)");
        t.Add("log.r2", "LEAF mesh: {0} -> {1} bones={2}; {3} other skinned mesh(es) kept at {4} bones");
        t.Add("log.r2_silent", "LEAF R2 did not fire for {0} (Mesh inlined?): the rig mesh is not drawn, F-a cannot pass");
        t.Add("log.r3", "LEAF fixed: {0}/{1} posture layers re-resolved on the extended rig ({2})");
        t.Add("log.fa_pass", "LEAF F-a: pass ({0}: no 'dropped' warning)");
        t.Add("log.fa_fail", "LEAF F-a: FAIL {0}");
        t.Add("log.driver", "LEAF running: {0} wears {1}: driver up ({2} body + {3} cloth bones), {4}");
        t.Add("log.driver_failed", "LEAF driver for {0} ({1}) refused: {2}");
        t.Add("log.driver_cap", "LEAF driver cap {0} reached: further wearers keep Meitou's cloth bones");
        t.Add("log.new_look", "LEAF {0}: new look, the driver starts again from bind");
        t.Add("log.palette_size", "LEAF {0}: palette has {1} bones, the rig {2}: not stepped");
        t.Add("log.dt_clamp", "LEAF {0}: dt {1} s clamped to {2} s");
        t.Add("log.bad_world", "LEAF {0}: the world matrix does not decompose: not stepped");
        t.Add("log.nonuniform", "LEAF {0}: non-uniform world scale {1}: their mean is used");
        t.Add("log.rebase", "LEAF {0}: scene frame re-based (far from its origin): one cloth reset");
        t.Add("log.step_refused", "LEAF {0}: step refused ({1}): {2}; Meitou's cloth bones stay this frame");
        t.Add("log.decide_reread", "LEAF cloth choice: settings generation {0}, keys re-read ({1}); cached choices dropped (next look build decides again)");
        t.Add("log.title_wind", "LEAF title wind {0} m/s screen-right (dir {1},{2}); windScale {3} (Liveliness row x Wind preset), AutoRigWind {5}; title gusts x0.1..1.9 + 0.4 rad wobble (LEAF.ini WindGusts {4} is the game's); title only");
        t.Add("log.title_five", "LEAF title 5s: frames {0}, cloth steps {1}, palette writes {2}, wind pushes {3} (now {4} units/s^2, dir {5},{6}); drivers alive {7}");
        t.Add("log.title_wind_nocam", "LEAF title wind: the title camera was not found (TitleScreen host / Camera.Forward): no title wind");
        t.Add("log.look_caps", "LEAF colliders for a look wearing {0}: pack capsules {1}, weapon capsules {2} ({3})");
        t.Add("log.extra_set", "LEAF {0} {1}: extra colliders set: pack {2}, weapons {3}");
        t.Add("log.extra_refused", "LEAF {0} {1}: leafcore refused {2} extra collider(s): {3}");
        t.Add("log.extra_five", "LEAF colliders 5s: drivers with pack / weapon capsules {0}; pushes pack {1}, weapons {2}; inside after a step {3}; looks {4}, sets {5}, refused {6}; cloth over backpacks {7}, over weapons {8}");
        t.Add("log.wind_five", "LEAF wind 5s: in-game provider {0}; steps fed {1} (non-zero {2}); last push {3} units/s^2");
        t.Add("log.hand_rig", "LEAF hand rig for {0}: {1}");
        t.Add("log.cape_refused", "LEAF {0} {1}: hand-rig cape refused: {2}");
        t.Add("log.sway_pad", "LEAF shape: padded {0} -> {1} bones before Meitou's gear sway (HangSways / AddSwayColliders); {2} so far");
        t.Add("dump.no_cape", "leaf-dump --pose: no hand-rig cape is live");
        t.Add("dump.pose", "leaf-dump: {0} body pose file(s) (.lpr, for the LEAF Sandbox's PoseFile=): {1}");
        t.Add("log.pose_written", "LEAF {0}: body pose recording, {1} samples -> {2}");
        t.Add("log.cape_five", "LEAF capes 5s: {0} live; steps {1} (+{2}), wind-fed +{3}, on the title +{4}; refused {5}, off {6}; world wind {7}");
        t.Add("log.cape_up", "LEAF {0} {1}: hand-rig cape up: {2} cape bones, {3} grid(s), {4} chain(s), {5} cells / links, {6} mode");
        t.Add("log.cape_grid", "LEAF {0} {1}: grid '{2}' from {3}: feel {4}; spread {5}");
        t.Add("log.spread_bad", "LEAF leaf.json {0}: \"spread\" ignored ({1})");
        t.Add("log.flight_bad", "LEAF leaf.json {0}: \"flight\" ignored ({1})");
        t.Add("log.cape_flight", "LEAF {0} {1}: grid '{2}' flight {3}");
        t.Add("log.cloth_on", "LEAF cloth on: {0}");
        t.Add("log.wasd_link", "LEAF flight link to PZA's WASD & Controller Support: {0} ({1})");
        t.Add("log.cape_settings", "LEAF hand-rig cape settings: {0}: drag {1}, gravity {2}, CapeWind {3}, Inertia {4} ({5} s), LegCollision {6}, thigh radius {7}");
        t.Add("log.cape_rows", "LEAF {0} {1}: hand-rig cape: {2} cloth row(s) mapped by name to a different segment index");
        t.Add("log.cape_inflate", "LEAF {0} {1}: hand-rig cape yoke inflate {2} (logged, not applied)");
        t.Add("log.rate_catchup", "LEAF {0}: step after LOD rate skips takes {1:0.###} s (above MaxDt {2}, within the plugin's rate cap {3})");
        t.Add("log.nonfinite_out", "LEAF {0}: leafcore returned a non-finite cloth matrix: not written");
    }
}
