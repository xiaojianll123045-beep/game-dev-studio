using System;
using System.Linq;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using ResearchPortfolio;

// Keep the settled domain allocation after the rolling portfolio statements expire.
internal sealed record PortfolioResearchMonth(int Month, DomainClose Allocation, ImmutableArray<ReleasedGrant> Grants);

public sealed partial class IndependentResearchProject
{
    internal const string PortfolioMethod = "research_portfolio";
    internal static string PortfolioId(string tech, string route = null) => "research/player/portfolio/" + tech +
        (route == null ? "" : "/" + route);
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal List<PortfolioResearchMonth> PortfolioMonths { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string PortfolioRoute { get; set; }

    internal void ValidatePortfolioProject()
    {
        if (LegalCompanyId != 0 || CompanyId != GameManager.PlayerTechCompany || (ProjectId != PortfolioId(TechId) && ProjectId != PortfolioId(TechId, PortfolioRoute)) ||
            Status is not ("active" or "completed") || Payments.Count != 0 || Attempts.Count != 0 ||
            PortfolioMonths is not { Count: > 0 } months || months[0]?.Month < SignedMonth ||
            months[^1]?.Month != LastWorkedMonth || CompletedMonth < LastWorkedMonth)
            throw new JsonException("Invalid player portfolio research project");
        string domain = WorldTechCatalog.BuiltIn.Find(TechId)?.Domain;
        bool kernel = TechId.StartsWith("os.", StringComparison.Ordinal);
        if (domain == null || (PortfolioRoute != null ? TechId != "industry.wall.compat" ||
            !TechRoadmap.ByRoute.TryGetValue(PortfolioRoute, out var proposal) || proposal.Id != "compat" :
            !kernel && !TechTreeData.AllTech.ContainsKey(TechId) && !GameManager.IsPortfolioSoftwareTechnology(TechId))) throw new JsonException("Invalid portfolio research target");
        if (Status == "completed" && (EvidenceId != (PortfolioRoute != null ? "industry.route:" + PortfolioRoute :
            kernel ? "industry.kernel:" + TechId[3..] : "player/research/" + TechId) ||
            !kernel && CompletedMonth != LastWorkedMonth)) throw new JsonException("Invalid portfolio completion receipt");
        int previous = 0;
        foreach (var payment in months) {
            if (payment?.Allocation is not {} row || payment.Month <= previous || row.DomainId != domain ||
                row.PortfolioPaid < 0 || row.GrantPaid == null || row.EffectiveInvestment == null || row.EffectiveInvestment.Numerator.IsZero ||
                !row.HasActiveLead || row.ResearchHours == null || row.ResearchHours.Numerator.IsZero ||
                row.Capacity == null || row.Capacity.Numerator.IsZero || payment.Grants.IsDefault ||
                payment.Grants.Any(g => g == null || string.IsNullOrEmpty(g.ReceiptId) || g.CompanyId != LegalCompanyId ||
                    g.CloseMonth != payment.Month || g.DomainId != domain || g.Amount == null) ||
                payment.Grants.Select(g => g.ReceiptId).Distinct(StringComparer.Ordinal).Count() != payment.Grants.Length ||
                payment.Grants.Aggregate(Ratio.Zero, (total, g) => total + g.Amount).CompareTo(row.GrantPaid) != 0 ||
                row.PortfolioPaid == 0 && row.GrantPaid.Numerator.IsZero) throw new JsonException("Invalid portfolio research allocation");
            previous = payment.Month;
        }
    }
}

public partial class GameManager
{
    internal IndependentResearchProject FundPortfolioProject(string tech, ResearchClose close, DomainClose row,
        string route = null, int? signedMonth = null)
    {
        if (row.EffectiveInvestment.Numerator.IsZero) return null;
        // A preview has the same shape. Only a posted statement can fund work.
        if (close.CompanyId != 0 || close.CloseMonth != GameMonth || !ReferenceEquals(Industry.Portfolio.Closed.LastOrDefault(), close) ||
            !close.Domains.Contains(row) || WorldTechCatalog.BuiltIn.Find(tech)?.Domain != row.DomainId ||
            !row.HasActiveLead || row.PortfolioPaid == 0 && row.GrantPaid.Numerator.IsZero)
            throw new InvalidOperationException("Research requires a settled, funded domain allocation");
        var book = ResearchBook;
        string id = IndependentResearchProject.PortfolioId(tech, route);
        string legacyId = IndependentResearchProject.PortfolioId(tech);
        if (route != null && book.Projects.GetValueOrDefault(legacyId)?.PortfolioRoute == route) id = legacyId;
        // A repeated close can pick the next eligible technology after the first one finishes.
        if (book.Projects.Values.Any(p => p.PortfolioMonths is { Count: > 0 } months &&
            p.LastWorkedMonth == close.CloseMonth && months[^1].Allocation.DomainId == row.DomainId)) return null;
        if (!book.Projects.TryGetValue(id, out var project)) {
            project = book.Open(id, 0, PlayerTechCompany, tech, IndependentResearchProject.PortfolioMethod, signedMonth ?? close.CloseMonth);
            project.PortfolioMonths = new();
            project.PortfolioRoute = route;
        }
        if (project.Status != "active") return null;
        if (project.LastWorkedMonth > close.CloseMonth || project.PortfolioRoute != route)
            throw new InvalidOperationException("Conflicting portfolio research allocation");
        project.PortfolioMonths.Add(new(close.CloseMonth, row, [..close.Grants.Where(g => g.DomainId == row.DomainId)]));
        project.LastWorkedMonth = close.CloseMonth;
        AttestPortfolioResearchers(route ?? tech, close, row.DomainId);
        return project;
    }

