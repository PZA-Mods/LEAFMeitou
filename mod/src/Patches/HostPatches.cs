// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The host side: the cloth clock and the 5 s line from the draw-list fill (render thread, once a frame, before the pose workers start), and the
// dev console's leaf-dump command (the agent channel's --control-dir runs console commands, so the bench reaches it; docs/agent-playtest.md).
using HarmonyLib;
using Meitou.Game.DevTools;
using Meitou.Game.Host;
using PZA.LEAF.Meitou.Cloth;
using PZA.LEAF.Meitou.Game;

namespace PZA.LEAF.Meitou.Patches;

public static class HostPatches
{
    static object? s_host;               // the GameHost seen last (for the console reply and the dump's tick)
    static bool s_registered;
    static readonly object s_registerLock = new();
    public static object? Host => s_host;

    public static List<string> Apply(Harmony h)
    {
        var lines = new List<string>();
        // the last target is one LEAF can do without: say what is lost, stay on
        void Optional(string lost) { if (lines.Count > 0 && lines[^1].StartsWith("MISSING ", StringComparison.Ordinal)) lines[^1] = "absent " + lines[^1][8..] + ": " + lost; }
        void Patch(Type t, string method, string? prefix, string? postfix)
        {
            // GameHost's own fills up to Meitou 0.26.3-nightly.20261205; the nightly .2 moved them to the character feed (host.Characters)
            var target = GameAccess.Gone(method) ? null : t == GameAccess.GameHost && method.StartsWith("Fill", StringComparison.Ordinal) ? GameAccess.FindFill(method) : AccessTools.Method(t, method);
            if (target is null) { lines.Add($"MISSING {t.Name}.{method}"); return; }
            h.Patch(target, prefix is null ? null : new HarmonyMethod(AccessTools.Method(typeof(HostPatches), prefix)),
                postfix is null ? null : new HarmonyMethod(AccessTools.Method(typeof(HostPatches), postfix)));
            lines.Add($"patched {t.Name}.{method}{(prefix is null ? "" : " prefix")}{(postfix is null ? "" : " postfix")}");
        }
        // the cloth clock needs the fill this platform draws with: Metal's on macOS, the other one everywhere else
        bool metal = OperatingSystem.IsMacOS();
        Patch(GameAccess.GameHost, "FillDrawList", nameof(FillPrefix), null);
        if (metal) Optional("the other platforms' fill");
        Patch(GameAccess.GameHost, "FillWorldDrawList", nameof(FillPrefix), null);   // the Metal loop's fill
        if (!metal) Optional("the Mac's fill, not used here");
        if (GameAccess.HostDevConsoleHost is null || GameAccess.ConsoleHostConsole is null || GameAccess.ConsoleHostRegistered is null) lines.Add("absent the developer console: no leaf-dump / leaf commands");
        else Patch(GameAccess.DevConsoleHost, "RegisterConsoleCommands", null, nameof(RegisterPostfix));
        Optional("no leaf-dump / leaf commands until the console opens");
        // The title screen swaps the renderer's source to its own fill (TitleScreen.FillTitleCharacters: the last save's lead and the road fight),
        // so the fills above never run there and the cloth's clock stood still: the title's poncho was rigged but never moved (user, 2026-11-17).
        if (AccessTools.TypeByName("Meitou.Game.Title.TitleScreen") is { } title) Patch(title, "FillTitleCharacters", nameof(TitleFillPrefix), null);
        else lines.Add("MISSING TitleScreen");
        Optional("the title screen's cloth stays still");
        return lines;
    }

    public static int TitleFills;

