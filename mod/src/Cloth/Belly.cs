// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Belly spring (2026-12-30): adds one bone (LEAF_belly under Bip01 Spine) to the body copy, blends front-midsection vertices onto it with a
// smooth radial falloff, transfers that weight onto snug shirts/tunics over the stomach (plate stays rigid and caps the spring), and drives
// it with leafcore's damped chest spring. Integrates seamlessly with LookBulgeLink (Body Sliders): Slim bellies jiggle subtly while Portly /
// Corpulent bellies scale up smoothly.
using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Meitou.Data.Characters;
using Meitou.Data.Ogre;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

public static class BellyConfig
{
    public const string Off = "Off", Firm = "Firm", Soft = "Soft", Loose = "Loose", Bouncy = "Bouncy", ExtraBoing = "Extra Boing";
    public static readonly string[] Presets = [Off, Firm, Soft, Loose, Bouncy, ExtraBoing];
    static volatile string s_preset = Off;
    public static string Preset => s_preset;
    public static bool On => s_preset != Off;
    public static bool Boing => s_preset == ExtraBoing;

    public static void Set(string? preset) =>
        s_preset = preset is Firm or Soft or Loose or Bouncy or ExtraBoing ? preset : Off;

    /// <summary>Always skips Skeleton/robotic bodies; skips Hive bodies unless GluteConfig.Hivers is enabled.</summary>
    public static bool AppliesTo(string? bodyPath, string? skelName = null) =>
        On && !GluteConfig.IsSkeletonBody(bodyPath) && (GluteConfig.Hivers || !GluteConfig.IsHiveBody(bodyPath, skelName));

    /// <summary>Damped spring parameters for the belly (lower natural frequency than glutes for heavier midsection mass), scaled by
    /// <paramref name="bulgeScale"/> from LookBulgeLink (1.0 for neutral bodies, 0.55..1.85 with Body Sliders).</summary>
    public static LeafChestParams Params(string preset, float bulgeScale = 1f)
    {
        float sc = float.IsFinite(bulgeScale) ? Math.Clamp(bulgeScale, 0.55f, 1.85f) : 1f;
        var p = new LeafChestParams { Size = (uint)Unsafe.SizeOf<LeafChestParams>(), Gain = 1f };
        (p.Hz, p.Damp, p.Gain, p.MaxUp, p.MaxSide, p.MaxIn, p.SideGain, p.InGain) = preset switch
        {
            Firm => (3.5f, 0.42f, 0.90f, 0.20f, 0.11f, 0.06f, 0.18f, 0.20f),
            Loose => (2.2f, 0.26f, 1.10f, 0.44f, 0.19f, 0.10f, 0.24f, 0.30f),
            Bouncy => (2.5f, 0.20f, 1.45f, 0.56f, 0.22f, 0.14f, 0.28f, 0.40f),
            ExtraBoing => (2.6f, 0.16f, 1.90f, 0.68f, 0.25f, 0.18f, 0.32f, 0.50f),
            _ => (2.8f, 0.33f, 1.00f, 0.32f, 0.15f, 0.08f, 0.21f, 0.25f),   // Soft
        };
        p.Gain *= sc;
        p.MaxUp *= sc;
        p.MaxSide *= sc;
        p.MaxIn *= MathF.Min(sc, 1.35f);   // keep inward clamp conservative so the belly never sinks into the spine
        return p;
    }
}

/// <summary>Pure C# body-mesh belly reweighter: locates the front midsection between Pelvis and Spine2, blends a single LEAF_belly bone with
/// a smooth raised-cosine falloff, and records the affected vertices for snug-garment transfer.</summary>
public static class BellyRig
{
    public const int Version = 1;
    public const float MinShare = 0.02f;

    public readonly record struct Result(
        int ParentBone,
        Vector3 BindPos,
        Vector3[] BellyPos,
        float[] BellyShare,
        int Changed);

