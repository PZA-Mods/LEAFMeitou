// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// WP-B (parity checklist 2026-11-16, rows L1, L3, G6): who gets cloth physics this frame, and how often.
//
// Two layers, as in the RE_Kenshi plugin (LEAF fdcf0b8, read only):
//   1. CANDIDATES (G6, ChainRig.cpp ClothScanTick 3726-3775): the player's characters nearest the camera, the nearest 6 taken, one already taken
//      kept while it is among the nearest 9, and kept 15 s after it drops out (copies were rebuilt every few seconds as the camera moved).
//      Everyone else keeps Meitou's still mesh (the gate's "hide": nothing written). PlayersOnly = false is Meitou's 0.3.0 behaviour (every
//      drawn wearer, nearest 6): the user's call (checklist G6), not decided here; the plugin's rule is the default (the user: "parity now").
//   2. TIERS (L1, LodPolicy.h through LodFrame, ChainRig.cpp 7621-7660): full / 30 Hz / 15 Hz / frozen / none by camera distance, with the
//      hysteresis band, the downgrade hold, the squad bonus, the incumbent bonus, LodMaxChars, the frame-budget governor (LodBudgetMs).
//      On screen = true, as in the plugin ("not proven yet", L2). Particles 0: the plugin's particle cap is a bead / cape budget, and Meitou's
//      cloth is the auto-rig (the plugin's auto-cloth has no particle cap).
//
// LodRules below is a line-for-line C# mirror of LEAF\src\LodPolicy.h, a STAND-IN until WP-0's leafcore slice 2 (leaf_lod_*) lands; then
// LodRules.Decide / BudgetFeed / ShouldStep call leafcore and the mirror stays only in the offline check (a differential test, falsifier: any
// tier that differs). float arithmetic on purpose (the header's).
using System.Numerics;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

public enum LodTier { None = 0, Frozen = 1, Hz15 = 2, Hz30 = 3, Full = 4 }

public sealed class LodParams
{
    public int MaxSimulated = 6, MaxParticles = 600;
    public float FullDist = 250f, Hz30Dist = 500f, Hz15Dist = 900f, DrawDist = 1500f;   // world units, 10 per metre
    public float Hyst = 0.12f, MinHold = 0.5f, SquadBonus = 0.75f, IncumbentBonus = 0.85f, BudgetMs = 2.0f;
}

public struct LodCharIn
{
    public uint Id; public float Dist; public bool OnScreen, PlayerSquad, HasLeaf; public int Particles;
}

public sealed class LodCounters
{
    public long NoLeaf, BadDist, Offscreen, Held, CapCount, CapParticles, CapBudget, Overflow, BudgetDown, BudgetUp;
}

/// <summary>The policy's memory (LodPolicy.h Policy).</summary>
public sealed class LodPolicy
{
    public const int MaxChars = 64;
    public struct Slot { public uint Id; public int Tier; public float Since; }
    public readonly Slot[] St = new Slot[MaxChars];
    public int N;
    public int BudgetCap = -1;
    public float Ms, LastAdjust = -1e9f;
    public bool HaveMs;
    public readonly LodCounters C = new();
}

/// <summary>LEAF\src\LodPolicy.h in C# (stand-in for leaf_lod_*).</summary>
public static class LodRules
{
    public static bool Simulated(int t) => t >= (int)LodTier.Hz15;
    public static string TierName(int t) => t switch { 4 => "full", 3 => "30 Hz", 2 => "15 Hz", 1 => "frozen", _ => "none" };
    static bool Fin(float v) => !float.IsNaN(v) && v < 3e38f && v > -3e38f;   // the header's v == v && ... (NaN fails)

    public static int DistTier(float d, int prev, LodParams p)
    {
        float h = Fin(p.Hyst) ? p.Hyst : 0f; if (h < 0f) h = 0f; if (h > 0.5f) h = 0.5f;
        Span<float> b = stackalloc float[4] { p.FullDist, p.Hz30Dist, p.Hz15Dist, p.DrawDist };
        Span<int> better = stackalloc int[4] { 4, 3, 2, 1 };
        for (int k = 0; k < 4; ++k)
        {
            float edge = prev >= better[k] ? b[k] * (1.0f + h) : b[k] * (1.0f - h);
            if (d <= edge) return better[k];
        }
        return 0;
    }

