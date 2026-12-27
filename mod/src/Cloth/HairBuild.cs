// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// LEAF Hair, the strand builder (2026-12-04). Pure: System.Numerics only, no game types, so the fuzz harness and the offline survey drive it.
//
// Vanilla hair and beards have no bones of their own: they are skinned to the body's Head (+ Neck / Spine2 for long styles, Jaw for beards;
// F153). LEAF Hair gives a hair mesh strand bones of its own, from the mesh alone:
//   1. weld the mesh (UV seams split its vertices) and find the ROOTS: welded points within RootBand of the body's head / neck skin;
//   2. walk the mesh from the roots (Dijkstra over its edges): s = how far along the hair a point is, and which root it grew from;
//      a separate piece that touches no skin (an _attachment pony tail, a braid) is walked from its point nearest the skin;
//   3. strands: the main piece is cut into Sectors by the azimuth of each point's root around the head (the strands of a long cut), every
//      other piece is ONE strand (pony tails and braids swing as one); a strand needs MinStrand of free length;
//   4. bones: per strand, a chain at even steps of s (the centroid of the strand's points at that s); bone 0 sits at the root and is pinned;
//   5. weights: a point past the root band takes its two nearest strands (by azimuth) and the two bones around its s, blended in from the
//      original weights over RootBlend, so the scalp stays exactly Kenshi's;
//   6. anchors: each bone remembers the ORIGINAL weights of the points around it; at run time its rest target is where the original skin
//      would put it, so at rest the style is exactly as authored and LEAF only adds the motion (HairSolver);
//   7. class: short (nothing free enough: stays Kenshi's), medium, long, ponytail / braid (only separate pieces swing), beard; a strand whose
//      rest shape points up (spikes, buns) is held hard.
// Every refusal names its reason; every cap is counted in the plan's notes.
using System.Numerics;

namespace PZA.LEAF.Meitou.Cloth;

public enum HairClass { Short, Medium, Long, Ponytail, Braid, Beard }

/// <summary>One collider of the hair: a capsule from A to B (a sphere when A == B), each end carried by a body bone (its skin matrix moves
/// the bind-pose point), radius R. Kind: 0 skull, 1 face / jaw, 2 neck, 3 shoulders, 4 upper back / chest.</summary>
public readonly record struct HairCollider(Vector3 A, int BoneA, Vector3 B, int BoneB, float R, int Kind);

/// <summary>One strand: its bones (indices into the plan's bone list, root first) and its class tuning.</summary>
public sealed class HairStrand
{
    public required int First, Count;          // plan bone index of the root; bone count (>= 2)
    public required float Length;              // free length along the hair (model units)
    public required bool Detached;             // a separate piece (pony tail / braid)
    public required bool StyledUp;             // its rest shape points up: held hard
    public required int Sector;                // -1 for a separate piece
}

/// <summary>One strand bone: bind position (model space), its strand, s along the strand, its anchor weights (original skin, up to 4).</summary>
public sealed class HairBone
{
    public required Vector3 Bind;
    public required int Strand, Index;         // Index: 0 = root
    public required float S;
    public required int[] AnchorBone;
    public required float[] AnchorW;
}

/// <summary>A vertex's new weights (up to 4; bone &gt;= FirstHair are strand bones: FirstHair + plan bone index).</summary>
public struct HairVw
{
    public int N;
    public int B0, B1, B2, B3;
    public float W0, W1, W2, W3;
    public void Add(int b, float w)
    {
        switch (N) { case 0: B0 = b; W0 = w; break; case 1: B1 = b; W1 = w; break; case 2: B2 = b; W2 = w; break; case 3: B3 = b; W3 = w; break; default: return; }
        N++;
    }
    public readonly (int B, float W) Get(int k) => k switch { 0 => (B0, W0), 1 => (B1, W1), 2 => (B2, W2), _ => (B3, W3) };
}

public sealed class HairMeshIn
{
    public required Vector3[] Pos;             // every vertex (all submeshes, in order), bind = model space
    public required HairVw[] Weights;          // original weights (body handles)
    public required int[] Tris;                // triangle corners into Pos
    public bool Beard;                         // the beard slot / a beard name
    public string Name = "";
}

public sealed class HairBodyIn
{
    public required Vector3[] Skin;            // the body's head / neck / face skin points (bind), for the roots
    public required HairCollider[] Colliders;  // bind pose
    public int FirstHair;                      // handle of the first strand bone in the extended rig (nb at build; shifted later)
}

public sealed class HairPlan
{
    public HairClass Class;
    public HairStrand[] Strands = [];
    public HairBone[] Bones = [];
    public HairVw[] Weights = [];               // per input vertex
    public int Changed;                         // vertices whose weights changed
    public float MaxFree;                       // longest free length
    public int RootPoints, Points, Pieces;
    public float[][] RestClear = [];            // [bone][collider]: signed distance at bind (the floor the solver keeps)
    public string Why = "";                     // why no strands (Short / refused); "" when it has strands
    public List<string> Notes = [];
    public bool Any => Strands.Length > 0;
}

