// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Seamless integration with Meitou's LookBulges API (MeitouClient >= 0.36.0, used by Body Sliders and any other look-bulge mod):
//   - Reads CharacterAppearance.Bulges via cached reflection (so LEAFMeitou stays compatible with MeitouClient 0.33.0 at compile time).
//   - Converts outward torso / pelvis bulges into cloth & back-cape colliders (LeafCore.BoneCapClothes) so coats, aprons, ponchos and
//     capes ride over heavy bellies and seats instead of clipping into them.
//   - Computes bounded BellyScale / GluteScale multipliers (0.55..1.85) so Slim characters jiggle subtly while Stout / Portly / Corpulent
//     characters get proportionally fuller belly and glute physics.
using System.Collections;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Meitou.Data.Characters;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

public readonly record struct BulgeSample(string Bone, Vector3 Offset, float Radius, float Push, Vector3 Direction, Vector3 Stretch);

public sealed record LookBulgeMetrics(
    float BellyPush,
    float GlutePush,
    float BellyScale,
    float GluteScale,
    LeafBoneCap[] ClothCaps,
    LeafBoneCap[] BackCaps,
    string Summary)
{
    public static readonly LookBulgeMetrics Neutral = new(0f, 0f, 1f, 1f, [], [], "none");
}

public static class LookBulgeLink
{
    static readonly ConditionalWeakTable<object, LookBulgeMetrics> s_byAsset = new();
    static bool s_resolved;
    static PropertyInfo? s_bulgesProp;
    static PropertyInfo? s_boneProp, s_offsetProp, s_radiusProp, s_pushProp, s_dirProp, s_stretchProp;
    public static int LooksWithBulges;

    public static LookBulgeMetrics Of(object? asset) =>
        asset is not null && s_byAsset.TryGetValue(asset, out var m) ? m : LookBulgeMetrics.Neutral;

    /// <summary>Reads CharacterAppearance.Bulges (empty on Meitou &lt; 0.36.0 or when no mod adds bulges).</summary>
    public static BulgeSample[] ReadBulges(CharacterAppearance? look)
    {
        if (look is null) return [];
        EnsureResolved();
        if (s_bulgesProp is null) return [];
        try
        {
            if (s_bulgesProp.GetValue(look) is not IEnumerable list) return [];
            var outList = new List<BulgeSample>();
            foreach (var item in list)
            {
                if (item is null) continue;
                EnsureItemResolved(item.GetType());
                if (s_boneProp is null || s_radiusProp is null || s_pushProp is null) continue;
                string bone = s_boneProp.GetValue(item) as string ?? "";
                if (bone.Length == 0) continue;
                var off = s_offsetProp?.GetValue(item) is Vector3 o ? o : Vector3.Zero;
                float rad = s_radiusProp.GetValue(item) is float r ? r : 0f;
                float push = s_pushProp.GetValue(item) is float p ? p : 0f;
                var dir = s_dirProp?.GetValue(item) is Vector3 d ? d : Vector3.Zero;
                var stretch = s_stretchProp?.GetValue(item) is Vector3 st ? st : Vector3.One;
                if (!float.IsFinite(rad) || !float.IsFinite(push) || !IsFinite(off) || !IsFinite(dir) || !IsFinite(stretch)) continue;
                outList.Add(new BulgeSample(bone, off, rad, push, dir, stretch));
            }
            return [.. outList];
        }
        catch { return []; }
    }

    /// <summary>Computes per-look bulge metrics and cloth/back-cape colliders, storing them against <paramref name="asset"/>.</summary>
    public static LookBulgeMetrics Build(object asset, CharacterAppearance look, SkeletonRig body)
    {
        var bulges = ReadBulges(look);
        var metrics = Compute(bulges, body);
        s_byAsset.AddOrUpdate(asset, metrics);
        if (bulges.Length > 0)
        {
            Interlocked.Increment(ref LooksWithBulges);
            Leaf.LogRule("look bulges", $"LEAF look bulges: {bulges.Length} bulge(s) -> {metrics.Summary}");
        }
        return metrics;
    }