    static int FindSlot(LodPolicy P, uint id)
    {
        for (int i = 0; i < P.N; ++i) if (P.St[i].Id == id) return i;
        return -1;
    }

    public static void BudgetFeed(LodPolicy P, LodParams p, float leafMs, float now, float dt)
    {
        if (P.BudgetCap < 0 || P.BudgetCap > p.MaxSimulated) P.BudgetCap = p.MaxSimulated;
        if (!Fin(leafMs) || leafMs < 0f || !(dt > 0f) || !Fin(now)) return;
        if (!P.HaveMs) { P.Ms = leafMs; P.HaveMs = true; }
        else { float a = 1.0f - MathF.Exp(-(dt < 1.0f ? dt : 1.0f) / 1.0f); P.Ms += (leafMs - P.Ms) * a; }
        if (!(p.BudgetMs > 0f)) { P.BudgetCap = p.MaxSimulated; return; }
        if (now - P.LastAdjust < 2.0f && now >= P.LastAdjust) return;
        if (P.Ms > p.BudgetMs && P.BudgetCap > 1) { --P.BudgetCap; P.LastAdjust = now; ++P.C.BudgetDown; }
        else if (P.Ms < 0.5f * p.BudgetMs && P.BudgetCap < p.MaxSimulated) { ++P.BudgetCap; P.LastAdjust = now; ++P.C.BudgetUp; }
    }

    public static void Decide(LodPolicy P, LodParams p, ReadOnlySpan<LodCharIn> input, float now, Span<int> output)
    {
        int n = input.Length;
        if (P.BudgetCap < 0 || P.BudgetCap > p.MaxSimulated) P.BudgetCap = p.MaxSimulated;
        int cap = p.MaxSimulated < P.BudgetCap ? p.MaxSimulated : P.BudgetCap;
        if (cap < 0) cap = 0;
        const int LIM = LodPolicy.MaxChars;
        Span<int> prevT = stackalloc int[LIM]; Span<float> prevSince = stackalloc float[LIM]; Span<float> score = stackalloc float[LIM];
        Span<int> order = stackalloc int[LIM]; int m = 0;
        for (int i = 0; i < n; ++i)
        {
            if (i >= LIM) { output[i] = 0; ++P.C.Overflow; continue; }
            int s = FindSlot(P, input[i].Id);
            prevT[i] = s >= 0 ? P.St[s].Tier : 0;
            prevSince[i] = s >= 0 ? P.St[s].Since : now;
            float d = input[i].Dist;
            int t;
            if (!input[i].HasLeaf) { t = 0; ++P.C.NoLeaf; }
            else if (!Fin(d) || d < 0f) { t = 0; ++P.C.BadDist; }
            else
            {
                t = DistTier(d, prevT[i], p);
                if (!input[i].OnScreen && t > 1) { t = 1; ++P.C.Offscreen; }
                if (input[i].OnScreen && t < prevT[i] && Simulated(t) && Fin(now) && now - prevSince[i] < p.MinHold && now >= prevSince[i])
                { t = prevT[i]; ++P.C.Held; }
            }
            output[i] = t;
            if (Simulated(t))
            {
                float sc = d;
                if (input[i].PlayerSquad) sc *= Fin(p.SquadBonus) && p.SquadBonus > 0f ? p.SquadBonus : 1.0f;
                if (Simulated(prevT[i])) sc *= Fin(p.IncumbentBonus) && p.IncumbentBonus > 0f ? p.IncumbentBonus : 1.0f;
                score[i] = sc; order[m++] = i;
            }
        }
        for (int a = 1; a < m; ++a)
        {
            int v = order[a]; int b = a - 1;
            while (b >= 0 && score[order[b]] > score[v]) { order[b + 1] = order[b]; --b; }
            order[b + 1] = v;
        }
        long parts = 0;
        for (int r = 0; r < m; ++r)
        {
            int i = order[r];
            if (r >= cap)
            {
                output[i] = 1;
                if (r >= p.MaxSimulated) ++P.C.CapCount; else ++P.C.CapBudget;
                continue;
            }
            int pc = input[i].Particles > 0 ? input[i].Particles : 0;
            if (parts + pc > (long)(p.MaxParticles > 0 ? p.MaxParticles : 0)) { output[i] = 1; ++P.C.CapParticles; continue; }
            parts += pc;
        }
        Span<LodPolicy.Slot> ns = stackalloc LodPolicy.Slot[LIM]; int nn = 0;
        for (int i = 0; i < n && i < LIM; ++i)
        {
            bool dup = false;
            for (int k = 0; k < nn; ++k) if (ns[k].Id == input[i].Id) { dup = true; break; }
            if (dup) continue;
            ns[nn].Id = input[i].Id; ns[nn].Tier = output[i];
            ns[nn].Since = output[i] != prevT[i] ? now : prevSince[i];
            ++nn;
        }
        for (int k = 0; k < nn; ++k) P.St[k] = ns[k];
        P.N = nn;
    }

