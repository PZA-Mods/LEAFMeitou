// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// WP-B (parity checklist 2026-11-16, rows S1-S3, S6, S7, S9, S11, P4, R5): the unhappy paths. Per character, once a frame: simulate, freeze,
// hide or reset its cloth, decided the RE_Kenshi plugin's way (LEAF\src\AttachState.h, the 20 rules, and the auto-cloth copy rules of
// ChainRig.cpp CopyFrame: copies off while down / ragdolled / in bed or prison / dead, back 3 s after getting up).
//
// The Meitou side (MeitouClient 0.20.1, the clone at ae1a402; facts and paths only):
//   - the snapshot the frame draws, WorldSession.CurrentSnapshot (Host/WorldSession.cs:90), read on the render thread in the draw-list fill
//     (HostPatches, before the pose workers start). Per character (Meitou.Simulation/WorldSnapshot.cs): Down 762 ("out cold, dead, playing dead
//     or carried"), Conscious 766, InBed 642 (HeldState.Bed), Imprisoned 646 (CharacterCold.InSomething: cage / restraint), Ragdoll 816,
//     CarriedBy 584, Carrying 699, Body.Dead 497 (BodyStatus, null for animals), Task 629 (CharacterTask.Operate = 14, "walks to and works a
//     machine", Movement/Movement.cs:93), IsPlayer 449, SquadId 445, Position 387, Name 437;
//   - a draw key is ((slot << 32 | gen) + 1) | epoch << 56 (GameHost.Characters.cs:506); a save load bumps the epoch (GameSaves.cs:497), so
//     the loaded world's characters get NEW CharStates (and so new drivers: ClothTable is keyed by CharState); the old ones are evicted after
//     60 renderer updates (CharacterRenderer.cs:1768). S7 is checked, not assumed: an old-epoch key reaching the gate is logged as a fault.
//
// Meaning of the actions for Meitou's cloth (W4 applies them in the Repose postfix):
//   Simulate  step the drivers (dt x DtScale: ClothSpeedCap 1.5 and the 10x cap, S9);
//   Freeze    no step: write last frame's cloth again (LOD frozen tier, LOD rate skip, pause, reset storm, settled in bed);
//   Hide      write nothing: the cloth bones follow Meitou's own pose (parent-follow) = the garment's still mesh, which is what the plugin
//             shows when it removes a copy; no driver is needed (non-candidates never get one);
//   Reset     drop this state's drivers (ClothTable.Drop) and build them again from rest this frame (save load, teleport / outfit storm
//             guard, resume after > 1 s frozen, back from a hide). leafcore has no driver reset; a new driver starts at bind.
//
// AttachRules below is a line-for-line C# mirror of AttachState.h: a STAND-IN until WP-0's leafcore slice 2 (leaf_attach_*) lands; then Step
// calls leafcore, and the mirror stays in the offline check as the differential reference (tools/check/StatesCheck.cs).
// Every rule logs when it fires: "LEAF state '<who>': <rule> -> <action>" the first 3 times per wearer and rule, then the 60 s lines count it.
using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Game.Host;
using Meitou.Simulation;
using PZA.LEAF.Meitou.Game;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

// ------------------------------------------------------------------------------------------------ AttachState.h, mirrored
public enum AttachAction { Simulate = 0, Freeze, Hide, Reset, Destroy }

public static class Rule
{
    public const int None = 0, Loading = 1, Deactivated = 2, LodNone = 3, LodFrozen = 4, Paused = 5, Storm = 6, Teleport = 7, Outfit = 8,
        Resume = 9, Dead = 10, Down = 11, Ragdoll = 12, Carried = 13, Carrying = 14, Bed = 15, Machine = 16, Indoors = 17, HighSpeed = 18,
        Lying = 19, Count = 20;
    // Meitou's own (the plugin has them as code paths, not AttachState rules): counted and logged the same way
    public const int NotCandidate = 20, CopyWait = 21, BackFromHide = 22, StaleWorld = 23, RateSkip = 24, NoFacts = 25, LeafOff = 26, AutoClothOff = 27, All = 28;

    static readonly string[] s_names =
    [
        "normal", "save loading", "appearance rebuilt", "LOD: none", "LOD: frozen", "paused", "reset storm", "teleport", "outfit change",
        "resume after freeze", "dead", "down (KO)", "ragdoll", "carried", "carrying someone", "in bed / prison", "on a machine", "indoors",
        "high game speed", "lying",
        "not a cloth candidate", "up again, copy wait", "back from hide", "old world key", "LOD rate skip", "no snapshot facts", "LEAF switched off", "auto-cloth switched off",
    ];
    public static string Name(int r) => r >= 0 && r < All ? s_names[r] : "?";
}

public struct AttachIn
{
    public bool SaveLoading, Deactivated;
    public int LodTier;
    public bool Paused;
    public float GameSpeed;
    public bool Dead, Down, Ragdoll, Carried, Carrying, InBed, OnMachine, Indoors, Teleported, OutfitChanged;
    public float TorsoTiltDeg;
    public static AttachIn Default => new() { LodTier = 4, GameSpeed = 1f, TorsoTiltDeg = -1f };
}

public struct AttachOut
{
    public int Action, Rule;
    public bool Lying, CopiesAllowed, WorldWind, GroundFeet;
    public float BodyShare, Speed;
}

public sealed class AttachParams
{
    public float CopyWait = 3f, ResumeReset = 1f; public int StormResets = 6; public float StormWindow = 10f, StormFreeze = 30f,
        MaxSpeed = 10f, HighSpeed = 4f, LyingOn = 45f, LyingOff = 35f, BedSettle = 1.5f;
}

public sealed class AttachState
{
    public float UpAt = -1e9f; public bool EverDead, Lying, WasActive; public float InactiveSince;
    public float StormStart = -1e9f; public int StormCount; public float StormUntil = -1e9f; public float BedSince = -1f;
    public readonly long[] Fired = new long[Rule.Count];
}

/// <summary>LEAF\src\AttachState.h Step in C# (stand-in for leaf_attach_step).</summary>
public static class AttachRules
{
    static bool Fin(float v) => !float.IsNaN(v) && v < 3e38f && v > -3e38f;   // the header's v == v && ... (NaN fails)