    private static void ValidatePortfolioEvidence(IndustryCampaignData campaign, WorldTechState world, int month)
    {
        if (campaign.IndependentResearch is not {} book) return;
        var projects = book.Projects.Values.Where(p => p.Method == IndependentResearchProject.PortfolioMethod).ToArray();
        if (projects.Length == 0) return;
        if (campaign.Portfolio is not {} portfolio || portfolio.Closed.IsDefaultOrEmpty)
            throw new JsonException("Missing settled portfolio statements");
        var closes = portfolio.Closed.ToDictionary(c => c.CloseMonth);
        var evidence = world.ToSave().Evidence.ToHashSet();
        var assigned = new HashSet<(int, string)>();
        foreach (var project in projects) {
            if (project.LastWorkedMonth > month || project.CompletedMonth > month) throw new JsonException("Future portfolio research");
            foreach (var payment in project.PortfolioMonths) {
                var row = payment.Allocation;
                if (!assigned.Add((payment.Month, row.DomainId))) throw new JsonException("Portfolio allocation assigned twice");
                if (!closes.TryGetValue(payment.Month, out var close)) {
                    if (payment.Month > portfolio.Closed[^1].CloseMonth - 36) throw new JsonException("Missing portfolio research month");
                    continue;
                }
                var posted = close.Domains.Single(r => r.DomainId == row.DomainId);
                var grants = close.Grants.Where(g => g.DomainId == row.DomainId).ToArray();
                if (row.PortfolioPaid != posted.PortfolioPaid || row.GrantPaid.CompareTo(posted.GrantPaid) != 0 ||
                    row.EffectiveInvestment.CompareTo(posted.EffectiveInvestment) != 0 || row.Capacity.CompareTo(posted.Capacity) != 0 ||
                    row.ResearchHours.CompareTo(posted.ResearchHours) != 0 || row.HasActiveLead != posted.HasActiveLead ||
                    grants.Length != payment.Grants.Length || !grants.Zip(payment.Grants).All(pair =>
                        pair.First.ReceiptId == pair.Second.ReceiptId && pair.First.Amount.CompareTo(pair.Second.Amount) == 0))
                    throw new JsonException("Project allocation differs from settled portfolio");
            }
            if (project.CompletedMonth is not int done) continue;
            if (!evidence.Contains(IndustryResearchEvidence(project.TechId, done, project.EvidenceId)))
                throw new JsonException("Missing portfolio research discovery");
            if (project.PortfolioRoute is {} route && (!campaign.Technology.Decisions.Contains(new IndustryTechDecision(
                "compat", route, project.SignedMonth, done)) || !evidence.Contains(IndustryResearchEvidence(TechRoadmap.DisplayRoute(route), done, project.EvidenceId))))
                throw new JsonException("Missing compatibility route qualification");
        }
    }

