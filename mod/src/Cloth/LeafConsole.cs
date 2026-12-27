// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The `leaf` console command (multiplayer admin pass, 2026-12-13; the user: "all multiplayer mods need to have admin console commands with
// documentation"). LEAF is display-only: it keeps no world state and sends nothing to the server, so it has only the read-only
// subcommands, which anyone may run, in single player, on a listen host and on a joined player's replica alike:
//   leaf help     the subcommands and where to read more
//   leaf status   version, on / off, the session (single player or a joined game), the clock, and the rigs, drivers, steps and faults
//   leaf sash     developer: the weapon sash debug overlay on / off, on this player's own screen
// No on / off / reset / reload for admins: there is nothing world-side to switch or clear (the mod's own settings page switches LEAF for the
// player who changes it). Registered beside leaf-dump on Meitou's dev console (HostPatches.Register).
using System.Globalization;
using System.Text;
using PZA.LEAF.Meitou.Beads;
using PZA.LEAF.Meitou.Patches;
using PZA.LEAF.Meitou.Ropes;

namespace PZA.LEAF.Meitou.Cloth;

public static class LeafConsole
{
    public const string Name = "leaf";
    public const string Usage = "leaf help | leaf status | leaf sash";
    public const string Help = "LEAF for Meitou: 'leaf status' shows LEAF's version, session, clock and its rigs, drivers, steps and faults; 'leaf sash' switches the developer's weapon sash overlay on your own screen; 'leaf help' lists the subcommands. None touches the world and anyone may run them.";

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Run(IReadOnlyList<string> args)
    {
        string sub = args.Count > 0 ? args[0].Trim().ToLowerInvariant() : "help";
        try
        {
            return sub switch
            {
                "status" => Status(),
                "sash" => Sash(),
                "help" or "?" or "" => HelpText(),
                "on" or "off" or "reset" or "reload" => $"leaf {sub}: LEAF is display-only (cloth, hair, beads and ropes on each player's own screen); it has no world state to switch or clear. Each player switches it on Meitou's Settings > Mods > LEAF.",
                _ => $"leaf: unknown subcommand '{sub}'. " + HelpText(),
            };
        }
        catch (Exception e) { Leaf.Exception("leaf console", e); return "leaf: " + e.GetType().Name + ": " + e.Message; }
    }

    static string Sash()
    {
        if (!SashDebugOverlay.Available) return "leaf sash: the overlay is not available here (see the log's 'sash debug overlay' line)";
        Ui.LeafHotkey.AskSashDebug();
        return "leaf sash: switching the weapon sash debug overlay " + (SashDebugOverlay.Enabled ? "off" : "on");
    }

    public static string HelpText() =>
        "LEAF for Meitou console commands (display-only mod: read-only, anyone may run them, nothing is sent to a server)\n" +
        "  leaf help     this list\n" +
        "  leaf status   version, on / off, session (single player or joined game), clock, rigs, drivers, steps and faults\n" +
        "  leaf sash     weapon sash debug overlay on / off, on your own screen (developer tool)\n" +
        "  leaf-dump     write the cloth bones to a file (developer tool; 'help leaf-dump')\n" +
        "No admin subcommands: LEAF keeps no world state. More: the README's Admin commands section, and the ? page of the LEAF window.";

    public static string Status()
    {
        var b = new StringBuilder();
        string session = HostPatches.Joined ? "joined game (this player's own view)" : ClothClock.OnTitle ? "title screen" : ClothClock.Fed ? "single player / host world" : "no game yet";
        b.Append($"LEAF for Meitou {Leaf.ModVersion}: {(Leaf.On ? "on" : "OFF")}; session: {session}; clock tick {ClothClock.Tick}, {ClothClock.GameSeconds.ToString("0.0", Inv)} s, ")
         .Append(ClothClock.Paused ? "paused" : "speed " + ClothClock.Speed.ToString("0.##", Inv) + "x").Append(SpeedCut.Off ? " (physics off while sped up)" : "").Append('\n');
        b.Append($"rigs: {RigPatches.Builds} looks rigged, {RigPatches.ExtBuilds} with LEAF bones, {RigPatches.Reposes} reposes\n");
        var cloth = ClothTable.All().ToList();
        var t = Report.Cloth.Totals(cloth.Select(c => c.Book));
        b.Append($"cloth: {cloth.Count} drivers ({ClothChar.Live} live, {cloth.Count(c => c.Off)} off), {t[0]} steps, {t[7]} faults, {t[5]} non-finite\n");
        b.Append($"capes: {CapeChar.Live} live, {Interlocked.Read(ref CapeChar.TotalSteps)} steps\n");
        b.Append($"hair: {HairChar.Live} live, {HairChar.Steps} steps, {HairChar.Faults} faults\n");
        b.Append($"beads: {BeadChar.Live} live, {BeadChar.Steps} steps, {BeadChar.Faults} faults\n");
        b.Append($"springs: chest {ChestChar.All().Count()} ({ChestChar.Faults} faults), glutes {GluteChar.All().Count()} ({GluteChar.Faults} faults), body part {PartChar.Live} ({PartChar.Faults} faults)\n");
        b.Append($"ropes: {RopeGame.LiveCount} live, {RopeGame.Frames} frames, {RopeGame.DrawErrors} draw errors");
        return b.ToString();
    }
}
