using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record CompetitorPopulationRow(int CompanyId, string Name, CompetitorTier Tier, string Asset,
    int FoundedMonth, int ParentCompanyId, double ParentHostility, int InvestorId, double PaidInCapital,
    double Cash, int Staff, int RankedYears, bool Restructuring);

public partial class GameManager
{
    private static CompetitorPopulationRules PopRules => CompetitorPopulationRules.Value;
    private IndustryCompetitorPopulation Population => Industry.Population;
    private CompetitorLegalCompany PopulationCompany(string name) =>
        _populationByName.TryGetValue(name, out var company) && company.Name == name ? company : null;
    private static readonly IComparer<CompetitorLegalCompany> PopulationIdOrder = Comparer<CompetitorLegalCompany>.Create((a,b) => a.Id.CompareTo(b.Id));
    public bool IsCompetitorPopulationActive(int companyId) => HasIndustryCampaign && PopulationById(companyId) != null;

    public event Action<CompetitorPopulationEvent> CompetitorPopulationChanged;
    private void PublishPopulationChange(CompetitorLegalCompany company, CompetitorPopulationChange change)
    {
        RecordIndustryChronicleCompanyChange(company, change);
        CompetitorPopulationChanged?.Invoke(new(company.Id, company.Name, GameMonth, change));
    }
    // Active stays ID-sorted. Inserting or removing a company never shifts another name binding.
    private readonly Dictionary<string, CompetitorLegalCompany> _populationByName = new(StringComparer.Ordinal);
    private Dictionary<string, AIStudio> _populationStudioIndex;
    private void IndexPopulationCompany(CompetitorLegalCompany company)
    {
        int index = Population.Active.BinarySearch(company, PopulationIdOrder);
        if (index >= 0) _populationByName[company.Name] = Population.Active[index];
    }
    private CompetitorLegalCompany PopulationById(int companyId)
    {
        var companies = Population.Active;
        int low = 0, high = companies.Count - 1;
        while (low <= high) {
            int middle = low + (high - low) / 2;
            var company = companies[middle];
            if (company.Id == companyId) return company;
            if (company.Id < companyId) low = middle + 1;
            else high = middle - 1;
        }
        return null;
    }
    public bool CompetitorFullSlotAvailable() => true;
    private AIStudio PopulationOperatingStudio(string name)
    {
        if (_populationStudioIndex == null) {
            _populationStudioIndex = new(StringComparer.Ordinal);
            foreach (var studio in _competitor.Studios)
                if (studio.IsOperating) _populationStudioIndex.TryAdd(studio.Name,studio);
        }
        return _populationStudioIndex.GetValueOrDefault(name);
    }

    private static EmpireKind PopulationDepartment(string asset) => asset switch {
        "foundry" => EmpireKind.Fab, "patent" or "hardware" => EmpireKind.Hardware, "npe" or "pure_ip" => EmpireKind.Legal,
        "packaging" => EmpireKind.AdvancedPackaging, "compiler" => EmpireKind.Compiler, "lab" => EmpireKind.Engine, "os" => EmpireKind.OS, "software" => EmpireKind.Software, "datacenter" => EmpireKind.Cloud,
        "architecture_lab" => EmpireKind.ArchitectureLab, "retail" => EmpireKind.Store, _ => EmpireKind.Games };