    private void CompletePortfolioEngineering(WorldTechEvidence evidence, string route = null)
    {
        var projects = Industry.IndependentResearch?.Projects;
        var project = projects?.GetValueOrDefault(IndependentResearchProject.PortfolioId(evidence.TechId, route));
        if (project == null && route != null &&
            projects?.GetValueOrDefault(IndependentResearchProject.PortfolioId(evidence.TechId)) is { } legacy && legacy.PortfolioRoute == route)
            project = legacy;
        // An in-flight project from an older save can have a completion without itemized portfolio funding.
        if (project is { Status: "active" }) project.Complete(evidence.Month.Value, evidence.EvidenceId);
    }

    private void AdvancePortfolioProjects(ResearchClose receipt, HashSet<string> studioDomains,
        IReadOnlyDictionary<string,(HardwareEngineeringNode Node, IndustryHardwareBlueprint Board)> osTargets)
    {
        var book = Industry.Portfolio;
        var credits = book.OsCredits ?? ImmutableSortedDictionary.Create<string,Ratio>(StringComparer.Ordinal);
        Ratio cost = ResearchFraction(HardwareEngineeringBalance.Get("osResearchCost"));
        Ratio researchSpeed = ResearchFraction(SuccessionResearchSpeed);
        foreach (var row in receipt.Domains) {
            if (!osTargets.TryGetValue(row.DomainId,out var target)) continue;
            Ratio credit = credits.GetValueOrDefault(target.Node.Id, Ratio.Zero);
            if (!row.EffectiveInvestment.Numerator.IsZero) {
                if (FundPortfolioProject("os." + target.Node.Id, receipt, row) == null) continue;
                credit += row.EffectiveInvestment * researchSpeed;
            }
            var poaching = cost * ResearchFraction(PoachingResearchProgress(PlayerTechCompany, "os." + target.Node.Id));
            if (!credit.Numerator.IsZero && (credit + poaching).CompareTo(cost) >= 0 &&
                BeginPortfolioOsResearch(target.Node,target.Board)) credit = Ratio.Zero;
            if (credit.Numerator.IsZero) credits = credits.Remove(target.Node.Id);
            else credits = credits.SetItem(target.Node.Id,credit.CompareTo(cost)>0 ? cost : credit);
        }
        Industry.Portfolio = book with { OsCredits = credits.Count == 0 ? null : credits };
        _techMgr.AdvancePortfolioStudioResearch(receipt, TechRoadmap.Balance.BudgetUnit, studioDomains);
    }
    private static string PortfolioOsDomain(string node) => WorldTechCatalog.BuiltIn.Find("os." + node)?.Domain ?? PortfolioOs;

    private Dictionary<string,(HardwareEngineeringNode Node, IndustryHardwareBlueprint Board)> PortfolioOsTargets(string routeDomain)
    {
        var candidates = new Dictionary<string,(HardwareEngineeringNode, IndustryHardwareBlueprint)>(StringComparer.Ordinal);
        foreach (var item in PortfolioOsCandidates())
            if (item.Domain != routeDomain && AllowsResearchTarget(item.Domain, "os." + item.Node.Id))
                candidates.TryAdd(item.Domain, (item.Node, item.Board));
        return candidates;
    }

    private IEnumerable<(string Domain, HardwareEngineeringNode Node, IndustryHardwareBlueprint Board)> PortfolioOsCandidates()
    {
        if (Engineering.ResearchDue >= 0) yield break;
        var targets = EngineeringDevices().Where(t=>!t.Archived && (t.Id!="draft" || OsHardwareReady(t.Board)))
            .OrderByDescending(t=>t.Id==OsProduct.Target).ThenBy(t=>t.Id,StringComparer.Ordinal).ToArray();
        foreach (var node in HardwareEngineeringBalance.Nodes.Value) {
            string domain = PortfolioOsDomain(node.Id);
            foreach (var target in targets) {
                if (!OsResearchQualified(node,target.Board)) continue;
                yield return (domain, node, target.Board);
                break;
            }
        }
    }

    private IEnumerable<(string Id, string Name)> ResearchTargetCandidates(string domain)
    {
        foreach (var project in PlayerProductResearchTargets(domain)) yield return project;
        foreach (var os in PortfolioOsCandidates().Where(row => row.Domain == domain))
            yield return ("os." + os.Node.Id, OsText("node." + os.Node.Id));
        foreach (var tech in _techMgr.PortfolioStudioCandidates(domain)) yield return (tech.Id, tech.Name);
        foreach (string id in PortfolioSoftwareCandidates(domain)) yield return (id, TechnologyMarketTitle(id));
        if (domain == ClimateResearchDomain)
            foreach (var cooling in ClimateResearchCandidates()) yield return (cooling.Tech, OpenSourceTechName(cooling.Tech));
    }