    public static AttachOut Step(AttachState s, AttachParams p, in AttachIn i, float now)
    {
        var o = new AttachOut { Action = (int)AttachAction.Simulate, Rule = Rule.None, CopiesAllowed = true, WorldWind = true, BodyShare = 1f, Speed = 1f, GroundFeet = true };
        if (!Fin(now)) now = 0f;
        float sp = Fin(i.GameSpeed) ? i.GameSpeed : 0f;
        if (sp > p.MaxSpeed) sp = p.MaxSpeed;
        o.Speed = sp > 0f ? sp : 0f;

        if (Fin(i.TorsoTiltDeg) && i.TorsoTiltDeg >= 0f) s.Lying = s.Lying ? i.TorsoTiltDeg > p.LyingOff : i.TorsoTiltDeg > p.LyingOn;
        bool lyingForced = i.InBed || i.Ragdoll || i.Down || i.Dead;
        o.Lying = s.Lying || lyingForced;

        if (i.Dead) s.EverDead = true;
        if (i.SaveLoading) { o.Action = (int)AttachAction.Destroy; o.Rule = Rule.Loading; o.CopiesAllowed = false; s.WasActive = false; s.InactiveSince = now; s.UpAt = now + p.CopyWait; ++s.Fired[Rule.Loading]; return o; }
        if (i.Deactivated) { o.Action = (int)AttachAction.Destroy; o.Rule = Rule.Deactivated; o.CopiesAllowed = false; s.WasActive = false; s.InactiveSince = now; s.UpAt = now + p.CopyWait; ++s.Fired[Rule.Deactivated]; return o; }

        int copyRule = CopyRule(i);
        if (copyRule != Rule.None) { s.UpAt = now + p.CopyWait; ++s.Fired[copyRule]; }
        o.CopiesAllowed = !s.EverDead && copyRule == Rule.None && now >= s.UpAt;

        if (i.Indoors) { o.WorldWind = false; ++s.Fired[Rule.Indoors]; }
        if (i.Ragdoll || i.Carried) o.BodyShare = 0f;

        if (i.InBed) { if (s.BedSince < 0f || s.BedSince > now) s.BedSince = now; } else s.BedSince = -1f;
        int stop = Rule.None, stopAct = (int)AttachAction.Simulate;
        if (i.LodTier <= 0) { stop = Rule.LodNone; stopAct = (int)AttachAction.Hide; }
        else if (i.LodTier == 1) { stop = Rule.LodFrozen; stopAct = (int)AttachAction.Freeze; }
        else if (i.Paused || !(o.Speed > 0f)) { stop = Rule.Paused; stopAct = (int)AttachAction.Freeze; }
        else if (now < s.StormUntil) { stop = Rule.Storm; stopAct = (int)AttachAction.Freeze; }
        else if (i.InBed && now - s.BedSince >= p.BedSettle) { stop = Rule.Bed; stopAct = (int)AttachAction.Freeze; }
        if (stop != Rule.None)
        {
            o.Action = stopAct; o.Rule = stop; ++s.Fired[stop];
            if (stopAct == (int)AttachAction.Hide) o.CopiesAllowed = false;
            if (i.InBed && stop != Rule.Bed) s.BedSince = now;
            if (s.WasActive && stop != Rule.Paused) s.InactiveSince = now;
            if (stop != Rule.Paused) s.WasActive = false;
            return o;
        }

        int resetRule = Rule.None;
        if (i.Teleported) resetRule = Rule.Teleport;
        else if (i.OutfitChanged) resetRule = Rule.Outfit;
        else if (!s.WasActive && now - s.InactiveSince > p.ResumeReset) resetRule = Rule.Resume;
        s.WasActive = true;
        if (resetRule != Rule.None)
        {
            if (resetRule != Rule.Resume)
            {
                if (now - s.StormStart > p.StormWindow || now < s.StormStart) { s.StormStart = now; s.StormCount = 0; }
                if (++s.StormCount > p.StormResets)
                {
                    s.StormUntil = now + p.StormFreeze; s.StormCount = 0; s.StormStart = now;
                    o.Action = (int)AttachAction.Freeze; o.Rule = Rule.Storm; ++s.Fired[Rule.Storm]; s.WasActive = false; s.InactiveSince = now;
                    return o;
                }
            }
            o.Action = (int)AttachAction.Reset; o.Rule = resetRule; ++s.Fired[resetRule];
            return o;
        }
        if (o.Speed > p.HighSpeed) { ++s.Fired[Rule.HighSpeed]; o.Rule = Rule.HighSpeed; }
        else if (copyRule != Rule.None) o.Rule = copyRule;
        else if (o.Lying) { o.Rule = Rule.Lying; ++s.Fired[Rule.Lying]; }
        return o;
    }

    /// <summary>The copy rule in the header's order (dead, ragdoll, down, bed, carried, carrying, machine).</summary>
    public static int CopyRule(in AttachIn i) =>
        i.Dead ? Rule.Dead : i.Ragdoll ? Rule.Ragdoll : i.Down ? Rule.Down : i.InBed ? Rule.Bed : i.Carried ? Rule.Carried
        : i.Carrying ? Rule.Carrying : i.OnMachine ? Rule.Machine : Rule.None;

    // ---- leafcore ABI 4 (WP-0 slice 2, f407cf9): the header itself, compiled into leafcore. The gate uses this; the C# Step above is the
    // logged fallback (a refused handle) and the offline check's differential reference.
    public static unsafe LeafAttachParams Native(AttachParams p) => new()
    {
        Size = (uint)sizeof(LeafAttachParams), CopyWait = p.CopyWait, ResumeReset = p.ResumeReset, StormResets = p.StormResets,
        StormWindow = p.StormWindow, StormFreeze = p.StormFreeze, MaxSpeed = p.MaxSpeed, HighSpeed = p.HighSpeed, LyingOn = p.LyingOn,
        LyingOff = p.LyingOff, BedSettle = p.BedSettle,
    };