    private CompetitorLegalCompany AdmitPopulationCompany(int id, string name, int founded, CompetitorTier tier, string asset,
        CompanyOffice office = null, AIStudio openingStudio = null, IndustryRivalFirm openingFirm = null,
        IReadOnlySet<int> openingArchiveIds = null, IReadOnlyDictionary<string, IndustryRivalFirm> openingFirms = null)
    {
        var c = new CompetitorLegalCompany { Id = id, Name = name, Founded = founded, Tier = tier, Asset = asset };
        int index = Population.Active.BinarySearch(c, PopulationIdOrder);
        if (id < 0 || index >= 0 || (openingArchiveIds?.Contains(id) ?? Population.Archive.Exists(closed => closed.Id == id)))
            throw new InvalidOperationException("Invalid industry company admission");
        Population.Active.Insert(~index, c);
        _populationByName[name] = c;
        SchedulePopulationWork(c);
        Population.Dormant.RemoveAll(latent => latent.Id == id);
        var studio = openingStudio ?? RivalStudio(name);
        if (_populationStudioIndex != null && studio is { IsOperating: true } admittedStudio)
            _populationStudioIndex[name] = admittedStudio;
        if (id > 0) c.RegisteredOffice = office ?? ResolveCompanyOffice(c);
        BindTierOne(c, studio, openingFirms: openingFirms);
        if (id != 0 && (tier == CompetitorTier.Specialist || (openingStudio != null ? openingFirm != null : MarketRivals.Firms.Exists(f => f.Name == name))))
            AttachPopulationDivisions(c,studio,openingStudio != null,openingFirm);
        return c;
    }
    internal void EnsureCompetitorPopulation(AIStudio[] openingFounders = null)
    {
        if (!HasIndustryCampaign || _competitor == null) return;
        if (Population.Active.Count > 0) {
            ReconcilePopulationRoster();
            foreach (var c in Population.Active) {
                if (c.Id == 0 || OpeningPopulationFounder(c.Id)) continue;
                if (!c.OrganizationBound && RivalStudio(c.Name) != null) AttachPopulationDivisions(c);
                else if (!c.CompilerEstateBound && BoardFor(c.Id) is {} board) BindPopulationCompiler(c,board.Species);
            }
            return;
        }
        Population.OpeningSpecialistTarget = PopRules.ForOpening(_opening?.Year ?? _calendar.StartYear, _opening?.Region ?? HomeRegion);
        RegisterIndustryCompanies();
        AdmitPopulationCompany(0, RivalPlayer, 0, CompetitorTier.Full, "studio");
        foreach (var entry in EmpireRules.Value.Entrants) {
            if (MarketRivals.Entries.Contains(entry.Legacy)) continue;
            Industry.Competitors.EntryFunding.TryAdd(entry.Key,new(entry.CapitalSource,-1,entry.ParentReserve,0,entry.ParentReserve));
            string name = ReserveEntryName(entry.Legacy, entry.Name);
            Industry.CompanyRegister.Register(IndustryReplay.StudioKey(name));
            Population.Dormant.Add(new(CompetitorCompanyId(name), name, entry.Legacy));
        }
        Population.Dormant.Sort((a,b) => a.Id.CompareTo(b.Id));
        foreach (var f in MarketRivals.Firms.OrderBy(f => CompetitorCompanyId(f.Name))) {
            if (f.Parent.Length != 0 || RivalStudio(f.Name) is not {} studio || ControlsCorporateStudio(studio)) continue;
            RegisterPopulationRival(studio, f);
        }
        var founders = (openingFounders ?? (MarketRivals.Quarter < 0 ? OpeningRivalFounders() : [])).ToHashSet();
        var signedGames = _competitor.UpcomingReleases.Select(q => q.studio).ToHashSet();
        var candidates = _competitor.OperatingStudios.Where(s => !founders.Contains(s) && !ControlsCorporateStudio(s) && s.Releases.Count > 0 &&
            MarketRivals.Firms.TrueForAll(f => f.Name != s.Name)).OrderByDescending(s => s.IsListed).ThenBy(s => CompetitorCompanyId(s.Name)).Take(Population.OpeningSpecialistTarget);
        foreach (var s in candidates) {
            AdmitPopulationCompany(CompetitorCompanyId(s.Name), s.Name, s.FoundedMonth, CompetitorTier.Specialist,
                signedGames.Contains(s) || Population.Active.Any(c=>c.Tier==CompetitorTier.Specialist && c.Asset=="patent") ? "studio" : "patent");
        }
        int openingYear = CampaignStartYear;
        Population.Regions = OpeningRegionalRules.Regions.Select(r => new CompetitorRegionalPool(r.Id,
            PopRules.OpeningDeveloperCount(r.Id, openingYear), 0, r.Piracy, r.Gray)).ToArray();
        PlanOpeningIndustryEntry(founders, signedGames);
    }

