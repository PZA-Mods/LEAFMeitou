// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The LEAF window's texts: the plugin's own (LeafUiText.Plugin.cs, generated, the same keys as LEAF's lang files) and the Meitou-only ones
// below (meitou.*, translated in lang/meitou.{code}.txt). Through PZA's Meitou UI's PzaStrings: Meitou's language or the page's choice;
// a missing line shows English. Log lines stay English (Strings.cs).
using PZA.MeitouUi;

namespace PZA.LEAF.Meitou.Ui;

public static partial class LeafUiText
{
    static readonly (string Key, string En)[] MeitouOnly =
    [
        // the user, 2026-11-16: the full name, in every language (a product name)
        ("meitou.win.title", "LEAF - Loose Ends Attachment Framework"),
        ("meitou.tab.help", "?"),
        ("meitou.help.main", "MAIN PAGE\nLiveliness: one setting for how lively everything moves, from Calm to Dramatic.\nWind: how strongly the game's own wind moves beads and capes, from Off to High.\nStorm wind: extra wind in sand and dust storms, where the game's own wind is only a breeze.\nBeads: the master switch for all of LEAF's physics.\nReload ini: reads LEAF.ini again after you edit it by hand (the RE_Kenshi LEAF's own LEAF.ini if it is installed, then this mod's LEAF.ini on top)."),
        ("meitou.help.spedup", "PHYSICS WHEN SPED UP (Settings > Mods > LEAF)\nWhile the game runs faster, LEAF stops all its physics (cloth, capes, beads, hair, chest, glutes, tails, ropes, weapon sashes) and the cost with it: clothes rest on Kenshi's own look, ropes hang still, and everything moves again at normal speed. Off above 1x: off at any speed faster than normal. Off above 1.5x (default): off at 2x, 3x and 5x. Off above 2x: off at 3x and 5x. Keep on: always moving."),
        ("meitou.help.newcapes", "NEW CAPE RIGS (Meitou's Settings > Mods > LEAF)\nA test, off by default. On: the Straw Cape Mino, the Nomad Cape, the men's Armoured / Reinforced Poncho (Cartels In Shun) and the Sand Skirt (Sand Armor Set) use LEAF's new rig: they hang and move more like cloth. Everything else stays as it is. Load your save again after changing it."),
        ("meitou.help.clothon", "CLOTH ON (Meitou's Settings > Mods > LEAF)\nYour characters: cloth moves on your own squad only, the lightest choice and the default. Everyone nearby: NPCs' coats and capes move too, but at most the 6 wearers nearest the camera at a time, your squad first, so the cost stays bounded."),
        ("meitou.help.tips", "HANDY\nHover any button to see what it does. Shift+O opens or closes this window (not while you type in a text box). The - button shrinks the window to a small LEAF button: drag it to move it, mouse wheel over it changes its opacity, click it or press Shift+O to bring the full window back. Everything you change here is saved: the switches also on Meitou's Settings > Mods page, the rest in this mod's LEAF.ini."),
        ("meitou.cape.wait", "Saved now; used by hand-rigged capes, which Meitou does not have yet."),
        ("meitou.help.colliders", "CLOTH OVER PACKS AND WEAPONS\nCoats, capes and cloaks ride over a worn backpack and over a weapon on the back or hip: both are on by default on Meitou. The Cloth over packs and Cloth over weapons buttons on this page, or Meitou's Settings > Mods page, switch either off."),
        ("meitou.packs.wait", "Saved now; the bag's own swing comes in a later LEAF for Meitou."),
        ("meitou.wind.wait", "Saved now; Meitou's wind reaches the cloth in a later LEAF for Meitou."),
        ("meitou.mp", "Not available in multiplayer (joined game)."),
        ("meitou.help.mp", "MULTIPLAYER\nIn a joined game, cloth, hair, beads and ropes move on your own screen; each player sees their own, and nothing is sent to the server. Every player needs the same LEAF files.\n\nCONSOLE COMMANDS (anyone, read-only)\nleaf status: LEAF's version, the session, the clock, and the rigs, drivers, steps and faults.\nleaf help: the list of commands.\nLEAF has no admin commands: it keeps nothing in the world to switch or clear."),
        ("meitou.moving.off", "{1}: {2} - LEAF is off for it ({3})"),
        ("meitou.moving.tassels", "{1}: {2} - strap tassels, swing {3}"),
        ("meitou.moving.chest", "{1}: chest spring ({2})"),
    ];

    /// <summary>The window's string table (English compiled in). Lazy: the two arrays live in two partial files, whose static initialisers
    /// run in no defined order.</summary>
    public static PzaStrings S => s_s ??= new([.. Plugin, .. MeitouOnly]);
    static PzaStrings? s_s;

    public static string T(string key) => S.T(key);
    public static string TF(string key, params string[] args) => S.TF(key, args);

    /// <summary>Picks the language and loads lang/{code}.txt (the plugin's file, unchanged) and lang/meitou.{code}.txt. Returns the log lines.</summary>
    public static List<string> Init(string folder, string gameLanguage, string setting) =>
        S.Init(folder, gameLanguage, setting, "lang/{code}.txt", "lang/meitou.{code}.txt");

    /// <summary>Every key (the offline check: each is present in English, the translation check reads the files).</summary>
    public static IEnumerable<string> Keys => Plugin.Select(p => p.Key).Concat(MeitouOnly.Select(m => m.Key));
}
