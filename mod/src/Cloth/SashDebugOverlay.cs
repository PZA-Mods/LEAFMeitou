// LEAF for Meitou: in-game 3D debug overlay for weapon sashes (colliders, chain lines, swing cones). Author: PZA. GPLv3 or later.
// Toggled by the console command 'leaf sash' (no hotkey). Uses one procedural unit-tube mesh (RopeMesh.Tube) drawn as wireframe rods through Meitou's
// ModContext.Meshes (API 4, Meitou 0.25.0+, bound by reflection like RopeGame so older Meitou degrades cleanly). Zero cost while off.
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using PZA.LEAF.Meitou.Ropes;

namespace PZA.LEAF.Meitou.Cloth;

public static class SashDebugOverlay
{
    public const string RodFile = "leaf_sash_dbg_rod.mesh";
    const string KeyLinks = "leaf.sash.dbg.links";
    const string KeyCones = "leaf.sash.dbg.cones";
    const string KeyWeaponCols = "leaf.sash.dbg.wcols";
    const string KeyBodyCols = "leaf.sash.dbg.bcols";
    const int MaxRodsPerBucket = 1024;

    public static volatile bool Enabled;
    public static bool Available { get; private set; }
    static string s_rodMesh = "";
    static Action<string, string, Matrix4x4[], int, Vector3>? s_draw;
    static bool s_drawnLast;

    // Frame snapshots collected on pose worker threads and drained on the host thread each ModFrame.
    static readonly ConcurrentQueue<(Vector3 A, Vector3 B, float R, int Bucket)> s_rods = new();
    static readonly Matrix4x4[][] s_bufs = [new Matrix4x4[MaxRodsPerBucket], new Matrix4x4[MaxRodsPerBucket], new Matrix4x4[MaxRodsPerBucket], new Matrix4x4[MaxRodsPerBucket]];

    static readonly Vector3[] s_tints =
    [
        new(1.00f, 0.92f, 0.15f), // 0: chain links (yellow)
        new(0.15f, 0.85f, 1.00f), // 1: swing cones (cyan)
        new(1.00f, 0.35f, 0.15f), // 2: weapon colliders (orange-red)
        new(0.20f, 0.90f, 0.35f), // 3: body capsules (green)
    ];
    static readonly string[] s_keys = [KeyLinks, KeyCones, KeyWeaponCols, KeyBodyCols];

    /// <summary>Toggles the debug overlay on/off (called on the host thread after 'leaf sash').</summary>
    public static void Toggle()
    {
        if (!Available) { Leaf.Log("LEAF sash debug overlay unavailable (needs Meitou 0.25.0+ ModContext.Meshes)"); return; }
        Enabled = !Enabled;
        if (!Enabled) while (s_rods.TryDequeue(out _)) { }
        Leaf.Log("LEAF sash debug overlay: " + (Enabled ? "ON (yellow=links, cyan=cones, orange=weapon colliders, green=body capsules)" : "OFF"));
    }

    /// <summary>Writes the procedural rod mesh and binds ModContext.Meshes.Draw + AddFrame (called once in LeafMod.Initialize).</summary>
    public static string Start(object context)
    {
        try
        {
            string dir = Path.Combine(Leaf.RigFilesDir.Length > 0 ? Leaf.RigFilesDir : Path.GetTempPath(), "sash_debug");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, RodFile);
            byte[] bytes = RopeMesh.Write(RopeMesh.Tube(6));
            if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
            { File.WriteAllBytes(path + ".tmp", bytes); File.Move(path + ".tmp", path, overwrite: true); }
            s_rodMesh = path;
        }
        catch (Exception e) { return "sash debug overlay OFF: mesh write failed (" + e.Message + ")"; }

