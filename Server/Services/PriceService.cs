using System.Text.Json;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Services;
using SPTarkov.Server.Core.Services.Ragfair;

namespace TownCrier.Server.Services;

// Hands the client a template-id -> price table so it can value loot (Rare Loot, FIR loot, gear lost) without any other mod.
[Injectable(InjectionType.Singleton)]
public sealed class PriceService(RagfairPriceService ragfairPrices)
{
    private string? _cached;
    private DateTime _builtUtc;

    // Rebuilt at most every 5 minutes; flea prices barely move and the table is big.
    public string GetPricesJson()
    {
        if (_cached != null && (DateTime.UtcNow - _builtUtc).TotalMinutes < 5) return _cached;
        var prices = new Dictionary<string, double>();
        foreach (var kv in ragfairPrices.GetAllFleaPrices())
        {
            double v;
            try { v = Convert.ToDouble(kv.Value); } catch { continue; }
            if (double.IsNaN(v) || double.IsInfinity(v) || v <= 0) continue;
            prices[kv.Key.ToString()!] = Math.Round(v);
        }
        _cached = JsonSerializer.Serialize(prices);
        _builtUtc = DateTime.UtcNow;
        return _cached;
    }
}
