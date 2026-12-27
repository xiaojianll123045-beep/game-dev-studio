using System;
using System.Linq;
using System.Text.Json;
using WorldEconomy;

internal static class RegionalWageIndex
{
    private sealed record Settings(decimal Speed, decimal HiringWeight, decimal EmploymentWeight, decimal Floor, decimal Ceiling);
    private static readonly Lazy<Settings> Config = new(() => JsonSerializer.Deserialize<Settings>(
        FileAccess.GetFileAsString("res://scripts/world_economy/regional_wage_index.json")));

    internal static decimal Advance(Region region, long employed, long hired, decimal normalUnemployment, decimal priceLevel)
    {
        if (region.Workforce == 0) return region.WageMultiplier;
        var rules = Config.Value;
        decimal employment = employed / (decimal)region.Workforce;
        // Vouchers reconcile a net change, not gross hires. Limit short-run pressure from tiny samples.
        decimal hiring = Math.Min(.10m, hired / (decimal)region.Workforce);
        decimal realTarget = Math.Clamp(1 + rules.EmploymentWeight * (employment - (1 - normalUnemployment)) +
            rules.HiringWeight * hiring, rules.Floor, rules.Ceiling);
        // A broad labor market does not index every contract to a narrow retail-tech series.
        decimal priceTarget = Math.Clamp((decimal)Math.Sqrt((double)priceLevel), .75m, 1.35m);
        decimal target = realTarget * priceTarget;
        return Math.Clamp(decimal.Round(region.WageMultiplier + rules.Speed * (target - region.WageMultiplier), 6), rules.Floor, rules.Ceiling);
    }
}

public partial class GameManager
{
    private double CurrentRegionalWageIndex(string area)
    {
        int openingYear = _calendar.StartYear;
        double basis = EconomicRegionCatalog.IsEmerging(area) && HasIndustryCampaign
            ? OpeningRegionalRules.Regions.First(r => r.Id == area).Labor
            : OpeningSnapshot?.Area(area).LaborIndex ?? StaffPolicy.RegionalIndex(openingYear, area);
        return basis * (double)(EconomicRegion(area)?.Next.WageMultiplier ?? 1);
    }

    internal float RivalRegionalStartingPay(AIStudio studio) =>
        StaffPolicy.RoundWage(AIStudio.UnrankedSalary * (float)CurrentRegionalWageIndex(StudioOfficeRegion(studio) ?? HomeRegion));
}
