// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// The hand-rigged cape on a wearer (the Drifter's Poncho's leaf.json rig_mesh; user 2026-11-17: "Yes, port the hand rig"): one leafcore
// cape (leaf_cape_*, LEAF's CapeStep.h = the plugin's UpdateCape maths, bit for bit) per wearer and cape segment. Each frame, in the Repose
// postfix (RigPatches.CapeStep): the wearer's pose -> leaf_cape_in (the body bones posed now in the cape mesh's frame = the model frame, the
// shoulder line / pelvis / neck in scene space, the wind, the gear, the pack / weapon capsules) -> leaf_cape_step -> the cells' and links'
// mesh transforms -> skin matrices at the segment's handles (inverse bind of the extended rig x the posed transform).
// Scene space: the world, re-based near the wearer (as ClothChar) for float precision; wpm = the node's uniform scale.
// Not yet: the body capsules (leaf_body_caps, asked of WP-0: UseCaps 0 until then), the coat measure (Coat -1), the yoke inflate (Inflate is
// logged, not applied), the in-game world wind (WP-C; WorldWind hook). Every rule logs; a fault or non-finite output turns this wearer off.
using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Data.Characters;
using PZA.LEAF.Meitou.Native;

namespace PZA.LEAF.Meitou.Cloth;

public sealed unsafe class CapeChar
{
    public readonly object Lock = new();
    public readonly ExtRig Ext;
    public readonly BeadSegment Seg;
    public readonly object Asset;
    public readonly string Id;
    readonly CapeHandle _h;
    readonly int _n;                 // cape bones (the rig skeleton's)
    readonly int[] _ext;             // cape bone -> extended-rig handle (body by name, cells / links at Seg.Base + k), -1 = none
    readonly int[] _role;
    readonly float[] _bind8;         // leaf_cape_bind per cape bone (the "now" of the non-body bones)
    readonly Matrix4x4[] _invBind;   // per cape bone (cells / links): the extended rig's inverse bind model transform
    readonly float[] _now, _out;
    readonly int _hL, _hR, _hPelvis, _hNeck;   // extended-rig body handles (-1 = missing)
    double _tLast; bool _stepped;
    Vector3 _origin; bool _haveOrigin;
    public bool Off; public string OffWhy = "";
    public int Steps, Written, NonFinite, Refused;
    public LeafCapeOut LastOut;

    /// <summary>The in-game wind (WP-C): (world position, node scale) -> WORLD wind acceleration, scene units / s^2 (no body share); null = 0.</summary>
    public static Func<Vector3, float, Vector3>? WorldWind;
    /// <summary>The per-wearer form (WP-C: the plugin's indoor fade per wearer): (renderer CharState, world position, node scale) -> WORLD
    /// wind acceleration. Used instead of WorldWind when set.</summary>
    public static Func<object, Vector3, float, Vector3>? WorldWindFor;
    object? _state;
    public static int Live;

    CapeChar(ExtRig ext, BeadSegment seg, object asset, CapeHandle h, int n, int[] map, int[] role, float[] bind8, Matrix4x4[] invBind, string id)
    {
        Ext = ext; Seg = seg; Asset = asset; _h = h; _n = n; _ext = map; _role = role; _bind8 = bind8; _invBind = invBind; Id = id;
        _now = new float[n * 8]; _out = new float[n * 14]; _last = new Matrix4x4[n];
        int H(string name) => ext.Rig.Handle(name) ?? -1;
        _hL = H("Bip01 L UpperArm"); _hR = H("Bip01 R UpperArm"); _hPelvis = H("Bip01 Pelvis"); _hNeck = H("Bip01 Neck");
        Interlocked.Increment(ref Live);
        FindGrids();
    }

