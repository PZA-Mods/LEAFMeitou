// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The code mod's entry (meitou.json "entry"). P0: one settings group and one read-only tick system. P1 (W4): leafcore, the rig patch R1-R6, the
// cloth clock, the 5 s line, the leaf-dump console command and the .lrec F10 row. Patches are applied here, inside Initialize, before the game's JIT
// warm-up (docs/modding.md "Harmony"). Anything missing -> LEAF stays off with a line saying why; the P0 watch system runs either way.
using System.Reflection;
using Meitou.Modding;
using Meitou.Simulation;
using PZA.LEAF.Meitou.Cloth;
using PZA.LEAF.Meitou.Patches;

namespace PZA.LEAF.Meitou;

public sealed class LeafMod : IMod
{
    /// <summary>The settings object the page edits (read on the render thread once a frame).</summary>
    public static LeafSettings? Settings;

    public void Initialize(ModContext context)
    {
        var settings = new LeafSettings();
        Settings = settings;
        var group = context.AddSettings(settings); // saved values are applied before this returns

        // never the game's log directly: a line can wait for the disk (LogQueue)
        Action<string> log = new LogQueue(context.Log, context.Manifest.Id).Add;
        Leaf.LogSink = log;
        // Meitou keeps only the Settings page's own changes; the window's (Liveliness, switches, its place, the small button) go through
        // PzaSettings.Set and were lost at a restart. Keep (PZA's Meitou UI 0.3.1) puts them back from pza.leaf.settings.json in the mod folder and
        // writes that file on every Changed. Before anything reads the settings or subscribes to Changed.
        foreach (var line in PZA.MeitouUi.PzaSettings.Keep(group, context.Folder)) log("LEAF " + line);
        // LEAF Hair is read when a rig is built; a game started straight into a save builds every rig before the first host frame copies the
        // page (HostPatches), so the saved choice goes in here too (the headless --load run found it: hair stayed Off, 2026-12-04).
        Garments.NewCapes = settings.NewCapes; GluteConfig.Set(settings.GluteSpring, settings.AutoTails, settings.GluteHivers); BellyConfig.Set(settings.BellySpring); HairConfig.Set(settings.HairPhysics, settings.HairBeards); SpeedCut.Set(settings.PhysicsWhenSpedUp);
        // At the end of the standard list: it only reads, so its place changes nothing; the factory runs once per world (new game, load).
        context.AddSystem("poncho-watch", _ => new PonchoWatchSystem(settings, log), SystemAnchor.End);

        string version = typeof(LeafMod).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                         ?? context.Manifest.Version?.ToString() ?? "?";
        int plus = version.IndexOf('+');
        if (plus >= 0) version = version[..plus];
        Leaf.ModVersion = version;
        log(Strings.Format("log.loaded", version, PonchoWatchSystem.Watched));
        log(Strings.Format("log.settings", settings.Liveliness, settings.CapeWind));

        context.AddDebugCommand(Strings.Get("debug.dump"), _ => LeafDump.F10());
        Group = group;
        Start(context.Folder, context.Harmony, log);
        // ropes and chains between characters (2026-12-04): their own hooks; a missing one turns off only the ropes
        if (Leaf.On)
        {
            try { foreach (var l in Ropes.RopeGame.Start(context, context.Harmony)) log("LEAF " + l); }
            catch (Exception e) { Ropes.RopeGame.On = false; log("LEAF ropes OFF: " + e.GetType().Name + ": " + e.Message); }
            // flags on buildings (2026-12-23): their own hooks, off without a mod that brings flags
            try { foreach (var l in Flags.FlagGame.Start(context, context.Harmony)) log("LEAF " + l); }
            catch (Exception e) { Flags.FlagGame.On = false; log("LEAF flags OFF: " + e.GetType().Name + ": " + e.Message); }
            try { log("LEAF " + SashDebugOverlay.Start(context)); }
            catch (Exception e) { log("LEAF sash debug overlay OFF: " + e.GetType().Name + ": " + e.Message); }
        }
        // U2: the page's feel reaches the cloth (LeafLive); the page (or the window, through the same group) sets a property on the
        // interface thread and raises Changed.
        LeafLive.Apply(settings, "start");
        group.Changed += st =>
        {
            try
            {
                if (st.Key == nameof(LeafSettings.Language)) InitLanguage(context.Folder, settings, log);
                LeafLive.Apply(settings, st.Key);
            }
            catch (Exception e) { log(Strings.Format("log.exception", "LeafLive.Apply", e.Message, 1)); }
        };
        StartWindow(context, settings, log);
    }

