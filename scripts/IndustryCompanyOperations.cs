using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// Civil identity and the firm's money continue to belong to the register and studio.
public sealed record CompanyOffice(string Region, string Source);
public sealed partial class CompetitorLegalCompany
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public CompanyOffice RegisteredOffice { get; set; }
}
public sealed partial record CompetitorClosure
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public CompanyOffice RegisteredOffice { get; init; }
}
public sealed record CompanyResearchDebit([property: JsonRequired] int CompanyId, [property: JsonRequired] string Domain, [property: JsonRequired] string Operation,
    [property: JsonRequired] int SignedMonth, [property: JsonRequired] double Paid);
public sealed partial class EconomicMonth
{
    // Absent on old closes. An empty list is an observed complete period with no debits.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<CompanyResearchDebit> ResearchDebits { get; set; }
}

internal sealed record CompanyDivisionRef(int CompanyId, EmpireKind Division, int Staff);
internal sealed record CompanyDomainShare(string Domain, double Planned, double Share, CompanyDivisionRef Lead, double LeadTimeShare);
internal sealed record CompanyResearchView(int ClosedMonth, double? Paid, double? LegacyVouchedProjectDebits, int PlanMonth, double Planned,
    CompanyDomainShare[] Domains, CompanyResearchDebit[] Debits);
internal sealed record CompanyProductRef(string Book, string Id, string Title, int? Due, int? FirstSale,
    IndustryStudioDistribution Distribution = null, int? MaskRevision = null, int? Inventory = null,
    IndustryHardwareLot[] InTransit = null, string[] Technologies = null);
internal sealed record CompanyProjectRef(string Book, string Id, int? Start, int? Due, double? Budget, double? Spent, string Target);
internal sealed record CompanyOperations(int Id, string RegisteredKey, string Name, string Status, int? Founded,
    int? Closed, int? FounderParentId, int? ControllerId, double? Cash, int Month, double? OperatingIncome,
    CompanyResearchView Research, CompanyOffice Office, int? Staff, long? OperatingSeats, CompanyDivisionRef[] Divisions,
    WorldTechEvidence[] Technology, CompanyProjectRef[] Projects, CompanyProductRef[] Products);

public partial class GameManager
{
    private const string CpuDomain = "processor_architecture", ProcessDomain = "process_technology",
        ToolsDomain = "compilers_and_development_tools", PackageDomain = "packaging_and_integration";
    private static readonly Lazy<string[]> CompanyDomains = new(() => WorldTechCatalog.BuiltIn.Definitions
        .Select(d => d.Domain).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());

    private CompanyOffice ResolveCompanyOffice(CompetitorLegalCompany c) =>
        ResolveCompanyOffice(c, OpeningRivalSeed(), Industry.CompanyRegister.Companies[c.Id-1], CampaignStartYear);

    private static CompanyOffice ResolveCompanyOffice(CompetitorLegalCompany c, int seed, string registeredKey, int year, int? originalRegionCount = null)
    {
        var primary = PopulationDepartment(c.Asset);
        var division = c.Divisions.OrderByDescending(d => d.Kind == primary).ThenBy(d => d.Kind)
            .FirstOrDefault(d => EconomicRegionCatalog.LegacyId(d.Hub) != null);
        if (division != null) return new(EconomicRegionCatalog.ResolveRegion(division.Hub), "division/" + division.Kind);
        // Same quarter-zero region draw as MigratePopulationExchange. Detached load already has the
        // canonical key. RivalDraw would consult the currently running career's display-name map.
        uint hash = unchecked((uint)seed * 16777619u);
        foreach (char ch in registeredKey) hash = unchecked((hash ^ ch) * 16777619u);
        int index = (int)((hash ^ (hash >> 16)) % (uint)(originalRegionCount ?? EconomicRegionCatalog.LegacyIds.Count));
        string region = EconomicRegionCatalog.LegacyIds[index];
        if (region == EconomicRegionCatalog.LegacyEmergingId && originalRegionCount == null) {
            // Hold the former global five-way draw fixed. Only subdivide the former EM draw.
            double roll = unchecked(hash * 2246822519u) / 4294967296d;
            foreach (string child in EconomicRegionCatalog.EmergingIds) {
                region = child;
                roll -= EmpireRegionalEconomyData.PopulationShare(child, year);
                if (roll < 0) break;
            }
        }
        return new(EconomicRegionCatalog.ResolveRegion(region), "entry-region-rule");
    }

