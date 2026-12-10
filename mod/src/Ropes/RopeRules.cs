// LEAF for Meitou: which ropes exist (2026-12-04). Author: PZA. GPLv3 or later. Pure: facts in, rope specs out (the offline check and the fuzz
// drive it with made-up facts). Doc: docs/ropes.md section 4.
//   W  wrist shackles: wearing shackles, alive                 -> a short chain between the hands
//      (the snapshot's Shackled is published for everyone; ShacklesLocked only for the pointed character, so it cannot be used)
//   G  chain gang: 2+ such in one squad, not the player's, on their feet -> a chain hands to hands, in walking order (nearest neighbour from
//      the lead end)
//   P  prisoner led: that squad also has a free member of another faction on its feet -> a rope from the nearest free member's right hand to
//      the gang's first prisoner; else (Kenshi's slavers walk in squads of their own) the escort: the free faction with 2+ members on their
//      feet within 20 m of the line, its nearest member within 6 m
//   C  carried captive: carried by someone of another faction (or shackled) -> a short rope binding the wrists
//   S  at the stake: held in a cage whose functionality is function 8 with "restrains movement" (the Prisoner Pole, Pyles' Pyre; keyed on the
//      functionality, never a record id) -> each hand tied to a point 3 units behind the back at hand height (10 up), a band from the chest
//      (Bip01 Spine2) to the stake at 14 up; ropes. The occupant stands at the cage's place facing its local +Z (Pyles, 2026-12-04)
//   A  the API: another mod's ropes (LeafApi.RopeTie / RopeToPoint), kept until cut or a character is gone
//   A mod can switch a character's automatic ropes off (LeafApi.RopeAuto): a burnt-through rope when Pyles lets the body down
// Caps: at most MaxRopes, nearest to the eye first; nothing beyond DrawReach; a gang link only within GangReach, a lead only within LeadReach.
using System.Numerics;

namespace PZA.LEAF.Meitou.Ropes;

/// <summary>Where on a body a rope is tied.</summary>
public enum RopeBone { HandsMid = 0, LeftHand = 1, RightHand = 2, Neck = 3, Pelvis = 4, Named = 5, Chest = 6 }

/// <summary>A cage as the rules read it: who is in it, where it stands, its yaw, and whether it restrains movement (function 8 + the flag).</summary>
public readonly record struct RopeCage(long Occupant, Vector3 Position, float Yaw, bool Restrains)
{
    /// <summary>The cage's local +Z in the world (the way its occupant faces): (sin yaw, 0, cos yaw).</summary>
    public Vector3 Forward => new(MathF.Sin(Yaw), 0, MathF.Cos(Yaw));
}

/// <summary>One end: a character's bone, or a fixed world point (Character = -1).</summary>
public readonly record struct RopeEnd(long Character, RopeBone Bone, string? BoneName, Vector3 Point)
{
    public static RopeEnd On(long id, RopeBone b) => new(id, b, null, default);
    public static RopeEnd OnBone(long id, string name) => new(id, RopeBone.Named, name, default);
    public static RopeEnd At(Vector3 p) => new(-1, RopeBone.HandsMid, null, p);
    public bool IsPoint => Character < 0;
}

/// <summary>A wanted rope: its key (stable while it lasts), why (the rule letter), ends, kind and base length.</summary>
public sealed record RopeSpec(string Key, char Rule, RopeEnd A, RopeEnd B, RopeKind Kind, float Length, float Thickness);

/// <summary>What the rules read of a character (the snapshot's; the eye's distance for the cap).</summary>
public struct RopeFacts
{
    public long Id;
    public int Squad, Faction;
    public bool Shackled, Locked, Down, Dead, Ragdoll, Animal, IsPlayer;
    public long CarriedBy;   // -1: not carried
    public Vector3 Position;
}

