#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class GameManager
{
    internal const string JointTalentPatent = "physics_v1";
    internal IndustrySpinoutOrder JointTalentOrder => Industry.SpinoutOrder;
    internal string JointTalentInvestor(IndustrySpinoutOrder order) => PopulationById(order.InvestorId).Name;

    internal (long MarketId, int EmployeeId, string Employer) JointTalentPrepare(Action<string, object> log)
    {
        const int signingMonth = 3;
        JointTalentRequire(GameMonth == signingMonth - 1, "prepare one month before quarterly signing");
        EnsureCompetitorPopulation();
        var source = _competitor.OperatingStudios.First(s => s.Audited && s.EmployeeCount > 1 &&
            !CourtFrozen(s.Name) && !ControlsCorporateStudio(s));
        int headcount = source.EmployeeCount;
        var person = Recruitment.AdoptIncumbent(source.Name, GameMonth, TalentMarketDomain.Games, 4, 5_000, "Joint Career Transfer");
        var career = CareerExperience.Empty.Join(source.Name, StudioOfficeRegion(source), 0)
            .RecordWork(0, 1, 60).RecordWork(1, 1, 60);
        string contract = MarketContract(person.Id);
        Recruitment.UpdateIncumbent(source.Name, person with { Contract = contract, Career = career });
        source.SignStaff(contract, person.Salary, IndustryDepartment.Production);

        JointTalentEnsureWorkstation();
        JointTalentRequire(TryTransferRivalTalent(source.Name, person.Id, 8_000), "normal signed transfer");
        JointTalentRequire(!TryTransferRivalTalent(source.Name, person.Id, 8_000) && source.EmployeeCount == headcount &&
            !Recruitment.Roster(source.Name).Any(p => p.Id == person.Id) &&
            !source.Payroll.Contracts.Any(c => c.Source == contract), "former employer releases the person and exact salary seat once");
        JointTalentRequire(Recruitment.Pending.Count(h => h.Person.Id == person.Id && h.Company == TalentMarket.Player) == 1,
            "one pending player contract");
        StartTalentMarketHires();
        var peer = _empMgr.Employees.Single(e => e.Hr.MarketPersonId == person.Id);
        JointTalentRequire(peer.Salary == 8_000 && Recruitment.CanBePlayerEmployee(person.Id) &&
            peer.Hr.Career.History.SequenceEqual(new[] {
                new CareerTenure(source.Name, StudioOfficeRegion(source), 0, GameMonth),
                new CareerTenure(TalentMarket.Player, HomeRegion, GameMonth)
            }) && peer.Hr.Career.Knowledge == career.Knowledge, "paid player appointment retains dated prior work and practice");

        // Seed prior service and choose a valid fixture employee ID by the production draw. No order is injected.
        var lead = new Employee { Name = "Joint Career Lead", Id = Enumerable.Range(1000, 1000).First(id =>
                RivalDraw(MarketRivals.Seed, signingMonth, "spin/" + id, 10000) < 1000),
            BirthMonth = -35 * 12, Salary = 10_000 };
        lead.SetSkill(SkillType.Program, 8);
        lead.Talent.EvaluateRank();
        JointTalentEnsureWorkstation();
        JointTalentRequire(_empMgr.HireAtPrice(lead, 0) == EmployeeManager.DrawStatus.Ready && lead.CanMentor, "captain eligible");
        _teamMgr.CreateTeam("Joint Career Venture", new List<Employee> { lead, peer }, lead);
        foreach (var founder in new[] { lead, peer }) {
            founder.Ambition = 100;
            founder.Satisfaction = 55;
            founder.Hr.LastIntentMonth = signingMonth;
        }
        lead.Hr.Career = PlayerCareer(lead) with { MonthsWorked = 34, Knowledge = 19, LastWorkMonth = GameMonth };
        peer.Hr.Career = peer.Hr.Career with { MonthsWorked = 18, Knowledge = 12 };
        AttestPlayerResearchers(JointTalentPatent, new[] { lead, peer });
        WorldTechnology.Record(new(JointTalentPatent, PlayerTechCompany, WorldTechEvidenceKind.Actual,
            "player_research", GameMonth, "joint-talent/private-invention"));
        JointTalentFilePatent(log);
        JointTalentFileRivalPatent(source, log);
        decimal capital = _competitor.OperatingStudios.Max(s => s.Wallet.Available) + 25_000_000m;
        source.PostCash((double)capital, StudioCashKind.Grant, "joint-talent/setup", exact: capital);
        return (person.Id, peer.Id, source.Name);
    }

    private static OpeningAmount JointTalentOpeningCash(decimal amount) =>
        OpeningAmount.TryRead(amount.ToString(System.Globalization.CultureInfo.InvariantCulture), out var cash, true)
            ? cash : throw new InvalidOperationException("Invalid patent fixture cash");

    private void JointTalentFilePatent(Action<string, object> log)
    {
        const decimal fee = 1050m;
        decimal ExactCash() => decimal.Parse(_res.ExactCash, System.Globalization.CultureInfo.InvariantCulture);
        int Filed() => Industry.TechnologyPatents?.Count(p => p.Technology == JointTalentPatent) ?? 0;
        void Reject(decimal opening)
        {
            int revision = _res.CashbookRevision;
            float expense = _res.MonthlyExpense;
            var quote = PreviewTechnologyPatent(RivalPlayer, JointTalentPatent);
            JointTalentRequire(ExactCash() == opening && quote.Patent != null && quote.Fee == (double)fee &&
                quote.Reason == Loc.Tr("fix.f16.insufficient_cash") &&
                !FileTechnologyPatent(RivalPlayer, JointTalentPatent, GameMonth) &&
                _res.CashbookRevision == revision && ExactCash() == opening && _res.MonthlyExpense == expense && Filed() == 0,
                "patent one yuan short after dues: no cash, expense or IP side effect");
        }
        void Pay(decimal opening, string scenario)
        {
            int revision = _res.CashbookRevision;
            var quote = PreviewTechnologyPatent(RivalPlayer, JointTalentPatent);
            JointTalentRequire(ExactCash() == opening && quote.Patent != null && quote.Fee == (double)fee && quote.Reason == null,
                $"valid patent quote (case={scenario}, reason={quote.Reason}, fee={quote.Fee}, cash={ExactCash()})");
            JointTalentRequire(FileTechnologyPatent(RivalPlayer, JointTalentPatent, GameMonth), "quoted player patent filed and paid");
            var entry = _res.Cashbook.Last();
            decimal closing = ExactCash();
            JointTalentRequire(_res.CashbookRevision == revision + 1 && entry.Category == "research" &&
                entry.ExactPosting == -fee && entry.ExactBalance == _res.ExactCash && closing - opening == -fee &&
                Filed() == 1 && Industry.TechnologyPatents.Single(p => p.Technology == JointTalentPatent) == quote.Patent,
                "one exact player debit and one patent for the quoted owner");
            JointTalentRequire(!FileTechnologyPatent(RivalPlayer, JointTalentPatent, GameMonth) &&
                _res.CashbookRevision == revision + 1 && ExactCash() == closing && Filed() == 1,
                "repeat filing cannot charge or grant again");
            log("talent-patent-player-paid", new { scenario, opening, closing, fee, entry.ExactPosting, reserve = StudioDue, filings = Filed() });
        }
        var undo = IndustryKernelMonthUndo.Begin(this);
        try {
            _victoryMgr.WagesDue += 10_000f;
            decimal reserve = (decimal)StudioDue;
            JointTalentRequire(reserve >= 10_000m, "nonzero player senior reserve");
            _res.RestoreOpeningWallet(JointTalentOpeningCash(reserve + fee - 1m));
            Reject(reserve + fee - 1m);
            log("talent-patent-player-rejected", new { reserve, opening = ExactCash(), fee, postings = 0, filings = Filed() });
            _res.RestoreOpeningWallet(JointTalentOpeningCash(reserve + fee));
            Pay(reserve + fee, "reserve-exact");
        } finally { undo.Restore(); undo.Release(); }
        JointTalentRequire(Filed() == 0, "reserve test loan and patent detached from the main branch");
        _res.SetCashDuringPlay(100_000_000f, "cash_adjustment", "joint-talent/patent-high-cash");
        Pay(100_000_000m, "high-cash");
    }

    private void JointTalentFileRivalPatent(AIStudio studio, Action<string, object> log)
    {
        const decimal fee = 1050m;
        const string tech = "pathfinding";
        string owner = RivalTechCompany(studio.Name);
        string source = "patent/" + tech;
        int Filed() => Industry.TechnologyPatents?.Count(p => p.Technology == tech) ?? 0;
        StudioCashVoucher[] Debits() => studio.CashCompany.CashBook.Vouchers.Where(v => v.Kind == StudioCashKind.Expense && v.Source == source).ToArray();
        void SetCash(decimal cash)
        {
            decimal delta = cash - studio.Wallet.Available;
            studio.PostCash((double)delta, StudioCashKind.Grant, "joint-talent/patent-fixture", exact: delta);
            JointTalentRequire(studio.Wallet.Available == cash, "AI fixture exact cash");
        }
        var undo = IndustryKernelMonthUndo.Begin(this);
        try {
            JointTalentRequire(studio.Audited && CanOfferRivalTechnology(studio), "patent uses a real audited AI competitor");
            WorldTechnology.Record(new(tech, owner, WorldTechEvidenceKind.Actual, "rival_research", GameMonth, "joint-talent/private-rival-invention"));
            decimal reserve = (decimal)PopRules.ReservePerWorker * studio.EmployeeCount;
            JointTalentRequire(reserve > 0 && Filed() == 0 && Debits().Length == 0, "nonzero AI headcount reserve and no prior filing");
            decimal opening = reserve + fee - 1m;
            SetCash(opening);
            double budget = CompetitorInvestmentCash(studio);
            var quote = PreviewTechnologyPatent(studio.Name, tech);
            JointTalentRequire(quote.Patent != null && quote.Fee == (double)fee && quote.Reason == Loc.Tr("fix.f16.insufficient_cash") &&
                !FileTechnologyPatent(studio.Name, tech, GameMonth) && studio.Wallet.Available == opening && Debits().Length == 0 && Filed() == 0,
                "AI short after personnel/operations reserves: no debit or patent");
            log("talent-patent-ai-rejected", new { studio.Name, tech, opening, reserve, budget, fee, postings = Debits().Length, filings = Filed() });

            opening = 100_000_000m;
            SetCash(opening);
            budget = CompetitorInvestmentCash(studio);
            quote = PreviewTechnologyPatent(studio.Name, tech);
            JointTalentRequire(budget >= (double)fee && quote.Fee == (double)fee && quote.Reason == null && quote.Patent?.Owner == owner &&
                FileTechnologyPatent(studio.Name, tech, GameMonth),
                $"AI high-cash filing (reason={quote.Reason}, fee={quote.Fee}, budget={budget})");
            var debit = Debits().Single();
            decimal closing = studio.Wallet.Available;
            JointTalentRequire(closing - opening == -fee && debit.ExactAmount == -fee && debit.Month == GameMonth &&
                Filed() == 1 && Industry.TechnologyPatents.Single(p => p.Technology == tech) == quote.Patent &&
                !FileTechnologyPatent(studio.Name, tech, GameMonth) && studio.Wallet.Available == closing && Debits().Length == 1 && Filed() == 1,
                "AI exact debit has one voucher and one grant to the inventor even after retry");
            log("talent-patent-ai-paid", new { studio.Name, tech, opening, closing, reserve, budget, fee, debit.ExactAmount, postings = 1, filings = Filed() });
        } finally { undo.Restore(); undo.Release(); }
        JointTalentRequire(Filed() == 0 && Debits().Length == 0, "AI filing fixture detached from the main branch");
    }

    private void JointTalentEnsureWorkstation()
    {
        for (int y = 0; y < _roomMgr.GridSize.Y && _roomMgr.FreeWorkstations == 0; y++)
            for (int x = 0; x < _roomMgr.GridSize.X && _roomMgr.FreeWorkstations == 0; x++)
                _roomMgr.PlaceFurniture(OfficeFurniture.WorkstationId, new Vector2I(x, y), 0);
        JointTalentRequire(_roomMgr.FreeWorkstations > 0, "test has one available workstation");
    }

    internal void JointTalentBlock(IndustrySpinoutOrder order, bool funding)
    {
        if (funding) {
            var sponsor = RivalStudio(JointTalentInvestor(order));
            decimal operatingFloat = (decimal)sponsor.MonthlyStaffCost * 2m;
            decimal withdrawal = sponsor.Wallet.Available - operatingFloat;
            JointTalentRequire(withdrawal > 0, "sponsor was funded before withdrawal");
            sponsor.PostCash(-(double)withdrawal, StudioCashKind.Expense, "joint-talent/capital-withdrawal", exact: -withdrawal);
            JointTalentRequire(RivalResearchAvailableCash(sponsor) < PopRules.SeedCash, "sponsor cannot fund after signing");
        } else {
            var peer = _empMgr.Employees.Single(e => e.Id == order.Peers[0]);
            peer.ConsideringOffer = true;
            peer.TargetCompanyName = JointTalentInvestor(order);
            peer.OfferAmount = peer.Salary * 1.5f;
            peer.OfferCountdown = 6;
        }
    }

    private StudioCashVoucher[] JointTalentDebits(IndustrySpinoutOrder order) => PopulationById(order.InvestorId).CashBook.Vouchers
        .Where(v => v.Kind == StudioCashKind.Investment && v.Source == IndustryReplay.StudioKey(order.Name)).ToArray();

    internal void JointTalentAssertUnsettled(IndustrySpinoutOrder order, bool queued, long marketId, int employeeId, string former)
    {
        var staff = order.Peers.Prepend(order.LeadId).ToArray();
        JointTalentRequire((Industry.SpinoutOrder?.Name == order.Name) == queued && PopulationCompany(order.Name) == null &&
            !(Industry.CareerSpinouts?.Any(r => r.Company == order.Name) ?? false),
            "order state and no failed incorporation receipt");
        JointTalentRequire(JointTalentDebits(order).Length == 0 &&
            !_empMgr.Departures.Any(d => staff.Contains(d.Id) && d.Month > order.SignedMonth) &&
            staff.All(id => _empMgr.Employees.Count(e => e.Id == id) == 1), "failed or rolled-back deal preserves both employee seats and sponsor funds");
        var peer = _empMgr.Employees.Single(e => e.Id == employeeId);
        var career = ReadCareerMobility().Staff.Single(row => row.EmployeeId == employeeId);
        JointTalentRequire(peer.Hr.MarketPersonId == marketId && Recruitment.CanBePlayerEmployee(marketId) &&
            career.History.First().Employer == former && career.History.Last().Employer == TalentMarket.Player && career.Knowledge >= 12,
            "known prior work and exclusive player seat retained");
    }

    internal (int Capital, int Founders, double Knowledge) JointTalentAssertSettled(IndustrySpinoutOrder order, long marketId, int employeeId, string former)
    {
        int month = order.SignedMonth + 1;
        var receipt = Industry.CareerSpinouts.Single(r => r.Company == order.Name);
        var company = PopulationCompany(order.Name);
        var studio = RivalStudio(order.Name);
        var founders = order.Peers.Prepend(order.LeadId).ToArray();
        var staff = Recruitment.Roster(order.Name);
        var debit = JointTalentDebits(order).Single();
        var credit = company.CashBook.Vouchers.Single(v => v.Kind == StudioCashKind.PaidIn);
        JointTalentRequire(Industry.SpinoutOrder == null && company.ParentId == 0 && company.Founded == month &&
            company.Funding.InvestorId == order.InvestorId && company.Funding.Cash == receipt.Capital && receipt.Month == month &&
            receipt.Founders == founders.Length && debit.Month == month && debit.ExactAmount == -receipt.Capital &&
            credit.Month == month && credit.Source == IndustryReplay.StudioKey(JointTalentInvestor(order)) && credit.ExactAmount == receipt.Capital,
            "one exact sponsor debit and one funded incorporation; next month only");
        JointTalentRequire(founders.All(id => _empMgr.Employees.All(e => e.Id != id) &&
            _empMgr.Departures.Count(d => d.Id == id && d.Month == month && d.Reason == DepartureReason.Left) == 1) &&
            !_teamMgr.Teams.SelectMany(t => t.Members).Any(e => founders.Contains(e.Id)), "one departure each and no abandoned old team seats");
        var newStaff = staff.Where(p => p.Career?.History.LastOrDefault() is { } job && job.Employer == order.Name &&
            p.Career.History.Any(previous => previous.Employer == TalentMarket.Player)).ToArray();
        JointTalentRequire(newStaff.Length == founders.Length && newStaff.Select(p => p.Id).Distinct().Count() == founders.Length &&
            newStaff.All(p => studio.Payroll.Contracts.Count(c => c.Source == p.Contract && c.Count == 1 && c.Salary == p.Salary) == 1 &&
                Recruitment.Applicants.All(a => a.Id != p.Id) && Recruitment.Pending.All(h => h.Person.Id != p.Id)) &&
            !ReadCareerMobility().Staff.Any(row => row.EmployeeId == employeeId), "one real salary contract and no competing employment or jobseeker identity");
        var transferred = newStaff.Single(p => p.Id == marketId);
        JointTalentRequire(transferred.Career.Knowledge >= 12 && transferred.Career.MonthsWorked >= 18 &&
            transferred.Career.History.Select(h => h.Employer).SequenceEqual(new[] { former, TalentMarket.Player, order.Name }) &&
            transferred.Career.History[1].Ended == month && transferred.Career.History[2].Started == month,
            "new company's worker keeps personal knowledge, service, and real three-employer trajectory");
        var patent = Industry.TechnologyPatents.Single(p => p.Technology == JointTalentPatent);
        string buyer = RivalTechCompany(order.Name);
        JointTalentRequire(patent.Owner == PlayerTechCompany && patent.Invalidated == null && WorldTechnology.CanUse(PlayerTechCompany, JointTalentPatent) &&
            !WorldTechnology.HasAcquired(buyer, JointTalentPatent) && !WorldTechnology.CanUse(buyer, JointTalentPatent) &&
            !Industry.TechnologyLicenses.Any(license => license.Buyer == buyer && license.TechId == JointTalentPatent) &&
            !(Industry.PoachingResearchCredits?.Any(p => p.Buyer == buyer && p.TechId == JointTalentPatent) ?? false),
            "founders' attested practice does not convey patent title, licenses, implementations or poaching credit");
        return (receipt.Capital, receipt.Founders, transferred.Career.Knowledge);
    }

    private static void JointTalentRequire(bool passed, string reason)
    {
        if (!passed) throw new InvalidOperationException("Joint talent: " + reason);
    }
}