    private void RegisterPopulationRival(AIStudio studio, IndustryRivalFirm firm)
    {
        if (!HasIndustryCampaign) return;
        EnsureCompetitorPopulation();
        var c = PopulationCompany(studio.Name);
        if (c == null) {
            if (Population.Archive.Exists(closed => closed.Name == studio.Name)) return;
            var admitted = AdmitPopulationCompany(CompetitorCompanyId(studio.Name), studio.Name, studio.FoundedMonth, CompetitorTier.Full, firm.Asset);
            PublishPopulationChange(admitted, CompetitorPopulationChange.Founded);
        } else if (c.Tier == CompetitorTier.Specialist) {
            if (!c.SoftwareOnly) c.Asset = firm.Asset;
            PromotePopulationCompany(c);
        } else if (!c.OrganizationBound) AttachPopulationDivisions(c);
    }
    // Full companies operate the heavy retail and manufacturing systems.
    private bool PopulationFullOperator(string name) => !HasIndustryCampaign || Population.Active.Count == 0 || PopulationCompany(name)?.Tier == CompetitorTier.Full;
    public IReadOnlyList<CompetitorPopulationRow> CompetitorPopulationCompanies() => Population.Active.Select(c => {
        var studio = c.Id == 0 ? null : PopulationOperatingStudio(c.Name);
        return new CompetitorPopulationRow(c.Id,c.Name,c.Tier,c.Asset,c.Founded,c.ParentId,c.ParentHostility,
            c.Funding?.InvestorId ?? -1,c.Funding?.Cash ?? 0,c.Id == 0 ? _res.Money : studio == null ? 0 : CompanyDirectoryCash(studio),
            c.Id == 0 ? _empMgr.Employees.Count + Empire.Divisions.Sum(d => d.Staff) : studio?.EmployeeCount ?? 0,c.RankedYears,c.InRestructuring);
    }).ToArray();
    public IReadOnlyList<CompetitorRegionalPool> CompetitorPopulationRegions() => Array.AsReadOnly(Population.Regions);
    public IReadOnlyList<CompetitorLatentCompany> CompetitorPopulationDormant() => Population.Dormant.AsReadOnly();
    public IReadOnlyList<CompetitorClosure> CompetitorPopulationArchive() => Population.Archive.Select(c => c with {
        NamedStaff = (string[])c.NamedStaff.Clone(), Works = (CompetitorLegacyWork[])c.Works.Clone()
    }).ToArray();

    public void TickCompetitorPopulation()
    {
        if (!HasIndustryCampaign || _competitor == null || Population.Month >= GameMonth) return;
        // Keep these scopes deliberately narrow: RivalCloseMeasurement records both elapsed
        // time and thread allocations in DEBUG without adding release overhead.  The
        // population phase is allocation-heavy, so avoid one broad scope hiding the culprit.
#if DEBUG
        using (new RivalCloseMeasurement("Organizations.Population.Ensure", GameMonth))
#endif
        EnsureCompetitorPopulation();
        var p = Population;
#if DEBUG
        using (new RivalCloseMeasurement("Organizations.Population.ReconcileRoster", GameMonth))
#endif
        ReconcilePopulationRoster();
#if DEBUG
        using (new RivalCloseMeasurement("Organizations.Population.EntrantRecruitment", GameMonth))
#endif
        SettleEntrantRecruitment();
        if (p.WorkScheduledQuarter != RivalQuarter)
        {
#if DEBUG
            using (new RivalCloseMeasurement("Organizations.Population.ScheduleQuarter", GameMonth))
#endif
            SchedulePopulationQuarter(RivalQuarter);
        }
#if DEBUG
        using (new RivalCloseMeasurement("Organizations.Population.RebuildFirmIndex", GameMonth))
#endif
        IndexPopulationFirms();
#if DEBUG
        using (new RivalCloseMeasurement("Organizations.Population.WorkQueue", GameMonth))
#endif
        AdvancePopulationWorkQueue();
#if DEBUG
        using (new RivalCloseMeasurement("Organizations.Population.FullOperators", GameMonth))
#endif
        AdvanceFullOperators();
#if DEBUG
        using (new RivalCloseMeasurement("Organizations.Population.ExpiredTeams", GameMonth))
#endif
        Population.ProcessTeams.RemoveAll(t => t.Until < GameMonth);
#if DEBUG
        using (new RivalCloseMeasurement("Organizations.Population.RegionalContracts", GameMonth))
#endif
        CloseRegionalContracts();
#if DEBUG
        using (new RivalCloseMeasurement("Organizations.Population.ArchivedSales", GameMonth))
#endif
        CloseArchivedOriginalSales();
#if DEBUG
        using (new RivalCloseMeasurement("Organizations.Population.RegionalAggregation", GameMonth))
#endif
        ClosePopulationRegions();
        if (p.Month >= 0 && p.Month != GameMonth - 1) p.PlayerHardwareReceipts = p.PlayerHardwareBasis = 0;
        foreach (var product in Hardware.Products) {
            if (product.LastSale is not {} sale || sale.Month != GameMonth || sale.Units <= 0) continue;
            p.PlayerHardwareReceipts += sale.HardwareGross;
            p.PlayerHardwareBasis += IndustryHardwareMarkets.SettledBasis(product, sale);
        }
#if DEBUG
        using (new RivalCloseMeasurement("Organizations.Population.Incubators", GameMonth))
#endif
        ResolvePopulationIncubators();
        if (GameMonth % 3 == 0 && RivalQuarter > p.Quarter && GameMonth > 0) {
#if DEBUG
            using (new RivalCloseMeasurement("Organizations.Population.QuarterClose", GameMonth))
#endif
            ClosePopulationQuarter();
            p.Quarter = RivalQuarter;
            if (RivalQuarter % 4 == 0)
            {
#if DEBUG
                using (new RivalCloseMeasurement("Organizations.Population.AnnualRankReview", GameMonth))
#endif
                ReviewNewPopulationRanks();
            }
        }
#if DEBUG
        using (new RivalCloseMeasurement("Organizations.Population.Promotions", GameMonth))
#endif
        ResolvePopulationPromotions();
        if (GameMonth % 3 == 2)
        {
#if DEBUG
            using (new RivalCloseMeasurement("Organizations.Population.ScheduleNextQuarter", GameMonth))
#endif
            SchedulePopulationQuarter(RivalQuarter + 1);
        }
        p.Month = GameMonth;
    }

