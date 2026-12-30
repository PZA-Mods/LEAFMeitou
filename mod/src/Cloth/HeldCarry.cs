// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Held cloth goes along with the body. A wearer LEAF draws but does not simulate (over the simulated-wearers limit, far away, a skipped frame) used to
// get its last cloth again exactly where it was in the character's own frame, while the body moved on: the cape stood beside the shoulders.
// Now each column (and each strip) moves with the body bone its top hangs from; a sheet that hangs from several (a coat's tails: both thighs) moves
// with the bone they share (the pelvis), or it would tear between the legs. It turns with the wearer but keeps hanging down when they lean;
// from a big change of posture (standing -> crawling, falling) it goes with the body as one piece.
// Always worked out from the last simulated pose, never from the frame before, so nothing drifts; with the body unmoved the output is the same bits.
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Meitou.Data.Characters;

namespace PZA.LEAF.Meitou.Cloth;

public sealed class HeldCarry
{
    /// <summary>The offline check's "before" (false = as LEAF was up to 0.6.28).</summary>
    public static bool On = true;
    /// <summary>How far (degrees) the body may tip before the cloth starts to go with it as one piece, and from where it does fully.</summary>
    const float HangsTo = 30f, RigidFrom = 65f;
    /// <summary>Sheets nearer than this (model units, as modelled) are one piece of cloth.</summary>
    const float Beside = 3f;

    static long s_frames;
    /// <summary>Wearer-frames in which held cloth was moved with the body (the 5 s line's counter).</summary>
    public static long Frames => Interlocked.Read(ref s_frames);

    readonly record struct Column(int Body, int Top, Vector3 Pin);
    readonly Column[] _columns;
    readonly int[] _of;                // cloth row -> column (-1: left where it was)
    readonly int _base;
    public int Columns => _columns.Length;
    public int Loose { get; }          // rows with no body bone above them
    public (int Body, int Top) At(int row) => _of[row] < 0 ? (-1, -1) : (_columns[_of[row]].Body, _columns[_of[row]].Top);

    static readonly ConditionalWeakTable<ExtRig, Dictionary<int, HeldCarry>> s_byRig = new();
    /// <summary>The plan of the cloth bones first .. first + count - 1 (one per garment of an extended rig, shared by its wearers).</summary>
    public static HeldCarry Of(ExtRig ext, int first, int count)
    {
        var plans = s_byRig.GetValue(ext, _ => []);
        lock (plans) return plans.TryGetValue(first, out var p) ? p : plans[first] = new HeldCarry(ext, first, count);
    }

    // Rig Convention names: LEAF_cloth_<sheet>_r<row>_c<column>, LEAF_chain_<strip>_<link>
    static readonly Regex Cell = new(@"^(.*)_r\d+(_c\d+)$", RegexOptions.CultureInvariant), Link = new(@"^(LEAF_chain_.*)_\d+$", RegexOptions.CultureInvariant);

    HeldCarry(ExtRig ext, int first, int count)
    {
        _base = first; _of = new int[count];
        var rig = ext.Rig;
        int Parent(int h) => rig.Parent[h];
        var columns = new List<Column>(); var sheets = new List<string>(); var seen = new Dictionary<int, int>(); var names = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int k = 0; k < count; k++)
        {
            int top = first + k, body = Parent(top);
            for (int guard = 0; body >= ext.Nb && guard < 256; guard++) (top, body) = (body, Parent(body));
            if (body < 0 || body >= ext.Nb) { _of[k] = -1; Loose++; continue; }
            // a sheet whose cells all hang from the body directly: the column is in the name (..._r<row>_c<column>), its top the first of them
            string name = rig.ByHandle[top]?.Name ?? "";
            var cell = Cell.Match(name); var link = Link.Match(name);
            string? column = cell.Success ? cell.Groups[1].Value + cell.Groups[2].Value : link.Success ? link.Groups[1].Value : null;
            if (column is not null && names.TryGetValue(column, out int same)) { _of[k] = same; continue; }
            if (!seen.TryGetValue(top, out int c)) { seen[top] = c = columns.Count; columns.Add(new(body, top, rig.BindPosition[top])); sheets.Add(cell.Success ? cell.Groups[1].Value : ""); }
            if (column is not null) names[column] = c;
            _of[k] = c;
        }
        // sheets that lie side by side (a coat's left and right tail are two) count as one
        var part = Enumerable.Range(0, columns.Count).ToArray();
        int Root(int c) { while (part[c] != c) c = part[c]; return c; }
        for (int i = 0; i < count; i++)
            for (int j = i + 1; j < count; j++)
            {
                if (_of[i] is not (>= 0 and var a) || _of[j] is not (>= 0 and var b) || sheets[a].Length == 0 || sheets[b].Length == 0 || Root(a) == Root(b)) continue;
                if (sheets[a] == sheets[b] || Vector3.Distance(rig.BindPosition[first + i], rig.BindPosition[first + j]) < Beside) part[Root(a)] = Root(b);
            }
        foreach (var sheet in Enumerable.Range(0, columns.Count).Where(c => sheets[c].Length > 0).GroupBy(Root))
        {
            int shared = sheet.Select(c => columns[c].Body).Aggregate(Shared);
            if (shared >= 0) foreach (int c in sheet) columns[c] = columns[c] with { Body = shared };
        }
        _columns = [.. columns];

