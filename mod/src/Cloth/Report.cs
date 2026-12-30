// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The 5 s line (port plan section 3 step 4): the plugin's grid-line counters summed over the driven wearers, with what changed in the last 5 s,
// plus a palette check of one wearer. Printed from the draw-list fill (render thread, between frames), so no driver is stepping meanwhile.
using System.Globalization;
using System.Numerics;
using PZA.LEAF.Meitou.Native;
using PZA.LEAF.Meitou.Patches;

namespace PZA.LEAF.Meitou.Cloth;

public static class Report
{
    const double Seconds = 5.0;
    static double s_next = Seconds;
    static long s_steps, s_paused, s_held, s_reposes;
    static int s_windSteps, s_windNonZero;
    static long s_capeSteps, s_capeWind, s_capeTitle;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // 0.6.3 (2026-12-04): the ledgers the 5 s lines read (CounterLedger: managed copies written by each owner's own step, folded once when it
    // leaves, sanity-checked per owner). Bounds are per second of real time and generous: a step-like count can't pass a frame rate no game
    // reaches (400 Hz); a bigger jump is garbage (the 0.6.2 logs: billions from freed memory) and becomes an anomaly, never a total.
    public static readonly string[] ClothFields = ["steps", "paused", "pushes", "tether", "lift", "non-finite", "resets", "faults", "bad-body",
        "step-us", "recorded", "pack-pushes", "weapon-pushes", "extra-inside"];
    public static readonly CounterLedger Cloth = new("cloth", ClothFields,
        [400, 400, 5e6, 5e6, 5e6, 1e6, 400, 10, 400, 2e6, 400, 5e6, 5e6, 1e6]);
    public static readonly string[] SpringFields = ["steps", "resets", "up-caps", "side-caps", "in-caps", "offset-n", "offset-sum-u"];
    static readonly double[] s_springBounds = [400, 400, 400, 400, 400, 800, 4e9];
    public static readonly CounterLedger Chest = new("chest", SpringFields, s_springBounds);
    public static readonly CounterLedger Glute = new("glute", SpringFields, s_springBounds);
    public static readonly CounterLedger Belly = new("belly", SpringFields, s_springBounds);

    static long s_chestSteps, s_emptyWaits;

    /// <summary>The chest spring's 5 s line (the plugin's "chest spring (5 s)" counters, summed over the characters).</summary>
    static void ChestLine()
    {
        var all = ChestChar.All().ToList();
        var t = Chest.Totals(all.Select(c => c.Book));
        if (all.Count == 0 && t[0] == 0 && ChestChar.Releases == 0 && ChestChar.Faults == 0) return;
        long steps = t[0], resets = t[1], up = t[2], side = t[3], inn = t[4], offN = t[5]; double offSum = t[6] / 1e6;
        float offMax = all.Count > 0 ? all.Max(c => c.OffMaxSeen) : 0f;
        long d = steps - s_chestSteps; s_chestSteps = steps;
        Leaf.Log(Strings.Format("log.chest_five", all.Count(c => !c.Off), $"{steps} (+{d})", offMax.ToString("0.000", Inv),
            (offN > 0 ? offSum / offN : 0).ToString("0.000", Inv), up, side, inn, resets, ChestChar.Held, ChestChar.Releases, ChestRig.NoChestRigs,
            ChestChar.Faults, ChestChar.NonFinite, ChestChar.Capped, ChestConfig.Preset, ChestConfig.On ? "on" : "OFF (setting)", Chest.Anomalies,
            ChestChar.Evicted, Interlocked.Read(ref ActiveRagdollLink.ChestKept), ActiveRagdollLink.Found ? "found" : "not found"));
    }

    static long s_gluteSteps;

