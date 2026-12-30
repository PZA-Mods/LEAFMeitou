// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The Settings > Mods page group (MeitouClient docs/modding.md "Settings"). The page sets these on the interface thread, outside the tick;
// the tick system copies them in its Inputs step (serial) and never reads them elsewhere.
using Meitou.Modding;

namespace PZA.LEAF.Meitou;

public sealed class LeafSettings
{
    /// <summary>LEAF's one feel setting (LEAF.ini Liveliness 1..5); "Normal" is the plugin's default (level 3).</summary>
    [Setting(Strings.En.LivelinessLabel, Hint = Strings.En.LivelinessHint, Options = ["Calm", "Gentle", "Normal", "Lively", "Dramatic"])]
    public string Liveliness { get; set; } = "Normal";

    /// <summary>The cape's wind response relative to the beads (LEAF.ini CapeWind, 0..6, default 2.5).</summary>
    [Setting(Strings.En.CapeWindLabel, Hint = Strings.En.CapeWindHint, Min = 0, Max = 6, Step = 0.1)]
    public float CapeWind { get; set; } = 2.5f;

    /// <summary>Who gets cloth physics (2026-11-30, a player asked for NPC cloth; the user: "Yes, in this update"): "Your characters" = the
    /// plugin's rule (Lod.PlayersOnly, the default), "Everyone nearby" = every wearer of LEAF cloth among the 6 nearest the camera
    /// (ClothCandidates.MaxChars), the player's squad counted as nearer. Applies within a few seconds (the candidate scan).</summary>
    [Setting(Strings.En.ClothOnLabel, Hint = Strings.En.ClothOnHint, Options = ["Your characters", "Everyone nearby"])]
    public string ClothOn { get; set; } = "Your characters";

    /// <summary>Configurable cap on how many characters nearest the camera are simulated at once (1..64, default 6). Ignored when UncapSimulated is on.</summary>
    [Setting(Strings.En.MaxSimulatedLabel, Hint = Strings.En.MaxSimulatedHint, Min = 1, Max = 64, Step = 1)]
    public float MaxSimulatedChars { get; set; } = 6f;

    /// <summary>Remove the cap on how many characters are simulated at once (off by default).</summary>
    [Setting(Strings.En.UncapSimulatedLabel, Hint = Strings.En.UncapSimulatedHint)]
    public bool UncapSimulated { get; set; } = false;

    /// <summary>Physics while the game is sped up (2026-12-07, SpeedCut): Keep on, Off above 1x (0.6.10), Off above 1.5x (default: the user's old 1.5x cap, now
    /// saving the cost too), Off above 2x. Covers cloth, capes, beads, hair, chest, glutes, tails, body chains, ropes and weapon sashes.</summary>
    [Setting(Strings.En.SpedUpLabel, Hint = Strings.En.SpedUpHint, Options = ["Keep on", "Off above 1x", "Off above 1.5x", "Off above 2x"])]
    public string PhysicsWhenSpedUp { get; set; } = "Off above 1.5x";

    /// <summary>The chest spring on female characters (LEAF.ini ChestSpring, default on).</summary>
    [Setting(Strings.En.ChestSpringLabel, Hint = Strings.En.ChestSpringHint)]
    public bool ChestSpring { get; set; } = true;

    /// <summary>The chest spring's preset (the RE_Kenshi LEAF window's Packs tab: Chest firm / soft / bouncy). Default Soft (LEAF 05df3ea).</summary>
    [Setting(Strings.En.ChestPresetLabel, Hint = Strings.En.ChestPresetHint, Options = ["Firm", "Soft", "Loose"])]
    public string ChestPreset { get; set; } = "Soft";

    [Setting(Strings.En.ChestSideLabel, Hint = Strings.En.ChestSideHint, Min = 0.0, Max = 1.5, Step = 0.05, SubGroup = Strings.En.ChestTuneGroup)]
    public float ChestSide { get; set; } = 0.60f;

    [Setting(Strings.En.ChestTiltLabel, Hint = Strings.En.ChestTiltHint, Min = 0.0, Max = 1.0, Step = 0.05, SubGroup = Strings.En.ChestTuneGroup)]
    public float ChestTilt { get; set; } = 0.55f;

    [Setting(Strings.En.ChestInLabel, Hint = Strings.En.ChestInHint, Min = 0.0, Max = 1.0, Step = 0.05, SubGroup = Strings.En.ChestTuneGroup)]
    public float ChestIn { get; set; } = 0.35f;