        int Shared(int a, int b)
        {
            if (a == b || a < 0 || b < 0) return a == b ? a : -1;
            var above = new HashSet<int>();
            for (int h = a; h >= 0 && above.Add(h);) h = Parent(h);
            for (int h = b, guard = 0; h >= 0 && guard < 256; h = Parent(h), guard++) if (above.Contains(h)) return h;
            return -1;
        }
    }

    /// <summary>Moves the held cloth in <paramref name="bones"/>. body: the body palette of the last step (12 floats a bone, Ogre rows).
    /// written: the cloth matrix a hold wrote for a handle. If any is no longer that, another mod has moved this cloth itself: left alone.</summary>
    public bool Apply(Matrix4x4[] bones, float[] body, Func<int, Matrix4x4> written)
    {
        if (!On || _columns.Length == 0 || bones.Length < _base + _of.Length) return false;
        bool moved = false;
        foreach (var c in _columns) if (!Same(bones[c.Body], body, c.Body)) { moved = true; break; }
        if (!moved) return false;
        for (int k = 0; k < _of.Length; k++) if (bones[_base + k] != written(_base + k)) return false;

        Span<Matrix4x4> pinned = _columns.Length <= 96 ? stackalloc Matrix4x4[_columns.Length] : new Matrix4x4[_columns.Length];
        Span<Matrix4x4> hung = _columns.Length <= 96 ? stackalloc Matrix4x4[_columns.Length] : new Matrix4x4[_columns.Length];
        for (int c = 0; c < _columns.Length; c++)
        {
            var (b, top, pin) = _columns[c];
            if (!Matrix4x4.Invert(Then(body, b), out var back)) return false;
            var with = back * bones[b];                        // the body bone's own move since the last step
            var from = Vector3.Transform(pin, bones[top]); var to = Vector3.Transform(from, with);
            if (!float.IsFinite(to.X + to.Y + to.Z) || !Matrix4x4.Decompose(with, out _, out var turn, out _)) return false;
            var heading = new Quaternion(0, turn.Y, 0, turn.W); // the part of the turn round the vertical
            heading = heading.LengthSquared() > 1e-6f ? Quaternion.Normalize(heading) : Quaternion.Identity;
            float upright = Vector3.Transform(Vector3.UnitY, turn).Y;
            float tipped = MathF.Acos(Math.Clamp(upright, -1f, 1f)) * (180f / MathF.PI);
            float w = Math.Clamp((tipped - HangsTo) / (RigidFrom - HangsTo), 0f, 1f); w = w * w * (3 - 2 * w);
            pinned[c] = with;
            hung[c] = Matrix4x4.CreateTranslation(-from) * Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(heading, turn, w)) * Matrix4x4.CreateTranslation(to);
        }
        for (int k = 0; k < _of.Length; k++)
        {
            if (_of[k] is var c && c < 0) continue;
            bones[_base + k] *= _columns[c].Top == _base + k ? pinned[c] : hung[c];
        }
        if (Interlocked.Increment(ref s_frames) == 1) Leaf.Log("LEAF held cloth goes along with the body (first time this session)");
        return true;
    }

    static Matrix4x4 Then(float[] p, int b)
    {
        int o = b * 12;
        return new(p[o], p[o + 4], p[o + 8], 0, p[o + 1], p[o + 5], p[o + 9], 0, p[o + 2], p[o + 6], p[o + 10], 0, p[o + 3], p[o + 7], p[o + 11], 1);
    }

    static bool Same(in Matrix4x4 m, float[] p, int b) => Then(p, b) == m;
}