public static class HairBuild
{
    public const int Version = 3;               // 3: ears stay still
    public const float RootBand = 0.30f;        // 3 cm: a point this near the head skin grows from it
    public const float MinStrand = 0.60f;       // 6 cm of free hair makes a strand
    public const float ShortCut = 0.80f;        // under 8 cm free everywhere: a short cut, Kenshi's own mesh
    public const float LongCut = 2.0f;          // 20 cm: long
    public const float Segment = 0.55f;         // bone spacing along a strand
    public const float RootBlend = 0.45f;
    public const float BeardRootBand = 0.10f, BeardMinStrand = 0.30f;   // a beard lies on the face: only its last bit hangs
    public const float OwnPiece = 1.0f;         // a separate piece this long (pony tail, braid) is a strand of its own       // the weights blend from the original over this much s
    public const float EarRise = 1.0f;          // ears (Viera, 2026-12-24): a piece that stands this far (10 cm) over the skull and starts within this of its top
    public const float EarTrim = 0.2f;          // on a hair with ears: rings and fur tufts wholly this far over the skull go with them
    public const int Sectors = 12;
    public const int MaxBonesPerStrand = 8, MaxBones = 56, MaxStrands = 14, MinPiece = 12, MaxOwnPieces = 2;
    public const int MaxPoints = 200_000, MaxTris = 400_000;