    private static void ValidateCompanyOperations(IndustryCampaignData data)
    {
        bool ValidOffice(CompanyOffice office) => office == null || EconomicRegionCatalog.IsActive(office.Region) &&
            (office.Source == "entry-region-rule" || Enum.GetValues<EmpireKind>().Any(k => office.Source == "division/" + k));
        if (data.Population.Active.Any(c => c != null && !ValidOffice(c.RegisteredOffice)) ||
            data.Population.Archive.Any(c => c != null && !ValidOffice(c.RegisteredOffice))) throw new JsonException("Invalid company office");
        foreach (var company in data.Population.Active)
            if (company?.ResearchAllocation is {} allocation)
            {
                if (allocation.CompanyId != company.Id || allocation.EffectiveCloseMonth < 0 || allocation.EffectiveCloseMonth > data.LastMonth)
                    throw new JsonException("Invalid company research allocation identity or month");
                ResearchRules.CheckPolicy(allocation);
            }
        foreach (var month in data.EconomicHistory.Closed.Append(data.EconomicHistory.Pending)) {
            if (month?.ResearchDebits is not {} rows) continue;
            var seen = new HashSet<(int,string,int)>();
            foreach (var row in rows) {
                if (row == null || row.CompanyId < 1 || row.CompanyId > data.CompanyRegister.Companies.Count ||
                    (!data.Population.Active.Any(c => c?.Id == row.CompanyId) && !data.Population.Archive.Any(c => c?.Id == row.CompanyId) &&
                        !data.Population.LegacyHistory.Values.Any(c => c?.Id == row.CompanyId)) ||
                    row.Operation is not ("generation" or "research" or "sdk" or "packaging" or RivalClimateOperation) ||
                    row.Operation == RivalClimateOperation && (row.Domain != ClimateResearchDomain || row.SignedMonth < month.Month - 1) ||
                    !CompanyDomains.Value.Contains(row.Domain) || row.SignedMonth < 0 || row.SignedMonth > month.Month ||
                    !(row.Paid > 0) || !double.IsFinite(row.Paid) || !seen.Add((row.CompanyId,row.Operation,row.SignedMonth)))
                    throw new JsonException("Invalid company research settlement");
            }
        }
    }

    private static double LegacyDesignCharge(string move) => move switch {
        "generation" => 180000, "research" => 275000, "sdk" => 65000, _ => 0
    };

    private static string ProjectResearchDomain(IndustryCompetitorProject project) => project?.Move switch {
        "generation" => CpuDomain, "sdk" => ToolsDomain,
        "research" => WorldTechCatalog.BuiltIn.Find("frontier.wall." + project.Target)?.Domain ?? CpuDomain,
        _ => null
    };

    private void PayCompanyProject(AIStudio studio, IndustryCompetitorProject project, double quoted)
    {
        double before = studio.Money;
        studio.PostCash(-(float)quoted, StudioCashKind.Investment, project.Move);
        double paid = before - studio.Money;
        if (paid > 0 && ProjectResearchDomain(project) is {} domain)
            RecordCompanyResearchDebit(CompetitorCompanyId(studio.Name), domain, project.Move, project.SignedMonth, paid);
    }
    private void RecordCompanyResearchDebit(int id, string domain, string operation, int signed, double paid)
    {
        (EconomicPosting.ResearchDebits ??= new()).Add(new(id, domain, operation, signed, paid));
        if (CompanyFundingRival(id) is { } studio) F21RecordResearch(studio, $"portfolio/{domain}", (decimal)paid);
    }