    /// <summary>The title's fill (render thread, once a frame, before the pose workers): the cloth runs on real time there (no game runs).</summary>
    static void TitleFillPrefix(object __instance)
    {
        try
        {
            if (ClothClock.UpdateTitle()) Leaf.LogRule("title clock", Strings.Get("log.title_clock"));
            TitleWind.Update(TitleCameraForward(__instance));   // the title's 20 mph wind, screen-right (user 2026-11-17)
            TitleWind.Tick();   // the title 5 s line
            Interlocked.Increment(ref TitleFills);
            if (LeafMod.Settings is { } st) { Garments.NewCapes = st.NewCapes; ChestConfig.Set(st.ChestSpring, st.ChestPreset, st.ChestSide, st.ChestTilt, st.ChestIn); GluteConfig.Set(st.GluteSpring, st.AutoTails, st.GluteHivers); BellyConfig.Set(st.BellySpring); NudeConfig.Set(st.NudeTest); PartConfig.Set(st.BodyPart); PartConfig.SetCensor(st.Censor); HairConfig.Set(st.HairPhysics, st.HairBeards, st.HairCohesion, st.HairBangs, st.HairDrag, st.HairCurveUpgrade); SpeedCut.Set(st.PhysicsWhenSpedUp); Garments.Backpacks = st.BackpackTassels; Garments.HeadTails = st.HeadTails; Lod.SetScope(st.ClothOn); Lod.SetCap(st.UncapSimulated, st.MaxSimulatedChars); }
            Report.Tick();
        }
        catch (Exception e) { Leaf.Exception("title fill prefix", e); }
    }

    // TitleScreen(GameHost host): the primary constructor's captured parameter, then host.Camera.Forward (read only, cached by reflection).
    static System.Reflection.FieldInfo? s_titleHost;
    static System.Reflection.FieldInfo? s_hostCamera;   // GameHost.Camera is an internal FIELD (WorldCamera)
    static System.Reflection.PropertyInfo? s_cameraForward;
    static bool s_titleCamFailed;

    static System.Numerics.Vector3? TitleCameraForward(object title)
    {
        if (s_titleCamFailed) return null;
        try
        {
            s_titleHost ??= AccessTools.Field(title.GetType(), "<host>P") ?? AccessTools.Field(title.GetType(), "host");
            var host = s_titleHost?.GetValue(title);
            if (host is null) { s_titleCamFailed = true; return null; }
            s_hostCamera ??= AccessTools.Field(host.GetType(), "Camera");
            var cam = s_hostCamera?.GetValue(host);
            if (cam is null) return null;
            s_cameraForward ??= AccessTools.Property(cam.GetType(), "Forward");
            if (s_cameraForward?.GetValue(cam) is System.Numerics.Vector3 f) return f;
            s_titleCamFailed = true;
            return null;
        }
        catch (Exception e) { s_titleCamFailed = true; Leaf.Exception("title camera", e); return null; }
    }

    public static int PhaseResets;

    /// <summary>Multiplayer (joined game, Meitou 0.27.1 nightlies): GameHost.Session is a replica, not a WorldSession. Since the multiplayer
    /// pass (2026-12-13) the fills read the replica's own view (SessionView: its shown tick, alpha, clock and snapshot), so cloth, hair, beads
    /// and ropes run for every player, each on their own screen. True while joined; the log says it once per join, again after a WorldSession
    /// was back.</summary>
    public static volatile bool Joined;
    static bool s_joinedNoted;

    static void NoteJoined(object? rawSession)
    {
        if (rawSession is WorldSession) { Joined = false; s_joinedNoted = false; return; }
        if (rawSession is null) return;
        Joined = true;
        if (s_joinedNoted) return;
        s_joinedNoted = true;
        Leaf.Log(Strings.Get("log.mp"));
    }