    /// <summary>The plan for one hair mesh (never throws on bad input: a refusal sets Why).</summary>
    public static HairPlan Build(HairMeshIn m, HairBodyIn body)
    {
        var plan = new HairPlan();
        try { BuildCore(m, body, plan); }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or InvalidOperationException or OverflowException)
        {
            plan.Strands = []; plan.Bones = []; plan.Weights = Copy(m.Weights, m.Pos.Length); plan.Changed = 0;
            plan.Why = "refused: " + e.GetType().Name;
        }
        return plan;
    }

    static HairVw[] Copy(HairVw[] w, int n)
    {
        var o = new HairVw[Math.Max(n, 0)];
        for (int i = 0; i < o.Length && i < w.Length; i++) o[i] = w[i];
        return o;
    }

    static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    static void BuildCore(HairMeshIn m, HairBodyIn body, HairPlan plan)
    {
        int nv = m.Pos.Length;
        plan.Weights = Copy(m.Weights, nv);
        plan.Class = m.Beard ? HairClass.Beard : HairClass.Short;
        if (nv == 0) { plan.Why = "no vertices"; return; }
        if (nv > MaxPoints || m.Tris.Length > 3 * MaxTris) { plan.Why = "too big"; return; }
        if (m.Weights.Length < nv) { plan.Why = "weights shorter than the vertices"; return; }
        if (body.Skin.Length == 0) { plan.Why = "no head skin"; return; }
        int weighted = 0;
        for (int v = 0; v < nv; v++)
        {
            var w = m.Weights[v];
            if (w.N > 0) weighted++;
            for (int k = 0; k < w.N && k < 4; k++)
                if (w.Get(k).B < 0 || w.Get(k).B >= body.FirstHair) { plan.Why = "weights past the body's bones (made for another skeleton)"; return; }
        }
        if (weighted < nv / 2) { plan.Why = "under half the vertices have skin weights"; return; }

        // 1. weld (1e-4 grid) -> points
        var map = new int[nv];
        var pts = new List<Vector3>(nv);
        var weld = new Dictionary<(long, long, long), int>(nv);
        for (int v = 0; v < nv; v++)
        {
            var p = m.Pos[v];
            if (!Finite(p) || p.LengthSquared() > 1e8f) { map[v] = -1; continue; }
            var key = ((long)MathF.Round(p.X * 1e4f), (long)MathF.Round(p.Y * 1e4f), (long)MathF.Round(p.Z * 1e4f));
            if (!weld.TryGetValue(key, out int u)) { u = pts.Count; weld[key] = u; pts.Add(p); }
            map[v] = u;
        }
        int np = pts.Count;
        var vertsOf = new List<int>[np];
        for (int i = 0; i < np; i++) vertsOf[i] = [];
        for (int v = 0; v < nv; v++) if (map[v] >= 0) vertsOf[map[v]].Add(v);
        IEnumerable<int> PointVerts(int p) => vertsOf[p];
        plan.Points = np;
        if (np < 3) { plan.Why = "under 3 usable points"; return; }
        var adj = new List<int>[np];
        for (int i = 0; i < np; i++) adj[i] = [];
        void Edge(int a, int b) { if (a < 0 || b < 0 || a == b) return; if (!adj[a].Contains(b)) { adj[a].Add(b); adj[b].Add(a); } }
        for (int t = 0; t + 2 < m.Tris.Length; t += 3)
        {
            int a = m.Tris[t], b = m.Tris[t + 1], c = m.Tris[t + 2];
            if ((uint)a >= (uint)nv || (uint)b >= (uint)nv || (uint)c >= (uint)nv) continue;
            Edge(map[a], map[b]); Edge(map[b], map[c]); Edge(map[c], map[a]);
        }

        float rootBand = m.Beard ? BeardRootBand : RootBand, minStrand = m.Beard ? BeardMinStrand : MinStrand;
        // 0.6.19 (the user: Apachii SkyHair's braids for a player): a braid built as a stack of separate links was split between strands.
        // Each link was its own piece with its own walk and sector, so one braid hung on 2-4 strands (Hair02PeggyBraids: top links on one,
        // bottom links on another) and came apart when they swung. Small unrooted pieces that touch are bridged into one chain first.
        // Ears (2026-12-24, a player's Viera race): some races carry their ears in the hair mesh, as pieces of their own standing on the
        // crown. Their points were taken for long hair (28 cm from the root) and swung with the strands round the head. They keep the
        // mesh's own weights: still on the head. Found before the links are bridged, so no bridge ties hair to an ear.
        var still = new bool[np];
        if (!m.Beard) StandingPieces(pts, adj, body, still, plan);
        if (!m.Beard) BridgeLinks(pts, adj, body, plan);
        for (int i = 0; i < np; i++) adj[i].RemoveAll(y => still[y] != still[i]);
        // 2a. pieces (union by BFS)
        var piece = new int[np]; Array.Fill(piece, -1);
        var pieceSize = new List<int>();
        var stack = new Stack<int>();
        for (int i = 0; i < np; i++)
        {
            if (piece[i] >= 0) continue;
            int id = pieceSize.Count; int size = 0;
            piece[i] = id; stack.Push(i);
            while (stack.Count > 0) { int x = stack.Pop(); size++; foreach (int y in adj[x]) if (piece[y] < 0) { piece[y] = id; stack.Push(y); } }
            pieceSize.Add(size);
        }
        plan.Pieces = pieceSize.Count;

        // 2b. distance to the head skin (grid) and the roots
        var skinGrid = new SkinGrid(body.Skin, RootBand);
        var skinD = new float[np];
        var isRoot = new bool[np];
        var pieceHasRoot = new bool[pieceSize.Count];
        for (int i = 0; i < np; i++)
        {
            skinD[i] = skinGrid.Nearest(pts[i], 4f);
            if (!still[i] && skinD[i] <= rootBand) { isRoot[i] = true; pieceHasRoot[piece[i]] = true; plan.RootPoints++; }
        }
        // the main piece: the largest rooted one
        int main = -1;
        for (int k = 0; k < pieceSize.Count; k++) if (pieceHasRoot[k] && (main < 0 || pieceSize[k] > pieceSize[main])) main = k;

        // 2c. walk: s and the source root of every point
        var s = new float[np]; Array.Fill(s, float.PositiveInfinity);
        var src = new int[np]; Array.Fill(src, -1);
        var pq = new PriorityQueue<int, float>();
        for (int i = 0; i < np; i++) if (isRoot[i]) { s[i] = 0; src[i] = i; pq.Enqueue(i, 0); }
        // a piece with no root: from its point nearest the skin, s starting at that distance (pieces under MinPiece stay rigid)
        var seedOf = new int[pieceSize.Count]; Array.Fill(seedOf, -1);
        for (int i = 0; i < np; i++)
        {
            int k = piece[i];
            if (still[i] || pieceHasRoot[k] || pieceSize[k] < MinPiece) continue;
            if (seedOf[k] < 0 || skinD[i] < skinD[seedOf[k]]) seedOf[k] = i;
        }
        foreach (int sd in seedOf) if (sd >= 0) { s[sd] = MathF.Min(skinD[sd], 1f); src[sd] = sd; pq.Enqueue(sd, s[sd]); }
        while (pq.TryDequeue(out int x, out float dx))
        {
            if (dx > s[x]) continue;
            foreach (int y in adj[x])
            {
                float nd = dx + Vector3.Distance(pts[x], pts[y]);
                if (nd < s[y]) { s[y] = nd; src[y] = src[x]; pq.Enqueue(y, nd); }
            }
        }
        float maxFree = 0;
        for (int i = 0; i < np; i++) if (float.IsFinite(s[i]) && s[i] > maxFree) maxFree = s[i];
        plan.MaxFree = maxFree;

        // the head's centre for the azimuth: the skin's centroid in x/z
        Vector3 cen = Vector3.Zero;
        foreach (var p in body.Skin) cen += p;
        cen /= body.Skin.Length;
        float Az(Vector3 p) { float a = MathF.Atan2(p.X - cen.X, p.Z - cen.Z); return a < 0 ? a + 2 * MathF.PI : a; }
        float sw = 2 * MathF.PI / Sectors;

        // 3. strands. A separate piece that touches no skin and is long (a pony tail, a braid) is ONE strand; every other point joins the
        //    sector of its root's azimuth (the cards of a long cut share their sector's strand, so neighbouring cards move together).
        var own = new bool[pieceSize.Count];
        var pieceS0 = new float[pieceSize.Count]; var pieceS1 = new float[pieceSize.Count];
        Array.Fill(pieceS0, float.PositiveInfinity);
        for (int i = 0; i < np; i++) if (float.IsFinite(s[i])) { int k = piece[i]; pieceS0[k] = MathF.Min(pieceS0[k], s[i]); pieceS1[k] = MathF.Max(pieceS1[k], s[i]); }
        int ownCount = 0;
        for (int k = 0; k < pieceSize.Count; k++)
        {
            own[k] = !pieceHasRoot[k] && pieceSize[k] >= MinPiece && float.IsFinite(pieceS0[k]) && pieceS1[k] - pieceS0[k] >= MathF.Max(minStrand, OwnPiece);
            if (own[k]) ownCount++;
        }
        // 0.6.16: card-based modded hairstyles (e.g. RORO) are built from many overlapping disconnected hair cards. Only 1-2 detached pieces
        // are real ponytails / twin-tails / braids; more than MaxOwnPieces means the cut is made of loose cards, which belong in their azimuth sectors.
        if (ownCount > MaxOwnPieces) Array.Clear(own);
        var groups = new List<(int Sector, int Piece, List<int> Points, float Len)>();
        var bySec = new List<int>[Sectors];
        for (int j = 0; j < Sectors; j++) bySec[j] = [];
        for (int i = 0; i < np; i++)
        {
            if (own[piece[i]] || src[i] < 0 || !float.IsFinite(s[i])) continue;
            int j = Math.Clamp((int)(Az(pts[src[i]]) / sw), 0, Sectors - 1);
            bySec[j].Add(i);
        }
        for (int j = 0; j < Sectors; j++)
        {
            float len = 0; foreach (int i in bySec[j]) len = MathF.Max(len, s[i]);
            if (len >= minStrand && bySec[j].Count >= MinPiece) groups.Add((j, -1, bySec[j], len));
        }
        for (int k = 0; k < pieceSize.Count; k++)
        {
            if (!own[k]) continue;
            var list = new List<int>();
            for (int i = 0; i < np; i++) if (piece[i] == k && float.IsFinite(s[i])) list.Add(i);
            groups.Add((-1, k, list, pieceS1[k]));
        }
        if (maxFree < (m.Beard ? minStrand : ShortCut)) { plan.Class = m.Beard ? HairClass.Beard : HairClass.Short; plan.Why = $"short: {maxFree:0.00} free at most"; return; }
        if (groups.Count == 0) { plan.Class = m.Beard ? HairClass.Beard : HairClass.Short; plan.Why = "no strand long enough"; return; }
        // longest first when capped (actual strand length, without a detached piece's skin-distance s0 offset)
        float ActualLen((int Sector, int Piece, List<int> Points, float Len) g) => g.Len - (g.Sector < 0 ? pieceS0[g.Piece] : 0f);
        groups.Sort((a, b) => ActualLen(b).CompareTo(ActualLen(a)));
        if (groups.Count > MaxStrands) { plan.Notes.Add($"strand cap: {groups.Count} -> {MaxStrands}"); groups.RemoveRange(MaxStrands, groups.Count - MaxStrands); }
        // the bone spacing grows until every strand fits the budget
        float seg = Segment;
        int Want(float sg) => groups.Sum(g => Math.Clamp((int)MathF.Ceiling((g.Len - (g.Sector < 0 ? pieceS0[g.Piece] : 0)) / sg) + 1, 2, m.Beard ? 3 : MaxBonesPerStrand));
        while (Want(seg) > MaxBones && seg < 4f) seg *= 1.15f;
        if (seg > Segment) plan.Notes.Add($"spacing {seg:0.00} for the bone budget");

        // 4. bones
        var strands = new List<HairStrand>(); var bones = new List<HairBone>();
        foreach (var g in groups)
        {
            bool det = g.Sector < 0;
            float s0 = det ? g.Points.Min(i => s[i]) : 0f;
            float len = g.Len - s0;
            int nbn = Math.Clamp((int)MathF.Ceiling(len / seg) + 1, 2, MaxBonesPerStrand);
            if (m.Beard) nbn = Math.Min(nbn, 3);
            if (bones.Count + nbn > MaxBones) { plan.Notes.Add($"bone cap at strand {strands.Count}"); break; }
            float secMid = (g.Sector + 0.5f) * sw;
            var pos = new Vector3[nbn]; var have = new bool[nbn];
            var aw = new Dictionary<int, float>[nbn];
            for (int k = 0; k < nbn; k++) aw[k] = [];
            float step = len / (nbn - 1), half = MathF.Max(step * 0.5f, 0.05f);
            for (int k = 0; k < nbn; k++)
            {
                float target = s0 + k * step, wsum = 0; Vector3 acc = Vector3.Zero;
                foreach (int i in g.Points)
                {
                    float d = MathF.Abs(s[i] - target);
                    if (d > half) continue;
                    float w = 1f - d / (half * 1.0001f);
                    if (!det) { float da = AngDiff(Az(pts[src[i]]), secMid); w *= MathF.Max(0.05f, 1f - da / sw); }
                    acc += pts[i] * w; wsum += w;
                }
                if (wsum > 1e-6f) { pos[k] = acc / wsum; have[k] = true; }
            }
            // fill gaps by the nearest found neighbour
            if (!have.Any(h => h)) continue;
            for (int k = 0; k < nbn; k++)
                if (!have[k])
                {
                    int lo = k - 1; while (lo >= 0 && !have[lo]) lo--;
                    int hi = k + 1; while (hi < nbn && !have[hi]) hi++;
                    pos[k] = lo >= 0 && hi < nbn ? Vector3.Lerp(pos[lo], pos[hi], (k - lo) / (float)(hi - lo)) : lo >= 0 ? pos[lo] : pos[hi];
                }
            // anchors: the original weights of the band's vertices
            int first = bones.Count;
            for (int k = 0; k < nbn; k++)
            {
                float target = s0 + k * step;
                var acc = new Dictionary<int, float>(); float tot = 0;
                foreach (int i in g.Points) if (MathF.Abs(s[i] - target) <= half) { foreach (int v in PointVerts(i)) AddW(acc, m.Weights[v], ref tot); }
                if (tot <= 1e-6f) foreach (int i in g.Points) foreach (int v in PointVerts(i)) AddW(acc, m.Weights[v], ref tot);
                var top = acc.OrderByDescending(p => p.Value).Take(4).ToArray();
                float ts = top.Sum(p => p.Value);
                if (!(ts > 1e-6f)) { plan.Why = "a strand has no skin weights"; plan.Strands = []; plan.Bones = []; return; }
                bones.Add(new HairBone { Bind = pos[k], Strand = strands.Count, Index = k, S = k * step,
                    AnchorBone = top.Select(p => p.Key).ToArray(), AnchorW = top.Select(p => p.Value / ts).ToArray() });
            }
            var dir = pos[nbn - 1] - pos[0];
            bool up = len > 0 && dir.Y > 0.3f * len;
            strands.Add(new HairStrand { First = first, Count = nbn, Length = len, Detached = det, StyledUp = up, Sector = g.Sector });
        }
        if (strands.Count == 0) { plan.Why = "no strand bones"; return; }

        // class
        int det2 = strands.Count(t => t.Detached);
        if (m.Beard) plan.Class = HairClass.Beard;
        else if (det2 > 0 && strands[0].Detached)
        {
            // a braid: thin for its length (its points' mean distance from its own bone line)
            var st = strands[0];
            plan.Class = Thin(st, bones, pts, s, groups[0].Points) ? HairClass.Braid : HairClass.Ponytail;
        }
        else plan.Class = maxFree >= LongCut ? HairClass.Long : HairClass.Medium;

        // 5. weights
        var secStrand = new int[Sectors]; Array.Fill(secStrand, -1);
        var pieceStrand = new Dictionary<int, int>();
        for (int t = 0; t < strands.Count; t++)
        {
            if (strands[t].Sector >= 0) secStrand[strands[t].Sector] = t;
            else pieceStrand[groups[t].Piece] = t;
        }
        var outW = plan.Weights;
        int changed = 0;
        for (int v = 0; v < nv; v++)
        {
            int u = map[v];
            if (u < 0 || !float.IsFinite(s[u]) || src[u] < 0) continue;
            var cand = new List<(int T, float W)>(2);
            if (own[piece[u]] && pieceStrand.TryGetValue(piece[u], out int pt)) cand.Add((pt, 1));
            else
            {
                float a = Az(pts[src[u]]) / sw - 0.5f;
                int j0 = (int)MathF.Floor(a); float f = a - j0;
                int ja = ((j0 % Sectors) + Sectors) % Sectors, jb = (ja + 1) % Sectors;
                if (secStrand[ja] >= 0) cand.Add((secStrand[ja], 1 - f));
                if (secStrand[jb] >= 0) cand.Add((secStrand[jb], f));
            }
            // a strand whose end lies well short of this point does not take it
            cand.RemoveAll(c => strands[c.T].Length + (strands[c.T].Detached ? pieceS0[groups[c.T].Piece] : 0) < s[u] - seg);
            float cw = cand.Sum(c => c.W);
            if (cand.Count == 0 || !(cw > 1e-6f)) continue;
            float baseS = 0;
            float blend = SmoothStep(0.05f, RootBlend, s[u] - baseS);
            if (blend <= 0) continue;
            var acc = new Dictionary<int, float>();
            var ow = m.Weights[v]; float otot = 0;
            for (int k = 0; k < ow.N && k < 4; k++) { var (b, w) = ow.Get(k); if (w > 0 && float.IsFinite(w)) otot += w; }
            if (otot > 1e-6f)
                for (int k = 0; k < ow.N && k < 4; k++) { var (b, w) = ow.Get(k); if (w > 0 && float.IsFinite(w)) acc[b] = acc.GetValueOrDefault(b) + (1 - blend) * w / otot; }
            foreach (var (t, w0) in cand)
            {
                var st = strands[t];
                float sOff = st.Detached ? bones[st.First].S : 0;   // a detached strand's s already starts at 0 along its bones
                float s0 = st.Detached ? StrandS0(st, bones, s, groups[t].Points) : 0;
                float tt = Math.Clamp((s[u] - s0) / MathF.Max(st.Length, 1e-4f) * (st.Count - 1), 0, st.Count - 1);
                int k = Math.Min((int)tt, st.Count - 2); float g = tt - k;
                float share = blend * w0 / cw;
                int hb = body.FirstHair + st.First + k;
                acc[hb] = acc.GetValueOrDefault(hb) + share * (1 - g);
                acc[hb + 1] = acc.GetValueOrDefault(hb + 1) + share * g;
                _ = sOff;
            }
            var top = acc.Where(p => p.Value > 1e-4f).OrderByDescending(p => p.Value).Take(4).ToArray();
            float ts = top.Sum(p => p.Value);
            if (!(ts > 1e-6f)) continue;
            var nw = new HairVw();
            foreach (var (b, w) in top) nw.Add(b, w / ts);
            outW[v] = nw; changed++;
        }
        plan.Changed = changed;
        plan.Strands = [.. strands]; plan.Bones = [.. bones];
        // rest clearances (bind pose)
        plan.RestClear = new float[bones.Count][];
        for (int b = 0; b < bones.Count; b++)
        {
            plan.RestClear[b] = new float[body.Colliders.Length];
            for (int c = 0; c < body.Colliders.Length; c++) plan.RestClear[b][c] = Signed(bones[b].Bind, body.Colliders[c].A, body.Colliders[c].B, body.Colliders[c].R);
        }
        plan.Why = "";
    }

    /// <summary>Marks the points of a pair of ears: exactly two pieces rooted in the crown and standing EarRise over it, one on each side,
    /// about the same size (dreads, spikes and top knots are one piece or many). Their rings and tufts, wholly over the skull, go with them.</summary>
    static void StandingPieces(List<Vector3> pts, List<int>[] adj, HairBodyIn body, bool[] still, HairPlan plan)
    {
        float top = float.NegativeInfinity;
        foreach (var p in body.Skin) if (Finite(p)) top = MathF.Max(top, p.Y);
        if (!float.IsFinite(top)) return;
        var seen = new bool[pts.Count]; var stack = new Stack<int>();
        var ears = new List<(List<int> Q, float X, float Hi)>(); var trim = new List<List<int>>();
        float mid = body.Skin.Where(Finite).Average(p => p.X);
        for (int i = 0; i < pts.Count; i++)
        {
            if (seen[i]) continue;
            var q = new List<int>(); float lo = float.PositiveInfinity, hi = float.NegativeInfinity;
            seen[i] = true; stack.Push(i);
            while (stack.Count > 0)
            {
                int x = stack.Pop(); q.Add(x); lo = MathF.Min(lo, pts[x].Y); hi = MathF.Max(hi, pts[x].Y);
                foreach (int y in adj[x]) if (!seen[y]) { seen[y] = true; stack.Push(y); }
            }
            if (hi > top + EarRise && lo > top - EarRise && lo <= top + EarTrim) ears.Add((q, q.Average(x => pts[x].X) - mid, hi));
            else if (lo > top + EarTrim) trim.Add(q);
        }
        if (ears.Count != 2) return;
        var (a, b) = (ears[0], ears[1]);
        if (a.X * b.X >= 0 || MathF.Abs(a.X + b.X) > 0.5f * (MathF.Abs(a.X) + MathF.Abs(b.X)) || MathF.Abs(a.Hi - b.Hi) > EarRise ||
            Math.Min(a.Q.Count, b.Q.Count) < 0.7f * Math.Max(a.Q.Count, b.Q.Count)) return;
        foreach (int x in a.Q.Concat(b.Q).Concat(trim.SelectMany(q => q))) still[x] = true;
        plan.Notes.Add($"a pair of ears stays still, with {trim.Count} piece(s) on them");
    }

    static float StrandS0(HairStrand st, List<HairBone> bones, float[] s, List<int> pts)
    {
        float m = float.PositiveInfinity; foreach (int i in pts) m = MathF.Min(m, s[i]); return float.IsFinite(m) ? m : 0;
    }

    static bool Thin(HairStrand st, List<HairBone> bones, List<Vector3> pts, float[] s, List<int> group)
    {
        float sum = 0; int n = 0;
        foreach (int i in group)
        {
            float best = float.PositiveInfinity;
            for (int k = 0; k + 1 < st.Count; k++)
                best = MathF.Min(best, SegDist(pts[i], bones[st.First + k].Bind, bones[st.First + k + 1].Bind));
            if (float.IsFinite(best)) { sum += best; n++; }
        }
        return n > 0 && sum / n < 0.10f * MathF.Max(st.Length, 1e-3f);
    }

    static void AddW(Dictionary<int, float> acc, in HairVw w, ref float tot)
    {
        for (int k = 0; k < w.N && k < 4; k++) { var (b, x) = w.Get(k); if (x > 0 && float.IsFinite(x)) { acc[b] = acc.GetValueOrDefault(b) + x; tot += x; } }
    }

    public static float SmoothStep(float a, float b, float x) { float t = Math.Clamp((x - a) / MathF.Max(b - a, 1e-6f), 0, 1); return t * t * (3 - 2 * t); }
    static float AngDiff(float a, float b) { float d = MathF.Abs(a - b) % (2 * MathF.PI); return d > MathF.PI ? 2 * MathF.PI - d : d; }

    public static float SegDist(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a; float l2 = ab.LengthSquared();
        float t = l2 > 1e-12f ? Math.Clamp(Vector3.Dot(p - a, ab) / l2, 0, 1) : 0;
        return Vector3.Distance(p, a + ab * t);
    }

    /// <summary>Signed distance from p to the capsule's surface (negative inside).</summary>
    public static float Signed(Vector3 p, Vector3 a, Vector3 b, float r) => SegDist(p, a, b) - r;

    /// <summary>A uniform grid over the skin points for the nearest-distance query (cell = the root band).</summary>
    sealed class SkinGrid
    {
        readonly Dictionary<(int, int, int), List<Vector3>> _cells = [];
        readonly float _cell;
        readonly Vector3[] _all;
        public SkinGrid(Vector3[] pts, float cell)
        {
            _cell = MathF.Max(cell, 0.05f); _all = pts;
            foreach (var p in pts) { if (!Finite(p)) continue; var k = Key(p); if (!_cells.TryGetValue(k, out var l)) _cells[k] = l = []; l.Add(p); }
        }
        (int, int, int) Key(Vector3 p) => ((int)MathF.Floor(Math.Clamp(p.X / _cell, -1e6f, 1e6f)), (int)MathF.Floor(Math.Clamp(p.Y / _cell, -1e6f, 1e6f)), (int)MathF.Floor(Math.Clamp(p.Z / _cell, -1e6f, 1e6f)));
        /// <summary>Nearest distance, searched within `reach` cells' worth; beyond: a capped brute force.</summary>
        public float Nearest(Vector3 p, float reach)
        {
            var (x, y, z) = Key(p); float best = float.PositiveInfinity;
            for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++)
                        if (_cells.TryGetValue((x + dx, y + dy, z + dz), out var l)) foreach (var q in l) best = MathF.Min(best, Vector3.DistanceSquared(p, q));
            if (float.IsFinite(best)) return MathF.Sqrt(best);
            // not within one cell: a strided scan (good enough for distances past the root band)
            int stride = Math.Max(1, _all.Length / 512);
            for (int i = 0; i < _all.Length; i += stride) best = MathF.Min(best, Vector3.DistanceSquared(p, _all[i]));
            _ = reach;
            return float.IsFinite(best) ? MathF.Sqrt(best) : float.PositiveInfinity;
        }
    }

    // ---------------------------------------------------------------- the body side (pure): head skin and colliders from a body mesh

    /// <summary>Head skin + colliders from the body mesh (bind) and its bones. names[h] / bind[h] per body handle. Skin = vertices whose
    /// weight on the Head subtree (Head and every descendant: jaw, face bones) and Neck is at least half. Colliders: the skull (a sphere fit to
    /// the Head-subtree skin above the jaw line), the face / jaw (a sphere on the lower head skin), the neck (Neck -> Head), the shoulders
    /// (between the clavicles' children) and the upper back (Spine1 -> Neck); radii from the skin's median distance.</summary>
    public static (Vector3[] Skin, HairCollider[] Colliders, string Why) BodyOf(Vector3[] pos, HairVw[] w, string?[] names, int[] parent, Vector3[] bind)
    {
        int nb = Math.Min(Math.Min(names.Length, parent.Length), bind.Length);
        int H(string n) { for (int h = 0; h < nb; h++) if (string.Equals(names[h], n, StringComparison.OrdinalIgnoreCase)) return h; return -1; }
        int head = H("Bip01 Head"), neck = H("Bip01 Neck"), sp2 = H("Bip01 Spine2"), sp1 = H("Bip01 Spine1"), lc = H("Bip01 L Clavicle"), rc = H("Bip01 R Clavicle"),
            lu = H("Bip01 L UpperArm"), ru = H("Bip01 R UpperArm");
        if (head < 0 || neck < 0) return ([], [], "no Head / Neck bone");
        var inHead = new bool[nb];
        for (int h = 0; h < nb; h++) { int p = h, d = 0; while (p >= 0 && p < nb && d++ <= nb) { if (p == head) { inHead[h] = true; break; } p = parent[p]; } }
        var skin = new List<Vector3>(); var headSkin = new List<Vector3>(); var neckSkin = new List<Vector3>(); var backSkin = new List<Vector3>(); var shSkin = new List<Vector3>();
        int n = Math.Min(pos.Length, w.Length);
        for (int v = 0; v < n; v++)
        {
            var p = pos[v]; if (!Finite(p)) continue;
            float hs = 0, ns = 0, ss = 0, cs = 0, tot = 0;
            for (int k = 0; k < w[v].N && k < 4; k++)
            {
                var (b, x) = w[v].Get(k); if (!(x > 0) || !float.IsFinite(x) || b < 0 || b >= nb) continue;
                tot += x; if (inHead[b]) hs += x; else if (b == neck) ns += x; else if (b == sp2 || b == sp1) ss += x; else if (b == lc || b == rc) cs += x;
            }
            if (!(tot > 1e-6f)) continue;
            if (hs / tot >= 0.5f) skin.Add(p);   // 0.6.14: roots grow from the head's skin only; the neck's counted too, and hair lying on the nape
                                                 // was "rooted", so shoulder-length cuts measured Short and never moved (a tester's clip)
            if (hs / tot >= 0.8f) headSkin.Add(p);
            if (ns / tot >= 0.5f) neckSkin.Add(p);
            if (ss / tot >= 0.5f) backSkin.Add(p);
            if (cs / tot >= 0.4f) shSkin.Add(p);
        }
        if (headSkin.Count < 16) return ([.. skin], [], "under 16 head skin points");
        var cols = new List<HairCollider>();
        // 0.6.17 (a player with "Add Shek Hair": long hair jittered "stuck between the spikes and the body"): the skull and jaw are fitted to
        // head skin within HeadReach of the Head bone. A Shek's horns and spine spikes are skinned to the Head bone (5.7-6.5 units out, up to
        // 1,239 points behind the head), so the box stretched over them and the skull came out r 2.6, centred 1.8 behind the head, and pushed
        // the hair hanging there. Every human head skin point lies within 2.08 units, so a human's spheres do not change.
        var fit = headSkin.Where(p => Vector3.Distance(p, bind[head]) <= HeadReach).ToList();
        if (fit.Count >= 16) headSkin = fit;
        // skull: the head skin above the Head bone's bind height; centre = the box centre, radius = the median distance (x 0.95: hair rests on it)
        var top = headSkin.Where(p => p.Y >= bind[head].Y).ToList();
        if (top.Count < 8) top = headSkin;
        var (c, r) = SphereOf(top);
        cols.Add(new HairCollider(c, head, c, head, r * 0.95f, 0));
        var low = headSkin.Where(p => p.Y < bind[head].Y).ToList();
        if (low.Count >= 8) { var (c2, r2) = SphereOf(low); cols.Add(new HairCollider(c2, head, c2, head, r2 * 0.9f, 1)); }
        if (neckSkin.Count >= 8) cols.Add(new HairCollider(bind[neck], neck, bind[head], head, Median(neckSkin.Select(p => SegDist(p, bind[neck], bind[head]))) * 0.95f, 2));
        if (lu >= 0 && ru >= 0 && shSkin.Count >= 8)
            cols.Add(new HairCollider(bind[lu], lc >= 0 ? lc : sp2, bind[ru], rc >= 0 ? rc : sp2, Median(shSkin.Select(p => SegDist(p, bind[lu], bind[ru]))) * 0.9f, 3));
        if (sp1 >= 0 && backSkin.Count >= 8)
            cols.Add(new HairCollider(bind[sp1], sp1, bind[neck], sp2 >= 0 ? sp2 : neck, Median(backSkin.Select(p => SegDist(p, bind[sp1], bind[neck]))) * 0.95f, 4));
        foreach (var col in cols) if (!Finite(col.A) || !Finite(col.B) || !(col.R > 0.05f) || !float.IsFinite(col.R)) return ([.. skin], [], "a collider is not finite");
        return ([.. skin], [.. cols], "");
    }

    /// <summary>Braid links: unrooted pieces at most LinkMax across whose points come within LinkGap of each other, one more above the other
    /// than beside it, are joined by an edge, so a braid made of stacked links is one piece (one walk, one sector, one strand when long).
    /// Long cards are never links, and side-by-side cards (a card-built cut, 0.6.16) are never joined.</summary>
    public const float LinkGap = 0.15f, LinkMax = 1.5f;

    static void BridgeLinks(IReadOnlyList<Vector3> pts, List<int>[] adj, HairBodyIn body, HairPlan plan)
    {
        int np = pts.Count;
        var comp = new int[np]; Array.Fill(comp, -1);
        var mn = new List<Vector3>(); var mx = new List<Vector3>(); var size = new List<int>();
        var stack = new Stack<int>();
        for (int i = 0; i < np; i++)
        {
            if (comp[i] >= 0) continue;
            int id = size.Count; var lo = pts[i]; var hi = pts[i]; int n = 0;
            comp[i] = id; stack.Push(i);
            while (stack.Count > 0)
            {
                int x = stack.Pop(); n++; lo = Vector3.Min(lo, pts[x]); hi = Vector3.Max(hi, pts[x]);
                foreach (int y in adj[x]) if (comp[y] < 0) { comp[y] = id; stack.Push(y); }
            }
            mn.Add(lo); mx.Add(hi); size.Add(n);
        }
        var skinGrid = new SkinGrid(body.Skin, RootBand);
        var rooted = new bool[size.Count];
        for (int i = 0; i < np; i++) if (!rooted[comp[i]] && skinGrid.Nearest(pts[i], 4f) <= RootBand) rooted[comp[i]] = true;
        bool Link(int k) { var e = mx[k] - mn[k]; return !rooted[k] && size[k] >= MinPiece && MathF.Max(e.X, MathF.Max(e.Y, e.Z)) <= LinkMax; }
        var grid = new Dictionary<(int, int, int), List<int>>();
        (int, int, int) Cell(Vector3 p) => ((int)MathF.Floor(p.X / LinkGap), (int)MathF.Floor(p.Y / LinkGap), (int)MathF.Floor(p.Z / LinkGap));
        for (int i = 0; i < np; i++) if (Link(comp[i])) { var c = Cell(pts[i]); if (!grid.TryGetValue(c, out var l)) grid[c] = l = []; l.Add(i); }
        var joined = new HashSet<(int, int)>();
        foreach (var (c, list) in grid)
            foreach (int i in list)
                for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++)
                {
                    if (!grid.TryGetValue((c.Item1 + dx, c.Item2 + dy, c.Item3 + dz), out var other)) continue;
                    foreach (int j in other)
                    {
                        int a = comp[i], b = comp[j];
                        if (a >= b || joined.Contains((a, b)) || Vector3.DistanceSquared(pts[i], pts[j]) > LinkGap * LinkGap) continue;
                        // stacked (a braid's links: one under the other), not side by side (loose cards of a card-built cut, which stay apart)
                        var ca = (mn[a] + mx[a]) * 0.5f; var cb = (mn[b] + mx[b]) * 0.5f;
                        if (MathF.Abs(ca.Y - cb.Y) <= MathF.Sqrt((ca.X - cb.X) * (ca.X - cb.X) + (ca.Z - cb.Z) * (ca.Z - cb.Z))) continue;
                        joined.Add((a, b)); adj[i].Add(j); adj[j].Add(i);
                    }
                }
        if (joined.Count > 0) plan.Notes.Add($"braid links joined: {joined.Count}");
    }

    /// <summary>Head skin past this distance from the Head bone (model units, 10 = 1 m) is not skull: horns, spikes, a crest. A human's farthest
    /// head skin point is 2.08 (human_male / human_female); a Shek's horns reach 6.5.</summary>
    public const float HeadReach = 2.2f;

    static (Vector3 C, float R) SphereOf(List<Vector3> p)
    {
        var mn = new Vector3(float.MaxValue); var mx = new Vector3(float.MinValue);
        foreach (var q in p) { mn = Vector3.Min(mn, q); mx = Vector3.Max(mx, q); }
        var c = (mn + mx) * 0.5f;
        return (c, Median(p.Select(q => Vector3.Distance(q, c))));
    }

    static float Median(IEnumerable<float> xs)
    {
        var a = xs.Where(float.IsFinite).OrderBy(x => x).ToArray();
        return a.Length == 0 ? 0 : a[a.Length / 2];
    }
}