    public static bool ShouldStep(int t, uint frame, uint id) => t switch
    {
        4 => true,
        3 => ((frame + id) & 1u) == 0,
        2 => ((frame + id) & 3u) == 0,
        _ => false,
    };
}

/// <summary>G6: the plugin's cloth candidates (ChainRig.cpp ClothScanTick): nearest MaxChars player characters, kept up to KeepChars, 15 s grace.</summary>
public sealed class ClothCandidates
{
    public const int MaxChars = 6, KeepChars = 9;
    public const double GraceSeconds = 15;
    public int Limit = MaxChars;
    public bool Uncapped;
    public static int KeepFor(int max) => Math.Min(LodPolicy.MaxChars, max + Math.Max(3, max / 2));

    readonly Dictionary<long, double> _lastNear = new();   // id -> real seconds it was last among the nearest KeepChars
    readonly HashSet<long> _set = new();
    public long Added, Dropped, GraceKeeps;

    public bool Contains(long id) => _set.Contains(id);
    public int Count => _set.Count;

    /// <summary>One scan (the plugin's runs once a second; this one every frame, same result for a still camera). ids / d2 / eligible: the
    /// drawn characters, their squared camera distance and whether they may be candidates (players only, or all). present: still in the world.</summary>
    public void Scan(ReadOnlySpan<long> ids, ReadOnlySpan<float> d2, ReadOnlySpan<bool> eligible, double now, Action<long, string>? log = null)
    {
        var seen = new HashSet<long>();
        int keepLimit = KeepChars;
        if (Uncapped)
        {
            for (int i = 0; i < ids.Length; ++i)
            {
                if (!eligible[i] || !float.IsFinite(d2[i])) continue;
                long id = ids[i];
                if (!_set.Contains(id)) { _set.Add(id); Added++; log?.Invoke(id, "added (uncapped)"); }
                seen.Add(id);
                _lastNear[id] = now;
            }
        }
        else
        {
            int maxC = Math.Clamp(Limit, 1, LodPolicy.MaxChars);
            keepLimit = KeepFor(maxC);
            Span<int> best = stackalloc int[keepLimit]; int nBest = 0;
            for (int i = 0; i < ids.Length; ++i)
            {
                if (!eligible[i] || !float.IsFinite(d2[i])) continue;
                if (nBest < keepLimit) { best[nBest++] = i; continue; }
                int worst = 0; for (int k = 1; k < nBest; ++k) if (d2[best[k]] > d2[best[worst]]) worst = k;
                if (d2[i] < d2[best[worst]]) best[worst] = i;
            }
            for (int a = 1; a < nBest; ++a)
                for (int j = a; j > 0 && d2[best[j]] < d2[best[j - 1]]; --j) (best[j], best[j - 1]) = (best[j - 1], best[j]);
            for (int r = 0; r < nBest; ++r)
            {
                long id = ids[best[r]];
                bool had = _set.Contains(id);
                if (!had && r >= maxC) continue;   // beyond maxC..keepLimit: kept if already in, never added
                if (!had) { _set.Add(id); Added++; log?.Invoke(id, "added (among the nearest " + maxC + ")"); }
                seen.Add(id);
                _lastNear[id] = now;
            }
        }
        var present = new HashSet<long>();
        for (int i = 0; i < ids.Length; ++i) if (eligible[i]) present.Add(ids[i]);
        List<long>? drop = null;
        foreach (long id in _set)
        {
            if (seen.Contains(id)) continue;
            if (present.Contains(id) && _lastNear.TryGetValue(id, out var t) && now - t < GraceSeconds) { GraceKeeps++; continue; }
            (drop ??= []).Add(id);
        }
        if (drop is null) return;
        foreach (long id in drop)
        {
            _set.Remove(id); _lastNear.Remove(id); Dropped++;
            log?.Invoke(id, present.Contains(id) ? "dropped (not among the nearest " + keepLimit + " for " + GraceSeconds + " s)" : "dropped (gone)");
        }
    }

