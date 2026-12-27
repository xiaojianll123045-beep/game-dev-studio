#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class JointCareer
{
    private async Task ProbeWorkforceRecovery()
    {
        await Open("workforce");
        await Step(1);
        string slot = null, signedHash = null;
        (string Employer, long Id, decimal Reserve, int Salary) signed = default;
        game.RunWorkforceSystemsRegression((employer, id, reserve, salary) => {
            signed = (employer, id, reserve, salary);
            signedHash = State();
            slot = Checkpoint("workforce-systems-signed");
        });
        Check(slot != null, "no signed Systems checkpoint was created");
        await Open("workforce-systems-reload", slot, 1);
        State(signedHash);
        game.CheckWorkforceSystemsDiskReload(signed.Employer, signed.Id, signed.Reserve, signed.Salary);
        Log("workforce-systems-disk-reload", new { signed.Employer, signed.Id, signed.Reserve, signed.Salary });
    }

    private async Task ProbeWorkforcePlatform()
    {
        const int lastSearchMonth = 144;
        await Open("workforce-platform");
        Check(seed == 203UL, "workforce-platform requires replay seed 203");
        for (int month = 1; month <= lastSearchMonth; month++) {
            await Step(month);
            var offer = game.FindWorkforceCommissionPlatform();
            if (offer.Platform == null) continue;
            Log("workforce-platform-offer", new { offer.Sponsor, offer.Platform.Quarter });
            Log("workforce-recovery", game.RunRivalWorkforceRecoveryRegression(offer.Sponsor, offer.Platform));
            return;
        }
        throw new InvalidOperationException($"workforce-platform: seed {seed} had no funded, previously launched platform with matching settled sale receipts through M{lastSearchMonth}");
    }
}

public partial class GameManager
{
    private const int WorkforceCommissionSponsorCost = 200_000;

    private static void CheckWorkforce(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("workforce: " + reason);
    }

    private AIStudio OpenWorkforceEmployer()
    {
        // A founding wave creates a Full operator with an audit journal.
        var founding = new CompetitorIncubator(-1, EmpireKind.Games, GameMonth, 0, 0, 1);
        var studio = FundPopulationStartup(EmpireKind.Games, founding, "QA Workforce Studio", 0, null, 2_000_000);
        CheckWorkforce(studio != null && studio.EmployeeCount == 0, "independent zero-seat fixture");
        return studio;
    }

    internal void RunWorkforceSystemsRegression(Action<string, long, decimal, int> checkpointSystems)
    {
        var studio = OpenWorkforceEmployer();
        CheckRegionalIntake(CheckWorkforce);
        CheckFundedSystemsRecruitment(studio, CheckWorkforce, checkpointSystems);
    }

    internal (string Sponsor, IndustryStudioPlatform Platform) FindWorkforceCommissionPlatform()
    {
        // Require a sale before the fixture's signing month and a matching settled shipment history.
        var receipts = Industry.MarketDeviceSales.ToLookup(s => (s.CompanyId, s.ModelQuarter));
        foreach (var firm in MarketRivals.Firms.OrderBy(f => f.Name, StringComparer.Ordinal)) {
            if (OriginalPartyCash(firm.Name) < WorkforceCommissionSponsorCost) continue;
            foreach (var platform in ListCommissionPlatforms(firm.Name).OrderBy(p => p.Quarter)) {
                if (OriginalTargetCanShip(platform) &&
                    firm.ShippedModels.TryGetValue(platform.Quarter, out var shipment) &&
                    shipment.FirstShipment < GameMonth && shipment.TotalShipped > 0 &&
                    receipts[(CompetitorCompanyId(firm.Name), platform.Quarter)].Sum(s => (long)s.Units) == shipment.TotalShipped)
                    return (firm.Name, platform);
            }
        }
        return default;
    }

    internal object RunRivalWorkforceRecoveryRegression(string sponsor, IndustryStudioPlatform platform)
    {
        void Check(bool ok, string reason) => CheckWorkforce(ok, reason);
        var studio = OpenWorkforceEmployer();
        studio.Reputation = 0;
        string area = StudioOfficeRegion(studio) ?? HomeRegion;
        // Isolate recruitment candidates from random opening vacancies and supply.
        _recruitment = new TalentMarket(203UL);
        var candidate = Recruitment.AddReleased(new TalentApplicant(0, "QA Workforce Developer", TalentMarketDomain.Games,
            0, 12, 1, GameMonth, GameMonth, TalentSource.Released) { Region = area }, GameMonth);
        const TalentMarketDomain domain = TalentMarketDomain.Games;
        bool Plan() => TryRecoverRivalWorkforce(studio, GameMonth, new HashSet<(string, TalentMarketDomain)>());
        StudioCashBook AuditBook()
        {
            var company = PopulationCompany(studio.Name) ?? throw new InvalidOperationException("workforce: studio missing from population register");
            var book = company.CashBook ?? throw new InvalidOperationException($"workforce: {company.Tier} studio missing Tier-One journal");
            Check(company.Tier == CompetitorTier.Full && studio.Audited && ReferenceEquals(studio.CashCompany, company) &&
                ReferenceEquals(studio.CashManager, this) && book.Vouchers != null, "registered studio is bound to its live audit journal");
            return book;
        }
        int Fees() => AuditBook().Vouchers.Count(v => v.Kind == StudioCashKind.Payroll && v.Source == "recruitment");
        Check(AuditBook().Vouchers.Single(v => v.Kind == StudioCashKind.PaidIn).ExactAmount == 2_000_000m,
            "founding capital is backed by a real exact Tier-One voucher");
        decimal initial = studio.Wallet.Available;
        Check(!Plan() && Fees() == 0 && studio.Wallet.Available == initial, "same wallet with no payable project");
        var order = new OriginalProductOrder(sponsor, studio.Name, studio.Name, "QA Workforce Contract", (GameGenre)0, (GameTheme)0,
            OriginalProductAgreement.PlatformCommission, platform, GameMonth - 1, GameMonth + 4,
            WorkforceCommissionSponsorCost, 20_000, .5, 0, 3, F16Development.Value.ExclusiveMonths);
        Check(ValidOriginalOrder(order, GameMonth) && OriginalCanShip(order), "commission fixture has a valid saved agreement and shipping target");
        (Industry.OriginalProductOrders ??= new()).Add(order);
        Check(ReadWorkforceOpportunity(studio, domain, false) is not null, "one additional developer would make the signed delivery feasible");