    /// <summary>One leaf_attach_step; false when leafcore refused (the handle is then dead: the caller falls back to the C# Step).</summary>
    public static unsafe bool StepNative(AttachHandle h, in LeafAttachParams p, in AttachIn i, float now, out AttachOut o)
    {
        var n = new LeafAttachIn
        {
            Size = (uint)sizeof(LeafAttachIn), SaveLoading = B(i.SaveLoading), Deactivated = B(i.Deactivated), LodTier = i.LodTier, Paused = B(i.Paused),
            GameSpeed = i.GameSpeed, Dead = B(i.Dead), Down = B(i.Down), Ragdoll = B(i.Ragdoll), Carried = B(i.Carried), Carrying = B(i.Carrying),
            InBed = B(i.InBed), OnMachine = B(i.OnMachine), Indoors = B(i.Indoors), Teleported = B(i.Teleported), OutfitChanged = B(i.OutfitChanged),
            TorsoTiltDeg = i.TorsoTiltDeg,
        };
        var r = new LeafAttachOut { Size = (uint)sizeof(LeafAttachOut) };
        var pp = p;
        int rc = LeafCore.leaf_attach_step(h, &pp, &n, now, &r);
        o = new AttachOut
        {
            Action = r.Action, Rule = r.Rule, Lying = r.Lying != 0, CopiesAllowed = r.CopiesAllowed != 0, WorldWind = r.WorldWind != 0,
            GroundFeet = r.GroundFeet != 0, BodyShare = r.BodyShare, Speed = r.Speed,
        };
        return rc == LeafCore.Ok;
    }

    static int B(bool v) => v ? 1 : 0;
}

// ------------------------------------------------------------------------------------------------ the snapshot reader
/// <summary>One character's facts this frame (from the snapshot the frame draws).</summary>
public sealed class CharFacts
{
    public long Id; public string Name = "";
    public Vector3 Position; public bool IsPlayer; public int SquadId = -1;
    public bool Down, Conscious, Dead, InBed, Imprisoned, Ragdoll, Carried, Carrying, Operating, Moving;
    public uint Frame;
    Vector3 _anchor; double _anchorT = -1;

    /// <summary>Moving = more than 2 units in the last 0.5 s (a machine operator stands still; one walking there does not).</summary>
    public void Track(Vector3 p, double now)
    {
        if (_anchorT < 0) { _anchor = p; _anchorT = now; Moving = false; return; }
        if (now - _anchorT >= 0.5) { Moving = Vector3.Distance(p, _anchor) > 2f; _anchor = p; _anchorT = now; }
    }
}

/// <summary>Per CharState: the rule state and what the gate said last.</summary>
public sealed class StateSlot
{
    public long Key = long.MinValue, IdNum = long.MinValue;
    public uint LodId;
    public CharFacts? Facts;
    public readonly AttachState A = new();      // the C# mirror's state (used only when leafcore refuses a handle)
    public AttachHandle? H;                    // leafcore's leaf_attach for this character
    public bool HTried, Fresh = true;
    public double LastGame = double.NegativeInfinity;
    // the frame's one rules evaluation, shared by the cloth gate and the bead gate (Evaluate)
    public uint EvalFrame = uint.MaxValue; public AttachIn EvalIn; public AttachOut EvalOut; public bool EvalFresh, EvalStale, EvalOk;
    // the bead gate (WP-F): its own last answer, frame and log counts
    public bool WantsBeads; public uint BeadFrame = uint.MaxValue;
    /// <summary>Stop-motion cloth: the last beat the cloth gate and the bead gate each stepped on (Lod.HoldFrame).</summary>
    public long ClothBeat = long.MinValue, BeadBeat = long.MinValue;
    public ClothGate BeadLast = new(ClothAction.Simulate, Rule.None, 1f);
    public readonly byte[] BeadLogs = new byte[Rule.All];   // the game seconds of the last gate (paused = they did not move)
    public int Tier = (int)LodTier.Full, TierLogs;
    public float LastDist = -1;
    public bool HasLeaf;
    public uint SeenFrame, GateFrame;
    public ClothGate Last = new(ClothAction.Simulate, Rule.None, 1f);
    public readonly byte[] RuleLogs = new byte[Rule.All];
    public string Who => Facts is { Name.Length: > 0 } f ? f.Name + " " + GameAccess.IdText(Key) : GameAccess.IdText(Key);
}

public enum ClothAction { Simulate = 0, Freeze, Hide, Reset }

/// <summary>The gate's answer for one character this frame. DtScale multiplies the cloth's dt on a Simulate frame (S9). WorldWind / BodyShare are
/// the rules' AttachOut flags (the plugin's st.worldWind / st.bodyShare: false indoors; 0 for a ragdolled or carried body), for WP-C's wind.</summary>
public readonly record struct ClothGate(ClothAction Action, int Rule, float DtScale, bool WorldWind = true, float BodyShare = 1f)
{
    public void Deconstruct(out ClothAction action, out int rule) { action = Action; rule = Rule; }
    public override string ToString() => $"{Action.ToString().ToLowerInvariant()} ({Cloth.Rule.Name(Rule)})";
}

public static class States
{
    // ---- settings (LEAF.ini [LEAF]: StateRules, ClothSpeedCap; LOD keys in Lod.FromIni)
    public static bool RulesOn = true;
    public static float ClothSpeedCap = 1.5f;
    public static long SpeedHides;   // gate answers of Hide for SpeedCut (counted)
    public static readonly AttachParams Params = new();

    /// <summary>Real seconds (the plugin's LeafNow: GetTickCount64 since start); the offline check replaces it.</summary>
    public static Func<double> Now = () => ClothClock.RealTime.Elapsed.TotalSeconds;
    /// <summary>Offline check only: every gated state counts as a LEAF wearer (no rig needed).</summary>
    public static bool AssumeLeafForCheck;

    // ---- state
    static bool s_resolved, s_readerOk;
    static string s_readerWhy = "";
    static int s_epoch = -1;
    static double s_lastHost = -1, s_nextMinute = 60;
    static object? s_renderer;
    static Vector3 s_eye;
    static double s_prevMs; static double s_prevHostT;
    static readonly Dictionary<long, CharFacts> s_facts = new();
    static readonly List<long> s_gone = new();
    static readonly ConditionalWeakTable<object, StateSlot> s_slots = new();
    static readonly ConcurrentDictionary<long, StateSlot> s_byId = new();
    static readonly long[] s_fired = new long[Rule.All];
    public static long BeadGates;
    static readonly long[] s_firedBeads = new long[Rule.All];
    public static long Gates, NoHost, StaleKeys, EpochChanges, OldDriversAfterLoad, KeyLookups, BuildsRefused;

