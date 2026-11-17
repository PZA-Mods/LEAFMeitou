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

    /// <summary>The chest spring on female characters (LEAF.ini ChestSpring, default on).</summary>
    [Setting(Strings.En.ChestSpringLabel, Hint = Strings.En.ChestSpringHint)]
    public bool ChestSpring { get; set; } = true;

    /// <summary>The chest spring's preset (the RE_Kenshi LEAF window's Packs tab: Chest firm / soft / bouncy). Default Soft (LEAF 05df3ea).</summary>
    [Setting(Strings.En.ChestPresetLabel, Hint = Strings.En.ChestPresetHint, Options = ["Firm", "Soft", "Loose"])]
    public string ChestPreset { get; set; } = "Soft";

    /// <summary>Backpack strap tassels as cloth (the plugin's PackStraps). Applies to looks built after the change (re-equip the pack).</summary>
    [Setting(Strings.En.BackpackTasselsLabel, Hint = Strings.En.BackpackTasselsHint)]
    public bool BackpackTassels { get; set; } = true;

    /// <summary>Head tails as cloth (the plugin's HeadTails, LEAF.ini HeadTails=0 also turns it off): hat-slot tails swing, the band stays put.
    /// Applied like BackpackTassels (HostPatches FillPrefix -> Garments.HeadTails, W4).</summary>
    [Setting(Strings.En.HeadTailsLabel, Hint = Strings.En.HeadTailsHint)]
    public bool HeadTails { get; set; } = true;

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

    /// <summary>Pack sway (LEAF.ini PackSway; the Packs page's On / Off). Applied by the pack package (WP-E).</summary>
    [Setting(Strings.En.PackSwayLabel, Hint = Strings.En.PackSwayHint)]
    public bool PackSway { get; set; } = true;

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
