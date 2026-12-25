using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace TownCrier.Client;

// b11: tiny stopwatch around our busiest hooks, so we can SEE whether any of them ever cost frame time.
// Logs only slow calls (2 ms or more, max 25 per raid) plus one summary line per hook when the next raid starts.
internal sealed class HookStat
{
    public readonly string Name;
    public long Calls;
    public double TotalMs;
    public double MaxMs;
    public int SlowLogged;

    public HookStat(string name) { Name = name; }

    public long Start() => Plugin.SlowHookLog.Value ? Stopwatch.GetTimestamp() : 0;

    public void Stop(long t0)
    {
        if (t0 == 0) return;
        var ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        Calls++;
        TotalMs += ms;
        if (ms > MaxMs) MaxMs = ms;
        if (ms >= 2.0 && SlowLogged < 25)
        {
            SlowLogged++;
            Plugin.Logger.LogInfo($"[perf] {Name} took {ms:0.0} ms (raid {RaidState.RaidSeconds:0}s)");
        }
    }

    public void Reset() { Calls = 0; TotalMs = 0; MaxMs = 0; SlowLogged = 0; }
}

internal static class Perf
{
    public static readonly HookStat ItemEventAll = new("item-event (every player, bots too)");
    public static readonly HookStat LootAdd = new("loot-add (you)");

    private static readonly HookStat[] All = { ItemEventAll, LootAdd };

    public static void LogSummaryAndReset()
    {
        try
        {
            foreach (var s in All)
            {
                if (s.Calls > 0)
                    Plugin.Logger.LogInfo($"[perf] last raid, {s.Name}: {s.Calls} calls, {s.TotalMs:0.0} ms total, {s.TotalMs / s.Calls:0.000} ms average, worst {s.MaxMs:0.0} ms");
                s.Reset();
            }
        }
        catch { }
    }
}