    /// <summary>Offline check only: the reader without a game (facts are fed by hand) and a clean slate.</summary>
    public static void ResetForCheck()
    {
        s_resolved = true; s_readerOk = true; s_epoch = 0; s_lastHost = Now();
        s_facts.Clear(); s_byId.Clear(); Array.Clear(s_fired); Array.Clear(s_firedBeads); BeadGates = 0; Lod.Candidates.Clear(); Lod.ResetPolicy();
        Gates = NoHost = StaleKeys = EpochChanges = OldDriversAfterLoad = KeyLookups = BuildsRefused = 0;
        lock (s_buildLock) { s_buildsAll.Clear(); s_buildsBy.Clear(); }
    }

    /// <summary>Offline check only: one character's facts, keyed like the reader keys them.</summary>
    public static CharFacts FactsForCheck(int slot, uint gen)
    {
        long id = GameAccess.IdNumber(slot, gen);
        if (!s_facts.TryGetValue(id, out var f)) s_facts[id] = f = new CharFacts { Id = id };
        f.Frame = Lod.Frame;
        return f;
    }

    /// <summary>Offline check only: the candidate scan and the tiers as HostTick runs them, over the hand-fed facts.</summary>
    public static void TickForCheck(Vector3 eye, int epoch = 0) { s_eye = eye; s_epoch = epoch; Decide(Now(), 1f / 60, 0f); s_lastHost = Now(); }

    // ------------------------------------------------------------------------------------------ host thread, once a frame
    /// <summary>The draw-list fill (render thread, before the pose workers): snapshot facts, world epoch, eye, candidates, tiers, 60 s lines.</summary>
    public static void HostTick(object host, in SessionView session)   // a WorldSession or a joined game's replica (multiplayer pass)
    {
        if (!Leaf.On) return;
        double now = Now();
        if (!s_resolved)
        {
            s_resolved = true;
            var missing = GameAccess.ResolveStates();
            s_readerOk = missing.Count == 0;
            s_readerWhy = string.Join(", ", missing);
            var ini = Leaf.IniFound ? Ini.Read(Leaf.IniCopy) : new Dictionary<string, string>();
            RulesOn = Ini.Bool(ini, "StateRules", true);
            ClothSpeedCap = Ini.Float(ini, "ClothSpeedCap", 1.5f, 0f, 10f);
            Lod.FromIni(ini);
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            Leaf.Log(s_readerOk
                ? Strings.Format("state.on", RulesOn ? "on" : "OFF (StateRules=0)", Lod.On ? "on" : "OFF (Lod=0)", Lod.Params.MaxSimulated,
                    (Lod.Params.FullDist / 10).ToString("0", inv), (Lod.Params.Hz30Dist / 10).ToString("0", inv), (Lod.Params.Hz15Dist / 10).ToString("0", inv),
                    (Lod.Params.DrawDist / 10).ToString("0", inv), Lod.Params.BudgetMs.ToString("0.##", inv), ClothSpeedCap.ToString("0.##", inv),
                    Lod.PlayersOnly ? "the player's characters (the plugin's rule)" : "every drawn wearer", Leaf.IniFound ? "LEAF.ini" : "the plugin's defaults (no LEAF.ini)")
                : Strings.Format("state.reader_off", s_readerWhy));
        }
        if (!s_readerOk) return;
        try
        {
            // the world epoch (S7)
            int epoch = GameAccess.HostSaves?.Invoke(host) is { } saves && GameAccess.SavesWorldEpoch is { } we ? we(saves) : -1;
            if (epoch != s_epoch)
            {
                if (s_epoch >= 0)
                {
                    EpochChanges++;
                    int old = 0; foreach (var c in ClothTable.All()) if (GameAccess.KeyEpoch(c.Key) != epoch) old++;
                    OldDriversAfterLoad += old;
                    Leaf.Log(Strings.Format("state.epoch", s_epoch, epoch, old));
                    Lod.Candidates.Clear(); s_byId.Clear(); Lod.ResetPolicy();
                }
                s_epoch = epoch;
            }
            s_renderer = GameAccess.HostGpu?.Invoke(host) is { } gpu ? GameAccess.GpuCharacters?.Invoke(gpu) : null;
            if (GameAccess.HostCamera?.Invoke(host) is { } cam && GameAccess.CameraEye is { } eyeOf) s_eye = eyeOf(cam);

            // the snapshot's facts
            uint frame = Lod.Frame + 1;
            foreach (var c in session.CurrentSnapshot.Characters)
            {
                long id = GameAccess.IdNumber(c.Id.Slot, unchecked((uint)c.Id.Generation));
                if (!s_facts.TryGetValue(id, out var f)) s_facts[id] = f = new CharFacts { Id = id };
                f.Frame = frame; f.Name = c.Name; f.Position = c.Position; f.IsPlayer = c.IsPlayer; f.SquadId = c.SquadId;
                f.Down = c.Down; f.Conscious = c.Conscious; f.InBed = c.InBed; f.Imprisoned = c.Imprisoned; f.Ragdoll = c.Ragdoll is not null;
                f.Carried = !c.CarriedBy.IsNone; f.Carrying = !c.Carrying.IsNone; f.Dead = c.Body is { Dead: true };
                f.Operating = c.Task == global::Meitou.Simulation.Movement.CharacterTask.Operate;
                f.Track(c.Position, now);
            }
            s_gone.Clear();
            foreach (var (id, f) in s_facts) if (f.Frame != frame) s_gone.Add(id);
            foreach (var id in s_gone) s_facts.Remove(id);

            // LEAF's own ms this frame (the drivers' step time, the budget governor's input)
            double ms = 0;
            foreach (var c in ClothTable.All())
            {
                ms += Volatile.Read(ref c.MsSumSeen);   // 0.6.3: copied by the driver's own step; no native read from the render thread
            }
            float leafMs = s_prevHostT > 0 && ms >= s_prevMs ? (float)(ms - s_prevMs) : 0f;
            s_prevMs = ms;
            float realDt = s_prevHostT > 0 ? (float)Math.Clamp(now - s_prevHostT, 0, 1) : 1f / 60;
            s_prevHostT = now;

            Decide(now, realDt, leafMs);
            s_lastHost = now;
            if (now >= s_nextMinute) { s_nextMinute = now + 60; MinuteLines(); }
        }
        catch (Exception e) { Leaf.Exception("state host tick", e); }
    }