    public static bool TryApply(
        IReadOnlyList<IReadOnlyList<Vector3>> subPos,
        IReadOnlyList<List<(uint V, ushort B, float W)>> subAsg,
        SkeletonRig body,
        ushort bellyBoneHandle,
        bool boing,
        out List<(uint V, ushort B, float W)>[] newAsg,
        out Result result,
        out string why)
    {
        newAsg = [];
        result = default;
        why = "";
        int pelvis = body.Handle("Bip01 Pelvis") ?? -1;
        int spine = body.Handle("Bip01 Spine") ?? -1;
        int spine1 = body.Handle("Bip01 Spine1") ?? -1;
        int spine2 = body.Handle("Bip01 Spine2") ?? -1;
        int parent = spine >= 0 ? spine : spine1;
        if (parent < 0 || pelvis < 0 || spine1 < 0) { why = "missing torso bones (Pelvis/Spine/Spine1)"; return false; }

        float pelvisY = body.BindPosition[pelvis].Y;
        float spine1Y = body.BindPosition[spine1].Y;
        float spine2Y = spine2 >= 0 ? body.BindPosition[spine2].Y : spine1Y + (spine1Y - pelvisY);
        float spineZ = (body.BindPosition[parent].Z + body.BindPosition[spine1].Z) * 0.5f;
        float torsoH = MathF.Max(spine2Y - pelvisY, 1.5f);
        float yMin = pelvisY - torsoH * 0.08f;
        float yMax = spine2Y - torsoH * 0.14f;
        float yCenter = pelvisY + (spine1Y - pelvisY) * 0.55f;

        // First pass: measure front-torso extents (frontZ and half-width) on torso-weighted vertices in the belly band
        var zs = new List<float>();
        var xs = new List<float>();
        for (int s = 0; s < subPos.Count; s++)
        {
            var pos = subPos[s];
            var byV = Group(subAsg[s]);
            foreach (var (v, list) in byV)
            {
                if (v >= pos.Count || !IsTorsoVert(list, pelvis, spine, spine1, spine2)) continue;
                var p = pos[(int)v];
                if (!float.IsFinite(p.X + p.Y + p.Z)) continue;
                if (p.Y < yMin || p.Y > yMax || p.Z <= spineZ + 0.10f) continue;
                zs.Add(p.Z);
                xs.Add(MathF.Abs(p.X));
            }
        }
        if (zs.Count < 8) { why = $"too few front-torso vertices ({zs.Count})"; return false; }
        zs.Sort(); xs.Sort();
        float frontZ = zs[(int)(zs.Count * 0.92f)];
        float halfW = MathF.Max(xs[(int)(xs.Count * 0.90f)], 0.9f);
        float depth = MathF.Max(frontZ - spineZ, 0.55f);
        float rx = halfW * 0.90f;
        float ry = MathF.Max((yMax - yMin) * 0.52f, 0.75f);
        float rz = MathF.Max(depth * 0.85f, 0.45f);
        float peak = boing ? 0.86f : 0.72f;

        newAsg = new List<(uint V, ushort B, float W)>[subPos.Count];
        var bellyPos = new List<Vector3>();
        var bellyShare = new List<float>();
        Vector3 wSum = Vector3.Zero;
        float wTot = 0f;
        int changed = 0;

        for (int s = 0; s < subPos.Count; s++)
        {
            var pos = subPos[s];
            var byV = Group(subAsg[s]);
            var outList = new List<(uint, ushort, float)>(subAsg[s].Count + 64);
            foreach (var (v, list) in byV)
            {
                float share = 0f;
                if (v < pos.Count && IsTorsoVert(list, pelvis, spine, spine1, spine2))
                {
                    var p = pos[(int)v];
                    if (float.IsFinite(p.X + p.Y + p.Z) && p.Z > spineZ + 0.12f && p.Y >= yMin && p.Y <= yMax)
                    {
                        float dx = p.X / rx;
                        float dy = (p.Y - yCenter) / ry;
                        float dz = MathF.Max(0f, frontZ - p.Z) / rz;
                        float r = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                        if (r < 1f)
                        {
                            float c = 0.5f + 0.5f * MathF.Cos(MathF.PI * r);
                            share = peak * MathF.Pow(c, boing ? 1.0f : 1.35f);
                        }
                    }
                }
                if (share < MinShare)
                {
                    foreach (var (b, w) in list) outList.Add((v, b, w));
                    continue;
                }
                share = MathF.Min(share, 0.92f);
                var ws = new List<(ushort B, float W)>(list.Count);
                float tot = 0f;
                foreach (var (b, w) in list)
                {
                    if (!(w > 0f) || !float.IsFinite(w)) continue;
                    tot += w;
                    ws.Add((b, w));
                }
                if (!(tot > 1e-6f))
                {
                    foreach (var (b, w) in list) outList.Add((v, b, w));
                    continue;
                }
                ws.Sort((a, b) => b.W.CompareTo(a.W));
                if (ws.Count > 3) ws.RemoveRange(3, ws.Count - 3);
                float kept = ws.Sum(t => t.W);
                if (!(kept > 1e-6f))
                {
                    foreach (var (b, w) in list) outList.Add((v, b, w));
                    continue;
                }
                foreach (var (b, w) in ws) outList.Add((v, b, w / kept * (1f - share)));
                outList.Add((v, bellyBoneHandle, share));
                var pv = pos[(int)v];
                bellyPos.Add(pv);
                bellyShare.Add(share);
                wSum += pv * share;
                wTot += share;
                changed++;
            }
            newAsg[s] = outList;
        }

        if (changed < 6 || !(wTot > 1e-4f)) { why = $"too few belly vertices ({changed})"; return false; }
        var bind = wSum / wTot;
        result = new Result(parent, bind, [.. bellyPos], [.. bellyShare], changed);
        return true;
    }