        var queue = Industry.OriginalProductOrders;
        queue.Insert(0, order with { Title = "Earlier committed delivery" });
        Check(WorkforceContractCapacity(studio, order, queue, 1) == 0 &&
            !WorkforceCrossesDeliveryThreshold(.5, 0, WorkforceContractCapacity(studio, order, queue, 1), false),
            "earlier team consumes the extra seat before the project clamp");
        queue.RemoveAt(0);
        int team = F16Development.Value.ProductTeam;
        Check(WorkforceClampedContractWork(team + 1, 0, 0, team) == WorkforceClampedContractWork(team, 0, 0, team),
            "above team cap losing one seat does not reduce delivery");
        CheckRivalHardwareRecovery(Check);

        // Swap only the commercial evidence and wallet/identity in negative branches.
        void SetCash(decimal cash)
        {
            decimal change = cash - studio.Wallet.Available;
            studio.PostCash((double)change, StudioCashKind.Grant, "qa-workforce/cash", exact: change);
        }
        int market = MarketWage(candidate, area);
        var preview = new TalentVacancy(0, studio.Name, domain, 0, 0, 1, int.MaxValue,
            MarketAttraction(domain, market, studio) + 20, GameMonth - TalentMarket.OfferMonths, false, true, true);
        int salary = Recruitment.QuoteOffer(preview, candidate, market);
        decimal required = WorkforceRequiredCash(studio, ReadWorkforceOpportunity(studio, domain, false).Value,
            domain, salary, TalentMarket.PostingFee + TalentMarket.OfferFee).Value;
        SetCash(required - 1m);
        Check(!WorkforceBudget(studio, ReadWorkforceOpportunity(studio, domain, false).Value, domain, salary,
            TalentMarket.PostingFee + TalentMarket.OfferFee) && !Plan() && Fees() == 0, "exactly one yuan short cannot post or sign");
        SetCash(initial);
        var court = CourtAccount(CompetitorCompanyId(studio.Name));
        var previousStage = court.Stage;
        court.Stage = CompetitorCourtStage.Court;
        Check(!Plan() && Fees() == 0, "court restriction cannot post or sign");
        court.Stage = previousStage;
        var undo = IndustryKernelMonthUndo.Begin(this);
        try {
            _recruitment = new TalentMarket(203UL);
            Recruitment.AddReleased(candidate with { Id = 0, Domain = TalentMarketDomain.Hardware }, GameMonth);
            Check(!Plan() && studio.EmployeeCount == 0 && Fees() == 0 && Recruitment.Pending.Count == 0,
                "wrong specialty cannot post, sign, or start");
        } finally { undo.Restore(); undo.Release(); }

        undo = IndustryKernelMonthUndo.Begin(this);
        try {
            var blocked = new HashSet<(string, TalentMarketDomain)>();
            Check(!TryRecoverRivalWorkforce(studio, GameMonth, blocked, (_, _, _, _, pay) => {
                Check(pay(TalentMarket.OfferFee), "staged offer fee");
                return null;
            }) && blocked.Count == 0 && Fees() == 0 && studio.Wallet.Available == initial &&
                !Recruitment.Jobs.Any(j => j.Company == studio.Name) && !Recruitment.Offers.Any(),
                "failed bid has no cash, no residual vacancy, and does not suppress ordinary AI demand");
            studio.Reputation = 100;
            ProcessRivalRecruitment(new MarketDemand(studio.Name, domain, 0, 0, 1, Math.Max(10_000, 2 * market)), 5);
            Check(Recruitment.Jobs.Any(j => j.Company == studio.Name && !j.Automatic) && Fees() == 2,
                "ordinary AI still uses its normal separate posting and offer charges");
        } finally { undo.Restore(); undo.Release(); }

