using System;
using System.Linq;
using System.Collections.Generic;

public enum MonthlyVentureFundingSource { Legacy, Subsidiary, Capital, FounderSavings }

public sealed record CompetitorVentureOrder(int InvestorId, int Sector, int SignedMonth, int Capital = 0)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string HardwareRegion { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IndustryDevice? HardwareDevice { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long[] HardwareFounderIds { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string HardwarePreparationSystem { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? HardwarePreparationMajor { get; init; }
    // Monthly sponsor-funded orders are additive to the legacy quarterly/F22 orders.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool MonthlyFunding { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public MonthlyVentureFundingSource FundingSource { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string GameRegion { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long[] GameFounderIds { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string StartupRegion { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string StartupEconomy { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long[] IndustryFounderIds { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DmFirmVentureEvidence Evidence { get; init; }
}

public sealed partial class IndustryCompetitorPopulation
{
    public List<CompetitorVentureOrder> VentureOrders { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HashSet<DmFirmVentureProject> ClaimedVentureProjects { get; set; }
}

public partial class GameManager
{
    // A 2–4 quarter incubation window can have at most two due waves in each of 12 months.
    private const int PopulationIncubatorAttemptsPerMonth = 2;
    private const int PopulationIncubatorQueueLimit = 24;

    private bool CanAdmitBackgroundStartup(bool planningNextMonth = false)
    {
        // Use a share of opening founder teams and keep the simulated roster bounded in later eras.
        // The entrant capital journal identifies the historical brand itself, including after closure.
        var historicalEntrants = Industry.EntrantCapital?.Journal;
        bool IsHistoricalEntrant(int companyId)
        {
            if (historicalEntrants == null) return false;
            foreach (var transfer in historicalEntrants)
                if (transfer.SubsidiaryId == companyId) return true;
            return false;
        }

        double developers = OpeningRegionalRules.Regions.Sum(region => PopRules.OpeningDeveloperCount(region.Id, CampaignStartYear));
        int activeLimit = (int)Math.Clamp(developers / (4.0 * PopRules.Founders), 24, 96);
        int activeStartups = 0, foundedThisMonth = 0;
        foreach (var company in Population.Active) {
            if (company.Id <= 0 || company.Funding == null || company.Funding.InvestorId == 0 ||
                IsHistoricalEntrant(company.Id)) continue;
            activeStartups++;
            if (!planningNextMonth && company.Founded == GameMonth) foundedThisMonth++;
            if (activeStartups >= activeLimit || foundedThisMonth >= PopRules.VentureMaxBirths) return false;
        }
        if (planningNextMonth) return true;
        // A company closed in its founding month does not create another admission slot.
        foreach (var company in Population.Archive) {
            if (company.Closed == GameMonth && company.Founded == GameMonth &&
                !IsHistoricalEntrant(company.Id) && ++foundedThisMonth >= PopRules.VentureMaxBirths) return false;
        }
        return true;
    }

