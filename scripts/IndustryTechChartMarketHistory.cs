using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData
{
    // First month covered by SKU sampling, including months with zero sales.
    public int MarketDeviceHistoryFromMonth { get; set; } = 1;
    public int? FirstMarketDeviceSaleMonth { get; set; }
    public List<IndustryMarketDeviceSale> MarketDeviceSales { get; set; } = new();
}

// One retail close per SKU. A runout sale has a quantity even when the old model
// no longer has a contemporaneous performance quote. Company IDs survive liquidation.
public sealed record IndustryMarketDeviceSale([property: JsonRequired] int Month, [property: JsonRequired] int CompanyId,
    string Maker, [property: JsonRequired] int ModelQuarter, int Units, [property: JsonRequired] double? Performance);

public partial class GameManager
{
    private void RecordMarketDeviceSale(IndustryRivalFirm firm, int model, int units, double performance)
    {
        var sales = Industry.MarketDeviceSales;
        Industry.FirstMarketDeviceSaleMonth ??= GameMonth;
        int company = CompetitorCompanyId(firm.Name);
        for (int i = sales.Count - 1; i >= 0 && sales[i].Month == GameMonth; i--) {
            var previous = sales[i];
            if (previous.CompanyId != company || previous.ModelQuarter != model) continue;
            sales[i] = previous with { Units = checked(previous.Units + units), Performance = Math.Max(previous.Performance ?? 0, performance) };
            return;
        }
        sales.Add(new(GameMonth, company, firm.Name, model, units, performance));
    }

    // Serialized by the pre-kernel campaign writer. Other shapes keep the usual ledger checks.
    private static readonly string[] PreKernelCampaignFields = {
        "LastMonth", "Milestones", "Commerce", "Crisis", "Frontiers", "GarageContracts", "Governance", "Hardware",
        "MarketGrowthEnabled", "PhysicsBriefDelivered", "Pacing", "Rivals", "Technology"
    };

    private static bool HasUnobservedLegacyShipments(JsonElement saved, int lastClose, int saveMonth)
    {
        if (lastClose >= saveMonth || saved.EnumerateObject().Count() != PreKernelCampaignFields.Length ||
            !PreKernelCampaignFields.All(name => saved.TryGetProperty(name, out _))) return false;
        var rivals = saved.GetProperty(nameof(IndustryCampaignData.Rivals));
        if (rivals.ValueKind != JsonValueKind.Object || !rivals.TryGetProperty(nameof(IndustryRivalsData.Firms), out var firms) ||
            firms.ValueKind != JsonValueKind.Array) return false;
        // The old market could run independently of the campaign close. It stored only (FirstShipment, Players).
        bool unobserved = false;
        foreach (var firm in firms.EnumerateArray()) {
            if (firm.ValueKind != JsonValueKind.Object || !firm.TryGetProperty(nameof(IndustryRivalFirm.ShippedModels), out var models) ||
                models.ValueKind != JsonValueKind.Object) return false;
            foreach (var model in models.EnumerateObject()) {
                var row = model.Value;
                if (row.ValueKind != JsonValueKind.Object || row.EnumerateObject().Count() != 2 ||
                    !row.TryGetProperty(nameof(IndustryRivalModel.FirstShipment), out var first) || !first.TryGetInt32(out int month) ||
                    !row.TryGetProperty(nameof(IndustryRivalModel.Players), out var units) || !units.TryGetInt64(out long players) ||
                    !SavedMonth(month, saveMonth) || players < 0) return false;
                unobserved |= month > lastClose && players > 0;
            }
        }
        return unobserved;
    }

