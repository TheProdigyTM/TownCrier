using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using HarmonyLib;
using SPTushonka.Common.Http;
using SPTushonka.Reflection.Patching;

namespace TownCrier.Client;

// item prices from our own server half (/client/towncrier/prices) so loot can be valued without Loot Net.
internal static class Prices
{
    public static Dictionary<string, double> Table = new();
    public static bool Loaded => Table.Count > 0;
    private static bool _fetching;

    public static void Fetch()
    {
        if (_fetching || Loaded) return;
        _fetching = true;
        // background thread: only plain C# data
        _ = Task.Run(() =>
        {
            try
            {
                var reply = RequestHandler.PostJson("/client/towncrier/prices", "{}");
                var t = Parse(reply);
                if (t.Count > 0) Table = t;
                Plugin.Logger.LogInfo($"[prices] loaded {t.Count} prices (reply length {reply?.Length ?? 0})");
            }
            catch (Exception ex) { Plugin.Logger.LogWarning($"[prices] fetch failed: {ex.Message}"); }
            finally { _fetching = false; }
        });
    }

    // The reply is normally the bare {"templateId": price} object; also accept it wrapped in {"data": ...}.
    private static Dictionary<string, double> Parse(string? reply)
    {
        var result = new Dictionary<string, double>();
        if (string.IsNullOrWhiteSpace(reply)) return result;
        using var doc = JsonDocument.Parse(reply);
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var data))
        {
            if (data.ValueKind == JsonValueKind.String) { using var inner = JsonDocument.Parse(data.GetString()!); Fill(inner.RootElement, result); return result; }
            root = data;
        }
        Fill(root, result);
        return result;
    }

    private static void Fill(JsonElement el, Dictionary<string, double> into)
    {
        if (el.ValueKind != JsonValueKind.Object) return;
        foreach (var p in el.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetDouble(out var v)) into[p.Name] = v;
    }
}

// "Rare Loot Found" - an item worth a lot enters your inventory during a raid.
internal sealed class LootPatch : ModulePatch
{
    private static readonly HashSet<string> Seen = new();
    private static int _logged;
    private const double ClientFloor = 100000; // the server applies the real minimum; this just avoids sending small stuff at all

    public static void ResetSeen() { Seen.Clear(); _logged = 0; }

