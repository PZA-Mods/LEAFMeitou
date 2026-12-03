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

    static long s_chestSteps;

    /// <summary>The chest spring's 5 s line (the plugin's "chest spring (5 s)" counters, summed over the characters).</summary>
    static void ChestLine()
    {
        var all = ChestChar.All().ToList();
        if (all.Count == 0 && ChestChar.Releases == 0 && ChestChar.Faults == 0) return;
        long steps = 0, up = 0, side = 0, inn = 0, resets = 0, offN = 0; float offMax = 0; double offSum = 0;
        foreach (var c in all)
        {
            var n = c.Counters();
            steps += n.Steps; up += n.UpCaps; side += n.SideCaps; inn += n.InCaps; resets += n.Resets; offN += n.OffN; offSum += n.OffSum;
            offMax = Math.Max(offMax, n.OffMax);
        }
        long d = steps - s_chestSteps; s_chestSteps = steps;
        Leaf.Log(Strings.Format("log.chest_five", all.Count(c => !c.Off), $"{steps} (+{d})", offMax.ToString("0.000", Inv),
            (offN > 0 ? offSum / offN : 0).ToString("0.000", Inv), up, side, inn, resets, ChestChar.Held, ChestChar.Releases, ChestRig.NoChestRigs,
            ChestChar.Faults, ChestChar.NonFinite, ChestChar.Capped, ChestConfig.Preset, ChestConfig.On ? "on" : "OFF (setting)"));
    }

    static long s_gluteSteps;

    /// <summary>The glute spring's 5 s line (2026-11-30: the user saw no movement and the log could not say why): characters running, steps,
    /// how far the glutes move (model units, 0.10 = 1 cm), how many sit under a rigid layer (capped at RigidCap), paused / released / faults.</summary>
    static void GluteLine()
    {
        var all = GluteChar.All().ToList();
        if (all.Count == 0 && GluteChar.Releases == 0 && GluteChar.Faults == 0) return;
        long steps = 0, offN = 0; float offMax = 0; double offSum = 0; int capped = 0;
        foreach (var c in all)
        {
            var n = c.Counters();
            steps += n.Steps; offN += n.OffN; offSum += n.OffSum; offMax = Math.Max(offMax, n.OffMax);
            if (c.Capped) capped++;
        }
        long d = steps - s_gluteSteps; s_gluteSteps = steps;
        Leaf.Log(Strings.Format("log.glute_five", all.Count(c => !c.Off), $"{steps} (+{d})", offMax.ToString("0.000", Inv),
            (offN > 0 ? offSum / offN : 0).ToString("0.000", Inv), capped, GluteChar.Held, GluteChar.Releases, GluteChar.Faults, GluteChar.NonFinite,
            GluteConfig.Preset, GluteConfig.On ? "on" : "OFF (setting)"));
    }

    public static void Tick()
    {
        double now = ClothClock.RealTime.Elapsed.TotalSeconds;
        if (now < s_next) return;
        s_next = now + Seconds;
        ChestLine();
        GluteLine();
        var all = ClothTable.All().ToList();
        if (all.Count == 0 && RigPatches.ExtBuilds == 0) return;   // silent until a LEAF look exists


        long steps = 0, paused = 0, held = 0, pushes = 0, tether = 0, lift = 0, nonFinite = 0, resets = 0, refused = 0, dtClamps = 0, faults = 0,
            badBody = 0, nonFiniteOut = 0, off = 0, recorded = 0;
        double msSum = 0, msMax = 0;
        foreach (var c in all)
        {
            LeafCounters n;
            lock (c.Lock) n = c.Counters();
            steps += n.Steps; paused += n.Paused; held += c.Held; pushes += n.CapPushes; tether += n.TetherClamps; lift += n.LiftClamps;
            nonFinite += n.NonFinite; resets += n.ResetsJump + n.ResetsNaN; refused += c.Refused; dtClamps += c.DtClamps; faults += n.Faults;
            badBody += n.BadBody; nonFiniteOut += c.NonFiniteOut; msSum += n.MsSum; msMax = Math.Max(msMax, n.MsMax); recorded += n.RecordedFrames;
            if (c.Off) off++;
        }
        long extraDrivers = 0, packPush = 0, weaponPush = 0, extraInside = 0;
        foreach (var c in all)
        {
            if (c.ExtraCount == 0) continue;
            LeafCounters n;
            lock (c.Lock) n = c.Counters();
            extraDrivers++; packPush += n.PushByPack; weaponPush += n.PushByWeapon; extraInside += n.ExtraInside;
        }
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
            ClothClock.Paused ? "paused" : "running", ClothClock.Speed.ToString("0.##", Inv), recorded, Leaf.GuardTrips, Leaf.Exceptions, Leaf.On ? "on" : "OFF " + Leaf.OffWhy));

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
