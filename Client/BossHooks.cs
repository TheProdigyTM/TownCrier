using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace TownCrier.Client;

// boss kills + details (weapon, body part, headshot, distance, raid time); remembers who killed the local player for the Death embed.
// (7a base:) boss kills. Hooks EFT.Player.OnBeenKilledByAggressor (runs on the VICTIM when something kills it).
// If the victim is a boss and the killer is the local player, send a BossKill event.
// Also logs the first 25 kills (role + who killed) so we can see real role names even without a boss.
internal sealed class BossKillPatch : ModulePatch
{
    private static readonly HashSet<string> Sent = new();
    private static int _logged;

    private static readonly Dictionary<string, string> Bosses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bossBully"] = "Reshala", ["bossKilla"] = "Killa", ["bossGluhar"] = "Glukhar", ["bossSanitar"] = "Sanitar",
        ["bossTagilla"] = "Tagilla", ["bossTagillaAgro"] = "Tagilla", ["bossKnight"] = "Knight", ["bossKojaniy"] = "Shturman",
        ["bossZryachiy"] = "Zryachiy", ["bossBoar"] = "Kaban", ["bossKolontay"] = "Kollontay", ["bossPartisan"] = "Partisan",
        ["sectantPriest"] = "Cultist Priest",
        ["gifter"] = "Santa",
    };

    protected override MethodBase GetTargetMethod()
    {
        var type = AccessTools.AllTypes().FirstOrDefault(t => t.FullName == "EFT.Player");
        if (type == null) { Plugin.Logger.LogWarning("[boss] type not found: EFT.Player"); return null!; }
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var all = type.GetMethods(F);
        var pick = all.FirstOrDefault(m => m.Name == "OnBeenKilledByAggressor");
        if (pick == null)
        {
            var similar = all.Where(m => m.Name.IndexOf("Kill", StringComparison.OrdinalIgnoreCase) >= 0 || m.Name.IndexOf("OnDead", StringComparison.OrdinalIgnoreCase) >= 0)
                             .Select(m => $"{m.Name}({string.Join(",", m.GetParameters().Select(x => x.ParameterType.Name))})").Distinct().ToList();
            Plugin.Logger.LogWarning("[boss] OnBeenKilledByAggressor not found. Similar: " + (similar.Count == 0 ? "(none)" : string.Join(" | ", similar)));
            return null!;
        }
        Plugin.Logger.LogInfo($"[boss] target: {pick.DeclaringType?.FullName}.{pick}");
        return pick;
    }

    [PatchPostfix]
    public static void Postfix(object __instance, object[] __args)
    {
        try
        {
            var killer = __args.Length > 0 ? __args[0] : null;
            var victimInfo = RaidState.Get(RaidState.Get(__instance, "Profile"), "Info");
            var role = RaidState.Get(RaidState.Get(victimInfo, "Settings"), "Role")?.ToString() ?? "?";
            var victimIsMe = RaidState.IsMe(__instance);
            var killerIsMe = RaidState.IsMe(killer);
            if (_logged < 25) { _logged++; Plugin.Logger.LogInfo($"[boss] kill seen: role={role} victimIsMe={victimIsMe} killerIsMe={killerIsMe}"); }

            if (victimIsMe)
            {
                // remember the killer's name so the Death embed (posted from the result screen) can show it
                var kn = RaidState.Get(RaidState.Get(RaidState.Get(killer, "Profile"), "Info"), "Nickname")?.ToString();
                if (!string.IsNullOrWhiteSpace(kn)) { var kl = Loc.Readable(kn!); RaidState.LastKiller = killerIsMe ? "Self-inflicted" : kl; Plugin.Logger.LogInfo($"[boss] you were killed by: {kn} (shown as: {RaidState.LastKiller})"); }
                try { if (Ledger.Snapshotted) { RaidState.GearLostAtDeath = Ledger.SpawnKept(); Plugin.Logger.LogInfo($"[ledger] at death: gear carried {Ledger.Format(RaidState.GearLostAtDeath)}, found loot {Ledger.Format(Ledger.Found())}"); } } catch { }
                try { RaidState.LastKillFields = new Dictionary<string, string>(); AddDetails(RaidState.LastKillFields, killer, __instance, __args); Plugin.Logger.LogInfo("[boss] death details: " + string.Join(", ", RaidState.LastKillFields.Select(kv => kv.Key + "=" + kv.Value))); }
                catch (Exception ex) { Plugin.Logger.LogWarning($"[boss] death details failed: {ex.Message}"); }
                return;
            }
            if (!killerIsMe) return;
            if (!Bosses.TryGetValue(role, out var bossName)) return;

            var id = RaidState.Get(RaidState.Get(__instance, "Profile"), "Id")?.ToString() ?? role;
            if (!Sent.Add(id)) return;

            var kInfo = RaidState.Get(RaidState.Get(killer, "Profile"), "Info");
            var nick = RaidState.Get(kInfo, "Nickname")?.ToString();
            int.TryParse(RaidState.Get(kInfo, "Level")?.ToString(), out var lvl);
            if (string.IsNullOrWhiteSpace(nick)) { nick = RaidState.LastName; lvl = RaidState.LastLevel; }
            if (string.IsNullOrWhiteSpace(nick)) { Plugin.Logger.LogWarning("[boss] could not resolve local player, nothing sent."); return; }

            Plugin.Logger.LogInfo($"[boss] sending BossKill: player={nick} level={lvl} boss={bossName} role={role}");
            var fields = new Dictionary<string, string> { ["Boss"] = bossName };
            try
            {
                AddDetails(fields, killer, __instance, __args);
            }
            catch (Exception ex) { Plugin.Logger.LogWarning($"[boss] extra details failed: {ex.Message}"); }
            Plugin.Logger.LogInfo("[boss] fields: " + string.Join(", ", fields.Select(kv => kv.Key + "=" + kv.Value)));
            EventSender.Send(EventSender.BossKill, nick!, lvl, RaidState.MapId, RaidState.RaidSeconds, fields);
        }
        catch (Exception ex) { try { Plugin.Logger.LogWarning($"[boss] details failed: {ex.Message}"); } catch { } }
    }

    // Weapon / body part / headshot / distance for a kill (used for boss kills and for your own death).
    private static void AddDetails(Dictionary<string, string> fields, object? killer, object? victim, object[] args)
    {
        var dmg = args.Length > 1 ? args[1] : null;
        var weapon = RaidState.Get(dmg, "Weapon");
        var wname = WeaponName(weapon);
        if (!string.IsNullOrWhiteSpace(wname)) fields["Weapon"] = wname!;
        var part = args.Length > 2 ? args[2]?.ToString() : null;
        if (!string.IsNullOrWhiteSpace(part))
        {
            fields["Body Part"] = System.Text.RegularExpressions.Regex.Replace(part!, "(?<!^)([A-Z])", " $1");
            fields["Headshot"] = string.Equals(part, "Head", StringComparison.OrdinalIgnoreCase) ? "Yes" : "No";
        }
        var d = Distance(killer, victim);
        if (d >= 0) fields["Distance"] = $"{Math.Round(d)}m";
    }

    private static int _wlog;

    // Weapon display name: try the game's own localized-name methods, log what exists the first few times so we can adjust.
    private static string? WeaponName(object? weapon)
    {
        if (weapon == null) return null;
        var tpl = RaidState.Get(weapon, "Template");
        var id = (RaidState.Get(tpl, "_id") ?? RaidState.Get(weapon, "TemplateId"))?.ToString();
        // keys the game uses for item names; the first one that translates wins
        var keys = new System.Collections.Generic.List<string>();
        var nm = RaidState.Get(weapon, "Name")?.ToString(); if (!string.IsNullOrWhiteSpace(nm)) keys.Add(nm!);
        if (!string.IsNullOrWhiteSpace(id)) { keys.Add(id + " Name"); keys.Add(id + " ShortName"); }
        var sn = RaidState.Get(weapon, "ShortName")?.ToString(); if (!string.IsNullOrWhiteSpace(sn)) keys.Add(sn!);
        if (_wlog < 3) { _wlog++; Plugin.Logger.LogInfo($"[boss] weapon type={weapon.GetType().FullName} id={id ?? "?"} keys=[{string.Join(" | ", keys)}]"); }
        foreach (var k in keys)
        {
            var r = Loc.Localized(k);
            if (!string.IsNullOrWhiteSpace(r)) return r;
        }
        return RaidState.Get(tpl, "ShortName")?.ToString() ?? RaidState.Get(tpl, "Name")?.ToString() ?? nm;
    }

    // Straight-line distance in meters between killer and victim, or -1 if positions can not be read.
    private static double Distance(object? killer, object? victim)
    {
        try
        {
            var a = RaidState.Get(killer, "Position");
            var b = RaidState.Get(victim, "Position");
            if (a == null || b == null) return -1;
            double X(object o, string n) => Convert.ToDouble(RaidState.Get(o, n));
            var dx = X(a, "x") - X(b, "x"); var dy = X(a, "y") - X(b, "y"); var dz = X(a, "z") - X(b, "z");
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        catch { return -1; }
    }
}