    static bool IsTorsoVert(List<(ushort B, float W)> list, int pelvis, int spine, int spine1, int spine2)
    {
        float tot = 0f, torso = 0f;
        foreach (var (b, w) in list)
        {
            if (!(w > 0f) || !float.IsFinite(w)) continue;
            tot += w;
            if (b == pelvis || b == spine || b == spine1 || b == spine2) torso += w;
        }
        return tot > 1e-6f && torso / tot >= 0.5f;
    }

    static SortedDictionary<uint, List<(ushort B, float W)>> Group(List<(uint V, ushort B, float W)> old)
    {
        var byV = new SortedDictionary<uint, List<(ushort B, float W)>>();
        foreach (var (v, b, w) in old)
        {
            if (!byV.TryGetValue(v, out var l)) byV[v] = l = [];
            l.Add((b, w));
        }
        return byV;
    }
}

/// <summary>Snug shirts/tunics over the stomach follow the belly spring (cloth/light 1.0, medium 0.5, heavy/plate 0.0 + rigid cap).</summary>
public static class BellyTransfer
{
    public const float Reach = 0.9f, MinShare = 0.01f, RigidCap = 0.03f;
    static readonly ConcurrentDictionary<string, Lazy<string?>> s_copies = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConditionalWeakTable<object, StrongBox<bool>> s_capped = new();
    public static long Copies, Moved, Capped;

    public static void SetCap(object asset, bool on) { if (on) { s_capped.AddOrUpdate(asset, new StrongBox<bool>(true)); Interlocked.Increment(ref Capped); } }
    public static bool CapOf(object asset) => s_capped.TryGetValue(asset, out var b) && b.Value;