    // Old full-tier journals identify design installments even where the old period has no complete R&D book.
    // Replay the wallet rounding locally. A journal opened mid-period can only substantiate the recorded amount.
    private static double? LegacyVouchedProjectDebits(StudioCashBook book, int month)
    {
        if (book == null || book.Month > month) return null;
        double debits = 0;
        var balance = new StudioWallet(book.Opening, book.OpeningRemainder);
        foreach (var v in book.Vouchers) {
            if (v.Month > month) break;
            var next = balance.Post(v.Amount, v.Round, v.ExactAmount);
            if (v.Month == month && v.Kind == StudioCashKind.Investment && v.Source is ("generation" or "research" or "sdk") && next.Balance < balance.Balance)
                debits -= (double)next.ChangeFrom(balance);
            balance = next;
        }
        return debits;
    }

    private CompanyResearchView ReadCompanyResearch(int id, EconomicMonth closed, IndustryCompetitorProject next,
        CompanyDivisionRef[] divisions, bool operating)
    {
        if (id == 0) return ReadPlayerPortfolioView();
        var planned = new Dictionary<string,double>(StringComparer.Ordinal);
        var policy = ReadAiResearchPolicy(id);
        int due = GameMonth + 1;
        if (operating && ProjectResearchDomain(next) is {} domain)
            planned[domain] = planned.GetValueOrDefault(domain) + (next.Legacy ? (due >= next.Due ? LegacyDesignCharge(next.Move) : 0) : IndustryCompetitorInstallment(next, due));
        var climate = operating ? HeatBook.PendingRivalResearch.GetValueOrDefault(id) : null;
        if (climate?.SignedClose == GameMonth) planned[ClimateResearchDomain] = climate.Budget;
        if (operating && Population.PackagingOrders.Find(o => o.CompanyId == id && o.SignedMonth == GameMonth) is {} order)
            planned[PackageDomain] = planned.GetValueOrDefault(PackageDomain) + order.Cost;
        double total = planned.Values.Sum();
        CompanyDomainShare Share(string key) {
            var allocation = policy.Domains.FirstOrDefault(d => d.DomainId == key);
            var assignment = policy.Assignments.FirstOrDefault(a => a.DomainId == key);
            var lead = operating && assignment?.Lead.Kind == "division" && Enum.TryParse<EmpireKind>(assignment.Lead.Id, out var kind)
                ? divisions.FirstOrDefault(d => d.Division == kind && d.Staff > 0) : null;
            return new(key, planned.GetValueOrDefault(key), allocation == null ? 0 : ResearchNumber(allocation.Share),
                lead, lead == null ? 0 : ResearchNumber(assignment.TimeShare));
        }
        var shares = policy.Domains.Select(d => d.DomainId).Union(planned.Keys, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).Select(Share).ToArray();
        var debits = closed?.ResearchDebits?.Where(r => r.CompanyId == id).ToArray();
        double? paid = debits?.Sum(r => r.Paid);
        return new(GameMonth, paid, debits == null ? LegacyVouchedProjectDebits(PopulationById(id)?.CashBook, GameMonth) : null,
            due, total, shares, debits ?? []);
    }

