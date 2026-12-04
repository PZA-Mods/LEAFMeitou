// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// Counters that cannot go wrong (2026-12-04, LEAF on Meitou 0.6.3; the user: "part of the fix was making sure those dumb ass numbers get
// destroyed properly and not able to get that crazy"). Crash analysis by TheIvoryDisaster: the 5 s lines and HostTick summed native
// counters of every driver every frame, through raw handles that the GC finalizer could free underneath them (a use-after-free: the
// crash, and the negative / billion counters in the logs).
//   Now each owner (a cloth driver, a chest or glute spring) keeps an Entry: its native counters are copied into managed memory by the
//   owner's own step, under its own lock, while its handle is held for that call. The 5 s lines read only these managed copies.
//   Accept turns a copy into a running contribution that never goes down: a field that fell, is not finite, or jumped past its bound for
//   the time since the last look is an ANOMALY (one log line naming the owner and field, counted in anomalies=N) and adds nothing.
//   Retire folds an owner's contribution into the retired totals exactly once (on dispose, or by its finalizer as a backstop), so totals =
//   retired + the live owners' contributions, and a driver going away never makes a total fall.
using System.Diagnostics;

namespace PZA.LEAF.Meitou.Cloth;

public sealed class CounterLedger
{
    public readonly string Kind;
    public readonly string[] Fields;
    readonly double[] _perSecond;      // each field's bound per second of real time (steps: a frame rate no game reaches)
    readonly long[] _retired;
    readonly object _lock = new();
    long _anomalies;
    static readonly Stopwatch s_clock = Stopwatch.StartNew();
    /// <summary>The clock Accept measures bounds against (seconds; the fuzz sets its own).</summary>
    public Func<double> Now = () => s_clock.Elapsed.TotalSeconds;
    /// <summary>Where an anomaly line goes (Leaf.LogRule in the game, a list in the fuzz).</summary>
    public Action<string, string> Log = (key, line) => Leaf.LogRule(key, line);

    public long Anomalies => Interlocked.Read(ref _anomalies);

    /// <param name="perSecond">Per field: the most it can grow in one second of real time (with slack: Accept also allows one second).</param>
    public CounterLedger(string kind, string[] fields, double[] perSecond)
    {
        if (fields.Length != perSecond.Length || fields.Length == 0) throw new ArgumentException("one bound per field");
        Kind = kind; Fields = fields; _perSecond = perSecond; _retired = new long[fields.Length];
    }

    /// <summary>One owner's book. Snap: the owner's last native copy; Seen: the copy last accepted; Contrib: what it has added.</summary>
    public sealed class Entry
    {
        public readonly string Id;
        internal readonly long[] Snap, Seen, Contrib;
        internal double SeenAt;
        internal bool Retired, Primed;
        public bool IsRetired { get { lock (this) return Retired; } }
        internal Entry(string id, int n, double now) { Id = id; Snap = new long[n]; Seen = new long[n]; Contrib = new long[n]; SeenAt = now; }
    }

    public Entry Open(string id) => new(id, Fields.Length, Now());

    /// <summary>The owner's step thread, after its native call, with the values in the ledger's field order. No allocation.</summary>
    public void Update(Entry e, ReadOnlySpan<long> values)
    {
        lock (e)
        {
            if (e.Retired) return;
            int n = Math.Min(values.Length, e.Snap.Length);
            for (int i = 0; i < n; i++) e.Snap[i] = values[i];
            if (!e.Primed) { e.Primed = true; for (int i = 0; i < n; i++) e.Seen[i] = 0; }
        }
    }

    /// <summary>Takes an owner's new values into its contribution (sanitised). Called by Totals and by Retire.</summary>
    void Accept(Entry e, double now)
    {
        double dt = Math.Max(0, now - e.SeenAt) + 1.0;   // one second of slack: a burst right after a look is fine
        for (int i = 0; i < e.Snap.Length; i++)
        {
            long d = e.Snap[i] - e.Seen[i];
            if (d == 0) continue;
            double bound = _perSecond[i] * dt;
            if (d < 0 || d > bound)
            {
                Interlocked.Increment(ref _anomalies);
                Log($"counter anomaly {Kind} {e.Id} {Fields[i]}",
                    $"LEAF counter anomaly: {Kind} '{e.Id}' {Fields[i]} went {e.Seen[i]} -> {e.Snap[i]} ({(d < 0 ? "backwards" : $"more than {bound:0} in {dt:0.#} s")}): not counted");
            }
            else e.Contrib[i] += d;
            e.Seen[i] = e.Snap[i];   // re-based either way: a bad value is never added, the next good step counts from here
        }
        e.SeenAt = now;
    }

    /// <summary>The owner leaves (disposed, or finalized): its last values are accepted and folded into the retired totals, exactly once.</summary>
    public void Retire(Entry e)
    {
        lock (_lock)   // the ledger first, then the entry (Totals takes them in the same order): a total never counts an owner twice
            lock (e)
            {
                if (e.Retired) return;
                Accept(e, Now());
                e.Retired = true;
                for (int i = 0; i < _retired.Length; i++) _retired[i] += e.Contrib[i];
            }
    }

    /// <summary>Totals for the 5 s line: the retired owners' plus each live owner's accepted contribution, as one snapshot. Never falls,
    /// never reads native memory.</summary>
    public long[] Totals(IEnumerable<Entry> live)
    {
        var t = new long[Fields.Length];
        double now = Now();
        var list = live.ToList();
        lock (_lock)
        {
            foreach (var e in list)
                lock (e)
                {
                    if (e.Retired) continue;   // already in the retired totals
                    Accept(e, now);
                    for (int i = 0; i < t.Length; i++) t[i] += e.Contrib[i];
                }
            for (int i = 0; i < t.Length; i++) t[i] += _retired[i];
        }
        return t;
    }
}
