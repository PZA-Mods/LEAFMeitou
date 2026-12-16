// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Multiplayer pass (2026-12-13; display-only mods read the replica's own data): the four things the draw-list fills read from GameHost.Session,
// from a WorldSession (single player, and every Meitou before the 0.27.1 nightlies) or from any other session (a joined game's replica,
// ClientSession / ReplicaSession on the 0.27.1 nightlies). LEAF builds against Meitou 0.27.0, which has no ClientSession, so a session that
// is not a WorldSession is read by member name (cached per type): ShownTick, SimulationAlpha, Simulation (SimulationClock) and
// CurrentSnapshot (WorldSnapshot); both types exist under the same names in 0.27.0 and the nightlies. A session missing any of them is not
// readable (logged once per type): the fills then do nothing, as before this pass.
using System.Collections.Concurrent;
using System.Reflection;
using Meitou.Game.Host;
using Meitou.Simulation;
using Meitou.Simulation.Session;
using PZA.LEAF.Meitou.Cloth;

namespace PZA.LEAF.Meitou.Game;

public readonly struct SessionView
{
    public readonly object Raw;
    /// <summary>True for the game's own world (WorldSession); false for a joined game's replica.</summary>
    public readonly bool World;
    public readonly SimulationClock Simulation;
    public readonly long ShownTick;
    public readonly float SimulationAlpha;
    public readonly WorldSnapshot CurrentSnapshot;

    public SessionView(object raw, bool world, SimulationClock sim, long tick, float alpha, WorldSnapshot snap)
    { Raw = raw; World = world; Simulation = sim; ShownTick = tick; SimulationAlpha = alpha; CurrentSnapshot = snap; }

    sealed record Getters(PropertyInfo Tick, PropertyInfo Alpha, PropertyInfo Sim, PropertyInfo Snap);
    static readonly ConcurrentDictionary<Type, Getters?> s_byType = new();
    public static long ReplicaReads, ReplicaFails;

    /// <summary>The session's view, or false when there is none (null session) or its type lacks a member (logged once per type).</summary>
    public static bool TryRead(object? raw, out SessionView v)
    {
        v = default;
        if (raw is null) return false;
        if (raw is WorldSession ws)
        {
            v = new SessionView(ws, true, ws.Simulation, ws.ShownTick, ws.SimulationAlpha, ws.CurrentSnapshot);
            return true;
        }
        var g = s_byType.GetOrAdd(raw.GetType(), Bind);
        if (g is null) { Interlocked.Increment(ref ReplicaFails); return false; }
        try
        {
            if (g.Sim.GetValue(raw) is not SimulationClock sim || g.Snap.GetValue(raw) is not WorldSnapshot snap) { Interlocked.Increment(ref ReplicaFails); return false; }
            v = new SessionView(raw, false, sim, (long)g.Tick.GetValue(raw)!, (float)g.Alpha.GetValue(raw)!, snap);
            Interlocked.Increment(ref ReplicaReads);
            return true;
        }
        catch (Exception e) { Interlocked.Increment(ref ReplicaFails); Leaf.LogRule("session read " + raw.GetType().Name, $"LEAF multiplayer: reading the session '{raw.GetType().FullName}' failed ({e.GetType().Name}: {e.Message})"); return false; }
    }

    /// <summary>Whether a session type is readable by name (the offline check asks it of Meitou's own ReplicaSession).</summary>
    public static bool Readable(Type t) => t == typeof(WorldSession) || s_byType.GetOrAdd(t, Bind) is not null;

    static Getters? Bind(Type t)
    {
        const BindingFlags F = BindingFlags.Public | BindingFlags.Instance;
        PropertyInfo? P(string name, Type type) => t.GetProperty(name, F) is { } p && type.IsAssignableFrom(p.PropertyType) && p.GetMethod is not null ? p : null;
        var tick = P("ShownTick", typeof(long)); var alpha = P("SimulationAlpha", typeof(float));
        var sim = P("Simulation", typeof(SimulationClock)); var snap = P("CurrentSnapshot", typeof(WorldSnapshot));
        var missing = new List<string>();
        if (tick is null) missing.Add("ShownTick"); if (alpha is null) missing.Add("SimulationAlpha");
        if (sim is null) missing.Add("Simulation"); if (snap is null) missing.Add("CurrentSnapshot");
        if (missing.Count > 0)
        {
            Leaf.Log($"LEAF multiplayer: the session type '{t.FullName}' lacks {string.Join(", ", missing)}: cloth, hair, beads and ropes stay still with it");
            return null;
        }
        Leaf.Log($"LEAF multiplayer: session type '{t.FullName}' read by name (ShownTick, SimulationAlpha, Simulation, CurrentSnapshot): cloth, hair, beads and ropes run on this player's own view");
        return new Getters(tick!, alpha!, sim!, snap!);
    }
}
