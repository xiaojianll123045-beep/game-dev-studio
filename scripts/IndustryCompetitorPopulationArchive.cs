using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record CompetitorProcessTeam(int Until, int Workers, int Process, double Density);
public partial class GameManager
{
    private bool _courtBatchDiplomacyDirty;
    private bool _courtArchiveSorted;
    private ILookup<string, IndustryRivalScientist> _courtScientists;
    private Dictionary<string, IndustryRivalFirm> _courtFirms;
    private int CourtArchiveUpperBound(int id)
    {
        var rows = Population.Archive;
        int lo = 0, hi = rows.Count;
        while (lo < hi) {
            int mid = lo + ((hi - lo) >> 1);
            if (rows[mid].Id <= id) lo = mid + 1; else hi = mid;
        }
        return lo;
    }
    internal bool ArchivePopulationCompany(AIStudio studio)
    {
#if DEBUG
        bool traceArchive = RivalCloseSample != null && System.Environment.GetEnvironmentVariable("GDT_ARCHIVE_TRACE") == "1";
        long archiveStart = traceArchive ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        void ArchiveSample(string part) {
            if (!traceArchive) return;
            Godot.GD.Print($"ARCHIVE company={studio?.Name} part={part} ms={System.Diagnostics.Stopwatch.GetElapsedTime(archiveStart).TotalMilliseconds:F1} active={Population.Active.Count} archived={Population.Archive.Count} work={Population.WorkQueue.Count}");
            archiveStart = System.Diagnostics.Stopwatch.GetTimestamp();
        }
#endif
        if (!HasIndustryCampaign || PopulationCompany(studio.Name) is not {} c || c.Id == 0) return false;
        CloseDmSurveyCompanyBeforeArchive(studio);
#if DEBUG
        ArchiveSample("claims");
#endif
        RetireDmRivalIncomeTaxDuesForCompany(c.Id);
        bool bankrupt = studio.MarketRecord.UnpaidDebtAtClosure.HasValue;
        if (bankrupt) RetireDmRivalBankDue(c.Id);
        var firm = _courtFirms == null ? MarketRivals.Firms.Find(f => f.Name == studio.Name) : _courtFirms.GetValueOrDefault(studio.Name);
        var scientists = (_courtScientists == null ? MarketRivals.Scientists.AsEnumerable() : _courtScientists[studio.Name])
            .Where(s => s.Employer == studio.Name).ToArray();
        int released = Math.Max(0,studio.EmployeeCount - scientists.Length);

        // Fab ownership still comes from the operating departments while the company is active.
        CompetitorProcessTeam processTeam = null;
        if (released > 0 && firm != null && (firm.Asset == "foundry" || firm.ProcessDensity.Count > 0)) {
            int process = RivalModelBlueprint(firm,firm.ModelQuarter).Process;
            processTeam = new(GameMonth + PopRules.TalentMonths,released,process,RivalProcessDensity(firm,process));
        }
        var closed = new CompetitorClosure(c.Id,c.Name,c.Tier,c.Founded,GameMonth,studio.EmployeeCount,
            studio.MarketRecord.UnpaidDebtAtClosure ?? Math.Max(0,-studio.Money),c.Asset,c.ParentId,scientists.Select(s => s.Name).ToArray()) {
                TierHistory = c.TierHistory,
                Bankrupt = bankrupt,
                RegisteredOffice = c.RegisteredOffice ?? ResolveCompanyOffice(c),
                Works = studio.Releases.Select(release => LegacyWork(studio,release)).ToArray()
            };
        int slot = _courtArchiveSorted ? CourtArchiveUpperBound(c.Id) : Population.Archive.FindIndex(a => a.Id > c.Id);
        ReleaseRivalTalent(studio);
        PreserveArchivedOriginalSales(studio);
        Population.Archive.Insert(slot < 0 ? Population.Archive.Count : slot,closed);
#if DEBUG
        ArchiveSample("archive");
#endif
        studio.EndCashPeriod();
        int activeSlot = Population.Active.BinarySearch(c, PopulationIdOrder);
        if (activeSlot < 0 || !ReferenceEquals(Population.Active[activeSlot], c))
            throw new InvalidOperationException("Inconsistent active company index");
        Population.Active.RemoveAt(activeSlot);
        RemovePopulationWork(Population, c.Id);
        _competitor.Studios.Remove(studio);
        _populationStudioIndex?.Remove(studio.Name);
        _populationByName.Remove(studio.Name);
#if DEBUG
        ArchiveSample("reindex");
#endif
        if (bankrupt) RetireBankruptCompany(closed, studio);
#if DEBUG
        ArchiveSample("retire");
#endif
        PublishPopulationChange(c, CompetitorPopulationChange.Archived);
        if (_courtBatchDiplomacyDirty) _courtBatchDiplomacyDirty = true; else RefreshDiplomats();
#if DEBUG
        ArchiveSample("diplomacy");
#endif
        foreach (var person in scientists) {
            person.Employer = ""; person.FoundrySpecialist |= c.Asset == "foundry";
            person.AppointmentDue = -1; person.Recruiter = "";
        }
        if (scientists.Length > 0) MarketRivals.PriorityHires = Math.Max(MarketRivals.PriorityHires, Math.Min(2,scientists.Length));
        if (processTeam != null) Population.ProcessTeams.Add(processTeam);
        _companyListNeedRebuild = true;
        return true;
    }
    private int HirePopulationProcessTeam(IndustryRivalFirm buyer, int hires)
    {
        var teams = Population.ProcessTeams;
        for (int i = 0; i < teams.Count;) {
            var team = teams[i];
            if (team.Until < GameMonth) { teams.RemoveAt(i); continue; }
            if (hires <= 0) break;
            int taken = Math.Min(hires,team.Workers);
            buyer.ProcessDensity[team.Process] = HardwareEngineeringPhysics.Leak(RivalProcessDensity(buyer,team.Process),team.Density,
                taken / (double)Math.Max(taken,RivalStudio(buyer.Name).EmployeeCount),false);
            hires -= taken;
            if (taken == team.Workers) teams.RemoveAt(i);
            else { teams[i] = team with { Workers = team.Workers - taken }; i++; }
        }
        return hires;
    }
    private static bool ValidCompetitorArchiveWork(CompetitorLegacyWork work,int latest) =>
        work is { Id.Length: > 0, Title: not null, Sales: >= 0 } && work.Month <= latest;

