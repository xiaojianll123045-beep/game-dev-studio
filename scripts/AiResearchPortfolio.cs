using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ResearchPortfolio;

public sealed partial class CompetitorLegalCompany
{
    internal ResearchPolicy ResearchAllocation { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? ResearchAllocationSave
    {
        get => ResearchAllocation == null ? null : JsonSerializer.SerializeToElement(ResearchAllocation);
        set => ResearchAllocation = value?.Deserialize<ResearchPolicy>(PortfolioRules.ReadOptions);
    }

    internal void SetResearchAllocation(ResearchPolicy allocation) => ResearchAllocation = allocation;
}

public partial class GameManager
{
    private static string AiDivisionResearchDomain(EmpireKind kind) => kind switch {
        EmpireKind.ArchitectureLab or EmpireKind.Hardware or EmpireKind.Legal => CpuDomain,
        EmpireKind.Fab => ProcessDomain,
        EmpireKind.AdvancedPackaging => PackageDomain,
        EmpireKind.Compiler or EmpireKind.Engine => ToolsDomain,
        EmpireKind.OS => PortfolioOs,
        EmpireKind.Cloud => "cloud_and_virtualization",
        EmpireKind.Games => "game_genres_and_themes",
        _ => "software_engineering_methods"
    };

    private ResearchPolicy BuildAiResearchPolicy(int id, AIStudio studio, CompetitorLegalCompany company, IndustryRivalFirm firm)
    {
        var board = BoardFor(id);
        var species = board?.Species ?? (firm == null ? CompetitorSpeciesIdentity.FromLegacyProfile(null, company?.Asset) : RivalSpecies(firm));
        string asset = company?.Asset ?? firm?.Asset;
        string focus = company?.SoftwareOnly == true || (asset == null && firm == null) ? studio?.Strategy switch {
            AIStrategy.Aggressive => ToolsDomain,
            AIStrategy.Copycat => "software_engineering_methods",
            _ => "game_genres_and_themes"
        } : species switch {
            CompetitorSpecies.IDM_SILICON_TITAN or CompetitorSpecies.PURE_FOUNDRY_GIANT => ProcessDomain,
            CompetitorSpecies.ECOSYSTEM_HEGEMON => ToolsDomain,
            CompetitorSpecies.BLUE_OCEAN_TOYMASTER or CompetitorSpecies.FAST_FOLLOWER_CLONER => "display_and_graphics",
            _ => CpuDomain
        };
        if (board?.PilotWall is { Length: > 0 } wall && board.WallPhase < 2 &&
            WorldTechCatalog.BuiltIn.Find("frontier.wall." + wall) is {} frontier)
            focus = frontier.Domain;

        var weights = ResearchRules.DomainIds.ToDictionary(d => d, _ => Ratio.Zero, StringComparer.Ordinal);
        // Start with the same core disciplines as the existing legacy allocation. The company's
        // own staffed capabilities and strategic direction form the rest of its plan.
        var divisions = company?.Divisions ?? [];
        if (firm != null) {
            foreach (var legacy in ResearchRules.LegacyColumns)
                foreach (var row in legacy.Domains) weights[row.DomainId] += row.Share;
            weights["memory_and_storage"] += Ratio.One;
            weights["display_and_graphics"] += Ratio.One;
            weights[ClimateResearchDomain] += Ratio.One;
        }
        foreach (var division in divisions.Where(d => d.Staff > 0))
            weights[AiDivisionResearchDomain(division.Kind)] += division.Staff;
        // Existing competitor strategy determines the focus even when there is no signed work.
        weights[focus] += Math.Max(1, studio?.EmployeeCount ?? 0);
        Ratio total = weights.Values.Aggregate(Ratio.Zero, (sum, weight) => sum + weight);
        var domains = weights.Select(p => new DomainShare(p.Key, p.Value / total)).ToImmutableArray();
        var leads = domains.Where(d => !d.Share.Numerator.IsZero).Select(d => {
            var named = d.DomainId switch {
                PortfolioOs => EmpireKind.OS,
                "cloud_and_virtualization" => EmpireKind.Cloud,
                "game_genres_and_themes" => EmpireKind.Games,
                "software_engineering_methods" => EmpireKind.Software,
                _ => (EmpireKind?)null
            };
            var department = named.HasValue ? divisions.Find(x => x.Kind == named && x.Staff > 0) : null;
            department ??= RivalPaidResearchLead(company, d.DomainId);
            var lead = department != null ? PortfolioDivision(department.Kind) : new LeadId("company", "studio");
            return (Domain: d, Lead: lead);
        }).ToArray();
        var assignments = leads.GroupBy(d => d.Lead).SelectMany(group => {
            Ratio combined = group.Aggregate(Ratio.Zero, (sum, row) => sum + row.Domain.Share);
            return group.Select(row => new LeadAssignment(group.Key, row.Domain.DomainId, row.Domain.Share / combined));
        });
        return new(id, Math.Max(1, GameMonth + 1), BudgetMode.Fixed, 0, Ratio.Zero, domains, [..assignments]);
    }