    static readonly List<StateSlot> s_wearers = new();
    static long[] s_ids = new long[64]; static float[] s_d2 = new float[64]; static bool[] s_elig = new bool[64];

    static void Decide(double now, float realDt, float leafMs)
    {
        // G6: candidates over the snapshot's characters
        int n = s_facts.Count;
        if (s_ids.Length < n) { s_ids = new long[n * 2]; s_d2 = new float[n * 2]; s_elig = new bool[n * 2]; }
        int k = 0;
        foreach (var f in s_facts.Values)
        {
            s_ids[k] = f.Id;
            var (elig, d2) = Lod.Weigh(f.IsPlayer, s_byId.TryGetValue(f.Id, out var sl) && sl.HasLeaf, Vector3.DistanceSquared(f.Position, s_eye), Lod.PlayersOnly);
            s_elig[k] = elig; s_d2[k] = d2;
            k++;
        }
        Lod.Candidates.Scan(s_ids.AsSpan(0, k), s_d2.AsSpan(0, k), s_elig.AsSpan(0, k), now,
            (id, what) => Leaf.LogRule("candidate", Strings.Format("state.candidate", s_facts.TryGetValue(id, out var ff) && ff.Name.Length > 0 ? ff.Name : "c:" + (id >> 32) + "." + (uint)id, what)));
        // L1: tiers over the candidates that wear LEAF cloth and were posed lately
        s_wearers.Clear();
        foreach (var (id, sl) in s_byId)
        {
            if (Lod.Frame - sl.SeenFrame > 120) { s_byId.TryRemove(id, out _); continue; }
            sl.Facts = s_facts.TryGetValue(id, out var f) ? f : null;
            if (sl.Facts is not null && (sl.HasLeaf && Lod.Candidates.Contains(id) || sl.WantsBeads)) s_wearers.Add(sl);   // cloth candidates + every bead wearer (the plugin's LOD is over its bead / cape rigs)
        }
        s_wearers.Sort((a, b) => a.IdNum.CompareTo(b.IdNum));   // a stable order: the policy's ties are broken by input order
        Lod.Decide(s_wearers, s_eye, now, realDt, leafMs);
    }

    static void MinuteLines()
    {
        int sim = 0; foreach (var s in s_wearers) if (LodRules.Simulated(s.Tier)) sim++;
        Leaf.Log(Lod.Line(sim, s_wearers.Count));
        var parts = new List<string>();
        for (int r = 1; r < Rule.All; r++) if (s_fired[r] > 0) parts.Add(Rule.Name(r) + " " + s_fired[r]);
        var bparts = new List<string>();
        for (int r = 1; r < Rule.All; r++) if (s_firedBeads[r] > 0) bparts.Add(Rule.Name(r) + " " + s_firedBeads[r]);
        if (BeadGates > 0) Leaf.Log(Strings.Format("state.minute_beads", bparts.Count > 0 ? string.Join(", ", bparts) : "none fired", BeadGates));
        Leaf.Log(Strings.Format("state.minute", parts.Count > 0 ? string.Join(", ", parts) : "none fired", Gates, NoHost, StaleKeys, EpochChanges,
            OldDriversAfterLoad, BuildsRefused, s_facts.Count, NativeSteps, MirrorSteps));
    }

    // ------------------------------------------------------------------------------------------ pose workers
    /// <summary>The gate for one character this frame (the Repose postfix, before its drivers; once per CharState per frame, the cached answer
    /// after that). key: the draw key when the caller knows it (a driver's Key), else long.MinValue (looked up once per CharState).</summary>
    public static ClothGate Gate(object charState, long key = long.MinValue)
    {
        var simulate = new ClothGate(ClothAction.Simulate, Rule.None, 1f);
        // physics while sped up (SpeedCut, 2026-12-07): Hide (no step, no writes; the rig's rest); remembered, so 1x brings one back-from-hide reset
        if (SpeedCut.Off && Leaf.On) { Interlocked.Increment(ref SpeedHides); return Remember(s_slots.GetValue(charState, _ => new StateSlot()), new ClothGate(ClothAction.Hide, Rule.HighSpeed, 1f)); }
        if (!Leaf.On || !s_readerOk || !RulesOn) return simulate;
        try
        {
            var slot = s_slots.GetValue(charState, _ => new StateSlot());
            if (slot.GateFrame == Lod.Frame && slot.SeenFrame == Lod.Frame && slot.Key != long.MinValue) return slot.Last;   // asked twice this frame
            Interlocked.Increment(ref Gates);
            if (!Prepare(slot, charState, key)) return Remember(slot, simulate);
            var gate = WithAir(slot, Decide(slot, charState));
            Count(gate.Rule);
            LogFirst(slot, gate);
            return Remember(slot, gate);
        }
        catch (Exception e) { Leaf.Exception("state gate", e); return simulate; }
    }

    /// <summary>The bead gate (WP-F): the same rules for any character with LEAF beads, cloth candidate or not, WITHOUT the auto-cloth copy
    /// rules and the window's Coats switch. The plugin's beads keep simulating while down / ragdolled / in bed (in the lying frame) and are
    /// limited by LOD only (ChainRig.cpp UpdateRig 2548-2625). Hide: LOD none or LEAF off; back from a hide = one reset. DtScale: the 10x
    /// cap only (ClothSpeedCap is the cape cloth's). Once per CharState per frame (cached); marks the character a LOD wearer.</summary>
    public static ClothGate BeadGate(object charState, long key = long.MinValue)
    {
        var simulate = new ClothGate(ClothAction.Simulate, Rule.None, 1f);
        if (SpeedCut.Off && Leaf.On)
        {   // physics while sped up: the beads hide too (back from a hide = one reset)
            Interlocked.Increment(ref SpeedHides);
            var s0 = s_slots.GetValue(charState, _ => new StateSlot());
            s0.BeadLast = new ClothGate(ClothAction.Hide, Rule.HighSpeed, 1f); s0.BeadFrame = Lod.Frame;
            return s0.BeadLast;
        }
        if (!Leaf.On || !s_readerOk || !RulesOn) return simulate;
        try
        {
            var slot = s_slots.GetValue(charState, _ => new StateSlot());
            slot.WantsBeads = true;
            if (slot.BeadFrame == Lod.Frame && slot.SeenFrame == Lod.Frame && slot.Key != long.MinValue) return slot.BeadLast;
            Interlocked.Increment(ref BeadGates);
            ClothGate g;
            if (!Prepare(slot, charState, key)) g = simulate;
            else g = WithAir(slot, DecideBeads(slot, charState));
            if (g.Rule > Rule.None && g.Rule < Rule.All) Interlocked.Increment(ref s_firedBeads[g.Rule]);
            LogFirstBeads(slot, g);
            slot.BeadLast = g; slot.BeadFrame = Lod.Frame;
            return g;
        }
        catch (Exception e) { Leaf.Exception("bead gate", e); return simulate; }
    }

