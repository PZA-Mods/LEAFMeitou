// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The mod's string table. Every user-facing or log string goes through here so ru / zh / ja can be added
// (the PZA localization plan). English is the source and the fallback.
//
// Meitou's [Setting(label, Hint = ...)] takes compile-time constants, so setting labels and hints are the En.* consts below;
// their keys are listed in the table too, so a translator sees them. Translating the Settings page itself waits for W9.
//
// PARTIAL (WP-I, 2026-11-16): each work package keeps its own keys in its own file, Strings.<Area>.cs, so no two sessions edit this one:
//   static partial void AddStates(Table t) { t.Add("state.rule", "LEAF state '{0}': {1} -> {2}"); ... }
// The Add<Area> hooks below are the only names; an unimplemented hook compiles to nothing. Constants for [Setting] attributes go in
// `public static partial class En` in the same file. A key added twice is kept once (the first) and listed in Duplicates (the check fails on it).
// Area keys start with the area's prefix (state., lod., wind., pack., beads., json., rec., ui.) so they never collide with the keys here.
using System.Globalization;

namespace PZA.LEAF.Meitou;

public static partial class Strings
{
    /// <summary>English source strings that must be constants (attribute arguments).</summary>
    public static partial class En
    {
        public const string LivelinessLabel = "Liveliness";
        public const string LivelinessHint = "How lively capes, coats and beads move, from Calm to Dramatic.";
        public const string CapeWindLabel = "Catches wind";
        public const string CapeWindHint = "How strongly the wind moves the cape, compared with the beads (CapeWind).";
        public const string ChestSpringLabel = "Chest spring";
        public const string ChestSpringHint = "A soft spring on the chest of female characters (body and fitted armour).";
        public const string ChestPresetLabel = "Chest preset";
        public const string ChestPresetHint = "Firm, Soft or Loose. Changes apply at once.";
        public const string ChestTuneGroup = "Chest tuning";
        public const string ChestSideLabel = "Sideways sway";
        public const string ChestSideHint = "How much turns and sideways movement sway the chest (0 = vertical only, 0.60 = default). Applies live.";
        public const string ChestTiltLabel = "Tilt vs. slide";
        public const string ChestTiltHint = "Share of chest motion applied as pivot tilt rotation instead of linear shift (0 = slide only, 0.55 = default). Applies live.";
        public const string ChestInLabel = "Front/back depth";
        public const string ChestInHint = "How much forward/back acceleration moves the chest (0 = none, 0.35 = default). Applies live.";
        public const string BackpackTasselsLabel = "Backpack tassels";
        public const string BackpackTasselsHint = "The strap tassels of backpacks swing as cloth. Takes effect when a pack is put on again.";
        public const string HeadTailsLabel = "Head tails (hachigane, bandana, turban)";
        public const string HeadTailsHint = "The free-hanging tails of hat-slot items swing; the band stays put. Heavy headwear never moves.";
        public const string RopesLabel = "Ropes and chains";
        public const string RopesHint = "Shackled wrists, chain gangs, a slaver's lead, a carried captive's tied hands and prisoners tied to a pole, as physics chains and ropes. Needs Meitou 0.25 or newer.";
        public const string MaxRopesLabel = "Most ropes drawn";
        public const string MaxRopesHint = "How many ropes and chains are drawn at once, the nearest to the camera first (4 to 48).";
        public const string FlagsLabel = "Flags on buildings";
        public const string FlagsHint = "Flags you build on walls, roofs and towers move in the wind. Needs a mod with LEAF flags, such as PZA's Flags.";
        public const string MaxFlagsLabel = "Most flags flying";
        public const string MaxFlagsHint = "How many flags are drawn at once, the nearest to the camera first (1 to 48). The others show a bare pole.";
        public const string ClothOverPacksLabel = "Cloth over packs";
        public const string ClothOverPacksHint = "Coats, capes and cloaks ride over a worn backpack instead of sinking into it. On by default.";
        public const string ClothOverWeaponsLabel = "Cloth over weapons";
        public const string ClothOverWeaponsHint = "Coats, capes and cloaks ride over a weapon on the back or hip instead of passing through it. On by default.";
        public const string EnabledLabel = "LEAF physics";
        public const string EnabledHint = "The master switch for all of LEAF's physics (the window's Beads button). Shift+O opens the LEAF window.";
        public const string WindLabel = "Wind";
        public const string WindHint = "How strongly the game's own wind moves beads and cloth, from Off to High.";
        public const string StormLabel = "Storm wind";
        public const string StormHint = "Extra wind in sand and dust storms, where the game's own wind is only a breeze.";
        public const string AutoClothLabel = "Auto-cloth";
        public const string AutoClothHint = "Loose coats, capes and cloaks move as cloth, on anyone. Off: they stay still. Applies to garments put on after the change.";
        public const string NewCapesLabel = "New cape rigs (test)";
        public const string NewCapesHint = "Test, off by default. A new way of rigging four garments: Straw Cape Mino, Nomad Cape, the men's Armoured / Reinforced Poncho (Cartels In Shun) and the Sand Skirt (Sand Armor Set). They hang and move more like cloth. Everything else stays as it is. Load your save again after changing it.";
        public const string ClothMotionLabel = "Cloth motion";
        public const string ClothMotionHint = "Smooth: cloth moves every frame. Stop-motion: cloth moves in steps, like a stop-motion film. Stepped with distance: cloth further from the camera moves in coarser steps. The stepped looks suit pixel-art styles.";
        public const string StopMotionFpsLabel = "Stop-motion steps per second";
        public const string StopMotionFpsHint = "How many times a second the cloth moves when Cloth motion is Stop-motion (4 to 30).";
        public const string CapeSolverLabel = "Cape solver";
        public const string CapeSolverHint = "XPBD (default): Meitou-only aerodynamic cloth solver for hand-rigged capes. Legacy: classic cloth solver (plugin parity).";
        public const string HeroFoldsLabel = "Hero folds (test)";
        public const string HeroFoldsHint = "Long folds down the back of a cape and a wavy hem, like a comic-book hero's. Deeper the faster you run. Works on capes made for LEAF, with the XPBD cape solver.";
        public const string ClothOnLabel = "Cloth on";
        public const string ClothOnHint = "Your characters: cloth moves on your own squad only (the lightest). Everyone nearby: NPCs too, up to the configured character cap nearest the camera at a time, your squad first.";
        public const string MaxSimulatedLabel = "Max simulated characters";
        public const string MaxSimulatedHint = "How many characters nearest the camera get LEAF cloth simulated at once (1 to 64, default 6). Ignored when Uncap simulated cloth is on.";
        public const string SpedUpLabel = "Physics when sped up";
        public const string SpedUpHint = "While the game runs faster, LEAF can stop all its physics (cloth, capes, beads, hair, chest, glutes, tails, ropes, weapon sashes) to save the cost: clothes rest on Kenshi's own look and move again at normal speed. Off above 1x: off at any speed faster than normal. Off above 1.5x (default): off at 2x, 3x and 5x. Off above 2x: off at 3x and 5x. Keep on: always moving.";
        public const string UncapSimulatedLabel = "Uncap simulated cloth";
        public const string UncapSimulatedHint = "Remove the limit on how many characters are simulated at once (off by default). Can be heavy in large towns or battles.";
        public const string GluteLabel = "Glute spring";
        public const string GluteHiversLabel = "Glute spring on Hivers";
        public const string GluteHiversHint = "Include Hive races (Hive Prince, Worker Drone, Soldier Drone, Queen, Fogmen) when Glute spring is on. Off by default. Applies after re-equipping or loading.";
        public const string BellyLabel = "Belly spring";
        public const string BellyHint = "The belly gets a soft spring, the way the chest and glutes do. Automatically scales with Body Sliders / look bulges. Off by default. Applies after re-equipping or loading. Snug tops follow it; plate stays rigid.";
        public const string HairLabel = "Hair physics";
        public const string HairHint = "Long hair, pony tails and braids swing from the head and rest against the head, neck and shoulders; short cuts stay as they are. On (Natural) by default. Applies after re-equipping or loading.";
        public const string HairBeardsLabel = "Beards sway";
        public const string HairBeardsHint = "With hair physics on, beards get a short sway too.";
        public const string HairTuneGroup = "Hair tuning";
        public const string HairCohesionLabel = "Strand cohesion";
        public const string HairCohesionHint = "How strongly neighboring hair strands move together (0 = fully independent, 0.35 = default, 1 = moves as one sheet). Applies live.";
        public const string HairBangsLabel = "Front bangs motion";
        public const string HairBangsHint = "How loose front bangs are compared to the rest of the hair (0 = stiff/pinned, 0.50 = default, 1 = same as back). Applies live.";
        public const string HairDragLabel = "Hair damping";
        public const string HairDragHint = "Air-drag multiplier for hair (1.0 = default; higher settles faster and stays tamer, lower feels floatier). Applies live.";
        public const string HairCurveUpgradeLabel = "Hair curve & sleep upgrade";
        public const string HairCurveUpgradeHint = "Preserves sculpted hair curves while swinging (parallel-transport XPBD) and sleeps idle hair to save CPU. On by default; turn off to compare with the classic solver. Applies live.";
        public const string GluteHint = "The buttocks get a gentle spring, the way the chest does. Off by default. Bouncy: livelier than Loose, still natural. Extra Boing: a much bouncier, more cartoonish wobble. Applies after re-equipping or loading. Snug clothes over the hips follow it; plate stays rigid.";
        public const string AutoTailsLabel = "Auto-tails";
        public const string AutoTailsHint = "Race bodies with a rigid tail get bones for it, so the tail swings. Off by default. Applies after re-equipping or loading.";
        public const string NudeTestLabel = "Bare body (test)";
        public const string BodyPartLabel = "Body part (test)";
        public const string BodyPartHint = "Test: human males get a body part with a gentle spring, shown only when nothing is worn over the crotch. Off by default; the size sets how big. Censored as a pixel block unless Censor is set Off. Also removes the painted briefs. Applies after re-equipping or loading.";
        public const string CensorLabel = "Censor";
        public const string CensorHint = "Pixel block (default): the body part is drawn as a block of pixels that moves with it. Off: shown uncensored. Applies after re-equipping or loading.";
        public const string NudeTestHint = "Test: removes the painted briefs from the human male body. Off by default. Applies after re-equipping or loading.";
        public const string PackSwayLabel = "Pack sway";
        public const string PackSwayHint = "Backpacks swing and bounce as one solid piece, hanging from their straps.";
        public const string LangLabel = "Window language";
        public const string LangHint = "The LEAF window's language: auto follows Meitou's language.";
        public const string WindowGroup = "LEAF window (remembered)";
        public const string TinyLabel = "Small form";
        public const string TinyHint = "The window is shrunk to its small LEAF button (the - button; Shift+O brings it back).";
        public const string XLabel = "Window X";
        public const string YLabel = "Window Y";
        public const string TinyXLabel = "Small button X";
        public const string TinyYLabel = "Small button Y";
        public const string PlaceHint = "Remembered place, as a fraction of the screen. The window sets it when you move it.";
        public const string OpacityLabel = "Small button opacity";
        public const string OpacityHint = "The small LEAF button's opacity (mouse wheel over it).";
    }