    /// <summary>The glute spring (LEAF adds two bones to a copy of the body). Default Natural (user 2026-12-05: "make LEAF hair on by default")
    /// until the user has seen it in game. Applies to looks built after the change (re-equip, or load).</summary>
    [Setting(Strings.En.GluteLabel, Hint = Strings.En.GluteHint, Options = ["Off", "Firm", "Soft", "Loose", "Bouncy", "Extra Boing"])]
    public string GluteSpring { get; set; } = "Off";

    /// <summary>Opt-in for Hive races on the glute spring. Off by default (user 2026-12-18: Hiver Princes should not bounce by default).</summary>
    [Setting(Strings.En.GluteHiversLabel, Hint = Strings.En.GluteHiversHint)]
    public bool GluteHivers { get; set; } = false;

    /// <summary>The belly spring (LEAF adds one bone to a copy of the body; scales automatically with Body Sliders / LookBulges).</summary>
    [Setting(Strings.En.BellyLabel, Hint = Strings.En.BellyHint, Options = ["Off", "Firm", "Soft", "Loose", "Bouncy", "Extra Boing"])]
    public string BellySpring { get; set; } = "Off";

    /// <summary>LEAF Hair (2026-12-04): long hair, pony tails, braids and beards get strand bones of their own and move (HairRig). Default Natural (user 2026-12-05: "make LEAF hair on by default")
    /// until the user has seen it in game. Applies to looks built after the change (re-equip, or load).</summary>
    [Setting(Strings.En.HairLabel, Hint = Strings.En.HairHint, Options = ["Off", "Subtle", "Natural", "Lively"])]
    public string HairPhysics { get; set; } = "Natural";

    /// <summary>LEAF Hair on beards too (a short sway only).</summary>
    [Setting(Strings.En.HairBeardsLabel, Hint = Strings.En.HairBeardsHint)]
    public bool HairBeards { get; set; } = true;

    [Setting(Strings.En.HairCohesionLabel, Hint = Strings.En.HairCohesionHint, Min = 0.0, Max = 1.0, Step = 0.05, SubGroup = Strings.En.HairTuneGroup)]
    public float HairCohesion { get; set; } = 0.35f;

    [Setting(Strings.En.HairBangsLabel, Hint = Strings.En.HairBangsHint, Min = 0.0, Max = 1.0, Step = 0.05, SubGroup = Strings.En.HairTuneGroup)]
    public float HairBangs { get; set; } = 0.50f;

    [Setting(Strings.En.HairDragLabel, Hint = Strings.En.HairDragHint, Min = 0.5, Max = 2.0, Step = 0.05, SubGroup = Strings.En.HairTuneGroup)]
    public float HairDrag { get; set; } = 1.0f;

    [Setting(Strings.En.HairCurveUpgradeLabel, Hint = Strings.En.HairCurveUpgradeHint, SubGroup = Strings.En.HairTuneGroup)]
    public bool HairCurveUpgrade { get; set; } = true;

    /// <summary>Auto-tails: a race body's rigid tail found by its shape gets bones of its own and swings (the body-chains "tail" spring). Default
    /// Off. A body's own Sway_ chains or a leaf.json "chains" rule win. Applies to looks built after the change.</summary>
    [Setting(Strings.En.AutoTailsLabel, Hint = Strings.En.AutoTailsHint)]
    public bool AutoTails { get; set; }

    /// <summary>Test setting (body part, step 1): the painted briefs of the human male body are taken off its copy (NudeBody.cs). Default Off. Applies to looks built after the change.</summary>
    [Setting(Strings.En.NudeTestLabel, Hint = Strings.En.NudeTestHint)]
    public bool NudeTest { get; set; }

    /// <summary>Test setting (body part, step 2): a physics body part on the human male, with nothing worn over the crotch (BodyPart.cs).
    /// Default Off. Implies the bare body. Applies to looks built after the change.</summary>
    [Setting(Strings.En.BodyPartLabel, Hint = Strings.En.BodyPartHint, Options = ["Off", "Small", "Medium", "Large"])]
    public string BodyPart { get; set; } = "Off";

    /// <summary>Censor for the body part (user 2026-12-12, "like Rust"): Pixel block (default) draws the part as a block of pixels that moves
    /// with it; the part shows uncensored only once the player sets this Off. Applies to looks built after the change.</summary>
    [Setting(Strings.En.CensorLabel, Hint = Strings.En.CensorHint, Options = ["Pixel block", "Off"])]
    public string Censor { get; set; } = "Pixel block";

