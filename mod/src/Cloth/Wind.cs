// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// WP-C: the game's wind for LEAF on Meitou (parity checklist 2026-11-16, rows W1-W6). The RE_Kenshi plugin's chain, step for step (LEAF src
// ChainRig.cpp WindSpeedAt / StormTick / WindDirection / PoseBoneCloth / UpdateRig's bead wind; Settings.cpp; WindModel.h; StormBoost.h;
// all read only). The maths is leafcore's (ABI 5: leaf_wind_*, leaf_motion_*, leaf_storm_* over the same headers), so the numbers are the
// plugin's; this file is only the Meitou glue:
//   - source: Meitou's WeatherWorld (GameAccess.Wind.cs). Speed = WindAt(x, z) at the wearer (the plugin's GameWorld::getWindSpeed(pos)), in
//     units/s, / 10 = m/s (F105); while a weather is FORCED at the camera (the bench), the camera weather's own speed (WindAt ignores a forced
//     weather; the forced one is what the player sees). Direction, name and strength = the camera weather (the plugin's active region weather).
//   - storm: StormBoost (on, StormBoostPct) over the camera weather's name and strength, read twice a second, faded with tau 4 s real time.
//   - direction: eased toward the weather's over 2 s (leaf_wind_turn_toward), read at most twice a second of LEAF's clock; wobble +-0.14 rad;
//     gusts +-WindGusts. WindSource=0 or no weather: the plugin's old invented sweep.
//   - auto-cloth (bone route, PoseBoneCloth): push = speed x WindScale x 0.6 x WindGust x 10 (model units / m) x node scale x AutoRigWind,
//     along the eased + wobbled direction. No indoor fade and no wearer motion on this route (as the plugin: the driver's own inertia carries
//     the body's motion). CapeWind is the hand-rig cape solver's (GridCloth) and is NOT applied here, as in the plugin.
//   - beads (UpdateRig): SharedWind (one value per LEAF step, built by the step's first wearer), the per-wearer indoor fade (0.5 s), the
//     wearer's MotionTrack and ApparentAccel with AirParams (BeadAirDrag, bodyShare x ApparentWind, WindGainForLegacy, accel cap 6 g).
// Direction convention: Meitou's own (x, z) = (cos h, sin h), the direction its dust and clouds drift (CloudDrift = wind x speed). The game's
// retargeted wind is Meitou's mirrored in z (Meitou's open issue, docs/formats/weather.md "Wind"); the cloth follows what Meitou DRAWS.
// LEAF.ini MeitouWindMirrorZ=1 flips it (bench only, in case the drawn dust says otherwise).
// Every rule logs: the settings line, the weather found / missing, storm on / off (+ 60 s while on), the 60 s direction line (the plugin's),
// and a 5 s line: source speed / direction, storm factor, pushes, the last push per wearer.
using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Text;
using Meitou.Data.World;
using PZA.LEAF.Meitou.Game;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

public static unsafe class Wind
{
    public const float UnitsPerMetre = 10f;        // model units per metre (BeadStep.h UNITS_PER_METRE_MODEL); Kenshi's / Meitou's wind is units/s
    public const float GravityMps2 = 9.81f;        // BeadStep.h GRAVITY_MPS2 (the bead accel cap)
    public const float TurnSeconds = 2f, WobbleRad = 0.14f, ReadEvery = 0.5f, StormTau = 4f, IndoorFade = 0.5f;
    static readonly float[] s_liveWind = [0.80f, 0.40f, 0.60f, 0.80f, 1.10f, 1.50f];   // Settings.cpp LIVE[level].wind (0 = custom: WindPct)
    static readonly float[] s_presetFactor = [0f, 0.5f, 1f, 1.6f];                    // Settings.cpp WIND_FACTOR (Off, Low, Normal, High)

    // ---- settings (LeafLive; refreshed when its generation changes)
    public sealed record Config(float WindScale, bool Source, float Gusts, float AutoRigWind, bool Apparent, float BeadAirDrag, bool StormOn,
        int StormPct, bool MirrorZ, int Level, int Preset);
    public static Config Cfg { get; private set; } = new(0.8f, true, 0.15f, 1f, true, 0.3f, true, 250, false, 3, 2);
    static int s_gen = int.MinValue;

