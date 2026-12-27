using System;
using System.Collections.Generic;
using System.Text.Json;

internal static class FixF24Regulation
{
    internal sealed record ExportRule(int From, string Source, string Destination, int MinimumTier,
        int PermitMonths, decimal PermitCost, bool Denied);
    internal sealed record SafetyMarket(int From, decimal CostScale, int ReviewMonths);
    internal sealed record SafetyCategory(decimal Cost, int Months);
    internal sealed record Configuration(int DefaultEnforcementYear, Dictionary<string, int> EnforcementYears,
        double BundleCoverage, int CleanMonths, int AdvancedEquipmentYear, ExportRule[] EquipmentSourceControls,
        Dictionary<string, SafetyMarket> SafetyMarkets, Dictionary<string, SafetyCategory> SafetyCategories,
        decimal SafetyReuseCostFactor, decimal ContractClaimMinimum, decimal LaborClaimMinimum,
        decimal ClaimFilingRate, decimal SettlementRate, int ClaimMonths, int ClaimFilingWindow);

    internal const string Path = "scripts/world_economy/fix_f24_regulation.json";
    private static readonly Lazy<Configuration> Config = new(() => JsonSerializer.Deserialize<Configuration>(
        Godot.FileAccess.GetFileAsString("res://" + Path)) ?? throw new InvalidOperationException(Path));
    internal static Configuration Rules => Config.Value;
}
