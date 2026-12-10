// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Physics while sped up (2026-12-07, a player: "it chugs at any increased speed"; the user: "not a bad idea. I'd originally had it capped
// to 1.5x game speed since rendering vertexes at 5x sucks"). Settings > Mods > LEAF "Physics when sped up": Keep on / Off above 1x /
// Off above 1.5x (default) / Off above 2x. Before this, the cape cloth's 1.5x cap (ClothSpeedCap) only slowed the motion: every driver still stepped and
// wrote its bones each frame, the XPBD poncho ran the whole game time (more substeps at 5x), hair took more substeps, chest and glutes the
// raw clock. While off: cloth, capes, beads, hair and weapon sashes get the gate's Hide (no step, no bone writes: the rig's own rest, the
// look Kenshi draws), chest / glute springs, auto-tails and body chains are let go (rebuilt at rest when it comes back), ropes follow their
// ends with no time passing (one constraint sweep, no velocity). Coming back at 1x: the gate's back-from-hide reset, fresh springs, ropes
// already at rest, so nothing snaps.
namespace PZA.LEAF.Meitou.Cloth;

public static class SpeedCut
{
    public const string KeepOn = "Keep on", Above1 = "Off above 1x", Above15 = "Off above 1.5x", Above2 = "Off above 2x";
    public static readonly string[] Modes = [KeepOn, Above1, Above15, Above2];   // Above1: the user, 2026-12-07 ("just have it Off above 1x"), 0.6.10

    static volatile string s_mode = Above15;
    static volatile bool s_off;
    public static long Transitions, OffFrames;
    public static string Mode => s_mode;
    /// <summary>Physics are off this frame (set once a frame on the render thread before the pose workers; they only read it).</summary>
    public static bool Off => s_off;

    /// <summary>From the Settings page: an unknown value is the default.</summary>
    public static void Set(string? mode) => s_mode = mode is KeepOn or Above1 or Above15 or Above2 ? mode : Above15;

    /// <summary>The rule: off when the game runs faster than the mode's threshold. Paused, a bad speed (NaN, negative) or Keep on: on.
    /// Pure: the fuzz target speed.cut checks it.</summary>
    public static bool Cut(string? mode, double speed, bool paused)
    {
        if (paused || !double.IsFinite(speed) || speed <= 0) return false;
        return mode switch
        {
            Above1 => speed > 1.0 + 1e-6,
            Above15 => speed > 1.5 + 1e-6,
            Above2 => speed > 2.0 + 1e-6,
            _ => false,
        };
    }

    /// <summary>The host tick (ClothClock.Update): this frame's answer; a change is logged (rate-limited) and counted.</summary>
    public static void Update(double speed, bool paused)
    {
        bool off = Cut(s_mode, speed, paused);
        if (off) OffFrames++;
        if (off == s_off) return;
        s_off = off;
        Transitions++;
        Leaf.LogRule(off ? "speed cut off" : "speed cut on", off
            ? $"LEAF physics off while sped up ({speed:0.#}x, setting '{s_mode}'): clothes rest on Kenshi's own look; back at 1x they move again (further changes counted)"
            : $"LEAF physics back on ({speed:0.#}x)");
    }

    /// <summary>Offline checks: back to on.</summary>
    public static void ResetForCheck() { s_off = false; s_mode = Above15; }
}