    /// <summary>The page's group: the window changes settings through it, so the page shows them and Meitou keeps them.</summary>
    public static ModSettingsGroup? Group;

    /// <summary>U1 / U4 / U5: the LEAF window on PZA's Meitou UI, Shift+O, the window's language. Separate from Start: the window and its
    /// switches work (and say so) even when the cloth stays off.</summary>
    static void StartWindow(ModContext context, LeafSettings settings, Action<string> log)
    {
        try
        {
            InitLanguage(context.Folder, settings, log);
            PZA.MeitouUi.PzaUi.Log = s => log("LEAF ui: " + s);
            Ui.LeafWindow.Setup();
            PZA.MeitouUi.PzaUi.EachFrame = () => { Ui.LeafHotkey.EachFrame(); Ui.LeafWindow.EachFrame(); };
            if (!PZA.MeitouUi.PzaUi.Install(context)) return;
            log(Strings.Format("log.patch", Ui.LeafHotkey.Register(context)));
            log(Strings.Format("log.window", Ui.LeafWindow.Id, PZA.MeitouUi.PzaUi.Version));
        }
        catch (Exception e) { log(Strings.Format("log.window_failed", e.GetType().Name + ": " + e.Message)); }
    }

    static void InitLanguage(string folder, LeafSettings settings, Action<string> log)
    {
        foreach (var line in Ui.LeafUiText.Init(folder, global::Meitou.Localisation.Loc.Language?.Code ?? "en", settings.Language)) log("LEAF " + line);
    }

    /// <summary>Everything P1 needs; LEAF is on only when all of it is there. Public for the offline check tool.</summary>
    public static bool Start(string folder, HarmonyLib.Harmony harmony, Action<string> log)
    {
        Leaf.LogSink = log;
        try
        {
            Leaf.SetFolders(folder);
            log("LEAF " + Native.CoreLoader.Install(folder));   // before the first leafcore call: libleafcore.so on Linux, leafcore.dll on Windows
            LeafLive.PrepareIni();   // U6 + U2: the rigs read an ini, pinned at Liveliness Normal (the live factor goes on top)
            if (!Leaf.LoadCore()) return false;
            var missing = Game.GameAccess.Resolve();
            if (missing.Count > 0) { log(Strings.Format("log.access_missing", string.Join("; ", missing))); return false; }

            var lines = new List<string>();
            try
            {
                lines.AddRange(RigPatches.Apply(harmony));
                lines.AddRange(Beads.BeadPatches.Apply(harmony));   // WP-F: bead provider + step, and the AddItemParts patch (the Radiant stand-in)
                lines.AddRange(HostPatches.Apply(harmony));
            }
            catch (Exception e)
            {
                harmony.UnpatchAll(harmony.Id);
                log(Strings.Format("log.patch_failed", e.GetType().Name + ": " + e.Message));
                return false;
            }
            foreach (var l in lines) log(Strings.Format("log.patch", l));
            // "MISSING" is left only for what everything needs (the pose, the frame's fill): off. The look building's own all-or-nothing is in RigPatches.
            if (lines.FirstOrDefault(l => l.StartsWith("MISSING", StringComparison.Ordinal)) is { } miss)
            {
                harmony.UnpatchAll(harmony.Id);
                log(Strings.Format("log.patch_missing", miss));
                return false;
            }
            Leaf.On = true;
            if (Game.GameAccess.MissingOptional.Count > 0) log("LEAF runs without: " + string.Join("; ", Game.GameAccess.MissingOptional));
            if (!RigPatches.RigsOn) log("LEAF PARTLY ON: cloth, capes, hair and beads are off on this Meitou (" + RigPatches.RigsOff + "); a LEAF update is needed for them");
            log(Strings.Format("log.p1_on", lines.Count, Garments.List, LeafLive.IniSource));
            return true;
        }
        catch (Exception e)
        {
            log(Strings.Format("log.patch_failed", e.GetType().Name + ": " + e.Message));
            return false;
        }
    }
}
