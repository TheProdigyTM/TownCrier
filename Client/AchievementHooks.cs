using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace TownCrier.Client;

// achievements -> Achievement event (posts only when IsDone, once per achievement per session).
internal sealed class AchievementPatch : ModulePatch
{
    private static readonly System.Collections.Generic.HashSet<string> Seen = new();
    private static int _logged;

    protected override MethodBase GetTargetMethod()
    {
        var type = AccessTools.AllTypes().FirstOrDefault(t => t.Name == "AchievementsController");
        if (type == null) { Plugin.Logger.LogWarning("[ach] type not found: AchievementsController"); return null!; }
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var chain = new System.Collections.Generic.List<Type>();
        for (var t = type; t != null && t != typeof(object); t = t.BaseType) chain.Add(t);
        var pick = chain.SelectMany(t => t.GetMethods(F)).FirstOrDefault(m => m.Name == "OnConditionalStatusChangedEvent" && m.GetParameters().Length >= 1 && m.GetParameters()[0].ParameterType.Name == "Achievement");
        if (pick == null)
        {
            var similar = chain.SelectMany(t => t.GetMethods(F).Select(m => $"{t.Name}.{m.Name}({string.Join(",", m.GetParameters().Select(x => x.ParameterType.Name))})"))
                               .Where(n => n.IndexOf("Status", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Finish", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Unlock", StringComparison.OrdinalIgnoreCase) >= 0).Distinct().ToList();
            Plugin.Logger.LogWarning($"[ach] OnConditionalStatusChangedEvent(Achievement, ...) not found. Similar: " + (similar.Count == 0 ? "(none)" : string.Join(" | ", similar)));
            return null!;
        }
        Plugin.Logger.LogInfo($"[ach] target: {pick.DeclaringType?.FullName}.{pick}");
        return pick;
    }

    [PatchPostfix]
    public static void Postfix(object __instance, object[] __args)
    {
        try
        {
            if (_logged > 60) return; // safety: never flood the log
            var a = __args.Length > 0 ? __args[0] : null;
            if (a == null) return;
            var id = RaidState.Get(a, "Id")?.ToString() ?? "?";
            var done = a.GetType().GetMethod("IsDone", Type.EmptyTypes)?.Invoke(a, null)?.ToString() ?? "?";
            var template = RaidState.Get(a, "Template");
            var title = RaidState.Get(template, "Title")?.ToString() ?? "?";
            var rarity = RaidState.Get(template, "Rarity")?.ToString() ?? "?";
            var fresh = !Seen.Contains(id); // only mark as sent below, the game fires done=False first, then done=True
            _logged++;
            Plugin.Logger.LogInfo($"[ach] status change: id={id} title='{title}' rarity={rarity} done={done} firstSeenThisSession={fresh} notify={(__args.Length > 1 ? __args[1] : "?")}");
            if (!string.Equals(done, "True", StringComparison.OrdinalIgnoreCase) || !fresh) return;
            Seen.Add(id);

            // who unlocked it: the controller's own profile if it has one, else the last local player we saw
            var info = RaidState.Get(RaidState.Get(__instance, "Profile"), "Info");
            var nick = RaidState.Get(info, "Nickname")?.ToString();
            int.TryParse(RaidState.Get(info, "Level")?.ToString(), out var lvl);
            if (string.IsNullOrWhiteSpace(nick)) { nick = RaidState.LastName; lvl = RaidState.LastLevel; }
            if (string.IsNullOrWhiteSpace(nick)) { Plugin.Logger.LogWarning("[ach] could not resolve local player yet, nothing sent."); return; }

            var map = RaidState.InRaid ? RaidState.MapId : "Hideout / Stash";
            Plugin.Logger.LogInfo($"[ach] sending Achievement event: player={nick} level={lvl} title='{title}' rarity={rarity}");
            EventSender.Send(EventSender.Achievement, nick!, lvl, map, 0, new System.Collections.Generic.Dictionary<string, string> { ["Achievement"] = title, ["Rarity"] = rarity });
        }
        catch (Exception ex) { try { Plugin.Logger.LogWarning($"[ach] details failed: {ex.Message}"); } catch { } }
    }
}