    /// <summary>The rules' air flags of this frame onto a gate answer (defaults when the rules did not run: no facts / no world).</summary>
    static ClothGate WithAir(StateSlot slot, ClothGate g) =>
        slot.EvalFrame == Lod.Frame && slot.EvalOk ? g with { WorldWind = slot.EvalOut.WorldWind, BodyShare = slot.EvalOut.BodyShare } : g;

    /// <summary>WP-C's wind fade (the plugin's st.worldWind): the frame's rules answer for this CharState; false indoors. True when the state
    /// has not been evaluated (no LEAF wearer, no world), so wind stays as before.</summary>
    /// <summary>The character's id number ((slot &lt;&lt; 32) | generation) once a frame prepared its slot; long.MinValue before (2026-11-29, WasdLink).</summary>
    public static long IdNumOf(object charState) => s_slots.TryGetValue(charState, out var s) ? s.IdNum : long.MinValue;
    /// <summary>Whether this wearer is within the simulated-wearers limit and near enough (its LOD tier; 2026-12-28, FreeHang).</summary>
    public static bool Simulated(object charState) => !s_slots.TryGetValue(charState, out var s) || LodRules.Simulated(s.Tier);
    public static bool WorldWind(object charState) => s_slots.TryGetValue(charState, out var s) && s.EvalOk ? s.EvalOut.WorldWind : true;
    /// <summary>Whether this character is genuinely ragdolled in the simulation snapshot; falls back to <c>StatePosedRagdoll</c> only when no
    /// snapshot facts exist (Meitou 0.33+ stores any <c>IPoseModifier.ResolveBonePose</c> output in <c>PosedRagdoll</c>, even on standing characters).</summary>
    public static bool IsRagdoll(object charState) =>
        s_slots.TryGetValue(charState, out var s) && s.Facts is { } f ? f.Ragdoll : GameAccess.StatePosedRagdoll?.Invoke(charState) is not null;

    /// <summary>Offline check only: an indoors answer in place of the renderer's.</summary>
    public static Func<object, bool>? IndoorsForCheck;

    /// <summary>The slot's key, id and facts for this frame; false = no world / no key (the caller simulates, as before WP-B).</summary>
    static bool Prepare(StateSlot slot, object charState, long key)
    {
        double now = Now();
        if (now - s_lastHost > 0.5) { Interlocked.Increment(ref NoHost); return false; }   // no host frame lately (no world)
        if (slot.Key == long.MinValue) slot.Key = key != long.MinValue ? key : KeyOf(charState);
        if (slot.Key == long.MinValue) return false;
        if (slot.IdNum == long.MinValue)
        {
            var (sl, g) = GameAccess.KeyToId(slot.Key);
            slot.IdNum = GameAccess.IdNumber(sl, g);
            slot.LodId = unchecked((uint)(slot.IdNum * 2654435761L >> 7));
        }
        if (slot.SeenFrame != Lod.Frame)
        {
            slot.SeenFrame = Lod.Frame;
            s_byId[slot.IdNum] = slot;
            slot.HasLeaf = HasLeaf(charState);
            slot.Facts = s_facts.TryGetValue(slot.IdNum, out var f) ? f : null;
        }
        return true;
    }

    /// <summary>The frame's rules step for this character (once per frame, whoever asks first). False: no facts (not in the snapshot).</summary>
    static bool Evaluate(StateSlot slot, object charState)
    {
        if (slot.EvalFrame == Lod.Frame) return slot.EvalOk;
        slot.EvalFrame = Lod.Frame;
        var f = slot.Facts;
        bool stale = s_epoch >= 0 && GameAccess.KeyEpoch(slot.Key) != s_epoch;
        if (stale) Interlocked.Increment(ref StaleKeys);
        slot.EvalStale = stale;
        slot.EvalOk = f is not null || stale;
        if (!slot.EvalOk) return false;
        bool fresh = slot.Fresh;
        var i = AttachIn.Default;
        i.SaveLoading = stale;
        i.LodTier = slot.Tier;
        // Paused = the game time did not move since this character's last step. Meitou's IsPaused alone is wrong here: the agent channel's
        // `step n` (the bench) advances a paused game by n ticks, and the cloth must follow those (ClothClock: n / 30 s). A stepped frame
        // runs at 1x; Speed is 0 while paused.
        double game = ClothClock.GameSeconds;
        bool advanced = game > slot.LastGame;
        if (advanced || double.IsNegativeInfinity(slot.LastGame)) slot.LastGame = game;
        i.Paused = !advanced && !fresh;
        i.GameSpeed = ClothClock.Speed > 0 ? (float)ClothClock.Speed : advanced ? 1f : 0f;
        if (f is not null)
        {
            i.Dead = f.Dead;
            // Meitou 0.33+ writes any IPoseModifier.ResolveBonePose output into CharState.PosedRagdoll (campfires, dynamic idles, active ragdoll),
            // so trust the simulation snapshot's f.Ragdoll instead of PosedRagdoll != null.
            i.Ragdoll = f.Ragdoll;
            i.Carried = f.Carried;
            // carrying someone does not stop anything (2026-12-12, a player: "when you pick people up your backpack straps stop moving"). The
            // original-game plugin never fills this signal (ChainRig.cpp "they stay false"), so i.Carrying stays false here too; the rule
            // itself stays in AttachState.h / CopyRule. There is no capsule for the carried body.
            i.Down = f.Down && !f.Dead && !f.Carried;   // Meitou's Down includes dead and carried; those have their own rules
            i.InBed = f.InBed || f.Imprisoned;          // the plugin's "in bed / prison" (SafeCharStates)
            i.OnMachine = f.Operating && !f.Moving;
        }
        // indoors: the renderer's own interior answer for this character (CharState.Interior); unknown = outdoors
        var indoors = IndoorsForCheck ?? GameAccess.StateIndoors;
        if (indoors is not null) { try { i.Indoors = indoors(charState); } catch { i.Indoors = false; } }
        slot.EvalIn = i;
        slot.EvalOut = Step(slot, i, (float)game);
        slot.EvalFresh = fresh;
        slot.Fresh = false;
        return true;
    }

