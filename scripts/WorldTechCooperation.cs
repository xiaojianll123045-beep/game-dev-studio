using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

public sealed record JointPortTerms(string TechId, string LeadOwner, string CoOwner) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (string.IsNullOrWhiteSpace(TechId) || LeadOwner == null || !LeadOwner.StartsWith("studio/", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(LeadOwner["studio/".Length..]) || CoOwner != GameManager.PlayerTechCompany)
            throw new JsonException("Invalid joint port ownership clause");
    }
}
public sealed record MemoryStudyResult(string ProjectId, int ReleaseMonth, float WorkingSetGB, float BudgetGB);

public sealed record InstitutionGrant(string TechId, string LeadOwner, string CoOwner, int Signed, int FirstReview,
    int End, long Fee, double MaximumMemoryRatio) : IJsonOnDeserialized
{
    public int? Closed { get; set; }
    public MemoryStudyResult Result { get; set; }
    internal string Receipt => FormattableString.Invariant($"cooperation/grant/{Signed}/{TechId}");

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (string.IsNullOrWhiteSpace(TechId) || LeadOwner != GameManager.MemoryInstitute || CoOwner != GameManager.PlayerTechCompany ||
            Signed < 0 || FirstReview <= Signed || End < FirstReview || Fee <= 0 ||
            !double.IsFinite(MaximumMemoryRatio) || MaximumMemoryRatio <= 0 || MaximumMemoryRatio > 1 ||
            (Closed.HasValue && (Closed < FirstReview || (Result == null && Closed <= End))) ||
            (Result is {} r && (Closed == null || string.IsNullOrWhiteSpace(r.ProjectId) || r.ReleaseMonth <= Signed ||
                r.ReleaseMonth > End || r.ReleaseMonth > Closed || !Accepts(r.WorkingSetGB, r.BudgetGB))))
            throw new JsonException("Invalid funded memory study");
    }

    internal bool Accepts(float used, float budget) => float.IsFinite(used) && float.IsFinite(budget) &&
        used > 0 && budget > 0 && used <= MaximumMemoryRatio * budget;
}

public partial class IndustryCampaignData
{
    private List<InstitutionGrant> _institutionGrants;
    // Omit the empty ledger in careers that have never commissioned a study.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<InstitutionGrant> InstitutionGrants {
        get => _institutionGrants;
        set {
            if (value != null && (value.Any(g => g == null) || value.Zip(value.Skip(1)).Any(pair =>
                    pair.First.Closed == null || pair.First.Closed > pair.Second.Signed || pair.First.Signed >= pair.Second.Signed)))
                throw new JsonException("Overlapping institution grants");
            _institutionGrants = value;
        }
    }
}

public partial class GameManager
{
    internal const string MemoryInstitute = "institution/computing-lab";
    private const string CooperationPrefix = "industry.cooperation.";
    private sealed record CooperationRules(string[] PortTechnologies, string[] MemoryTechnologies, long GrantFee,
        int GrantMonths, int FirstReviewMonths, int ReviewVariationMonths, double MaximumMemoryRatio);
    private static readonly Lazy<CooperationRules> Cooperation = new(() => {
        var rules = JsonSerializer.Deserialize<CooperationRules>(FileAccess.GetFileAsString("res://scripts/world_tech/cooperation.json"),
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { RespectRequiredConstructorParameters = true });
        if (rules == null || !ValidTargets(rules.PortTechnologies) || !ValidTargets(rules.MemoryTechnologies) || rules.GrantFee <= 0 ||
            rules.FirstReviewMonths <= 0 || rules.ReviewVariationMonths < 0 || (long)rules.FirstReviewMonths + rules.ReviewVariationMonths > rules.GrantMonths ||
            rules.MaximumMemoryRatio is <= 0 or > 1) throw new JsonException("Invalid technology cooperation terms");
        return rules;
        static bool ValidTargets(string[] ids) => ids is { Length: > 0 } && ids.All(TechTreeData.AllTech.ContainsKey) && ids.Distinct().Count() == ids.Length;
    });

    private string NextCooperationTech(string[] targets) => targets.FirstOrDefault(id => !WorldTechnology.CanUse(PlayerTechCompany, id) &&
        WorldTechCatalog.PrerequisitesFor(id) is {} prerequisites && prerequisites.All(WorldTechnology.IsAvailable));