public sealed class RopeRuleParams
{
    public bool Wrists = true, Gangs = true, Leads = true, Carried = true, Stakes = true, Api = true;
    public float StakeBack = 3f, StakeHands = 10f, StakeChest = 14f, StakeHandLength = 2f, StakeChestLength = 2.6f;
    public int MaxRopes = 24, MaxGang = 8;
    public float DrawReach = 1000f;   // 100 m
    public float GangReach = 50f, LeadReach = 60f;
    public bool EscortLeads = true; public float EscortReach = 200f; public int EscortMin = 2;   // P across squads
    public float WristLength = 9f, GangLength = 18f, LeadLength = 25f, CarryLength = 3.2f;   // carried: 3.2 sags between hands ~2.3 apart (1.6 drew a straight stick, headless 2026-12-04)
    public float ChainSize = 0.55f, RopeThick = 0.12f, LeadThick = 0.18f;   // a lead is seen from afar: 1.8 cm
}

public static class RopeRules
{
    public static long Fired_W, Fired_G, Fired_P, Fired_Px, Fired_C, Fired_S, Fired_A, Capped, TooFar;

    static bool Captive(in RopeFacts f) => f.Shackled && !f.Dead;
    static bool OnFeet(in RopeFacts f) => !f.Down && !f.Dead && !f.Ragdoll && f.CarriedBy < 0;