    /// <summary>dt x this so the solver gets at most `cap` x real time (the plugin: dt = real dt x min(speed, 10) x cap / min(speed, 10)).
    /// Meitou's cloth dt is game time (real dt x the game's speed), so the ratio is taken against the game's own speed.</summary>
    static float SpeedScale(in AttachIn i, float cap)
    {
        float game = float.IsFinite(i.GameSpeed) && i.GameSpeed > 0 ? i.GameSpeed : 1f;
        return game > cap ? cap / game : 1f;
    }

    static ClothGate Remember(StateSlot s, ClothGate g) { s.Last = g; s.GateFrame = Lod.Frame; return g; }

    static ClothGate Decide(StateSlot slot, object charState)
    {
        // the LEAF window's switches (WP-I, LeafLive.Current: one immutable record, safe here): LEAF off stops everything (the chest too),
        // Auto-cloth off stops the cloth only (the plugin's AutoClothRoute=off). Both show the still mesh; switching back on resets from rest.
        var live = LeafLive.Current;
        if (!live.Enabled) return Make(slot, ClothAction.Hide, Rule.LeafOff, 1f);
        if (!live.AutoCloth) return Make(slot, ClothAction.Hide, Rule.AutoClothOff, 1f);
        // the rules step for every character, candidate or not (the header: "feed it every frame"; the bead gate shares it)
        if (!Evaluate(slot, charState)) return Make(slot, ClothAction.Simulate, Rule.NoFacts, 1f);   // not in the snapshot (an editor / portrait body)
        bool stale = slot.EvalStale, fresh = slot.EvalFresh;
        var i = slot.EvalIn; var o = slot.EvalOut;
        // G6: not a candidate -> the still mesh; a new candidate comes in through "back from hide" (a reset)
        if (!stale && !Lod.Candidates.Contains(slot.IdNum)) return Make(slot, ClothAction.Hide, Rule.NotCandidate, 1f);
        float cap = ClothSpeedCap > 0f ? MathF.Min(ClothSpeedCap, Params.MaxSpeed) : Params.MaxSpeed;
        float dtScale = SpeedScale(i, cap);
        switch ((AttachAction)o.Action)
        {
            case AttachAction.Destroy: return Make(slot, ClothAction.Reset, stale ? Rule.StaleWorld : o.Rule, 1f);
            case AttachAction.Hide: return Make(slot, ClothAction.Hide, o.Rule, 1f);
        }
        if (!o.CopiesAllowed)
        {   // the plugin's copy rules: down / ragdoll / bed / carried / carrying / machine / dead, and 3 s after getting up
            int cr = AttachRules.CopyRule(i);
            return Make(slot, ClothAction.Hide, cr != Rule.None ? cr : Rule.CopyWait, 1f);
        }
        if (slot.Last.Action == ClothAction.Hide) return Make(slot, ClothAction.Reset, Rule.BackFromHide, dtScale);
        switch ((AttachAction)o.Action)
        {
            case AttachAction.Freeze: return new ClothGate(ClothAction.Freeze, o.Rule, dtScale);
            // a slot's first frame: the header's "resume" (never active before) -> its drivers are fresh anyway, so no drop and rebuild
            case AttachAction.Reset when fresh && o.Rule == Rule.Resume: return new ClothGate(ClothAction.Simulate, Rule.None, dtScale);
            case AttachAction.Reset: return new ClothGate(ClothAction.Reset, o.Rule, dtScale);
        }
        if (LodRules.Simulated(slot.Tier) && Lod.HoldFrame(slot.Tier, slot.LodId, ref slot.ClothBeat))
        {
            Interlocked.Increment(ref Lod.RateSkips);
            return new ClothGate(ClothAction.Freeze, Rule.RateSkip, dtScale);
        }
        return new ClothGate(ClothAction.Simulate, o.Rule, dtScale);
    }

    static ClothGate DecideBeads(StateSlot slot, object charState)
    {
        if (!LeafLive.Current.Enabled) return new ClothGate(ClothAction.Hide, Rule.LeafOff, 1f);
        if (!Evaluate(slot, charState)) return new ClothGate(ClothAction.Simulate, Rule.NoFacts, 1f);
        var o = slot.EvalOut;
        float dtScale = SpeedScale(slot.EvalIn, Params.MaxSpeed);
        switch ((AttachAction)o.Action)
        {
            case AttachAction.Destroy: return new ClothGate(ClothAction.Reset, slot.EvalStale ? Rule.StaleWorld : o.Rule, 1f);
            case AttachAction.Hide: return new ClothGate(ClothAction.Hide, o.Rule, 1f);
        }
        if (slot.BeadLast.Action == ClothAction.Hide) return new ClothGate(ClothAction.Reset, Rule.BackFromHide, dtScale);
        switch ((AttachAction)o.Action)
        {
            case AttachAction.Freeze: return new ClothGate(ClothAction.Freeze, o.Rule, dtScale);
            case AttachAction.Reset when slot.EvalFresh && o.Rule == Rule.Resume: return new ClothGate(ClothAction.Simulate, Rule.None, dtScale);
            case AttachAction.Reset: return new ClothGate(ClothAction.Reset, o.Rule, dtScale);
        }
        if (LodRules.Simulated(slot.Tier) && Lod.HoldFrame(slot.Tier, slot.LodId, ref slot.BeadBeat))
            return new ClothGate(ClothAction.Freeze, Rule.RateSkip, dtScale);
        return new ClothGate(ClothAction.Simulate, o.Rule, dtScale);   // copy rules (down, bed...) show as the rule, the beads simulate (lying)
    }