    private void ClosePopulationQuarter()
    {
        var p = Population;
        bool consecutive = p.Quarter == RivalQuarter - 1;
        Span<double> margin = stackalloc double[2];
        Span<int> samples = stackalloc int[2];
        margin.Clear(); samples.Clear();
        // Attribute only the cost basis of titles actually shipped in this quarter. Payroll for future games stays with those games.
        var softwareCosts = new Dictionary<string,double>(StringComparer.Ordinal);
        var unknownBasis = new HashSet<string>(StringComparer.Ordinal);
        void ReadCosts(EconomicMonth book) {
            if (book == null || book.Month <= GameMonth - 3 || book.Month > GameMonth) return;
            foreach (var release in book.Titles.Values.OrderBy(r => r.Id,StringComparer.Ordinal)) {
                if (release.DevelopmentCost is {} cost) softwareCosts[release.CompanyId] = softwareCosts.GetValueOrDefault(release.CompanyId) + cost;
                else unknownBasis.Add(release.CompanyId);
            }
        }
        foreach (var book in EconomicHistory.Closed.TakeLast(3)) ReadCosts(book);
        ReadCosts(EconomicHistory.Pending);
        foreach (var c in p.Active) {
            if (!consecutive) { c.RankedYears = 0; c.YearGross = 0; c.ObservedQuarters = 0; }
            double softwareSales, softwareCost, hardwareSales, hardwareCost;
            var studio = c.Id == 0 ? null : RivalStudio(c.Name);
            var firm = c.Id == 0 ? null : MarketRivals.Firms.Find(f => f.Name == c.Name);
            if (c.Id == 0) {
                hardwareSales = p.PlayerHardwareReceipts; hardwareCost = p.PlayerHardwareBasis;
                double receipts = Kernel.Finance.Statements.TakeLast(3).Where(s => s.Month > GameMonth - 3).Sum(s => s.Income);
                softwareSales = Math.Max(0,receipts - hardwareSales);
                softwareCost = softwareCosts.GetValueOrDefault(IndustryEconomicHistory.Player);
            } else {
                if (studio == null) continue;
                bool retailClose = firm?.EntrantRetailMonth == GameMonth;
                hardwareSales = retailClose ? firm.EntrantRetailGross : 0;
                hardwareCost = retailClose ? firm.EntrantRetailCost : 0;
                double licensing = c.UnclosedLicenseRevenue;
                c.UnclosedLicenseRevenue = 0;
                string issuerKey = CompetitorAI.IndustryStudioId(studio);
                softwareSales = studio.LastQuarterRevenue + licensing;
                // Prior-format titles can lack a cost basis. Use their issuer's recorded quarter expense conservatively.
                softwareCost = unknownBasis.Contains(issuerKey) ? Math.Max(softwareCosts.GetValueOrDefault(issuerKey),studio.LastQuarterExpense) : softwareCosts.GetValueOrDefault(issuerKey);
            }
            c.YearGross += softwareSales - softwareCost + hardwareSales - hardwareCost;
            c.ObservedQuarters++;
            if (softwareSales > 0) {
                margin[0] += (softwareSales - softwareCost) / softwareSales; samples[0]++;
            }
            if (hardwareSales > 0) {
                margin[1] += (hardwareSales - hardwareCost) / hardwareSales; samples[1]++;
            }
        }
        p.PlayerHardwareReceipts = p.PlayerHardwareBasis = 0;
        if (RivalQuarter % 4 == 0) {
            var ranking = p.Active.OrderByDescending(c => c.YearGross).ThenBy(c => c.Id).ToArray();
            for (int i = 0; i < ranking.Length; i++) {
                var c = ranking[i];
                c.RankedYears = c.ObservedQuarters == 4 && c.YearGross > 0 && i < PopRules.RankLimit ? c.RankedYears + 1 : 0;
                c.YearGross = 0; c.ObservedQuarters = 0;
            }
        }
        for (int sector = 0; sector < p.HighMarginQuarters.Length; sector++) {
            int streak = consecutive ? p.HighMarginQuarters[sector] : 0;
            bool profitable = samples[sector] > 0 && margin[sector] / samples[sector] > PopRules.VentureMargin;
            p.HighMarginQuarters[sector] = profitable ? Math.Min(streak + 1, PopRules.VentureQuarters) : 0;
        }
    }

    private readonly record struct PopulationInvestorClose(int Id, decimal Available);

    private void PlanPopulationEntrepreneurship()
    {
        if (!CanAdmitBackgroundStartup(planningNextMonth: true)) return;
        PlanMonthlyVentures();
        if (Population.VentureOrders.Count < PopRules.VentureMaxBirths &&
            ReadIndustrySpinoutClose() is {} founders && DraftIndustrySpinout(founders) is {} order)
            Industry.SpinoutOrder = order;
    }

    private List<PopulationInvestorClose> ReadPopulationInvestors()
    {
        var investors = new List<PopulationInvestorClose>();
        foreach (var company in Population.Active) {
            if (company.Id == 0 || company.InRestructuring || CourtFrozen(company.Id) ||
                RivalStudio(company.Name) is not { IsOperating: true } studio || ControlsCorporateStudio(studio) ||
                EcoGameStartupProtected(studio)) continue;
            investors.Add(new(company.Id, RivalResearchAvailableCash(studio)));
        }
        return investors;
    }

    private static int? SelectPopulationInvestor(IReadOnlyList<PopulationInvestorClose> investors, int seedCash) => investors
        .Where(investor => investor.Available >= seedCash).OrderByDescending(investor => investor.Available)
        .ThenBy(investor => investor.Id).Select(investor => (int?)investor.Id).FirstOrDefault();

