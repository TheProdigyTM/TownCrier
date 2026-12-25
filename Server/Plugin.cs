using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Utils;
using TownCrier.Server.Config;
using TownCrier.Server.Discord;
using TownCrier.Server.Patches;
using TownCrier.Server.Services;
using TownCrier.Server.Utils;
using Version = SemanticVersioning.Version;
using Range = SemanticVersioning.Range;

namespace TownCrier.Server;

public sealed record TownCrierMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.theprodigalgoob.towncrier";
    public string Name { get; init; } = "Town Crier: Raid Reports for Discord";
    public string Author { get; init; } = "TheProdigalGoob";
    public List<string> Contributors { get; init; } = ["ShaneeexD (original Discord Raid Feed)"];
    public Version Version { get; init; } = new("1.0.1");
    public Range SptVersion { get; init; } = new("~5.0.0");
    public bool HasPrepatcher { get; init; }
    public List<string> Incompatibilities { get; init; } = [];
    public Dictionary<string, Range> ModDependencies { get; init; } = [];
    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
}

[Injectable(TypePriority = OnLoadOrder.PostLoad + 1)]
public sealed class Plugin(
    ISptLogger<Plugin> logger, ModHelper modHelper, ConfigService config, DiscordWebhookService discord,
    RaidTracker raidTracker, EventManager events, Log log) : IOnLoad
{
    public async Task OnLoadAsync(CancellationToken cancellationToken)
    {
        var path = modHelper.GetAbsolutePathToModFolder(typeof(Plugin).Assembly);
        config.Initialise(path);
        if (!config.Local.Enabled) { logger.Warning("[TownCrier] Disabled in config.json."); return; }

        var deps = new DependenciesHolder(raidTracker, events, log);
        RaidStartPatch.Dependencies = deps;
        RaidEndPatch.Dependencies = deps;

        new RaidStartPatch().Enable();
        new RaidEndPatch().Enable();
        logger.Info("[TownCrier] Harmony patches enabled on MatchController.StartLocalRaidAsync and EndLocalRaidAsync.");

        discord.Start();
        await config.RefreshAsync(cancellationToken);
        _ = Task.Run(async () =>
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try { await Task.Delay(TimeSpan.FromMinutes(Math.Max(1, config.Local.RefreshIntervalMinutes)), cancellationToken); await config.RefreshAsync(cancellationToken); }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { logger.Warning($"[TownCrier] Remote refresh failed: {ex.Message}"); }
            }
        }, cancellationToken);
        logger.Info("[TownCrier] Loaded. Raid events are queued and posted to your Discord webhook.");
    }
}
