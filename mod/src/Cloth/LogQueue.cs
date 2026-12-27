// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// LEAF's log lines, written by a thread of their own (2026-12-21, a player's log: the game stood still 0.4-0.9 s every 5 s, and each LEAF line
// cost about 80 ms). Meitou flushes log.txt to the disk after every line on a background thread; the next write to the same file waits for that
// flush. On a slow disk the 5 s report's 7-8 lines waited 7-8 flushes on the render thread, and a single rule line one flush on a pose worker.
// Here a line is only queued. The writer hands everything that waits to the game's log in one write (one flush), in order.
using System.Collections.Concurrent;
using System.Text;

namespace PZA.LEAF.Meitou.Cloth;

public sealed class LogQueue
{
    /// <summary>Most characters handed over in one write.</summary>
    public const int MaxBatch = 32 * 1024;

    readonly ConcurrentQueue<string> _lines = new();
    readonly AutoResetEvent _wake = new(false);
    readonly object _write = new();
    readonly Action<string> _sink;
    readonly string _next;
    volatile bool _direct;

    /// <param name="sink">The game's log (adds its own prefix to a call's first line and a line end after the last).</param>
    /// <param name="modId">For the prefix of a batch's later lines, the same as the game's.</param>
    public LogQueue(Action<string> sink, string modId)
    {
        _sink = sink;
        _next = Environment.NewLine + "mod       " + modId + ": ";
        new Thread(Run) { IsBackground = true, Name = "LEAF log" }.Start();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Close();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => Close();
    }

    public void Add(string line)
    {
        _lines.Enqueue(line);
        if (_direct) Drain(); else _wake.Set();
    }

    /// <summary>Writes what waits, on the calling thread (the game is ending); later lines are written at once.</summary>
    public void Close() { _direct = true; Drain(); }

    void Run()
    {
        while (!_direct) { _wake.WaitOne(); Drain(); }
    }

    void Drain()
    {
        lock (_write)
        {
            var sb = new StringBuilder();
            while (_lines.TryDequeue(out var line))
            {
                if (sb.Length > 0) sb.Append(_next);
                sb.Append(line);
                if (sb.Length >= MaxBatch) Write(sb);
            }
            Write(sb);
        }
    }

    void Write(StringBuilder sb)
    {
        if (sb.Length == 0) return;
        try { _sink(sb.ToString()); } catch { /* the game's log is closed: nothing left to tell */ }
        sb.Clear();
    }
}
