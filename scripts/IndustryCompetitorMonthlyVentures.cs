using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private const int VentureGames = 0, VentureHardware = 1;
    private sealed record MonthlyGameTeam(TalentApplicant[] Founders, StudioOfficeOrder Office, int Cash, CompetitorStartupGame Game = null);

    internal static int MonthlyVentureAttempts(int seed, int month) =>
        1 + RivalDraw(seed, month, "population/monthly-venture/attempts", 3);

    private static CompanyEquityRound MonthlyVentureRound(int sector) =>
        IndustryCompetitorPopulation.VentureKinds[sector] is EmpireKind.Hardware or EmpireKind.Fab or
            EmpireKind.AdvancedPackaging or EmpireKind.ArchitectureLab ? CompanyEquityRound.Venture : CompanyEquityRound.Angel;

    internal static bool CanUseMonthlyVenturePool(int signedMonth, int lastWindow, int fundingYear, int windowYear, int bookYear) =>
        lastWindow > 0 && lastWindow <= signedMonth && fundingYear == windowYear && fundingYear == bookYear;

    private decimal MonthlyVenturePool(int sector, int signedMonth)
    {
        int window = Industry.F22LastEquityClose;
        if (window <= 0 || !CanUseMonthlyVenturePool(signedMonth, window, CalendarYearAt(signedMonth - 1),
                CalendarYearAt(window - 1), Industry.F22EquityPoolYear)) return 0;
        // Draw only the window's existing annual budget, at that window's funding-market scale.
        return Math.Max(0, F22PoolRemaining(MonthlyVentureRound(sector), window));
    }

    private bool CanFundMonthlyVenture(AIStudio sponsor, int capital) =>
        capital > 0 && sponsor is { IsOperating: true } && !ControlsCorporateStudio(sponsor) && !EcoGameStartupProtected(sponsor) &&
        PopulationCompany(sponsor.Name) is { Id: > 0, InRestructuring: false } company && !CourtFrozen(company.Id) &&
        RivalResearchAvailableCash(sponsor) >= capital;

    private bool CanParentMonthlyVenture(AIStudio sponsor, int sector, string region) =>
        sector != VentureHardware && PopulationCompany(sponsor.Name) is { } company &&
        GetCompanyFinance(company.Id) is { Frozen: false, Phase: CompanyFinancePhase.Healthy } &&
        StudioOfficeRegion(sponsor) == region && CompetitorOperatesDepartment(company.Id, IndustryCompetitorPopulation.VentureKinds[sector]);

    private decimal MonthlyParentAvailableCash(AIStudio studio, decimal payrollProtectedCash)
    {
        double operatingSurplus = CompetitorInvestmentCash(studio);
        return double.IsFinite(operatingSurplus) && operatingSurplus > 0
            ? Math.Min(payrollProtectedCash, (decimal)Math.Min(operatingSurplus, int.MaxValue)) : 0;
    }

    private sealed class VentureSponsorBudgets
    {
        private readonly Dictionary<int, decimal> _funds = new();
        private readonly Dictionary<(int Sector, string Region), List<int>> _parents = new();

        internal void Add(PopulationInvestorClose investor, string region, IEnumerable<int> sectors)
        {
            _funds.Add(investor.Id, investor.Available);
            foreach (int sector in sectors)
            {
                var key = (sector, region);
                if (!_parents.TryGetValue(key, out var parents)) _parents.Add(key, parents = new());
                parents.Add(investor.Id);
            }
        }

        internal PopulationInvestorClose Largest(int sector, string region)
        {
            var top = default(PopulationInvestorClose);
            if (_parents.TryGetValue((sector, region), out var parents))
                foreach (int id in parents)
                    if (_funds[id] > top.Available || _funds[id] == top.Available && id < top.Id)
                        top = new(id, _funds[id]);
            return top;
        }

        internal void Reserve(int parent, int cash) => _funds[parent] -= cash;
    }

    // Decision-local only. Admission must still use the live applicant pool after earlier hires.
    private ILookup<(TalentMarketDomain, string), TalentApplicant> VentureApplicantIndex()
    {
        var scientists = MarketRivals.Scientists.Select(s => s.MarketPersonId).ToHashSet();
        return Recruitment.ActiveJobseekers(GameMonth).Where(p => !scientists.Contains(p.Id) &&
            (ApplicantCovenant(p, GameMonth) is not {} term || term.Until >= 0 && term.Until <= GameMonth))
            .ToLookup(p => (p.Domain, CareerApplicantRegion(p)));
    }

    private TalentApplicant[] VentureApplicants(TalentMarketDomain domain, string region,
        ILookup<(TalentMarketDomain, string), TalentApplicant> index = null, long[] founderIds = null)
    {
        TalentApplicant[] Rank(IEnumerable<TalentApplicant> people) => VentureRankedApplicants(people, region).Take(PopRules.Founders).ToArray();
        bool Eligible(TalentApplicant p) => p.Domain == domain &&
            CareerApplicantRegion(p) == region && !MarketRivals.Scientists.Any(s => s.MarketPersonId == p.Id) &&
            (ApplicantCovenant(p, GameMonth) is not {} term || term.Until >= 0 && term.Until <= GameMonth);
        if (index != null) return Rank(index[(domain, region)].Where(p => founderIds == null || founderIds.Contains(p.Id)));
        if (founderIds == null) return Rank(Recruitment.ActiveJobseekers(GameMonth).Where(Eligible));
        var result = Rank(Recruitment.ActiveJobseekers(GameMonth, founderIds).Where(Eligible));
#if DEBUG
        if (SteamManager.QaIsolationActive && Environment.GetEnvironmentVariable("GDT_VERIFY_FOUNDERS") == "1") {
            var reference = Rank(Recruitment.ActiveJobseekers(GameMonth).Where(Eligible).Where(p => founderIds.Contains(p.Id)));
            if (!reference.SequenceEqual(result)) throw new InvalidOperationException("Founder shortlist mismatch");
            Godot.GD.Print($"FOUNDERS PASS month={GameMonth} count={result.Length}");
        }
#endif
        return result;
    }

    private IEnumerable<TalentApplicant> VentureRankedApplicants(IEnumerable<TalentApplicant> people, string region) =>
        people.OrderByDescending(p => p.Career?.Knowledge ?? 0).ThenBy(p => p.Id).DistinctBy(p => p.Id)
            .Select(p => p with { Salary = Math.Max(p.Salary, MarketWage(p, region)) });

    private bool VentureWallet(string region, int observed, HouseholdUse use) =>
        ClosedConsumerDemand(region, observed)?.Parts[(int)use] is {} part &&
        part.BudgetCents > part.GrossCents - part.ImmediateRefundCents;

    [System.Diagnostics.Conditional("DEBUG")]
    private void TraceGameVenture(string stage, string region, int observed, int founded, string reason, object facts = null)
    {
        if (Godot.OS.GetEnvironment("GDT_ECO_GAME_VENTURE_TRACE") != "1") return;
        Godot.GD.Print("ECO_GAME_VENTURE_CHECK " + System.Text.Json.JsonSerializer.Serialize(
            new { month = GameMonth, observed, founded, stage, region, reason, facts }));
    }

    private MonthlyGameTeam QuoteMonthlyGameTeam(string region, int observed, int founded, int limit,
        ILookup<(TalentMarketDomain, string), TalentApplicant> index = null, long[] founderIds = null, TalentApplicant[] applicants = null)
    {
        string stage = founderIds == null ? "screen" : "apply_quote";
        if (!VentureWallet(region, observed, HouseholdUse.Games)) {
            TraceGameVenture(stage, region, observed, founded, "household_wallet");
            return null;
        }
        applicants ??= VentureApplicants(TalentMarketDomain.Games, region, index, founderIds);
        if (founderIds != null && applicants.Length != founderIds.Length) {
            TraceGameVenture(stage, region, observed, founded, "signed_founders_unavailable", new { expected = founderIds, eligible = applicants.Select(p => p.Id).ToArray() });
            return null;
        }
        if (applicants.Length == 0) TraceGameVenture(stage, region, observed, founded, "no_eligible_games_applicants");
        for (int count = applicants.Length; count > 0; count--) {
            if (founderIds != null && count != applicants.Length) break;
            var people = applicants.Take(count).ToArray();
            if (people.Any(p => p.Salary <= 0)) {
                TraceGameVenture(stage, region, observed, founded, "nonpositive_wage", new { count });
                continue;
            }
            var office = new AIStudio().QuoteOffice(region, people.Length, founded);
            int delivery = (int)EmpireExploration.SplitStaff(count, EmpireExploration.Effective(PopRules.ExplorationQuota, false)).Delivery;
            if (delivery <= 0) {
                TraceGameVenture(stage, region, observed, founded, "no_delivery_seats", new { count });
                continue;
            }
            // Match F19SignedRivalRoster ordering and RivalGameLabor for one original project.
            double capacity = people.OrderBy(p => p.Id).Take(delivery).Sum(p =>
                TalentProgression.EffectivePersonMonths(p.Rank, p.Ability, 1, 1)) / delivery *
                Math.Min(FixF23DecisionRules.Current.GameTeamSize, (double)delivery);
            if (!(capacity > 0) || !double.IsFinite(capacity)) {
                TraceGameVenture(stage, region, observed, founded, "invalid_labor_capacity", new { count, delivery });
                continue;
            }
            var quote = QuoteGameStartup(region, observed, founded, capacity, delivery, people, office, stage);
#if DEBUG
            if (Godot.OS.GetEnvironment("GDT_ECO_ENTRY_TRACE") == "1")
                Godot.GD.Print("ECO_ENTRY_GAME " + System.Text.Json.JsonSerializer.Serialize(new { GameMonth, founded, region, count, delivery, capacity, founders = people.Select(p => p.Id), quote, cash = quote?.Cash, limit }));
#endif
            if (quote is { Cash: > 0 } && quote.Cash <= limit) return new(people, office, (int)Math.Ceiling(quote.Cash), quote.Route);
            if (quote != null) TraceGameVenture(stage, region, observed, founded,
                quote.Cash > limit ? "quote_over_cap" : "nonpositive_quote", new { count, limit, cash = quote.Cash });
        }
        return null;
    }

    internal static double VentureAudienceWeight(OpeningUserFact fact, OpeningUserFact previous)
    {
        // Repeated opening anchors are stocks, so selecting the same anchor in successive years adds no growth.
        if (fact?.ReferenceYear is not int year || previous?.ReferenceYear is not int prior || year <= prior ||
            fact.Area != previous.Area || fact.MethodId != previous.MethodId || string.IsNullOrEmpty(fact.MethodId) ||
            fact.Status == "scenario" || previous.Status == "scenario" ||
            !double.IsFinite(fact.Value) || !double.IsFinite(previous.Value) || fact.Value < 0 || previous.Value < 0) return 1;
        double growth = (fact.Value - previous.Value) / Math.Max(1, previous.Value) / (year - prior);
        return 1 + .5 * Math.Clamp(growth, -1, 1);
    }

    internal static double VentureEconomyWeight(string region, int year, int sector)
    {
        var economies = EconomicRegionCatalog.Economies(region);
        if (economies.Count == 0) return 1;
        double users = 0, freedom = 0;
        foreach (var economy in economies)
        {
            var data = EconomyData.Get(economy.Code, year);
            // Computer users are the addressable base for both ordinary game and hardware ventures.
            double audience = data.Computers;
            if (audience <= 0) continue;
            double startup = Math.Clamp(EconomyTrade.Policy(economy.Code, year).Startup / 100d, 0, 1);
            users += audience;
            freedom += audience * startup;
        }
        if (users > 0) return Math.Clamp(freedom / users, .01, 1);
        // Early years may have no recorded users; retain a regional policy baseline.
        double average = economies.Average(e => Math.Clamp(EconomyTrade.Policy(e.Code, year).Startup / 100d, 0, 1));
        return Math.Clamp(average, .01, 1);
    }

    private void PlanMonthlyVentures()
    {
        int month = GameMonth, observed = month - 1;
        if (month <= 0 || Population.Month != month || Population.VentureOrders.Count != 0) return;
        bool HasVentureSlot() => Population.VentureOrders.Count < PopRules.VentureMaxBirths;
        var kinds = IndustryCompetitorPopulation.VentureKinds;
        var budgets = new VentureSponsorBudgets();
        foreach (var investor in ReadPopulationInvestors())
        {
            if (investor.Available < 1 || RivalStudio(PopulationById(investor.Id)?.Name) is not { } studio ||
                StudioOfficeRegion(studio) is not { } region) continue;
            decimal available = MonthlyParentAvailableCash(studio, investor.Available);
            if (available < 1) continue;
            budgets.Add(investor with { Available = available }, region,
                Enumerable.Range(0, kinds.Length).Where(sector => CanParentMonthlyVenture(studio, sector, region)));
        }
        var savings = AvailableVentureTeamSavings();
        var pools = new Dictionary<CompanyEquityRound, decimal> {
            [CompanyEquityRound.Angel] = MonthlyVenturePool(VentureGames, month),
            [CompanyEquityRound.Venture] = MonthlyVenturePool(VentureHardware, month)
        };
        var applicantIndex = VentureApplicantIndex();
        var reservedFounders = new HashSet<long>();
        var hardwareReservations = new HardwareVentureReservations();
        var claims = new VentureEvidenceReservations(this);
        var signedOn = _calendar.DateOf(BusinessDay);

        decimal FounderLimit(int sector, string region) => VentureTeamCanSelfFund(sector) ? savings.GetValueOrDefault(region) : 0;
        int FundingLimit(int sector, string region) => (int)Math.Min(int.MaxValue,
            Math.Max(pools[MonthlyVentureRound(sector)], Math.Max(budgets.Largest(sector, region).Available, FounderLimit(sector, region))));

        bool Sign(int sector, string region, string economy, int cash, long[] founders,
            DmFirmVentureEvidence evidence, HardwareEntryAnalysis hardware = null)
        {
            if (!HasVentureSlot() || cash <= 0 || founders.Any(reservedFounders.Contains) ||
                hardware != null && !hardwareReservations.Fits(hardware.Device, hardware.Claims)) return false;
            var order = new CompetitorVentureOrder(-1, sector, month, cash) {
                MonthlyFunding = true, GameRegion = sector == VentureGames ? region : null,
                GameFounderIds = sector == VentureGames ? founders : null,
                HardwareRegion = sector == VentureHardware ? region : null,
                HardwareDevice = hardware?.Device, HardwareFounderIds = hardware == null ? null : founders,
                HardwarePreparationSystem = hardware?.PreparationSystem, HardwarePreparationMajor = hardware?.PreparationMajor,
                StartupRegion = sector >= 2 ? region : null, StartupEconomy = economy,
                IndustryFounderIds = sector >= 2 ? founders : null, Evidence = evidence
            };
            if (!claims.Fits(order, hardware)) return false;
            var parent = budgets.Largest(sector, region);
            var round = MonthlyVentureRound(sector);
            if (FounderLimit(sector, region) >= cash)
            {
                savings[region] -= cash;
                order = order with { FundingSource = MonthlyVentureFundingSource.FounderSavings };
            }
            else if (parent.Available >= cash)
            {
                budgets.Reserve(parent.Id, cash);
                order = order with { InvestorId = parent.Id, FundingSource = MonthlyVentureFundingSource.Subsidiary };
            }
            else if (pools[round] >= cash)
            {
                pools[round] -= cash;
                order = order with { FundingSource = MonthlyVentureFundingSource.Capital };
            }
            else return false;
            Population.VentureOrders.Add(order);
            claims.Reserve(order, hardware);
            reservedFounders.UnionWith(founders);
            if (hardware != null) {
                hardwareReservations.Reserve(hardware.Device, hardware.Claims);
                TraceSignedHardwareVenture(order, hardware);
            }
#if DEBUG
            if (Godot.OS.GetEnvironment("GDT_ECO_ENTRY_TRACE") == "1")
                Godot.GD.Print("ECO_ENTRY_SIGN " + System.Text.Json.JsonSerializer.Serialize(order));
#endif
            return true;
        }

        foreach (var demand in claims.Projects(observed).OrderBy(row => row.BuyerEconomy, StringComparer.Ordinal)
            .ThenBy(row => row.Region, StringComparer.Ordinal).ThenBy(row => row.Key.Industry)
            .ThenBy(row => row.Key.Started).ThenBy(row => row.Key.Buyer).ThenBy(row => row.Key.Project, StringComparer.Ordinal))
        {
            if (!HasVentureSlot()) return;
            int sector = Array.IndexOf(kinds, demand.Key.Industry);
            if (sector < 2 || !VentureTechnologyReady(demand.Key.Industry) || FundingLimit(sector, demand.Region) <= 0 ||
                Population.ClaimedVentureProjects?.Contains(demand.Key) == true) continue;
            var eligible = VentureRankedApplicants(applicantIndex[(AssetTalentDomain(demand.Key.Industry), demand.Region)],
                demand.Region).Where(person => !reservedFounders.Contains(person.Id));
            foreach (var people in eligible.Chunk(PopRules.Founders))
            {
                if (QuoteIndustryTeam(demand.Key.Industry, demand.Region, people) is not { } team ||
                    !CanHireVentureFounders(people)) continue;
                string domicile = null;
                if (signedOn is { } date && !TryChooseVentureDomicile(demand, team, date, out domicile)) continue;
                if (Sign(sector, demand.Region, domicile, team.Cash, people.Select(person => person.Id).ToArray(),
                    new(observed, demand.Key))) break;
            }
        }

        foreach (string region in EconomicRegionCatalog.ActiveIds.Order(StringComparer.Ordinal))
        {
            if (!HasVentureSlot()) return;
            if (claims.GameGap(region, observed) <= 0 || FundingLimit(VentureGames, region) <= 0) continue;
            var local = VentureRankedApplicants(applicantIndex[(TalentMarketDomain.Games, region)], region);
            foreach (var people in local.Where(person => !reservedFounders.Contains(person.Id)).Chunk(PopRules.Founders))
            {
                if (!HasVentureSlot()) return;
                // Limit the aggregate by the same closed game wallet/shortage window. The planning
                // hurdle is one forecast startup outlay of unmet retail value per accepted team.
                int limit = (int)Math.Min(FundingLimit(VentureGames, region), claims.GameGap(region, observed) / 100);
                if (limit <= 0) break;
                int teamLimit = (int)Math.Min(limit, FounderLimit(VentureGames, region));
                var team = teamLimit > 0 && teamLimit < limit
                    ? QuoteMonthlyGameTeam(region, observed, month + 1, teamLimit, applicants: people) : null;
                team ??= QuoteMonthlyGameTeam(region, observed, month + 1, limit, applicants: people);
                if (team != null && CanHireVentureFounders(team.Founders))
                    Sign(VentureGames, region, null, team.Cash, team.Founders.Select(person => person.Id).ToArray(),
                        new(observed, Cents: 100L * team.Cash));
            }
        }

        // Controlled hardware firms use a different manufacturing path. The independent appraisal uses F22.
        int hardwareLimit = (int)Math.Min(PopRules.SeedCash, pools[MonthlyVentureRound(VentureHardware)]);
        if (HasVentureSlot() && hardwareLimit > 0)
            foreach (var candidate in HardwareVentureCandidates(month, committedCapital: hardwareLimit, allDevices: true)
                .Where(row => row.Analysis.Viable && row.Analysis.ObservedStockoutUnits > 0)
                .OrderBy(row => row.Analysis.Region, StringComparer.Ordinal).ThenBy(row => row.Analysis.Device)
                .ThenByDescending(row => row.Analysis.MonthlySurplus).ThenBy(row => row.Analysis.StartupCash)
                .ThenBy(row => row.People[0].Id))
            {
                if (!HasVentureSlot()) break;
                var quote = candidate.Analysis;
                if (CanHireVentureFounders(candidate.People))
                    Sign(VentureHardware, quote.Region, null, (int)Math.Ceiling(quote.StartupCash),
                        candidate.People.Select(person => person.Id).ToArray(), new(month), quote);
            }
    }

    // Legacy debug audit still exercises the old call signature. Only actual founders reserve seats.
    private static bool VentureTeamAvailable(int sector, string region, long[] founders,
        HashSet<(int, string)> signed, HashSet<long> reserved) => !founders.Any(reserved.Contains);

    private sealed class HardwareVentureReservations
    {
        private readonly Dictionary<(string, IndustryDevice), int> _units = new();
        private readonly Dictionary<string, long> _cents = new(StringComparer.Ordinal);

        internal bool Fits(IndustryDevice device, HardwareEntryClaim[] claims)
        {
            if (claims is not { Length: > 0 }) return false;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in claims) {
                if (c.Units <= 0 || c.Cents <= 0 || c.Limit < c.Units || c.Budget < c.Cents || !seen.Add(c.Region) ||
                    _units.GetValueOrDefault((c.Region, device)) > c.Limit - c.Units ||
                    _cents.GetValueOrDefault(c.Region) > c.Budget - c.Cents) return false;
            }
            return true;
        }

        internal void Reserve(IndustryDevice device, HardwareEntryClaim[] claims)
        {
            foreach (var c in claims) {
                _units[(c.Region, device)] = _units.GetValueOrDefault((c.Region, device)) + c.Units;
                _cents[c.Region] = _cents.GetValueOrDefault(c.Region) + c.Cents;
            }
        }
    }

    private void ApplyMonthlyVenture(CompetitorVentureOrder order, HardwareVentureReservations reservations, VentureEvidenceReservations claims,
        Dictionary<string, decimal> savings)
    {
        void TraceApply(string reason) {
            if (order.Sector == VentureGames) TraceGameVenture("apply", order.GameRegion ?? order.StartupRegion, order.SignedMonth,
                order.SignedMonth + 1, reason, new { order.InvestorId, order.FundingSource, order.Capital, order.GameFounderIds });
        }
        AIStudio sponsor = null;
        if (order.InvestorId > 0) {
            sponsor = RivalStudio(PopulationById(order.InvestorId)?.Name);
            if (!CanFundMonthlyVenture(sponsor, order.Capital)) { TraceApply("sponsor_unavailable_or_insufficient"); return; }
        } else if (order.FundingSource == MonthlyVentureFundingSource.FounderSavings) {
            if (!VentureTeamCanSelfFund(order.Sector) ||
                savings.GetValueOrDefault(order.GameRegion ?? order.StartupRegion) < order.Capital)
            { TraceApply("founder_savings_shortfall"); return; }
        } else if (MonthlyVenturePool(order.Sector, order.SignedMonth) < order.Capital) { TraceApply("pool_shortfall"); return; }
        if (order.Sector == VentureHardware) {
            if (order.HardwareFounderIds == null && HasUnlaunchedHardwareVenture(order.HardwareRegion)) return;
            var appraisal = HardwareVentureCandidates(order.SignedMonth, order.HardwareRegion, committedCapital: order.Capital,
                allDevices: order.HardwareDevice.HasValue, founderIds: order.HardwareFounderIds).FirstOrDefault(c =>
                    (order.HardwareDevice == null || c.Analysis.Device == order.HardwareDevice) &&
                    order.HardwarePreparationSystem == c.Analysis.PreparationSystem &&
                    order.HardwarePreparationMajor == c.Analysis.PreparationMajor &&
                    (order.HardwareFounderIds == null || order.HardwareFounderIds.Order().SequenceEqual(c.People.Select(p => p.Id).Order())));
            if (appraisal?.Analysis is {} quote && reservations.Fits(quote.Device, quote.Claims) && claims.Fits(order, quote) &&
                AdmitQuotedHardwareVenture(order, order.Capital, appraisal, sponsor))
            {
                reservations.Reserve(quote.Device, quote.Claims);
                claims.Reserve(order, quote);
            }
            return;
        }
        var kind = IndustryCompetitorPopulation.VentureKinds[order.Sector];
        if (!VentureTechnologyReady(kind)) { TraceApply("technology_unavailable"); return; }
        string region = order.GameRegion ?? order.StartupRegion;
        if (order.StartupEconomy is { } economy &&
            (_calendar.DateOf(BusinessDay) is not { } foundedOn || !VentureRegistrationValid(region, economy, foundedOn) ||
                DynamicMarket.Enterprise?.OpenMonth != GameMonth)) return;
        if (!claims.Fits(order)) return;
        var named = order.IndustryFounderIds;
        var industryPeople = kind == EmpireKind.Games ? null : VentureApplicants(AssetTalentDomain(kind), region, founderIds: named);
        if (named != null && industryPeople?.Length != named.Length) return;
        var team = kind == EmpireKind.Games ? QuoteMonthlyGameTeam(region, order.SignedMonth, order.SignedMonth + 1, order.Capital, founderIds: order.GameFounderIds)
            : QuoteIndustryTeam(kind, region, industryPeople);
        if (team == null) { TraceApply("no_live_team_quote"); return; }
        if (team.Cash > order.Capital) { TraceApply("live_cap_exceeded"); return; }
        if (!CanHireVentureFounders(team.Founders)) { TraceApply("founder_hire_rejected"); return; }
        var studio = FundPopulationStartup(kind, null, null, 0, sponsor,
            externalCapital: sponsor == null ? order.Capital : 0, officeRegion: region,
            sponsorCapital: sponsor == null ? 0 : order.Capital, monthlyOrder: order);
        if (studio == null) { TraceApply("incorporation_rejected"); return; }
        if (order.FundingSource == MonthlyVentureFundingSource.FounderSavings) savings[region] -= order.Capital;
        int companyId = CompetitorCompanyId(studio.Name);
        RecordDmFirmCountry(companyId, region, order.StartupEconomy, GameMonth);
        if (team.Game != null) PopulationCompany(studio.Name).StartupGame = team.Game;
        HireVentureFounders(studio, team.Office, team.Founders);
        claims.Reserve(order, incorporated: true);
    }
}