    /// <summary>The settings from the page / window / LEAF.ini, as Settings.cpp computes windScale (Liveliness row or WindPct, x the preset).</summary>
    public static Config ReadConfig(int level, int preset, bool storm, Func<string, string?> ini)
    {
        float F(string k, float d, float lo, float hi) => ini(k) is { } v && float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float x) && float.IsFinite(x) ? Math.Clamp(x, lo, hi) : d;
        int I(string k, int d) => ini(k) is { } v && int.TryParse(v.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) ? x : d;
        level = Math.Clamp(level, 0, 5); preset = Math.Clamp(preset, 0, 3);
        float baseWind = level > 0 ? s_liveWind[level] : Math.Clamp(I("WindPct", 80) / 100f, 0f, 2f);
        return new Config(baseWind * s_presetFactor[preset], I("WindSource", 1) != 0, F("WindGusts", 0.15f, 0f, 0.5f), F("AutoRigWind", 1f, 0f, 6f),
            I("ApparentWind", 1) != 0, F("BeadAirDrag", 0.3f, 0f, 3f), storm, Math.Clamp(I("StormBoostPct", 250), 100, 500), I("MeitouWindMirrorZ", 0) != 0,
            level, preset);
    }

    // ---- the frame's shared values (built in Tick on the host thread; read by the pose workers through one reference)
    /// <summary>One frame's wind: LEAF's clock, the push direction (eased + wobbled; unit, ground), the bone gust (0.6 x WindGust) and the bead
    /// gust (WindGust), HaveDir (false = the old sweep), the storm factor, and the weather (null = none).</summary>
    public sealed record Frame(float Clock, float DirX, float DirZ, float GustBone, float GustBead, bool HaveDir, float Storm, WeatherWorld? World,
        bool Forced, float ForcedSpeed, Config Cfg);
    static volatile Frame s_frame = new(0, 1, 0, 0.6f, 1f, false, 1f, null, false, 0, Cfg);
    public static Frame Current => s_frame;

    // ---- state (host thread only)
    static LeafWindState s_state;
    static bool s_stateInit, s_haveTarget, s_dead, s_stormDead, s_stormWasOn, s_foundLogged, s_noneLogged, s_resolveLogged;
    static float s_tx = 1, s_tz = 0, s_readClock = -1, s_lastClock = -1, s_stormFactor = 1, s_stormTarget = 1, s_stormStrength;
    static string s_stormWeather = "", s_region = "";
    static Vector2 s_rawDir; static float s_cameraSpeed; static bool s_forced;
    static long s_stormReadMs, s_stormLogMs, s_minuteMs, s_fiveMs, s_lastRealMs;
    static int s_turnRefusals, s_stormLogs;
    public static long StormFrames, Ticks, NoWeatherTicks, Faults;

    // ---- counters for the 5 s line (any thread)
    public static long BonePushes, BeadPushes, CapePushes, ZeroPushes, SpeedFaults;
    static long s_bone0, s_bead0, s_cape0;
    const int MaxSampledPushes = 16;
    static int s_pushCount;   // maintained inside s_pushSampleLock (= s_lastPush.Count); Volatile-read outside as a cheap pre-check
    static readonly Dictionary<string, float> s_lastPush = new(StringComparer.Ordinal);
    static readonly object s_pushSampleLock = new();
    static readonly List<KeyValuePair<string, float>> s_pushDrain = new(MaxSampledPushes);

    static bool ShouldSamplePush() => Volatile.Read(ref s_pushCount) < MaxSampledPushes;

    static void RecordPush(string key, float value)
    {
        lock (s_pushSampleLock)
        {
            if (!s_lastPush.ContainsKey(key) && s_lastPush.Count >= MaxSampledPushes) return;
            s_lastPush[key] = value;   // latest value per sampled wearer (upsert, not first-push TryAdd)
            Volatile.Write(ref s_pushCount, s_lastPush.Count);
        }
    }

    /// <summary>Atomically drains and clears the sampled pushes (shared lock with RecordPush so a reset cannot race a push).</summary>
    internal static void DrainPushSamples(List<KeyValuePair<string, float>> into)
    {
        into.Clear();
        lock (s_pushSampleLock)
        {
            foreach (var kv in s_lastPush) into.Add(kv);
            s_lastPush.Clear();
            Volatile.Write(ref s_pushCount, 0);
        }
    }

    /// <summary>Real milliseconds (the plugin's GetTickCount64); the offline check replaces it.</summary>
    public static Func<long> RealMs = () => ClothClock.RealTime.ElapsedMilliseconds;

    static void InitState()
    {
        if (s_stateInit) return;
        s_stateInit = true;
        s_state = LeafCore.DefaultWindState();
    }

    /// <summary>Once a game frame on the host thread, after ClothClock.Update (HostPatches.FillPrefix, via W4): reads Meitou's weather, runs the
    /// storm factor and the direction's easing, and publishes the frame's values. Never throws.</summary>
    public static void Tick(object? host)
    {
        try
        {
            if (!s_resolveLogged)
            {
                s_resolveLogged = true;
                InstallProviders();
                var miss = GameAccess.ResolveWind();
                Leaf.Log(miss.Count == 0 ? Strings.Get("wind.resolved") : Strings.Format("wind.resolve_missing", string.Join(", ", miss)));
            }
            TickWith(GameAccess.WeatherOf(host), (float)ClothClock.GameSeconds);
        }
        catch (Exception e) { Interlocked.Increment(ref Faults); Leaf.Exception("wind tick", e); }
    }

    /// <summary>W4's wind hooks (ClothChar.WorldWind: the auto-cloth bone route; CapeChar.WorldWind: the hand-rig cape), set once; a hook
    /// someone else already set is left alone (logged).</summary>
    public static void InstallProviders()
    {
        bool cloth = ClothChar.WorldWind is null, cape = CapeChar.WorldWind is null;
        if (cloth) ClothChar.WorldWind = (c, p, s) => Push(p, s, c.Id);
        if (cape) CapeChar.WorldWind = (p, s) => CapePush(p, s);
        bool capeFor = CapeChar.WorldWindFor is null;
        if (capeFor) CapeChar.WorldWindFor = CapePushFor;
        WorldWindOf = States.WorldWind;   // WP-B (b1f0f4d): the frame's state rules' WorldWind (false indoors: CharState.Interior)
        Leaf.Log(Strings.Format("wind.providers", cloth ? "set" : "already set (kept)", cape ? "set" : "already set (kept)", capeFor ? "set" : "already set (kept)"));
    }

    /// <summary>The frame's work with the weather given (the offline check calls this with its own WeatherWorld and clock).</summary>
    public static void TickWith(WeatherWorld? world, float clock)
    {
        InitState();
        Ticks++;
        var feel = LeafLive.Current;
        if (feel.Gen != s_gen)
        {
            s_gen = feel.Gen;
            Cfg = ReadConfig(feel.Level, feel.WindPreset, feel.Storm, LeafLive.Effective);
            LogConfig();
        }
        var cfg = Cfg;
        long now = RealMs();
        float realDt = s_lastRealMs == 0 ? 0 : (now - s_lastRealMs) / 1000f;
        s_lastRealMs = now;
        float dt = s_lastClock < 0 ? 0 : clock - s_lastClock;
        if (!(dt >= 0) || dt > 10) dt = 0;
        s_lastClock = clock;

        if (world is null)
        {
            NoWeatherTicks++;
            if (!s_noneLogged) { s_noneLogged = true; Leaf.Log(Strings.Get("wind.no_weather")); }
        }
        else if (!s_foundLogged) { s_foundLogged = true; Leaf.Log(Strings.Get("wind.weather_found")); }

        // storm (StormTick): read twice a second real time, aim, fade over 4 s real time
        if (!s_stormDead && now - s_stormReadMs >= 500)
        {
            s_stormReadMs = now;
            if (world is not null)
            {
                try
                {
                    if (GameAccess.CameraWeatherOf(world) is { } cw)
                    {
                        s_stormWeather = cw.Name; s_stormStrength = cw.Strength; s_region = cw.Region;
                        s_rawDir = cw.Direction; s_cameraSpeed = cw.Speed; s_forced = cw.Forced;
                    }
                }
                catch (Exception e) { s_stormDead = true; s_stormTarget = 1; Leaf.Log(Strings.Format("wind.storm_fault", e.GetType().Name + ": " + e.Message)); }
            }
            s_stormTarget = s_stormDead ? 1f : LeafCore.StormTarget(cfg.StormOn, s_stormWeather, s_stormStrength, cfg.StormPct / 100f);
        }
        s_stormFactor = LeafCore.leaf_storm_approach(s_stormFactor, s_stormTarget, realDt, StormTau);
        bool on = s_stormTarget > 1.001f;
        if (s_stormFactor > 1.001f) StormFrames++;
        if (on != s_stormWasOn)
        {
            s_stormWasOn = on;
            if (s_stormLogs++ < 30)
                Leaf.Log(on ? Strings.Format("wind.storm_on", s_stormWeather, F2(s_stormStrength), F2(s_stormTarget), cfg.StormPct)
                            : Strings.Format("wind.storm_off", s_stormWeather, F2(s_stormStrength), F2(s_stormFactor), cfg.StormPct));
        }
        if (on && now - s_stormLogMs > 60000)
        {
            s_stormLogMs = now;
            Leaf.Log(Strings.Format("wind.storm_minute", F2(s_stormFactor), F2(s_stormTarget), s_stormWeather, F2(s_stormStrength), StormFrames));
        }

        // direction (WindDirection): Meitou's camera direction, read at most twice a second of LEAF's clock, eased over 2 s
        bool haveDir = false;
        if (cfg.Source && !s_dead && world is not null)
        {
            if (s_readClock < 0 || clock < s_readClock || clock - s_readClock > ReadEvery)
            {
                s_readClock = clock;
                try
                {
                    var d = world.Current.WindDirection;
                    s_tx = d.X; s_tz = cfg.MirrorZ ? -d.Y : d.Y; s_haveTarget = true;
                }
                catch (Exception e) { s_dead = true; Leaf.Log(Strings.Format("wind.dir_fault", e.GetType().Name + ": " + e.Message)); }
            }
            if (s_haveTarget)
            {
                int r;
                fixed (LeafWindState* ps = &s_state) r = LeafCore.leaf_wind_turn_toward(ps, s_tx, s_tz, dt, TurnSeconds);
                if (r == 0 && s_turnRefusals++ < 3) Leaf.Log(Strings.Format("wind.dir_refused", F3(s_tx), F3(s_tz)));
            }
            haveDir = s_state.HaveDir != 0;
        }
        float dx, dz, gustBone, gustBead;
        if (haveDir)
        {
            float wob = LeafCore.leaf_wind_wobble(clock, WobbleRad);
            fixed (LeafWindState* ps = &s_state) LeafCore.leaf_wind_push_dir(ps, wob, &dx, &dz);
            float g = LeafCore.leaf_wind_gust(clock, cfg.Gusts);
            gustBone = 0.6f * g; gustBead = g;
        }
        else
        {   // the plugin's old invented sweep (WindSource=0, or no weather)
            float ang = 0.6f + 0.35f * MathF.Sin(clock * 0.05f);
            dx = MathF.Cos(ang); dz = MathF.Sin(ang);
            gustBone = 0.6f + 0.4f * MathF.Sin(clock * 1.3f) * MathF.Sin(clock * 0.37f + 1.0f);
            gustBead = gustBone / 0.6f;
        }
        s_frame = new Frame(clock, dx, dz, gustBone, gustBead, haveDir, s_stormFactor, world, s_forced, s_cameraSpeed, cfg);

        if (now - s_minuteMs > 60000 && haveDir)
        {   // the plugin's 60 s direction line
            s_minuteMs = now;
            Leaf.Log(Strings.Format("wind.minute", F3(s_rawDir.X), F3(s_rawDir.Y), F3(s_tx), F3(s_tz), F3(s_state.DirX), F3(s_state.DirZ),
                (cfg.Gusts * 100).ToString("0", CultureInfo.InvariantCulture), cfg.MirrorZ ? "on" : "off"));
        }
        if (now - s_fiveMs >= 5000) { if (s_fiveMs != 0) FiveLine(); s_fiveMs = now; }
    }

    // ---- the wind speed at a place (WindSpeedAt): m/s x the storm factor; 0 without weather
    public static float SpeedAt(Frame f, float x, float z)
    {
        if (f.World is null) return 0f;
        float u;
        if (f.Forced) u = f.ForcedSpeed;
        else
        {
            try { u = f.World.WindAt(x, z).Speed; }
            catch { Interlocked.Increment(ref SpeedFaults); return 0f; }
        }
        float v = u / UnitsPerMetre * f.Storm;
        return float.IsFinite(v) && v > 0 ? v : 0f;
    }

    /// <summary>W2: the auto-cloth push for one driver step (PoseBoneCloth), scene units / s^2, for a wearer at world position
    /// <paramref name="pos"/> with node scale <paramref name="scale"/>. Zero with Wind Off, no weather or a calm.</summary>
    public static Vector3 Push(Vector3 pos, float scale, string who)
    {
        var f = s_frame;
        float speed = SpeedAt(f, pos.X, pos.Z);
        float w = BonePushMagnitude(speed, f.Cfg.WindScale, f.GustBone, scale, f.Cfg.AutoRigWind);
        Interlocked.Increment(ref BonePushes);
        if (w == 0) Interlocked.Increment(ref ZeroPushes);
        if (ShouldSamplePush()) RecordPush(who, w);
        return new Vector3(f.DirX * w, 0, f.DirZ * w);
    }

    /// <summary>The plugin's formula (ChainRig.cpp PoseBoneCloth): windSpeed (m/s, storm included) x windScale x gust (0.6 x WindGust) x 10 x
    /// node scale x AutoRigWind. Pure; the offline check compares it with a hand computation.</summary>
    public static float BonePushMagnitude(float speedMps, float windScale, float gustBone, float scale, float autoRigWind)
    {
        float w = speedMps * windScale * gustBone * UnitsPerMetre * scale * autoRigWind;
        return float.IsFinite(w) && w > 0 ? w : 0f;
    }

    // ---- W3: beads (apparent wind), for WP-F's BeadChar
    /// <summary>One bead wearer's air: the motion track (MotionTrack: smoothed velocity from absolute positions) and the indoor fade.</summary>
    public struct WearerAir
    {
        public LeafMotionTrack Track;
        public float Outdoor;
        public int MotionLogs;
        public bool Init;
    }

    sealed class SharedBox(float clock, LeafSharedWind value) { public readonly float Clock = clock; public readonly LeafSharedWind Value = value; }
    static LeafSharedWind s_shared;
    static bool s_sharedInit;
    static SharedBox? s_sharedBox;
    static readonly object s_sharedLock = new();

    /// <summary>Once per bead wearer per step, BEFORE the gate (as UpdateRig): the wearer's absolute position into its track. A teleport
    /// resets the velocity (logged, first 10 per wearer).</summary>
    public static LeafMotion Motion(ref WearerAir a, Vector3 absPos, float dt, string who)
    {
        if (!a.Init) { a.Track = LeafCore.DefaultMotionTrack(); a.Outdoor = 1f; a.Init = true; }
        int r;
        fixed (LeafMotionTrack* m = &a.Track) r = LeafCore.leaf_motion_update(m, null, absPos.X, absPos.Y, absPos.Z, dt);
        if (r == (int)LeafMotion.Teleport && a.MotionLogs < 10) { a.MotionLogs++; Leaf.Log(Strings.Format("wind.teleport", who)); }
        return r < 0 ? LeafMotion.Rejected : (LeafMotion)r;
    }

    /// <summary>Forget the wearer's velocity (the plugin's r.motion.Forget(): a freeze / reset / first snap).</summary>
    public static void Forget(ref WearerAir a)
    {
        if (!a.Init) return;
        fixed (LeafMotionTrack* m = &a.Track) LeafCore.leaf_motion_forget(m);
    }

    /// <summary>The bead push (scene units / s^2, horizontal) for one wearer this step: the plugin's UpdateRig wind. <paramref name="worldWind"/>
    /// and <paramref name="bodyShare"/> are the state rules' (AttachState: indoors = no world wind, ragdoll / carried = body share 0);
    /// <paramref name="worldPerModel"/> the wearer's node scale.</summary>
    public static (float Gx, float Gz) BeadPush(ref WearerAir a, Vector3 hip, float dt, bool worldWind, float bodyShare, float worldPerModel, string who)
    {
        if (!a.Init) { a.Track = LeafCore.DefaultMotionTrack(); a.Outdoor = 1f; a.Init = true; }
        var f = s_frame;
        float speed = SpeedAt(f, hip.X, hip.Z);
        var wearer = Shared(f, speed);
        float target = worldWind ? 1f : 0f;
        float k = dt > 0 ? MathF.Min(dt / IndoorFade, 1f) : 0f;
        a.Outdoor += (target - a.Outdoor) * k;
        if (!(a.Outdoor >= 0)) a.Outdoor = 0; if (a.Outdoor > 1) a.Outdoor = 1;
        wearer.Speed *= a.Outdoor;
        var air = BeadAir(f.Cfg, bodyShare, worldPerModel);
        float gx, gz;
        fixed (LeafMotionTrack* m = &a.Track) LeafCore.leaf_wind_apparent_accel(&wearer, m, &air, &gx, &gz);
        if (!float.IsFinite(gx + gz)) { gx = 0; gz = 0; }
        Interlocked.Increment(ref BeadPushes);
        if (ShouldSamplePush()) RecordPush("beads " + who, MathF.Sqrt(gx * gx + gz * gz));
        return (gx, gz);
    }

    /// <summary>The step's SharedWind: one value per LEAF step, built by the step's first wearer (bead or cape) with its own speed (F86).</summary>
    static LeafSharedWind Shared(Frame f, float speed)
    {
        // Fast path: SharedWindSet returns false when clock matches the already-computed value.
        if (Volatile.Read(ref s_sharedBox) is { } cached && cached.Clock == f.Clock)
            return cached.Value;
        lock (s_sharedLock)
        {
            if (s_sharedBox is { } b && b.Clock == f.Clock) return b.Value;
            if (!s_sharedInit) { s_shared = LeafCore.DefaultSharedWind(); s_sharedInit = true; }
            fixed (LeafSharedWind* sw = &s_shared) LeafCore.leaf_wind_shared_set(sw, f.Clock, f.DirX, f.DirZ, speed, f.GustBead);
            Volatile.Write(ref s_sharedBox, new SharedBox(f.Clock, s_shared));
            return s_shared;
        }
    }

    /// <summary>The hand-rig cape's wind for one step (W4's CapeChar.WorldWind): the plugin's UpdateRig cape input, f.wind = ApparentAccel(the
    /// step's SharedWind, capeAir) with capeAir = the beads' AirParams at bodyShare 0 (GridCloth's own inertia carries the body's motion;
    /// user vote 2026-11-04). So: windScale x 0.6 x 10 x wpm x speed (storm included) x WindGust along the eased direction, capped at 6 g.
    /// CapeWind is NOT in it: leafcore's cape step multiplies by its own CapeWind input (CapeStep.h GridTune / ChainFeed), as the plugin.
    /// Not yet: the per-wearer indoor fade (the plugin's outdoorAir needs the state rules' WorldWind for this wearer).</summary>
    public static Vector3 CapePush(Vector3 pos, float worldPerModel, string who = "cape") => CapeCore(pos, worldPerModel, 1f, who, null);

    static Vector3 CapeCore(Vector3 pos, float worldPerModel, float outdoor, string? who, string? prefix)
    {
        var f = s_frame;
        var wearer = Shared(f, SpeedAt(f, pos.X, pos.Z));
        wearer.Speed *= outdoor;   // the plugin's wearerWind.speed *= r.outdoorAir, before ApparentAccel (and its cap)
        var air = BeadAir(f.Cfg, 0f, worldPerModel);
        float gx, gz;
        LeafCore.leaf_wind_apparent_accel(&wearer, null, &air, &gx, &gz);
        if (!float.IsFinite(gx + gz)) { gx = 0; gz = 0; }
        Interlocked.Increment(ref CapePushes);
        if (ShouldSamplePush())
        {
            string label = who ?? (prefix is null ? "cape" : prefix + outdoor.ToString("0.00", CultureInfo.InvariantCulture) + ")");
            RecordPush(label, MathF.Sqrt(gx * gx + gz * gz));
        }
        return new Vector3(gx, 0, gz);
    }

    static readonly ConcurrentDictionary<string, float> s_capeOutdoor = new(StringComparer.Ordinal);

    /// <summary>The cape's wind with the plugin's per-wearer indoor fade (outdoorAir: toward 1 outdoors / 0 with no world wind, over 0.5 s of
    /// game time, no snap at the door). <paramref name="worldWind"/> = the state rules' WorldWind for this wearer; <paramref name="id"/> keys the
    /// fade (the cape's Id); dt = this step's game dt (0 = held).</summary>
    public static Vector3 CapePush(Vector3 pos, float worldPerModel, bool worldWind, float dt, string id)
    {
        float o = s_capeOutdoor.TryGetValue(id, out var v) ? v : 1f;
        float k = dt > 0 && float.IsFinite(dt) ? MathF.Min(dt / IndoorFade, 1f) : 0f;
        o += ((worldWind ? 1f : 0f) - o) * k;
        if (!(o >= 0)) o = 0; if (o > 1) o = 1;
        s_capeOutdoor[id] = o;
        return CapeCore(pos, worldPerModel, o, ShouldSamplePush() ? "cape " + id : null, null);
    }

    /// <summary>The state rules' WorldWind for a renderer CharState (false = indoors: no world wind). InstallProviders sets WP-B's States.WorldWind;
    /// before that (and in the offline check) every wearer counts as outdoors.</summary>
    public static Func<object, bool> WorldWindOf = _ => true;
    sealed class CapeFade { public float Outdoor = 1f, LastClock = float.NaN; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, CapeFade> s_capeFade = new();

    /// <summary>W4's CapeChar.WorldWindFor (renderer CharState, world position, node scale): the cape wind with the plugin's per-wearer indoor
    /// fade. dt = LEAF's frame clock since this wearer's last call (0 for a second call in the same frame; capped at 0.5 s after a gap), so the
    /// fade runs on game time and holds while paused, as the plugin's. The fade lives as long as the CharState (no cleanup needed).</summary>
    public static Vector3 CapePushFor(object charState, Vector3 pos, float worldPerModel)
    {
        var f = s_frame;
        var c = s_capeFade.GetValue(charState, _ => new CapeFade());
        bool ww;
        try { ww = WorldWindOf(charState); } catch { ww = true; }
        float o;
        lock (c)
        {
            float dt = float.IsNaN(c.LastClock) ? 0f : f.Clock - c.LastClock;
            if (!(dt >= 0)) dt = 0; if (dt > IndoorFade) dt = IndoorFade;
            c.LastClock = f.Clock;
            float k = dt / IndoorFade;
            c.Outdoor += ((ww ? 1f : 0f) - c.Outdoor) * k;
            if (!(c.Outdoor >= 0)) c.Outdoor = 0; if (c.Outdoor > 1) c.Outdoor = 1;
            o = c.Outdoor;
        }
        return CapeCore(pos, worldPerModel, o, ww && o >= 1f ? "cape" : null, ww && o >= 1f ? null : "cape (fading ");
    }

    /// <summary>A cape driver is gone: drop its indoor fade.</summary>
    public static void ForgetCape(string id) => s_capeOutdoor.TryRemove(id, out _);

    /// <summary>The plugin's bead AirParams (UpdateRig): airDrag = max(BeadAirDrag, 0.01), bodyShare x ApparentWind, the legacy gain, no air
    /// cap, accel cap 6 g.</summary>
    public static LeafAirParams BeadAir(Config c, float bodyShare, float worldPerModel)
    {
        var air = new LeafAirParams { Size = (uint)sizeof(LeafAirParams) };
        air.AirDrag = c.BeadAirDrag > 0.01f ? c.BeadAirDrag : 0.01f;
        air.BodyShare = c.Apparent ? bodyShare : 0f;
        air.WindGain = LeafCore.leaf_wind_gain_for_legacy(c.WindScale, UnitsPerMetre, worldPerModel, air.AirDrag);
        air.MaxAirSpeed = 1e9f;
        air.MaxAccel = 6f * GravityMps2 * UnitsPerMetre * worldPerModel;
        return air;
    }

    // ---- logs
    static void LogConfig()
    {
        var c = Cfg; var inv = CultureInfo.InvariantCulture;
        Leaf.Log(Strings.Format("wind.config", c.WindScale.ToString("0.###", inv), LeafLive.WindPresets[c.Preset], c.Level, c.Source ? "Meitou's weather" : "LEAF's old sweep",
            (c.Gusts * 100).ToString("0", inv), c.AutoRigWind.ToString("0.##", inv), c.Apparent ? "on" : "off", c.BeadAirDrag.ToString("0.##", inv),
            c.StormOn ? "on" : "off", c.StormPct, c.MirrorZ ? "on" : "off"));
    }

    static void FiveLine()
    {
        var f = s_frame; var inv = CultureInfo.InvariantCulture;
        long b = Interlocked.Read(ref BonePushes), d = Interlocked.Read(ref BeadPushes), cp = Interlocked.Read(ref CapePushes);
        DrainPushSamples(s_pushDrain);
        s_pushDrain.Sort(static (x, y) => string.CompareOrdinal(x.Key, y.Key));   // format outside the sample lock
        var sb = new StringBuilder();
        int n = 0;
        foreach (var kv in s_pushDrain)
        {
            if (n++ >= 8) { sb.Append(" ..."); break; }
            sb.Append(n == 1 ? "" : ", ").Append(kv.Key).Append(' ').Append(kv.Value.ToString("0.#", inv));
        }
        float camSpeed = f.Forced ? f.ForcedSpeed : s_cameraSpeed;
        Leaf.Log(Strings.Format("wind.five", (camSpeed / UnitsPerMetre).ToString("0.00", inv), F3(s_rawDir.X), F3(s_rawDir.Y), f.Forced ? "forced" : "scheduled",
            s_stormWeather, F2(s_stormStrength), F2(f.Storm), F2(s_stormTarget), F3(f.DirX), F3(f.DirZ), F2(f.GustBone),
            b - s_bone0, d - s_bead0, n == 0 ? "-" : sb.ToString(), f.HaveDir ? "weather" : (f.World is null ? "no weather" : "sweep"), cp - s_cape0));
        s_bone0 = b; s_bead0 = d; s_cape0 = cp;
    }

    static string F2(float v) => v.ToString("0.00", CultureInfo.InvariantCulture);
    static string F3(float v) => v.ToString("0.000", CultureInfo.InvariantCulture);

    /// <summary>Offline check only: these settings until LeafLive's generation changes.</summary>
    public static void SetConfigForCheck(Config c) { Cfg = c; s_gen = LeafLive.Current.Gen; LogConfig(); }

    /// <summary>Offline check only: back to the first frame's state.</summary>
    public static void ResetForCheck()
    {
        s_stateInit = false; s_haveTarget = false; s_dead = false; s_stormDead = false; s_stormWasOn = false;
        s_tx = 1; s_tz = 0; s_readClock = -1; s_lastClock = -1; s_stormFactor = 1; s_stormTarget = 1; s_stormStrength = 0;
        s_stormWeather = ""; s_stormReadMs = 0; s_stormLogMs = 0; s_minuteMs = 0; s_fiveMs = 0; s_lastRealMs = 0; s_gen = int.MinValue;
        lock (s_pushSampleLock) { s_lastPush.Clear(); Volatile.Write(ref s_pushCount, 0); }
        lock (s_sharedLock) { s_sharedInit = false; Volatile.Write(ref s_sharedBox, null); }
    }
}
