// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// P0 (the Meitou port plan, section 3): a tick system that logs, once and then every 10 s of real time, the characters
// whose appearance includes the Drifter's Poncho's body-skinned worn mesh (male, or the female "_f" variant the record's "mesh female"
// names). Read-only, serial steps only, no state in the world hash (display-side code; it never writes the world).
using System.Diagnostics;
using Meitou.Simulation;

namespace PZA.LEAF.Meitou;

public sealed class PonchoWatchSystem(LeafSettings settings, Action<string> log) : ITickSystem
{
    /// <summary>The worn mesh P0 looks for (bare file name, compared case-insensitively).</summary>
    public const string PonchoWornMesh = "pza_drifters_poncho_worn.mesh";

    /// <summary>The same garment's female worn mesh (Kenshi\mods\PZADriftersPoncho).</summary>
    public const string PonchoWornMeshFemale = "pza_drifters_poncho_worn_f.mesh";

    /// <summary>Both names, for the log.</summary>
    public const string Watched = PonchoWornMesh + " / " + PonchoWornMeshFemale;

    /// <summary>Seconds of real time between reports.</summary>
    const double ReportSeconds = 10.0;

    /// <summary>Most wearer lines in one report (the rest are counted).</summary>
    const int MaxListed = 16;

    readonly Stopwatch _clock = new();
    bool _reported;
    bool _failed;
    string _liveliness = "Normal";
    float _capeWind = 2.5f;

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        // Serial step: copy what the Settings page may have changed.
        _liveliness = settings.Liveliness;
        _capeWind = settings.CapeWind;
    }

    public void SlowWorld(World world)
    {
        if (_failed) return;
        if (_reported && _clock.Elapsed.TotalSeconds < ReportSeconds) return;
        _reported = true;
        _clock.Restart();
        try
        {
            Report(world);
        }
        catch (Exception e)
        {
            // One failure line, then the system stays quiet for this world (a rule that throws every tick would flood log.txt).
            _failed = true;
            log(Strings.Format("log.scan_error", e.GetType().Name + ": " + e.Message));
        }
    }

    void Report(World world)
    {
        var table = world.Characters;
        var previous = table.Previous;
        int live = 0, wearers = 0;
        var lines = new List<string>();
        for (int slot = 0; slot < previous.Length; slot++)
        {
            if (!previous[slot].Alive) continue;
            live++;
            var cold = table.Cold(slot);
            var parts = cold?.Appearance?.Parts;
            if (cold is null || parts is null) continue;
            foreach (var part in parts)
            {
                if (!IsPonchoWorn(part.Mesh)) continue;
                wearers++;
                if (lines.Count < MaxListed)
                {
                    string name = string.IsNullOrEmpty(cold.Name) ? Strings.Get("log.unnamed") : cold.Name;
                    string partSlot = part.Slot?.ToString() ?? Strings.Get("log.noslot");
                    lines.Add(Strings.Format("log.wearer", name, partSlot, part.Field, part.Mesh));
                }
            }
        }
        log(Strings.Format("log.scan", world.Tick, wearers, Watched, live, _liveliness, _capeWind));
        foreach (var line in lines) log(line);
        if (wearers > lines.Count) log(Strings.Format("log.more", wearers - lines.Count));
    }

    internal static bool IsPonchoWorn(string? mesh)
    {
        string bare = BareName(mesh);
        return string.Equals(bare, PonchoWornMesh, StringComparison.OrdinalIgnoreCase)
               || string.Equals(bare, PonchoWornMeshFemale, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A record's mesh path (".\data\items\...\x.mesh") cut to its bare name, with either separator on any OS.</summary>
    internal static string BareName(string? path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        int cut = path.LastIndexOfAny(['\\', '/']);
        return cut < 0 ? path : path[(cut + 1)..];
    }
}