    protected override MethodBase GetTargetMethod()
    {
        var type = AccessTools.TypeByName("EFT.Player");
        if (type == null) { Plugin.Logger.LogWarning("[loot] type not found: EFT.Player"); return null!; }
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var cands = type.GetMethods(F).Where(m => m.Name.IndexOf("OnItemAdded", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        Plugin.Logger.LogInfo("[loot] OnItemAdded candidates: " + (cands.Count == 0 ? "(none)" : string.Join(" | ", cands.Select(m => $"{m.Name}({string.Join(",", m.GetParameters().Select(x => x.ParameterType.Name))})"))));
        var pick = cands.FirstOrDefault(m => m.GetParameters().Length == 1);
        if (pick == null) { Plugin.Logger.LogWarning("[loot] no usable OnItemAdded method found."); return null!; }
        Plugin.Logger.LogInfo($"[loot] target: {pick.DeclaringType?.FullName}.{pick}");
        return pick;
    }

    private static int _calls;

    [PatchPostfix]
    public static void Postfix(object __instance, object[] __args)
        => Handle(__instance, RaidState.Get(__args.Length > 0 ? __args[0] : null, "Item"), "OnItemAdded");

    // Shared by both hooks. Logs the first calls so we can see whether the game is calling us at all.
    public static void Handle(object __instance, object? item, string via)
    {
        var t0 = Perf.LootAdd.Start();
        try
        {
            if (_calls < 12)
            {
                _calls++;
                Plugin.Logger.LogInfo($"[loot] {via} fired: inRaid={RaidState.InRaid} isMe={RaidState.Get(__instance, "IsYourPlayer")} item={(item == null ? "(null)" : item.GetType().Name)} raidSec={RaidState.RaidSeconds:0}");
            }
            if (!RaidState.InRaid) return;
            if (!RaidState.IsMe(__instance)) return;
            if (item == null) return;
            // keep the ledger current; if the raid-start snapshot never worked, take it now (minus the item that just arrived)
            if (!Ledger.Snapshotted)
            {
                var justNow = new HashSet<string>();
                foreach (var kid in new[] { RaidState.Get(item, "Id")?.ToString() }) if (kid != null) justNow.Add(kid);
                Ledger.Snapshot(__instance, justNow);
            }
            Ledger.Add(item, RaidState.RaidSeconds < 10);
            var id = RaidState.Get(item, "Id")?.ToString();
            var tpl = RaidState.Get(item, "TemplateId")?.ToString();
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(tpl)) return;

            // gear you spawn in with is added during the first seconds of the raid: remember it, never report it
            if (RaidState.RaidSeconds < 10) { Seen.Add(id!); return; }
            if (!Seen.Add(id!)) return;
            if (RaidState.Get(item, "QuestItem")?.ToString() == "True") return;

            int.TryParse(RaidState.Get(item, "StackObjectsCount")?.ToString(), out var stack);
            if (stack < 1) stack = 1;
            Prices.Table.TryGetValue(tpl!, out var unit);
            var value = unit * stack;
            if (_logged < 20) { _logged++; Plugin.Logger.LogInfo($"[loot] item added: tpl={tpl} stack={stack} unit={unit} value={value} pricesLoaded={Prices.Loaded}"); }
            if (value < ClientFloor) return;

            var tplObj = RaidState.Get(item, "Template");
            var name = Loc.Localized(tpl + " Name") ?? RaidState.Get(tplObj, "ShortName")?.ToString() ?? RaidState.Get(item, "Name")?.ToString() ?? tpl!;
            var nick = RaidState.LastName;
            if (string.IsNullOrWhiteSpace(nick)) { Plugin.Logger.LogWarning("[loot] player name unknown, nothing sent."); return; }
            var fields = new Dictionary<string, string>
            {
                ["Item"] = name,
                ["Quantity"] = stack.ToString(),
                ["Value"] = "₽" + Math.Round(value).ToString("N0", System.Globalization.CultureInfo.InvariantCulture),
                ["ValueRaw"] = Math.Round(value).ToString("0", System.Globalization.CultureInfo.InvariantCulture),
            };
            Plugin.Logger.LogInfo("[loot] sending Loot: " + string.Join(", ", fields.Select(kv => kv.Key + "=" + kv.Value)));
            EventSender.Send(EventSender.Loot, nick, RaidState.LastLevel, RaidState.MapId, RaidState.RaidSeconds, fields);
        }
        catch (Exception ex) { try { Plugin.Logger.LogWarning($"[loot] hook failed: {ex.Message}"); } catch { } }
        finally { Perf.LootAdd.Stop(t0); }
    }
}

// second way in. If the first hook stays quiet, the game may call this one when an item lands in or leaves the inventory.
internal sealed class LootPatch2 : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        var type = AccessTools.TypeByName("EFT.Player");
        if (type == null) return null!;
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var m = type.GetMethods(F).FirstOrDefault(x => x.Name == "OnItemAddedOrRemoved" && x.GetParameters().Length == 3);
        Plugin.Logger.LogInfo("[loot] second hook target: " + (m == null ? "(none)" : $"{m.DeclaringType?.FullName}.{m}"));
        return m!;
    }

    [PatchPostfix]
    public static void Postfix(object __instance, object[] __args)
    {
        // Fires for EVERY player in the raid, bots included, so bail out as cheaply as possible.
        if (!RaidState.InRaid || __args.Length < 3) return;
        var t0 = Perf.ItemEventAll.Start();
        try
        {
            // (Item, ItemAddress, bool added) - only the "added" calls matter
            var added = __args[2] is bool b ? b : __args[2]?.ToString() == "True";
            if (!added)
            {
                if (__args[0] != null && RaidState.IsMe(__instance)) Ledger.Remove(__args[0]);
                return;
            }
            LootPatch.Handle(__instance, __args[0], "OnItemAddedOrRemoved");
        }
        catch { }
        finally { Perf.ItemEventAll.Stop(t0); }
    }
}

// running ledger of what the local player carries, so Gear Value Lost / FIR Loot Value / Total Inventory Value
// can be summed at the end without reading the inventory then. Snapshot at raid start, then add/remove events keep it current.
internal static class Ledger
{
    private sealed class Entry { public string Tpl = ""; public int Stack = 1; public bool Secure; }
    private static readonly Dictionary<string, Entry> Items = new();
    private static readonly HashSet<string> Spawn = new();
    private static readonly HashSet<string> SecureSpawn = new(); // spawn-time contents of the secure container: never counted
    private static int _chainLogged;
    private static readonly ConcurrentDictionary<Type, MethodInfo?> AllItemsMethod = new();
    public static bool Snapshotted { get; private set; }
    private static bool _sigLogged;

    public static void Reset() { Items.Clear(); Spawn.Clear(); SecureSpawn.Clear(); Snapshotted = false; }

    private static IEnumerable<object> WithChildren(object item)
    {
        var list = new List<object>();
        try
        {
            var m = AllItemsMethod.GetOrAdd(item.GetType(), static t => t.GetMethod("GetAllItems", Type.EmptyTypes));
            if (m?.Invoke(item, null) is System.Collections.IEnumerable en) foreach (var x in en) if (x != null) list.Add(x);
        }
        catch { }
        if (list.Count == 0) list.Add(item);
        return list;
    }