        undo = IndustryKernelMonthUndo.Begin(this);
        try {
            Check(Plan() && Fees() == 1, "funded zero-reputation job posts and bids exactly once");
            throw new InvalidOperationException("qa-workforce/after-offer");
        } catch (InvalidOperationException e) when (e.Message == "qa-workforce/after-offer") {
            undo.Restore();
        } finally { undo.Release(); }
        Check(Fees() == 0 && studio.Wallet.Available == initial && Recruitment.Applicants.Any(p => p.Id == candidate.Id),
            "fault rolls back cash and applicant state");
        Check(Plan(), "retry posts funded role");
        Recruitment.CloseOffers(GameMonth, (job, offer) => job.Company == studio.Name &&
            job.Automatic && CanSettleRivalRecoveryHire(studio, job.Domain, offer.Salary), nextWorkday: true);
        Check(Recruitment.Pending.Count(p => p.Company == studio.Name && p.Person.Id == candidate.Id && p.Automatic) == 1 &&
            initial - studio.Wallet.Available == TalentMarket.PostingFee + TalentMarket.OfferFee && Fees() == 1,
            "one signed candidate and paid posting/offer after retry");
        var persisted = Recruitment.Save();
        _recruitment = TalentMarket.Load(persisted);
        Check(Recruitment.Pending.Count(p => p.Company == studio.Name && p.Person.Id == candidate.Id && p.Automatic) == 1,
            "recovery marker and candidate survive save/load");
        double before = OriginalMonthlyWork(order, studio.Name, Industry.OriginalProductOrders);
        var hire = Recruitment.Pending.Single(p => p.Company == studio.Name);
        decimal startCash = WorkforceRequiredCash(studio, ReadWorkforceOpportunity(studio, domain, false).Value,
            domain, hire.Person.Salary, 0).Value;
        decimal afterFees = studio.Wallet.Available;
        SetCash(startCash - 1m);
        StartTalentMarketHires();
        Check(studio.EmployeeCount == 0 && Recruitment.Pending.Any(p => p.Person.Id == candidate.Id) && Fees() == 1,
            "signed payroll revalidates exact cash before first workday");
        SetCash(afterFees);
        court = CourtAccount(CompetitorCompanyId(studio.Name));
        court.Stage = CompetitorCourtStage.Court;
        StartTalentMarketHires();
        Check(studio.EmployeeCount == 0 && Recruitment.Pending.Any(p => p.Person.Id == candidate.Id) && Fees() == 1,
            "court opened after save/load blocks the signed employee from starting");
        court.Stage = previousStage;
        StartTalentMarketHires();
        StartTalentMarketHires();
        var worker = Recruitment.Roster(studio.Name).Single(p => p.Id == candidate.Id);
        string source = MarketContract(worker.Id);
        Check(studio.EmployeeCount == 1 && studio.Reputation == 0 && worker.Contract == source &&
            studio.Payroll.Contracts.Count(c => c.Source == source && c.Count == 1 && c.Salary == worker.Salary) == 1 &&
            !Recruitment.Applicants.Any(p => p.Id == worker.Id) && !Recruitment.Pending.Any(p => p.Person.Id == worker.Id) && Fees() == 1,
            "paid unique employee and contract; no reputation grant or repeat fee");
        double after = OriginalMonthlyWork(order, studio.Name, Industry.OriginalProductOrders);
        SettleOriginalProducts();
        Check(after > before && FindOriginalProduct(order.Id).DeveloperProgress > 0, "actual contracted delivery advances");
        decimal insurance = (decimal)F19RivalSocialInsurance(studio, GameMonth);
        double wages = studio.ContractWages();
        int retentionWage = worker.Salary + 500;
        Check(TryFundRivalRetention(studio, worker, retentionWage) && studio.EmployeeCount == 1 &&
            studio.Payroll.Contracts.Single(c => c.Source == source).Salary == retentionWage &&
            Recruitment.Roster(studio.Name).Single(p => p.Id == worker.Id).Salary == retentionWage &&
            studio.ContractWages() > wages && (decimal)F19RivalSocialInsurance(studio, GameMonth) >= insurance,
            "funded retention updates existing contract and payroll/insurance basis");
        var result = new { studio.Name, worker.Id, worker.Salary, RetainedAt = retentionWage, RequiredCash = required,
            Fees = Fees(), Before = before, After = after, Progress = FindOriginalProduct(order.Id).DeveloperProgress };
        CheckLastRivalSeatDeparture(studio, worker.Id, Check);
        CheckHardwareRecruitmentDomain(studio, Check);
        return result;
    }

    private void CheckLastRivalSeatDeparture(AIStudio studio, long id, Action<bool, string> check)
    {
        int openingMonth = GameMonth;
        var undo = IndustryKernelMonthUndo.Begin(this);
        try {
            GameMonth = Math.Max(GameMonth, TalentHrRules.DecisionMonths + 1);
            Industry.OriginalProductOrders.RemoveAll(o => o.Contractor == studio.Name);
            var worker = Recruitment.Roster(studio.Name).Single(p => p.Id == id);
            check(!RemoveMarketSeat(studio, worker), "directed transfers keep the existing last-seat protection");
            Recruitment.UpdateIncumbent(studio.Name, worker with { Satisfaction = 0,
                ReviewSince = GameMonth - TalentHrRules.DecisionMonths, RaiseProtectedUntil = -1, MonthsWithoutResults = 36,
                LastResultCount = studio.Releases.Count + worker.F19ResearchProjects });
            string before = Recruitment.Save();
            _recruitment = TalentMarket.Load(before);
            decimal wallet = studio.Wallet.Available;
            SettleTalentAiResignations();
            SettleTalentAiResignations();
            var released = Recruitment.Applicants.Single(p => p.Id == id);
            check(studio.EmployeeCount == 0 && !studio.Payroll.Contracts.Any(c => c.Source == worker.Contract) &&
                studio.Wallet.Available == wallet && !Recruitment.Roster(studio.Name).Any() &&
                released.Source == TalentSource.Released && released.Origin == studio.Name && released.Region == worker.Region &&
                released.Contract == null && released.Career?.History.LastOrDefault() is { } tenure &&
                tenure.Employer == studio.Name && tenure.Ended == released.Arrival && !Recruitment.Pending.Any(p => p.Person.Id == id),
                "the overdue last AI employee closes the real contract, returns once to the regional market and incurs no severance");
            check(!TryRecoverRivalWorkforce(studio, GameMonth, new HashSet<(string, TalentMarketDomain)>()) &&
                studio.EmployeeCount == 0 && studio.Wallet.Available == wallet && !Recruitment.Jobs.Any(j => j.Company == studio.Name),
                "available talent and spare cash do not create a recovery job without commercial demand");
            string after = Recruitment.Save();
            _recruitment = TalentMarket.Load(after);
            check(Recruitment.Save() == after && Recruitment.Applicants.Count(p => p.Id == id) == 1,
                "released last employee remains one market identity after save/load");
        } finally { undo.Restore(); GameMonth = openingMonth; undo.Release(); }
        check(studio.EmployeeCount == 1 && Recruitment.Roster(studio.Name).Count(p => p.Id == id) == 1 &&
            !Recruitment.Applicants.Any(p => p.Id == id), "month rollback restores the individual and the last paid seat without duplication");
    }

