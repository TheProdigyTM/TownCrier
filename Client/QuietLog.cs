using System;
using BepInEx.Logging;

namespace TownCrier.Client;

// Keeps the BepInEx log tidy: the chatty diagnostic lines only show when Diagnostics > VerboseLog is on.
// Warnings and the [perf] lines always show.
internal sealed class QuietLog
{
    private readonly ManualLogSource _src;
    public QuietLog(ManualLogSource src) { _src = src; }

    public void LogInfo(string message)
    {
        if (Plugin.VerboseLog?.Value == true || message.StartsWith("[perf]", StringComparison.Ordinal))
            _src.LogInfo(message);
    }

    public void LogWarning(string message) => _src.LogWarning(message);
}