    private bool HasCurrentResearchPriority(string domain) => ResearchPriority(domain) is { } priority &&
        ResearchTargetCandidates(domain).Any(row => row.Id == priority);

    private string ResearchPriority(string domain) => Industry.Portfolio?.Targets?.GetValueOrDefault(domain)?.Priority;

    internal bool AllowsResearchTarget(string domain, string id)
    {
        var choice = Industry.Portfolio?.Targets?.GetValueOrDefault(domain);
        if (choice == null) return true;
        if (choice.Excluded.Contains(id)) return false;
        return id == choice.Priority || !HasCurrentResearchPriority(domain);
    }

    private void SetResearchTargets(string domain, string priority, ImmutableSortedSet<string> excluded, int quotedMonth,
        IndustryTechnologyState state)
    {
        if (quotedMonth != GameMonth || !ReferenceEquals(state, IndustryTech) || _closingMonth || _gameOver || ModDecisionReadOnly) return;
        if (priority != null && !ResearchTargetCandidates(domain).Any(row => row.Id == priority)) return;
        var book = ReadCurrentPortfolio();
        var targets = book.Targets ?? ImmutableSortedDictionary.Create<string, ResearchTargetChoice>(StringComparer.Ordinal);
        targets = priority == null && excluded.Count == 0 ? targets.Remove(domain) : targets.SetItem(domain, new(priority, excluded));
        Industry.Portfolio = book with { Targets = targets.Count == 0 ? null : targets };
    }
    private static string PortfolioRouteDomain(TechRoute route)
    {
        var proposal = TechRoadmap.ByRoute[route.Id];
        return WorldTechCatalog.BuiltIn.Find("industry.wall." + proposal.Id)?.Domain ?? PortfolioArchitecture;
    }
}

public partial class TechManager
{
    internal IEnumerable<TechInfo> PortfolioStudioCandidates(string domain) => TechTreeData.AllTech.Values
        .Where(t => t.RequiredManMonths > 0 && WorldTechCatalog.BuiltIn.Find(t.Id)?.Domain == domain &&
            !IsResearched(t.Id) && ResearchPrerequisitesAvailable(t.Id))
        .OrderBy(t=>t.RequiredManMonths).ThenBy(t=>t.Id,StringComparer.Ordinal);

    internal TechInfo? NextPortfolioStudioResearch(string domain) => PortfolioStudioCandidates(domain)
        .Where(t => _gm.AllowsResearchTarget(domain, t.Id) &&
            (AppliedResearchCatalog.Find(t.Id) == null || _gm.IsAppliedResearchPriority(domain, t.Id)))
        .Select(t => (TechInfo?)t).FirstOrDefault();

    internal void AdvancePortfolioStudioResearch(ResearchClose close, double budgetPerManMonth, HashSet<string> domains)
    {
        // Freeze the target choices before applying this month's completions, so siblings cannot cascade.
        var jobs = close.Domains.Where(d => domains.Contains(d.DomainId) && !d.EffectiveInvestment.Numerator.IsZero)
            .Select(d=>(Target:NextPortfolioStudioResearch(d.DomainId), Row:d)).Where(p=>p.Target.HasValue).ToArray();
        foreach (var job in jobs) {
            var target = job.Target.Value;
            var project = _gm.FundPortfolioProject(target.Id, close, job.Row);
            if (project == null) continue;
            double paidWork = GameManager.ResearchNumber(job.Row.EffectiveInvestment) / budgetPerManMonth * _gm.SuccessionResearchSpeed;
            // The paid budget cannot substitute for the qualified worker-hours actually settled.
            if (AppliedResearchCatalog.Find(target.Id) != null)
                paidWork = Math.Min(paidWork, GameManager.ResearchNumber(job.Row.Capacity) * _gm.SuccessionResearchSpeed);
            float work = (float)Math.Min(target.RequiredManMonths, ResearchProgress.GetValueOrDefault(target.Id) + paidWork);
            ResearchProgress[target.Id] = work;
            if (work >= target.RequiredManMonths) TryCompleteResearch(target.Id, project);
        }
    }
}
