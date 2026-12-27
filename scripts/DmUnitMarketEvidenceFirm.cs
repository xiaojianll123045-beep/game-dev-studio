using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// Private manufacturing input. Only positive, verified retail shortages within the decision
// window are persisted. Household slots and prices remain in the active market evidence only.
public sealed record DmFirmHardwareShortage(int Month, string VendorId, string ProductId, string Region, long Units);

public sealed partial class DmEnterpriseState
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<DmFirmHardwareShortage> FirmHardwareShortages { get; set; }

    partial void ValidateDmFirmHardwareStockout(int month)
    {
        var rows = FirmHardwareShortages;
        if (rows == null) return;
        if (rows.Any(row => row == null || row.Month < EffectiveMonth || row.Month < (long)month - 2 || row.Month > month ||
            row.Units <= 0 || !EconomicRegionCatalog.ActiveIds.Contains(row.Region) ||
            DmUnitMarketEvidence.FirmVendorForProduct(row.ProductId) is not string vendor || vendor != row.VendorId) ||
            rows.Select(row => (row.Month, row.VendorId, row.ProductId, row.Region)).Distinct().Count() != rows.Count)
            throw new JsonException("Invalid verified firm hardware shortage window");
    }
}

internal sealed partial class DmUnitMarketEvidence
{
    // RivalRegionalModel is stable for independent firms. Acquired player hardware still
    // carries a separate SKU; without an owner-scoped product key it supplies no firm evidence.
    internal static string FirmVendorForProduct(string productId)
    {
        const string prefix = "rival/";
        if (productId == null || !productId.StartsWith(prefix, StringComparison.Ordinal)) return null;
        int separator = productId.LastIndexOf('/');
        if (separator <= prefix.Length || !int.TryParse(productId.AsSpan(separator + 1), NumberStyles.None,
            CultureInfo.InvariantCulture, out int model) ||
            !productId.AsSpan(separator + 1).SequenceEqual(model.ToString(CultureInfo.InvariantCulture).AsSpan())) return null;
        return "studio/" + productId[prefix.Length..separator];
    }

    internal IReadOnlyDictionary<string, long> ReadFirmStockout(string productId)
    {
        string vendor = FirmVendorForProduct(productId);
        if (vendor == null || !_hardwareByProduct.TryGetValue(productId, out var evidence)) return null;
        var entries = evidence.Where(row => row.Quote.VendorId == vendor && EconomicRegionCatalog.ActiveIds.Contains(row.Quote.Region));
        var fulfilled = entries.Where(row => row.Outcome == DmUnitMarketOutcome.Purchased)
            .GroupBy(row => Demand(row.Quote))
            .ToDictionary(group => group.Key, group => Union(group.SelectMany(row => row.Spans)).ToLookup(span => span.SourceId));
        var remaining = entries.Where(row => row.Outcome == DmUnitMarketOutcome.Stockout)
            .GroupBy(row => Demand(row.Quote)).SelectMany(group =>
            {
                var blocked = Union(group.SelectMany(row => row.Spans));
                if (fulfilled.TryGetValue(group.Key, out var fills))
                    blocked = blocked.SelectMany(span => Unfulfilled(span, fills[span.SourceId]));
                return blocked.Select(span => (group.Key.Region, Span: span));
            });
        var byRegion = remaining.GroupBy(row => row.Region, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => Union(group.Select(row => row.Span)).Sum(span => span.Count), StringComparer.Ordinal);
        return byRegion.Count == 0 ? null : new ReadOnlyDictionary<string, long>(byRegion);
    }

    internal IEnumerable<DmFirmHardwareShortage> FirmStockoutRows(int month)
    {
        foreach (string productId in _hardwareByProduct.Keys.Order(StringComparer.Ordinal))
        {
            var regions = ReadFirmStockout(productId);
            if (regions == null) continue;
            string vendor = FirmVendorForProduct(productId);
            foreach (var (region, units) in regions) yield return new(month, vendor, productId, region, units);
        }
    }
}

public partial class GameManager
{
    partial void ReadDmFirmHardwareStockout(string productId, int month, ref IReadOnlyDictionary<string, long> byRegion)
    {
        byRegion = null;
        if (month <= 0 || DynamicMarket?.Enterprise is not { } enterprise || FirmHardwareStockoutVendor(productId) is not string vendor) return;
        if (DynamicMarketMonth is { Retail: { Closed: true } } active && active.Month == month && enterprise.OpenMonth == month)
        {
            byRegion = active.UnitMarketEvidence.ReadFirmStockout(productId);
            return;
        }
        if (month > enterprise.LastCommittedMonth || enterprise.FirmHardwareShortages is not { } rows) return;
        var matching = rows.Where(row => row.Month == month && row.VendorId == vendor && row.ProductId == productId)
            .ToDictionary(row => row.Region, row => row.Units, StringComparer.Ordinal);
        if (matching.Count > 0) byRegion = new ReadOnlyDictionary<string, long>(matching);
    }

    private string FirmHardwareStockoutVendor(string productId)
    {
        const string prefix = "studio/";
        var vendor = DmUnitMarketEvidence.FirmVendorForProduct(productId);
        return vendor != null && Industry.CompanyRegister.Find(vendor[prefix.Length..]) > 0 ? vendor : null;
    }

    private void SealDmFirmHardwareStockout(DmCoreMonth active)
    {
        int month = active?.Month ?? GameMonth;
        if (DynamicMarket.Enterprise is not { } enterprise || enterprise.OpenMonth != month) return;
        var rows = enterprise.FirmHardwareShortages?.Where(row => row.Month >= (long)month - 2 && row.Month < month).ToList() ?? [];
        if (active?.Retail is { Closed: true })
            rows.AddRange(active.UnitMarketEvidence.FirmStockoutRows(month)
                .Where(row => FirmHardwareStockoutVendor(row.ProductId) == row.VendorId));
        enterprise.FirmHardwareShortages = rows.Count > 0 ? rows : null;
    }
}
