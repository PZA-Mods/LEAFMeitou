// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The cloth's clock: the GAME time the frame shows, read on the render thread just before the characters are posed (the draw list's fill,
// GameHost.FillDrawList / FillWorldDrawList, runs inside CharacterRenderer.Update before PoseLive). The renderer's own PoseClock is real time and
// keeps running while paused (GameHost.cs:977), so it cannot be the cloth's dt (falsifier F-e).
//
// Shown game time = (ShownTick - 1 + alpha) / 30 s (the snapshots are interpolated by alpha between the previous tick and the shown one). While
// paused, the draw-list prefix resets alpha to 0 (HostPatches: the frozen real-time alpha made the drawn pose differ run to run), so the cloth sees
// (ShownTick - 1) / 30 with that tick's own pose, and a paused game stepped with the agent channel's `step n` advances the cloth by exactly n / 30 s.
// Each driver keeps its own high-water mark, so the step back when a pause lands is a dt of 0, never negative. Speeds 2x / 5x run the cloth in game time, as the
// body's animation does (the plan's open question 4, decided here: game time).
using System.Diagnostics;
using Meitou.Game.Host;

namespace PZA.LEAF.Meitou.Cloth;

public static class ClothClock
{
    /// <summary>Simulation ticks per game second (SimulationClock.TickRate).</summary>
    public const double TickRate = 30;

    static double s_gameSeconds;
    static long s_tick;
    static bool s_paused = true;
    static double s_speed;
    static long s_frames;

    /// <summary>Game seconds the current frame shows (read by the pose workers; written only on the render thread before they start).</summary>
    public static double GameSeconds => Volatile.Read(ref s_gameSeconds);
    public static long Tick => Volatile.Read(ref s_tick);
    public static bool Paused => s_paused;
    public static double Speed => s_speed;
    public static long Frames => s_frames;
    /// <summary>Whether a world session has fed the clock at least once.</summary>
    public static bool Fed { get; private set; }

    public static readonly Stopwatch RealTime = Stopwatch.StartNew();

    /// <summary>Offline check only (tools/check): sets the clock without a world session.</summary>
    public static void SetForCheck(double gameSeconds, long tick, bool paused, double speed = 1)
    {
        RigStore.AsyncDuringPlay = false;
        (s_paused, s_speed, s_tick) = (paused, speed, tick);
        Volatile.Write(ref s_gameSeconds, gameSeconds);
        s_frames++;
        Fed = true;
        s_onTitle = false;   // as Update: a game frame
    }

    public static void Update(in PZA.LEAF.Meitou.Game.SessionView session)   // a WorldSession or a joined game's replica (multiplayer pass)
    {
        var sim = session.Simulation;
        long tick = session.ShownTick;
        bool paused = sim.IsPaused;
        double t = (tick - 1 + Math.Clamp(session.SimulationAlpha, 0f, 1f)) / TickRate;   // alpha is 0 while paused (HostPatches)
        s_paused = paused;
        s_speed = sim.Speed;
        s_tick = tick;
        Volatile.Write(ref s_gameSeconds, t);
        s_frames++;
        Fed = true;
        s_onTitle = false;
    }

    static bool s_onTitle;
    /// <summary>The last fed frame was the title's (UpdateTitle); a game frame (Update / SetForCheck) clears it.</summary>
    public static bool OnTitle => s_onTitle;
    static double s_titleBase;

    /// <summary>
    /// The title screen's frame (HostPatches: TitleScreen.FillTitleCharacters): no game runs there, so the cloth runs on real time, carried on
    /// from the last time shown so the clock never steps back. Back in a game, Update takes over with game time; a driver's own high-water mark
    /// turns any step back into a dt of 0. Returns true on the frame the title takes the clock over.
    /// </summary>
    public static bool UpdateTitle()
    {
        double real = RealTime.Elapsed.TotalSeconds;
        bool first = !s_onTitle;
        if (first) s_titleBase = Volatile.Read(ref s_gameSeconds) - real;
        s_onTitle = true;
        double t = s_titleBase + real;
        s_paused = false;
        s_speed = 1;
        s_tick = (long)(t * TickRate) + 1;
        Volatile.Write(ref s_gameSeconds, t);
        s_frames++;
        Fed = true;
        return first;
    }
}