    private void TraceSignedHardwareVenture(CompetitorVentureOrder order, HardwareEntryAnalysis appraisal)
    {
#if DEBUG
        if (Godot.OS.GetEnvironment("GDT_HARDWARE_ENTRY_TRACE") == "1")
            Godot.GD.Print("HARDWARE_ENTRY_SIGNED " + System.Text.Json.JsonSerializer.Serialize(new {
                order.SignedMonth, order.HardwareRegion, SignedCapital = order.Capital, Appraisal = appraisal
            }));
#endif
    }

    private void ApplyPopulationVentures()
    {
        var reservations = new HardwareVentureReservations();
        var evidence = new VentureEvidenceReservations(this);
        Dictionary<string, decimal> savings = null;
        foreach (var order in Population.VentureOrders) {
            if (order.SignedMonth != GameMonth - 1) continue;
            if (!CanAdmitBackgroundStartup()) break;
            if (order.MonthlyFunding) {
                if (order.FundingSource == MonthlyVentureFundingSource.FounderSavings)
                    savings ??= AvailableVentureTeamSavings();
#if DEBUG
                int serial = Population.Serial;
                decimal spent = Industry.F22EquityPoolSpent.Sum();
#endif
                ApplyMonthlyVenture(order, reservations, evidence, savings);
#if DEBUG
                if (Godot.OS.GetEnvironment("GDT_ECO_ENTRY_TRACE") == "1") {
                    bool admitted = Population.Serial > serial;
                    var newFirm = admitted ? PopulationCompany(_competitor.Studios[^1].Name) : null;
                    Godot.GD.Print("ECO_ENTRY_RESULT " + System.Text.Json.JsonSerializer.Serialize(new {
                        GameMonth, Order = order, Company = newFirm?.Id, Paid = newFirm?.Funding?.Cash,
                        PoolDebit = Industry.F22EquityPoolSpent.Sum() - spent,
                        Staff = newFirm == null ? Array.Empty<long>() : Recruitment.Roster(newFirm.Name).Select(p => p.Id).ToArray()
                    }));
                }
#endif
                continue;
            }
            int capital = order.Capital > 0 ? order.Capital : PopRules.SeedCash;
            if (order.Sector == 1 && order.HardwareRegion != null) {
                if (order.InvestorId == -1 && order.Capital > 0 &&
                    !HasUnlaunchedHardwareVenture(order.HardwareRegion) && Industry.F22LastEquityClose == order.SignedMonth &&
                    F22PoolRemaining(CompanyEquityRound.Venture, order.SignedMonth) >= capital)
                    TryAdmitHardwareVenture(order, capital);
                continue;
            }
            var kind = order.Sector == 0 ? EmpireKind.Games : EmpireKind.Hardware;
            if (order.InvestorId > 0) {
                if (PopulationById(order.InvestorId) is { InRestructuring: false } company && RivalStudio(company.Name) is {} sponsor &&
                    FundPopulationStartup(kind, null, null, null, sponsor) != null) Population.HighMarginQuarters[order.Sector] = 0;
            } else if (Industry.F22LastEquityClose == order.SignedMonth &&
                F22PoolRemaining(CompanyEquityRound.Venture, order.SignedMonth) >= capital &&
                FundPopulationStartup(kind, null, null, null, null, capital) is {} funded) {
                RecordF22Startup(CompanyEquityRound.Venture, capital, CompetitorCompanyId(funded.Name));
                Population.HighMarginQuarters[order.Sector] = 0;
            }
        }
        Population.VentureOrders.Clear();
    }

    private bool CanFinancePopulationVenture(AIStudio studio) => studio is { IsOperating: true } &&
        !ControlsCorporateStudio(studio) && !CourtFrozen(CompetitorCompanyId(studio.Name)) &&
        RivalResearchAvailableCash(studio) >= PopRules.SeedCash;

    private static bool CanFinancePopulationVenture(float cash, double surplus, int seedCash) =>
        surplus >= seedCash && (double)cash - (cash - (float)seedCash) == seedCash;

    private AIStudio PopulationInvestor(int excludedId)
    {
        var id = SelectPopulationInvestor(ReadPopulationInvestors().Where(i => i.Id != excludedId).ToArray(), PopRules.SeedCash);
        return id is int key ? RivalStudio(PopulationById(key)?.Name) : null;
    }


    private bool CanHireVentureFounders(TalentApplicant[] founders) =>
        founders is { Length: > 0 } && founders.All(p => p.Salary > 0) &&
        founders.Select(p => p.Id).Distinct().Count() == founders.Length &&
        founders.All(p => Recruitment.FindApplicant(p.Id) != null);

