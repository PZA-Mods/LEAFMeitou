// LEAF for Meitou: flags on buildings, in the game (2026-12-23). Author: PZA. GPLv3 or later. Display only: nothing here is saved, sent or read by
// the simulation. The pole is an ordinary building of a content mod (it snaps to the turret nodes); LEAF hangs the cloth on it.
//   1. GameHost.FillDrawList / FillWorldDrawList prefix (render thread, once a frame): the finished flag buildings in the snapshot.
//   2. CharacterRenderer.Update postfix (render thread, before the objects are drawn): step each cloth and draw it through ModContext.Meshes.
using System.Globalization;
using System.Numerics;
using HarmonyLib;
using Meitou.Modding;
using PZA.LEAF.Meitou.Cloth;
using PZA.LEAF.Meitou.Game;

namespace PZA.LEAF.Meitou.Flags;

public static class FlagGame
{
    public static volatile bool On;
    public static string Why = "not started";
    public static long Drawn, DrawErrors, Built, Dropped, Capped;

    /// <summary>The least wind a flag feels, m/s: a calm still stirs it.</summary>
    public const float Breeze = 0.8f;

    sealed record Kind(FlagDef Def, string[] Files);
    sealed class Live { public required Kind Kind; public required FlagCloth Cloth; public required List<ModMesh> List; public required Matrix4x4[] M; public bool Seen; }
    static readonly Dictionary<string, Kind> s_kinds = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, Live> s_live = new(StringComparer.Ordinal);
    static readonly List<FlagSeen> s_seen = new();
    static List<FlagSeen> s_plan = new();
    static object? s_snapshot; static Vector3 s_eye; static ModMeshes? s_meshes;
    static double s_last = double.NaN; static long s_lineMs; static bool s_first;

    public static List<string> Start(ModContext context, Harmony h)
    {
        var lines = new List<string>();
        foreach (var (label, path) in LeafJsonRules.ModFiles("leaf-flags.json"))
        {
            var bad = new List<string>();
            List<FlagDef> defs;
            try { defs = FlagDefs.Parse(File.ReadAllText(path), bad); }
            catch (Exception e) { lines.Add($"flags: {label} not read ({e.GetType().Name}: {e.Message})"); continue; }
            foreach (var d in defs)
            {
                try { s_kinds[d.Building] = new(d, FlagMesh.Ensure(Path.Combine(Leaf.RigFilesDir, "flags"), d, d.Shape)); }
                catch (Exception e) { bad.Add($"{d.Building}: meshes not written ({e.Message})"); }
            }
            lines.Add($"flags: {label}: {defs.Count} flag(s){(bad.Count == 0 ? "" : "; left out: " + string.Join("; ", bad))}");
        }
        if (s_kinds.Count == 0) { Why = "no enabled mod has a leaf-flags.json"; lines.Add("flags off: " + Why); return lines; }
        s_meshes = context.Meshes;
        context.AddFrame(_ => { });   // Meitou draws moving meshes only for a mod that takes frames
        var update = AccessTools.Method(GameAccess.CharacterRenderer, "Update", [typeof(Vector3)]);
        var fills = new[] { GameAccess.FindFill("FillDrawList"), GameAccess.FindFill("FillWorldDrawList") }.Where(m => m is not null).ToList();
        if (update is null || fills.Count == 0) { Why = "a draw hook is missing"; lines.Add("flags OFF: " + Why); return lines; }
        foreach (var f in fills) h.Patch(f, new HarmonyMethod(AccessTools.Method(typeof(FlagGame), nameof(FillPrefix))));
        h.Patch(update, null, new HarmonyMethod(AccessTools.Method(typeof(FlagGame), nameof(UpdatePostfix))));
        On = true; Why = "on";
        lines.Add($"flags on: {s_kinds.Count} kind(s) of flag");
        return lines;
    }