    private void CheckRegionalIntake(Action<bool, string> check)
    {
        var undo = IndustryKernelMonthUndo.Begin(this);
        try {
            _recruitment = new TalentMarket(203UL);
            var regions = CareerRegionWeights();
            void Advance(int month) => Recruitment.AdvanceRegionalSupply(month, 2025, month % 12 + 1, 0, null, regions);
            for (int month = 0; month < 5; month++) Advance(month);
            string spring = Recruitment.Save();
            var fault = IndustryKernelMonthUndo.Begin(this);
            string summer = null;
            try {
                Advance(5);
                summer = Recruitment.Save();
                check(Recruitment.Applicants.Any(p => p.Source == TalentSource.Graduate), "regional graduation runs without incumbent jobs");
                throw new InvalidOperationException("qa-workforce/after-cohort");
            } catch (InvalidOperationException error) when (error.Message == "qa-workforce/after-cohort") {
                fault.Restore();
            } finally { fault.Release(); }
            check(Recruitment.Save() == spring, "rollback restores cohort IDs, clock and fractions before graduation");
            _recruitment = TalentMarket.Load(spring);
            Advance(5);
            Advance(5);
            check(Recruitment.Save() == summer, "rollback/reload replay and a duplicate close produce the same cohort exactly once");
            for (int month = 6; month < 12; month++) Advance(month);
            var pool = Recruitment.Applicants;
            check(pool.Count > 0 && pool.Count <= Math.Min(24, 3 * Math.Min(regions.Length, 8)) &&
                pool.Select(p => p.Id).Distinct().Count() == pool.Count && pool.Any(p => p.Domain == TalentMarketDomain.Games) &&
                pool.All(p => p.Source is TalentSource.Graduate or TalentSource.Supplement && p.Contract == null &&
                    regions.Any(r => r.Region == p.Region)) && !Recruitment.Jobs.Any() && !Recruitment.Offers.Any() && !Recruitment.Pending.Any(),
                "zero payroll still produces a bounded regional public cohort, with no automatic jobs or hires");
            var legacy = new TalentMarket(203UL);
            for (int month = 0; month < 12; month++) legacy.AdvanceSupply(month, 2025, month + 1, 0);
            check(legacy.Applicants.Count == 0, "non-regional market retains its prior employment-linked supply");
        } finally { undo.Restore(); undo.Release(); }
    }

