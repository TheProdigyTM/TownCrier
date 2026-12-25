using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace TownCrier.Client;

// raid START hook, built the official SPT 5.0 way (ModulePatch). LOG ONLY, sends nothing.
// Raid END is NOT hooked yet: GameWorld.OnDestroy is a tiny method the game shares with hundreds
// of others (SPT0003), so a patch on it fires nonstop. End will use a method with real logic.
internal static class RaidHooks
{
    public static void Install()
    {
        try { new RaidStartPatch().Enable(); }
        catch (Exception ex) { Plugin.Logger.LogWarning($"[hooks] could not enable RaidStartPatch: {ex.Message}"); }
        try { new RaidEndPatch().Enable(); }
        catch (Exception ex) { Plugin.Logger.LogWarning($"[hooks] could not enable RaidEndPatch: {ex.Message}"); }
        try { if (Plugin.AchievementEvents.Value) new AchievementPatch().Enable(); }
        catch (Exception ex) { Plugin.Logger.LogWarning($"[hooks] could not enable AchievementPatch: {ex.Message}"); }
        try { if (Plugin.QuestEvents.Value) new QuestFinishPatch().Enable(); }
        catch (Exception ex) { Plugin.Logger.LogWarning($"[hooks] could not enable QuestFinishPatch: {ex.Message}"); }
        try { if (Plugin.LootEvents.Value) new LootPatch2().Enable(); }
        catch (Exception ex) { Plugin.Logger.LogWarning($"[hooks] could not enable LootPatch2: {ex.Message}"); }
        try { if (Plugin.LootEvents.Value) new LootPatch().Enable(); }
        catch (Exception ex) { Plugin.Logger.LogWarning($"[hooks] could not enable LootPatch: {ex.Message}"); }
        try { if (Plugin.BossKillEvents.Value) new BossKillPatch().Enable(); }
        catch (Exception ex) { Plugin.Logger.LogWarning($"[hooks] could not enable BossKillPatch: {ex.Message}"); }
    }
}

// Remembers what we learned at raid start so the end hook (and later events) can use it.
internal static class RaidState
{
    public static int LastLevel;
    public static string LastName = "";

    // Called whenever we read the local player's level (quest finish, raid end). Posts a LevelUp when it goes up.
    public static void NoteLevel(string? name, int level, string mapId)
    {
        if (level <= 0 || string.IsNullOrWhiteSpace(name)) return;
        LastName = name!;
        if (!Plugin.LevelUpEvents.Value) { LastLevel = level; return; }
        if (LastLevel == 0 || level < LastLevel) { LastLevel = level; return; } // first sighting (or profile switch): just remember it
        if (level > LastLevel)
        {
            LastLevel = level;
            Plugin.Logger.LogInfo($"[level] level up detected: player={name} new level={level}");
            EventSender.Send(EventSender.LevelUp, name!, level, mapId, 0, new System.Collections.Generic.Dictionary<string, string>());
        }
    }

    public static bool InRaid;
    public static int VictimsAtStart;
    public static string LastKiller = "";
    public static double GearLostAtDeath = -1;
    public static System.Collections.Generic.Dictionary<string, string>? LastKillFields;
    public static long RaidStartTick;
    public static double RaidSeconds => InRaid && RaidStartTick > 0 ? (Environment.TickCount64 - RaidStartTick) / 1000.0 : 0;
    public static string MapId = "Unknown";
    public static string Map = "Unknown";

