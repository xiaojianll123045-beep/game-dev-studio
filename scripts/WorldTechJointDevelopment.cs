using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

public sealed record DirectedJointResearch(string Partner, string Tech, int Signed, int Due, double PlayerCost, double PartnerCost,
    int? Closed = null, bool Published = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Work = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double PlayerWork = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double PartnerWork = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? LastWorkMonth = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string Sponsor = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string Owner { get; init; }
    internal string Lead => Owner ?? Sponsor ?? GameManager.PlayerTechCompany;
    internal string Receipt => FormattableString.Invariant($"joint-research/{Uri.EscapeDataString(Partner)}/{Signed}/{Tech}{(Sponsor == null ? "" : "/" + Uri.EscapeDataString(Sponsor))}");
}

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<DirectedJointResearch> DirectedResearch { get; set; }
}

public partial class GameManager
{
    private static bool IsDirectedJointTarget(WorldTechDefinition definition) =>
        TechTreeData.AllTech.TryGetValue(definition.Id, out var tech) && tech.RequiredManMonths > 0 ||
        IsPortfolioSoftwareTechnology(definition.Id);

    private IEnumerable<string> DirectedJointTargets(AIStudio partner, string sponsor = PlayerTechCompany)
    {
        string company = TechParty(partner);
        return WorldTechCatalog.BuiltIn.Definitions.Where(def =>
                IsDirectedJointTarget(def) &&
                !WorldTechnology.CanUse(sponsor, def.Id) && !WorldTechnology.CanUse(company, def.Id) &&
                def.Prerequisites.All(WorldTechnology.IsAvailable) &&
                Industry.DirectedResearch?.Any(p => p.Tech == def.Id && p.Closed == null &&
                    (p.Lead == sponsor || p.Partner == sponsor || p.Lead == company || p.Partner == company)) != true)
            .Select(def => def.Id).Order(StringComparer.Ordinal);
    }

    private DirectedJointResearch QuoteDirectedJointResearch(AIStudio partner, string tech)
    {
        var rules = ResearchDecisions.Value;
        double total = Math.Ceiling(EstimatedDevelopmentCost(tech));
        double player = Math.Ceiling(total * rules.JointCostShare);
        double work = Math.Max(2, Math.Ceiling(total / TechRoadmap.Balance.BudgetUnit));
        int months = FixF16Rules.ProjectMonths(work / 2, F16Development.Value.ResearchTeam);
        return new(TechParty(partner), tech, GameMonth, checked(GameMonth + months), player, Math.Max(1, total - player), Work: work);
    }

    internal static bool AcceptsJointResearch(double freeCash, double cost, double riskTolerance, double strategicFit) =>
        double.IsFinite(cost) && cost > 0 && riskTolerance > 0 && strategicFit > 0 && cost <= freeCash * riskTolerance * strategicFit;

    private DirectedJointResearch AvailableDirectedJointResearch(AIStudio partner, string tech)
    {
        if (partner == null || !PortResearchPartners().Contains(partner) || !DirectedJointTargets(partner).Contains(tech)) return null;
        var quote = QuoteDirectedJointResearch(partner, tech);
        if (!CanReserveJointResearch(quote) || !JointResearchPartnerAccepts(partner, quote) ||
            !CanPostResearchSpend(quote.PlayerCost)) return null;
        return quote;
    }

    private bool ProposeDirectedJointResearch(AIStudio partner, string tech, int quoteMonth)
    {
        if (_closingMonth || _gameOver || ModDecisionReadOnly || quoteMonth != GameMonth ||
            AvailableDirectedJointResearch(partner, tech) is not { } quote) return false;
        var undo = IndustryKernelMonthUndo.Begin(this);
        try {
            if (!_res.PostExactCorporateCash(-(decimal)quote.PlayerCost, "research", "industry.cooperation.joint.title")) return false;
            partner.PostCash(-quote.PartnerCost, StudioCashKind.Contract, quote.Receipt, exact: -(decimal)quote.PartnerCost);
            (Industry.DirectedResearch ??= []).Add(quote);
            return true;
        }
        catch { undo.Restore(); throw; }
        finally { undo.Release(); }
    }

    private bool CanPostResearchSpend(double cash) => cash > 0 && cash < (double)decimal.MaxValue && _res.AvailableForBank((decimal)cash) >= (decimal)cash;

    private static double ResearchStrategicFit(string domain, double[] dna, AIStrategy fallback = AIStrategy.Balanced)
    {
        if (dna == null) return fallback switch {
            AIStrategy.Aggressive => 1.2, AIStrategy.Copycat => .75, AIStrategy.NicheHunter => 1.05, _ => 1
        };
        int focus = domain switch {
            "processor_architecture" or "process_technology" or "cooling" or "memory_and_storage" or "packaging_and_integration" => 1,
            PortfolioOs or PortfolioTools or "wired_networking" or "wireless_networking" or "software_engineering_methods" => 4,
            _ => 2
        };
        return .5 + dna[focus];
    }