    private void CheckFundedSystemsRecruitment(AIStudio studio, Action<bool, string> check,
        Action<string, long, decimal, int> checkpointSystems)
    {
        var undo = IndustryKernelMonthUndo.Begin(this);
        try {
            string area = StudioOfficeRegion(studio) ?? HomeRegion;
            string outside = CareerRegionWeights().First(r => r.Region != area).Region;
            _recruitment = new TalentMarket(203UL);
            Recruitment.AdvanceSupply(GameMonth, CalendarYearAt(GameMonth), MonthInYear, 0);
            studio.Reputation = 0;
            int originalSeats = studio.EmployeeCount;
            const TalentMarketDomain systems = TalentMarketDomain.Systems;
            var local = Recruitment.AddReleased(new TalentApplicant(0, "Local systems", systems, 0, 10, 0, GameMonth,
                GameMonth, TalentSource.Released) { Region = area }, GameMonth);
            var distant = Recruitment.AddReleased(local with { Id = 0, Name = "Distant systems", Region = outside, Ability = 14 }, GameMonth);
            int market = MarketWage(local, area);
            int cap = 2 * Math.Max(market, MarketWage(distant, area));
            const decimal reserve = 50_000m;
            const int fees = TalentMarket.PostingFee + TalentMarket.OfferFee;
            var demand = new MarketDemand(studio.Name, systems, 0, 0, 1, cap, ProjectReserve: reserve);
            decimal opening = studio.Wallet.Available;
            check(MarketAttraction(systems, cap, studio) < 30, "fixture is an unknown Systems employer");
            ProcessRivalRecruitment(demand with { ProjectReserve = null }, 5);
            check(!Recruitment.Jobs.Any() && studio.Wallet.Available == opening, "an unverified Systems job has no project attraction");
            check(PostFundedSystemsOffer(demand with { ProjectReserve = opening }) == null &&
                !Recruitment.Jobs.Any() && studio.Wallet.Available == opening, "cash pledged to a project cannot also pay recruiting and wages");
            var preview = new TalentVacancy(0, studio.Name, systems, 0, 0, 1, cap, MarketAttraction(systems, cap, studio) + 20,
                GameMonth - TalentMarket.OfferMonths, false, true);
            check(Recruitment.QuoteOffer(preview, local with { Region = outside }, market) >
                Recruitment.QuoteOffer(preview, local, market), "a candidate retains the regional move premium");
            var competing = Recruitment.Post(TalentMarket.Player, systems, 0, 0, 2, cap + 1, 100,
                GameMonth - TalentMarket.OfferMonths, _ => true, temporary: true);
            foreach (var person in new[] { local, distant })
                check(Recruitment.Offer(competing.Id, person.Id, cap + 1, MarketWage(person, area), GameMonth,
                    _ => true)?.State == TalentOfferState.Ready, "competing offer is available");
            check(PostFundedSystemsOffer(demand) == null && !Recruitment.Jobs.Any(j => j.Company == studio.Name) &&
                studio.Wallet.Available == opening, "competing offers above the project's wage ceiling prevent a charge or bid");
            Recruitment.CancelJob(competing.Id, TalentMarket.Player);
            QueueFundedRivalSystemsRecruitment(studio, cap, reserve);
            string beforeAward = Recruitment.Save();
            var fault = IndustryKernelMonthUndo.Begin(this);
            string awarded = null;
            try {
                TickTalentMarket();
                awarded = Recruitment.Save();
                throw new InvalidOperationException("qa-workforce/after-systems-award");
            } catch (InvalidOperationException error) when (error.Message == "qa-workforce/after-systems-award") {
                fault.Restore();
            } finally { fault.Release(); }
            check(Recruitment.Save() == beforeAward && studio.Wallet.Available == opening,
                "failed close restores funded job, candidate and fee state");
            TickTalentMarket();
            check(Recruitment.Save() == awarded, "retry produces the same award and person");
            var hire = Recruitment.Pending.Single(h => h.Company == studio.Name && h.Person.Domain == systems);
            check(hire.Person.Id == local.Id && hire.Person.Salary >= market && opening - studio.Wallet.Available == fees &&
                Recruitment.Applicants.Any(p => p.Id == distant.Id), "funded job pays market wage and real fees and chooses the local match");
            checkpointSystems?.Invoke(studio.Name, local.Id, reserve, hire.Person.Salary);
            string signed = Recruitment.Save();
            _recruitment = TalentMarket.Load(signed);
            check(Recruitment.Pending.Single(h => h.Person.Id == local.Id).ProjectReserve == reserve,
                "signed Systems contract preserves the exact project reserve after reload");
            var snapshot = System.Text.Json.Nodes.JsonNode.Parse(signed);
            var signedRow = snapshot["Pending"].AsArray().Single(row => row["Person"]["Id"].GetValue<long>() == local.Id).AsObject();
            decimal? ReadReserve() => TalentMarket.Load(snapshot.ToJsonString()).Pending.Single(h => h.Person.Id == local.Id).ProjectReserve;
            signedRow.Remove("ProjectReserve");
            check(ReadReserve() == null, "old pending save missing ProjectReserve stays on the legacy path");
            signedRow["ProjectReserve"] = null;
            check(ReadReserve() == null, "explicit null also stays on the legacy path");
            signedRow["ProjectReserve"] = 0m;
            check(ReadReserve() == 0m, "explicit zero preserves the funded-hire marker");
            signedRow["ProjectReserve"] = -1m;
            bool rejected = false;
            try { ReadReserve(); }
            catch (System.Text.Json.JsonException) { rejected = true; }
            check(rejected, "negative project reserve is rejected during load");
            var setback = IndustryKernelMonthUndo.Begin(this);
            int signingMonth = GameMonth;
            try {
                decimal change = reserve - studio.Wallet.Available;
                studio.PostCash((double)change, StudioCashKind.Expense, "qa-workforce/project-setback", exact: change);
                var seatsBefore = studio.OfficeSeats;
                string beforeControl = IndustryWorldHash();
                var legacyStart = IndustryKernelMonthUndo.Begin(this);
                try {
                    signedRow["ProjectReserve"] = null;
                    _recruitment = TalentMarket.Load(snapshot.ToJsonString());
                    check(studio.Wallet.Available == reserve, "legacy start sees the exact same wallet as the reserve case");
                    AdvanceBusinessThrough(SettledBusinessDays + 1);
                    check(studio.EmployeeCount == originalSeats + 1 && !Recruitment.Pending.Any(h => h.Person.Id == local.Id) &&
                        Recruitment.Roster(studio.Name).Count(p => p.Id == local.Id) == 1 &&
                        studio.Payroll.Contracts.Count(c => c.Source == MarketContract(local.Id)) == 1,
                        "same wallet and worker start under the old rule without the project reserve");
                } finally { legacyStart.Restore(); legacyStart.Release(); }
                check(IndustryWorldHash() == beforeControl && Recruitment.Pending.Single(h => h.Person.Id == local.Id).ProjectReserve == reserve,
                    "paired comparison restores identical starting state except for the legacy branch's removed reserve");
                AdvanceBusinessThrough(SettledBusinessDays + 1);
                check(studio.EmployeeCount == originalSeats && studio.OfficeSeats == seatsBefore && studio.Wallet.Available == reserve &&
                    Recruitment.Pending.Any(h => h.Person.Id == local.Id) && !Recruitment.Applicants.Any(p => p.Id == local.Id),
                    "cash lost after signing delays the hire without spending project funds or cancelling the contract");
                string waitingWorld = IndustryWorldHash();
                int waitingDays = SettledBusinessDays;
                var waitFault = new InvalidOperationException("qa-workforce/after-unfunded-business-day");
                bool waitedAtClose = false;
                check(KernelAfterFinanceProbe == null, "finance probe is unowned during the unfunded branch");
                KernelAfterFinanceProbe = () => {
                    check(SettledBusinessDays > waitingDays && studio.EmployeeCount == originalSeats && studio.OfficeSeats == seatsBefore &&
                        Recruitment.Pending.Any(h => h.Person.Id == local.Id), "month-close catch-up also waits without booking the unfunded hire");
                    waitedAtClose = true;
                    throw waitFault;
                };
                try { StepIndustryMonth(); }
                catch (InvalidOperationException error) when (ReferenceEquals(error, waitFault)) { }
                finally { KernelAfterFinanceProbe = null; }
                check(waitedAtClose && IndustryWorldHash() == waitingWorld, "unfunded month replay preserves the signed contract and full world hash");
                GameMonth = hire.SignedMonth + 3;
                StartTalentMarketHires();
                StartTalentMarketHires();
                check(studio.EmployeeCount == originalSeats && studio.Wallet.Available == reserve &&
                    !Recruitment.Pending.Any(h => h.Person.Id == local.Id) &&
                    Recruitment.Applicants.Count(p => p.Id == local.Id && p.Source == TalentSource.Released) == 1,
                    "existing contract timeout returns the same candidate once without payroll or extra fees");
            } finally { setback.Restore(); GameMonth = signingMonth; setback.Release(); }
            check(Recruitment.Save() == signed && studio.Wallet.Available == opening - fees,
                "rollback restores the funded signed contract after the missed start and eventual return");
            bool HiredOnce() => studio.EmployeeCount == originalSeats + 1 &&
                Recruitment.Roster(studio.Name).Count(p => p.Id == local.Id) == 1 &&
                studio.Payroll.Contracts.Count(c => c.Source == MarketContract(local.Id) && c.Salary == hire.Person.Salary &&
                    c.Department == IndustryDepartment.Research) == 1;
            var day = IndustryKernelMonthUndo.Begin(this);
            try {
                AdvanceBusinessThrough(SettledBusinessDays + 1);
                check(HiredOnce(), "ordinary business day with recovered funds starts the hire exactly once");
            } finally { day.Restore(); day.Release(); }

            string beforeClose = IndustryWorldHash();
            int daysBefore = SettledBusinessDays;
            check(daysBefore < _calendar.Start(GameMonth + 1) && KernelAfterFinanceProbe == null,
                "month close must fill remaining business days; finance probe is unowned");
            var baseline = IndustryKernelMonthUndo.Begin(this);
            string expected;
            try {
                StepIndustryMonth();
                check(HiredOnce(), "uninterrupted month close starts the hire exactly once");
                expected = IndustryWorldHash();
            } finally { baseline.Restore(); baseline.Release(); }
            check(IndustryWorldHash() == beforeClose, "baseline rewind restores the whole world");
            var faultAfterWorkday = new InvalidOperationException("qa-workforce/after-systems-business-day");
            int hit = 0;
            KernelAfterFinanceProbe = () => {
                check(SettledBusinessDays > daysBefore && HiredOnce(), "hire started during month-close business-day catch-up");
                hit++;
                throw faultAfterWorkday;
            };
            try { StepIndustryMonth(); }
            catch (InvalidOperationException error) when (ReferenceEquals(error, faultAfterWorkday)) { }
            finally { KernelAfterFinanceProbe = null; }
            check(hit == 1 && IndustryWorldHash() == beforeClose && Recruitment.Save() == signed,
                "month-close failure restores the whole world and the signed contract");
            StepIndustryMonth();
            check(HiredOnce() && IndustryWorldHash() == expected, "replayed month matches uninterrupted full world hash");
        } finally { undo.Restore(); undo.Release(); }
    }