    /// <summary>Backpack strap tassels as cloth (the plugin's PackStraps). Applies to looks built after the change (re-equip the pack).</summary>
    [Setting(Strings.En.BackpackTasselsLabel, Hint = Strings.En.BackpackTasselsHint)]
    public bool BackpackTassels { get; set; } = true;

    /// <summary>Head tails as cloth (the plugin's HeadTails, LEAF.ini HeadTails=0 also turns it off): hat-slot tails swing, the band stays put.
    /// Applied like BackpackTassels (HostPatches FillPrefix -> Garments.HeadTails, W4).</summary>
    [Setting(Strings.En.HeadTailsLabel, Hint = Strings.En.HeadTailsHint)]
    public bool HeadTails { get; set; } = true;

    /// <summary>Ropes and chains between characters (2026-12-04, Ropes\RopeGame): on by default; off draws none and drops every live rope.
    /// Applied in the ropes' own draw-list hook, at once.</summary>
    [Setting(Strings.En.RopesLabel, Hint = Strings.En.RopesHint)]
    public bool Ropes { get; set; } = true;

    /// <summary>The rope cap (RopeRuleParams.MaxRopes): the nearest to the camera first, 4..48, default 24.</summary>
    [Setting(Strings.En.MaxRopesLabel, Hint = Strings.En.MaxRopesHint, Min = 4, Max = 48, Step = 1)]
    public float MaxRopes { get; set; } = 24f;

    /// <summary>Flags on buildings (2026-12-23, Flags\FlagGame): on by default; off draws the bare poles. Applied at once.</summary>
    [Setting(Strings.En.FlagsLabel, Hint = Strings.En.FlagsHint)]
    public bool Flags { get; set; } = true;

    /// <summary>The flag cap (FlagRules.Cap): the nearest to the camera first, 1..48, default 16.</summary>
    [Setting(Strings.En.MaxFlagsLabel, Hint = Strings.En.MaxFlagsHint, Min = 1, Max = 48, Step = 1)]
    public float MaxFlags { get; set; } = 16f;

    // ---- WP-I (2026-11-16): the LEAF window's simple layer, also on the page. The window's own values (sliders, feels, presets) go to the
    // mod's LEAF.ini, the advanced layer (LeafLive). Read by other packages through LeafLive.Current (never from here on a worker thread).

    /// <summary>Coats, capes and cloaks ride over a worn backpack (the plugin's ClothOverPacks, LEAF d6c2bac, default on; the user, 2026-11-17:
    /// "Yes on by default and of course toggleable"). The window's Coats page button. W4's pack colliders read LeafLive.Current.Backpack.</summary>
    [Setting(Strings.En.ClothOverPacksLabel, Hint = Strings.En.ClothOverPacksHint)]
    public bool ClothOverPacks { get; set; } = true;

    /// <summary>Coats, capes and cloaks ride over a weapon on the back or hip (the plugin's ClothOverWeapons, default on). The window's Coats page
    /// button. W4's weapon colliders read LeafLive.Current.Weapons.</summary>
    [Setting(Strings.En.ClothOverWeaponsLabel, Hint = Strings.En.ClothOverWeaponsHint)]
    public bool ClothOverWeapons { get; set; } = true;

    /// <summary>LEAF's master switch (LEAF.ini Enabled; the window's "Beads: ON"). Off: no LEAF physics (WP-B's gate honours it).</summary>
    [Setting(Strings.En.EnabledLabel, Hint = Strings.En.EnabledHint)]
    public bool Enabled { get; set; } = true;

    /// <summary>The wind preset (LEAF.ini Wind 0..3; the plugin's default Normal). Applied by the wind package (WP-C).</summary>
    [Setting(Strings.En.WindLabel, Hint = Strings.En.WindHint, Options = ["Off", "Low", "Normal", "High"])]
    public string Wind { get; set; } = "Normal";

    /// <summary>Storm wind (LEAF.ini StormBoost; default on). Applied by the wind package (WP-C).</summary>
    [Setting(Strings.En.StormLabel, Hint = Strings.En.StormHint)]
    public bool StormWind { get; set; } = true;

    /// <summary>Auto-cloth for coats, capes and cloaks (LEAF.ini AutoClothRoute bones / off; the Coats page's On / Off).</summary>
    [Setting(Strings.En.AutoClothLabel, Hint = Strings.En.AutoClothHint)]
    public bool AutoCloth { get; set; } = true;