    private static readonly System.Collections.Generic.Dictionary<string, string> MapNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bigmap"] = "Customs", ["Woods"] = "Woods", ["Shoreline"] = "Shoreline", ["Interchange"] = "Interchange",
        ["RezervBase"] = "Reserve", ["laboratory"] = "The Lab", ["Lighthouse"] = "Lighthouse", ["TarkovStreets"] = "Streets of Tarkov",
        ["factory4_day"] = "Factory (Day)", ["factory4_night"] = "Factory (Night)", ["factory4"] = "Factory",
        ["Sandbox"] = "Ground Zero", ["Sandbox_high"] = "Ground Zero (High)", ["sandbox_start"] = "Ground Zero",
        ["Icebreaker"] = "Icebreaker", ["develop"] = "Develop",
    };

    public static string Friendly(string? id) => string.IsNullOrWhiteSpace(id) ? "Unknown" : (MapNames.TryGetValue(id, out var n) ? n : id!);

    // Reads a property or field by name. If a class hides a base property of the same name ("Template" on weapons),
    // plain GetProperty throws "Ambiguous match", so fall back to the most-derived declaration.
    // PERF (b11): the reflection lookup is done once per (type, name) and remembered, because this is called from hooks
    // that fire for every bot in the raid. Behaviour is unchanged: property value if not null, otherwise the field.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Type, string), Func<object, object?>> GetCache = new();

    public static object? Get(object? o, string name)
    {
        if (o == null) return null;
        var acc = GetCache.GetOrAdd((o.GetType(), name), static k => BuildAccessor(k.Item1, k.Item2));
        try { return acc(o); } catch { return null; }
    }

    private static Func<object, object?> BuildAccessor(Type t, string name)
    {
        PropertyInfo? p = null;
        try { p = t.GetProperty(name); }
        catch (AmbiguousMatchException)
        {
            try
            {
                var all = t.GetProperties(BindingFlags.Instance | BindingFlags.Public).Where(x => x.Name == name && x.GetIndexParameters().Length == 0).ToList();
                int Depth(Type? d) { int n = 0; for (var c = d; c != null; c = c.BaseType) n++; return n; }
                p = all.OrderByDescending(x => Depth(x.DeclaringType)).FirstOrDefault();
            }
            catch { }
        }
        catch { }
        FieldInfo? f = null;
        try { f = t.GetField(name); } catch { }
        return o =>
        {
            if (p != null)
            {
                try { var v = p.GetValue(o); if (v != null) return v; } catch { }
            }
            if (f != null)
            {
                try { return f.GetValue(o); } catch { return null; }
            }
            return null;
        };
    }

    /// <summary>True only for the local (human) player. Cheap: one cached lookup, no string work.</summary>
    public static bool IsMe(object? player) => Get(player, "IsYourPlayer") is true;
}

internal sealed class RaidStartPatch : ModulePatch
{
    private static long _last;

    protected override MethodBase GetTargetMethod()
    {
        var type = AccessTools.TypeByName("EFT.GameWorld");
        if (type == null) { Plugin.Logger.LogWarning("[hooks] type not found: EFT.GameWorld"); return null!; }
        var m = AccessTools.Method(type, "OnGameStarted");
        if (m == null) Plugin.Logger.LogWarning("[hooks] method not found: EFT.GameWorld.OnGameStarted");
        return m!;
    }

    [PatchPostfix]
    public static void Postfix(object __instance)
    {
        if (Environment.TickCount64 - _last < 2000) return; // safety: never spam
        _last = Environment.TickCount64;
        try
        {
            var id = RaidState.Get(__instance, "LocationId")?.ToString();
            RaidState.InRaid = true;
            RaidState.RaidStartTick = Environment.TickCount64;
            RaidState.LastKiller = "";
            RaidState.LastKillFields = null;
            RaidState.GearLostAtDeath = -1;
            LootPatch.ResetSeen();
            Prices.Fetch();
            Perf.LogSummaryAndReset();
            Ledger.Reset();
            try { Ledger.Snapshot(RaidState.Get(__instance, "MainPlayer")); } catch { }
            try { RaidState.VictimsAtStart = RaidEndPatch.CountVictims(RaidState.Get(RaidState.Get(__instance, "MainPlayer"), "Profile"), false) ?? 0; Plugin.Logger.LogInfo($"[kills] baseline victims at raid start = {RaidState.VictimsAtStart}"); } catch { RaidState.VictimsAtStart = 0; }
            RaidState.MapId = id ?? "Unknown";
            RaidState.Map = RaidState.Friendly(id);
            Plugin.Logger.LogInfo($"[hooks] RAID STARTED (GameWorld.OnGameStarted fired) map={RaidState.Map} (id={id ?? "?"})");
            // record the local player's level now, so a level gained during this raid is detected at the end
            try
            {
                var pinfo = RaidState.Get(RaidState.Get(RaidState.Get(__instance, "MainPlayer"), "Profile"), "Info");
                var pn = RaidState.Get(pinfo, "Nickname")?.ToString();
                int.TryParse(RaidState.Get(pinfo, "Level")?.ToString(), out var pl);
                Plugin.Logger.LogInfo($"[level] raid start baseline: player={pn ?? "?"} level={pl}");
                RaidState.NoteLevel(pn, pl, RaidState.MapId);
            }
            catch (Exception ex) { Plugin.Logger.LogWarning($"[level] raid-start baseline failed: {ex.Message}"); }
        }
        catch (Exception ex) { try { Plugin.Logger.LogWarning($"[hooks] start details failed: {ex.Message}"); } catch { } }
    }
}