    public void Clear() { _set.Clear(); _lastNear.Clear(); }
}

/// <summary>The LOD frame: candidates, then tiers over the candidates that wear LEAF cloth (host thread, once a frame, before the poses).
/// The tiers come from leafcore's leaf_lod_* (ABI 4, WP-0 slice 2: LodPolicy.h itself); LodRules is the logged fallback and the check's reference.</summary>
public static unsafe class Lod
{
    static LodHandle? s_native; static bool s_nativeTried;
    public static bool Native => s_native is not null;
    static LeafLodParams NativeParams() => new()
    {
        Size = (uint)sizeof(LeafLodParams), MaxSimulated = Params.MaxSimulated, MaxParticles = Params.MaxParticles, FullDist = Params.FullDist,
        Hz30Dist = Params.Hz30Dist, Hz15Dist = Params.Hz15Dist, DrawDist = Params.DrawDist, Hyst = Params.Hyst, MinHold = Params.MinHold,
        SquadBonus = Params.SquadBonus, IncumbentBonus = Params.IncumbentBonus, BudgetMs = Params.BudgetMs,
    };

    /// <summary>Whether tier t steps on this frame (leaf_lod_should_step; the mirror without leafcore).</summary>
    public static bool ShouldStep(int tier, uint frame, uint id) => Native ? LeafCore.leaf_lod_should_step(tier, frame, id) != 0 : LodRules.ShouldStep(tier, frame, id);

    /// <summary>The counters the 60 s line prints (leafcore's when it decides, else the mirror's).</summary>
    public static (LodCounters C, int BudgetCap, float Ms) Counters()
    {
        if (s_native is not { } h) return (Policy.C, Policy.BudgetCap, Policy.Ms);
        var n = new LeafLodCounters { Size = (uint)sizeof(LeafLodCounters) };
        LeafCore.leaf_lod_get_counters(h, &n);
        var c = new LodCounters { NoLeaf = n.NoLeaf, BadDist = n.BadDist, Offscreen = n.Offscreen, Held = n.Held, CapCount = n.CapCount, CapParticles = n.CapParticles,
            CapBudget = n.CapBudget, Overflow = n.Overflow, BudgetDown = n.BudgetDown, BudgetUp = n.BudgetUp };
        return (c, n.BudgetCap, n.Ms);
    }

    /// <summary>A new world (S7) or the offline check: forget every tier.</summary>
    public static void ResetPolicy() { s_native?.Dispose(); s_native = null; s_nativeTried = false; Policy.N = 0; Policy.BudgetCap = -1; Policy.HaveMs = false; }

    public static readonly LodParams Params = new();
    public static readonly LodPolicy Policy = new();
    public static readonly ClothCandidates Candidates = new();
    public static bool On = true;            // LEAF.ini Lod
    public static bool PlayersOnly = true;
    public static bool Uncapped;
    public static int CapChars = ClothCandidates.MaxChars;
    static bool s_capLogged;

    /// <summary>Updates the simulation cap from Settings > Mods (off by default; configurable 1..64 cap). Logs changes.</summary>
    public static void SetCap(bool uncap, float maxChars)
    {
        int cap = float.IsFinite(maxChars) ? Math.Clamp((int)MathF.Round(maxChars), 1, LodPolicy.MaxChars) : ClothCandidates.MaxChars;
        if (uncap == Uncapped && cap == CapChars && s_capLogged) return;
        Uncapped = uncap;
        CapChars = cap;
        Candidates.Uncapped = uncap;
        Candidates.Limit = cap;
        Params.MaxSimulated = cap;
        s_capLogged = true;
        Leaf.Log(Strings.Format("log.sim_cap", uncap ? "uncapped (all eligible characters simulated)"
            : $"max {cap} characters (keep {ClothCandidates.KeepFor(cap)})"));
    }

