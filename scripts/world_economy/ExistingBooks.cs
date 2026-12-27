using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace WorldEconomy;

internal sealed record Rules(int Version, decimal PriceSpeed, decimal MaxPriceMove, decimal QuoteFloor, decimal QuoteCeiling,
    decimal StockCoverTarget, decimal SlackTarget, decimal PriceFallScale, decimal LeverageScale, decimal DefaultScale,
    decimal VacancyTarget, decimal VacancyScale, decimal ContractionScale, decimal ExitScale, decimal MemoryWeight,
    decimal Enter, decimal Leave, decimal RentSpeed, decimal ConfidenceSpeed, decimal UnemploymentTarget,
    decimal BaseAnnualRate, decimal CreditSpread, decimal ObservationNoise, decimal CreditGrowthScale, decimal DeviceBase, decimal GameBase, decimal ChipBase, decimal EquitySensitivity, decimal PriceWarShare)
{
    public EconomyIncidentRules Incidents { get; init; }
    public FixF21MonetaryRules Monetary { get; init; }

    internal static Rules Read(string json)
    {
        var rules = JsonSerializer.Deserialize<Rules>(json, new JsonSerializerOptions { RespectRequiredConstructorParameters = true }) ?? throw new ArgumentException("Missing rules");
        static bool Unit(decimal x) => x is >= 0 and <= 1;
        if (rules.PriceWarShare is <=0 or >1 || rules.DeviceBase<=0 || rules.GameBase<=0 || rules.ChipBase<=0 || rules.EquitySensitivity<=0 || rules.Version != 1 || rules.QuoteFloor is <= 0 or > 1 || rules.QuoteCeiling < 1 || rules.MaxPriceMove is <= 0 or >= 1 ||
            rules.StockCoverTarget < 0 || rules.PriceFallScale <= 0 || rules.LeverageScale <= 0 || rules.DefaultScale <= 0 ||
            rules.SlackTarget >= 1 || rules.VacancyScale <= 0 || rules.ContractionScale <= 0 || rules.ExitScale <= 0 || rules.PriceSpeed <= 0 || rules.CreditGrowthScale <= 0 ||
            rules.Enter <= rules.Leave || rules.MemoryWeight == 0 || !new[] { rules.SlackTarget, rules.VacancyTarget,
                rules.MemoryWeight, rules.Enter, rules.Leave, rules.RentSpeed, rules.ConfidenceSpeed, rules.UnemploymentTarget,
                rules.BaseAnnualRate, rules.CreditSpread, rules.ObservationNoise }.All(Unit)) throw new ArgumentException("Invalid rules");
        if (rules.Incidents is { Valid: false }) throw new ArgumentException("Invalid industry incident rules");
        return rules;
    }
}

internal static class ExistingBooks
{
    // Catch a scope/period mismatch before Finance or Chronicle can republish it as another month.
    private static void SameMonth(VoucherId id, int month)
    {
        if (id.Close != month) throw new ArgumentException("Receipt/close mismatch");
    }
    internal static Voucher Finance(VoucherId id, Area area, IndustryKernelStatement s, string exactClosing = null)
    {
        SameMonth(id, s.Month);
        static bool Wide(double value) => Math.Abs(value) >= (double)decimal.MaxValue;
        if (exactClosing != null && (Wide(s.Opening) || Wide(s.Closing) || Wide(s.Receipts) || Wide(s.Payments) ||
            Wide(s.Debt) || Wide(s.Capex) || Wide(s.Profit) || Wide(s.Interest)))
            return new(id, area, new WideCompanyAccounts(s.Opening, s.Closing, s.Receipts, s.Payments, s.Debt, s.Capex, s.Profit, s.Interest, exactClosing));
        return new(id, area, new CompanyAccounts((decimal)s.Opening, (decimal)s.Closing, (decimal)s.Receipts,
            (decimal)s.Payments, (decimal)s.Debt, (decimal)s.Capex, (decimal)s.Profit, (decimal)s.Interest));
    }
    // The caller supplies the destination and class from the source transaction. Mixed-region totals require a split upstream.
    // Capture immediately after Sell, before campaign code replaces HardwareGross with a wallet delta.
    internal static Voucher DirectRetail(VoucherId id, Area area, Product product, IndustryHardwareSale sale)
    {
        SameMonth(id, sale.Month);
        return new(id, area, new Sale(product, sale.Orders, sale.Units, (decimal)sale.HardwareGross));
    }
    // Use the per-region sell-through, not the consolidated game row or separately posted distributor/royalty cash.
    // Unserved orders must come from the associated demand book. Gray units are already in Units.
    internal static Voucher Distribution(VoucherId id, Product product, DistributionReceipt receipt, long orders)
    {
        SameMonth(id, receipt.Month);
        if (!EconomicRegionCatalog.IsActive(receipt.Region)) throw new ArgumentException("Unknown destination");
        var area = Enum.Parse<Area>(receipt.Region);
        return new(id, area, new Sale(product, orders, receipt.Units, (decimal)receipt.Gross));
    }
    // A single regional slice at fulfillment. RegionalSales has quantities, no regional revenue or unfilled orders.
    internal static Voucher RivalRetail(VoucherId id, Area area, Product product, CompetitorManufacturingBook book,
        long regionalOrders, decimal regionalSellThrough)
    {
        SameMonth(id, book.MarketMonth);
        if (!IndustryDistributionState.Regions.Contains(area.ToString()) || book.RegionalSales.Values.Sum(v => (long)v) != book.Sales || regionalOrders > book.RetailOrders)
            throw new ArgumentException("Missing or inconsistent regional retail close");
        return new(id, area, new Sale(product, regionalOrders, book.RegionalSales.GetValueOrDefault(area.ToString()), regionalSellThrough));
    }
}
