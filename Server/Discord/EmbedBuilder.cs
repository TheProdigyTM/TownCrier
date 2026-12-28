using System.Globalization;
using TownCrier.Server.Events;
using TownCrier.Server.Utils;

namespace TownCrier.Server.Discord;

public static class EmbedBuilder
{
    private static readonly HashSet<string> HiddenFieldKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "ValueRaw",
        "ItemColorHex",
        "ItemColorDec",
        "QuestId",
    };

    public static DiscordEmbed Build(RaidEvent e)
    {
        var (title, color) = e.Type switch
        {
            RaidEventType.Death => ("☠ Operator Down", 0xD32F2F),
            RaidEventType.Extract => ("✅ Successful Extraction", 0x43A047),
            RaidEventType.RunThrough => ("🏃 Run Through", 0xFF9800),
            RaidEventType.Loot => ("💎 Rare Loot Found", 0x8E44AD),
            RaidEventType.Quest => ("📋 Quest Complete", 0x1976D2),
            RaidEventType.BossKill => ("👑 Boss Eliminated", 0xF9A825),
            RaidEventType.LevelUp => ("⬆ Level Up", 0x00897B),
            RaidEventType.Achievement => ("🏆 Achievement Unlocked", 0xFFD700),
            _ => ("Raid Event", 0x607D8B)
        };

        if (e.Type == RaidEventType.Loot && TryResolveLootColor(e.Fields, out var customColor))
        {
            color = customColor;
        }

        var embed = new DiscordEmbed { Title = title, Color = color };
        embed.Fields.Add(new() { Name = "Player", Value = e.Player });
        if (e.Level > 0) embed.Fields.Add(new() { Name = "Level", Value = e.Level.ToString() });
        var mapName = MapNames.Resolve(e.Map);
        if (!string.IsNullOrWhiteSpace(mapName) && mapName != "Unknown") embed.Fields.Add(new() { Name = "Map", Value = mapName });
        if (e.RaidTimeSeconds > 0) embed.Fields.Add(new() { Name = "Raid Time", Value = TimeSpan.FromSeconds(e.RaidTimeSeconds).ToString(@"mm\:ss") });

        foreach (var field in e.Fields)
        {
            if (!HiddenFieldKeys.Contains(field.Key))
            {
                embed.Fields.Add(new() { Name = field.Key, Value = field.Value });
            }
        }

        return embed;
    }

    private static bool TryResolveLootColor(IDictionary<string, string>? fields, out int color)
    {
        color = 0;
        if (fields == null) return false;

        if (fields.TryGetValue("ItemColorDec", out var decStr) &&
            uint.TryParse(decStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedDec))
        {
            color = (int)(parsedDec & 0xFFFFFF);
            return true;
        }

        if (fields.TryGetValue("ItemColorHex", out var hexStr))
        {
            var trimmed = hexStr.Trim().TrimStart('#');
            if (trimmed.Length >= 6)
            {
                trimmed = trimmed[..6];
                if (uint.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsedHex))
                {
                    color = (int)(parsedHex & 0xFFFFFF);
                    return true;
                }
            }
        }

        return false;
    }
}