    /// <summary>The Settings > Mods "Cloth on" choice -> PlayersOnly (2026-11-30): "Everyone nearby" (exactly) = every wearer; anything else,
    /// junk or null = the player's characters (the plugin's rule, the default). Logs a change. Returns PlayersOnly.</summary>
    public static bool SetScope(string? choice)
    {
        bool players = !string.Equals(choice, "Everyone nearby", StringComparison.Ordinal);
        if (players != PlayersOnly || !s_scopeLogged)
        {
            PlayersOnly = players; s_scopeLogged = true;
            Leaf.Log(Strings.Format("log.cloth_on", players ? "your characters only (the plugin's rule)"
                : "everyone nearby: the " + ClothCandidates.MaxChars + " wearers nearest the camera, your squad first (counted " + SquadNearer.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " x nearer)"));
        }
        return PlayersOnly;
    }
    static bool s_scopeLogged;

    /// <summary>With NPCs in, the player's characters count as this much nearer in the candidate scan (the tiers' SquadBonus, 0.75).</summary>
    public const float SquadNearer = 0.75f;

    /// <summary>One character's say in the candidate scan (pure; the fuzz drives it): eligible = the player's (players only) or a LEAF wearer
    /// (everyone), and its squared distance, shrunk by SquadNearer^2 for the player's characters when NPCs are in (so the squad keeps its
    /// cloth in a crowd). A non-finite distance is the farthest.</summary>
    public static (bool Eligible, float D2) Weigh(bool isPlayer, bool hasLeaf, float d2, bool playersOnly)
    {
        if (!float.IsFinite(d2) || d2 < 0f) d2 = float.MaxValue;
        if (playersOnly) return (isPlayer, d2);
        return (hasLeaf, isPlayer && d2 < float.MaxValue ? d2 * SquadNearer * SquadNearer : d2);
    }
    /// <summary>LEAF.ini LodRateSkip (default 0): the plugin's 30 / 15 Hz frame skipping by distance. Off (2026-11-27, the poncho stutter): on
    /// Meitou the strategy camera sits 30-60 m out, so those tiers stepped the cloth every 2nd / 4th frame and held it between (the user: "as if
    /// it's fps is like, 10fps"); a step costs ~0.013 ms, so every simulated tier steps on every drawn frame. The tiers still decide frozen / none.</summary>
    public static bool RateSkip;
    /// <summary>The Settings page's Cloth motion "Stepped with distance": the same frame skipping as LodRateSkip=1 (the look before the fix).</summary>
    public static volatile bool RateSkipPage;
    /// <summary>The Settings page's Stop-motion cloth (off by default; PZA's Post-FX pixel looks may switch it on): the cloth steps on beats
    /// of game time (<see cref="StopMotionFps"/> a second) and holds between, its time carried to the next beat.</summary>
    public static volatile bool StopMotion;
    public static float StopMotionFps = 12f;
    public const float StopMotionMinFps = 4f, StopMotionMaxFps = 30f;
    public static long StopMotionHolds;

    public static void SetStopMotion(bool on, float fps)
    {
        StopMotionFps = float.IsFinite(fps) ? Math.Clamp(fps, StopMotionMinFps, StopMotionMaxFps) : 12f;
        StopMotion = on;
    }

    /// <summary>The beat a game time falls in at the stop-motion rate (a paused game stays in its beat).</summary>
    public static long Beat(double gameSeconds, float fps) => double.IsFinite(gameSeconds) ? (long)Math.Floor(gameSeconds * fps) : long.MinValue;

    /// <summary>Whether a simulated wearer holds this frame: stop-motion between beats (bucket: the caller's own last beat), the plugin's rate
    /// tiers only with LodRateSkip=1, else never (every drawn frame steps).</summary>
    public static bool HoldFrame(int tier, uint lodId, ref long bucket)
    {
        if (StopMotion)
        {
            long b = Beat(ClothClock.GameSeconds, StopMotionFps);
            if (b == bucket) { Interlocked.Increment(ref StopMotionHolds); return true; }
            bucket = b;
            return false;
        }
        return (RateSkip || RateSkipPage) && !ShouldStep(tier, Frame, lodId);
    }   // G6: the plugin's rule (players only); false = every drawn wearer (Meitou 0.3.0). The user's call.
    public static uint Frame;
    public static long RateSkips;
    static double s_minSum, s_minPeak; static long s_minN;

