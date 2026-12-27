using System;
using System.Collections.Generic;
using System.Linq;

// Constant-size lifetime receipt. Older saves have no observed changes.
public sealed record CompetitorTierHistory(int Promotions, int Restructurings, int LastChangeMonth);

public sealed partial class CompetitorLegalCompany
{
    public CompetitorTierHistory TierHistory { get; set; }
    public int ProfitableServiceQuarters { get; set; }
}

public sealed partial record CompetitorClosure
{
    public CompetitorTierHistory TierHistory { get; init; }
}

public partial class GameManager
{
    public static EmpireKind EcoPopulationIndustry(string asset) => PopulationDepartment(asset);

    private readonly Dictionary<string, IndustryRivalFirm> _populationFirms = new(StringComparer.Ordinal);
    private void IndexPopulationFirms()
    {
        _populationFirms.Clear();
        foreach (var firm in MarketRivals.Firms) _populationFirms.TryAdd(firm.Name, firm);
    }

    private void RecordPopulationTier(CompetitorLegalCompany company, bool promoted)
    {
        var prior = company.TierHistory ?? new(0, 0, -1);
        company.TierHistory = new(prior.Promotions + (promoted ? 1 : 0),
            prior.Restructurings + (promoted ? 0 : 1), GameMonth);
        company.ProfitableServiceQuarters = 0;
    }

    // LastQuarterProfit already includes recognized service receipts. Never post them again.
    internal static bool ObserveServiceQuarter(CompetitorLegalCompany company, int quarter,
        double profit, int workers, long revenue)
    {
        if (company.LastSpecialistReviewQuarter == quarter) return false;
        bool earned = quarter > 0 && workers > 0 && double.IsFinite(profit) && profit > 0 &&
            revenue > 0 && !company.InRestructuring;
        int previous = company.LastSpecialistReviewQuarter == quarter - 1 ? company.ProfitableServiceQuarters : 0;
        company.ProfitableServiceQuarters = earned ? Math.Clamp(previous, 0, 1) + 1 : 0;
        company.LastSpecialistReviewQuarter = quarter;
        return company.ProfitableServiceQuarters >= 2;
    }

    private void ReviewNewPopulationRanks()
    {
        foreach (var company in Population.Active)
            if (company.Id > 0 && company.Tier == CompetitorTier.Specialist && company.Asset == "studio" &&
                company.RankedYears >= PopRules.RankYears && company.LastSpecialistReviewQuarter == RivalQuarter)
                PromotePopulationCompany(company);
    }

    private bool TryPopulationRecoveryAsset(CompetitorLegalCompany company, AIStudio studio,
        IndustryRivalFirm firm, out string asset)
    {
        var kind = company.Divisions[0].Kind;
        asset = kind switch {
            EmpireKind.Games => "studio", EmpireKind.Engine => "lab", EmpireKind.OS => "os",
            EmpireKind.Hardware => "hardware", EmpireKind.Fab => "foundry", EmpireKind.Cloud => "datacenter",
            EmpireKind.Store => "retail", EmpireKind.Legal => "npe", EmpireKind.Software => "software",
            EmpireKind.AdvancedPackaging => "packaging", EmpireKind.ArchitectureLab => "architecture_lab",
            EmpireKind.Compiler => "compiler", _ => null };
        if (asset == null || company.SoldDivisions.Contains(kind) || firm.EmpireHoldings.Any(h => h.Kind != kind)) return false;
        if (kind == EmpireKind.Games && studio.Releases.Count > 0) return true;
        var services = EcoVendorPerformance(company.Name);
        return services.Active > 0 || services.Delivered > 0 ||
            (kind != EmpireKind.Games && PopulationDepartment(company.Asset) == kind && studio.LastQuarterRevenue > 0);
    }
}
