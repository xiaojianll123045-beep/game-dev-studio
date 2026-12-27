using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;

namespace WorldEconomy;

internal sealed record RegionalMacroSeed(long? Population, double MarketUnits, decimal IncomeIndex) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Population is <= 0 || !double.IsFinite(MarketUnits) || MarketUnits <= 0 || IncomeIndex is < .35m or > 1.35m)
            throw new System.Text.Json.JsonException("Invalid regional macro opening seed");
    }
}
internal sealed record MatchedRetailPrice(string Item, long Units, decimal UnitPrice);
internal sealed record MatchedRetailBasket(int Month, decimal Index, ImmutableArray<MatchedRetailPrice> Items)
    : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Month < 1 || Index <= 0 || Items.IsDefaultOrEmpty ||
            Items.Any(i => i == null || string.IsNullOrWhiteSpace(i.Item) || i.Units <= 0 || i.UnitPrice <= 0) ||
            Items.Select(i => i.Item).Distinct(StringComparer.Ordinal).Count() != Items.Length)
            throw new System.Text.Json.JsonException("Invalid matched retail basket");
    }
}

internal sealed record RegionalMacroView(string Region, int ClosedMonth, long? OpeningPopulation, double OpeningMarketUnits,
    long? Employed, long? Jobseekers, decimal? Unemployment, decimal? PriceIndex, decimal? Inflation, int MatchedItems,
    decimal NominalWageIndex, decimal RealPurchasingPower);

internal static class RegionalEconometrics
{
    // Opening Atlas GNI is a relative affordability proxy, not PPP or a conversion to game currency.
    internal static decimal OpeningIncome(double? localGni, double? referenceGni, double localFallback, double referenceFallback)
    {
        double relative = localGni is > 0 && referenceGni is > 0 ? localGni.Value / referenceGni.Value : localFallback / referenceFallback;
        return (decimal)Math.Clamp(Math.Sqrt(relative), .35, 1.35);
    }

    internal static bool PredatesOpening(int? observationYear, int openingYear) =>
        observationYear is int observed && observed < openingYear;

    internal static string Key(params string[] pieces) => string.Concat(pieces.Select(p => p == null ? "-:" :
        p.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + p));

    // Matched-item Laspeyres link on previous observed paid quantities (never current mix).
    // A missing month preserves the last sample. An entirely new assortment starts a new match base,
    // without publishing a price change or changing the retained index level.
    internal static (MatchedRetailBasket Basket, decimal? Inflation, int Matches) ClosePrices(
        int month, MatchedRetailBasket previous, IEnumerable<Sale> consumerSales)
    {
        if (previous != null && previous.Month >= month) throw new ArgumentException("Noncausal retail price base");
        var current = consumerSales.Where(s => s.Units > 0 && (s.TicketPrice ?? s.Gross) > 0 && !string.IsNullOrWhiteSpace(s.PriceItem))
            .GroupBy(s => s.PriceItem, StringComparer.Ordinal).Select(g => {
                long units = g.Sum(s => s.Units);
                decimal cost = g.Sum(s => s.TicketPrice is decimal price ? price * s.Units : s.Gross);
                return new MatchedRetailPrice(g.Key, units, cost / units);
            }).Where(p => p.UnitPrice > 0).OrderBy(p => p.Item, StringComparer.Ordinal).ToImmutableArray();
        if (current.IsEmpty) return (previous, null, 0);
        if (previous == null) return (new(month, 1m, current), null, 0);
        var old = previous.Items.ToDictionary(p => p.Item, StringComparer.Ordinal);
        decimal heldBasketOldCost = 0, heldBasketNewCost = 0;
        int matches = 0;
        foreach (var item in current) {
            if (!old.TryGetValue(item.Item, out var anchor)) continue;
            heldBasketOldCost += anchor.Units * anchor.UnitPrice;
            heldBasketNewCost += anchor.Units * item.UnitPrice;
            matches++;
        }
        if (matches == 0) return (new(month, previous.Index, current), null, 0);
        decimal link = heldBasketNewCost / heldBasketOldCost;
        int elapsed = month - previous.Month;
        decimal monthly = elapsed == 1 ? link - 1 : (decimal)Math.Pow((double)link, 1d / elapsed) - 1;
        decimal index = previous.Index * link;
        return (new(month, index, current), decimal.Round(monthly, 8), matches);
    }

    // The unemployment shock applies only relative to the region's own opening sample; otherwise
    // enumerating the initial recruitment pool would cause a universal instantaneous demand shock.
    internal static decimal NominalIncome(decimal nominalWage, decimal? unemployment, decimal? openingUnemployment)
    {
        decimal employment = unemployment.HasValue && openingUnemployment.HasValue
            ? 1 - .5m * (unemployment.Value - openingUnemployment.Value) : 1;
        return nominalWage * employment;
    }

    internal static decimal RealIncome(decimal nominalIncome, decimal priceLevel) => nominalIncome / priceLevel;
}