    /// <summary>The glute spring's 5 s line (2026-11-30: the user saw no movement and the log could not say why): characters running, steps,
    /// how far the glutes move (model units, 0.10 = 1 cm), how many sit under a rigid layer (capped at RigidCap), paused / released / faults.</summary>
    static void GluteLine()
    {
        var all = GluteChar.All().ToList();
        var t = Glute.Totals(all.Select(c => c.Book));
        if (all.Count == 0 && t[0] == 0 && GluteChar.Releases == 0 && GluteChar.Faults == 0) return;
        long steps = t[0], offN = t[5]; double offSum = t[6] / 1e6;
        float offMax = all.Count > 0 ? all.Max(c => c.OffMaxSeen) : 0f;
        int capped = all.Count(c => c.Capped);
        long d = steps - s_gluteSteps; s_gluteSteps = steps;
        Leaf.Log(Strings.Format("log.glute_five", all.Count(c => !c.Off), $"{steps} (+{d})", offMax.ToString("0.000", Inv),
            (offN > 0 ? offSum / offN : 0).ToString("0.000", Inv), capped, GluteChar.Held, GluteChar.Releases, GluteChar.Faults, GluteChar.NonFinite,
            GluteConfig.Preset, GluteConfig.On ? "on" : "OFF (setting)", Glute.Anomalies, GluteChar.Evicted, GluteChar.Refused,
            Interlocked.Read(ref ActiveRagdollLink.GluteKept), ActiveRagdollLink.Found ? "found" : "not found"));
    }

    static long s_bellySteps;

    static void BellyLine()
    {
        var all = BellyChar.All().ToList();
        var t = Belly.Totals(all.Select(c => c.Book));
        if (all.Count == 0 && t[0] == 0 && BellyChar.Releases == 0 && BellyChar.Faults == 0) return;
        long steps = t[0], offN = t[5]; double offSum = t[6] / 1e6;
        float offMax = all.Count > 0 ? all.Max(c => c.OffMaxSeen) : 0f;
        int capped = all.Count(c => c.Capped);
        long d = steps - s_bellySteps; s_bellySteps = steps;
        Leaf.Log(Strings.Format("log.belly_five", all.Count(c => !c.Off), $"{steps} (+{d})", offMax.ToString("0.000", Inv),
            (offN > 0 ? offSum / offN : 0).ToString("0.000", Inv), capped, BellyChar.Held, BellyChar.Releases, BellyChar.Faults, BellyChar.NonFinite,
            BellyConfig.Preset, BellyConfig.On ? "on" : "OFF (setting)", Belly.Anomalies, BellyChar.Evicted, BellyChar.Refused, LookBulgeLink.LooksWithBulges));
    }

    static long s_sashSteps;

    /// <summary>The weapon sash's 5 s line (2026-11-30): wielders, steps, how often the sash followed a shown weapon part or was folded away.</summary>
    static void SashLine()
    {
        var all = SashChar.All().ToList();
        if (all.Count == 0 && WeaponSash.Refused == 0) return;
        long cs = 0, cr = 0, cc = 0;
        foreach (var c in all) { var n = c.Counters(); cs += n.Steps; cr += n.Resets; cc += n.Capped; }
        long steps = SashChar.Steps, d = steps - s_sashSteps; s_sashSteps = steps;
        Leaf.Log(Strings.Format("log.sash_five", all.Count, steps, d, SashChar.Shown, SashChar.Folded, cs, cr, cc, WeaponSash.Refused, SashChar.Faults, SashChar.Rigid));
    }