    /// <summary>
    /// The ropes wanted now: the rules over <paramref name="facts"/>, then <paramref name="api"/>'s whose characters are all present; capped to
    /// MaxRopes by the rope's distance from <paramref name="eye"/>, nothing farther than DrawReach. Never throws on junk facts (NaN positions
    /// are simply far).
    /// </summary>
    public static List<RopeSpec> Decide(IReadOnlyList<RopeFacts> facts, IEnumerable<RopeSpec> api, Vector3 eye, RopeRuleParams p, out List<long> anchors,
        IReadOnlyList<RopeCage>? cages = null, IReadOnlySet<long>? noAuto = null)
    {
        var want = new List<RopeSpec>();
        // where every character stands (the cap and the API read these, automatic ropes off or not)
        var posOf = new Dictionary<long, Vector3>();
        foreach (var f in facts) posOf.TryAdd(f.Id, f.Position);
        // the automatic rules see only the characters whose automatic ropes are on
        if (noAuto is { Count: > 0 }) facts = facts.Where(f => !noAuto.Contains(f.Id)).ToList();
        var byId = new Dictionary<long, int>();
        for (int i = 0; i < facts.Count; i++) byId.TryAdd(facts[i].Id, i);

        // S: at the stake
        if (p.Stakes && cages is not null)
            foreach (var c in cages)
            {
                if (!c.Restrains || !byId.TryGetValue(c.Occupant, out int oi) || facts[oi].Dead || facts[oi].Animal) continue;
                if (!float.IsFinite(c.Position.X + c.Position.Y + c.Position.Z + c.Yaw)) continue;
                var back = c.Position - p.StakeBack * c.Forward;
                var hands = back + new Vector3(0, p.StakeHands, 0);
                var chest = back + new Vector3(0, p.StakeChest, 0);
                want.Add(new RopeSpec($"s:l:{c.Occupant}", 'S', RopeEnd.On(c.Occupant, RopeBone.LeftHand), RopeEnd.At(hands), RopeKind.Rope, p.StakeHandLength, p.RopeThick));
                want.Add(new RopeSpec($"s:r:{c.Occupant}", 'S', RopeEnd.On(c.Occupant, RopeBone.RightHand), RopeEnd.At(hands), RopeKind.Rope, p.StakeHandLength, p.RopeThick));
                want.Add(new RopeSpec($"s:c:{c.Occupant}", 'S', RopeEnd.On(c.Occupant, RopeBone.Chest), RopeEnd.At(chest), RopeKind.Rope, p.StakeChestLength, p.RopeThick));
                Fired_S++;
            }

        // W and C: per character
        for (int i = 0; i < facts.Count; i++)
        {
            var f = facts[i];
            if (f.Animal) continue;
            if (p.Wrists && Captive(f))
            {
                want.Add(new RopeSpec($"w:{f.Id}", 'W', RopeEnd.On(f.Id, RopeBone.LeftHand), RopeEnd.On(f.Id, RopeBone.RightHand),
                    RopeKind.Chain, p.WristLength, p.ChainSize * 0.8f));
                Fired_W++;
            }
            else if (p.Carried && f.CarriedBy >= 0 && !f.Dead && byId.TryGetValue(f.CarriedBy, out int ci)
                     && (f.Shackled || facts[ci].Faction != f.Faction))
            {
                want.Add(new RopeSpec($"c:{f.Id}", 'C', RopeEnd.On(f.Id, RopeBone.LeftHand), RopeEnd.On(f.Id, RopeBone.RightHand),
                    RopeKind.Rope, p.CarryLength, p.RopeThick));
                Fired_C++;
            }
        }

        // G and P: per squad
        var heads = new List<int>();          // lines with no lead in their own squad (P across squads below)
        var leaders = new HashSet<long>();    // one line per escort
        if (p.Gangs || p.Leads)
        {
            var squads = new Dictionary<int, List<int>>();
            for (int i = 0; i < facts.Count; i++)
            {
                if (facts[i].Squad < 0 || facts[i].Animal) continue;
                if (!squads.TryGetValue(facts[i].Squad, out var l)) squads[facts[i].Squad] = l = new();
                l.Add(i);
            }
            foreach (var (squad, members) in squads)
            {
                var gang = members.Where(i => Captive(facts[i]) && OnFeet(facts[i]) && !facts[i].IsPlayer).ToList();
                if (gang.Count == 0) continue;
                int capFaction = facts[gang[0]].Faction;
                var free = members.Where(i => !facts[i].Shackled && OnFeet(facts[i]) && facts[i].Faction != capFaction && !facts[i].IsPlayer).ToList();

                // the lead end: the captive nearest a free member (else the lowest id), then nearest neighbour
                int first = gang.OrderBy(i => free.Count == 0 ? 0f : free.Min(j => D(facts[i].Position, facts[j].Position))).ThenBy(i => facts[i].Id).First();
                var order = new List<int> { first };
                var left = gang.Where(i => i != first).OrderBy(i => facts[i].Id).ToList();
                while (left.Count > 0 && order.Count < p.MaxGang)
                {
                    int last = order[^1];
                    int next = left.OrderBy(i => D(facts[last].Position, facts[i].Position)).ThenBy(i => facts[i].Id).First();
                    left.Remove(next);
                    order.Add(next);
                }
                if (p.Gangs)
                    for (int k = 0; k + 1 < order.Count; k++)
                    {
                        var (u, v) = (facts[order[k]], facts[order[k + 1]]);
                        if (!(D(u.Position, v.Position) <= p.GangReach)) continue;
                        want.Add(new RopeSpec($"g:{u.Id}:{v.Id}", 'G', RopeEnd.On(u.Id, RopeBone.HandsMid), RopeEnd.On(v.Id, RopeBone.HandsMid),
                            RopeKind.Chain, p.GangLength, p.ChainSize));
                        Fired_G++;
                    }
                bool led = false;
                if (p.Leads && free.Count > 0)
                {
                    var head = facts[order[0]];
                    int lead = free.OrderBy(j => D(head.Position, facts[j].Position)).ThenBy(j => facts[j].Id).First();
                    if (D(head.Position, facts[lead].Position) <= p.LeadReach)
                    {
                        want.Add(new RopeSpec($"p:{facts[lead].Id}:{head.Id}", 'P', RopeEnd.On(facts[lead].Id, RopeBone.RightHand),
                            RopeEnd.On(head.Id, RopeBone.HandsMid), RopeKind.Rope, p.LeadLength, p.LeadThick));
                        leaders.Add(facts[lead].Id);
                        Fired_P++; led = true;
                    }
                }
                if (!led && p.Leads && p.EscortLeads) heads.Add(order[0]);
            }
        }

        // P across squads (headless 2026-12-04: at the Slave Farm the slavers walk in squads of their own, so no lead ever fired). The escort
        // faction is the free faction with at least EscortMin members on their feet within EscortReach of the line's first prisoner; its
        // nearest member within LeadReach leads it. Never the player's people, never an animal, one line per escort.
        foreach (int hi in heads.OrderBy(i => facts[i].Id))
        {
            var head = facts[hi];
            var near = new List<int>();
            for (int j = 0; j < facts.Count; j++)
            {
                var f = facts[j];
                if (f.Id == head.Id || f.Shackled || f.Animal || f.IsPlayer || f.Faction == head.Faction || f.Faction < 0 || !OnFeet(f)) continue;
                if (D(head.Position, f.Position) <= p.EscortReach) near.Add(j);
            }
            var escort = near.GroupBy(j => facts[j].Faction).Where(g => g.Count() >= p.EscortMin)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Min(j => D(head.Position, facts[j].Position))).ThenBy(g => g.Key).FirstOrDefault();
            if (escort is null) continue;
            int lead = escort.Where(j => !leaders.Contains(facts[j].Id) && D(head.Position, facts[j].Position) <= p.LeadReach)
                .OrderBy(j => D(head.Position, facts[j].Position)).ThenBy(j => facts[j].Id).DefaultIfEmpty(-1).First();
            if (lead < 0) continue;
            leaders.Add(facts[lead].Id);
            want.Add(new RopeSpec($"p:{facts[lead].Id}:{head.Id}", 'P', RopeEnd.On(facts[lead].Id, RopeBone.RightHand),
                RopeEnd.On(head.Id, RopeBone.HandsMid), RopeKind.Rope, p.LeadLength, p.LeadThick));
            Fired_P++; Fired_Px++;
        }