public partial class JointCareer
{
    private async Task TalentEndToEnd()
    {
        await Open("talent-control");
        await Step(1);
        await Step(2);
        var transfer = game.JointTalentPrepare(Log);
        Check(game.JointTalentOrder == null, "order preceded the quarterly decision");
        await Step(3);
        var order = game.JointTalentOrder;
        Check(order != null && order.SignedMonth == 3 && order.Peers.SequenceEqual(new[] { transfer.EmployeeId }), "quarterly decision signed a real two-person order");
        game.JointTalentAssertUnsettled(order, true, transfer.MarketId, transfer.EmployeeId, transfer.Employer);
        string signedHash = State();
        string signed = Checkpoint("talent-signed");
        Log("talent-signed", new { order.Name, order.SignedMonth, order.LeadId, order.Peers, transfer.MarketId, transfer.Employer });

        string settledHash = await Step(4);
        var result = game.JointTalentAssertSettled(order, transfer.MarketId, transfer.EmployeeId, transfer.Employer);
        Log("talent-settled", new { result.Capital, result.Founders, result.Knowledge });
        string settled = Checkpoint("talent-settled");
        await Open("talent-settled-reload", settled, 4);
        State(settledHash);
        game.JointTalentAssertSettled(order, transfer.MarketId, transfer.EmployeeId, transfer.Employer);

        foreach (var scenario in new[] { "funding", "poaching" }) {
            await Open("talent-" + scenario, signed, 3);
            State(signedHash);
            game.JointTalentBlock(order, scenario == "funding");
            await Step(4);
            game.JointTalentAssertUnsettled(order, false, transfer.MarketId, transfer.EmployeeId, transfer.Employer);
            Log("talent-blocked", new { scenario, order.Name, departed = 0, investmentPostings = 0 });
        }

        await Open("talent-fault-retry", signed, 3);
        State(signedHash);
        var injected = new InvalidOperationException("talent after funded incorporation");
        int hit = 0;
        Check(game.KernelAfterFinanceProbe == null, "finance probe already owned");
        game.KernelAfterFinanceProbe = () => {
            game.JointTalentAssertSettled(order, transfer.MarketId, transfer.EmployeeId, transfer.Employer);
            hit++;
            throw injected;
        };
        try { game.StepIndustryMonth(); throw new InvalidOperationException("talent fault was swallowed"); }
        catch (Exception e) when (ReferenceEquals(e, injected)) { }
        finally { game.KernelAfterFinanceProbe = null; }
        await Frame(); await Frame();
        Clock(3);
        State(signedHash);
        Check(hit == 1 && !game.JointWriting, "no failed month was published");
        game.JointTalentAssertUnsettled(order, true, transfer.MarketId, transfer.EmployeeId, transfer.Employer);
        await Step(4, settledHash);
        game.JointTalentAssertSettled(order, transfer.MarketId, transfer.EmployeeId, transfer.Employer);
        Log("talent-rollback-retry", new { hit, signedHash, settledHash });
    }
}
#endif