    internal static void ValidateVentureOrders(List<CompetitorVentureOrder> orders, int signedMonth, int companyCount)
    {
        var founders = new HashSet<long>();
        var projects = new HashSet<DmFirmVentureProject>();
        bool InvalidOrder(CompetitorVentureOrder o)
        {
            if (o == null || o.SignedMonth != signedMonth || o.Sector is < 0 or > 11) return true;
            if (o.HardwareFounderIds is {} team && (o.HardwareDevice == null || team.Length != PopRules.Founders ||
                team.Any(id => id <= 0 || !founders.Add(id)))) return true;
            if (o.GameFounderIds is {} gameTeam && (!o.MonthlyFunding || o.Sector != VentureGames ||
                gameTeam.Length < 1 || gameTeam.Length > PopRules.Founders ||
                gameTeam.Any(id => id <= 0 || !founders.Add(id)))) return true;
            if (o.IndustryFounderIds is { } industryTeam && (!o.MonthlyFunding || o.Sector < 2 || o.Evidence == null ||
                industryTeam.Length < 1 || industryTeam.Length > PopRules.Founders ||
                IndustryCompetitorPopulation.VentureKinds[o.Sector] != EmpireKind.Software && industryTeam.Length != PopRules.Founders ||
                industryTeam.Any(id => id <= 0 || !founders.Add(id)))) return true;
            if (o.Evidence is { } e && (!o.MonthlyFunding || e.ObservedMonth < 0 ||
                e.ObservedMonth != o.SignedMonth - (o.Sector == VentureHardware ? 0 : 1) ||
                (o.Sector switch {
                    VentureGames => e.Project != null || o.GameFounderIds == null || e.Cents != 100L * o.Capital,
                    VentureHardware => e.Project != null || e.Cents != 0 || o.HardwareFounderIds == null,
                    _ => e.Cents != 0 || o.IndustryFounderIds == null || !ValidVentureProject(e.Project, companyCount, e.ObservedMonth) ||
                        e.Project.Industry != IndustryCompetitorPopulation.VentureKinds[o.Sector] || !projects.Add(e.Project)
                }))) return true;
            if (o.HardwareDevice is {} device && (!o.MonthlyFunding || o.Sector != 1 ||
                device is not (IndustryDevice.Home or IndustryDevice.Desktop))) return true;
            bool sponsor = o.InvestorId > 0 && o.InvestorId <= companyCount;
            if (o.FundingSource != MonthlyVentureFundingSource.Legacy && (!o.MonthlyFunding || o.Evidence == null ||
                !(o.FundingSource switch {
                    MonthlyVentureFundingSource.Subsidiary => sponsor && o.Sector != VentureHardware,
                    MonthlyVentureFundingSource.Capital => o.InvestorId == -1,
                    MonthlyVentureFundingSource.FounderSavings => o.InvestorId == -1 && VentureTeamCanSelfFund(o.Sector),
                    _ => false
                }))) return true;
            if (o.StartupEconomy != null && (!o.MonthlyFunding || o.Sector < 2 || o.StartupRegion == null ||
                EconomicRegionCatalog.CanonicalEconomy(o.StartupEconomy) != o.StartupEconomy ||
                EconomicRegionCatalog.ForEconomy(o.StartupEconomy) != o.StartupRegion)) return true;
            if (!o.MonthlyFunding) return o.Sector > 1 || o.StartupRegion != null || o.GameRegion != null ||
                (o.Capital > 0 ? o.InvestorId != -1 : o.Capital != 0 || !sponsor);
            if (o.Capital <= 0 || o.Capital > PopRules.SeedCash && o.GameFounderIds == null ||
                !sponsor && o.InvestorId != -1) return true;
            string area = o.Sector switch { 0 => o.GameRegion, 1 => o.HardwareRegion, _ => o.StartupRegion };
            return !EconomicRegionCatalog.IsActive(area) || o.Sector != 0 && o.GameRegion != null ||
                o.Sector != 1 && o.HardwareRegion != null || o.Sector < 2 && o.StartupRegion != null;
        }
        if (orders == null || orders.Any(InvalidOrder) ||
            // An unnamed legacy team reserves its region exclusively, independent of order sequence.
            orders.Where(o => o.MonthlyFunding).GroupBy(o => (o.Sector, o.GameRegion, o.HardwareRegion, o.StartupRegion))
                .Any(g => g.Count() > 1 && g.Any(o => o.Evidence == null && o.HardwareFounderIds == null)))
            throw new JsonException("Invalid competitor venture orders");
    }

