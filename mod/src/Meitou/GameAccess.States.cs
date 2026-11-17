// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// WP-B's lookups (states, safety, LOD; parity checklist 2026-11-16, rows S1-S11, L1): where the eye is, which world is drawn, and the renderer
// whose states the cloth rides on. MeitouClient 0.20.1, read in the clone at ae1a402 (facts and paths only):
//   - GameHost.Gpu (internal WorldGpu, GameHost.cs:444) -> WorldGpu.Characters (the CharacterRenderer, Rendering/Frame/WorldGpu.cs:289);
//   - GameHost.Camera (internal field, GameHost.cs:346) -> WorldCamera.Eye (public, Rendering/Frame/WorldCamera.cs:118): the eye the draw list
//     and the renderer's reach tests use (GameHost.Characters.cs:50, CharacterRenderer.cs:773);
//   - GameHost.Saves (GameHost.cs:114) -> GameSaves.WorldEpoch (Host/GameSaves.cs:311): counts the worlds; a load bumps it (GameSaves.cs:497) and
//     it is bits 56+ of every draw key (GameHost.Characters.cs:506), so a loaded world's characters never reuse the old world's CharState.
// Resolved lazily on the first host frame. A missing one switches only the state rules off (logged once): the cloth then runs as before WP-B.
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using HarmonyLib;

namespace PZA.LEAF.Meitou.Game;

public static partial class GameAccess
{
    public static AccessTools.FieldRef<object, object?>? HostGpu, GpuCharacters, HostCamera, HostSaves;
    public static AccessTools.FieldRef<object, int>? SavesWorldEpoch;
    public static Func<object, Vector3>? CameraEye;
    /// <summary>CharState.Interior (WorldObjectRenderer.InteriorMemo, CharacterRenderer.cs:632) holds the renderer's indoors answer for the
    /// character, asked again in Track before every pose (CharacterRenderer.cs:1349): Set and Volume != null = in a loaded building's interior
    /// (WorldObjectRenderer.cs:1770-1795). Optional: null = indoors unknown (treated as outdoors, as before).</summary>
    public static Func<object, bool>? StateIndoors;

    /// <summary>The state rules' lookups; returns the names that failed (empty = all there). Safe to call more than once.</summary>
    public static List<string> ResolveStates()
    {
        var missing = new List<string>();
        var asm = typeof(global::Meitou.Modding.IMod).Assembly;
        AccessTools.FieldRef<object, F>? Fr<F>(Type? t, string field)
        {
            if (t is null) { missing.Add("type for " + field); return null; }
            var fi = AccessTools.Field(t, field);
            if (fi is null || !(fi.FieldType == typeof(F) || !typeof(F).IsValueType && typeof(F).IsAssignableFrom(fi.FieldType) || typeof(F) == typeof(object) && !fi.FieldType.IsValueType))
            { missing.Add($"field {t.Name}.{field} ({(fi is null ? "absent" : fi.FieldType.Name)})"); return null; }
            return AccessTools.FieldRefAccess<F>(t, field);
        }
        var host = asm.GetType("Meitou.Game.GameHost");
        var gpu = asm.GetType("Meitou.Game.Rendering.Frame.WorldGpu");
        var saves = asm.GetType("Meitou.Game.Host.GameSaves");
        HostGpu = Fr<object?>(host, "Gpu");
        GpuCharacters = Fr<object?>(gpu, "Characters");
        HostCamera = Fr<object?>(host, "Camera");
        HostSaves = Fr<object?>(host, "Saves");
        SavesWorldEpoch = Fr<int>(saves, "WorldEpoch");
        var cam = asm.GetType("Meitou.Game.Rendering.Frame.WorldCamera");
        var eye = cam is null ? null : AccessTools.Property(cam, "Eye");
        if (eye is null || eye.PropertyType != typeof(Vector3) || eye.GetMethod is null) missing.Add("property WorldCamera.Eye");
        else
        {   // a compiled getter (object -> Vector3); no reflection per frame
            var p = Expression.Parameter(typeof(object), "camera");
            CameraEye = Expression.Lambda<Func<object, Vector3>>(Expression.Property(Expression.Convert(p, cam!), eye), p).Compile();
        }
        try
        {   // optional (not in `missing`): the indoors answer, compiled once (the memo type is not public)
            var interior = AccessTools.Field(CharState, "Interior");
            var memoType = interior?.FieldType;
            var set = memoType is null ? null : AccessTools.Field(memoType, "Set");
            var vol = memoType is null ? null : AccessTools.Field(memoType, "Volume");
            if (interior is not null && set is not null && vol is not null && set.FieldType == typeof(bool) && !vol.FieldType.IsValueType)
            {
                var p = Expression.Parameter(typeof(object), "state");
                var memo = Expression.Field(Expression.Convert(p, CharState), interior);
                var body = Expression.AndAlso(Expression.Field(memo, set), Expression.NotEqual(Expression.Field(memo, vol), Expression.Constant(null, vol.FieldType)));
                StateIndoors = Expression.Lambda<Func<object, bool>>(body, p).Compile();
            }
        }
        catch (Exception) { StateIndoors = null; }
        return missing;
    }

    /// <summary>The world epoch in a draw key (bits 56..62).</summary>
    public static int KeyEpoch(long key) => (int)((key >> 56) & 0x7F);

    /// <summary>A character id as one number (slot in the high half, generation in the low half): the snapshot table's key.</summary>
    public static long IdNumber(int slot, uint gen) => (long)slot << 32 | gen;
}
