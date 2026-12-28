using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace TownCrier.Client;

// quest completion -> Quest event.
// Finds QuestControllerClientBackend.FinishQuest(Quest, bool) by name; if the shape is not what we expect it logs and patches nothing.
internal sealed class QuestFinishPatch : ModulePatch
{
    private static string _lastQuest = "";
    private static long _lastTick;

    protected override MethodBase GetTargetMethod()
    {
        var type = AccessTools.AllTypes().FirstOrDefault(t => t.Name == "QuestControllerClientBackend");
        if (type == null) { Plugin.Logger.LogWarning("[quest] type not found: QuestControllerClientBackend"); return null!; }
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        // walk this class and its parents
        var chain = new System.Collections.Generic.List<Type>();
        for (var t = type; t != null && t != typeof(object); t = t.BaseType) chain.Add(t);
        var finds = chain.SelectMany(t => t.GetMethods(F)).Where(m => m.Name == "FinishQuest").ToList();
        var pick = finds.FirstOrDefault(m => m.GetParameters().Length >= 1 && m.GetParameters()[0].ParameterType.Name == "Quest");
        if (pick == null)
        {
            var similar = chain.SelectMany(t => t.GetMethods(F).Select(m => $"{t.Name}.{m.Name}({string.Join(",", m.GetParameters().Select(x => x.ParameterType.Name))})"))
                               .Where(n => n.IndexOf("Finish", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Complet", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Success", StringComparison.OrdinalIgnoreCase) >= 0)
                               .Distinct().ToList();
            Plugin.Logger.LogWarning($"[quest] no FinishQuest(Quest, ...) found in {string.Join(" > ", chain.Select(t => t.Name))}. Similar methods: " + (similar.Count == 0 ? "(none)" : string.Join(" | ", similar)));
            return null!;
        }
        Plugin.Logger.LogInfo($"[quest] target: {pick.DeclaringType?.FullName}.{pick}");
        return pick;
    }

    [PatchPostfix]
    public static void Postfix(object __instance, object[] __args)
    {
        try
        {
            var quest = __args.Length > 0 ? __args[0] : null;
            if (quest == null) return;
            var template = RaidState.Get(quest, "Template");
            // The template's Name can come back as an empty string (not null), which used to post a blank quest.
            // Fall back to the quest id and send the id along; the server turns it into the real quest name.
            var questId = RaidState.Get(quest, "Id")?.ToString() ?? "";
            var rawName = RaidState.Get(template, "Name")?.ToString();
            var name = !string.IsNullOrWhiteSpace(rawName) ? rawName! : (!string.IsNullOrWhiteSpace(questId) ? questId : "?");
            var traderId = RaidState.Get(template, "TraderId")?.ToString() ?? "?";

            // safety: same quest twice within 5s = ignore
            if (name == _lastQuest && Environment.TickCount64 - _lastTick < 5000) return;
            _lastQuest = name; _lastTick = Environment.TickCount64;

            Plugin.Logger.LogInfo($"[quest] FINISHED: quest='{name}' traderId={traderId}");
            // Credit fix: the quest controller belongs to the LOCAL player, so its Profile is who finished the quest.
            var info = RaidState.Get(RaidState.Get(__instance, "Profile"), "Info");
            var nick = RaidState.Get(info, "Nickname")?.ToString();
            int.TryParse(RaidState.Get(info, "Level")?.ToString(), out var lvl);
            if (string.IsNullOrWhiteSpace(nick)) { Plugin.Logger.LogWarning("[quest] could not resolve local player, nothing sent."); return; }

            var map = RaidState.InRaid ? RaidState.MapId : "Hideout / Stash";
            var fields = new System.Collections.Generic.Dictionary<string, string> { ["Quest"] = name, ["QuestId"] = questId, ["Trader"] = LocalPlayer.TraderName(traderId) };
            Plugin.Logger.LogInfo($"[quest] sending Quest event: player={nick} level={lvl} map={map} quest='{name}' trader={fields["Trader"]}");
            EventSender.Send(EventSender.Quest, nick!, lvl, map, 0, fields);
            RaidState.NoteLevel(nick, lvl, map);
        }
        catch (Exception ex) { try { Plugin.Logger.LogWarning($"[quest] details failed: {ex.Message}"); } catch { } }
    }
}

// Finds the ACTIVE LOCAL player (the credit fix from 4.1). Discovery only for now: logs what each route returns.
internal static class LocalPlayer
{
    private static readonly System.Collections.Generic.Dictionary<string, string> Traders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["54cb50c76803fa8b248b4571"] = "Prapor", ["54cb57776803fa99248b456e"] = "Therapist", ["579dc571d53a0658a154fbec"] = "Fence",
        ["58330581ace78e27b8b10cee"] = "Skier", ["5935c25fb3acc3127c3d8cd9"] = "Peacekeeper", ["5a7c2eca46aef81a7ca2145d"] = "Mechanic",
        ["5ac3b934156ae10c4430e83c"] = "Ragman", ["5c0647fdd443bc2504c2d371"] = "Jaeger", ["638f541a29ffd1183d187f57"] = "Lightkeeper",
        ["656f0f98d80a697f855d34b1"] = "BTR Driver", ["6617beeaa9cfa777ca915b7c"] = "Ref",
    };

    public static string TraderName(string? id) => !string.IsNullOrWhiteSpace(id) && Traders.TryGetValue(id!, out var n) ? n : (string.IsNullOrWhiteSpace(id) ? "Unknown" : id!);

    public static void LogDiscovery(object? controller)
    {
        // Route 1: in a raid, GameWorld.MainPlayer.Profile.Info
        try
        {
            var gw = AccessTools.TypeByName("EFT.GameWorld");
            var single = AccessTools.AllTypes().FirstOrDefault(t => t.Name == "Singleton`1" && t.Namespace == "Comfort.Common");
            if (gw != null && single != null)
            {
                var inst = single.MakeGenericType(gw).GetProperty("Instance")?.GetValue(null);
                var main = RaidState.Get(inst, "MainPlayer");
                var info = RaidState.Get(RaidState.Get(main, "Profile"), "Info");
                Plugin.Logger.LogInfo($"[quest] route1 (GameWorld.MainPlayer): inRaid={(inst != null)} name={RaidState.Get(info, "Nickname") ?? "null"} level={RaidState.Get(info, "Level") ?? "null"}");
            }
            else Plugin.Logger.LogInfo($"[quest] route1: GameWorld={(gw != null)} Singleton={(single != null)}");
        }
        catch (Exception ex) { Plugin.Logger.LogInfo($"[quest] route1 failed: {ex.Message}"); }

        // Route 2: members of the quest controller that look like a profile
        try
        {
            if (controller != null)
            {
                var t = controller.GetType();
                var names = t.GetProperties().Select(p => p.Name).Concat(t.GetFields().Select(f => f.Name))
                             .Where(n => n.IndexOf("rofile", StringComparison.OrdinalIgnoreCase) >= 0).Distinct().ToList();
                Plugin.Logger.LogInfo($"[quest] route2 controller members with 'profile': {(names.Count == 0 ? "(none)" : string.Join(", ", names))}");
                foreach (var n in names.Take(3))
                {
                    var prof = RaidState.Get(controller, n);
                    var info = RaidState.Get(prof, "Info");
                    Plugin.Logger.LogInfo($"[quest] route2 {n}: name={RaidState.Get(info, "Nickname") ?? "null"} level={RaidState.Get(info, "Level") ?? "null"}");
                }
            }
        }
        catch (Exception ex) { Plugin.Logger.LogInfo($"[quest] route2 failed: {ex.Message}"); }
    }
}