    // Called only by a delivered project. The performing partner authors the result. The signed co-owner receives rights on delivery.
    private static WorldTechEvidence[] CooperationEvidence(string techId, string method, string resultId,
        int month, string leadOwner, string coOwner) => [
            new(techId, leadOwner, WorldTechEvidenceKind.Actual, method, month, resultId + "/result", coOwner),
            new(techId, coOwner, WorldTechEvidenceKind.Acquisition, method, month, resultId + "/rights", leadOwner)];

    internal static void RecordCooperationResult(WorldTechState world, string techId, string method, string resultId,
        int month, string leadOwner, string coOwner) => RecordIndustryEvidence(world,
            CooperationEvidence(techId, method, resultId, month, leadOwner, coOwner));

    internal static void ValidateWorldTechCooperation(IndustryCampaignData data, WorldTechState world, int month)
    {
        ValidateDirectedJointResearch(data, world, month);
        ValidateF16IndustryRecords(data, world, month);
        ValidateOpenSourceNotices(data, world, month);
        var published = world.ToSave().Evidence.Where(row => row.Source == "institution_research").ToHashSet();
        foreach (var grant in data.InstitutionGrants ?? Enumerable.Empty<InstitutionGrant>()) {
            if (grant.Signed > month || grant.Closed > month) throw new JsonException("Future institution contract or settlement");
            if (grant.Result == null) continue;
            foreach (var expected in CooperationEvidence(grant.TechId, "institution_research", grant.Receipt, grant.Closed.Value, grant.LeadOwner, grant.CoOwner))
                if (!published.Remove(expected)) throw new JsonException("Missing institution research ownership receipt");
        }
        if (published.Count != 0) throw new JsonException("Institution research without a funded result");
    }

    private IEnumerable<AIStudio> PortResearchPartners() => (_competitor?.OperatingStudios ?? []).Where(CanOfferRivalTechnology)
        .Where(s => DipPair(RivalPlayer, s.Name)?.CaseUntil is null or 0)
        .OrderBy(s => RivalTechCompany(s.Name), StringComparer.Ordinal);

    private string CooperationPartnerName(string owner) => _competitor.Studios.FirstOrDefault(s => RivalTechCompany(s.Name) == owner)?.Name
        ?? owner["studio/".Length..];

    private void SettleJointPort(GameProject port, CommissionOrder order)
    {
        if (order.JointResearch is not {} terms || !JointCommissionPartnerEligible(terms) || !order.Delivered || order.WorkMonths <= 0 ||
            port.PostRelease != PostReleaseType.Port || port.Platform != Platform.Console || port.DevProgress < 1) return;
        string receipt = "cooperation/port/" + port.DesktopId;
        RecordCooperationResult(WorldTechnology, terms.TechId, "joint_development", receipt, order.Received, terms.LeadOwner, terms.CoOwner);
        RecordIndustryMilestone(receipt, CooperationPrefix + "port.delivered", port.Name);
    }

    private InstitutionGrant QuoteInstitutionGrant()
    {
        if (!CommissionMarketOpen || _gameOver || Industry.InstitutionGrants?.LastOrDefault() is { Closed: null }) return null;
        var rules = Cooperation.Value;
        string tech = NextCooperationTech(rules.MemoryTechnologies);
        if (tech == null) return null;
        var seed = Industry.Replay.DomainSeed(FormattableString.Invariant($"cooperation/memory/{tech}/{GameMonth}"));
        int review = checked(GameMonth + rules.FirstReviewMonths + (int)(seed % (1UL + (uint)rules.ReviewVariationMonths)));
        return new(tech, MemoryInstitute, PlayerTechCompany, GameMonth, review, checked(GameMonth + rules.GrantMonths), rules.GrantFee, rules.MaximumMemoryRatio);
    }

    private bool SignInstitutionGrant(InstitutionGrant quote)
    {
        if (quote == null || quote != QuoteInstitutionGrant() || !_res.SpendMoney(quote.Fee, "research", null, "industry.cooperation.grant")) return false;
        (Industry.InstitutionGrants ??= new()).Add(quote);
        return true;
    }

