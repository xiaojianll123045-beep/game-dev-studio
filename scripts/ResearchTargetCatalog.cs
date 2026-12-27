using System;
using System.Collections.Generic;
using System.Linq;
using ResearchPortfolio;

public partial class GameManager
{
    internal static bool IsPortfolioSoftwareTechnology(string id) => EmpireState.IsSoftwareResearchTechnology(EmpireRules.Value, id);

    private IEnumerable<string> PortfolioSoftwareCandidates(string domain) => Empire.Find(EmpireKind.Software) == null ? [] :
        Empire.SoftwareResearchCandidates(EmpireContext()).Where(id => WorldTechCatalog.BuiltIn.Find(id)?.Domain == domain);

    private string NextPortfolioSoftware(string domain) => PortfolioSoftwareCandidates(domain)
        .Where(id => AllowsResearchTarget(domain, id)).OrderBy(EstimatedDevelopmentCost).ThenBy(id => id, StringComparer.Ordinal).FirstOrDefault();

    private bool PrioritizeCooling(string domain) => domain == ClimateResearchDomain &&
        ResearchPriority(domain) is { } target && ClimateResearchCandidates().Any(e => e.Tech == target) && AllowsResearchTarget(domain, target);

    private double PortfolioSoftwareRemaining(string id) => Math.Max(0, EstimatedDevelopmentCost(id) -
        (Industry.IndependentResearch?.Projects.GetValueOrDefault(IndependentResearchProject.PortfolioId(id))?.PortfolioMonths
            ?.Sum(m => ResearchNumber(m.Allocation.EffectiveInvestment)) ?? 0));

    private void AdvancePortfolioSoftware(ResearchClose close, IReadOnlyDictionary<string, string> targets)
    {
        foreach (var row in close.Domains) {
            if (!targets.TryGetValue(row.DomainId, out string id) || FundPortfolioProject(id, close, row) == null ||
                PortfolioSoftwareRemaining(id) > 0 || !CanProveEmpireTechnology(id)) continue;
            var evidence = IndustryResearchEvidence(id, close.CloseMonth, "player/research/" + id);
            if (WorldTechnology.Record(evidence)) CompletePortfolioEngineering(evidence);
        }
    }
}