    internal void CheckWorkforceSystemsDiskReload(string employer, long id, decimal reserve, int salary)
    {
        var studio = TalentStudio(employer) ?? throw new InvalidOperationException("workforce: saved employer missing");
        var hire = Recruitment.Pending.Single(h => h.Company == employer && h.Person.Id == id);
        if (hire.ProjectReserve != reserve || hire.Person.Salary != salary || hire.Person.Domain != TalentMarketDomain.Systems)
            throw new InvalidOperationException("workforce: full save lost the signed Systems terms");
        int seats = studio.EmployeeCount;
        AdvanceBusinessThrough(SettledBusinessDays + 1);
        AdvanceBusinessThrough(SettledBusinessDays + 1);
        if (studio.EmployeeCount != seats + 1 || Recruitment.Pending.Any(h => h.Person.Id == id) ||
            Recruitment.Roster(employer).Count(p => p.Id == id) != 1)
            throw new InvalidOperationException("workforce: full save did not start exactly one Systems hire");
        var contracts = studio.Payroll.Contracts.Where(c => c.Source == MarketContract(id)).ToArray();
        if (contracts.Length != 1)
            throw new InvalidOperationException("workforce: expected exactly one payroll contract for the Systems hire source");
        var contract = contracts[0];
        if (contract.Count != 1 || contract.Salary != salary || contract.Department != IndustryDepartment.Research)
            throw new InvalidOperationException("workforce: Systems payroll contract terms differ from the signed hire");
    }