    internal CompanyOperations ReadCompanyOperations(int id)
    {
        if (!HasIndustryCampaign || id < 0 || id > Industry.CompanyRegister.Companies.Count) return null;
        bool player = id == 0;
        var company = PopulationById(id);
        var exit = company == null ? Population.Archive.Find(c => c.Id == id) : null;
        var history = company == null && exit == null ? Population.LegacyHistory.Values.FirstOrDefault(c => c.Id == id) : null;
        string key = player ? PlayerTechCompany : Industry.CompanyRegister.Companies[id-1];
        var dormant = company == null && exit == null && history == null ? Population.Dormant.Find(c => c.Id == id) : null;
        string name = company?.Name ?? exit?.Name ?? history?.Name ?? dormant?.Name;
        var studio = player || exit != null || history != null || dormant != null ? null :
            _competitor.Studios.Find(s => name == null ? IndustryReplay.StudioKey(s.Name) == key : s.Name == name);
        name ??= studio?.Name;
        if (!player && name == null) return null; // Register also contains investor reserve keys.
        var firm = player || studio == null ? null : FindRivalFirm(name);
        string owner = player || studio == null ? null : firm?.Parent;
        if (studio != null && string.IsNullOrEmpty(owner)) owner = ControlsCorporateStudio(studio) ? RivalPlayer : RivalShareController(studio);
        int? controller = string.IsNullOrEmpty(owner) ? null : owner == RivalPlayer ? 0 : Industry.CompanyRegister.Find(IndustryReplay.StudioKey(owner));
        bool operating = player || studio is { IsOperating: true };
        string status = player ? "player" : exit != null ? "archived" : history != null ? "regional-history" : dormant != null ? "dormant" :
            studio?.MarketRecord.Bankrupt == true ? "bankrupt" : studio?.IsAcquired == true ? "acquired" : controller >= 0 ? "controlled" :
            company?.InRestructuring == true ? "restructuring" : "active";
        var divisions = (player ? Empire.Divisions : company?.Divisions ?? []).Select(d => new CompanyDivisionRef(id,d.Kind,d.Staff)).ToList();
        if (firm != null) foreach (var h in firm.EmpireHoldings)
            if (!divisions.Exists(d => d.Division == h.Kind)) divisions.Add(new(id,h.Kind,h.RetainedStaff));
        var units = divisions.OrderBy(d => d.Division).ToArray();
        var month = EconomicHistory.Closed.FindLast(m => m.Month == GameMonth);
        string revenueKey = player ? IndustryEconomicHistory.Player : studio != null ? CompetitorAI.IndustryStudioId(studio) : null;
        var income = revenueKey != null ? month?.Companies.GetValueOrDefault(revenueKey) : month?.Companies.Values.FirstOrDefault(r => r.Name == name);
        var desk = studio == null ? null : Industry.Competitors.Firms.Find(d => d.Name == name);
        var draft = studio == null ? null : Industry.Competitors.PendingDecisions.Find(d => d.Name == name);
        var next = draft == null ? desk?.Project : draft.Project;
        var projects = new List<CompanyProjectRef>();
        void Project(string book, IndustryCompetitorProject p) {
            if (p != null) projects.Add(new(book, p.EvidenceKey(), p.Start, p.Due, p.Budget, p.Spent, p.Target));
        }
        Project("desk/" + desk?.Project?.Move, desk?.Project);
        if (draft?.Project != null && draft.Project != desk?.Project) Project("signed/" + draft.Project.Move, draft.Project);
        if (company?.Divisions.Find(d => d.Kind == EmpireKind.AdvancedPackaging)?.PackageStudy is { Chiplets: 0 } pkg)
            projects.Add(new("packaging", "packaging/" + pkg.Started, pkg.Started, pkg.Due, pkg.Paid, pkg.Paid, PackageDomain));
        if (firm?.Manufacturing?.Mask is {} mask) projects.Add(new("mask", "mask/" + mask.Product.Id, null, mask.Product.LaunchMonth,
            mask.Nre, mask.Funded ? mask.Product.OriginalMaskNre : 0, mask.Product.Blueprint.MaskRevision.ToString()));
        if (studio != null) foreach (var r in Frontiers.Races.Where(r => r.Studio == name && !r.Beaten && r.StrikeMonth < 0))
            projects.Add(new("frontier", r.Wall, null, r.Deadline, null, null, r.Wall));
        string techOwner = player ? PlayerTechCompany : "studio/" + key;
        var tech = WorldTechnology.ToSave().Evidence.Where(r => r.CompanyId == techOwner).ToArray();
        var products = new List<CompanyProductRef>();
        if (player) {
            if (!string.IsNullOrEmpty(IndustryTech.ActiveRouteId))
                projects.Add(new("industry-route", IndustryTech.ActiveRouteId, IndustryTech.RouteStartedMonth, null, null, null, IndustryTech.ActiveRouteId));
            foreach (var (wall, project) in Frontiers.Projects)
                projects.Add(new("frontier",wall,null,null,null,project.Spent,project.Route));
            foreach (var model in Hardware.Products)
                products.Add(new("hardware", FormattableString.Invariant($"hardware.shipment/{model.Id}"), model.Name, model.LaunchMonth,
                    model.FirstSale?.Month, MaskRevision: model.Blueprint.MaskRevision, Inventory: model.Inventory,
                    InTransit: model.InTransit.ToArray(), Technologies: tech.Where(t => t.EvidenceId == FormattableString.Invariant($"hardware.shipment/{model.Id}")).Select(t => t.TechId).ToArray()));
            foreach (var game in _devMgr.CompletedProjects)
                products.Add(new("game",game.PlatformCatalogId,game.Name,null,game.OriginalReleaseMonth));
        }
        if (studio != null) {
            foreach (var q in _competitor.UpcomingReleases.Where(q => q.studio == studio))
                products.Add(new("scheduled-game", CompetitorAI.GetRivalWorkId(studio,q.game), q.game.Name, GameMonth + q.monthsUntil, null, q.game.Distribution));
            foreach (var g in studio.Releases) products.Add(new("game", CompetitorAI.GetRivalWorkId(studio,g), g.Name, null, g.ReleaseMonth, g.Distribution));
        }
        foreach (var work in exit?.Works ?? history?.Works ?? []) products.Add(new("game", work.Id, work.Title, null, work.Month, work.Distribution));
        if (firm != null) {
            var models = firm.Manufacturing?.Models ?? [];
            foreach (int quarter in firm.ShippedModels.Keys.Union(models.Select(m => m.Id-1)).Order()) {
                var model = models.Find(m => m.Id == quarter+1);
                var sale = firm.ShippedModels.GetValueOrDefault(quarter);
                string receipt = ProductReceiptId(techOwner,quarter);
                products.Add(new("hardware",receipt,model?.Name,model?.LaunchMonth,sale?.FirstShipment,
                    MaskRevision: model?.Blueprint.MaskRevision ?? firm.ModelBlueprints.GetValueOrDefault(quarter)?.MaskRevision,
                    Inventory: model?.Inventory, InTransit: model?.InTransit.ToArray(), Technologies: tech.Where(t => t.EvidenceId == receipt).Select(t => t.TechId).ToArray()));
            }
        }
        var office = player ? new CompanyOffice(HomeRegion, "player-office") : company != null ? company.RegisteredOffice ?? ResolveCompanyOffice(company) :
            exit?.RegisteredOffice ?? (history == null ? null : new CompanyOffice(Population.Regions[history.Region].Region,"regional-register"));
        int? staff = player ? _empMgr.Employees.Count + Empire.Divisions.Sum(d => d.Staff) : studio?.EmployeeCount ?? exit?.Staff;
        return new(id,key,player ? Founder.CompanyName : name,status,company?.Founded ?? studio?.FoundedMonth ?? exit?.Founded,
            exit?.Closed ?? history?.Month, company?.ParentId is >= 0 ? company.ParentId : exit?.ParentId is >= 0 ? exit.ParentId : null,
            controller,player ? _res.Money : studio?.Money,GameMonth,income?.Receipts,
            operating || exit?.Closed == GameMonth ? ReadCompanyResearch(id,month,next,units,operating && controller == null && company?.InRestructuring != true) : null,
            office,staff,player ? _roomMgr.TotalCapacity : operating ? studio?.OfficeSeats : null,units,tech,projects.ToArray(),products.ToArray());
    }
}
