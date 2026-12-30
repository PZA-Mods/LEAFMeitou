// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Where LEAF's time goes (2026-12-20, a player's hitching in the Hub that no switch stopped and no counter explained: every 5 s line said
// "fine", because none of them measured time outside the cloth drivers). Each part of LEAF's work adds its own stopwatch ticks here
// (Interlocked, no allocation; the pose workers run in parallel, so a part's sum is CPU time, not wall time). The draw-list fill marks
// the frames: a frame that came more than HitchMs after the one before is a hitch, and the line says how much of LEAF's work fell in the
// worst one. A hitch with next to no LEAF time in it is not LEAF's stepping (look at the builds, or elsewhere).
using System.Diagnostics;
using System.Globalization;

namespace PZA.LEAF.Meitou.Cloth;

public static class LeafTime
{
    public enum Part { Build, Rig, Host, Cloth, Cape, Hair, Sash, Beads, Glute, Chest, Chains, Count }
    static readonly string[] s_names = ["look build (Meitou's + LEAF's)", "LEAF's rig choice in it", "host", "cloth", "capes", "hair", "sashes", "beads", "glutes", "chest", "chains"];
    public const double HitchMs = 50;

    static readonly long[] s_sum = new long[(int)Part.Count], s_max = new long[(int)Part.Count], s_n = new long[(int)Part.Count];
    static long s_frameWork;        // LEAF ticks since the last frame mark (every part but Build: Rig is LEAF's share of a build)
    static long s_frameBuilds;
    static long s_lastMark;
    static long s_frames, s_hitches, s_worstGap, s_worstWork, s_worstBuilds, s_workMax;

    public static long Start() => Stopwatch.GetTimestamp();

    /// <summary>Adds the time since <paramref name="start"/> to a part; returns now (the next part's start).</summary>
    public static long Add(Part part, long start)
    {
        long now = Stopwatch.GetTimestamp(), d = now - start;
        if (d < 0) return now;
        int i = (int)part;
        Interlocked.Add(ref s_sum[i], d);
        Interlocked.Increment(ref s_n[i]);
        long m;
        while (d > (m = Interlocked.Read(ref s_max[i])) && Interlocked.CompareExchange(ref s_max[i], d, m) != m) { }
        if (part == Part.Build) Interlocked.Increment(ref s_frameBuilds);
        else Interlocked.Add(ref s_frameWork, d);
        return now;
    }

    /// <summary>The draw-list fill, once a frame (render thread, before the pose workers): closes the frame before.</summary>
    public static void FrameMark()
    {
        long now = Stopwatch.GetTimestamp();
        long work = Interlocked.Exchange(ref s_frameWork, 0), builds = Interlocked.Exchange(ref s_frameBuilds, 0);
        long last = s_lastMark; s_lastMark = now;
        if (last == 0) return;
        long gap = now - last;
        s_frames++;
        if (work > s_workMax) s_workMax = work;
        if (Ms(gap) > HitchMs && Ms(gap) < 5000)   // longer: a load or the window was away, not a hitch
        {
            s_hitches++;
            if (gap > s_worstGap) { s_worstGap = gap; s_worstWork = work; s_worstBuilds = builds; }
        }
    }

    static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    /// <summary>The 5 s line (the render thread, from Report.Tick); silent while LEAF did nothing.</summary>
    public static void Line()
    {
        if (Patches.PrepareAhead.Line() is { Length: > 0 } ahead) Leaf.Log(ahead);
        var inv = CultureInfo.InvariantCulture;
        var parts = new List<string>();
        for (int i = 0; i < (int)Part.Count; i++)
        {
            long sum = Interlocked.Exchange(ref s_sum[i], 0), max = Interlocked.Exchange(ref s_max[i], 0), n = Interlocked.Exchange(ref s_n[i], 0);
            if (n > 0) parts.Add(string.Format(inv, "{0} {1:0.0} ms in {2} (slowest {3:0.00})", s_names[i], Ms(sum), n, Ms(max)));
        }
        long frames = s_frames, hitches = s_hitches, wg = s_worstGap, ww = s_worstWork, wb = s_worstBuilds, wm = s_workMax;
        s_frames = s_hitches = s_worstGap = s_worstWork = s_worstBuilds = s_workMax = 0;
        if (parts.Count == 0 && hitches == 0) return;
        Leaf.Log(string.Format(inv, "LEAF time 5s: {0} frames, {1} over {2:0} ms{3}; most LEAF work in one frame {4:0.00} ms (all threads); {5}",
            frames, hitches, HitchMs,
            hitches > 0 ? string.Format(inv, " (worst {0:0} ms: LEAF's work in it {1:0.00} ms, look builds {2})", Ms(wg), Ms(ww), wb) : "",
            Ms(wm), parts.Count > 0 ? string.Join("; ", parts) : "no LEAF work"));
    }
}