        if (!BindDraw(context, out string why)) return "sash debug overlay OFF: " + why;
        Available = true;
        return "sash debug overlay ready (console: leaf sash)";
    }

    static bool BindDraw(object context, out string why)
    {
        why = "";
        var ct = context.GetType();
        var meshesProp = ct.GetProperty("Meshes", BindingFlags.Public | BindingFlags.Instance);
        if (meshesProp is null) { why = "no ModContext.Meshes"; return false; }
        var meshes = meshesProp.GetValue(context);
        var modMesh = ct.Assembly.GetType("Meitou.Modding.ModMesh");
        if (meshes is null || modMesh is null) { why = "ModContext.Meshes or ModMesh missing"; return false; }
        var ctor = modMesh.GetConstructor([typeof(string), typeof(Matrix4x4)]);
        var listT = typeof(List<>).MakeGenericType(modMesh);
        var roT = typeof(IReadOnlyList<>).MakeGenericType(modMesh);
        var draw = meshes.GetType().GetMethod("Draw", [typeof(string), roT, typeof(Vector3?)]);
        if (ctor is null || draw is null) { why = "ModMeshes.Draw not found"; return false; }
        var addFrame = ct.GetMethods().FirstOrDefault(m => m.Name == "AddFrame" && m.GetParameters().Length == 1);
        if (addFrame is null) { why = "ModContext.AddFrame not found"; return false; }

        var key = Expression.Parameter(typeof(string), "key"); var file = Expression.Parameter(typeof(string), "file");
        var ts = Expression.Parameter(typeof(Matrix4x4[]), "ts"); var count = Expression.Parameter(typeof(int), "count");
        var tint = Expression.Parameter(typeof(Vector3), "tint");
        var list = Expression.Variable(listT, "l"); var i = Expression.Variable(typeof(int), "i");
        var brk = Expression.Label("done");
        var body = Expression.Block([list, i],
            Expression.Assign(list, Expression.New(listT.GetConstructor([typeof(int)])!, count)),
            Expression.Assign(i, Expression.Constant(0)),
            Expression.Loop(Expression.IfThenElse(Expression.LessThan(i, count),
                Expression.Block(
                    Expression.Call(list, listT.GetMethod("Add")!, Expression.New(ctor, file, Expression.ArrayIndex(ts, i))),
                    Expression.PostIncrementAssign(i)),
                Expression.Break(brk)), brk),
            Expression.Call(Expression.Constant(meshes, meshes.GetType()), draw, key, Expression.Convert(list, roT), Expression.Convert(tint, typeof(Vector3?))));
        s_draw = Expression.Lambda<Action<string, string, Matrix4x4[], int, Vector3>>(body, key, file, ts, count, tint).Compile();

        var frameT = addFrame.GetParameters()[0].ParameterType;
        var arg = Expression.Parameter(frameT.GetGenericArguments()[0], "f");
        var cb = Expression.Lambda(frameT, Expression.Call(typeof(SashDebugOverlay).GetMethod(nameof(OnModFrame), BindingFlags.NonPublic | BindingFlags.Static)!), arg).Compile();
        addFrame.Invoke(context, [cb]);
        return true;
    }

    /// <summary>Records one sash's world-space links, swing cones, body capsules, and weapon colliders (called from SashChar.Step only while Enabled).</summary>
    public static void Record(ReadOnlySpan<(Vector3 From, Vector3 Tip, Vector3 CapAxis, float MaxAngle)> links,
                              ReadOnlySpan<BodyCapsule> bodyCaps, ReadOnlySpan<BodyCapsule> weaponCaps)
    {
        if (!Enabled || !Available) return;
        for (int i = 0; i < links.Length; i++)
        {
            var (from, tip, axis, maxAngle) = links[i];
            AddRod(from, tip, 0.025f, 0);
            float len = MathF.Min(Vector3.Distance(from, tip) * 0.85f, 1.2f);
            if (len > 0.02f && axis.LengthSquared() > 1e-6f)
                AddCone(from, Vector3.Normalize(axis), maxAngle, len, 0.014f, 1);
        }
        for (int i = 0; i < weaponCaps.Length; i++) AddCapsule(weaponCaps[i], 0.016f, 2);
        for (int i = 0; i < bodyCaps.Length; i++) AddCapsule(bodyCaps[i], 0.014f, 3);
    }

    static void AddRod(Vector3 a, Vector3 b, float r, int bucket)
    {
        if (s_rods.Count >= MaxRodsPerBucket * 4) return;
        if (!float.IsFinite(a.X + a.Y + a.Z + b.X + b.Y + b.Z)) return;
        if (Vector3.DistanceSquared(a, b) < 1e-8f) return;
        s_rods.Enqueue((a, b, r, bucket));
    }

    static void Basis(Vector3 n, out Vector3 u, out Vector3 v)
    {
        var tmp = MathF.Abs(n.X) < 0.8f ? Vector3.UnitX : Vector3.UnitY;
        u = Vector3.Normalize(Vector3.Cross(n, tmp));
        v = Vector3.Cross(n, u);
    }

    static void AddCone(Vector3 apex, Vector3 axis, float halfAngle, float len, float r, int bucket)
    {
        Basis(axis, out var u, out var v);
        float c = MathF.Cos(halfAngle) * len, s = MathF.Sin(halfAngle) * len;
        const int segs = 8;
        Vector3 prev = default;
        for (int k = 0; k <= segs; k++)
        {
            float a = 2f * MathF.PI * k / segs;
            var pt = apex + axis * c + (u * MathF.Cos(a) + v * MathF.Sin(a)) * s;
            if (k < segs && (k & 1) == 0) AddRod(apex, pt, r, bucket); // 4 spokes
            if (k > 0) AddRod(prev, pt, r, bucket);                    // 8 rim segments
            prev = pt;
        }
    }

    static void AddCapsule(in BodyCapsule cap, float wireR, int bucket)
    {
        if (!(cap.Radius > 1e-4f) || !float.IsFinite(cap.Radius)) return;
        var d = cap.B - cap.A;
        var axis = d.LengthSquared() > 1e-8f ? Vector3.Normalize(d) : Vector3.UnitY;
        Basis(axis, out var u, out var v);
        float r = cap.Radius;
        const int segs = 8;
        Vector3 prevA = default, prevB = default;
        for (int k = 0; k <= segs; k++)
        {
            float ang = 2f * MathF.PI * k / segs;
            var off = (u * MathF.Cos(ang) + v * MathF.Sin(ang)) * r;
            var pa = cap.A + off;
            var pb = cap.B + off;
            if (k < segs && (k & 1) == 0) AddRod(pa, pb, wireR, bucket); // 4 axial ribs
            if (k > 0) { AddRod(prevA, pa, wireR, bucket); AddRod(prevB, pb, wireR, bucket); }
            prevA = pa; prevB = pb;
        }
    }

    /// <summary>Builds the transform matrix placing a unit Z-rod (z in [-0.5, 0.5], radius 1) from <paramref name="a"/> to <paramref name="b"/> (pure).</summary>
    public static Matrix4x4 RodMatrix(Vector3 a, Vector3 b, float radius)
    {
        var d = b - a;
        float len = d.Length();
        if (!(len > 1e-5f) || !float.IsFinite(len)) return Matrix4x4.Identity;
        var dir = d / len;
        var q = FromToZ(dir);
        return Matrix4x4.CreateScale(radius, radius, len) * Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation((a + b) * 0.5f);
    }

    static Quaternion FromToZ(Vector3 dir)
    {
        float d = dir.Z;
        if (d > 0.999999f) return Quaternion.Identity;
        if (d < -0.999999f) return Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI);
        var c = Vector3.Cross(Vector3.UnitZ, dir);
        return Quaternion.Normalize(new Quaternion(c, 1f + d));
    }

    static void OnModFrame()
    {
        if (s_draw is null) return;
        if (!Enabled)
        {
            if (s_drawnLast)
            {
                s_drawnLast = false;
                for (int b = 0; b < 4; b++) s_draw(s_keys[b], s_rodMesh, s_bufs[b], 0, s_tints[b]);
            }
            return;
        }
        Span<int> counts = stackalloc int[4];
        while (s_rods.TryDequeue(out var item))
        {
            int b = item.Bucket;
            if (b is < 0 or >= 4 || counts[b] >= MaxRodsPerBucket) continue;
            s_bufs[b][counts[b]++] = RodMatrix(item.A, item.B, item.R);
        }
        for (int b = 0; b < 4; b++) s_draw(s_keys[b], s_rodMesh, s_bufs[b], counts[b], s_tints[b]);
        s_drawnLast = true;
    }
}
