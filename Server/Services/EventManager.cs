using System.Globalization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Services.Locales;
using TownCrier.Server.Discord;
using TownCrier.Server.Events;
using TownCrier.Server.Utils;

namespace TownCrier.Server.Services;

[Injectable(InjectionType.Singleton)]
public sealed class EventManager(DiscordWebhookService discord, ConfigService config, Log log, LocaleService localeService)
{
    private static bool LooksLikeId(string? text) =>
        text is { Length: 24 } && text.All(Uri.IsHexDigit);

    /// <summary>A quest the client could not name arrives as blank or as its id. Look the real name up in the
    /// game's English text: key "&lt;quest id&gt; name".</summary>
    private void FillQuestName(RaidEvent e)
    {
        try
        {
            e.Fields.TryGetValue("Quest", out var name);
            if (!string.IsNullOrWhiteSpace(name) && !LooksLikeId(name)) return;

            var id = e.Fields.TryGetValue("QuestId", out var sent) && !string.IsNullOrWhiteSpace(sent) ? sent : name;
            if (string.IsNullOrWhiteSpace(id)) return;

            var locale = localeService.GetLocaleDb();
            if (locale.TryGetValue(id + " name", out var localized) && !string.IsNullOrWhiteSpace(localized))
                e.Fields["Quest"] = localized;
        }
        catch (Exception ex) { log.Error("Could not look up the quest name.", ex); }
    }

    public void Publish(RaidEvent eventData)
    {
        try
        {
            if (eventData.Type == RaidEventType.Quest) FillQuestName(eventData);
            log.Debug($"Publish called: type={eventData.Type}, player={eventData.Player}, map={eventData.Map}, raidTime={eventData.RaidTimeSeconds}s");
            if (eventData.Type == RaidEventType.Loot)
            {
                long amount = 0;
                if (eventData.Fields.TryGetValue("ValueRaw", out var raw) && long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                    amount = parsed;
                else if (eventData.Fields.TryGetValue("Value", out var value) && long.TryParse(value.Replace("₽", "").Replace(",", "").Replace("k", "").Replace("M", "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                    amount = parsed;
                if (!config.Local.Webhooks.Any(destination => config.Get(destination).Settings.Loot.MinimumValue <= amount))
                {
                    log.Debug($"Loot event dropped: value {amount} below all configured minimums");
                    return;
                }
            }
            var enqueued = discord.Enqueue(eventData);
            log.Debug($"Enqueue result: {enqueued} (queue had {config.Local.Webhooks.Count} webhooks)");
        }
        catch (Exception ex) { log.Error("Could not queue raid event.", ex); }
    }
}
