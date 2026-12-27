using System;
using System.Linq;
using System.Collections.Immutable;

public partial class GameManager
{
    private const string ClimateResearchDomain = "cooling";

    private bool CanResearchClimateEquipment(ThermalEquipment equipment) => !WorldTechnology.IsAvailable(equipment.Tech) &&
        WorldTechCatalog.PrerequisitesFor(equipment.Tech) is {} requirements && requirements.All(WorldTechnology.IsAvailable);

    private System.Collections.Generic.IEnumerable<ThermalEquipment> ClimateResearchCandidates() => ThermalData.Equipment.Values
        .Where(CanResearchClimateEquipment).OrderBy(e => e.ResearchCost).ThenBy(e => e.Tech, StringComparer.Ordinal);

    private ThermalEquipment NextClimateResearch() => ClimateResearchCandidates().FirstOrDefault();
    private ThermalEquipment NextPlayerClimateResearch() => ClimateResearchCandidates()
        .FirstOrDefault(e => AllowsResearchTarget(ClimateResearchDomain, e.Tech));

    private double PlayerCoolingResearchCredit(string id) => (Industry.Portfolio?.CoolingCredits?.GetValueOrDefault(id) ?? 0) +
        (HeatBook.ResearchCredit > 0 && NextClimateResearch()?.Tech == id ? HeatBook.ResearchCredit : 0);

    private void AdvanceClimateResearch(int close, double effectiveInvestment)
    {
        if (effectiveInvestment <= 0 || HeatBook.ResearchClose >= close || NextPlayerClimateResearch() is not {} target) return;
        var book = ReadCurrentPortfolio();
        var credits = book.CoolingCredits ?? ImmutableSortedDictionary.Create<string, double>(StringComparer.Ordinal);
        if (HeatBook.ResearchCredit > 0 && NextClimateResearch() is {} legacyTarget)
        {
            credits = credits.SetItem(legacyTarget.Tech, credits.GetValueOrDefault(legacyTarget.Tech) + HeatBook.ResearchCredit);
            HeatBook.ResearchCredit = 0;
        }
        double remaining = ApplyClimateResearch(target, credits.GetValueOrDefault(target.Tech) + effectiveInvestment, PlayerTechCompany,
            "player_research", close, FormattableString.Invariant($"research-portfolio/cooling/{close}/{target.Id}"));
        HeatBook.ResearchClose = close;
        Industry.Portfolio = book with { CoolingCredits = remaining > 0 ? credits.SetItem(target.Tech, remaining) : credits.Remove(target.Tech) };
    }

    // Both portfolios earn the same effective-work credits and face the same deterministic threshold.
    private double ApplyClimateResearch(ThermalEquipment target, double credit, string company, string source, int close, string receipt)
    {
        if (credit < target.ResearchCost) return credit;
        WorldTechnology.Record(new(target.Tech, company, WorldTechEvidenceKind.Actual, source, close, receipt));
        return credit - target.ResearchCost;
    }
}