    private static bool ValidVentureProject(DmFirmVentureProject project, int companyCount, int month) =>
        project is { Buyer: > 0, Started: >= 0 } && project.Buyer <= companyCount && project.Started <= month &&
        !string.IsNullOrWhiteSpace(project.Project) && Array.IndexOf(IndustryCompetitorPopulation.VentureKinds, project.Industry) >= 2;

    internal static void ValidateCompetitorPopulation(IndustryCampaignData data, int month, int openingYear)
    {
        var p = data.Population ?? throw new JsonException("Missing competitor population");
        static bool Unit(double x) => x >= 0 && x <= 1;
        int? originalRegionCount = ExpandPopulationRegions(p, openingYear);
        ValidateRegionalExchange(p,data.CompanyRegister.Companies.Count,month);
        if (p.Month < -1 || p.Month > month || p.Quarter < -1 || p.Quarter > month / 3 || p.Serial < 0 || !double.IsFinite(p.PlayerHardwareBasis) || p.PlayerHardwareBasis < 0 || !double.IsFinite(p.PlayerHardwareReceipts) || p.PlayerHardwareReceipts < 0 ||
            p.Active == null || p.Dormant == null || p.Archive == null || p.Incubators == null || p.ProcessTeams == null || p.Regions == null || p.WorkQueue == null || p.WorkCursor < 0 || p.WorkCursor > p.WorkQueue.Count ||
            p.HighMarginQuarters?.Length != 2 || p.HighMarginQuarters.Any(n => n < 0 || n > PopRules.VentureQuarters))
            throw new JsonException("Invalid competitor population clock");
        if (p.WorkQueue.All(work => work != null) && p.WorkQueue.Any(work => work.CompanyId == 0))
            RemovePopulationWork(p, 0); // Prior saves could queue organization work for the player.
        ValidateVentureOrders(p.VentureOrders, p.Month, data.CompanyRegister.Companies.Count);
        if (p.ClaimedVentureProjects?.Any(project => !ValidVentureProject(project, data.CompanyRegister.Companies.Count, month)) == true ||
            p.VentureOrders.Any(order => order.Evidence?.Project is { } project && p.ClaimedVentureProjects?.Contains(project) == true))
            throw new JsonException("Invalid venture project claim");
        ValidateCompetitorPopulationInvestments(data, month);
        ValidateCompanyOperations(data);
        data.CompanyOperations?.Funding?.ValidateCapital(month);
        if (p.Active.Count == 0 && p.Month == -1 && p.Archive.Count == 0 && p.Dormant.Count == 0 &&
            p.Regions.Length == 0 && p.Incubators.Count == 0 && p.ProcessTeams.Count == 0 && data.VentureTeamFunding == null) return;
        var ids = new HashSet<int>();
        var byName = p.Archive.Count == 0 ? null : data.AnnualHistory?.Snapshot.Firms.ToLookup(f => f.Name, StringComparer.Ordinal);
        var activeIds = p.Active.Where(x => x != null).Select(x => x.Id).ToHashSet();
        bool Registered(int id) => id >= 0 && id <= (data.CompanyRegister?.Companies.Count ?? 0);
        if (p.Active.Count == 0 || p.Active[0] is not { Id:0, Name:RivalPlayer, Tier:CompetitorTier.Full } ||
            p.Active.Any(c => c == null || !Registered(c.Id) || !ids.Add(c.Id) || !Enum.IsDefined(c.Tier) || string.IsNullOrWhiteSpace(c.Name) ||
                string.IsNullOrWhiteSpace(c.Asset) || c.Founded > month || c.ParentId < -1 || c.ParentId >= 0 && !Registered(c.ParentId) || !Unit(c.ParentHostility) ||
                c.Divisions == null || c.SoldDivisions == null || c.SoldDivisions.Any(k => !Enum.IsDefined(k)) || c.Divisions.Any(d => d == null || !Enum.IsDefined(d.Kind) || !Unit(d.Knowledge) ||
                    d.PackageStudy is {} research && (d.Kind != EmpireKind.AdvancedPackaging || !research.Valid || research.Started > month || research.Chiplets != 0 && research.Due > month)) ||
                c.Cuts == null || c.Cuts.Any(x => x == null || x.Month < 0 || x.Month > month || x.People <= 0 || x.People > Math.Min(x.CompanyBefore,x.DivisionBefore)) ||
                !double.IsFinite(c.UnclosedLicenseRevenue) || c.UnclosedLicenseRevenue < 0 || !double.IsFinite(c.YearGross) || c.RankedYears < 0 || c.ObservedQuarters is < 0 or > 4 ||
                c.StartupGame is {} startup && (c.Funding == null || string.IsNullOrWhiteSpace(startup.System) ||
                    startup.Major < 0 || startup.Through <= (long)c.Founded + 2 ||
                    startup.Delivery < 0 || startup.Delivery > PopRules.Founders) ||
                c.Funding is {} f && (!Registered(f.InvestorId) || f.InvestorId == c.Id || f.Month < 0 || f.Month != c.Founded ||
                    !double.IsFinite(f.Cash) || f.Cash <= 0 || f.InvestorId == 0 && f.Cash != PopRules.SeedCash ||
                    c.CashBook is { Origin: "incorporation" } cash && (cash.Vouchers?.FirstOrDefault() is not { Kind: StudioCashKind.PaidIn } paid ||
                        paid.Month != f.Month || paid.Amount != f.Cash || paid.ExactAmount is decimal exact && (double)exact != f.Cash ||
                        (f.InvestorId == 0 ? paid.Source != StudioShares.Player : string.IsNullOrEmpty(paid.Source) ||
                            data.CompanyRegister.Find(paid.Source) != f.InvestorId &&
                            data.CompanyRegister.Find("entrant-parent/" + paid.Source) != f.InvestorId &&
                            data.CompanyRegister.Find(IndustryReplay.StudioKey(paid.Source)) != f.InvestorId)))) ||
            !p.Active.Select(c => c.Id).SequenceEqual(p.Active.Select(c => c.Id).Order()) ||
            p.Dormant.Any(c => c == null || !Registered(c.Id) || !ids.Add(c.Id) || string.IsNullOrWhiteSpace(c.Name)) ||
            p.Archive.Any(c => c == null || !Registered(c.Id) || !ids.Add(c.Id) || c.Closed < 0 && !AnnualCompanyClosure(data, c, byName) || c.Closed > month || c.Founded > c.Closed ||
                c.NamedStaff == null || c.Staff < 0 || !double.IsFinite(c.UnpaidDebt) || c.UnpaidDebt < 0 || c.Works == null ||
                c.Works.Any(w => !ValidCompetitorArchiveWork(w,c.Closed))) ||
            p.WorkQueue.Any(w => w == null || w.CompanyId <= 0 || w.Quarter < 0 || !Enum.IsDefined(w.Kind) || !activeIds.Contains(w.CompanyId)) ||
            p.WorkQueue.GroupBy(w => (w.CompanyId, w.Quarter, w.Kind)).Any(group => group.Count() != 1) ||
            !p.WorkQueue.SequenceEqual(p.WorkQueue.OrderBy(w => w.Quarter).ThenBy(w => w.CompanyId).ThenBy(w => w.Kind)) ||
            p.WorkCursor > 0 && p.WorkQueue.Take(p.WorkCursor).Any(w => w.Quarter > month / 3) ||
            p.Incubators.Any(w => w == null || !Registered(w.ParentId) || w.Due < 0 || w.Staff <= 0 || !CareerMobility.ValidRegion(w.ApplicantRegion) || !Unit(w.Knowledge) || !double.IsFinite(w.Architecture) || w.Architecture < 0) ||
            !p.Regions.Select(r => r?.Region).SequenceEqual(EconomicRegionCatalog.ActiveIds) ||
            p.Regions.Any(r => !double.IsFinite(r.Developers) || r.Developers < 0 || !Unit(r.Piracy) || !Unit(r.CloneDensity) || !Unit(r.GrayCapacity)) ||
            p.ProcessTeams.Any(t => t == null || t.Workers <= 0 || t.Process is < 1 or > 8 || !double.IsFinite(t.Density) || t.Density <= 0))
            throw new JsonException("Invalid competitor population register");
        ValidateVentureTeamFunding(data, month);
        // Bind missing offices on the candidate save before it replaces the live career.
        foreach (var company in p.Active)
            if (company.Id > 0) company.RegisteredOffice ??= ResolveCompanyOffice(company, data.Rivals.Seed,
                data.CompanyRegister.Companies[company.Id - 1], openingYear, originalRegionCount);
    }
}