    private void ClosePopulationRegions()
    {
        var rules = PopRules;
        var regions = OpeningRegionalRules.Regions;
        for (int i = 0; i < regions.Length; i++) {
            var r = regions[i]; var prior = Population.Regions[i];
            double installed = 0;
            if (Empire.Markets.TryGetValue(r.Id, out var market)) foreach (double n in market.Installed) installed += n;
            double baseCount = rules.OpeningDeveloperCount(r.Id, CampaignStartYear) + Population.Sectors[i].Studios;
            double developers = prior.Developers + rules.RegionalAdjustment * (baseCount + installed / rules.UsersPerDeveloper - prior.Developers);
            double clones = rules.ImitationShare * Math.Clamp(1 - baseCount / Math.Max(1,developers), 0, 1);
            double piracy = Math.Clamp(r.Piracy + (1-r.Piracy) * clones * rules.PiracyResponse,0,1);
            Population.Regions[i] = new(r.Id,developers,clones,piracy,Empire.RegionLock ? 0 : Math.Min(1,r.Gray * (1 + clones)));
        }
    }
    private CompetitorRegionalPool PopulationRegion(string id) => Array.Find(Population.Regions, r => r.Region == id);

    internal bool RecordCompetitorPuzzleAcquisition(string buyer, string asset)
    {
        var c = PopulationCompany(buyer);
        if (c?.Tier != CompetitorTier.Specialist || c.Asset == asset || asset is not ("patent" or "compiler" or "foundry" or "lab")) return false;
        c.PuzzleAcquired = true;
        SchedulePopulationWork(c);
        return true;
    }
    private void PromotePopulationCompany(CompetitorLegalCompany c)
    {
        if (c.Tier != CompetitorTier.Specialist || c.InRestructuring || RivalStudio(c.Name) is not { IsOperating: true, Money: >= 0 } studio) return;
        c.Tier = CompetitorTier.Full; BindTierOne(c,studio); c.SoftwareOnly = false; c.PuzzleAcquired = false;
        AttachPopulationDivisions(c,studio);
        RecordPopulationTier(c, promoted: true);
        if (MarketRivals.Firms.TrueForAll(f => f.Name != c.Name))
            AddRival(studio,c.Asset == "patent" ? "silicon" : "platform",c.Asset,RivalQuarter,IndustryYear);
        if (MarketRivals.Firms.Find(f => f.Name == c.Name) is {} promotedFirm) _populationFirms[c.Name] = promotedFirm;
        PublishPopulationChange(c, CompetitorPopulationChange.Promoted);
    }

    // Called after settled divestitures. Cash and asset ownership belong to the company and auction books.
    public bool CompleteCompetitorRestructuring(string name)
    {
        var c = PopulationCompany(name); var f = MarketRivals.Firms.Find(f => f.Name == name);
        if (c is not { InRestructuring: true, Tier: CompetitorTier.Full } ||
            RivalStudio(name) is not { IsOperating: true, Money: >= 0, EmployeeCount: > 0 } studio || f == null || f.DivestedLines.Count > 0 ||
            c.Divisions.Count != 1 || !TryPopulationRecoveryAsset(c, studio, f, out var asset)) return false;
        // A narrower business keeps the same audited wallet, debt and vouchers.
        c.InRestructuring = false; c.SoftwareOnly = asset == "studio"; c.Tier = CompetitorTier.Specialist; c.Asset = asset;
        c.PuzzleAcquired = false; RecordPopulationTier(c, promoted: false);
        c.LastSpecialistReviewQuarter = RivalQuarter;
        SyncPopulationJobs(c,studio,f); c.RankedYears = c.ObservedQuarters = 0; c.YearGross = 0;
        f.Asset = asset; f.LastOrders = 0; f.MarketShare = 0; f.Move = "";
        SchedulePopulationWork(c);
        RefreshDiplomats();
        PublishPopulationChange(c, CompetitorPopulationChange.Restructured);
        return true;
    }
}