// raid END via the exit/result screen (SessionResultExitStatus.Show), same spot the 4.1 plugin used.
// Finds the type by name and patches "Show" only if there is exactly one; otherwise it logs the options and patches nothing.
internal sealed class RaidEndPatch : ModulePatch
{
    private static long _last;

    protected override MethodBase GetTargetMethod()
    {
        var type = AccessTools.AllTypes().FirstOrDefault(t => t.Name == "SessionResultExitStatus");
        if (type == null) { Plugin.Logger.LogWarning("[hooks] type not found: SessionResultExitStatus"); return null!; }

        var shows = type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                        .Where(m => m.Name == "Show").ToList();
        // The result-screen overload is the one with the most parameters (profile, side, ExitStatus, raid time, ...).
        var best = shows.OrderByDescending(m => m.GetParameters().Length).FirstOrDefault();
        if (best == null || best.GetParameters().Length < 4)
        {
            Plugin.Logger.LogWarning($"[hooks] {type.FullName}: no suitable 'Show' overload. Candidates: " + string.Join(" | ", shows.Select(m => m.ToString())));
            return null!;
        }
        Plugin.Logger.LogInfo($"[hooks] RaidEndPatch target: {type.FullName}.{best}");
        return best;
    }

    // __args = every argument of the game method, in order, so we do not need to guess parameter names.
    // Order for the target overload: Profile, PlayerVisualRepresentation, ESideType, ExitStatus, TimeSpan, IEftSession, bool
    [PatchPostfix]
    public static void Postfix(object[] __args)
    {
        if (Environment.TickCount64 - _last < 2000) return; // safety: never spam
        _last = Environment.TickCount64;
        try
        {
            Plugin.Logger.LogInfo("[hooks] RAID ENDED (exit screen shown)");
            RaidState.InRaid = false;
            var profile = __args.Length > 0 ? __args[0] : null;
            var info = Get(profile, "Info");
            var nick = Get(info, "Nickname");
            var level = Get(info, "Level");
            var side = __args.Length > 2 ? __args[2] : null;
            var status = __args.Length > 3 ? __args[3] : null;
            var time = __args.Length > 4 ? __args[4] : null;
            var secs = Get(time, "TotalSeconds");
            Plugin.Logger.LogInfo($"[hooks] end details: map={RaidState.Map} player={nick ?? "?"} level={level ?? "?"} side={side ?? "?"} status={status ?? "?"} raidSeconds={secs ?? "?"}");

            // turn the exit status into a Discord event.
            var st = status?.ToString() ?? "";
            int? evt = st switch { "Killed" => EventSender.Death, "Survived" => EventSender.Extract, "Runner" => EventSender.RunThrough, _ => null };
            if (evt == null) { Plugin.Logger.LogInfo($"[send] exit status '{st}' has no event yet, nothing sent."); return; }
            int.TryParse(level?.ToString(), out var lvl);
            double.TryParse(secs?.ToString(), out var rs);
            var fields = new System.Collections.Generic.Dictionary<string, string>();
            if (evt.Value == EventSender.Death && !string.IsNullOrWhiteSpace(RaidState.LastKiller)) fields["Killer"] = RaidState.LastKiller;
            Plugin.Logger.LogInfo($"[ledger] at raid end: total={Ledger.Format(Ledger.Total())} found={Ledger.Format(Ledger.Found())} spawnKept={Ledger.Format(Ledger.SpawnKept())} atDeath={RaidState.GearLostAtDeath}");
            if (Prices.Loaded && Ledger.Snapshotted)
            {
                if (evt.Value == EventSender.Death) fields["Gear Value Lost"] = Ledger.Format(RaidState.GearLostAtDeath >= 0 ? RaidState.GearLostAtDeath : Ledger.SpawnKept());
                else if (evt.Value == EventSender.Extract) { fields["FIR Loot Value"] = Ledger.Format(Ledger.Found()); fields["Total Inventory Value"] = Ledger.Format(Ledger.Total()); }
            }
            else Plugin.Logger.LogInfo($"[ledger] no money fields: pricesLoaded={Prices.Loaded} snapshot={Ledger.Snapshotted}");
            // b10: XP earned this raid (the "EXP+" number on the result screen). Shown for every outcome.
            var xp = ReadRaidXp(profile);
            if (xp.HasValue) fields["XP Gained"] = "+" + xp.Value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
            // b10b: kills this raid = victims now minus victims at raid start. Extraction always shows it (even 0); death / run through only when there is at least one.
            var kills = RaidEndPatch.CountVictims(profile, true);
            if (kills.HasValue)
            {
                var k = Math.Max(0, kills.Value - RaidState.VictimsAtStart);
                if (evt.Value == EventSender.Extract || k > 0) fields["Kills"] = k > 0 ? k + KillBreakdown(profile, RaidState.VictimsAtStart) : k.ToString();
            }
            if (evt.Value == EventSender.Death && RaidState.LastKillFields != null) foreach (var kv in RaidState.LastKillFields) fields[kv.Key] = kv.Value;
            RaidState.LastKillFields = null;
            RaidState.LastKiller = "";
            EventSender.Send(evt.Value, nick?.ToString() ?? "Unknown", lvl, RaidState.MapId, rs, fields);
            RaidState.NoteLevel(nick?.ToString(), lvl, RaidState.MapId);
        }
        catch (Exception ex) { try { Plugin.Logger.LogWarning($"[hooks] end details failed: {ex.Message}"); } catch { } }
    }