    static void FillPrefix(object __instance)
    {
        LeafTime.FrameMark();
        long hostT0 = LeafTime.Start();
        try
        {
            if (GameAccess.HostOf(__instance) is not { } hostObj) return;   // the fill's owner: the host (old layout) or the character feed that holds it
            __instance = hostObj;
            s_host = __instance;
            object? rawSession = GameAccess.HostSession(__instance);
            NoteJoined(rawSession);
            if (SessionView.TryRead(rawSession, out var session))
            {
                // While paused, Meitou draws every body between the last two ticks at the alpha the pause froze, a real-time value. The cloth then
                // gets a body pose that differs run to run, and two tick-identical bench runs diverge (W5, 2026-11-15). Alpha 0 (the public
                // SimulationClock.ResetPhase, as the duel scenario uses it) makes the drawn pose a tick's own snapshot: the same in every run.
                // Visible cost: on pausing, characters settle back by under one tick (1/30 s).
                // only the game's own world (multiplayer pass): a replica's alpha is its own interpolation, not ours to reset
                if (session.World && session.Simulation.IsPaused && session.SimulationAlpha != 0)
                {
                    session.Simulation.ResetPhase();
                    Interlocked.Increment(ref PhaseResets);
                    Leaf.LogRule("phase reset", Strings.Get("log.phase_reset"));
                }
                ClothClock.Update(session);
                SpeedCut.Update(ClothClock.Speed, ClothClock.Paused);   // physics while sped up (once a frame, before the pose workers)
                States.HostTick(__instance, session);   // WP-B: the state rules' once-a-frame host work
                Wind.Tick(__instance);   // WP-C: the game's wind, once a game frame (installs ClothChar / CapeChar.WorldWind)
            }
            if (!s_registered && GameAccess.HostDevConsoleHost?.Invoke(__instance) is { } dch && GameAccess.ConsoleHostRegistered?.Invoke(dch) == true) Register(dch);
            if (LeafMod.Settings is { } st) { Garments.NewCapes = st.NewCapes; ChestConfig.Set(st.ChestSpring, st.ChestPreset, st.ChestSide, st.ChestTilt, st.ChestIn); GluteConfig.Set(st.GluteSpring, st.AutoTails, st.GluteHivers); BellyConfig.Set(st.BellySpring); NudeConfig.Set(st.NudeTest); PartConfig.Set(st.BodyPart); PartConfig.SetCensor(st.Censor); HairConfig.Set(st.HairPhysics, st.HairBeards, st.HairCohesion, st.HairBangs, st.HairDrag, st.HairCurveUpgrade); SpeedCut.Set(st.PhysicsWhenSpedUp); Garments.Backpacks = st.BackpackTassels; Garments.HeadTails = st.HeadTails; Lod.SetScope(st.ClothOn); Lod.SetCap(st.UncapSimulated, st.MaxSimulatedChars); }
            Report.Tick();
        }
        catch (Exception e) { Leaf.Exception("draw-list fill prefix", e); }
        finally { LeafTime.Add(LeafTime.Part.Host, hostT0); }
    }

    static void RegisterPostfix(object __instance)
    {
        try { Register(__instance); }
        catch (Exception e) { Leaf.Exception("console registration", e); }
    }

    static void Register(object devConsoleHost)
    {
        lock (s_registerLock)
        {
            if (s_registered) return;
            if (GameAccess.ConsoleHostConsole?.Invoke(devConsoleHost) is not DevConsole con) return;
            con.Register(new ConsoleCommand(LeafDump.Name, LeafDump.Usage, LeafDump.Help, (args, c) => LeafDump.Run(args, c)));
            con.Register(new ConsoleCommand(LeafConsole.Name, LeafConsole.Usage, LeafConsole.Help, (args, c) => { foreach (var line in LeafConsole.Run(args).Split('\n')) c.Print(line); }));   // help / status (multiplayer admin pass)
            s_registered = true;
            Leaf.Log(Strings.Format("log.console", LeafDump.Name + ", " + LeafConsole.Name));
        }
    }

    /// <summary>The JSON reply for the agent channel (AgentChannel.ControlData); without a channel the console prints it.</summary>
    public static void Reply(DevConsole con, string json, string summary)
    {
        if (GameAccess.OpenChannel(s_host) is { } channel && GameAccess.ChannelControlData is { } data)
        {
            data(channel) = json;
            con.Print(summary);
        }
        else con.Print(summary + " " + json);
    }
}