    public static void Tick()
    {
        double now = ClothClock.RealTime.Elapsed.TotalSeconds;
        if (now < s_next) return;
        s_next = now + Seconds;
        LeafTime.Line();
        ChestLine();
        GluteLine();
        BellyLine();
        SashLine();
        var all = ClothTable.All().ToList();
        if (all.Count == 0 && RigPatches.ExtBuilds == 0) return;   // silent until a LEAF look exists


        // 0.6.3: every number from the cloth ledger (managed, folded once per driver, sanity-checked) or the drivers' own managed fields
        var t = Cloth.Totals(all.Select(c => c.Book));
        long steps = t[0], paused = t[1], pushes = t[2], tether = t[3], lift = t[4], nonFinite = t[5], resets = t[6], faults = t[7], badBody = t[8],
            recorded = t[10], packPush = t[11], weaponPush = t[12], extraInside = t[13];
        double msSum = t[9] / 1000.0, msMax = all.Count > 0 ? all.Max(c => c.MsMaxSeen) : 0;
        long held = 0, refused = 0, dtClamps = 0, nonFiniteOut = 0, off = 0;
        foreach (var c in all) { held += c.Held; refused += c.Refused; dtClamps += c.DtClamps; nonFiniteOut += c.NonFiniteOut; if (c.Off) off++; }
        long waits = Interlocked.Read(ref ClothTable.EmptyWaits);
        if (waits != s_emptyWaits)
        {   // characters drawn without a driver (table full, rebuild guard, leafcore refused): each asks again once a second, not every frame
            Leaf.Log($"LEAF drivers 5s: frames a wearer without a driver waited {waits} (+{waits - s_emptyWaits}); drivers {ClothChar.Live} of {Leaf.MaxDrivers}, gave place {ClothChar.Evicted}, rebuilds refused {States.BuildsRefused}");
            s_emptyWaits = waits;
        }
        long extraDrivers = all.Count(c => c.ExtraCount > 0);
        if (extraDrivers > 0 || LookColliders.Looks > 0)
            Leaf.Log(Strings.Format("log.extra_five", extraDrivers, packPush, weaponPush, extraInside, LookColliders.Looks, LookColliders.Applied, LookColliders.Refused,
                LeafLive.Current.Backpack ? "on" : "off", LeafLive.Current.Weapons ? "on" : "off"));
        Leaf.Log(Strings.Format("log.wind_five", ClothChar.WorldWind is null ? "none (no world wind yet: WP-C)" : "set", ClothChar.WindSteps - s_windSteps,
            ClothChar.WindNonZero - s_windNonZero, ClothChar.LastWind.ToString("0.#", Inv)));
        (s_windSteps, s_windNonZero) = (ClothChar.WindSteps, ClothChar.WindNonZero);
        if (CapeChar.Live > 0 || CapeChar.TotalSteps > 0)
        {   // the hand-rig capes (W5 / WP-C: every cape step should get a wind push outdoors)
            long cs = Interlocked.Read(ref CapeChar.TotalSteps), cw = Interlocked.Read(ref CapeChar.WindSteps), ct = Interlocked.Read(ref CapeChar.TitleSteps);
            var capes = CapeChar.All().ToList();
            Leaf.Log(Strings.Format("log.cape_five", capes.Count(c => !c.Off), cs, cs - s_capeSteps, cw - s_capeWind, ct - s_capeTitle,
                capes.Sum(c => c.Refused), capes.Count(c => c.Off), CapeChar.WorldWindFor is not null ? "per wearer" : CapeChar.WorldWind is not null ? "set" : "none"));
            (s_capeSteps, s_capeWind, s_capeTitle) = (cs, cw, ct);
        }
        long dSteps = steps - s_steps, dPaused = paused - s_paused, dHeld = held - s_held, dRep = RigPatches.Reposes - s_reposes;
        (s_steps, s_paused, s_held, s_reposes) = (steps, paused, held, RigPatches.Reposes);

        Leaf.Log(Strings.Format("log.five", all.Count, ClothChar.Live, steps, dSteps, paused, dPaused, held, dHeld, pushes, tether, lift, nonFinite, resets,
            refused, dtClamps, faults, off, badBody, nonFiniteOut, steps > 0 ? (msSum / Math.Max(1, steps)).ToString("0.000", Inv) : "-",
            msMax.ToString("0.000", Inv), dRep, RigPatches.PadHits, RigPatches.ShortShapeHits, RigPatches.PortraitPads,
            ClothClock.Paused ? "paused" : "running", ClothClock.Speed.ToString("0.##", Inv), recorded, Leaf.GuardTrips, Leaf.Exceptions, Leaf.On ? "on" : "OFF " + Leaf.OffWhy,
            Cloth.Anomalies, ClothDecide.GeneratedSeen));

        // palette sanity on the first driven wearer: its cloth bone nb's translation, all finite
        var first = all.FirstOrDefault(c => !c.Off);
        if (first is not null)
        {
            var rows = first.Rows();
            bool finite = rows.All(r => float.IsFinite(r.Pos.X + r.Pos.Y + r.Pos.Z));
            var p0 = rows.Count > 0 ? rows[0].Pos : Vector3.Zero;
            Leaf.Log(Strings.Format("log.palette", first.Id, first.Ext.Rig.BoneCount, first.Ext.Nb,
                $"{p0.X.ToString("0.###", Inv)},{p0.Y.ToString("0.###", Inv)},{p0.Z.ToString("0.###", Inv)}", finite ? "yes" : "NO",
                first.FbLine ?? "F-b: not yet"));
        }
    }
}