    // b10c: turns the new victims (everything after the raid-start baseline) into " (1 PMC, 2 Scavs)". Goes by the victim's Role.
    private static string KillBreakdown(object? profile, int skip)
    {
        try
        {
            var v = Get(Get(Get(profile, "Stats"), "Eft"), "Victims");
            if (v == null) return "";
            var counts = new System.Collections.Generic.Dictionary<string, int>();
            var order = new System.Collections.Generic.List<string>();
            int i = 0;
            foreach (var x in (System.Collections.IEnumerable)v)
            {
                if (i++ < skip) continue;
                var role = Get(x, "Role")?.ToString() ?? "";
                var side = Get(x, "Side")?.ToString() ?? "";
                var kind = KindOf(role, side);
                if (!counts.ContainsKey(kind)) { counts[kind] = 0; order.Add(kind); }
                counts[kind]++;
            }
            if (order.Count == 0) return "";
            return " (" + string.Join(", ", order.Select(k => counts[k] + " " + Plural(k, counts[k]))) + ")";
        }
        catch (Exception ex) { try { Plugin.Logger.LogWarning($"[kills] breakdown failed: {ex.Message}"); } catch { } return ""; }
    }

    private static string KindOf(string role, string side)
    {
        var r = role.ToLowerInvariant();
        if (r == "pmcbear" || r == "pmcusec") return "PMC";
        if (r.StartsWith("boss") || r == "gifter" || r == "infectedtagilla") return "Boss";
        if (r.StartsWith("follower")) return "Guard";
        if (r == "assault" || r == "marksman" || r == "cursedassault" || r == "assaultgroup" || r.StartsWith("crazyassault")) return "Scav";
        if (r == "pmcbot" || r == "arenafighter" || r == "arenafighterevent") return "Raider";
        if (r == "exusec") return "Rogue";
        if (r.StartsWith("sectant")) return "Cultist";
        if (r.StartsWith("infected")) return "Zombie";
        if (side == "Bear" || side == "Usec") return "PMC";
        if (side == "Savage") return "Scav";
        return "Other";
    }

