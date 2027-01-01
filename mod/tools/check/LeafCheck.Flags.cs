// LEAF for Meitou: offline check of the flags (author PZA, GPLv3 or later). Never shipped. Doc: docs/flags.md.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Meitou.Data.Ogre;
using PZA.LEAF.Meitou.Flags;

static partial class LeafCheck
{
    static void FlagsCheck(string outDir)
    {
        Console.WriteLine("== flags (2026-12-23): definitions, triangle meshes through Meitou's reader, cloth in wind and calm");
        var bad = new List<string>();
        var defs = FlagDefs.Parse("""{ "flags": [ { "building": "1-X.mod", "material": "PZA_Flag", "width": 24, "height": 14, "foot": [0, 26, 0], "uv": [0, 0, 0.5, 1], "mirror": true }, { "material": "x" }, 7 ] }""", bad);
        Check(defs.Count == 1 && bad.Count == 2, $"definitions: 1 good, 2 left out ({string.Join("; ", bad)})");
        var d = defs[0]; var s = d.Shape;
        var files = FlagMesh.Ensure(Path.Combine(outDir, "flags"), d, s);
        int ok = 0;
        foreach (var f in files)
        {
            var m = OgreMeshReader.ReadFile(f); var sub = m.SubMeshes.Single();
            if (sub.MaterialName == "PZA_Flag" && sub.VertexData!.ReadPositions().Length == 6 && sub.Indices!.Indices.Length == 6) ok++;
        }
        Check(files.Length == s.Cols * s.Rows * 2 && files.Distinct().Count() == files.Length && ok == files.Length, $"meshes: {ok} of {files.Length} triangles read back with their material");

        var rot = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 4);   // the Watchtower's 45 degree lean
        foreach (var (name, q) in new[] { ("upright", Quaternion.Identity), ("leaning", rot) })
        {
            float Fly(float ms, out float side)
            {
                var c = new FlagCloth(s, 1f);
                float down = 0; side = 0; int n = 0; float lo = 1e9f, hi = -1e9f;
                for (int i = 0; i < 600; i++)
                {
                    if (!c.Step(q, d.Foot, new Vector3(0, 0, ms * 10), 1f / 60)) return float.NaN;
                    if (i < 180) continue;
                    var tip = c.Points[c.Index(s.Rows / 2, s.Cols)] - c.Points[c.Index(s.Rows / 2, 0)];
                    down += tip.Z / s.Width; n++; lo = MathF.Min(lo, tip.X); hi = MathF.Max(hi, tip.X);
                }
                side = hi - lo;
                return down / n;
            }
            float calm = Fly(0.8f, out _), mid = Fly(4, out _), storm = Fly(15, out float flap);
            Check(storm > 0.75f && storm > mid && mid > calm && calm < 0.6f, $"{name}: reach down the wind, of its width: {calm:F2} at 0.8 m/s, {mid:F2} at 4, {storm:F2} at 15");
            Check(flap > 0.5f, $"{name}: at 15 m/s the free edge swings {flap:F1} units side to side (it flutters, it is no board)");
        }
        // the drawn pieces meet: every triangle's matrix lays the unit corners on the cloth's own points
        {
            var c = new FlagCloth(s, 2f); for (int i = 0; i < 200; i++) c.Step(rot, d.Foot, new Vector3(60, 0, 30), 1f / 60);
            var o = new Vector3(-61234.5f, 812.25f, 40321.75f); var mats = new Matrix4x4[FlagMesh.Count(s)];
            FlagMesh.Matrices(c.Points, s, o, mats);
            float worst = 0, stretch = 0; bool right = true;
            for (int t = 0; t < mats.Length; t++)
            {
                var (a, b, e) = FlagMesh.Corners(s, t);
                foreach (var (g, u) in new[] { (a, new Vector3(0, 0, 0)), (b, new Vector3(1, 0, 0)), (e, new Vector3(0, 1, 0)) })
                    worst = MathF.Max(worst, Vector3.Distance(Vector3.Transform(u, mats[t]), o + c.Points[c.Index(g.R, g.C)]));
                right &= mats[t].GetDeterminant() > 0;
                stretch = MathF.Max(stretch, MathF.Abs(Vector3.Distance(c.Points[c.Index(a.R, a.C)], c.Points[c.Index(b.R, b.C)]) / (s.Width / s.Cols) - 1));
            }
            Check(worst < 0.02f && right, $"drawing: every corner within {worst:F4} units of the cloth, no piece inside out");
            float jump = 0, flat = 0;   // the turn between the two halves of a cell: as lit, and as the faces lie
            for (int t = 0; t + 1 < mats.Length; t += 2)
            {
                static Vector3 Row(Matrix4x4 m, int r) => r == 0 ? new(m.M11, m.M12, m.M13) : r == 1 ? new(m.M21, m.M22, m.M23) : new(m.M31, m.M32, m.M33);
                static float Turn(Vector3 p, Vector3 q) => MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(p), Vector3.Normalize(q)), -1, 1)) * 180 / MathF.PI;
                jump += Turn(Row(mats[t], 2), Row(mats[t + 1], 2)) / (mats.Length / 2);
                flat += Turn(Vector3.Cross(Row(mats[t], 0), Row(mats[t], 1)), Vector3.Cross(Row(mats[t + 1], 0), Row(mats[t + 1], 1))) / (mats.Length / 2);
            }
            Check(jump < flat * 0.7f, $"light: a cell's halves differ by {jump:F1} degrees as lit, {flat:F1} as they lie");
            Check(stretch < 0.12f, $"cloth: a cell's width off by at most {100 * stretch:F1}% in a 6.7 m/s wind");
        }
        var seen = Enumerable.Range(0, 40).Select(i => new FlagSeen("b" + i, "1-X.mod", new Vector3(i * 60, 0, 0), Quaternion.Identity)).ToList();
        var pick = FlagRules.Pick(seen, Vector3.Zero, 16);
        Check(pick.Count == 16 && pick[0].Id == "b0" && pick[^1].Id == "b15" && FlagRules.Pick(seen, Vector3.Zero, 48).Count == 26, "rules: the nearest 16 of 40, none past 150 m");

        // Moving 2D cloth pennant (LeafApi v5: FlagCloth.StepMoving + LeafApi.FlagMeshes / FlagStep)
        Check(PZA.LEAF.Meitou.Cloth.LeafApi.Version >= 5, $"LeafApi.Version >= 5 (got {PZA.LEAF.Meitou.Cloth.LeafApi.Version})");
        {
            var ps = new FlagShape(3.8f, 2.4f, 6, 3, 0.8f);
            var mc = new FlagCloth(ps, 1.2f);
            var vel = new Vector3(0, 0, 100f);   // 10 m/s forward (+Z)
            var pos = new Vector3(1000f, 50f, 2000f);
            float minX = float.MaxValue, maxX = float.MinValue;
            bool movedOk = true;
            for (int i = 0; i < 120; i++)
            {
                pos += vel * (1f / 60f);
                movedOk &= mc.StepMoving(pos, Vector3.UnitY, vel, Vector3.Zero, 1f / 60f);
                if (i >= 40)
                {
                    var tip = mc.Origin + mc.Points[mc.Index(0, ps.Cols)];
                    minX = MathF.Min(minX, tip.X - pos.X);
                    maxX = MathF.Max(maxX, tip.X - pos.X);
                }
            }
            var tipEnd = mc.Origin + mc.Points[mc.Index(0, ps.Cols)];
            var mats = new Matrix4x4[FlagMesh.Count(ps)];
            FlagMesh.Matrices(mc.Points, ps, mc.Origin, mats);
            bool allPosDet = mats.All(m => m.GetDeterminant() > 0 && float.IsFinite(m.M41 + m.M42 + m.M43));
            Check(movedOk && allPosDet && (tipEnd.Z - pos.Z) < -2.5f && (maxX - minX) is > 0.03f and < 1.5f,
                $"moving pennant (10 m/s +Z): trails {(tipEnd.Z - pos.Z):F2} u behind mast, lateral wave {(maxX - minX):F2} u, all {mats.Length} matrices finite");
        }
    }
}
