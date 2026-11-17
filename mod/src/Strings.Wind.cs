// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// WP-C's strings (wind; parity checklist 2026-11-16 rows W1-W6). Keys start with wind. (Strings.cs, the PARTIAL note).
// The log lines follow the plugin's wording (ChainRig.cpp StormTick / WindDirection: "storm wind ON: ...", "wind: Kenshi's direction ...").
namespace PZA.LEAF.Meitou;

public static partial class Strings
{
    static partial void AddWind(Table t)
    {
        t.Add("wind.resolved", "LEAF wind: Meitou's weather reachable (GameHost.Gpu -> WorldGpu.Weather -> WorldWeather.World)");
        t.Add("wind.resolve_missing", "LEAF wind OFF: Meitou members not found ({0}); the cloth gets no wind");
        t.Add("wind.no_weather", "LEAF wind: no weather in this frame (no world yet, or no game database): wind 0 until there is one");
        t.Add("wind.weather_found", "LEAF wind: Meitou's weather found; the speed is WindAt at each wearer, the direction / name / strength the camera's weather");
        t.Add("wind.config", "LEAF wind settings: windScale {0} (preset {1}, Liveliness {2}), source {3}, gusts +-{4} %, AutoRigWind {5}, apparent wind {6} (BeadAirDrag {7}), storm wind {8} (StormBoostPct {9}), z mirror {10}");
        t.Add("wind.storm_on", "LEAF storm wind ON: weather '{0}' at strength {1} -> the wind grows to x{2} over a few seconds (StormBoostPct {3})");
        t.Add("wind.storm_off", "LEAF storm wind off: weather '{0}' (strength {1}) -> back to the game's own wind (was at x{2}; StormBoostPct {3})");
        t.Add("wind.storm_minute", "LEAF storm wind: x{0} now (aiming at x{1}), weather '{2}' strength {3}, {4} boosted frames this session");
        t.Add("wind.storm_fault", "LEAF storm wind: reading Meitou's weather FAILED ({0}) - storm wind off for this session");
        t.Add("wind.dir_fault", "LEAF wind: reading Meitou's wind direction FAILED ({0}) - back to LEAF's invented sweep for this session");
        t.Add("wind.dir_refused", "LEAF wind: Meitou's direction ({0}, {1}) is not a ground direction - kept the last one");
        t.Add("wind.minute", "LEAF wind (60 s): Meitou's direction ({0}, {1}), aimed at ({2}, {3}), LEAF's smoothed ({4}, {5}), gusts +-{6} %, z mirror {7}");
        t.Add("wind.five", "LEAF wind (5 s): source {0} m/s at the camera along ({1}, {2}) [{3}], weather '{4}' strength {5}, storm x{6} (aiming x{7}); push dir ({8}, {9}), bone gust {10}; pushes: cloth {11}, beads {12}, cape {15}; last push per wearer (units/s^2): {13}; direction from {14}");
        t.Add("wind.providers", "LEAF wind providers: auto-cloth {0}, hand-rig cape {1}, hand-rig cape with the indoor fade {2}");
        t.Add("wind.teleport", "LEAF apparent wind '{0}': wearer jumped (teleport / load / far travel) - velocity reset");
    }
}