    private void CheckHardwareRecruitmentDomain(AIStudio studio, Action<bool, string> check)
    {
        var undo = IndustryKernelMonthUndo.Begin(this);
        try {
            var firm = FindRivalFirm(studio.Name);
            var games = Recruitment.Roster(studio.Name).Single();
            firm.Asset = "hardware";
            check(RivalHiringDomain(firm) == TalentMarketDomain.Hardware &&
                RivalHiringDomain(new IndustryRivalFirm { Asset = "os" }) == TalentMarketDomain.Systems &&
                RivalHiringDomain(new IndustryRivalFirm { Asset = "studio" }) == TalentMarketDomain.Games,
                "only the proven hardware asset changes its default recruitment domain");
            check(TalentEmployerHasBusiness(studio.Name, TalentMarketDomain.Hardware),
                "the same hardware domain is used by the non-compete business check");
            string region = TalentEmployerRegion(studio.Name);
            var covenant = new TalentNonCompete(TalentMarket.Player, TalentMarketDomain.Hardware, region, 2000, GameMonth + 3);
            check(CanJoinTalentEmployer(covenant, studio.Name, TalentMarketDomain.Hardware, GameMonth) == (CovenantPolicy(region).Months <= 0) &&
                CanJoinTalentEmployer(covenant, studio.Name, TalentMarketDomain.Systems, GameMonth),
                "ordinary regional non-compete policy now covers hardware work but not a different domain");
            ReconcileRecruitmentRoster(studio, studio.EmployeeCount);
            check(Recruitment.Roster(studio.Name).Single().Id == games.Id &&
                Recruitment.Roster(studio.Name).Single().Domain == games.Domain,
                "existing signed talent is not silently reclassified by the asset mapping");

            _recruitment = new TalentMarket(203UL);
            studio.Reputation = 100;
            string area = StudioOfficeRegion(studio) ?? HomeRegion;
            var technician = Recruitment.AddReleased(new TalentApplicant(0, "Hardware applicant", TalentMarketDomain.Hardware, 0, 10, 0,
                GameMonth, GameMonth, TalentSource.Released) { Region = area }, GameMonth);
            ProcessRivalRecruitment(new MarketDemand(studio.Name, RivalHiringDomain(firm), 0, 0, 1, 2 * MarketWage(technician, area)), 5);
            Recruitment.CloseOffers(GameMonth, nextWorkday: true);
            var oldSave = Recruitment.Save();
            var basic = TalentMarket.Load(oldSave).Pending.Single();
            check(basic.Person.Id == technician.Id && !basic.Automatic && basic.ProjectReserve == null &&
                !oldSave.Contains("ProjectReserve", StringComparison.Ordinal),
                "ordinary hardware offer uses the normal contract and legacy pending-save shape");
        } finally { undo.Restore(); undo.Release(); }
    }