    public static List<(uint V, ushort B, float W)> Blend(
        IReadOnlyList<Vector3> pos,
        List<(uint V, ushort B, float W)> old,
        Vector3[] bPos,
        float[] bShare,
        float factor,
        int pelvis, int spine, int spine1, int spine2,
        int bellyHandle,
        out int changed,
        out bool near)
    {
        changed = 0; near = false;
        var byV = new SortedDictionary<uint, List<(ushort B, float W)>>();
        foreach (var (v, b, w) in old) { if (!byV.TryGetValue(v, out var l)) byV[v] = l = []; l.Add((b, w)); }
        var outList = new List<(uint, ushort, float)>(old.Count + 64);
        foreach (var (v, list) in byV)
        {
            float tot = 0f, torso = 0f;
            foreach (var (b, w) in list)
            {
                if (!(w > 0f) || !float.IsFinite(w)) continue;
                tot += w;
                if (b == pelvis || b == spine || b == spine1 || b == spine2) torso += w;
            }
            float share = 0f;
            if (tot > 1e-6f && torso / tot >= 0.5f && v < pos.Count && float.IsFinite(pos[(int)v].X + pos[(int)v].Y + pos[(int)v].Z))
            {
                var p = pos[(int)v];
                float best = Reach * Reach;
                int bi = -1;
                for (int i = 0; i < bPos.Length; i++)
                {
                    float d = Vector3.DistanceSquared(p, bPos[i]);
                    if (d < best) { best = d; bi = i; }
                }
                if (bi >= 0)
                {
                    near = true;
                    share = bShare[bi] * (1f - MathF.Sqrt(best) / Reach) * factor;
                }
            }
            if (!(share >= MinShare))
            {
                foreach (var (b, w) in list) outList.Add((v, b, w));
                continue;
            }
            share = MathF.Min(share, 0.92f);
            var ws = new List<(int B, float W)>();
            foreach (var (b, w) in list)
            {
                if (!(w > 0f) || !float.IsFinite(w)) continue;
                float x = w / tot;
                if (b == pelvis || b == spine || b == spine1 || b == spine2) x -= share * (w / torso);
                if (x > 0f) ws.Add((b, x));
            }
            ws.Sort((a, c) => c.W.CompareTo(a.W));
            if (ws.Count > 3) ws.RemoveRange(3, ws.Count - 3);
            float s = ws.Sum(t => t.W);
            if (!(s > 1e-6f)) { foreach (var (b, w) in list) outList.Add((v, b, w)); continue; }
            foreach (var (b, w) in ws) outList.Add((v, (ushort)b, w / s * (1f - share)));
            outList.Add((v, (ushort)bellyHandle, share));
            changed++;
        }
        return outList;
    }