    private void SettleInstitutionGrant()
    {
        if (Industry.InstitutionGrants?.LastOrDefault() is not { Closed: null } grant || GameMonth < grant.FirstReview) return;
        // The release register freezes these meters at shipment. A later release within the funded term can qualify after a failed trial.
        var sample = _devMgr.ReleasedGameSources().Where(p => GameDevManager.UsesFullProduction(p) && p.OriginalReleaseMonth > grant.Signed &&
            p.OriginalReleaseMonth <= Math.Min(GameMonth, grant.End) && p.PerformanceSpec != null && p.PerformanceSprintCompleted &&
            grant.Accepts(p.MemoryUsage, p.PlatformMemoryLimit)).OrderBy(p => p.OriginalReleaseMonth).ThenBy(p => p.DesktopId, StringComparer.Ordinal).FirstOrDefault();
        if (sample != null) {
            RecordCooperationResult(WorldTechnology, grant.TechId, "institution_research", grant.Receipt, GameMonth, grant.LeadOwner, grant.CoOwner);
            grant.Result = new(sample.DesktopId, sample.OriginalReleaseMonth, sample.MemoryUsage, sample.PlatformMemoryLimit);
            grant.Closed = GameMonth;
            RecordIndustryMilestone(grant.Receipt, CooperationPrefix + "published", sample.Name);
        } else if (GameMonth > grant.End) {
            grant.Closed = GameMonth;
            RecordIndustryMilestone(grant.Receipt, CooperationPrefix + "expired");
        }
    }

    private static string CooperationText(string key, params object[] args) => Loc.TrF(CooperationPrefix + key, args);
    private static string CooperationTechName(string id) => TechTreeData.AllTech.TryGetValue(id, out var info) ? info.Name : id;

    private void AddInstitutionGrant(VBoxContainer parent, Action refresh)
    {
        var last = Industry.InstitutionGrants?.LastOrDefault();
        var quote = QuoteInstitutionGrant();
        if (last == null && quote == null) return;
        var card = WorkspaceUi.Card(parent);
        WorkspaceUi.Heading(card, CooperationText("grant"));
        if (last != null) {
            card.AddChild(WorkspaceUi.Text(CooperationText("terms", CooperationTechName(last.TechId), last.Fee, CommissionDate(last.FirstReview),
                CommissionDate(last.End), last.MaximumMemoryRatio), 13));
            if (last.Result is {} r) card.AddChild(WorkspaceUi.Text(CooperationText("measurement", CommissionDate(last.Closed.Value), r.WorkingSetGB, r.BudgetGB), 13));
            else if (last.Closed.HasValue) card.AddChild(WorkspaceUi.Text(CooperationText("expired"), 13));
        }
        if (quote == null) return;
        card.AddChild(WorkspaceUi.Text(CooperationText("terms", CooperationTechName(quote.TechId), quote.Fee, CommissionDate(quote.FirstReview),
            CommissionDate(quote.End), quote.MaximumMemoryRatio), 13));
        GovernanceButton(card, CooperationText("sign"), () => {
            if (!SignInstitutionGrant(quote)) ShowToast(CooperationText("grant"), GT("unavailable"), DeskGold);
            refresh();
        }, _res.Money >= quote.Fee);
    }

    private void AddJointPortOption(VBoxContainer card, GameProject original, CommissionOrder quote, Action refresh)
    {
        string tech = NextCooperationTech(Cooperation.Value.PortTechnologies);
        var partners = PortResearchPartners().ToArray();
        if (tech == null || partners.Length == 0) return;
        AddDirectedJointPort(card, original, QuoteCommission(original, quote.Service, false), tech, partners, refresh);
    }
}

public partial class GameManager
{
    private bool ProposeDirectedJointPort(GameProject project, CommissionOrder quote, string tech, AIStudio partner) =>
        quote != null && tech != null && partner != null &&
        PlaceCommission(project, quote, new(tech, TechParty(partner), PlayerTechCompany), partner);

    private void AddDirectedJointPort(Container parent, GameProject project, CommissionOrder quote, string tech,
        AIStudio[] partners, Action refresh)
    {
        var picker = OpenSourcePicker(parent, NegotiationText("partner"));
        foreach (var partner in partners) picker.AddItem(partner.Name);
        picker.Select(0);
        var submit = WorkspaceUi.ActionButton("", () =>
        {
            if (!ProposeDirectedJointPort(project, quote, tech, partners[picker.Selected]))
                ShowToast(CooperationText("port"), NegotiationText("declined"), DeskGold);
            refresh();
        });
        submit.Disabled = !_res.CanAffordRecruitment(quote.Fee);
        void Describe() => submit.Text = CooperationText("port.quote", partners[picker.Selected].Name,
            CooperationTechName(tech), quote.Fee, CommissionDate(quote.Scheduled));
        picker.ItemSelected += _ => Describe();
        Describe();
        parent.AddChild(submit);
    }