    private void HireVentureFounders(AIStudio studio, StudioOfficeOrder office, TalentApplicant[] founders)
    {
        studio.SignOffices(office);
        foreach (var person in founders) {
            string contract = MarketContract(person.Id);
            Recruitment.EmployApplicant(studio.Name, person.Id, GameMonth, contract, agreedSalary: person.Salary);
            studio.SignStaff(contract, person.Salary, ContractDepartment(person.Domain));
        }
        foreach (var founder in Recruitment.Roster(studio.Name).ToArray()) {
            // These counters describe the previous employer. The accepted job starts a new review cycle.
            Recruitment.UpdateIncumbent(studio.Name, founder with {
                Satisfaction = 100, ReviewSince = -1, RaiseProtectedUntil = -1,
                MonthsWithoutResults = 0, LastResultCount = founder.F19ResearchProjects
            });
        }
        RefreshMarketEmployment(studio);
    }

    private AIStudio FoundPopulationStartup(EmpireKind kind, CompetitorIncubator wave, string proposed = null, int? teamSize = null) => FundPopulationStartup(kind, wave, proposed, teamSize, null);

    private AIStudio FundPopulationStartup(EmpireKind kind, CompetitorIncubator wave, string proposed, int? teamSize, AIStudio sponsor,
        int externalCapital = 0, bool playerSponsor = false, string officeRegion = null, HardwareVentureCandidate hardware = null,
        int sponsorCapital = 0, CompetitorVentureOrder monthlyOrder = null)
    {
        if (!playerSponsor && !CanAdmitBackgroundStartup()) return null;
        officeRegion ??= wave?.ApplicantRegion;
#if DEBUG
        using (new RivalCloseMeasurement("Organizations.Population.Incubator.NameCheck", GameMonth))
        {
#endif
        if (proposed != null && (Population.Archive.Any(c => c.Name == proposed) || _competitor.Studios.Any(s => s.Name == proposed))) return null;
#if DEBUG
        }
#endif
        var tier = wave == null && hardware == null ? CompetitorTier.Specialist : CompetitorTier.Full;
#if DEBUG
        using (new RivalCloseMeasurement("Organizations.Population.Incubator.NameCheck", GameMonth))
#endif
        if (PopulationCompany(proposed ?? "") != null) return null;
        AIStudio investor;
#if DEBUG
        using (new RivalCloseMeasurement("Organizations.Population.Incubator.InvestorQuery", GameMonth))
#endif
        investor = externalCapital > 0 || playerSponsor ? null : sponsor ?? PopulationInvestor(wave?.ParentId ?? -1);
        var funding = monthlyOrder?.FundingSource ?? MonthlyVentureFundingSource.Legacy;
        bool subsidiary = funding == MonthlyVentureFundingSource.Subsidiary;
        bool selfFunded = funding == MonthlyVentureFundingSource.FounderSavings;
        if (sponsorCapital > 0) {
            if (sponsor == null || investor != sponsor || !CanFundMonthlyVenture(sponsor, sponsorCapital)) return null;
        } else if (investor != null ? !CanFinancePopulationVenture(investor) : externalCapital <= 0 && !playerSponsor) return null;
        if (subsidiary && (sponsor != investor || sponsor == null || !CanParentMonthlyVenture(sponsor, monthlyOrder.Sector, officeRegion) ||
            MonthlyParentAvailableCash(sponsor, RivalResearchAvailableCash(sponsor)) < sponsorCapital)) return null;
        int serial = Population.Serial + 1;
        string name = proposed ?? $"{kind} Works {serial}";
#if DEBUG
        using (new RivalCloseMeasurement("Organizations.Population.Incubator.NameCheck", GameMonth))
#endif
        while (CompetitorCompanyId(name) >= 0 || _competitor.Studios.Exists(s => s.Name == name)) name += " II";
        string asset = wave != null && kind == EmpireKind.AdvancedPackaging ? "foundry" : VentureAsset(kind);
        var studio = new AIStudio { Name = name, FoundedMonth = GameMonth, Money = 0,
            EmployeeCount = teamSize ?? wave?.Staff ?? PopRules.Founders, SharePrice = 0, SharesOutstanding = 100 };
        int outsideShares = subsidiary ? studio.SharesOutstanding : selfFunded ? 0 : PopRules.MinorityShares;
        if (outsideShares < studio.SharesOutstanding) studio.Shareholders[StudioShares.Founder] = studio.SharesOutstanding - outsideShares;
        if (outsideShares > 0)
            studio.Shareholders[playerSponsor ? StudioShares.Player : investor?.Name ?? StudioShares.Institution] = outsideShares;
        string source;
        int investorId, capital;
        if (playerSponsor) {
            source = StudioShares.Player;
            investorId = 0;
            capital = PopRules.SeedCash;
        } else if (investor == null) {
            source = selfFunded ? VentureTeamAccount(officeRegion) : "external-venture/" + kind.ToString().ToLowerInvariant();
#if DEBUG
            using (new RivalCloseMeasurement("Organizations.Population.Incubator.OrganizationRegister", GameMonth))
            {
#endif
            Industry.CompanyRegister.Register(source);
            investorId = Industry.CompanyRegister.Find(source);
#if DEBUG
            }
#endif
            capital = externalCapital;
        } else {
            source = investor.Name;
            investorId = CompetitorCompanyId(source);
            capital = sponsorCapital > 0 ? sponsorCapital : PopRules.SeedCash;
            investor.PostCash(-capital, StudioCashKind.Investment, name, exact: -capital);
            investor.Portfolio[name] = outsideShares;
        }
        _competitor.Studios.Add(studio); Population.Serial = serial;
        var office = officeRegion == null ? null : new CompanyOffice(officeRegion, "division/" + kind);
        CompetitorLegalCompany c;
#if DEBUG
        using (new RivalCloseMeasurement("Organizations.Population.Incubator.Admission", GameMonth))
#endif
        c = AdmitPopulationCompany(CompetitorCompanyId(name),name,GameMonth,tier,asset,office);
        // Automated spinout orders and hardware quotes can preallocate the operating alias.
        // The player-sponsored path takes a name typed in the incubation form.
        if (!playerSponsor)
        {
            string key = Industry.CompanyRegister.Companies[c.Id - 1];
            RecordGeneratedCompanyBrand(key, key, c.RegisteredOffice?.Region);
        }
        c.Funding = new(investorId, GameMonth, capital);
        if (selfFunded)
            (Industry.VentureTeamFunding ??= new()).Add(new(c.Id, GameMonth, officeRegion, capital));
        else if (monthlyOrder != null && investor == null)
            RecordF22Startup(MonthlyVentureRound(monthlyOrder.Sector), capital, c.Id);
        studio.PostCash(capital, StudioCashKind.PaidIn, source, exact: capital);
        if (hardware != null) {
#if DEBUG
            using (new RivalCloseMeasurement("Organizations.Population.Incubator.AddRival", GameMonth))
#endif
            AddRival(studio, "silicon", asset, RivalQuarter, IndustryYear);
            var maker = MarketRivals.Firms[^1];
            maker.Price = hardware.Design.Price;
            maker.Performance = hardware.Performance;
            maker.Sdk = hardware.Knowledge;
            maker.ModelBlueprints[maker.ModelQuarter] = hardware.Design;
        }
        c.ParentId = subsidiary ? investorId : wave?.ParentId ?? -1;
        c.ParentHostility = wave == null || playerSponsor ? 0 : PopRules.ParentHostility;
        if (wave != null) {
#if DEBUG
            using (new RivalCloseMeasurement("Organizations.Population.Incubator.AddRival", GameMonth))
#endif
            AddRival(studio,kind switch { EmpireKind.Hardware => "silicon", EmpireKind.Games => "toys", _ => "platform" },asset,RivalQuarter,IndustryYear);
            var f = MarketRivals.Firms[^1];
            f.Performance = Math.Max(1,wave.Architecture); f.Sdk = wave.Knowledge;
#if DEBUG
            using (new RivalCloseMeasurement("Organizations.Population.Incubator.DiplomacyRefresh", GameMonth))
#endif
            RefreshDiplomats();
            string parent = wave.ParentId == 0 ? RivalPlayer : Population.Active.Find(p => p.Id == wave.ParentId)?.Name;
            if (parent != null && DipPair(studio.Name,parent,true) is {} relation) relation.Trust = -c.ParentHostility;
        } else
#if DEBUG
            using (new RivalCloseMeasurement("Organizations.Population.Incubator.DiplomacyRefresh", GameMonth))
#endif
            RefreshDiplomats();
        var d = c.Divisions.Find(unit => unit.Kind == kind);
        if (wave != null && d == null && PopulationCanAcquire(c.Name,kind)) {
            d = new() { Kind = kind };
            c.Divisions.Add(d);
            SyncPopulationJobs(c,studio,MarketRivals.Firms.Find(f => f.Name == c.Name));
        }
        d ??= c.Divisions[0];
        d.Quota = PopRules.ExplorationQuota; d.Knowledge = hardware?.Knowledge ?? wave?.Knowledge ?? 0;
        if (officeRegion != null) { d.Hub = officeRegion; d.Hubs = [officeRegion]; }
        if (hardware != null) foreach (var division in c.Divisions) { division.Hub = officeRegion; division.Hubs = [officeRegion]; }
        _companyListNeedRebuild = true;
        return studio;
    }

