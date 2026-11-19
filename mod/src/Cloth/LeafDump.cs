// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The leaf-dump console command, as bench/README.md "leaf-dump" specifies it, and the .lrec dumps (console --lrec, the F10 row).
//   leaf-dump <csv path> [--id c:<slot>.<gen>]    the cloth bones of every wearer (or one) after the last LEAF step, world units
//   leaf-dump --lrec <path> [--id c:<slot>.<gen>] the recorder ring of the recording wearers as .lrec (ClothRecorder.h v1)
//   leaf-dump --pose <path> [--id c:<slot>.<gen>] the hand-rig capes' wearers' body poses as LPR1 (.lpr) for the LEAF Sandbox's PoseFile=
//                                                 (0.5.2; the first leaf-dump call of any kind starts the recorder)
// Runs on the host thread between frames (never during the pose workers); each driver is read under its lock.
using System.Globalization;
using System.Text;
using System.Text.Json;
using Meitou.Game.DevTools;
using PZA.LEAF.Meitou.Patches;

namespace PZA.LEAF.Meitou.Cloth;

public static class LeafDump
{
    public const string Name = "leaf-dump";
    public const string Usage = "leaf-dump <csv path> [--id <c:slot.gen>] | leaf-dump --lrec <path> [--id <c:slot.gen>] | leaf-dump --pose <path> [--id <c:slot.gen>]";
    public const string Help = "LEAF for Meitou: write the cloth bones of every wearer (or one) after the last LEAF step as CSV (world units), or with "
        + "--lrec the flight recorder's .lrec, or with --pose the hand-rig capes' wearers' body poses as .lpr for the LEAF Sandbox (absolute path; "
        + "several wearers get _c<slot>.<gen> before the extension; the first leaf-dump call starts the pose recorder)";

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static void Run(IReadOnlyList<string> args, DevConsole con)
    {
        CapeChar.PoseArmed = true;   // the body pose recorder (0.5.2): from the first leaf-dump call on
        string? path = null, id = null; bool lrec = false, pose = false;
        for (int i = 0; i < args.Count; i++)
        {
            if (args[i] == "--lrec") lrec = true;
            else if (args[i] == "--pose") pose = true;
            else if (args[i] == "--id" && i + 1 < args.Count) id = args[++i];
            else path ??= args[i];
        }
        if (path is null || !Path.IsPathFullyQualified(path)) { con.Error(Strings.Get("dump.need_path")); return; }
        if (!Leaf.On && ClothTable.All().FirstOrDefault() is null && CapeChar.All().FirstOrDefault() is null) { con.Error(Strings.Format("dump.off", Leaf.OffWhy)); return; }
        try
        {
            if (pose) Pose(path, id, con);
            else if (lrec) Lrec(path, id, con);
            else Csv(path, id, con);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            con.Error(Strings.Format("dump.write_failed", path, e.Message));
        }
    }

    static List<ClothChar> Wearers(string? id) =>
        [.. ClothTable.All().Where(c => id is null || c.Id == id).OrderBy(c => SlotOf(c.Id)).ThenBy(c => c.Id, StringComparer.Ordinal)];

    static (int, uint) SlotOf(string id)
    {
        var parts = id.Length > 2 ? id[2..].Split('.') : [];
        return parts.Length == 2 && int.TryParse(parts[0], Inv, out int s) && uint.TryParse(parts[1], Inv, out uint g) ? (s, g) : (int.MaxValue, 0);
    }

    static string F(float v) => v.ToString("F6", Inv);