    private void CheckRivalHardwareRecovery(Action<bool, string> check)
    {
        var lowDemand = new CompetitorRetailReceipt(1, 2, 0, 0, 0, 0, 0);
        var fullDemand = lowDemand with { Orders = 10 };
        check(WorkforceMarginalDeliveries(lowDemand, lowDemand, 0, 10, 8) == 0,
            "idle capacity covers both orders after losing two units of production");
        check(WorkforceMarginalDeliveries(fullDemand, fullDemand, 0, 10, 8) == 2,
            "at full demand retaining ten rather than eight units serves two extra orders");
        check(RivalAssemblyCapacity(10, 5, null, .65).Capacity == 11 &&
            RivalAssemblyCapacity(10, -5, null, .65).Capacity == 1 &&
            RivalAssemblyCapacity(10, 5, 10, .65).Capacity == 6,
            "owned slots and wafer quota suffer the disruption once, signed lease slots are already effective");
        int highCapped = RivalAssemblyCapacity(10, 0, 1, 1).Capacity;
        int lowCapped = RivalAssemblyCapacity(8, 0, 1, 1).Capacity;
        check(highCapped == 1 && lowCapped == 1 &&
            WorkforceMarginalDeliveries(fullDemand, fullDemand, 0, highCapped, lowCapped) == 0,
            "same binding wafer cap leaves no extra deliverable units");
        var recorded = fullDemand with { Orders = 13, CutOrders = 1, Units = 9 };
        check(WorkforceMarginalDeliveries(recorded, recorded, 2, 10, 8) == 2 &&
            WorkforceMarginalDeliveries(recorded, recorded, 4, 10, 8) == 0 &&
            WorkforceMarginalDeliveries(recorded, recorded with { Units = 12 }, 2, 10, 8) == 0,
            "cancelled orders and stock/pipeline are credited once; past sales only gate consecutive shortages");

        string before = IndustryWorldHash();
        int originalMonth = GameMonth;
        int originalSequence = Industry.Economy.Sequence;
        var originalPublished = Industry.Economy.Published;
        var originalPending = Industry.Economy.Pending.ToArray();
        var undo = IndustryKernelMonthUndo.Begin(this);
        try {
            int lastClosed = Industry.Economy.Published?.Next.Closed ?? Industry.LastMonth;
            GameMonth = Math.Max(2, Math.Max(originalMonth, checked(lastClosed + 1)));
            var firm = MarketRivals.Firms.FirstOrDefault(f => PopulationDeviceMaker(f) &&
                WorkforceEmployer(RivalStudio(f.Name)) && PopulationCompany(f.Name).Divisions.Any(d => d.Kind == EmpireKind.Hardware));
            check(firm != null, "opening has an independent hardware maker");
            var studio = RivalStudio(firm.Name);
            var company = PopulationCompany(firm.Name);
            company.Divisions.RemoveAll(d => d.Kind != EmpireKind.Hardware);
            company.Divisions[0].Quota = 0;
            firm.EmpireHoldings.Clear();
            firm.DivestedLines.Clear();
            studio.EmployeeCount = 0;
            var model = new IndustryHardwareProduct { Id = firm.ModelQuarter + 1 };
            firm.Manufacturing = new CompetitorManufacturingBook { Models = [model] };
            firm.Price = 250;
            firm.LastUnitCost = 50;
            firm.Stage = 0;
            void Observe(int month) => firm.Manufacturing.RecentRetail.Add(new(month,
                [new(model.Id, 100_000, 0, 0, 0, 0, 0)], new(), new()));
            Observe(GameMonth);
            check(!ReadWorkforceOpportunity(studio, TalentMarketDomain.Hardware, false).HasValue,
                "one hardware shortage close cannot justify hiring");
            Observe(GameMonth - 1);
            check(ReadWorkforceOpportunity(studio, TalentMarketDomain.Hardware, false).HasValue,
                "two real SKU shortages justify the next productive hardware seat");
            var book = firm.Manufacturing;
            var observed = book.RecentRetail.First().Products[0];
            long through = GameMonth + 6L;
            book.Models.Add(new() { Id = model.Id + 1, Inventory = 7 });
            check(WorkforceHardwareStockCredit(firm, model, GameMonth, observed, through) == 0,
                "another model's stock cannot fill the current model's shortage");
            model.Inventory = 1;
            check(WorkforceHardwareStockCredit(firm, model, GameMonth, observed, through) == null &&
                !ReadWorkforceOpportunity(studio, TalentMarketDomain.Hardware, false).HasValue,
                "same-model stock with unknown clearance cannot be treated as empty");
            model.Inventory = 0;
            check(WorkforceHardwareStockCredit(firm, model, GameMonth, observed, through) == 0,
                "confirmed zero inventory leaves no stock credit");
            model.Blueprint.Form = IndustryDevice.Peripheral;
            string actor = IndustryReplay.StudioKey(firm.Name);
            string sku = RivalRegionalModel(firm, model);
            PostEconomicSale(actor, sku, WorldEconomy.Area.NA, EconomyProduct(model.Blueprint), observed.Orders, 0, 0);
            var pending = Industry.Economy.Pending[^1];
            check(Industry.Economy.Sequence == originalSequence + 1 && Industry.Economy.Pending.Count == originalPending.Length + 1 &&
                pending.Id == new WorldEconomy.VoucherId(GameMonth, actor, "sale", sku, originalSequence + 1) &&
                pending.Area == WorldEconomy.Area.NA && pending.Entry is WorldEconomy.Sale sale &&
                sale.Orders == observed.Orders && sale.Units == 0,
                "formal retail posting creates one matching pending voucher in the open fixture month");
            model.Inventory = 3;
            model.StockOrigins = [new("NA", 3, "NA")];
            book.Dealers.Shelves.Add(new(model.Id, "NA", 1, 100));
            check(WorkforceHardwareStockCredit(firm, model, GameMonth, observed, through) == 4,
                "cleared factory stock and eligible dealer stock use one regional order balance");
            model.Inventory = 0;
            model.StockOrigins = null;
            book.Dealers.Shelves.Clear();
            var timely = new IndustryHardwareLot((int)through, 2, 100) {
                Origin = "NA", ClearedRegion = "NA", FoundryPurchase = new(GameMonth, 100m)
            };
            model.InTransit.Add(timely);
            model.InTransit.Add(timely with { DueMonth = (int)through + 1, Units = 9 });
            check(WorkforceHardwareStockCredit(firm, model, GameMonth, observed, through) == 2,
                "only the timely paid lot offsets the same SKU's evidenced regional shortage");
            model.InTransit[0] = timely with { ClearedRegion = "EU" };
            check(WorkforceHardwareStockCredit(firm, model, GameMonth, observed, through) == null,
                "stock with no verified regional order slot holds the staffing quote");
            model.InTransit[0] = timely with { FoundryPurchase = null };
            check(WorkforceHardwareStockCredit(firm, model, GameMonth, observed, through) == null,
                "timely but unpaid or undocumented units cannot justify a staffing quote");
            model.InTransit.Clear();
            studio.EmployeeCount = 8;
            firm.Stage = 1;
            MarketRivals.Wafers.RemoveAll(w => w.Quarter == RivalQuarter);
            MarketRivals.Wafers.Add(new(RivalQuarter, firm.Name, 1, new() { [firm.Name] = 1 }));
            check(ReadCompetitorProductionCapacity(firm, studio) <= 1 &&
                !ReadWorkforceOpportunity(studio, TalentMarketDomain.Hardware, true).HasValue &&
                !ReadWorkforceOpportunity(studio, TalentMarketDomain.Hardware, false).HasValue &&
                ReadCompetitorProductionCapacity(firm, studio) == ReadCompetitorProductionCapacity(firm, studio,
                    staffedSlots: RivalStaffProductionCapacity(firm, studio)),
                "binding wafer cap makes hiring and retention marginal output zero despite shortage");

            var board = BoardFor(CompetitorCompanyId(firm.Name));
            var desk = Industry.Competitors.Firms.Find(f => f.Name == firm.Name);
            check(board != null && desk != null, "hardware maker has a governance decision desk");
            board.Species = CompetitorSpecies.PERF_HARDWARE_JUNKIE;
            board.WallPhase = 1;
            desk.Project = new("research", "hardware", GameMonth, GameMonth + 1, 0, 0, 0, false);
            MarketRivals.Wafers.RemoveAll(w => w.Quarter == RivalQuarter);
            check(ReadCompetitorProductionCapacity(firm, studio, 0, staffedSlots: 4) == 3,
                "the formal experimental limit reduces four otherwise saleable units to three");
        } finally { undo.Restore(); undo.Release(); }
        check(GameMonth == originalMonth && Industry.Economy.Sequence == originalSequence &&
            Industry.Economy.Published?.Next.Closed == originalPublished?.Next.Closed &&
            Industry.Economy.Pending.SequenceEqual(originalPending) && IndustryWorldHash() == before,
            "hardware fixture restores the month, economic voucher sequence, pending vouchers and world hash");
    }
}
#endif