    /// <summary>Pure computation (tested by fuzz harness): derives BellyScale, GluteScale, and cloth/back-cape capsules from bulges.</summary>
    public static unsafe LookBulgeMetrics Compute(ReadOnlySpan<BulgeSample> bulges, SkeletonRig? body)
    {
        if (bulges.Length == 0) return LookBulgeMetrics.Neutral;

        float bellyPos = 0f, bellyNeg = 0f, glutePos = 0f, gluteNeg = 0f;
        float bellyRad = 0f, gluteRad = 0f;
        int bellyCount = 0, gluteCount = 0;

        foreach (var b in bulges)
        {
            if (b.Radius <= 0.05f || MathF.Abs(b.Push) <= 0.005f || !float.IsFinite(b.Radius) || !float.IsFinite(b.Push)) continue;
            bool isBellyBone = b.Bone.Equals("Bip01 Spine", StringComparison.OrdinalIgnoreCase)
                            || b.Bone.Equals("Bip01 Spine1", StringComparison.OrdinalIgnoreCase)
                            || b.Bone.Equals("Bip01 Spine2", StringComparison.OrdinalIgnoreCase);
            bool isPelvis = b.Bone.Equals("Bip01 Pelvis", StringComparison.OrdinalIgnoreCase);
            if (!isBellyBone && !isPelvis) continue;

            float dirLen = b.Direction.Length();
            float nz = dirLen > 1e-4f ? b.Direction.Z / dirLen : (b.Offset.Z >= -0.1f ? 1f : -1f);

            // Front midsection / belly bulges (+Z)
            if ((isBellyBone || isPelvis) && nz > 0.35f)
            {
                if (b.Push > 0f) { bellyPos = MathF.Max(bellyPos, b.Push); bellyRad = MathF.Max(bellyRad, b.Radius); bellyCount++; }
                else bellyNeg = MathF.Min(bellyNeg, b.Push);
            }
            // Rear / seat / glute bulges (-Z on Pelvis or lower Spine)
            else if ((isPelvis || b.Bone.Equals("Bip01 Spine", StringComparison.OrdinalIgnoreCase)) && nz < -0.35f)
            {
                if (b.Push > 0f) { glutePos = MathF.Max(glutePos, b.Push); gluteRad = MathF.Max(gluteRad, b.Radius); gluteCount++; }
                else gluteNeg = MathF.Min(gluteNeg, b.Push);
            }
        }

        float bellyPush = bellyPos > 0f ? bellyPos : bellyNeg;
        float glutePush = glutePos > 0f ? glutePos : gluteNeg;
        float bellyScale = ScaleFromPush(bellyPush);
        float gluteScale = ScaleFromPush(glutePush);

        var clothCaps = new List<LeafBoneCap>(2);
        var backCaps = new List<LeafBoneCap>(1);
        if (body is not null)
        {
            // Front belly collider capsule on Bip01 Spine1 (fallback Bip01 Spine)
            if (bellyPos > 0.15f)
            {
                int sb = body.Handle("Bip01 Spine1") ?? body.Handle("Bip01 Spine") ?? -1;
                if (sb >= 0 && sb < body.BoneCount)
                {
                    var center = body.BindPosition[sb] + new Vector3(0f, -0.30f, 0.55f + MathF.Min(bellyPos, 5.5f) * 0.55f);
                    float r = Math.Clamp(0.95f + bellyPos * 0.42f + MathF.Min(bellyRad, 4f) * 0.08f, 0.85f, 3.6f);
                    var a = center + new Vector3(0f, 0.75f, 0f);
                    var c = center + new Vector3(0f, -0.75f, 0f);
                    clothCaps.Add(MakeCap(sb, a, c, r));
                }
            }
            // Rear / seat collider capsule on Bip01 Pelvis
            if (glutePos > 0.15f)
            {
                int pb = body.Handle("Bip01 Pelvis") ?? -1;
                if (pb >= 0 && pb < body.BoneCount)
                {
                    var center = body.BindPosition[pb] + new Vector3(0f, -0.25f, -0.60f - MathF.Min(glutePos, 5.0f) * 0.55f);
                    float r = Math.Clamp(0.90f + glutePos * 0.40f + MathF.Min(gluteRad, 4f) * 0.08f, 0.80f, 3.4f);
                    var a = center + new Vector3(-0.65f, 0f, 0f);
                    var c = center + new Vector3(0.65f, 0f, 0f);
                    var cap = MakeCap(pb, a, c, r);
                    clothCaps.Add(cap);
                    backCaps.Add(cap);
                }
            }
        }

        var inv = CultureInfo.InvariantCulture;
        string summary = $"bellyPush={bellyPush.ToString("0.##", inv)} (x{bellyScale.ToString("0.00", inv)}, n={bellyCount}), "
                       + $"glutePush={glutePush.ToString("0.##", inv)} (x{gluteScale.ToString("0.00", inv)}, n={gluteCount}), "
                       + $"caps={clothCaps.Count}";
        return new LookBulgeMetrics(bellyPush, glutePush, bellyScale, gluteScale, [.. clothCaps], [.. backCaps], summary);
    }

    public static float ScaleFromPush(float push)
    {
        if (!float.IsFinite(push)) return 1f;
        return push >= 0f
            ? Math.Clamp(1f + push * 0.28f, 1f, 1.85f)
            : Math.Clamp(1f + push * 0.35f, 0.55f, 1f);
    }

    static unsafe LeafBoneCap MakeCap(int bone, in Vector3 a, in Vector3 b, float r)
    {
        var cap = new LeafBoneCap { Size = (uint)sizeof(LeafBoneCap), Bone = bone, R = r, Kind = LeafCore.BoneCapClothes };
        cap.A[0] = a.X; cap.A[1] = a.Y; cap.A[2] = a.Z;
        cap.B[0] = b.X; cap.B[1] = b.Y; cap.B[2] = b.Z;
        return cap;
    }

    static bool IsFinite(in Vector3 v) => float.IsFinite(v.X + v.Y + v.Z);

    static void EnsureResolved()
    {
        if (s_resolved) return;
        s_resolved = true;
        s_bulgesProp = typeof(CharacterAppearance).GetProperty("Bulges", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    }

    static void EnsureItemResolved(Type t)
    {
        if (s_boneProp is not null) return;
        const BindingFlags bf = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        s_boneProp = t.GetProperty("Bone", bf);
        s_offsetProp = t.GetProperty("Offset", bf);
        s_radiusProp = t.GetProperty("Radius", bf);
        s_pushProp = t.GetProperty("Push", bf);
        s_dirProp = t.GetProperty("Direction", bf);
        s_stretchProp = t.GetProperty("Stretch", bf);
    }
}
