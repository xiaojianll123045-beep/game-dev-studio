using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public partial class GameProject
{
    internal string[] AtlasMarkets { get; set; }
}

internal sealed partial class GameSalesAccount
{
    // Null is the unrestricted legacy selection. Only the release snapshot affects settled sales.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[] AtlasMarkets { get; set; }
}

internal sealed partial record GameSalesReceipt
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AtlasSale[] AtlasTrades { get; init; }
}

internal sealed record AtlasSale(string Region, string Market, int Units, double Gross, double Net);

internal static class AtlasSales
{
    // Country memberships are many-to-many across the two geographies. Normalize against
    // the whole parent pool, including unselected or embargoed countries, before allocation.
    private readonly record struct Slice(string Market, double Reach);
    private static readonly ConcurrentDictionary<(string Origin, string Region, int Year, int Month), Slice[]> Tables = new();

    private static Slice[] Table(string origin, string region, int year, int month) =>
        Tables.GetOrAdd((origin, region, year, month), static key =>
        {
            var rows = new Dictionary<string,double>(StringComparer.Ordinal);
            double total = 0;
            foreach (var country in EconomicRegionCatalog.Economies(key.Region))
            {
                var economy = EconomyData.Get(country.Code, key.Year);
                double weight = Math.Max(0, economy.Computers);
                if (weight == 0) continue;
                total += weight;
                double access = AtlasTime.Access(country.Code, key.Year, key.Month);
                if (access <= 0) continue;
                if (!AtlasTime.Domestic(key.Origin, country.Code, key.Year, key.Month))
                {
                    var route = EconomyTrade.Route(key.Origin, country.Code, key.Year, "game");
                    if (route.Blocked) continue;
                    access *= Math.Clamp(route.Access / Math.Max(1, route.TariffMultiplier * route.ComplianceMultiplier), 0, 1);
                }
                rows[country.Market] = rows.GetValueOrDefault(country.Market) + weight * access;
            }
            return rows.Where(p => p.Value > 0).OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => new Slice(p.Key, p.Value / total)).ToArray();
        });

    internal static double Coverage(string origin, string region, int year, string[] markets, int month = 1)
    {
        double accessible = 0;
        foreach (var row in Table(origin, region, year, month))
            if (markets == null || Array.IndexOf(markets, row.Market) >= 0) accessible += row.Reach;
        return Math.Min(1, accessible);
    }

    internal static string[] Selection(string[] markets, string required = null)
    {
        if (markets == null) return null;
        var selected = WorldAtlas.Markets.Where(m => m == required || markets.Contains(m)).ToArray();
        return selected.Length == WorldAtlas.Markets.Count ? null : selected;
    }

    internal static AtlasSale[] Attribute(string origin, int year, string[] markets, IEnumerable<GameTradeLine> lines, IEnumerable<GameRegionTrade> trades, int month = 1)
    {
        var direct = lines.Where(l => l.Preorders > 0).ToArray();
        if (direct.Length == 0) return Split(origin, year, markets, trades, month);
        // F03 posts direct preorders to the home pool. Keep those confirmed copies at home.
        var home = WorldAtlas.MarketOf(origin);
        var ordinary = lines.Where(l => l.Preorders == 0 && (l.Units > 0 || l.Refunds > 0))
            .Select(l => new GameRegionTrade(l.Region, l.Sku.Form, l.Units, l.Gross, l.Pirated, l.Net));
        return Split(origin, year, markets, ordinary, month)
            .Concat(direct.Select(l => new AtlasSale(l.Region, home, l.Units, l.Gross, l.Net)))
            .GroupBy(row => (row.Region, row.Market))
            .Select(g => new AtlasSale(g.Key.Region, g.Key.Market, g.Sum(r => r.Units), g.Sum(r => r.Gross), g.Sum(r => r.Net))).ToArray();
    }

    // Only the parent ledger pays cash. Persist the attribution alongside the receipt,
    // never reweight old copies after a relocation or after next year’s trade changes.
    internal static AtlasSale[] Split(string origin, int year, string[] markets, IEnumerable<GameRegionTrade> trades, int month = 1)
    {
        var result = new List<AtlasSale>();
        foreach (var pool in trades.GroupBy(row => row.Region, StringComparer.Ordinal))
        {
            var slices = Table(origin, pool.Key, year, month).Where(row => markets == null || markets.Contains(row.Market)).ToArray();
            if (slices.Length == 0) continue;
            int units = pool.Sum(row => row.Units);
            double gross = pool.Sum(row => row.Gross), net = pool.Sum(row => row.StoreNet);
            int[] counts = GameTradeMath.Split(units, slices.Select(row => row.Reach).ToArray());
            int last = units == 0 ? 0 : Array.FindLastIndex(counts, count => count > 0);
            double remainingGross = gross, remainingNet = net;
            for (int i = 0; i <= last; i++)
            {
                if (i != last && counts[i] == 0) continue;
                double partGross = i == last ? remainingGross : Math.Round(remainingGross * counts[i] / units, 2);
                double partNet = i == last ? remainingNet : Math.Round(remainingNet * counts[i] / units, 2);
                units -= counts[i];
                result.Add(new(pool.Key, slices[i].Market, counts[i], partGross, partNet));
                remainingGross -= partGross;
                remainingNet -= partNet;
            }
        }
        return result.ToArray();
    }
}