    private ResearchPolicy ReadAiResearchPolicy(int id, AIStudio studio = null)
    {
        if (Industry.AiResearchPolicies.TryGetValue(id, out var policy)) return policy;
        var company = PopulationById(id);
        studio ??= company != null ? RivalStudio(company.Name) : _competitor?.Studios.Find(s =>
            IndustryReplay.StudioKey(s.Name) == Industry.CompanyRegister.Companies[id - 1]);
        var generated = BuildAiResearchPolicy(id, studio, company, FindRivalFirm(studio?.Name ?? company?.Name ?? ""));
        Industry.AiResearchPolicies = Industry.AiResearchPolicies.SetItem(id, generated);
        return generated;
    }

    private void ReviewAiResearchPortfolios()
    {
        if (_competitor == null) return;
        var saved = Industry.AiResearchPolicies;
        // After the month's operating and board close, changes take effect for the next close.
        foreach (var studio in _competitor.Studios.Where(s => s.IsOperating)) {
            int id = Industry.CompanyRegister.Find(IndustryReplay.StudioKey(studio.Name));
            if (id <= 0 || saved.TryGetValue(id, out var current) &&
                (current.EffectiveCloseMonth - 1) / 3 == GameMonth / 3) continue;
            saved = saved.SetItem(id, BuildAiResearchPolicy(id, studio, PopulationById(id), FindRivalFirm(studio.Name)));
        }
        Industry.AiResearchPolicies = saved;
    }

    private static void ValidateAiResearchPortfolios(IndustryCampaignData state, int month)
    {
        foreach (var (id, policy) in state.AiResearchPolicies) {
            if (id <= 0 || id > state.CompanyRegister.Companies.Count || policy == null || policy.CompanyId != id ||
                policy.EffectiveCloseMonth > month + 1 || policy.Mode != BudgetMode.Fixed || policy.FixedBudget != 0)
                throw new JsonException("Invalid AI research portfolio owner or period.");
            ResearchRules.CheckPolicy(policy);
            if (policy.Assignments.Select(a => a.DomainId).Distinct(StringComparer.Ordinal).Count() != policy.Assignments.Length ||
                policy.Assignments.Any(a => a.Lead != new LeadId("company", "studio") &&
                    (a.Lead.Kind != "division" || !Enum.TryParse<EmpireKind>(a.Lead.Id, out var kind) || kind.ToString() != a.Lead.Id)))
                throw new InvalidDataException("Invalid AI research portfolio lead.");
        }
    }

    private void UpdateRivalResearchAllocation(int id, AIStudio studio)
    {
        if (PopulationById(id) is not {} company || !ResearchRules.DomainIds.Contains(CpuDomain) ||
            company.ResearchAllocation?.EffectiveCloseMonth >= GameMonth) return;
        var old = company.ResearchAllocation;
        if (old != null && GameMonth % IntelConfig.Value.QuarterMonths != 0) return;
        string preferred = studio.Strategy switch {
            AIStrategy.Aggressive => CpuDomain,
            AIStrategy.Copycat => ProcessDomain,
            _ => ToolsDomain
        };
        Ratio Target(string domain) => domain == preferred ? new Ratio(3, 5) :
            domain == CpuDomain || domain == ProcessDomain || domain == ToolsDomain ? new Ratio(1, 5) : Ratio.Zero;
        var priorShares = old?.Domains.ToDictionary(row => row.DomainId, row => row.Share, StringComparer.Ordinal);
        var shares = ResearchRules.DomainIds.Select(domain => new DomainShare(domain,
            priorShares == null ? Target(domain) : (priorShares.GetValueOrDefault(domain, Ratio.Zero) * 3 + Target(domain)) / 4)).ToArray();
        var assignments = shares.Where(row => row.Share.CompareTo(Ratio.Zero) > 0)
            .Select(row => (row.DomainId, row.Share, Lead: RivalPaidResearchLead(company, row.DomainId)))
            .Where(row => row.Lead != null).GroupBy(row => row.Lead.Kind)
            .SelectMany(group => {
                var total = group.Aggregate(Ratio.Zero, (sum, row) => sum + row.Share);
                return group.Select(row => new LeadAssignment(new("division", group.Key.ToString()), row.DomainId, row.Share / total));
            });
        var allocation = new ResearchPolicy(id, GameMonth, BudgetMode.Fixed, 0, Ratio.Zero, [..shares], [..assignments]);
        ResearchRules.CheckPolicy(allocation);
        company.SetResearchAllocation(allocation);
    }
}