    static void Csv(string path, string? id, DevConsole con)
    {
        var who = Wearers(id);
        var sb = new StringBuilder();
        sb.Append("tick,char,garment,chain,bone,parent,pinned,x,y,z,qx,qy,qz,qw,vx,vy,vz\n");
        int rows = 0;
        long tick = ClothClock.Tick;
        var total = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var c in who)
        {
            var list = c.Rows().OrderBy(r => r.Group).ThenBy(r => r.Order);
            foreach (var r in list)
            {
                sb.Append(tick.ToString(Inv)).Append(',').Append(c.Id).Append(',').Append(c.Seg.Cloth.WornName).Append(',')
                  .Append(r.Group.ToString(Inv)).Append(',').Append(r.Bone).Append(',').Append(r.Parent).Append(',').Append(r.Pinned ? '1' : '0').Append(',')
                  .Append(F(r.Pos.X)).Append(',').Append(F(r.Pos.Y)).Append(',').Append(F(r.Pos.Z)).Append(',')
                  .Append(F(r.Rot.X)).Append(',').Append(F(r.Rot.Y)).Append(',').Append(F(r.Rot.Z)).Append(',').Append(F(r.Rot.W)).Append(',')
                  .Append(F(r.Vel.X)).Append(',').Append(F(r.Vel.Y)).Append(',').Append(F(r.Vel.Z)).Append('\n');
                rows++;
            }
            var n = c.Counters();
            void Add(string k, long v) => total[k] = total.GetValueOrDefault(k) + v;
            // deterministic counters only, so two runs of one scene (and two dumps of one paused tick) give the same bytes: no timings, and
            // nothing that counts drawn frames (frames / paused / held depend on how many frames the host drew between ticks; the 5 s line has them)
            Add("steps", n.Steps); Add("resets_jump", n.ResetsJump);
            Add("resets_nan", n.ResetsNaN); Add("cap_pushes", n.CapPushes); Add("tether", n.TetherClamps); Add("lift", n.LiftClamps);
            Add("non_finite", n.NonFinite); Add("bad_body", n.BadBody); Add("refused", c.Refused); Add("dt_clamps", c.DtClamps);
            Add("non_finite_out", c.NonFiniteOut); Add("faults", n.Faults); Add("rebases", c.Rebases);
        }
        // the hand-rig capes (CapeChar, 0.5.0): grid particles, chain = the grid index, pinned = row 0; no rotation / velocity
        var capes = CapeChar.All().Where(c => id is null || c.Id == id).OrderBy(c => SlotOf(c.Id)).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
        foreach (var c in capes)
        {
            foreach (var r in c.DumpRows())
            {
                sb.Append(tick.ToString(Inv)).Append(',').Append(c.Id).Append(',').Append(c.Seg.Spec.WornName).Append(',')
                  .Append(r.Group.ToString(Inv)).Append(',').Append(r.Bone).Append(',').Append(r.Parent).Append(',').Append(r.Pinned ? '1' : '0').Append(',')
                  .Append(F(r.Pos.X)).Append(',').Append(F(r.Pos.Y)).Append(',').Append(F(r.Pos.Z)).Append(",0,0,0,1,0,0,0\n");
                rows++;
            }
            var k = c.Counters();
            void AddC(string key, long v) => total[key] = total.GetValueOrDefault(key) + v;
            AddC("cape_steps", c.Steps); AddC("cape_refused", c.Refused); AddC("cape_body_pushes", k.PushBody); AddC("cape_pack_pushes", k.PushPack);
            AddC("cape_weapon_pushes", k.PushWeapon); AddC("cape_resets_nan", k.GridResetsNaN); AddC("cape_off", c.Off ? 1 : 0);
        }
        foreach (var kv in total) sb.Append("# counter,").Append(kv.Key).Append(',').Append(kv.Value.ToString(Inv)).Append('\n');
        sb.Append("# counter,guard_trips,").Append(Leaf.GuardTrips.ToString(Inv)).Append('\n');
        sb.Append("# counter,wind_x,0\n# counter,wind_z,0\n");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));

        float dtLast = who.Count > 0 ? who[0].LastDt : 0;
        var reply = new Dictionary<string, object?>
        {
            ["tick"] = tick, ["file"] = path, ["wearers"] = who.Count, ["capes"] = capes.Count, ["rows"] = rows, ["leaf"] = Leaf.ModVersion, ["core"] = Leaf.CoreVersion,
            ["guard_trips"] = Leaf.GuardTrips, ["paused"] = ClothClock.Paused, ["dtLast"] = dtLast, ["speed"] = ClothClock.Speed,
        };
        HostPatches.Reply(con, JsonSerializer.Serialize(reply), Strings.Format("dump.csv", rows, who.Count + capes.Count, path));
    }

    static void Lrec(string path, string? id, DevConsole con)
    {
        var who = Wearers(id).Where(c => c.Recording).ToList();
        if (who.Count == 0) { con.Error(Strings.Get("dump.no_recorder")); return; }
        var files = new List<string>(); var errors = new List<string>();
        foreach (var c in who)
        {
            string p = who.Count == 1 ? path : Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "_" + c.Id.Replace(':', '_') + Path.GetExtension(path));
            string? err = c.DumpLrec(p, "leaf-dump");
            if (err is null) { files.Add(p); Leaf.Log(Strings.Format("log.lrec_written", c.Id, p, "leaf-dump")); }
            else errors.Add(c.Id + ": " + err);
        }
        var reply = new Dictionary<string, object?> { ["tick"] = ClothClock.Tick, ["files"] = files, ["errors"] = errors, ["core"] = Leaf.CoreVersion };
        if (files.Count == 0) { con.Error(string.Join("; ", errors)); return; }
        HostPatches.Reply(con, JsonSerializer.Serialize(reply), Strings.Format("dump.lrec", files.Count, string.Join(", ", files)));
    }

    static void Pose(string path, string? id, DevConsole con)
    {
        var capes = CapeChar.All().Where(c => id is null || c.Id == id).OrderBy(c => SlotOf(c.Id)).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
        if (capes.Count == 0) { con.Error(Strings.Get("dump.no_cape")); return; }
        var files = new List<string>(); var errors = new List<string>(); var samples = new List<int>();
        foreach (var c in capes)
        {
            string p = capes.Count == 1 ? path : Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "_" + c.Id.Replace(':', '_') + Path.GetExtension(path));
            string? err = c.WritePose(p, out int n);
            if (err is null) { files.Add(p); samples.Add(n); Leaf.Log(Strings.Format("log.pose_written", c.Id, n, p)); }
            else errors.Add(c.Id + ": " + err);
        }
        var reply = new Dictionary<string, object?> { ["tick"] = ClothClock.Tick, ["files"] = files, ["samples"] = samples, ["errors"] = errors, ["leaf"] = Leaf.ModVersion };
        if (files.Count == 0) { con.Error(string.Join("; ", errors)); return; }
        HostPatches.Reply(con, JsonSerializer.Serialize(reply), Strings.Format("dump.pose", files.Count, string.Join(", ", files)));
    }

    /// <summary>The F10 row: every recording wearer's ring into the mod's recordings folder.</summary>
    public static string F10()
    {
        var who = Wearers(null).Where(c => c.Recording).ToList();
        if (who.Count == 0) return Strings.Get("dump.no_recorder");
        int ok = 0;
        foreach (var c in who)
        {
            string p = Path.Combine(Leaf.RecordDir, $"{DateTime.Now:yyyyMMdd-HHmmss}_{c.Id.Replace(':', '_')}_f10.lrec");
            string? err = c.DumpLrec(p, "F10");
            Leaf.Log(err is null ? Strings.Format("log.lrec_written", c.Id, p, "F10") : Strings.Format("log.lrec_failed", c.Id, err));
            if (err is null) ok++;
        }
        return Strings.Format("dump.f10", ok, who.Count, Leaf.RecordDir);
    }
}
