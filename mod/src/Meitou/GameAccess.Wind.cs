// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// WP-C (wind, parity checklist 2026-11-16 rows W1-W6): Meitou's weather, reached host-side (MeitouClient 0.20.1, read in the clone at ae1a402;
// facts and paths only):
//   - GameHost.Gpu (internal WorldGpu, GameAccess.States.cs) -> WorldGpu.Weather (public field, WorldWeather?, Rendering/Frame/WorldGpu.cs:349;
//     null without a game database) -> WorldWeather.World (public, WeatherWorld, Rendering/Sky/WorldWeather.cs:57);
//   - WeatherWorld.WindAt(x, z) -> (Speed units/s, Vector2 Direction (x, z)) = the scheduled wind of the region at that place
//     (Meitou.Data/World/WeatherWorld.cs:169; what Meitou's own wind generators and rotors read, Audio/WorldAudio.cs:286);
//   - WeatherWorld.Current (WeatherState, :133) = the camera's weather: Weather.Name, Strength, WindDirection, WindSpeed, RegionName;
//     WeatherWorld.ForcedWeather (:145) non-null while a weather is forced at the camera (WindAt then still gives the schedule's wind).
// The plugin reads the same two things in Kenshi: GameWorld::getWindSpeed(pos) (local) and the ACTIVE (camera) region weather's direction,
// name and strength (LEAF src ChainRig.cpp ReadGameWindDirInner / ReadStormWeatherInner, read only).
using System.Numerics;
using HarmonyLib;
using Meitou.Data.World;

namespace PZA.LEAF.Meitou.Game;

public static partial class GameAccess
{
    public static AccessTools.FieldRef<object, object?>? GpuWeather;
    static bool s_windResolved;
    static List<string> s_windMissing = new();

    /// <summary>The wind lookups (GameHost.Gpu, WorldGpu.Weather); returns the names that failed (empty = all there). Safe to call again.</summary>
    public static List<string> ResolveWind()
    {
        if (s_windResolved) return s_windMissing;
        s_windResolved = true;
        var missing = new List<string>();
        var asm = typeof(global::Meitou.Modding.IMod).Assembly;
        var host = asm.GetType("Meitou.Game.GameHost");
        var gpu = asm.GetType("Meitou.Game.Rendering.Frame.WorldGpu");
        if (HostGpu is null && host is not null)
        {
            var hf = AccessTools.Field(host, "Gpu");
            if (hf is not null && !hf.FieldType.IsValueType) HostGpu = AccessTools.FieldRefAccess<object?>(host, "Gpu");
        }
        if (HostGpu is null) missing.Add("field GameHost.Gpu");
        var wf = gpu is null ? null : AccessTools.Field(gpu, "Weather");
        if (wf is null || !typeof(global::Meitou.Game.Rendering.Sky.WorldWeather).IsAssignableFrom(wf.FieldType))
            missing.Add($"field WorldGpu.Weather ({(wf is null ? "absent" : wf.FieldType.Name)})");
        else GpuWeather = AccessTools.FieldRefAccess<object?>(gpu, "Weather");
        s_windMissing = missing;
        return missing;
    }

    /// <summary>Meitou's weather world for this host frame; null before a world / without a game database / when the lookups failed.</summary>
    public static WeatherWorld? WeatherOf(object? host)
    {
        if (host is null || HostGpu is null || GpuWeather is null) return null;
        var gpu = HostGpu(host);
        if (gpu is null) return null;
        return (GpuWeather(gpu) as global::Meitou.Game.Rendering.Sky.WorldWeather)?.World;
    }

    /// <summary>The camera's weather as the plugin reads Kenshi's active region weather: name, strength (0..1), the wind's ground direction
    /// (x, z; Meitou's own convention) and speed (units/s), whether a weather is forced, and the region's name.</summary>
    public readonly record struct CameraWeather(string Name, float Strength, Vector2 Direction, float Speed, bool Forced, string Region);

    public static CameraWeather? CameraWeatherOf(WeatherWorld w)
    {
        var c = w.Current;
        if (c is null) return null;
        return new CameraWeather(c.Weather?.Name ?? "", c.Strength, c.WindDirection, c.WindSpeed, w.ForcedWeather is not null, c.RegionName ?? "");
    }
}