    /// <summary>Liveliness levels, in LEAF's order (Settings.h LivelinessName, without Custom).</summary>
    public static readonly string[] LivelinessLevels = ["Calm", "Gentle", "Normal", "Lively", "Dramatic"];

    /// <summary>Keys that two files both added (the first text is kept). The offline check fails when this is not empty. Declared before EnTable:
    /// static fields initialise in text order and Build fills it.</summary>
    public static readonly List<string> Duplicates = [];

    static readonly Dictionary<string, string> EnTable = Build(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["setting.liveliness.label"] = En.LivelinessLabel,
        ["setting.liveliness.hint"] = En.LivelinessHint,
        ["setting.capewind.label"] = En.CapeWindLabel,
        ["setting.capewind.hint"] = En.CapeWindHint,
        ["setting.chestspring.label"] = En.ChestSpringLabel,
        ["setting.chestspring.hint"] = En.ChestSpringHint,
        ["setting.chestpreset.label"] = En.ChestPresetLabel,
        ["setting.chestpreset.hint"] = En.ChestPresetHint,
        ["setting.backpacktassels.label"] = En.BackpackTasselsLabel,
        ["setting.backpacktassels.hint"] = En.BackpackTasselsHint,
        ["setting.headtails.label"] = En.HeadTailsLabel,
        ["setting.headtails.hint"] = En.HeadTailsHint,
        ["setting.ropes.label"] = En.RopesLabel,
        ["setting.ropes.hint"] = En.RopesHint,
        ["setting.max_ropes.label"] = En.MaxRopesLabel,
        ["setting.max_ropes.hint"] = En.MaxRopesHint,
        ["setting.flags.label"] = En.FlagsLabel,
        ["setting.flags.hint"] = En.FlagsHint,
        ["setting.max_flags.label"] = En.MaxFlagsLabel,
        ["setting.max_flags.hint"] = En.MaxFlagsHint,
        ["setting.new_capes.label"] = En.NewCapesLabel,
        ["setting.new_capes.hint"] = En.NewCapesHint,
        ["setting.max_simulated.label"] = En.MaxSimulatedLabel,
        ["setting.max_simulated.hint"] = En.MaxSimulatedHint,
        ["setting.sped_up.label"] = En.SpedUpLabel,
        ["setting.sped_up.hint"] = En.SpedUpHint,
        ["setting.uncap_simulated.label"] = En.UncapSimulatedLabel,
        ["setting.uncap_simulated.hint"] = En.UncapSimulatedHint,
        ["log.sim_cap"] = "LEAF simulation cap: {0}",
        ["log.chest_rig"] = "LEAF chest: rig with {0} bones: L Boob {1}, R Boob {2} under Bip01 Spine2 {3}; up axis {4}, in axis {5} (Spine2 space)",
        ["log.chest_running"] = "LEAF chest spring running on a character (preset {0})",
        ["log.chest_cap"] = "LEAF chest spring cap {0} reached, every spring drawn in the last 2 s: further characters keep a still chest",
        ["log.chest_evict"] = "LEAF chest spring table full ({0}): the one drawn longest ago gives its place (further ones counted in the 5 s line)",
        ["log.chest_refused"] = "LEAF chest spring refused by leafcore: {0}",
        ["log.chest_release"] = "LEAF chest spring released: ragdolled (the bones follow Meitou's own pose until the body stands)",
        ["log.leafjson_pin_bad"] = "LEAF leaf.json {0}: \"pin\" / \"wrap\": {1}",
        ["log.glute_five"] = "LEAF glute 5s: running={0} steps={1} offset max={2} mean={3} (0.10 = 1 cm) under a rigid layer={4} held(paused)={5} released={6} faults={7} non-finite={8} preset={9} {10} anomalies={11} table full: gave place={12} refused={13} kept through active-ragdoll reactions={14} (API {15}); a look gets its glutes when it is rigged (re-equip or load after switching on)",
        ["log.belly_five"] = "LEAF belly 5s: running={0} steps={1} offset max={2} mean={3} (0.10 = 1 cm) under a rigid layer={4} held(paused)={5} released={6} faults={7} non-finite={8} preset={9} {10} anomalies={11} table full: gave place={12} refused={13} bulged-looks={14}",
        ["log.chest_five"] = "LEAF chest 5s: running={0} steps={1} offset max={2} mean={3} caps up={4} side={5} in={6} resets={7} held(paused)={8} released={9} no-chest-rigs={10} faults={11} non-finite={12} capped={13} preset={14} {15} anomalies={16} gave place={17} kept through active-ragdoll reactions={18} (API {19})",
        ["log.sash_spec"] = "LEAF rig: weapon sash on '{0}': {1}, {2} bones, {3} links; follows the weapon's parts {4}; hang {5}",
        ["log.sash_refused"] = "LEAF weapon sash on '{0}': none ({1})",
        ["log.sash_inject"] = "LEAF weapon sash on '{0}': {1} drawn as a skinned part ({2} bones from handle {3}); material {4}",
        ["log.sash_running"] = "LEAF weapon sash running on '{0}': {1} links, hang {2}",
        ["log.sash_on"] = "LEAF weapon sash on '{0}' follows {1}",
        ["log.sash_off"] = "LEAF weapon sash on '{0}': folded away ({1})",
        ["log.sash_five"] = "LEAF sash 5s: wielders={0} steps={1} (+{2}) shown={3} folded={4} chain steps={5} resets={6} capped={7} refused={8} faults={9} rigid={10}",
        ["log.leafjson_sash_bad"] = "LEAF leaf.json {0}: an \"attach_rig\" (weapon sash) item dropped: {1}",
        ["log.loaded"] = "LEAF for Meitou {0} loaded (P1: cloth bones driven by leafcore). Watching for {1}.",
        ["log.p1_on"] = "LEAF on: {0} Harmony patch(es), garments: {1}; tuning and rig params from {2}; cloth clock = shown game time (0 while paused); wind 0 (W6); Liveliness from the Settings page (LeafLive)",
        ["log.patch"] = "  {0}",
        ["log.access_missing"] = "LEAF stays OFF: the game's internals differ from 0.20.1 as read: {0}",
        ["log.patch_missing"] = "LEAF stays OFF: a patch target is missing ({0}); nothing was changed in the game",
        ["log.patch_failed"] = "LEAF stays OFF: patching failed: {0}",
        ["log.off"] = "LEAF turned OFF for this session: {0} (characters keep Meitou's own cloth bones; the game runs on)",
        ["log.exception"] = "LEAF exception in {0}: {1} (#{2})",
        ["log.off_exceptions"] = "{0} exceptions in the patches",
        ["log.fault"] = "LEAF fault on {0}: {1}; LEAF is off for that character (#{2} this session)",
        ["log.off_faults"] = "{0} driver faults",
        ["log.core"] = "leafcore: {0}",
        ["log.core_abi"] = "LEAF stays OFF: leafcore ABI {0}, this mod needs {1}",
        ["log.core_missing"] = "LEAF stays OFF: leafcore (leafcore.dll / libleafcore.so) did not load ({0})",
        ["log.title_clock"] = "LEAF: title screen: the cloth runs on real time there (no game runs; the title draws its own characters)",
        ["log.phase_reset"] = "LEAF: paused: interpolation phase reset to 0, so the drawn pose is the last tick's own (repeatable cloth; characters settle back under 1/30 s)",
        ["log.lrec_written"] = "LEAF {0}: .lrec written: {1} ({2})",
        ["log.lrec_failed"] = "LEAF {0}: .lrec not written: {1}",
        ["log.console"] = "LEAF: console command '{0}' registered",
        ["log.mp"] = "LEAF: multiplayer: joined game; cloth, hair, beads and ropes run on this player's own view (each player sees their own; nothing is sent to the server)",
        ["log.five"] = "LEAF 5s: wearers={0} drivers={1} steps={2} (+{3}) paused={4} (+{5}) held={6} (+{7}) pushes={8} tether={9} lift={10} non-finite={11} resets={12} refused={13} dt-clamps={14} faults={15} off={16} bad-body={17} non-finite-out={18} ms/step={19} max={20} reposes(+{21}) shape-pads={22} short-shape-hits={23} portrait-pads={24} game={25} speed={26} recorded={27} guard-trips={28} exceptions={29} anomalies={31} other-mod-meshes={32} LEAF {30}",
        ["log.palette"] = "LEAF palette: {0} count={1} cloth[{2}] world={3} finite={4}; {5}",
        ["debug.dump"] = "LEAF: write cloth recordings (.lrec)",
        ["dump.need_path"] = "leaf-dump needs an absolute path",
        ["dump.off"] = "LEAF is off: {0}",
        ["dump.write_failed"] = "leaf-dump: cannot write {0}: {1}",
        ["dump.csv"] = "leaf-dump: {0} row(s) of {1} wearer(s) -> {2}",
        ["dump.no_recorder"] = "leaf-dump: no wearer is recording (the first two record from attach)",
        ["dump.lrec"] = "leaf-dump: {0} .lrec file(s): {1}",
        ["dump.f10"] = "LEAF: {0} of {1} recording(s) written to {2}",
        ["log.feel"] = "LEAF feel: Liveliness {0} ({1}): cloth gravity x{2}, drag x{3} (leafcore's reading of LEAF.ini, against Normal); Catches wind {4} (hand capes, not applied yet); generation {5}; live drivers take it on their next step{6}",
        ["log.window"] = "LEAF window '{0}' ready on PZA's Meitou UI {1}: Shift+O opens it",
        ["log.window_failed"] = "LEAF window not available: {0} (the cloth and the Settings page are not affected)",
        ["log.feel_page"] = "LEAF settings ({0}): physics {1}, wind {2}, storm wind {3}, auto-cloth {4}, pack sway {5}, cloth over weapons {9}, cloth over packs {10}; live drivers: {6} ({7} re-read(s) so far); ini: {8}",
        ["log.feel_fail"] = "LEAF feel: the live ini could not be read for {0} ({1}): its Liveliness factors are used",
        ["log.feel_ini"] = "LEAF: could not write {0} (Win32 error {1})",
        ["log.settings"] = "settings: Liveliness={0} CapeWind={1}",
        ["log.scan"] = "poncho scan (tick {0}): {1} wearer(s) of {2} among {3} live character(s); Liveliness={4} CapeWind={5}",
        ["log.wearer"] = "  wearer '{0}' slot={1} field={2} mesh={3}",
        ["log.more"] = "  ... {0} more wearer(s) not listed",
        ["log.unnamed"] = "(unnamed)",
        ["log.noslot"] = "none",
        ["log.scan_error"] = "poncho scan failed: {0}",
    });

    /// <summary>What an area file adds its English keys through.</summary>
    public sealed class Table(Dictionary<string, string> into)
    {
        public void Add(string key, string text) { if (!into.TryAdd(key, text)) Duplicates.Add(key); }
    }

    // One hook per work package (checklist 2026-11-16, section 3.1). Implement yours in Strings.<Area>.cs.
    static partial void AddStates(Table t);   // WP-B: Strings.States.cs (state rules, LOD, safety)
    static partial void AddWind(Table t);     // WP-C: Strings.Wind.cs
    static partial void AddRig(Table t);      // WP-A: Strings.Rig.cs (rig, decide, driver)
    static partial void AddPack(Table t);     // WP-E: Strings.Pack.cs
    static partial void AddBeads(Table t);    // WP-F: Strings.Beads.cs
    static partial void AddJson(Table t);     // WP-H: Strings.Json.cs
    static partial void AddRecorder(Table t); // WP-J: Strings.Recorder.cs
    static partial void AddUi(Table t);       // WP-I: Strings.Ui.cs (the LEAF window)
    static partial void AddCore(Table t);     // WP-0: Strings.Core.cs (leafcore ABI 3 messages)

    static Dictionary<string, string> Build(Dictionary<string, string> table)
    {
        var t = new Table(table);
        AddStates(t); AddWind(t); AddRig(t); AddPack(t); AddBeads(t); AddJson(t); AddRecorder(t); AddUi(t); AddCore(t);
        return table;
    }

    /// <summary>Every English key (the offline check and the translation check read it).</summary>
    public static IReadOnlyDictionary<string, string> English => EnTable;

    // Filled when translations land; a missing key falls back to English.
    static readonly Dictionary<string, Dictionary<string, string>> Tables = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = EnTable,
    };

    /// <summary>Two-letter language in use; English until W9 wires the game's language.</summary>
    public static string Language { get; set; } = "en";

    public static string Get(string key)
    {
        if (Tables.TryGetValue(Language, out var table) && table.TryGetValue(key, out var text)) return text;
        return EnTable.TryGetValue(key, out var en) ? en : key;
    }

    public static string Format(string key, params object?[] args) =>
        string.Format(CultureInfo.InvariantCulture, Get(key), args);
}