    private void SettleDirectedJointResearch()
    {
        if (Industry.DirectedResearch is not {} projects) return;
        for (int i = 0; i < projects.Count; i++) {
            var project = projects[i];
            if (project.Closed.HasValue || project.Signed >= GameMonth || project.LastWorkMonth >= GameMonth) continue;
            if (project.Work <= 0) project = project with { Work = Math.Max(2, Math.Ceiling(EstimatedDevelopmentCost(project.Tech) / TechRoadmap.Balance.BudgetUnit)) };
            var partner = OpenSourceStudio(project.Partner);
            var leadStudio = project.Lead == PlayerTechCompany ? null : OpenSourceStudio(project.Lead);
            bool leadEligible = project.Owner != null
                ? leadStudio is { IsOperating: true, EmployeeCount: > 0 } && !CourtFrozen(leadStudio.Name)
                : project.Sponsor == null || CanOfferRivalTechnology(leadStudio);
            bool eligible = CanOfferRivalTechnology(partner) && leadEligible;
            if (eligible) {
                double lead = JointResearchMonthlyWork(project, project.Lead);
                double vendor = JointResearchMonthlyWork(project, project.Partner);
                project = project with {
                    PlayerWork = FixF16Rules.CreditWork(project.PlayerWork, lead, project.Work / 2),
                    PartnerWork = FixF16Rules.CreditWork(project.PartnerWork, vendor, project.Work / 2), LastWorkMonth = GameMonth
                };
            }
            bool publish = eligible && project.PlayerWork + project.PartnerWork >= project.Work && CanProveEmpireTechnology(project.Tech);
            if (!publish && eligible && GameMonth < (long)project.Due + F16Development.Value.GraceMonths) {
                projects[i] = project;
                continue;
            }
            if (publish)
                RecordCooperationResult(WorldTechnology, project.Tech, "joint_development", project.Receipt, GameMonth, project.Partner, project.Lead);
            projects[i] = project with { Closed = GameMonth, Published = publish };
            RecordIndustryMilestone(project.Receipt, CooperationPrefix + (publish ? "joint.published" : "joint.expired"),
                TechnologyMarketTitle(project.Tech));
        }
    }

    private static void ValidateDirectedJointResearch(IndustryCampaignData data, WorldTechState world, int month)
    {
        var evidence = world.ToSave().Evidence.Where(e => e.Source == "joint_development" &&
            e.EvidenceId.StartsWith("joint-research/", StringComparison.Ordinal)).ToHashSet();
        var receipts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var project in data.DirectedResearch ?? []) {
            if (project == null || string.IsNullOrWhiteSpace(project.Partner) || project.Partner == PlayerTechCompany ||
                project.Owner != null && (project.Partner == project.Owner || !ValidReverseEngineeringCompany(project.Owner) || project.Owner == PlayerTechCompany) ||
                WorldTechCatalog.BuiltIn.Find(project.Tech) == null || project.Signed < 0 || project.Signed > month ||
                project.Due <= project.Signed || !double.IsFinite(project.PlayerCost) || project.PlayerCost <= 0 ||
                !double.IsFinite(project.PartnerCost) || project.PartnerCost <= 0 || project.Closed <= project.Signed || project.Closed > month ||
                !double.IsFinite(project.Work) || project.Work < 0 || !double.IsFinite(project.PlayerWork) || !double.IsFinite(project.PartnerWork) ||
                project.PlayerWork < 0 || project.PartnerWork < 0 || project.PlayerWork > project.Work / 2 || project.PartnerWork > project.Work / 2 ||
                project.LastWorkMonth <= project.Signed || project.LastWorkMonth > month || project.Sponsor == project.Partner ||
                project.Published && !project.Closed.HasValue || !receipts.Add(project.Receipt)) throw new JsonException("Invalid directed joint research");
            if (project.Published)
                foreach (var expected in CooperationEvidence(project.Tech, "joint_development", project.Receipt, project.Closed.Value, project.Partner, project.Lead))
                    if (!evidence.Remove(expected)) throw new JsonException("Missing directed joint research rights");
        }
        if (evidence.Count != 0) throw new JsonException("Unfunded directed joint research rights");
    }

    private void AddDirectedJointResearch(Container parent)
    {
        var card = WorkspaceUi.Card(parent);
        WorkspaceUi.Heading(card, CooperationText("joint.title"));
        var partners = PortResearchPartners().Select(p => (Studio: p, Targets: DirectedJointTargets(p).ToArray()))
            .Where(p => p.Targets.Length > 0).ToArray();
        foreach (var project in (Industry.DirectedResearch ?? []).Where(p => p.Closed == null && p.Lead == PlayerTechCompany))
            card.AddChild(WorkspaceUi.Text(CooperationText("joint.active", CooperationPartnerName(project.Partner),
                TechnologyMarketTitle(project.Tech), CommissionDate(project.Due))));
        if (partners.Length == 0) { card.AddChild(WorkspaceUi.Text(CooperationText("joint.none"))); return; }
        var partner = OpenSourcePicker(card, NegotiationText("partner"));
        foreach (var p in partners) partner.AddItem(p.Studio.Name);
        partner.Select(0);
        var target = OpenSourcePicker(card, CooperationText("joint.target"));
        var terms = WorkspaceUi.Text("");
        card.AddChild(terms);
        int month = GameMonth;
        var propose = WorkspaceUi.ActionButton(CooperationText("joint.propose"), () => {
            var p = partners[partner.Selected];
            bool signed = ProposeDirectedJointResearch(p.Studio, p.Targets[target.Selected], month);
            ShowIndustryDesk("rivals");
            ShowToast(CooperationText("joint.title"), signed ? CooperationText("joint.signed") : NegotiationText("declined"), DeskGold);
        });
        card.AddChild(propose);
        void UpdateTerms() {
            var p = partners[partner.Selected];
            var quote = QuoteDirectedJointResearch(p.Studio, p.Targets[target.Selected]);
            terms.Text = CooperationText("joint.terms", quote.PlayerCost, quote.PartnerCost, CommissionDate(quote.Due));
            propose.Disabled = AvailableDirectedJointResearch(p.Studio, p.Targets[target.Selected]) == null;
        }
        void UpdateTargets() {
            target.Clear();
            foreach (string id in partners[partner.Selected].Targets) target.AddItem(TechnologyMarketTitle(id));
            target.Select(0);
            UpdateTerms();
        }
        partner.ItemSelected += _ => UpdateTargets();
        target.ItemSelected += _ => UpdateTerms();
        UpdateTargets();
    }
}