    public static string? CopyFor(string wornFile, BodyExtrasSpec spec, ExtRig ext, float factor, out bool rigid)
    {
        rigid = false;
        if (spec.Belly < 0 || spec.BellyPos.Length == 0 || string.IsNullOrEmpty(Leaf.RigFilesDir)) return null;
        var rig = ext.Rig;
        int pelvis = rig.Handle("Bip01 Pelvis") ?? -1, spine = rig.Handle("Bip01 Spine") ?? -1,
            spine1 = rig.Handle("Bip01 Spine1") ?? -1, spine2 = rig.Handle("Bip01 Spine2") ?? -1;
        int bh = ext.ExtrasBase + spec.Belly;
        string key = wornFile + "|" + spec.RigMeshPath + "|b|" + bh + "|" + factor.ToString(System.Globalization.CultureInfo.InvariantCulture);
        bool nearAny = false;
        var path = s_copies.GetOrAdd(key, _ => new Lazy<string?>(() =>
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(wornFile);
                var mesh = OgreMeshReader.Read(bytes);
                if (mesh.SharedVertexData is not null) return null;
                var subPos = mesh.SubMeshes.Select(sm => (IReadOnlyList<Vector3>)(sm.VertexData?.ReadPositions() ?? [])).ToList();
                int changed = 0;
                byte[] copy = MeshRemap.ReplaceAssignments(bytes, (sub, old) =>
                {
                    var neu = Blend(sub < subPos.Count ? subPos[sub] : [], old, spec.BellyPos, spec.BellyShare, factor, pelvis, spine, spine1, spine2, bh, out int c, out bool near);
                    changed += c; nearAny |= near;
                    return neu;
                });
                if (changed == 0) return nearAny ? "" : null;
                string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Convert.ToHexString(SHA256.HashData(bytes)) + key + BellyRig.Version)))[..12];
                Directory.CreateDirectory(Leaf.RigFilesDir);
                string outPath = Path.Combine(Leaf.RigFilesDir, $"{Path.GetFileNameWithoutExtension(wornFile)}.leafbelly.{hash}.mesh");
                if (!File.Exists(outPath) || new FileInfo(outPath).Length != copy.Length) { File.WriteAllBytes(outPath + ".tmp", copy); File.Move(outPath + ".tmp", outPath, overwrite: true); }
                Interlocked.Increment(ref Copies); Interlocked.Add(ref Moved, changed);
                Leaf.LogRule("belly garment " + Path.GetFileName(wornFile), $"LEAF belly garment '{Path.GetFileName(wornFile)}': {changed} vertices follow the belly (class factor {factor:0.0}); copy {Path.GetFileName(outPath)}");
                return outPath;
            }
            catch (Exception e) { Leaf.LogRule("belly garment refused " + Path.GetFileName(wornFile), $"LEAF belly garment '{Path.GetFileName(wornFile)}': none ({e.GetType().Name}: {e.Message})"); return null; }
        })).Value;
        if (path == "") { rigid = factor <= 0; return null; }
        if (path is null && factor <= 0) rigid = Covers(wornFile, spec, pelvis, spine, spine1, spine2);
        return string.IsNullOrEmpty(path) ? null : path;
    }

    static bool Covers(string wornFile, BodyExtrasSpec spec, int pelvis, int spine, int spine1, int spine2)
    {
        try
        {
            var mesh = OgreMeshReader.Read(File.ReadAllBytes(wornFile));
            foreach (var sm in mesh.SubMeshes)
            {
                var p = sm.VertexData?.ReadPositions() ?? [];
                var old = sm.BoneAssignments.Select(a => (a.VertexIndex, a.BoneIndex, a.Weight)).ToList();
                Blend(p, old, spec.BellyPos, spec.BellyShare, 1f, pelvis, spine, spine1, spine2, 0, out _, out bool near);
                if (near) return true;
            }
        }
        catch { }
        return false;
    }
}

/// <summary>One character's belly spring (leafcore's chest spring with Bip01 Spine as the frame, driving LEAF_belly).</summary>
public sealed unsafe class BellyChar
{
    public const int Max = 64;
    public static int Live, Writes, Releases, Faults, Held, NonFinite, Evicted, Refused;
    long _drawnMs;
    int _counted = 1;
    public bool Capped => _capped;
    public bool Off => _off;
    bool _capped;
    readonly ChestHandle _h;
    readonly object _state, _asset;
    readonly int _belly, _spine, _spine1;
    readonly Vector3 _bind, _up, _in;
    readonly Quaternion _spineBind;
    bool _stepped, _released, _haveOrigin, _off;
    double _tLast;
    Vector3 _origin;
    readonly float[] _offs = new float[6];

    BellyChar(object state, object asset, ExtRig ext, int bellyHandle, nint h)
    {
        _state = state; _asset = asset; _h = new ChestHandle(h); _belly = bellyHandle;
        var rig = ext.Rig;
        _spine = rig.Handle("Bip01 Spine") ?? rig.Handle("Bip01 Spine1") ?? 0;
        _spine1 = rig.Handle("Bip01 Spine1") ?? _spine;
        _bind = rig.BindPosition[bellyHandle];
        var qInv = rig.BindRotationInverse[_spine];
        _spineBind = Quaternion.Inverse(qInv);
        _up = Vector3.Normalize(Vector3.Transform(Vector3.UnitY, qInv));
        _in = Vector3.Normalize(Vector3.Transform(-Vector3.UnitZ, qInv));   // inward = toward the spine (-Z in model space)
        _drawnMs = GluteChar.Now();
        Interlocked.Increment(ref Live);
    }