    private void QueuePopulationWave(int parentId, EmpireKind kind, int people, EmpireTerms terms, int month,
        double knowledge, double architecture, string applicantRegion = null)
    {
        var incubators = Population.Incubators;
        if (terms == EmpireTerms.Buyout || people <= 0 || incubators.Count >= PopulationIncubatorQueueLimit ||
            incubators.Exists(w => w.ParentId == parentId && w.Department == kind)) return;
        string key = $"population/{parentId}/{(int)kind}";
        double Roll(string salt) => RivalDraw(MarketRivals.Seed, month, key + salt, 10000) / 10000d;
        if (Roll("/spin") >= PopRules.SpinChance) return;
        int reserved = Math.Min(Math.Min(people, PopRules.Founders), applicantRegion == null ? Empire.TalentPool : people);
        if (reserved <= 0) return;
        double inherit = PopRules.InheritMin + Roll("/inherit") * (PopRules.InheritMax - PopRules.InheritMin);
        int quarters = PopRules.SpinMinQuarters + RivalDraw(MarketRivals.Seed, month, key + "/term", PopRules.SpinMaxQuarters - PopRules.SpinMinQuarters + 1);
        int due = month + 3 * quarters;
        // Overflow keeps its talent in the existing pool and regional labour market.
        if (incubators.Count(w => w.Due == due) >= PopulationIncubatorAttemptsPerMonth) return;
        if (applicantRegion == null) Empire.TalentPool -= reserved;
        var next = new CompetitorIncubator(parentId, kind, due, reserved, inherit * knowledge, inherit * architecture) {
            ApplicantRegion = applicantRegion
        };
        int slot = Population.Incubators.FindIndex(w => w.Due > next.Due || w.Due == next.Due && (w.ParentId > next.ParentId || w.ParentId == next.ParentId && w.Department > next.Department));
        Population.Incubators.Insert(slot < 0 ? Population.Incubators.Count : slot,next);
        Population.IncubatorsScheduled = true;
    }
    private void QueuePlayerPopulationWave(EmpireAlumni wave)
    {
        EnsureCompetitorPopulation();
        QueuePopulationWave(0,wave.Specialty,wave.People,wave.Terms,wave.Month,
            wave.DepartmentKnowledge ?? Empire.Find(wave.Specialty)?.Knowledge ?? 0,wave.ArchitectureKnowledge ?? IndustryTech.ArchitecturePerformance);
    }
    internal void RecordCompetitorLayoff(string name, EmpireKind kind, int exits, int companyBefore, int divisionBefore, EmpireTerms terms)
    {
        if (!HasIndustryCampaign || exits <= 0 || exits > companyBefore || exits > divisionBefore || PopulationCompany(name) is not {} parent) return;
        var cuts = parent.Cuts;
        cuts.RemoveAll(x => x.Month <= GameMonth - EmpireLegalRules.LayoffWindowMonths);
        cuts.Add(new(GameMonth,kind,exits,companyBefore,divisionBefore));
        var local = cuts.Where(x => x.Department == kind).ToArray();
        string home = (parent.RegisteredOffice ?? ResolveCompanyOffice(parent)).Region;
        string hub = parent.Divisions.Find(d => d.Kind == kind)?.Hub ?? home;
        int companyBaseline = cuts.Max(x => x.CompanyBefore);
        int divisionCompanyBaseline = local.Max(x => x.CompanyBefore);
        bool company = EmpireLegalRules.For(IndustryYear, home, companyBaseline)
            .IsCompanyWave(cuts.Sum(x => (long)x.People), companyBaseline);
        bool division = EmpireLegalRules.For(IndustryYear, hub, divisionCompanyBaseline)
            .IsDivisionWave(local.Sum(x => (long)x.People), local.Max(x => x.DivisionBefore));
        if (!company && !division) return;
        int people = company ? cuts.Sum(x => x.People) : local.Sum(x => x.People);
        if (company) cuts.Clear(); else cuts.RemoveAll(x => x.Department == kind);
        // Match actual regional jobseekers when the incubator matures. There is no extra anonymous seat for these cuts.
        QueuePopulationWave(parent.Id, kind, people, terms, GameMonth, 0, 0, hub);
    }
    private void TryFundRegionalAlumni(CompetitorIncubator wave)
    {
        // Already hired and already signed applicants have left the visible candidate pool.
        string parent = PopulationById(wave.ParentId)?.Name ?? Population.Archive.Find(company => company.Id == wave.ParentId)?.Name;
        if (parent == null || wave.Staff < 2) return;
        var domain = AssetTalentDomain(wave.Department);
        var founders = Recruitment.ActiveJobseekers(GameMonth).Where(p => p.Origin == parent && p.Domain == domain &&
                p.Source == TalentSource.Released && p.Region == wave.ApplicantRegion && p.Salary > 0 &&
                !MarketRivals.Scientists.Any(s => s.MarketPersonId == p.Id) &&
                (ApplicantCovenant(p, GameMonth) is not {} term || term.Until >= 0 && term.Until <= GameMonth))
            .OrderByDescending(p => p.Career?.Knowledge ?? 0).ThenBy(p => p.Id).Take(wave.Staff).ToArray();
        var sponsor = PopulationInvestor(wave.ParentId);
        if (founders.Length < 2 || sponsor == null) return;
        var office = new AIStudio().QuoteOffice(wave.ApplicantRegion, founders.Length, GameMonth);
        decimal monthly = founders.Sum(p => (decimal)p.Salary + (decimal)F19SocialInsurance(p.Salary, wave.ApplicantRegion, GameMonth));
        if (!CareerMobility.CanFundStartup(RivalResearchAvailableCash(sponsor), PopRules.SeedCash, (decimal)office.MoveCost,
                monthly + (decimal)office.AdditionalRent)) return;
        double knowledge = CareerMobility.StartupKnowledge(founders.Select(p => p.Career ?? CareerExperience.Empty), PopRules.InheritMin);
        var studio = FundPopulationStartup(wave.Department, wave with { Staff = founders.Length, Knowledge = knowledge, Architecture = 0 },
            null, founders.Length, sponsor, officeRegion: wave.ApplicantRegion);
        if (studio == null) return;
        studio.SignOffices(office);
        foreach (var person in founders) {
            Recruitment.EmployApplicant(studio.Name, person.Id, GameMonth);
            studio.RegisterStaffContract(MarketContract(person.Id), person.Salary, ContractDepartment(person.Domain), 1);
        }
        RefreshMarketEmployment(studio);
    }