        // A: the API's, while their characters are here
        if (p.Api)
            foreach (var s in api)
            {
                if (s is null) continue;
                if (!s.A.IsPoint && !posOf.ContainsKey(s.A.Character)) continue;
                if (!s.B.IsPoint && !posOf.ContainsKey(s.B.Character)) continue;
                want.Add(s);
                Fired_A++;
            }

        // the cap: nearest first, nothing past the reach
        Vector3 End(RopeEnd e) => e.IsPoint ? e.Point : posOf.TryGetValue(e.Character, out var q) ? q : new Vector3(float.NaN);
        Vector3 Mid(RopeSpec s) => 0.5f * (End(s.A) + End(s.B));
        var kept = new List<RopeSpec>();
        foreach (var s in want.Select(s => (s, d: D(Mid(s), eye))).OrderBy(t => t.d).ThenBy(t => t.s.Key, StringComparer.Ordinal))
        {
            if (!(s.d <= p.DrawReach)) { TooFar++; continue; }
            if (kept.Count >= Math.Max(0, p.MaxRopes)) { Capped++; continue; }
            kept.Add(s.s);
        }
        // de-duplicate keys (an API key equal to a rule key: the rule's wins, it came first)
        var seen = new HashSet<string>(StringComparer.Ordinal);
        kept.RemoveAll(s => !seen.Add(s.Key));

        anchors = kept.SelectMany(s => new[] { s.A.Character, s.B.Character }).Where(c => c >= 0).Distinct().ToList();
        return kept;
    }

    static float D(Vector3 a, Vector3 b)
    {
        float d = Vector3.Distance(a, b);
        return float.IsFinite(d) ? d : float.MaxValue;
    }

    /// <summary>The tuning a spec's rope is stepped with: chains heavier and stiffer looking, more links the longer.</summary>
    public static RopeParams ParamsFor(RopeSpec s)
    {
        float len = float.IsFinite(s.Length) ? Math.Clamp(s.Length, 0.5f, 400f) : 15f;
        int links = Math.Clamp((int)MathF.Round(len / (s.Kind == RopeKind.Chain ? 1.2f : 1.5f)), 4, 24);
        return new RopeParams
        {
            Length = len, Links = links, Drag = s.Kind == RopeKind.Chain ? 1.6f : 1.2f, Radius = Math.Max(s.Thickness, 0.05f),
            MaxLength = Math.Max(len * 4f, len + 40f), ReelRate = 15f, Iterations = 10,
        }.Sane();
    }
}