    ~BellyChar() { if (Interlocked.Exchange(ref _counted, 0) == 1) Interlocked.Decrement(ref Live); Report.Belly.Retire(Book); }
    static int s_serial;
    public readonly CounterLedger.Entry Book = Report.Belly.Open("belly " + Interlocked.Increment(ref s_serial));
    public float OffMaxSeen;
    public bool Retired => Book.IsRetired;

    public void Retire()
    {
        _off = true;
        if (Interlocked.Exchange(ref _counted, 0) == 1) Interlocked.Decrement(ref Live);
        Report.Belly.Retire(Book);
        _h.Dispose();
    }

    void BookStep()
    {
        var n = new LeafChestCounters { Size = (uint)sizeof(LeafChestCounters) };
        try { if (_h.IsClosed || LeafCore.leaf_chest_get_counters(_h, &n) != LeafCore.Ok) return; }
        catch (ObjectDisposedException) { return; }
        Span<long> v = stackalloc long[7] { n.Steps, n.Resets, n.UpCaps, n.SideCaps, n.InCaps, n.OffN, float.IsFinite(n.OffSum) ? (long)(n.OffSum * 1e6) : -1 };
        Report.Belly.Update(Book, v);
        if (float.IsFinite(n.OffMax) && n.OffMax > OffMaxSeen && n.OffMax < 100f) OffMaxSeen = n.OffMax;
    }

    static readonly ConditionalWeakTable<object, BellyChar> s_byState = new();
    static readonly object s_gate = new();

    public static IEnumerable<BellyChar> All() { foreach (var kv in s_byState) if (!kv.Value.Retired) yield return kv.Value; }

    public static void Drop(object state)
    {
        BellyChar? gone;
        lock (s_gate) { if (!s_byState.TryGetValue(state, out gone)) return; s_byState.Remove(state); }
        gone.Retire();
    }

    public static BellyChar? For(object state, object asset, ExtRig ext, int bellyHandle)
    {
        if (!BellyConfig.On || string.IsNullOrEmpty(Leaf.CoreVersion)) return null;
        if (s_byState.TryGetValue(state, out var c) && ReferenceEquals(c._asset, asset) && c._belly == bellyHandle && !c.Retired) return c;
        lock (s_gate)
        {
            if (s_byState.TryGetValue(state, out c))
            {
                if (ReferenceEquals(c._asset, asset) && c._belly == bellyHandle && !c.Retired) return c;
                s_byState.Remove(state);
                c.Retire();
            }
            if (Volatile.Read(ref Live) >= Max)
            {
                var list = new List<BellyChar>();
                foreach (var kv in s_byState) if (!kv.Value.Retired) list.Add(kv.Value);
                int v = GluteChar.PickVictim(list.Select(x => x._drawnMs).ToArray(), GluteChar.Now(), GluteChar.IdleMs);
                if (v < 0) { Interlocked.Increment(ref Refused); return null; }
                s_byState.Remove(list[v]._state);
                list[v].Retire();
                Interlocked.Increment(ref Evicted);
            }
            nint h = LeafCore.leaf_chest_create();
            if (h == 0) { Interlocked.Increment(ref Faults); return null; }
            c = new BellyChar(state, asset, ext, bellyHandle, h);
            s_byState.AddOrUpdate(state, c);
            Leaf.LogRule("belly running", $"LEAF belly spring running on a character (preset {BellyConfig.Preset})");
            return c;
        }
    }

    public static Vector3 Rest(in Vector3 bind, in Matrix4x4 spineSkin, in Matrix4x4 spine1Skin) =>
        Vector3.Transform(bind, spineSkin) * 0.65f + Vector3.Transform(bind, spine1Skin) * 0.35f;