    private (string Outbound, string Inbound) DirectedCrossLicenseTerms(AIStudio partner)
    {
        if (!CanOfferRivalTechnology(partner) || DipPair(RivalPlayer, partner.Name) is { } relation &&
            (relation.CaseUntil > 0 || relation.Pacts(GameMonth).HasFlag(CompetitorPact.CrossLicense))) return default;
        string company = TechParty(partner);
        var offered = LicensableTechnology(PlayerTechCompany, company).Where(id => TechnologyLicenseSlot(PlayerTechCompany, company, id, false)).ToHashSet();
        string outbound = FundedTechnologyDemand(0).Where(d => d.Buyer == partner && d.Opportunity > 0 && offered.Contains(d.TechId))
            .OrderByDescending(d => d.Opportunity).ThenBy(d => d.TechId, StringComparer.Ordinal).Select(d => d.TechId).FirstOrDefault();
        string inbound = LicensableTechnology(company, PlayerTechCompany).FirstOrDefault(id => TechnologyLicenseSlot(company, PlayerTechCompany, id, false));
        return (outbound, inbound);
    }

    private bool SignDirectedCrossLicense(AIStudio partner, string outbound, string inbound, int month)
    {
        if (_closingMonth || ModDecisionReadOnly || _gameOver || month != GameMonth || outbound == null || inbound == null ||
            DirectedCrossLicenseTerms(partner) != (outbound, inbound)) return false;
        int end = checked(month + (int)DipRule("licenseMonths"));
        string company = TechParty(partner);
        var undo = IndustryKernelMonthUndo.Begin(this);
        try
        {
            RecordIndustryEvidence(WorldTechnology, [Transfer(outbound, PlayerTechCompany, company), Transfer(inbound, company, PlayerTechCompany)]);
            return true;
        }
        catch { undo.Restore(); throw; }
        finally { undo.Release(); }

        WorldTechEvidence Transfer(string id, string seller, string buyer) => new(id, buyer, WorldTechEvidenceKind.Acquisition,
            "cross_license", month, FormattableString.Invariant($"cross-license/{Uri.EscapeDataString(company)}/{month}/{Uri.EscapeDataString(buyer)}"),
            seller, LicenseEndMonth: end);
    }

    private void AddDirectedTechnologyCooperation(Container parent)
    {
        AddDirectedJointResearch(parent);
        var partners = PortResearchPartners().Select(partner => (Partner: partner, Terms: DirectedCrossLicenseTerms(partner)))
            .Where(pair => pair.Terms.Outbound != null && pair.Terms.Inbound != null).ToArray();
        int month = GameMonth;
        if (partners.Length > 0)
        {
            var card = WorkspaceUi.Card(parent);
            WorkspaceUi.Heading(card, NegotiationText("cross_license"));
            var picker = OpenSourcePicker(card, NegotiationText("partner"));
            foreach (var (partner, terms) in partners) picker.AddItem(partner.Name + " · " +
                TechnologyMarketTitle(terms.Outbound) + " ⇄ " + TechnologyMarketTitle(terms.Inbound));
            picker.Select(0);
            card.AddChild(WorkspaceUi.Text(NegotiationText("months", (int)DipRule("licenseMonths"))));
            card.AddChild(WorkspaceUi.ActionButton(NegotiationText("propose_cross_license"), () =>
            {
                var (partner, terms) = partners[picker.Selected];
                if (!SignDirectedCrossLicense(partner, terms.Outbound, terms.Inbound, month))
                    ShowToast(TechText("licensing"), NegotiationText("declined"), DeskGold);
                ShowIndustryDesk("rivals");
            }));
        }
        string tech = NextCooperationTech(Cooperation.Value.PortTechnologies);
        var projects = CommissionProjects().Where(CanOrderConsolePort).ToArray();
        var candidates = PortResearchPartners().ToArray();
        if (tech == null || projects.Length == 0 || candidates.Length == 0) return;
        var joint = WorkspaceUi.Card(parent);
        WorkspaceUi.Heading(joint, CooperationText("port"));
        var titles = OpenSourcePicker(joint, CooperationText("port"));
        foreach (var project in projects) titles.AddItem(project.Name);
        titles.Select(0);
        var form = WorkspaceUi.Stack(); joint.AddChild(form);
        void Select()
        {
            WorkspaceUi.Clear(form);
            var project = projects[titles.Selected];
            AddDirectedJointPort(form, project, QuoteCommission(project, CommissionService.ConsolePort, false), tech, candidates,
                () => ShowIndustryDesk("rivals"));
        }
        titles.ItemSelected += _ => Select();
        Select();
    }
}
