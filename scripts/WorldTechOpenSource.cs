using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record OpenSourceNotice(string Technology, string Publisher, int ReleaseMonth, string Recipient, int Month, bool Adopted,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string ReleaseId = null);

public partial class IndustryCampaignData
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<OpenSourceNotice> OpenSourceNotices { get; set; }
}

public partial class GameManager
{
    private sealed record OpenSourceRules(int DeveloperFansPerTechnology);
    private static readonly Lazy<OpenSourceRules> OpenSourceBalance = new(() => {
        var rules = JsonSerializer.Deserialize<OpenSourceRules>(Godot.FileAccess.GetFileAsString(
            "res://scripts/world_tech/open_source.json"), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return rules is { DeveloperFansPerTechnology: > 0 } ? rules : throw new JsonException("Invalid open-source publication benefit");
    });

    private AIStudio OpenSourceStudio(string company) => _competitor?.OperatingStudios.FirstOrDefault(s => RivalTechCompany(s.Name) == company);

    internal bool PublishOpenTechnology(string publisher, string techId) =>
        PublishOpenTechnologies(publisher, [techId], WorldTechOpenSource.Release, "technology", true);

    private bool PublishOpenTechnologies(string publisher, IEnumerable<string> ids, string source, string edition, bool awardFans)
    {
        if (_gameOver || string.IsNullOrWhiteSpace(publisher)) return false;
        var studio = publisher == PlayerTechCompany ? null : OpenSourceStudio(publisher);
        if (publisher == PlayerTechCompany ? _fanMgr == null : studio == null) return false;
        var scoped = ids.ToHashSet(StringComparer.Ordinal);
        var eligible = PublishableOpenTechnologies(publisher).Where(scoped.Contains).ToArray();
        if (eligible.Length == 0) return false;

        int balance = studio?.Fans ?? _fanMgr.CasualFans;
        int perTech = awardFans ? OpenSourceBalance.Value.DeveloperFansPerTechnology : 0;
        var receipts = new List<WorldTechEvidence>(eligible.Length);
        foreach (var id in eligible) {
            var prior = WorldTechnology.ToSave().Evidence.Count(row => row.TechId == id && row.CompanyId == publisher && WorldTechOpenSource.IsPublication(row));
            int benefit = prior == 0 ? (int)Math.Min(perTech, (long)int.MaxValue - balance) : 0;
            balance += benefit;
            // Store the settled grant in the receipt so changing balance data cannot rewrite history.
            string receipt = FormattableString.Invariant($"open_source/release/{edition}/fans/{benefit}/{Uri.EscapeDataString(publisher)}/{prior}");
            receipts.Add(new(id, publisher, WorldTechEvidenceKind.Acquisition, source, GameMonth, receipt));
        }
        RecordIndustryEvidence(WorldTechnology, receipts);
        if (studio != null) studio.Fans = balance;
        else if (balance != _fanMgr.CasualFans) _fanMgr.ChangeFans(casual: balance - _fanMgr.CasualFans);
        return true;
    }

    private IEnumerable<string> PublishableOpenTechnologies(string publisher) =>
        WorldTechOpenSource.Publishable(WorldTechnology, publisher, GameMonth)
            .Where(id => F22RetainsCourtTechnologyTitle(publisher, id) &&
                !Industry.TechnologyLicenses.Any(contract => contract.TechId == id && contract.Seller == publisher &&
                contract.Exclusive && LicenseInForce(contract, GameMonth)));

    internal (WorldTechEvidence Release, float IntegrationCost, string Reason) PreviewOpenTechnologyAdoption(
        string recipient, string techId, string releaseId = null)
    {
        var studio = recipient == PlayerTechCompany ? null : OpenSourceStudio(recipient);
        if (_gameOver || ModDecisionReadOnly || (recipient != PlayerTechCompany && !CanOfferRivalTechnology(studio)))
            return (null, 0, Loc.Tr("fix.f16.unavailable"));
        var release = WorldTechnology.ToSave().Evidence.FirstOrDefault(row => row.TechId == techId &&
            WorldTechOpenSource.IsPublication(row) && (releaseId == null || row.EvidenceId == releaseId) &&
            WorldTechOpenSource.CanAdopt(WorldTechnology, row, recipient, GameMonth));
        if (release == null) return (null, 0, Loc.Tr("fix.f16.unavailable"));
        float cost = OpenIntegrationCost(techId);
        double cash = studio == null ? _res.Money - StudioDue : Math.Min(CompetitorInvestmentCash(studio),
            studio.Money - PopRules.ReservePerWorker * (double)studio.EmployeeCount);
        return (release, cost, cash < cost ? Loc.Tr("fix.f16.insufficient_cash") : null);
    }

    private static float OpenIntegrationCost(string techId) => (float)Math.Max(1,
        Math.Ceiling(EstimatedDevelopmentCost(techId) * ResearchDecisions.Value.OpenIntegrationCostShare));

    internal bool AdoptOpenTechnology(string recipient, string techId, string releaseId = null)
    {
        var (release, cost, reason) = PreviewOpenTechnologyAdoption(recipient, techId, releaseId);
        if (reason != null || release == null) return false;
        var undo = _closingMonth ? null : IndustryKernelMonthUndo.Begin(this);
        try {
            if (recipient == PlayerTechCompany) {
                if (!_res.SpendMoney(cost, "research", techId)) return false;
            } else OpenSourceStudio(recipient).PostCash(-cost, StudioCashKind.Expense, "open-integration/" + techId);
            if (!WorldTechOpenSource.Adopt(WorldTechnology, techId, recipient, GameMonth, release.EvidenceId))
                throw new InvalidOperationException("Open-source implementation changed during integration settlement.");
            return true;
        }
        catch { undo?.Restore(); throw; }
        finally { undo?.Release(); }
    }

    private bool WithdrawOpenTechnology(string techId, string releaseId = null) => !_gameOver && !_closingMonth && !ModDecisionReadOnly &&
        WorldTechnology.WithdrawPublication(techId, PlayerTechCompany, GameMonth, releaseId);

    private IEnumerable<string> EligibleOpenSourceRecipients(WorldTechEvidence release, IEnumerable<string> active) =>
        active.Where(id => WorldTechOpenSource.CanAdopt(WorldTechnology, release, id, GameMonth)).Order(StringComparer.Ordinal);

    private IEnumerable<string> PendingOpenSourceNotices(WorldTechEvidence release, IEnumerable<string> active)
    {
        var notified = (Industry.OpenSourceNotices ?? []).Where(n => n.Technology == release.TechId &&
            n.Publisher == release.CompanyId && n.ReleaseMonth == release.Month && (n.ReleaseId == null || n.ReleaseId == release.EvidenceId)).Select(n => n.Recipient).ToHashSet(StringComparer.Ordinal);
        return EligibleOpenSourceRecipients(release, active).Where(id => id != PlayerTechCompany && !notified.Contains(id));
    }

    internal static bool AcceptsOpenSourceNotice(double freeCash, double integrationCost, double expectedBenefit) =>
        freeCash >= integrationCost && expectedBenefit >= integrationCost && integrationCost > 0;

    private bool NotifyOpenTechnology(string techId, string releaseId = null)
    {
        if (_gameOver || _closingMonth || ModDecisionReadOnly ||
            !WorldTechnology.IsAvailable(techId)) return false;
        var release = WorldTechnology.ToSave().Evidence.FirstOrDefault(row => row.TechId == techId &&
            WorldTechOpenSource.IsPublication(row) && !WorldTechnology.IsPublicationWithdrawn(row) &&
            (releaseId == null || row.EvidenceId == releaseId) && row.Month <= GameMonth);
        if (release == null) return false;
        var names = TopologyCompanyNames(out var active);
        var recipients = PendingOpenSourceNotices(release, active).ToArray();
        if (recipients.Length == 0) return false;
        var rules = ResearchDecisions.Value;
        double integrationCost = OpenIntegrationCost(techId);
        string domain = WorldTechCatalog.BuiltIn.Find(techId)?.Domain;
        var demand = _competitor == null ? new Dictionary<string, double>(StringComparer.Ordinal) :
            FundedTechnologyDemand(0).Where(d => d.TechId == techId && d.Opportunity > 0)
                .GroupBy(d => TechParty(d.Buyer), StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Max(d => d.Opportunity), StringComparer.Ordinal);
        foreach (string recipient in recipients) {
            var studio = OpenSourceStudio(recipient);
            var company = PopulationCompany(names[recipient]);
            double cash = studio == null ? 0 : Math.Max(0, studio.Money - PopRules.ReservePerWorker * (double)studio.EmployeeCount);
            double fit = ResearchStrategicFit(domain, BoardFor(CompetitorCompanyId(names[recipient]))?.Dna, studio?.Strategy ?? AIStrategy.Balanced);
            double benefit = Math.Max(demand.GetValueOrDefault(recipient), cash * rules.OpenAdoptionCashShare * fit);
            bool adopt = studio is { EmployeeCount: > 0 } && company?.InRestructuring != true &&
                AcceptsOpenSourceNotice(cash, integrationCost, benefit) && AdoptOpenTechnology(recipient, techId, release.EvidenceId);
            (Industry.OpenSourceNotices ??= []).Add(new(techId, release.CompanyId, release.Month.Value, recipient, GameMonth, adopt, release.EvidenceId));
        }
        return true;
    }

    private static void ValidateOpenSourceNotices(IndustryCampaignData data, WorldTechState world, int month)
    {
        if (data.OpenSourceNotices == null) return;
        var evidence = world.ToSave().Evidence;
        var releases = evidence.Where(WorldTechOpenSource.IsPublication).ToLookup(e => (e.TechId, e.CompanyId, e.Month));
        var adoptions = evidence.Where(e => e.Source == WorldTechOpenSource.Adoption).Select(e => (e.TechId, e.CompanyId, e.Month)).ToHashSet();
        var keys = new HashSet<(string, string, int, string, string)>();
        foreach (var notice in data.OpenSourceNotices) {
            if (notice == null || string.IsNullOrWhiteSpace(notice.Recipient) || notice.Recipient == PlayerTechCompany ||
                notice.Recipient == notice.Publisher || notice.Month < notice.ReleaseMonth || notice.Month > month ||
                !releases[(notice.Technology, notice.Publisher, notice.ReleaseMonth)].Any(e => notice.ReleaseId == null || e.EvidenceId == notice.ReleaseId) ||
                !keys.Add((notice.Technology, notice.Publisher, notice.ReleaseMonth, notice.Recipient, notice.ReleaseId)) ||
                notice.Adopted && !adoptions.Contains((notice.Technology, notice.Recipient, notice.Month)))
                throw new JsonException("Invalid open-source notice");
        }
    }

    // An existing open-engine contract still conveys its use rights when its legacy
    // release has no publication receipt. Public components are delivered via the catalog.
    internal bool DeliverPublicEngineComponent(string recipient, string techId)
    {
        var release = WorldTechnology.ToSave().Evidence.FirstOrDefault(row => row.TechId == techId &&
            row.CompanyId == PlayerTechCompany && row.Source == WorldTechOpenSource.Engine && !WorldTechnology.IsPublicationWithdrawn(row));
        if (release == null) return false;
        if (WorldTechOpenSource.CanAdopt(WorldTechnology, release, recipient, GameMonth))
            AdoptOpenTechnology(recipient, techId, release.EvidenceId);
        return true;
    }

    // The research ending already pays its engine reputation award. Other publication
    // commands pay the same developer audience benefit as a standalone technology release.
    internal bool PublishOpenEngineTechnology(GameEngine engine, bool researchEnding = true)
    {
        if (engine is not { BizModel: EngineBizModel.OpenSource, IsDeveloping: false, IsDeprecated: false, Generation: > 0 }) return false;
        int slot = Engines.IndexOf(engine);
        return slot >= 0 && PublishOpenTechnologies(PlayerTechCompany, engine.AppliedTechs, WorldTechOpenSource.Engine,
            FormattableString.Invariant($"engine/{slot}"), !researchEnding);
    }

    internal bool PublishOpenCoreTechnology(IndustryOsRelease release)
    {
        if (release == null || !ReferenceEquals(release, OsProduct.Release) || release.Month != GameMonth) return false;
        string revision = release.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture);
        RecordInboxItem(release.Revision == 1 ? InboxEventKind.OsReleased : InboxEventKind.OsVersionReleased,
            "baseline:os", Founder.CompanyName, revision, detail: revision);
        return release.Distribution == IndustryOsDistribution.OpenCore &&
            PublishOpenTechnologies(PlayerTechCompany, OpenCoreTechIds(release), WorldTechOpenSource.Core,
                FormattableString.Invariant($"os/{release.Revision}"), true);
    }

    private static IEnumerable<string> OpenCoreTechIds(IndustryOsRelease release) => HardwareEngineeringBalance.Nodes.Value
        .Where(node => release.Plugins.HasFlag(node.Flag)).Select(node => "os." + node.Id);

    internal void AdoptOpenCoreTechnology(IndustryOsRelease release, string recipient)
    {
        if (release is not { Distribution: IndustryOsDistribution.OpenCore } || !ReferenceEquals(release, OsProduct.Release)) return;
        foreach (string id in OpenCoreTechIds(release)) AdoptOpenTechnology(recipient, id);
    }
}