    static void LogFirstBeads(StateSlot s, ClothGate g)
    {
        int r = g.Rule;
        if (r <= Rule.None || r >= Rule.All || r is Rule.LodFrozen or Rule.LodNone or Rule.RateSkip or Rule.Paused) return;
        if (s.BeadLast.Rule == r && s.BeadLast.Action == g.Action) return;
        if (s.BeadLogs[r] >= 3) return;
        s.BeadLogs[r]++;
        Leaf.Log(Strings.Format("state.rule_beads", s.Who, Rule.Name(r), g.Action.ToString().ToLowerInvariant()));
    }

    static LeafAttachParams s_nativeParams; static bool s_haveNativeParams;
    public static long NativeSteps, MirrorSteps;

    /// <summary>The rules through leafcore (one leaf_attach per character); the C# mirror only if leafcore refuses (logged).</summary>
    static AttachOut Step(StateSlot slot, in AttachIn i, float now)
    {
        if (!slot.HTried)
        {
            slot.HTried = true;
            nint h = LeafCore.leaf_attach_create();
            if (h != 0) slot.H = new AttachHandle(h);
            else Leaf.LogRule("attach refused", Strings.Format("state.native_refused", slot.Who, LeafCore.LastError()));
        }
        if (slot.H is { } handle)
        {
            if (!s_haveNativeParams) { s_nativeParams = AttachRules.Native(Params); s_haveNativeParams = true; }
            if (AttachRules.StepNative(handle, s_nativeParams, i, now, out var o)) { Interlocked.Increment(ref NativeSteps); return o; }
            Leaf.LogRule("attach refused", Strings.Format("state.native_refused", slot.Who, LeafCore.LastError()));
            slot.H = null;   // dead handle: the mirror takes over for this character from its own (fresh) state
        }
        Interlocked.Increment(ref MirrorSteps);
        return AttachRules.Step(slot.A, Params, i, now);
    }

    static ClothGate Make(StateSlot slot, ClothAction a, int rule, float dtScale) => new(a, rule, dtScale);

    static void Count(int rule) { if (rule > Rule.None && rule < Rule.All) Interlocked.Increment(ref s_fired[rule]); }

    static void LogFirst(StateSlot s, ClothGate g)
    {
        int r = g.Rule;
        if (r <= Rule.None || r >= Rule.All || r is Rule.LodFrozen or Rule.LodNone or Rule.RateSkip or Rule.Paused) return;
        if (s.Last.Rule == r && s.Last.Action == g.Action) return;   // a change, not every frame of it
        if (s.RuleLogs[r] >= 3) return;
        s.RuleLogs[r]++;
        Leaf.Log(Strings.Format("state.rule", s.Who, Rule.Name(r), g.Action.ToString().ToLowerInvariant()));
    }

    static bool HasLeaf(object charState)
    {
        if (AssumeLeafForCheck) return true;
        var asset = GameAccess.StateAsset(charState);
        if (asset is null) return false;
        var rig = GameAccess.AssetRig(asset);
        return RigStore.ByRig.TryGetValue(rig, out _) || ChestRig.Of(rig) is not null;
    }

    /// <summary>The renderer's key for a state (one reverse lookup in its _states per CharState, cached in the slot).</summary>
    static long KeyOf(object state)
    {
        if (s_renderer is not { } r) return long.MinValue;
        Interlocked.Increment(ref KeyLookups);
        foreach (System.Collections.DictionaryEntry e in GameAccess.RendererStates(r))
            if (ReferenceEquals(e.Value, state)) return (long)e.Key;
        return long.MinValue;
    }

    /// <summary>P4: whether the chest spring lets go this frame (the cloth gate's hide: down, ragdoll, bed, carried, dead, not a candidate).</summary>
    public static bool ChestRelease(object charState, out int rule)
    {
        var g = Gate(charState);
        rule = g.Rule;
        return g.Action == ClothAction.Hide && g.Rule != Rule.AutoClothOff || g.Rule == Rule.StaleWorld;   // auto-cloth off keeps the chest
    }

    // ------------------------------------------------------------------------------------------ S11: the runaway rebuild guard
    public const int MaxBuildsPerWearer = 8, MaxBuildsAll = 120;
    public const double BuildWindow = 10;
    static readonly object s_buildLock = new();
    static readonly Queue<double> s_buildsAll = new();
    static readonly Dictionary<long, Queue<double>> s_buildsBy = new();

    /// <summary>ClothTable.For asks before it makes a state's drivers (a new look, a reset, a first pose). False: over the plugin's copy budget
    /// (ChainRig.cpp CopyBudgetOk: more than 8 builds for one wearer, or 120 in all, within 10 s); the wearer keeps its still mesh meanwhile.</summary>
    public static bool MayBuild(long key)
    {
        double now = Now();
        var (sl, g) = GameAccess.KeyToId(key);
        long id = key == long.MinValue ? long.MinValue : GameAccess.IdNumber(sl, g);
        lock (s_buildLock)
        {
            while (s_buildsAll.Count > 0 && now - s_buildsAll.Peek() > BuildWindow) s_buildsAll.Dequeue();
            if (!s_buildsBy.TryGetValue(id, out var q)) s_buildsBy[id] = q = new Queue<double>();
            while (q.Count > 0 && now - q.Peek() > BuildWindow) q.Dequeue();
            if (q.Count >= MaxBuildsPerWearer || s_buildsAll.Count >= MaxBuildsAll)
            {
                BuildsRefused++;
                Leaf.LogRule("rebuild guard", Strings.Format("state.rebuild_guard", GameAccess.IdText(key), q.Count, s_buildsAll.Count, BuildWindow, MaxBuildsPerWearer, MaxBuildsAll));
                return false;
            }
            q.Enqueue(now); s_buildsAll.Enqueue(now);
            if (s_buildsBy.Count > 512) foreach (var k in s_buildsBy.Where(kv => kv.Value.Count == 0).Select(kv => kv.Key).ToList()) s_buildsBy.Remove(k);
            return true;
        }
    }

    public static long Fired(int rule) => rule >= 0 && rule < Rule.All ? Interlocked.Read(ref s_fired[rule]) : 0;
}
