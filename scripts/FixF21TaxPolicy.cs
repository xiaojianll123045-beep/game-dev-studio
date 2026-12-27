using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal sealed record FixF21TaxPolicy(int LossYears, decimal LossShare, decimal ResearchExtraDeduction,
    decimal RetailTax, decimal FinishedGoodsDuty, bool ValueAddedTax, bool CapitalizeDevelopment)
{
    internal static FixF21TaxPolicy Neutral { get; } = new(20, 1, 0, 0, 0, false, false);

    private sealed record Schedule(int FromYear, FixF21TaxPolicy Policy);
    private sealed record Settings(int DevelopmentLife, double OneTimeLicenseCollateralShare, Dictionary<string, Schedule[]> Regions);
    private static readonly Lazy<Settings> Rules = new(() =>
        JsonSerializer.Deserialize<Settings>(
            Godot.FileAccess.GetFileAsString("res://scripts/world_economy/fix_f21_tax.json")));

    internal static int DevelopmentLife => Rules.Value.DevelopmentLife;
    internal static double OneTimeLicenseCollateralShare => Rules.Value.OneTimeLicenseCollateralShare;
    internal static FixF21TaxPolicy For(string region, int year) =>
        (Rules.Value.Regions.GetValueOrDefault(region ?? "") ??
            Rules.Value.Regions.GetValueOrDefault(EconomicRegionCatalog.LegacyId(region) ?? ""))?.Where(row => row.FromYear <= year)
            .MaxBy(row => row.FromYear)?.Policy ?? Neutral;

    internal decimal IncludedRetailTax(decimal gross) => Math.Round(gross * RetailTax / (1 + RetailTax), 2);
}

public sealed record FixF21TaxStatement(decimal LossCarryforward = 0, decimal PrepaidIncomeTax = 0, decimal ResearchTaxSavings = 0,
    decimal RetailGross = 0, decimal RetailTax = 0, decimal PlatformRemittance = 0, decimal CustomsDuty = 0,
    decimal ForeignExchangeGain = 0, decimal CurrentYearLoss = 0, decimal ImportVatPaid = 0, decimal ImportVatRecovered = 0,
    decimal ImportVatReceivable = 0)
{
    public decimal RetailNet => RetailGross - RetailTax;
}