    /// <summary>LEAF.ini's LOD keys (the plugin's Settings.cpp ranges); missing keys keep the plugin's defaults.</summary>
    public static void FromIni(IReadOnlyDictionary<string, string> ini)
    {
        On = Ini.Bool(ini, "Lod", true);
        RateSkip = Ini.Bool(ini, "LodRateSkip", false);
        Params.MaxSimulated = Math.Clamp(Ini.Int(ini, "LodMaxChars", 10), 1, 64);
        float full = Ini.Float(ini, "LodFullM", 25f, 1f, 2000f), m30 = Ini.Float(ini, "Lod30M", 50f, full, 2000f);
        float m15 = Ini.Float(ini, "Lod15M", 90f, m30, 2000f), draw = Ini.Float(ini, "LodDrawM", 150f, m15, 5000f);
        (Params.FullDist, Params.Hz30Dist, Params.Hz15Dist, Params.DrawDist) = (full * 10f, m30 * 10f, m15 * 10f, draw * 10f);
        Params.BudgetMs = Ini.Float(ini, "LodBudgetMs", 2f, 0f, 50f);
        Params.MaxParticles = int.MaxValue / 2;   // see the header note: no particle budget for auto-rig cloth
    }

    /// <summary>Tiers for the candidates that wear LEAF cloth. eye: the camera; wearers: (slot, position, player). Writes slot.Tier.</summary>
    public static void Decide(List<StateSlot> wearers, Vector3 eye, double now, float realDt, float leafMs)
    {
        Frame++;
        if (!On || Uncapped) { foreach (var s in wearers) s.Tier = (int)LodTier.Full; return; }
        if (!s_nativeTried)
        {
            s_nativeTried = true;
            nint h = LeafCore.leaf_lod_create();
            if (h != 0) s_native = new LodHandle(h);
            else Leaf.LogRule("lod refused", Strings.Format("lod.native_refused", LeafCore.LastError()));
        }
        var np = NativeParams();
        if (s_native is { } lh) LeafCore.leaf_lod_budget_feed(lh, &np, leafMs, (float)now, realDt);
        else LodRules.BudgetFeed(Policy, Params, leafMs, (float)now, realDt);
        if (float.IsFinite(leafMs) && leafMs >= 0 && leafMs < 10000) { s_minSum += leafMs; s_minN++; if (leafMs > s_minPeak) s_minPeak = leafMs; }
        int n = Math.Min(wearers.Count, LodPolicy.MaxChars);
        Span<LodCharIn> input = stackalloc LodCharIn[LodPolicy.MaxChars];
        Span<int> tiers = stackalloc int[LodPolicy.MaxChars];
        for (int i = 0; i < n; ++i)
        {
            var s = wearers[i];
            float d = s.Facts is { } f ? Vector3.Distance(eye, f.Position) : -1f;
            input[i] = new LodCharIn { Id = s.LodId, Dist = d, OnScreen = true, PlayerSquad = s.Facts?.IsPlayer ?? false, HasLeaf = true, Particles = 0 };
            s.LastDist = d;
        }
        bool decided = false;
        if (s_native is { } dh)
        {
            Span<LeafLodChar> nin = stackalloc LeafLodChar[LodPolicy.MaxChars];
            for (int i = 0; i < n; ++i)
                nin[i] = new LeafLodChar { Size = (uint)sizeof(LeafLodChar), Id = input[i].Id, Dist = input[i].Dist, OnScreen = input[i].OnScreen ? 1 : 0,
                    PlayerSquad = input[i].PlayerSquad ? 1 : 0, HasLeaf = input[i].HasLeaf ? 1 : 0, Particles = input[i].Particles };
            fixed (LeafLodChar* pi = nin) fixed (int* pt = tiers)
                decided = LeafCore.leaf_lod_decide(dh, &np, pi, n, (float)now, pt) == LeafCore.Ok;
            if (!decided) { Leaf.LogRule("lod refused", Strings.Format("lod.native_refused", LeafCore.LastError())); s_native = null; }
        }
        if (!decided) LodRules.Decide(Policy, Params, input[..n], (float)now, tiers[..n]);
        for (int i = 0; i < wearers.Count; ++i)
        {
            var s = wearers[i];
            int t = i < n ? tiers[i] : 0;
            if (t != s.Tier && s.TierLogs < 6)
            {
                s.TierLogs++;
                Leaf.Log(Strings.Format("lod.tier", s.Who, LodRules.TierName(s.Tier), LodRules.TierName(t),
                    (s.LastDist / 10f).ToString("0", System.Globalization.CultureInfo.InvariantCulture)));
            }
            s.Tier = t;
        }
    }