    /// <summary>New cape rigs (2026-12-24, a test, off by default): the garments LEAF's leaf.json names with "drape" (Straw Cape Mino, Nomad Cape,
    /// the men's Armoured / Reinforced Poncho) get the drape recipe instead of today's rig. Read when a look is built (Garments.NewCapes); a
    /// worn look is not rebuilt: Meitou keeps it by appearance, so the player loads a save or puts the garment on again.</summary>
    [Setting(Strings.En.NewCapesLabel, Hint = Strings.En.NewCapesHint)]
    public bool NewCapes { get; set; } = false;

    /// <summary>Pack sway (LEAF.ini PackSway; the Packs page's On / Off). Applied by the pack package (WP-E).</summary>
    [Setting(Strings.En.PackSwayLabel, Hint = Strings.En.PackSwayHint)]
    public bool PackSway { get; set; } = true;

    /// <summary>How cloth moves (the user, 2026-11-23 / 11-27: the stepped look is "a nice looking bug that could be a toggleable feature"):
    /// Smooth (default) every drawn frame; Stop-motion in beats of game time at any distance; Stepped with distance = the look before the fix
    /// (the plugin's 30 / 15 Hz LOD frame skipping, stronger further out). PZA's Post-FX pixel looks can switch it later.</summary>
    [Setting(Strings.En.ClothMotionLabel, Hint = Strings.En.ClothMotionHint, Options = ["Smooth", "Stop-motion", "Stepped with distance"])]
    public string ClothMotion { get; set; } = "Smooth";

    /// <summary>Stop-motion's beats per game second (4..30, default 12).</summary>
    [Setting(Strings.En.StopMotionFpsLabel, Hint = Strings.En.StopMotionFpsHint, Min = 4, Max = 30, Step = 1)]
    public float StopMotionFps { get; set; } = 12f;

    /// <summary>Hand-rigged cape cloth solver (ABI 26 A/B toggle): XPBD (XpbdCloth, default) or Legacy (GridCloth).</summary>
    [Setting(Strings.En.CapeSolverLabel, Hint = Strings.En.CapeSolverHint, Options = ["XPBD", "Legacy"])]
    public string CapeSolver { get; set; } = "XPBD";

    /// <summary>Hero folds (the user, 2026-12-26: a comic-book cape's furls "as an extra setting"): Off (default), Soft, Heroic. Live.</summary>
    [Setting(Strings.En.HeroFoldsLabel, Hint = Strings.En.HeroFoldsHint, Options = ["Off", "Soft", "Heroic"])]
    public string HeroFolds { get; set; } = "Off";

    /// <summary>The window's language: Meitou's own ("auto") or one of LEAF's four.</summary>
    [Setting(Strings.En.LangLabel, Hint = Strings.En.LangHint, Options = ["auto", "en", "ru", "zh", "ja"])]
    public string Language { get; set; } = "auto";

    // ---- the window's remembered state (PZA UI rules 5, 6): written by the window, shown in their own fold

    [Setting(Strings.En.TinyLabel, Hint = Strings.En.TinyHint, SubGroup = Strings.En.WindowGroup)]
    public bool Tiny { get; set; }

    [Setting(Strings.En.XLabel, Hint = Strings.En.PlaceHint, Min = -1, Max = 1, Step = 0.001, SubGroup = Strings.En.WindowGroup)]
    public double WindowPlaceX { get; set; }

    [Setting(Strings.En.YLabel, Hint = Strings.En.PlaceHint, Min = -1, Max = 1, Step = 0.001, SubGroup = Strings.En.WindowGroup)]
    public double WindowPlaceY { get; set; }

    /// <summary>The small LEAF button's top-left (fractions of the screen); the plugin's default spot is top-left.</summary>
    [Setting(Strings.En.TinyXLabel, Hint = Strings.En.PlaceHint, Min = 0, Max = 1, Step = 0.001, SubGroup = Strings.En.WindowGroup)]
    public double TinyPlaceX { get; set; } = 0.0125;

    [Setting(Strings.En.TinyYLabel, Hint = Strings.En.PlaceHint, Min = 0, Max = 1, Step = 0.001, SubGroup = Strings.En.WindowGroup)]
    public double TinyPlaceY { get; set; } = 0.056;

    [Setting(Strings.En.OpacityLabel, Hint = Strings.En.OpacityHint, Min = 0.35, Max = 1, Step = 0.05, SubGroup = Strings.En.WindowGroup)]
    public double TinyOpacity { get; set; } = 1;
}
