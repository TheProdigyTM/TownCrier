using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using SPTushonka.Common.Http;

namespace TownCrier.Client;

// sends one event to the server half (/client/towncrier/event) using SPT's own request helper,
// which supplies the server address and the signed-in session (needed now that SPT AUTH is on).
internal static class EventSender
{
    // Must match the server's RaidEventType order: Death, Extract, RunThrough, Loot, Quest, BossKill, LevelUp, Achievement
    public const int Death = 0, Extract = 1, RunThrough = 2, Loot = 3, Quest = 4, BossKill = 5, LevelUp = 6, Achievement = 7;

    private static bool LatinNamesOn() { try { return Plugin.LatinNames.Value; } catch { return false; } }

    public static void Send(int type, string player, int level, string mapId, double raidSeconds, Dictionary<string, string>? fields = null)
    {
        if (!Plugin.Enabled.Value) return;
        if (LatinNamesOn() && !string.IsNullOrWhiteSpace(player)) player = Loc.Readable(player);
        var payload = new Dictionary<string, object?>
        {
            ["type"] = type,
            ["player"] = string.IsNullOrWhiteSpace(player) ? "Unknown" : player,
            ["level"] = level,
            ["map"] = string.IsNullOrWhiteSpace(mapId) ? "Unknown" : mapId,
            ["raidTimeSeconds"] = raidSeconds,
            ["fields"] = fields ?? new Dictionary<string, string>(),
        };
        var json = JsonSerializer.Serialize(payload);

        // Background thread: only our own plain C# data is touched here, no game objects.
        _ = Task.Run(() =>
        {
            try
            {
                var reply = RequestHandler.PostJson("/client/towncrier/event", json);
                Plugin.Logger.LogInfo($"[send] event type={type} sent, server replied: {(reply == null ? "(null)" : reply.Length > 120 ? reply.Substring(0, 120) : reply)}");
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogWarning($"[send] event type={type} failed: {ex.Message}");
            }
        });
    }
}
