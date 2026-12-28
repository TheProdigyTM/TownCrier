using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using SPTushonka.Common.Http;

namespace TownCrier.Client;

[BepInPlugin(Guid, Name, Version)]
[BepInDependency("com.sptushonka.core")]
public sealed class Plugin : BasePlugin
{
    public const string Guid = "com.theprodigalgoob.towncrier";
    public const string Name = "Town Crier Client";
    public const string Version = "1.0.2";

    internal static QuietLog Logger = null!;
    internal static ConfigEntry<bool> Enabled = null!;
    internal static ConfigEntry<string> ServerUrl = null!;
    internal static ConfigEntry<bool> LootEvents = null!;
    internal static ConfigEntry<bool> SlowHookLog = null!;
    internal static ConfigEntry<bool> VerboseLog = null!;
    internal static ConfigEntry<bool> BossKillEvents = null!;
    internal static ConfigEntry<bool> QuestEvents = null!;
    internal static ConfigEntry<bool> LevelUpEvents = null!;
    internal static ConfigEntry<bool> AchievementEvents = null!;
    internal static ConfigEntry<bool> LatinNames = null!;

    public override void Load()
    {
        Enabled = Config.Bind("General", "Enabled", true, "Enable client-side Discord raid event reporting.");
        ServerUrl = Config.Bind("General", "ServerUrl", "", "Optional override for SPT server URL. Leave blank to auto-detect the connected SPT/Fika server.");
        VerboseLog = Config.Bind("Diagnostics", "VerboseLog", false, "Print the detailed hook and debugging lines to the BepInEx log. Leave off unless you are chasing a problem.");
        Logger = new QuietLog(Log);
        SlowHookLog = Config.Bind("Diagnostics", "SlowHookLog", true, "Log how long this mod's hooks take: slow ones (2 ms or more) plus a short summary at the start of each raid. Safe to turn off.");
        LootEvents = Config.Bind("Events", "Loot", true, "Report picked-up loot. The server config sets the minimum value.");
        BossKillEvents = Config.Bind("Events", "BossKills", true, "Report boss kills.");
        QuestEvents = Config.Bind("Events", "Quests", true, "Report completed quests.");
        LevelUpEvents = Config.Bind("Events", "LevelUps", true, "Report level-ups.");
        AchievementEvents = Config.Bind("Events", "Achievements", true, "Report achievement unlocks.");

        LatinNames = Config.Bind("Names", "LatinNames", true, "Show Russian (Cyrillic) player names in Latin letters in Discord, for example a scav name like Danila Robokop. Turn off to post the names exactly as the game has them.");

        Log.LogInfo($"{Name} {Version} loaded. Reporting raid events to your server.");
        if (Enabled.Value) RaidHooks.Install();
    }
}