    private static void ValidateMarketDeviceSales(IndustryCampaignData state, JsonElement saved)
    {
        var sales = state.MarketDeviceSales ?? throw new JsonException("Null market device sales");
        bool hasStart = saved.TryGetProperty(nameof(state.FirstMarketDeviceSaleMonth), out _);
        bool hasSales = saved.TryGetProperty(nameof(state.MarketDeviceSales), out _);
        bool hasCoverage = saved.TryGetProperty(nameof(state.MarketDeviceHistoryFromMonth), out _);
        if ((hasCoverage && !hasStart) || ((hasCoverage || hasStart) && !hasSales))
            throw new JsonException("Missing market device history fields");

        int? first = sales.FirstOrDefault()?.Month;
        int from = state.MarketDeviceHistoryFromMonth;
        // SKU-only saves have no start marker: check all retail closes before inferring one.
        // The previous anchored format guarantees samples only from the first recorded sale.
        // If sampling did not exist yet, retain the old installed base and start next month.
        if (!hasCoverage && (hasStart || !hasSales))
            from = state.FirstMarketDeviceSaleMonth ?? checked(state.LastMonth + 1);
        if (from < 1 || (long)from > (long)state.LastMonth + 1 || first < from ||
            (hasStart && state.FirstMarketDeviceSaleMonth != first))
            throw new JsonException("Missing start of market device sales history");
        var totals = new Dictionary<int, long>();
        var carriedByMonth = state.AnnualHandoff?.Deliveries.Values.Where(row => row.RivalShipment && row.CloseMonth >= from)
            .GroupBy(row => row.CloseMonth).ToDictionary(group => group.Key, group => group.Sum(row => row.Units)) ?? new();
        var installed = new Dictionary<(int Company, int Model), long>();
        var models = new AnnualModelLookup(state);
        var deliveries = state.AnnualHandoff?.Deliveries.Values.Where(row => row.RivalShipment && row.CloseMonth >= from)
            .ToLookup(row => row.ProductId, StringComparer.Ordinal);
        var firms = state.Rivals.Firms.ToDictionary(f => f.Name, StringComparer.Ordinal);
        var seen = new HashSet<(int, int)>();
        int month = -1;
        foreach (var sale in sales) {
            if (sale == null || sale.Month < 1 || sale.Month > state.LastMonth || sale.Month < month ||
                sale.CompanyId <= 0 || string.IsNullOrWhiteSpace(sale.Maker) || sale.ModelQuarter < 0 ||
                sale.ModelQuarter > sale.Month / 3 && models.Find(sale.Maker, sale.ModelQuarter) == null || sale.Units <= 0 ||
                sale.Performance is double score && (!double.IsFinite(score) || score <= 0))
                throw new JsonException("Invalid market device sale");
            if (month != sale.Month) { seen.Clear(); month = sale.Month; }
            var sku = (sale.CompanyId, sale.ModelQuarter);
            string companyKey = state.Replay?.StudioKeys.GetValueOrDefault(sale.Maker) ?? sale.Maker;
            if (!seen.Add(sku) || state.CompanyRegister.Find(companyKey) != sale.CompanyId ||
                !firms.TryGetValue(sale.Maker, out var firm) || !firm.ShippedModels.TryGetValue(sale.ModelQuarter, out var model) ||
                model.FirstShipment > month)
                throw new JsonException("Unknown or duplicate historical market SKU");
            installed[sku] = installed.GetValueOrDefault(sku) + sale.Units;
            if (installed[sku] > model.TotalShipped) throw new JsonException("Historical sales exceed installed SKU units");
            totals[month] = totals.GetValueOrDefault(month) + sale.Units;
        }
        foreach (var close in state.Kernel.World.Where(w => w.Month >= from)) {
            totals.Remove(close.Month, out long units);
            carriedByMonth.Remove(close.Month, out long carried);
            if (checked(units + carried) != close.RivalShipments) throw new JsonException("Market device sales disagree with retail close");
        }
        if (totals.Count != 0 || carriedByMonth.Count != 0) throw new JsonException("Market device sale outside a settled month");
        foreach (var firm in state.Rivals.Firms) {
            string key = state.Replay?.StudioKeys.GetValueOrDefault(firm.Name) ?? firm.Name;
            int company = state.CompanyRegister.Find(key);
            foreach (var (model, shipment) in firm.ShippedModels) {
                if (shipment.FirstShipment < from) continue;
                long carried = deliveries != null && models.Find(firm.Name, model) is { } product
                    ? deliveries[product.Id].Sum(row => row.Units) : 0;
                if (installed.GetValueOrDefault((company, model)) + carried != shipment.TotalShipped)
                    throw new JsonException("Historical receipts disagree with SKU installed base");
            }
        }
        state.MarketDeviceHistoryFromMonth = from;
        if (!hasStart) state.FirstMarketDeviceSaleMonth = first;
    }
}