    private static string Plural(string kind, int n)
    {
        if (n == 1) return kind;
        return kind switch { "Boss" => "Bosses", "Other" => "Other", _ => kind + "s" };
    }

    // Counts Profile.Stats.Eft.Victims (everyone this profile killed). logOnce=true also logs what a victim entry looks like, so a
    // Scav / PMC / Boss breakdown can be added later without guessing.
    private static bool _vicLogged;
    public static int? CountVictims(object? profile, bool logOnce)
    {
        try
        {
            var v = Get(Get(Get(profile, "Stats"), "Eft"), "Victims");
            if (v == null) { if (logOnce) Plugin.Logger.LogInfo("[kills] no Stats.Eft.Victims found, kills skipped."); return null; }
            int n = 0; object? first = null;
            foreach (var x in (System.Collections.IEnumerable)v) { if (first == null) first = x; n++; }
            if (logOnce)
            {
                Plugin.Logger.LogInfo($"[kills] victims now = {n}, at start = {RaidState.VictimsAtStart}");
                if (!_vicLogged && first != null)
                {
                    _vicLogged = true;
                    var fl = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                    foreach (var f in first.GetType().GetFields(fl)) { try { Plugin.Logger.LogInfo($"[kills] victim field {f.Name} = {f.GetValue(first)}"); } catch { } }
                    foreach (var pr in first.GetType().GetProperties(fl).Where(q => q.GetIndexParameters().Length == 0)) { try { Plugin.Logger.LogInfo($"[kills] victim property {pr.Name} = {pr.GetValue(first)}"); } catch { } }
                }
            }
            return n;
        }
        catch (Exception ex) { try { Plugin.Logger.LogWarning($"[kills] count failed: {ex.Message}"); } catch { } return null; }
    }

    // Reads Profile.Stats.Eft.TotalSessionExperience. Also logs every "Exp" member it can see, once, so if the number ever
    // comes out wrong we can see which field the game really uses.
    private static bool _xpLogged;
    private static long? ReadRaidXp(object? profile)
    {
        try
        {
            var eft = Get(Get(profile, "Stats"), "Eft");
            if (eft == null) { Plugin.Logger.LogInfo("[xp] no Stats.Eft on the end-of-raid profile, XP skipped."); return null; }
            if (!_xpLogged)
            {
                _xpLogged = true;
                var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                foreach (var f in eft.GetType().GetFields(flags).Where(x => x.Name.IndexOf("Exp", StringComparison.OrdinalIgnoreCase) >= 0))
                    Plugin.Logger.LogInfo($"[xp] field {f.Name} = {f.GetValue(eft)}");
                foreach (var pr in eft.GetType().GetProperties(flags).Where(x => x.Name.IndexOf("Exp", StringComparison.OrdinalIgnoreCase) >= 0 && x.GetIndexParameters().Length == 0))
                    Plugin.Logger.LogInfo($"[xp] property {pr.Name} = {pr.GetValue(eft)}");
            }
            var v = Get(eft, "TotalSessionExperience");
            if (v != null && long.TryParse(v.ToString(), out var n)) { Plugin.Logger.LogInfo($"[xp] TotalSessionExperience = {n}"); return n; }
            Plugin.Logger.LogInfo("[xp] TotalSessionExperience not readable, XP skipped.");
        }
        catch (Exception ex) { try { Plugin.Logger.LogWarning($"[xp] read failed: {ex.Message}"); } catch { } }
        return null;
    }

    private static object? Get(object? o, string name)
    {
        if (o == null) return null;
        var t = o.GetType();
        return t.GetProperty(name)?.GetValue(o) ?? t.GetField(name)?.GetValue(o);
    }
}

// finds the game's own "translate this key into the current language" helper at runtime (an extension method,
// usually named Localized) so we can show weapon names and bot names like the game does. Logs what it finds.
internal static class Loc
{
    private static System.Reflection.MethodInfo? _m;
    private static bool _init;
    private static int _logged;

