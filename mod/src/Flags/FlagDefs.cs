// LEAF for Meitou: which buildings carry a flag (2026-12-23). Author: PZA. GPLv3 or later.
// Any mod can add one: a leaf-flags.json beside its .mod (docs/flags.md):
//   { "flags": [ { "building": "3-MyMod.mod", "material": "My_Flag", "width": 24, "height": 14, "foot": [0, 26, 0],
//                  "uv": [0, 0, 1, 1], "mirror": false, "weight": 1, "cols": 8, "rows": 4 } ] }
//   building = the BUILDING record's string id (the pole); material = a script material from the mod's own .material file;
//   foot = where the cloth's lower corner meets the pole, in the building's space (the pole runs along +Y).
using System.Numerics;
using System.Text.Json;

namespace PZA.LEAF.Meitou.Flags;

public sealed record FlagDef(string Building, string Material, FlagShape Shape, Vector3 Foot, float U0, float V0, float U1, float V1, bool Mirror);

public static class FlagDefs
{
    public const int MaxDefs = 64;

    /// <summary>Reads one file's text. A bad entry is left out and named in <paramref name="bad"/>; never throws on junk.</summary>
    public static List<FlagDef> Parse(string json, List<string> bad)
    {
        var list = new List<FlagDef>();
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("flags", out var arr) || arr.ValueKind != JsonValueKind.Array)
            { bad.Add("no \"flags\" list"); return list; }
            int i = -1;
            foreach (var e in arr.EnumerateArray())
            {
                i++;
                if (list.Count >= MaxDefs) { bad.Add($"more than {MaxDefs} flags"); break; }
                if (e.ValueKind != JsonValueKind.Object) { bad.Add($"flag {i}: not an object"); continue; }
                string? S(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                float N(string k, float def) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out float f) && float.IsFinite(f) ? f : def;
                float[]? A(string k, int n)
                {
                    if (!e.TryGetProperty(k, out var v) || v.ValueKind != JsonValueKind.Array || v.GetArrayLength() != n) return null;
                    var r = new float[n]; int j = 0;
                    foreach (var q in v.EnumerateArray()) { if (q.ValueKind != JsonValueKind.Number || !q.TryGetSingle(out r[j]) || !float.IsFinite(r[j])) return null; j++; }
                    return r;
                }
                string? b = S("building"), m = S("material");
                if (string.IsNullOrWhiteSpace(b)) { bad.Add($"flag {i}: no \"building\""); continue; }
                if (string.IsNullOrWhiteSpace(m) || m.Any(ch => ch < 32 || ch > 126)) { bad.Add($"flag {i} ({b}): no usable \"material\""); continue; }
                var foot = A("foot", 3) ?? [0f, 26f, 0f]; var uv = A("uv", 4) ?? [0f, 0f, 1f, 1f];
                if (foot.Any(f => MathF.Abs(f) > 500f) || uv.Any(f => MathF.Abs(f) > 64f)) { bad.Add($"flag {i} ({b}): \"foot\" or \"uv\" out of range"); continue; }
                var shape = new FlagShape(N("width", 24), N("height", 14), (int)Math.Clamp(N("cols", 8), 1, 99), (int)Math.Clamp(N("rows", 4), 1, 99), N("weight", 1)).Sane();
                list.Add(new(b, m, shape, new(foot[0], foot[1], foot[2]), uv[0], uv[1], uv[2], uv[3], e.TryGetProperty("mirror", out var mi) && mi.ValueKind == JsonValueKind.True));
            }
        }
        catch (JsonException ex) { bad.Add("not valid JSON: " + ex.Message); }
        return list;
    }
}