    static void FillPrefix(object __instance)
    {
        if (!On || !Leaf.On) return;
        try
        {
            if (LeafMod.Settings is { Flags: false }) { s_plan = new(); s_seen.Clear(); s_snapshot = null; return; }
            if (GameAccess.HostOf(__instance) is not { } host || !SessionView.TryRead(GameAccess.HostSession(host), out var session)) return;
            if (GameAccess.HostCamera?.Invoke(host) is { } cam && GameAccess.CameraEye is { } eyeOf) s_eye = eyeOf(cam);
            var snap = session.CurrentSnapshot;
            if (!ReferenceEquals(snap, s_snapshot))
            {
                s_snapshot = snap; s_seen.Clear();
                foreach (var b in snap.Buildings)
                    if (s_kinds.ContainsKey(b.Record) && b.Complete && !b.Destroyed) s_seen.Add(new(b.Id, b.Record, b.Position, b.Rotation));
            }
            int cap = FlagRules.Cap(LeafMod.Settings?.MaxFlags ?? FlagRules.DefaultCap);
            s_plan = FlagRules.Pick(s_seen, s_eye, cap);
            if (s_seen.Count > cap && s_plan.Count == cap) Capped++;
        }
        catch (Exception e) { Leaf.Exception("flags plan", e); }
    }

    static void UpdatePostfix()
    {
        if (!On || !Leaf.On || s_meshes is null) return;
        try
        {
            double now = ClothClock.GameSeconds;
            float dt = double.IsNaN(s_last) ? 0f : (float)Math.Clamp(now - s_last, 0.0, 0.25);
            s_last = now;
            if (SpeedCut.Off) dt = 0f;   // physics while sped up
            foreach (var l in s_live.Values) l.Seen = false;
            var air = Wind.Current;
            float worst = 0;
            foreach (var f in s_plan)
            {
                if (!s_kinds.TryGetValue(f.Record, out var kind)) continue;
                if (!s_live.TryGetValue(f.Id, out var live) || live.Kind != kind)
                {
                    int n = FlagMesh.Count(kind.Def.Shape);
                    s_live[f.Id] = live = new() { Kind = kind, Cloth = new(kind.Def.Shape, FlagRules.Phase(f.Id)), List = new(n), M = new Matrix4x4[n] };
                    Built++;
                }
                live.Seen = true;
                float speed = MathF.Max(Wind.SpeedAt(air, f.Position.X, f.Position.Z), Breeze);
                worst = MathF.Max(worst, speed);
                if (!live.Cloth.Step(f.Rotation, kind.Def.Foot, new Vector3(air.DirX, 0, air.DirZ) * (speed * 10f), dt)) continue;
                FlagMesh.Matrices(live.Cloth.Points, live.Cloth.Shape, f.Position, live.M);
                live.List.Clear();
                for (int t = 0; t < live.M.Length; t++) live.List.Add(new ModMesh(kind.Files[t], live.M[t]));
                try { s_meshes.Draw("flag/" + f.Id, live.List); Drawn++; }
                catch (Exception e) { if (++DrawErrors < 5) Leaf.Exception("flags draw", e); }
                if (!s_first)
                {
                    s_first = true;
                    Leaf.Log($"LEAF flags first draw: {f.Record} {f.Id} at {f.Position}, turn {f.Rotation}, {live.M.Length} pieces, wind {speed.ToString("0.0", CultureInfo.InvariantCulture)} m/s, top fly corner {f.Position + live.Cloth.Points[live.Cloth.Index(0, live.Cloth.Shape.Cols)]}");
                }
            }
            foreach (var id in s_live.Where(kv => !kv.Value.Seen).Select(kv => kv.Key).ToList()) { s_live.Remove(id); Dropped++; }
            long ms = Environment.TickCount64;
            if (ms - s_lineMs > 30_000 && s_live.Count > 0)
            {
                s_lineMs = ms;
                Leaf.Log(string.Create(CultureInfo.InvariantCulture, $"LEAF flags: {s_seen.Count} built, {s_live.Count} flying, drawn {Drawn}, made {Built}, dropped {Dropped}, over the cap {Capped}, draw errors {DrawErrors}; wind up to {worst:0.0} m/s, sub-steps {s_live.Values.Sum(l => l.Cloth.Steps)}, resets {s_live.Values.Sum(l => l.Cloth.Resets)}"));
            }
        }
        catch (Exception e) { Leaf.Exception("flags step", e); }
    }
}