    public void Step(Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world, bool ragdoll)
    {
        if (_off || !BellyConfig.On || _h.IsClosed) return;
        if (bones.Length <= Math.Max(_belly, Math.Max(_spine, _spine1))) return;
        if (ragdoll || States.ChestRelease(_state, out _))
        {
            if (!_released) { _released = true; Interlocked.Increment(ref Releases); }
            LeafCore.leaf_chest_reset(_h); _stepped = false;
            return;
        }
        _released = false;
        _drawnMs = GluteChar.Now();
        bool snap = previous.Length == bones.Length && previous[_spine].Equals(bones[_spine]) && previous[_belly].Equals(bones[_belly]);
        var rest = Rest(_bind, bones[_spine], bones[_spine1]);
        double t = ClothClock.GameSeconds;
        float dt;
        if (!_stepped) { dt = 0; _tLast = t; } else { double d = t - _tLast; if (d > 0) _tLast = t; else d = 0; dt = (float)d; }
        if (dt > 0 || !_stepped)
        {
            if (!Matrix4x4.Decompose(world, out _, out var qWorld, out var pWorld)) return;
            if (!_haveOrigin || Vector3.Distance(pWorld, _origin) > Leaf.RebaseDistance)
            {
                if (_haveOrigin) LeafCore.leaf_chest_reset(_h);
                _origin = new Vector3(MathF.Round(pWorld.X), MathF.Round(pWorld.Y), MathF.Round(pWorld.Z)); _haveOrigin = true;
            }
            var w = world; w.Translation -= _origin;
            var pb = Vector3.Transform(rest, w);
            if (!Matrix4x4.Decompose(bones[_spine], out _, out var qSkin, out _)) return;
            var qSpineWorld = Quaternion.Normalize(qWorld * Quaternion.Normalize(qSkin * _spineBind));
            var m = Matrix4x4.CreateFromQuaternion(qSpineWorld);
            float* pW = stackalloc float[6] { pb.X, pb.Y, pb.Z, pb.X, pb.Y, pb.Z };
            float* rinv = stackalloc float[9] { m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33 };
            float* up = stackalloc float[3] { _up.X, _up.Y, _up.Z };
            float* inn = stackalloc float[3] { _in.X, _in.Y, _in.Z };
            float bulgeScale = LookBulgeLink.Of(_asset).BellyScale;
            var prm = BellyConfig.Params(BellyConfig.Preset, bulgeScale);
            _capped = BellyTransfer.CapOf(_asset);
            if (_capped)
            {
                prm.MaxUp = MathF.Min(prm.MaxUp, BellyTransfer.RigidCap);
                prm.MaxSide = MathF.Min(prm.MaxSide, BellyTransfer.RigidCap);
                prm.MaxIn = MathF.Min(prm.MaxIn, BellyTransfer.RigidCap);
            }
            int rc;
            try { fixed (float* off = _offs) rc = LeafCore.leaf_chest_step(_h, &prm, pW, rinv, up, inn, dt, off); }
            catch (ObjectDisposedException) { _off = true; return; }
            _stepped = true;
            if (rc != LeafCore.Ok) { _off = true; Interlocked.Increment(ref Faults); Leaf.Fault("belly", LeafCore.LastError()); return; }
            BookStep();
        }
        else Interlocked.Increment(ref Held);
        if (!Matrix4x4.Decompose(bones[_spine], out var sSkin, out var qS, out _)) return;
        var qDer = Quaternion.Normalize(qS * _spineBind);
        float sc = sSkin.Y;
        var db = Vector3.Transform(new Vector3(_offs[0], _offs[1], _offs[2]) * sc, qDer) + (rest - Vector3.Transform(_bind, bones[_belly]));
        if (!float.IsFinite(db.X + db.Y + db.Z)) { Interlocked.Increment(ref NonFinite); return; }
        bones[_belly].Translation += db;
        if (snap) previous[_belly] = bones[_belly];
        Interlocked.Increment(ref Writes);
    }
}