    /// <summary>The 60 s LOD line (ChainRig.cpp LodFrame 7663-7671).</summary>
    public static string Line(int simulated, int wearers)
    {
        var (c, cap, ms) = Counters(); var inv = System.Globalization.CultureInfo.InvariantCulture;
        string line = Strings.Format("lod.minute", simulated, wearers, Params.MaxSimulated, cap, ms.ToString("0.00", inv),
            (s_minN > 0 ? s_minSum / s_minN : 0).ToString("0.00", inv), s_minPeak.ToString("0.00", inv), s_minN, c.CapCount, c.CapBudget, c.Held,
            c.BadDist, c.Overflow, c.BudgetDown, c.BudgetUp, RateSkips, Candidates.Count, Candidates.Added, Candidates.Dropped,
            PlayersOnly ? "players only (the plugin's rule)" : "every wearer", Uncapped ? "UNCAPPED" : On ? "on" : "OFF (LEAF.ini Lod=0)", Native ? "leafcore" : "C# mirror",
            StopMotion ? "stop-motion " + StopMotionFps.ToString("0", inv) + "/s (" + StopMotionHolds.ToString(inv) + " held frames)"
                       : RateSkip || RateSkipPage ? "stepped with distance (30 / 15 Hz frame skipping" + (RateSkip ? ", LEAF.ini LodRateSkip=1)" : ")") : "smooth, every drawn frame");
        if (HeldCarry.Frames > 0) line += "; held cloth moved with the body: " + HeldCarry.Frames.ToString(inv) + " wearer-frames";
        if (FreeHang.Hung > 0) line += "; cloth kept moving on fallen wearers: " + FreeHang.Hung.ToString(inv) + " wearer-frames, " + FreeHang.Slept.ToString(inv) + " came to rest";
        s_minSum = 0; s_minN = 0; s_minPeak = 0;
        return line;
    }
}

/// <summary>A tiny reader for LEAF.ini's [LEAF] keys the state rules and LOD need (the plugin reads them with GetPrivateProfile*).</summary>
public static class Ini
{
    public static Dictionary<string, string> Read(string path)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return d;
        string section = "";
        foreach (var raw in File.ReadLines(path))
        {
            var l = raw.Trim();
            if (l.Length == 0 || l[0] is ';' or '#') continue;
            if (l[0] == '[') { section = l.Trim('[', ']'); continue; }
            if (!section.Equals("LEAF", StringComparison.OrdinalIgnoreCase)) continue;
            int eq = l.IndexOf('=');
            if (eq <= 0) continue;
            var v = l[(eq + 1)..]; int c = v.IndexOf(';'); if (c >= 0) v = v[..c];
            d[l[..eq].Trim()] = v.Trim();
        }
        return d;
    }
    public static bool Bool(IReadOnlyDictionary<string, string> d, string k, bool def) => d.TryGetValue(k, out var v) && int.TryParse(v, out var i) ? i != 0 : def;
    public static int Int(IReadOnlyDictionary<string, string> d, string k, int def) => d.TryGetValue(k, out var v) && int.TryParse(v, out var i) ? i : def;
    public static float Float(IReadOnlyDictionary<string, string> d, string k, float def, float lo, float hi) =>
        d.TryGetValue(k, out var v) && float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f) && float.IsFinite(f)
            ? Math.Clamp(f, lo, hi) : def;
}