    // Walks up the item's parent chain (item -> address -> slot/grid -> the item holding it -> ...) looking for the SecuredContainer slot.
    private static bool IsInSecure(object item)
    {
        var chain = new List<string>();
        try
        {
            object? cur = item;
            for (int depth = 0; depth < 14 && cur != null; depth++)
            {
                var addr = RaidState.Get(cur, "Parent");
                var container = RaidState.Get(addr, "Container");
                if (container == null) break;
                var cid = (RaidState.Get(container, "ID") ?? RaidState.Get(container, "Id"))?.ToString() ?? "?";
                chain.Add(cid);
                if (cid.IndexOf("SecuredContainer", StringComparison.OrdinalIgnoreCase) >= 0 || cid.IndexOf("SecureContainer", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (_chainLogged < 6) { _chainLogged++; Plugin.Logger.LogInfo("[ledger] secure item chain: " + string.Join(" > ", chain)); }
                    return true;
                }
                cur = RaidState.Get(container, "ParentItem");
            }
        }
        catch { }
        if (_chainLogged < 6 && chain.Count > 0 && chain.Count < 3) { _chainLogged++; Plugin.Logger.LogInfo("[ledger] chain (not secure): " + string.Join(" > ", chain)); }
        return false;
    }

    public static void Add(object item, bool asSpawn)
    {
        foreach (var it in WithChildren(item))
        {
            var id = RaidState.Get(it, "Id")?.ToString();
            var tpl = RaidState.Get(it, "TemplateId")?.ToString();
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(tpl)) continue;
            if (RaidState.Get(it, "QuestItem")?.ToString() == "True") continue;
            if (SecureSpawn.Contains(id!)) continue;
            var secure = IsInSecure(it);
            if (secure && asSpawn) { SecureSpawn.Add(id!); continue; } // starting secure-container contents are ignored for good
            int.TryParse(RaidState.Get(it, "StackObjectsCount")?.ToString(), out var stack);
            Items[id!] = new Entry { Tpl = tpl!, Stack = stack < 1 ? 1 : stack, Secure = secure };
            if (asSpawn) Spawn.Add(id!);
        }
    }

    public static void Remove(object item)
    {
        foreach (var it in WithChildren(item))
        {
            var id = RaidState.Get(it, "Id")?.ToString();
            if (!string.IsNullOrWhiteSpace(id)) Items.Remove(id!);
        }
    }

    // Records everything the player is carrying right now as "spawn gear". Returns false if the inventory could not be read.
    public static bool Snapshot(object? player, HashSet<string>? exclude = null)
    {
        try
        {
            var inv = RaidState.Get(player, "Inventory");
            if (inv == null) { Plugin.Logger.LogWarning("[ledger] player has no readable Inventory yet."); return false; }
            var m = inv.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public).FirstOrDefault(x => x.Name == "GetPlayerItems");
            if (m == null) { Plugin.Logger.LogWarning("[ledger] Inventory.GetPlayerItems not found."); return false; }
            var ps = m.GetParameters();
            if (!_sigLogged)
            {
                _sigLogged = true;
                var en = ps.Length > 0 && ps[0].ParameterType.IsEnum ? string.Join(",", Enum.GetNames(ps[0].ParameterType)) : "-";
                Plugin.Logger.LogInfo($"[ledger] GetPlayerItems({string.Join(",", ps.Select(p => p.ParameterType.Name + " " + p.Name))}); enum values: {en}");
            }
            var args = new object?[ps.Length];
            for (int i = 0; i < ps.Length; i++)
            {
                var pt = ps[i].ParameterType;
                if (pt.IsEnum)
                {
                    var names = Enum.GetNames(pt);
                    var pick = names.FirstOrDefault(n => n == "InRaidItems") ?? names.FirstOrDefault(n => n.IndexOf("InRaid", StringComparison.OrdinalIgnoreCase) >= 0) ?? names.FirstOrDefault(n => n == "All") ?? names.First();
                    args[i] = Enum.Parse(pt, pick);
                }
                else args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : (pt.IsValueType ? Activator.CreateInstance(pt) : null);
            }
            int n2 = 0;
            if (m.Invoke(inv, args) is System.Collections.IEnumerable en2)
                foreach (var it in en2)
                {
                    if (it == null) continue;
                    var id = RaidState.Get(it, "Id")?.ToString();
                    if (exclude != null && id != null && exclude.Contains(id)) continue;
                    Add(it, true); n2++;
                }
            Snapshotted = n2 > 0;
            Plugin.Logger.LogInfo($"[ledger] spawn snapshot: {n2} items seen, {Items.Count} counted ({SecureSpawn.Count} secure-container items ignored), value {Format(Total())}, pricesLoaded={Prices.Loaded}");
            return Snapshotted;
        }
        catch (Exception ex) { Plugin.Logger.LogWarning($"[ledger] snapshot failed: {ex.Message}"); return false; }
    }

    private static double Value(Entry e) => Prices.Table.TryGetValue(e.Tpl, out var p) ? p * e.Stack : 0;
    public static double Total() => Items.Values.Sum(Value);
    public static double Found() => Items.Where(kv => !Spawn.Contains(kv.Key)).Sum(kv => Value(kv.Value));
    public static double SpawnKept() => Items.Where(kv => Spawn.Contains(kv.Key) && !kv.Value.Secure).Sum(kv => Value(kv.Value));
    public static string Format(double v) => "₽" + Math.Round(v).ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
}
