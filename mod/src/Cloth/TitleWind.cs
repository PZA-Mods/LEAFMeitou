// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The title screen's wind (user, 2026-11-17: "make it so the LEAF Title Screen ... has some 20mph winds blowing whatever gets autorigged, to
// the right"). Title only: a steady 20 mph (8.94 m/s) toward SCREEN-RIGHT (the title camera's right vector, flattened), turned into the
// driver's push the way the plugin's bone route does it (LEAF src ChainRig.cpp PoseBoneCloth, read only):
//   push = windSpeed x windScale x (0.6 x WindGust(clock, WindGusts)) x 10 (model units per metre) x node scale x AutoRigWind
// with windScale = the Liveliness row's wind x the Wind preset factor (Settings.cpp LIVE / WIND_FACTOR), no storm boost. Game frames never
// see it: ClothChar adds it only while ClothClock.OnTitle (UpdateTitle sets it, every game frame's Update clears it).
using System.Globalization;
using System.Numerics;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

public static class TitleWind
{
    public const float MetresPerSecond = 8.94f;   // 20 mph
    const float UnitsPerMetre = 10f;               // model units per metre (BeadStep.h UNITS_PER_METRE_MODEL)
    static readonly float[] s_liveWind = [0.80f, 0.40f, 0.60f, 0.80f, 1.10f, 1.50f];   // Settings.cpp LIVE[level].wind (0 = custom)
    static readonly float[] s_presetFactor = [0f, 0.5f, 1f, 1.6f];                    // Settings.cpp WIND_FACTOR (Off, Low, Normal, High)

    /// <summary>Horizontal unit direction (world / scene), screen-right of the title camera; Zero until a camera was read.</summary>
    static Vector3 s_dir;
    static float s_windScale, s_gusts = 0.15f, s_autoRigWind = 1f;
    static int s_gen = -1;
    static bool s_logged, s_cameraLogged;
    public static int Pushes;

    /// <summary>Once a title frame (HostPatches.TitleFillPrefix): the camera's right vector, and the settings when they changed.</summary>
    public static void Update(Vector3? cameraForward)
    {
        if (cameraForward is { } f)
        {
            // Meitou's own convention (TitleScreen's dust: left = -normalize(cross(Forward, Up))): right = cross(Forward, Up), flattened.
            var r = Vector3.Cross(f, Vector3.UnitY); r.Y = 0;
            if (r.LengthSquared() > 1e-8f) s_dir = Vector3.Normalize(r);
        }
        else if (!s_cameraLogged) { s_cameraLogged = true; Leaf.Log(Strings.Get("log.title_wind_nocam")); }
        var feel = LeafLive.Current;
        if (feel.Gen != s_gen)
        {
            s_gen = feel.Gen;
            int lv = Math.Clamp(feel.Level, 0, 5), wp = Math.Clamp(feel.WindPreset, 0, 3);
            s_windScale = s_liveWind[lv] * s_presetFactor[wp];
            s_gusts = Math.Clamp(F("WindGusts", 0.15f), 0f, 0.5f);
            s_autoRigWind = Math.Clamp(F("AutoRigWind", 1f), 0f, 6f);
            s_logged = false;
        }
        if (!s_logged && s_dir != Vector3.Zero)
        {
            s_logged = true;
            var inv = CultureInfo.InvariantCulture;
            Leaf.Log(Strings.Format("log.title_wind", MetresPerSecond.ToString("0.0", inv), s_dir.X.ToString("0.00", inv), s_dir.Z.ToString("0.00", inv),
                s_windScale.ToString("0.###", inv), s_gusts.ToString("0.##", inv), s_autoRigWind.ToString("0.##", inv)));
        }
    }

    static float F(string key, float d) =>
        LeafLive.Effective(key) is { } v && float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ? x : d;

    /// <summary>The title's own gusts and direction wobble (0.4.6, user 2026-11-17: "STILL doesn't have any cape sway ... not even backpack
    /// tassels"). The plugin's gust (WindGust, +-15 %, slow) on a STANDING figure only leans the cloth once: offline through leafcore (the
    /// title wind sweep) the poncho's bones then swing 0.02 units (median), 0.13 at most. The title, a display with no
    /// game rules, gets faster, deeper gusts (x0.1..1.9: 0.5 sin 1.9t + 0.3 sin(0.77t + 1.1) + 0.2 sin(4.3t + 0.4), depth 0.9) and +-0.4 rad
    /// of direction wobble round screen-right: median 0.19, max 1.4 units (9x), mean speed 0.23 units / s (4x). Strength stays 20 mph x the
    /// plugin's formula; the game's wind is untouched.</summary>
    public const float TitleGustDepth = 0.9f, TitleWobbleRad = 0.4f;

    static float TitleGust(double t) =>
        MathF.Max(0.1f, 1f + TitleGustDepth * (float)(0.5 * Math.Sin(t * 1.9) + 0.3 * Math.Sin(t * 0.77 + 1.1) + 0.2 * Math.Sin(t * 4.3 + 0.4)));

    /// <summary>The push for a driver step on the title (scene units / s^2), for a copy at node scale <paramref name="scale"/>; Zero when off.</summary>
    public static Vector3 Push(double clock, float scale)
    {
        if (s_dir == Vector3.Zero || s_windScale <= 0) return Vector3.Zero;
        float gust = 0.6f * TitleGust(clock);
        float w = MetresPerSecond * s_windScale * gust * UnitsPerMetre * scale * s_autoRigWind;
        if (!float.IsFinite(w)) return Vector3.Zero;
        Interlocked.Increment(ref Pushes);
        float ang = TitleWobbleRad * (float)(Math.Sin(clock * 0.21 + 0.4) * Math.Sin(clock * 0.53) + 0.5 * Math.Sin(clock * 1.3));
        var dir = Vector3.Transform(s_dir, Quaternion.CreateFromAxisAngle(Vector3.UnitY, ang));
        Volatile.Write(ref s_lastPush, w);
        return dir * w;
    }

    // ---- the title 5 s line (evidence: are the title wearers stepped, written, pushed?)
    public static int Steps, Writes, Frames;
    static float s_lastPush;
    static long s_lastTick;
    static int s_steps0, s_writes0, s_frames0, s_pushes0;

    /// <summary>Once a title frame (HostPatches.TitleFillPrefix): every 5 s real time one line.</summary>
    public static void Tick()
    {
        Interlocked.Increment(ref Frames);
        long now = Environment.TickCount64;
        if (s_lastTick == 0) { s_lastTick = now; return; }
        if (now - s_lastTick < 5000) return;
        s_lastTick = now;
        int st = Steps, wr = Writes, fr = Frames, pu = Pushes;
        var inv = CultureInfo.InvariantCulture;
        Leaf.Log(Strings.Format("log.title_five", fr - s_frames0, st - s_steps0, wr - s_writes0, pu - s_pushes0,
            Volatile.Read(ref s_lastPush).ToString("0.#", inv), s_dir.X.ToString("0.00", inv), s_dir.Z.ToString("0.00", inv), ClothChar.Live));
        (s_steps0, s_writes0, s_frames0, s_pushes0) = (st, wr, fr, pu);
    }
}