    private void ResolvePopulationIncubators()
    {
        var incubators = Population.Incubators;
        if (!Population.IncubatorsScheduled) {
            incubators.Sort((a,b) => a.Due != b.Due ? a.Due.CompareTo(b.Due) : a.ParentId != b.ParentId ? a.ParentId.CompareTo(b.ParentId) : a.Department.CompareTo(b.Department));
            Population.IncubatorsScheduled = true;
        }
        // Settle due waves in the original order, including overdue waves from older saves.
        int due = 0, attempts = 0;
        while (due < incubators.Count && incubators[due].Due <= GameMonth) {
            var wave = incubators[due++];
            if (attempts < PopulationIncubatorAttemptsPerMonth && CanAdmitBackgroundStartup()) {
                attempts++;
                if (wave.ApplicantRegion != null) {
                    TryFundRegionalAlumni(wave);
                    continue;
                }
                if (FoundPopulationStartup(wave.Department, wave) != null) continue;
            }
            ReturnPopulationWaveTalent(wave);
        }
        if (due > 0) incubators.RemoveRange(0, due);
    }

    private void ReturnPopulationWaveTalent(CompetitorIncubator wave)
    {
        // Regional founders were never removed from active jobseekers.
        if (wave.ApplicantRegion != null) return;
        Empire.TalentPool += wave.Staff;
        Empire.TalentUntil = Math.Max(Empire.TalentUntil, GameMonth + PopRules.TalentMonths);
    }
}