    private static void Find()
    {
        try
        {
            var cands = new System.Collections.Generic.List<System.Reflection.MethodInfo>();
            foreach (var t in AccessTools.AllTypes())
            {
                try
                {
                    if (!(t.IsAbstract && t.IsSealed)) continue; // static classes only
                    var tn = t.Name;
                    if (tn.IndexOf("Locali", StringComparison.OrdinalIgnoreCase) < 0 && tn.IndexOf("Extension", StringComparison.OrdinalIgnoreCase) < 0 && tn.IndexOf("StringExt", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    foreach (var m in t.GetMethods(BindingFlags.Static | BindingFlags.Public))
                    {
                        if (m.Name != "Localized") continue;
                        var ps = m.GetParameters();
                        if (ps.Length >= 1 && ps[0].ParameterType == typeof(string) && m.ReturnType == typeof(string)) cands.Add(m);
                    }
                }
                catch { }
            }
            Plugin.Logger.LogInfo("[loc] Localized() candidates: " + (cands.Count == 0 ? "(none)" : string.Join(" | ", cands.Take(8).Select(m => m.DeclaringType?.FullName + "." + m))));
            _m = cands.OrderBy(m => (m.DeclaringType?.FullName ?? "").StartsWith("EFT.LocalizationExtensions") ? 0 : 1).ThenBy(m => m.GetParameters().Length).FirstOrDefault();
        }
        catch (Exception ex) { Plugin.Logger.LogWarning($"[loc] search failed: {ex.Message}"); }
    }

    private static readonly System.Collections.Generic.Dictionary<char, string> Cyr = new()
    {
        ['а']="a",['б']="b",['в']="v",['г']="g",['д']="d",['е']="e",['ё']="yo",['ж']="zh",['з']="z",['и']="i",['й']="y",['к']="k",['л']="l",['м']="m",
        ['н']="n",['о']="o",['п']="p",['р']="r",['с']="s",['т']="t",['у']="u",['ф']="f",['х']="kh",['ц']="ts",['ч']="ch",['ш']="sh",['щ']="shch",
        ['ъ']="",['ы']="y",['ь']="",['э']="e",['ю']="yu",['я']="ya",
    };

    // A readable name for a person/bot: the game's translation if it has one, else Russian letters turned into Latin ones.
    public static string Readable(string name)
    {
        var t = Localized(name);
        if (!string.IsNullOrWhiteSpace(t)) return t!;
        if (!name.Any(c => c >= '\u0400' && c <= '\u04FF')) return name;
        var sb = new System.Text.StringBuilder();
        foreach (var c in name)
        {
            var lower = char.ToLowerInvariant(c);
            if (Cyr.TryGetValue(lower, out var rep)) sb.Append(char.IsUpper(c) && rep.Length > 0 ? char.ToUpperInvariant(rep[0]) + rep.Substring(1) : rep);
            else sb.Append(c);
        }
        return sb.ToString();
    }

    // Some mods stick info on the front of item names, like "[5s 75 frags] M67 hand grenade". Drop those leading [tags] so Discord shows the clean name.
    private static string StripTags(string text)
    {
        var cleaned = System.Text.RegularExpressions.Regex.Replace(text, @"^\s*(\[[^\]]*\]\s*)+", "");
        return string.IsNullOrWhiteSpace(cleaned) ? text : cleaned;
    }

    // Returns the translated text, or null if there is no helper / no translation (result equal to the key counts as none).
    public static string? Localized(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        try
        {
            if (!_init) { _init = true; Find(); }
            if (_m == null) return null;
            var ps = _m.GetParameters();
            var args = new object?[ps.Length];
            args[0] = key;
            for (int i = 1; i < ps.Length; i++) args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : (ps[i].ParameterType.IsValueType ? Activator.CreateInstance(ps[i].ParameterType) : null);
            var r = _m.Invoke(null, args)?.ToString();
            if (_logged < 12) { _logged++; Plugin.Logger.LogInfo($"[loc] '{key}' -> '{r}'"); }
            if (string.IsNullOrWhiteSpace(r) || r == key) return null;
            return StripTags(r);
        }
        catch (Exception ex) { if (_logged < 12) { _logged++; Plugin.Logger.LogWarning($"[loc] call failed for '{key}': {ex.Message}"); } return null; }
    }
}