    /// <summary>A cape for one wearer and cape segment (its BeadSpec.Tag is the rig skeleton's path); null with the reason (logged).</summary>
    public static CapeChar? Create(ExtRig ext, BeadSegment seg, object asset, string id)
    {
        try
        {
            if (seg.Spec.Tag is not string skelPath || !File.Exists(skelPath)) { Leaf.LogRule("cape refused", Strings.Format("log.cape_refused", id, seg.Spec.WornName, "rig skeleton missing")); return null; }
            byte[] skel = File.ReadAllBytes(skelPath);
            nint c;
            fixed (byte* p = skel) c = LeafCore.leaf_cape_create(p, (nuint)skel.Length, null);
            if (c == 0) { Leaf.LogRule("cape refused", Strings.Format("log.cape_refused", id, seg.Spec.WornName, LeafCore.LastError())); return null; }
            var h = new CapeHandle(c);
            var info = new LeafCapeInfo { Size = (uint)sizeof(LeafCapeInfo) };
            LeafCore.leaf_cape_get_info(c, &info);
            int n = info.Bones;
            var clothK = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int k = 0; k < seg.Spec.Bones.Length; k++) clothK[seg.Spec.Bones[k].Name] = k;
            var map = new int[n]; var role = new int[n]; var bind8 = new float[n * 8]; var inv = new Matrix4x4[n];
            int cells = 0, unmapped = 0;
            for (int i = 0; i < n; i++)
            {
                string name = LeafCore.Str(LeafCore.leaf_cape_bone_name(c, i));
                role[i] = LeafCore.leaf_cape_bone_role(c, i);
                fixed (float* b = &bind8[i * 8]) LeafCore.leaf_cape_bind(c, i, b);
                map[i] = role[i] == LeafCore.CapeRoleBody ? ext.Rig.Handle(name) ?? -1
                       : clothK.TryGetValue(name, out int k) ? seg.Base + k : -1;
                if (role[i] is LeafCore.CapeRoleCell or LeafCore.CapeRoleLink)
                {
                    cells++;
                    if (map[i] < 0) { unmapped++; continue; }
                    int e = map[i];
                    var bindModel = Matrix4x4.CreateScale(ext.Rig.BindScale[e]) * Matrix4x4.CreateFromQuaternion(Quaternion.Inverse(ext.Rig.BindRotationInverse[e]))
                                    * Matrix4x4.CreateTranslation(ext.Rig.BindPosition[e]);
                    Matrix4x4.Invert(bindModel, out inv[i]);
                }
                else if (role[i] == LeafCore.CapeRoleBody && map[i] < 0) unmapped++;
            }
            if (unmapped > 0) { h.Dispose(); Leaf.LogRule("cape refused", Strings.Format("log.cape_refused", id, seg.Spec.WornName, $"{unmapped} cape bone(s) not in the extended rig")); return null; }
            var cc = new CapeChar(ext, seg, asset, h, n, map, role, bind8, inv, id);
            Leaf.LogRule("cape up", Strings.Format("log.cape_up", id, seg.Spec.WornName, n, info.Grids, info.Chains, cells, info.Body == 1 ? "BODY" : "LOCAL"));
            return cc;
        }
        catch (Exception e) { Leaf.Exception("cape create", e); return null; }
    }

    static LeafCapeParams s_params = LeafCore.DefaultCapeParams();
    /// <summary>The cape settings in force (LeafCore.DefaultCapeParams until leaf_cape_params_from_ini; Liveliness folded by the host).</summary>
    public static LeafCapeParams Params { get => s_params; set => s_params = value; }

    /// <summary>One frame. bones / previous: CharState.Bones / Previous (Meitou's skin matrices, model space); world: the character's world.</summary>
    public void Step(Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world, float dtScale, IReadOnlyList<LeafBoneCap>? extra)
    {
        if (Off) return;
        lock (Lock)
        {
            if (!Matrix4x4.Decompose(world, out var wsc, out var wrot, out var wtrans) || !float.IsFinite(wtrans.X + wtrans.Y + wtrans.Z + wsc.Y)) { Refused++; return; }
            float wpm = wsc.Y;
            double t = ClothClock.GameSeconds;
            float dt;
            if (!_stepped) { dt = 0; _tLast = t; }
            else
            {
                double d = t - _tLast; if (d > 0) _tLast = t; else d = 0;
                dt = MathF.Min((float)d * (dtScale > 0 && float.IsFinite(dtScale) ? dtScale : 1f), Leaf.MaxDt);
            }
            if (!_haveOrigin || Vector3.Distance(wtrans, _origin) > Leaf.RebaseDistance)
            { _origin = new Vector3(MathF.Round(wtrans.X), MathF.Round(wtrans.Y), MathF.Round(wtrans.Z)); _haveOrigin = true; }
            var mp = wtrans - _origin;
            Vector3 ToScene(Vector3 model) => mp + Vector3.Transform(model * wpm, wrot);

            // the body bones posed now, in the cape mesh's frame (= the model frame): bind model x skin
            Vector3 PosedPos(int h) => Vector3.Transform(Ext.Rig.BindPosition[h], bones[h]);
            for (int i = 0; i < _n; i++)
            {
                int o = i * 8;
                if (_role[i] == LeafCore.CapeRoleBody && _ext[i] is int h and >= 0 && h < bones.Length)
                {
                    var bindModel = Matrix4x4.CreateScale(Ext.Rig.BindScale[h]) * Matrix4x4.CreateFromQuaternion(Quaternion.Inverse(Ext.Rig.BindRotationInverse[h]))
                                    * Matrix4x4.CreateTranslation(Ext.Rig.BindPosition[h]);
                    var m = bindModel * bones[h];
                    if (!Matrix4x4.Decompose(m, out var s, out var q, out var p)) { s = Vector3.One; q = Quaternion.Identity; p = m.Translation; }
                    _now[o] = p.X; _now[o + 1] = p.Y; _now[o + 2] = p.Z; _now[o + 3] = q.W; _now[o + 4] = q.X; _now[o + 5] = q.Y; _now[o + 6] = q.Z; _now[o + 7] = s.Y;
                }
                else Array.Copy(_bind8, o, _now, o, 8);
            }
            var inp = new LeafCapeIn { Size = (uint)sizeof(LeafCapeIn), Dt = dt, Wpm = wpm, Coat = -1, CapeHold = -1, CapeWind = LeafLive.Current.CapeWind, Ground = 1, GroundY = mp.Y };
            inp.Mp[0] = mp.X; inp.Mp[1] = mp.Y; inp.Mp[2] = mp.Z; inp.Mq[0] = wrot.W; inp.Mq[1] = wrot.X; inp.Mq[2] = wrot.Y; inp.Mq[3] = wrot.Z;
            void Put(float* dst, Vector3 v) { dst[0] = v.X; dst[1] = v.Y; dst[2] = v.Z; }
            if (_hL >= 0) { inp.HaveL = 1; Put(inp.LUpper, ToScene(PosedPos(_hL))); }
            if (_hR >= 0) { inp.HaveR = 1; Put(inp.RUpper, ToScene(PosedPos(_hR))); }
            if (_hPelvis >= 0 && _hNeck >= 0) { inp.HaveTorso = 1; Put(inp.Pelvis, ToScene(PosedPos(_hPelvis))); Put(inp.Neck, ToScene(PosedPos(_hNeck))); }
            inp.PackWorn = extra?.Any(c => c.Kind == LeafCore.BoneCapPack) == true ? 1 : 0;
            // wind: the title's own (TitleWind), else the world's (WP-C), else none
            Vector3 wind = ClothClock.OnTitle ? TitleWind.Push(t, wpm)
                         : WorldWindFor is { } wf && _state is not null ? wf(_state, wtrans, wpm)
                         : WorldWind is { } ww ? ww(wtrans, wpm) : Vector3.Zero;
            if (!float.IsFinite(wind.X + wind.Y + wind.Z)) wind = Vector3.Zero;
            Put(inp.Wind, wind);
            // pack / weapon capsules: bone-anchored (model bind) -> posed by their bone -> scene
            var ex = stackalloc LeafCapeCap[LeafCore.MaxExtraCaps];
            int nEx = 0;
            if (extra is not null)
                foreach (var c in extra)
                {
                    if (nEx >= LeafCore.MaxExtraCaps || c.Bone < 0 || c.Bone >= bones.Length) continue;
                    var cc = c;
                    var a = ToScene(Vector3.Transform(new Vector3(cc.A[0], cc.A[1], cc.A[2]), bones[c.Bone]));
                    var b = ToScene(Vector3.Transform(new Vector3(cc.B[0], cc.B[1], cc.B[2]), bones[c.Bone]));
                    Put(ex[nEx].A, a); Put(ex[nEx].B, b); ex[nEx].R = c.R * wpm; ex[nEx].Kind = c.Kind; ex[nEx].Base = c.R * wpm; nEx++;
                }
            inp.Extra = ex; inp.NExtra = nEx;
            var outp = new LeafCapeOut { Size = (uint)sizeof(LeafCapeOut) };
            var prm = s_params;
            int rc;
            fixed (float* now = _now, ob = _out)
            {
                inp.Now = now; inp.NNow = _n;
                rc = LeafCore.leaf_cape_step(_h.DangerousGetHandle(), &prm, &inp, &outp, ob, _n);
            }
            if (rc != LeafCore.Ok)
            {
                Refused++;
                Leaf.LogRule("cape step refused", Strings.Format("log.cape_refused", Id, Seg.Spec.WornName, $"step {rc}: {LeafCore.LastError()}"));
                if (rc == LeafCore.EFaulted) { Off = true; OffWhy = "fault"; Leaf.Fault(Id, "cape: " + LeafCore.LastError()); }
                return;
            }
            LastOut = outp;
            _stepped = true; Steps++;
            // cells and links: mesh p3 + q4 -> skin = inverse bind model x posed
            for (int i = 0; i < _n; i++)
            {
                if (_role[i] is not (LeafCore.CapeRoleCell or LeafCore.CapeRoleLink) || _ext[i] < 0 || _ext[i] >= bones.Length) continue;
                int e = _ext[i];
                int o = i * 14;
                var p = new Vector3(_out[o], _out[o + 1], _out[o + 2]);
                var q = new Quaternion(_out[o + 4], _out[o + 5], _out[o + 6], _out[o + 3]);
                if (!float.IsFinite(p.X + p.Y + p.Z + q.X + q.Y + q.Z + q.W)) { NonFinite++; Off = true; OffWhy = "non-finite cape output"; Leaf.Fault(Id, OffWhy); return; }
                var skin = _invBind[i] * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(q)) * Matrix4x4.CreateTranslation(p);
                bones[e] = skin; _last[i] = skin;
                if (!_wroteOnce && previous is not null && e < previous.Length) previous[e] = skin;   // first write: no one-frame smear
            }
            _wroteOnce = true; Written++;
        }
    }
    bool _wroteOnce;
    Matrix4x4[] _last = [];

    /// <summary>WP-B's Freeze: the last cape output written again (else Meitou's parent-follow pose would show for that frame).</summary>
    public void Hold(Matrix4x4[] bones)
    {
        if (Off || !_wroteOnce) return;
        lock (Lock)
            for (int i = 0; i < _n; i++)
                if (_role[i] is LeafCore.CapeRoleCell or LeafCore.CapeRoleLink && _ext[i] is int e && e >= 0 && e < bones.Length) bones[e] = _last[i];
        if (_stepped) _tLast = ClothClock.GameSeconds;
    }

    public LeafCapeCounters Counters()
    {
        var c = new LeafCapeCounters { Size = (uint)sizeof(LeafCapeCounters) };
        LeafCore.leaf_cape_get_counters(_h.DangerousGetHandle(), &c);
        return c;
    }

    /// <summary>Grid g's rows x cols (from the Rig Convention cell names "..._r<row>_c<col>", grids in the order their cells first appear).</summary>
    public (int Rows, int Cols) GridShape(int g) => g >= 0 && g < _grids.Count ? _grids[g] : (0, 0);
    public int Grids => _grids.Count;
    readonly List<(int Rows, int Cols)> _grids = [];

    void FindGrids()
    {
        var order = new List<string>(); var rows = new Dictionary<string, int>(); var cols = new Dictionary<string, int>();
        for (int i = 0; i < _n; i++)
        {
            if (_role[i] != LeafCore.CapeRoleCell) continue;
            var m = System.Text.RegularExpressions.Regex.Match(LeafCore.Str(LeafCore.leaf_cape_bone_name(_h.DangerousGetHandle(), i)), @"^(.*)_r(\d+)_c(\d+)$");
            if (!m.Success) continue;
            string gname = m.Groups[1].Value; int r = int.Parse(m.Groups[2].Value), c = int.Parse(m.Groups[3].Value);
            if (!rows.ContainsKey(gname)) { order.Add(gname); rows[gname] = 0; cols[gname] = 0; }
            rows[gname] = Math.Max(rows[gname], r + 1); cols[gname] = Math.Max(cols[gname], c + 1);
        }
        foreach (var gname in order) _grids.Add((rows[gname], cols[gname]));
    }

    /// <summary>Grid g's particles in world space (leaf-dump / checks), row-major (row 0 = the pins); empty when refused.</summary>
    public List<Vector3> GridPoints(int grid)
    {
        var (r, c) = GridShape(grid);
        var l = new List<Vector3>();
        if (r * c == 0) return l;
        var buf = new float[r * c * 3];
        int rc;
        fixed (float* b = buf) rc = LeafCore.leaf_cape_grid_points(_h.DangerousGetHandle(), grid, b, buf.Length);
        if (rc != LeafCore.Ok) return l;
        for (int i = 0; i < r * c; i++) l.Add(new Vector3(buf[i * 3], buf[i * 3 + 1], buf[i * 3 + 2]) + _origin);
        return l;
    }

    // ---- per wearer: one CapeChar per cape segment, keyed by the renderer state (dropped with a new look, as ClothTable)
    static readonly ConditionalWeakTable<object, Dictionary<BeadSegment, CapeChar?>> s_byState = new();

    /// <summary>RigPatches.CapeStep: the gate (States.Gate), then the cape's frame.</summary>
    public static void StepFn(object state, object asset, ExtRig ext, BeadSegment seg, Matrix4x4[] bones, Matrix4x4[] previous, in Matrix4x4 world)
    {
        var gate = States.Gate(state);
        var table = s_byState.GetValue(state, _ => new Dictionary<BeadSegment, CapeChar?>());
        CapeChar? cc;
        lock (table)
        {
            if (gate.Action == ClothAction.Reset) table.Remove(seg);
            if (!table.TryGetValue(seg, out cc) || (cc is not null && !ReferenceEquals(cc.Asset, asset)))
                table[seg] = cc = Create(ext, seg, asset, "cape:" + RuntimeHelpers.GetHashCode(state).ToString("x", CultureInfo.InvariantCulture));
        }
        if (cc is null || gate.Action == ClothAction.Hide) return;
        cc._state = state;
        if (gate.Action == ClothAction.Freeze) { cc.Hold(bones); return; }
        cc.Step(bones, previous, world, gate.DtScale, LookColliders.Of(asset)?.Caps.Where(c => c.Kind == LeafCore.BoneCapPack ? LeafLive.Current.Backpack : LeafLive.Current.Weapons).ToList());
    }
}
