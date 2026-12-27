#if DEBUG
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

public partial class JointCareer : Node
{
    private async Task Probecapital()
    {
        await Open("capital-debt");
        await Step(1);
        Log("capital-debt", game.CapitalProbeDebt());

        await Open("capital-vote");
        Log("capital-vote", game.CapitalProbeVote());

        await Open("capital-acquisition");
        await Step(1);
        var acquisition = game.CapitalProbeAcquire();
        Log("capital-acquisition", new { acquisition.Integration, acquisition.Cash, acquisition.Equity, acquisition.BeforeQuote });
        int acquiredMonth = game.GameMonth;
        var checkpoint = Checkpoint("capital-acquisition");
        await Open("capital-acquisition-reload", checkpoint, acquiredMonth);
        Check(game.CapitalProbeIntegration() == (acquisition.Integration, acquisition.Cash, true),
            "ordinary acquisition integration, ownership or exact cash changed on save/load");
        Log("capital-acquisition-reload", game.CapitalProbeIntegration().Item1);

        foreach (bool funded in new[] { false, true }) {
            await Open(funded ? "capital-workout-funded" : "capital-workout-unfunded");
            await Step(1);
            Log("capital-conversion", game.CapitalProbeConvert());
            int started = game.GameMonth;
            for (int month = started + 1; month < started + CompanyFinanceRules.RestructuringMonths; month++) {
                await Step(month);
                Check(game.GetCompanyFinance().Phase == CompanyFinancePhase.Restructuring, "workout resolved before sixth close");
            }
            int deadline = started + CompanyFinanceRules.RestructuringMonths;
            int hits = 0;
            CorporateWorkoutProjection forecast = null;
            game.KernelAfterFinanceProbe = () => {
                hits++;
                forecast = game.CapitalProbeDeadlineInput(funded);
            };
            try { await Step(deadline); } finally { game.KernelAfterFinanceProbe = null; }
            var result = game.GetCompanyFinance();
            Check(hits == 1 && forecast is { HorizonMonths: 6 } && forecast.Funded == funded &&
                result.LastObserved == deadline && result.Phase ==
                (funded ? CompanyFinancePhase.Healthy : CompanyFinancePhase.Liquidation), "sixth-close workout result disagrees with liquidity control");
            Check(funded ? result.RecoveredMonth == deadline && game.CapitalProbeCourtMonth == null :
                game.CapitalProbeCourtMonth == deadline, "workout did not publish recovery or a court case at deadline");
            Log("capital-workout-deadline", new { funded, result.Phase, result.LastObserved, result.RecoveredMonth,
                court = game.CapitalProbeCourtMonth, forecast });
        }

        await Open("capital-rollback");
        await Step(1);
        await Step(2);
        game.CapitalProbeQueueAngel(101);
        string before = game.CapitalProbeRollbackState();
        string world = State();
        int failures = 0;
        decimal transientProceeds = 0;
        var fault = new InvalidOperationException("capital probe: fail after financial settlement");
        game.KernelAfterFinanceProbe = () => {
            var paid = game.PlayerCompanyEquityResult;
            Check(paid is { Month: 3, Proceeds: > 0 } && game.PlayerCompanyEquityApplication == null &&
                game.CapitalProbeShares > 101 && game.CapitalProbeSawEquityCredit(paid.Proceeds), "fault must observe committed equity and cash before throwing");
            transientProceeds = paid.Proceeds;
            failures++;
            throw fault;
        };
        try { game.StepIndustryMonth(); throw new InvalidOperationException("capital fault did not propagate"); }
        catch (Exception error) when (ReferenceEquals(error, fault)) { }
        finally { game.KernelAfterFinanceProbe = null; }
        await Frame(); await Frame();
        Clock(2);
        Check(failures == 1 && !game.JointWriting && game.CapitalProbeRollbackState() == before,
            "failed close changed exact cash, journal, debt, equity application/result, shares or investor pool");
        State(world);
        await Step(3);
        Check(game.PlayerCompanyEquityResult?.Proceeds == transientProceeds && game.PlayerCompanyEquityApplication == null &&
            game.CapitalProbeSawEquityCredit(transientProceeds), "retry did not settle the same equity application");
        Log("capital-rollback", new { failures, transientProceeds, shares = game.CapitalProbeShares });
    }
}

public partial class GameManager
{
    private static void CapitalRequire(bool pass, string reason)
    {
        if (!pass) throw new InvalidOperationException("capital: " + reason);
    }

    internal void CapitalProbeSetCash(long value) => _res.RestoreOpeningWallet(OpeningAmount.FromWhole(value));
    private decimal CapitalProbeCash => decimal.Parse(_res.ExactCash, CultureInfo.InvariantCulture);
    internal int CapitalProbeShares => IssuerShares;
    internal int? CapitalProbeCourtMonth => Industry.F22PlayerLiquidation?.OpenedMonth;
    internal bool CapitalProbeSawEquityCredit(decimal proceeds) => _res.Cashbook.Any(row => row.Category == "stock" &&
        row.ReasonKey == "industry.company_finance.equity_inflow" && row.ExactPosting == proceeds);

    // Synthetic inputs are limited to isolated fixture books; all decisions use production entry points.
    internal object CapitalProbeDebt()
    {
        CapitalProbeSetCash(10_000_000);
        while (_empMgr.Employees.Count < 40) _empMgr.Employees.Add(new Employee());
        Industry.CompanyFinance[0] = new();
        Loan = new();
        var book = GetCompanyFinance();
        const float bank = 50_000;
        const decimal bonds = 12_345.67m;
        const int term = 36;
        int beforeRows = _res.CashbookRevision;
        decimal before = CapitalProbeCash;
        var closed = Kernel.Finance.Statements[^1];
        // Underlying collateral and rolling credit evidence remain the same in both branches.
        const double earnings = 30_000_000;
        Array.Fill(Kernel.Finance.RollingEbitda, earnings);
        Kernel.Finance.Statements[^1] = closed with { Income = 0, WholesaleRevenue = 0, OperatingExpense = earnings, CoverageBreach = false };
        (double Available, double AnnualRate)? LooseBank(float _) => (1_000_000_000d, .05d);
        CapitalRequire(!FundStudioLoan(bank, 1_000_000_000, months: term, underwrite: LooseBank) &&
            !TryIssueCompanyBond(0, bonds, term) && Loan.ExactPrincipal == 0 && book.Bonds.Count == 0 &&
            CapitalProbeCash == before && _res.CashbookRevision == beforeRows, "unfunded bank/bond rejection must not post or sign");
        Kernel.Finance.Statements[^1] = closed with { Income = earnings, WholesaleRevenue = 0, OperatingExpense = 0, CoverageBreach = false };
        CapitalRequire(FundStudioLoan(bank, 1_000_000_000, months: term, underwrite: LooseBank), "funded bank failed");
        CapitalRequire(Loan.ExactPrincipal == (decimal)bank && CapitalProbeCash - before == (decimal)bank &&
            _res.CashbookRevision == beforeRows + 1 && _res.Cashbook[^1].Category == "loan", "bank draw not reconciled in exact wallet");
        CapitalRequire(TryIssueCompanyBond(0, bonds, term), "funded bond failed");
        CapitalRequire(book.BondPrincipal == bonds && CapitalProbeCash - before == (decimal)bank + bonds &&
            _res.CashbookRevision == beforeRows + 2 && _res.Cashbook[^1].Category == "company_bond_draw" &&
            _res.Cashbook[^1].ExactPosting == bonds, "bond draw not reconciled in exact wallet");
        return new { bank, bonds, before, after = CapitalProbeCash };
    }

    internal void CapitalProbeQueueAngel(int shares)
    {
        var pool = F22PoolRemaining(CompanyEquityRound.Angel, F22NextEquityWindow);
        CapitalRequire(pool > 10, "angel fixture has no funding pool");
        // Keep above two months' fixed costs in the 50% vote case, and keep the size within the market pool.
        long cash = (long)decimal.Round(Math.Min(Math.Max(200_000m, (decimal)(4 * CapitalRigidCost(null))), pool), 0);
        CapitalProbeSetCash(cash);
        _devMgr.IsListed = false;
        _devMgr.SharesOutstanding = shares;
        Industry.CompanyFinance[0] = new();
        var quote = PreviewPlayerCompanyEquity(CompanyEquityRound.Angel, .20);
        CapitalRequire(quote.Available && TrySubmitPlayerCompanyEquity(CompanyEquityRound.Angel, .20),
            "could not submit angel fixture: " + quote.Reason);
    }

    internal object CapitalProbeVote()
    {
        // Invoke the real quarter close directly to keep cash, month evidence and the shareholder register
        // fixed in the isolation comparison; the rollback branch also exercises the full scheduled month.
        CapitalProbeQueueAngel(102);
        var book = GetCompanyFinance();
        int window = PlayerCompanyEquityApplication.ClosingMonth;
        book.PrivateShares = 51;
        decimal cash = CapitalProbeCash;
        int rows = _res.CashbookRevision;
        int openingMonth = GameMonth;
        GameMonth = window;
        CloseF22EquityWindow();
        var declined = PlayerCompanyEquityResult;
        CapitalRequire(declined.ReasonKey == CorporateGovernance.VoteDeclined && declined.Proceeds == 0 &&
            PlayerCompanyEquityApplication == null && IssuerShares == 102 && book.PrivateShares == 51 &&
            CapitalProbeCash == cash && _res.CashbookRevision == rows, "50% vote did not reject without side effects");
        GameMonth = openingMonth;
        CapitalProbeQueueAngel(101);
        book = GetCompanyFinance();
        book.PrivateShares = 50; // 51 existing votes in favor; still below the outside threshold of the previous branch.
        var expected = QuoteCompanyEquity(0, CompanyEquityRound.Angel, .20);
        CapitalRequire(expected != null && IssuerFounderShares == 51 && IssuerShares == 101, "positive vote fixture register invalid");
        cash = CapitalProbeCash;
        rows = _res.CashbookRevision;
        Industry.F22LastEquityClose = -1;
        GameMonth = PlayerCompanyEquityApplication.ClosingMonth;
        CloseF22EquityWindow();
        var paid = PlayerCompanyEquityResult;
        const int issued = 26;
        decimal proceeds = decimal.Round((decimal)(expected.Valuation * issued / 101), 2);
        CapitalRequire(paid.Proceeds == proceeds && proceeds > 0 && paid.ReasonKey == null &&
            IssuerShares == 127 && IssuerFounderShares == 51 && book.PrivateShares == 76 &&
            CapitalProbeCash == cash + proceeds && _res.CashbookRevision == rows + 1 && CapitalProbeSawEquityCredit(proceeds),
            "quarter close failed exact existing votes, integer shares or issue cash reconciliation");
        return new { rejected = declined.ReasonKey, issued, proceeds, outstanding = IssuerShares, founders = IssuerFounderShares };
    }

    internal (CorporateIntegration Integration, decimal Cash, decimal Equity, double BeforeQuote) CapitalProbeAcquire()
    {
        CapitalProbeSetCash(100_000_000);
        var firm = MarketRivals.Firms.Where(f => CanBuyRival(f, RivalPlayer) && !RivalAtValidation(f) &&
            RivalStudio(f.Name) is { IsListed: false, EmployeeCount: > 0 } && CompetitorStandingBid(f.Name) == 0)
            .OrderBy(f => f.Name, StringComparer.Ordinal).First();
        var target = RivalStudio(firm.Name);
        var row = new StudioFinanceMonth { Month = KernelLastStatement.Month, Income = 40_000_000 };
        target.FinanceBook = new() { FirstObserved = row.Month, Months = { row } };
        var low = RequestRivalAcquisitionOffer(firm.Name);
        CapitalRequire(low.Success, "initial formal seller quote failed: " + low.Reason);
        decimal before = CapitalProbeCash;
        int rows = _res.CashbookRevision;
        row.Income *= 2; // Only closed revenue changes; staff, company, cash, liabilities and deal month do not.
        var stale = AcceptRivalAcquisitionOffer(low.Offer);
        CapitalRequire(stale.Reason == "price_changed" && CapitalProbeCash == before && _res.CashbookRevision == rows,
            "financial change did not invalidate stale negotiated quote, or stale quote posted cash");
        var high = RequestRivalAcquisitionOffer(firm.Name);
        CapitalRequire(high.Success && high.Price > low.Price && high.Offer.Integration == low.Offer.Integration &&
            high.Offer.Integration.Cost > 0, "changed statement must raise formal quote without changing integration terms");
        var deal = AcceptRivalAcquisitionOffer(high.Offer);
        decimal equity = (decimal)high.Price, integration = (decimal)high.Offer.Integration.Cost;
        var ledger = _res.Cashbook.TakeLast(2).ToArray();
        CapitalRequire(deal.Success && deal.Price == high.Price && CapitalProbeCash == before - equity - integration &&
            _res.CashbookRevision == rows + 2 && ledger[0].Category == "buy_stock" && ledger[0].ExactPosting == -equity &&
            ledger[1].Category == "acquisition_integration" && ledger[1].ExactPosting == -integration &&
            Industry.CorporateIntegrations.GetValueOrDefault(PlayerIntegrationKey) == high.Offer.Integration &&
            RivalShareController(target) == RivalPlayer && Endings.IsRetained(target.Name), "ordinary acquisition failed exact two-posting/control reconciliation");
        return (high.Offer.Integration, CapitalProbeCash, equity, low.Price);
    }

    internal (CorporateIntegration, decimal, bool) CapitalProbeIntegration()
    {
        var deal = Industry.CorporateIntegrations.GetValueOrDefault(PlayerIntegrationKey);
        return (deal, CapitalProbeCash, deal != null && RivalStudio(deal.Target) is {} target &&
            RivalShareController(target) == RivalPlayer && Endings.IsRetained(deal.Target));
    }

    internal object CapitalProbeConvert()
    {
        CapitalProbeSetCash(100_000_000);
        Industry.CompanyFinance[0] = new();
        var book = GetCompanyFinance();
        Loan = new();
        // Originate through both ledgers: the regional credit journal must receive the same
        // principal draw that the workout will retire, before the next complete month close.
        var closed = KernelLastStatement;
        var ebitda = (double[])Kernel.Finance.RollingEbitda.Clone();
        try {
            Array.Fill(Kernel.Finance.RollingEbitda, 30_000_000);
            Kernel.Finance.Statements[^1] = closed with { Income = 30_000_000, WholesaleRevenue = 0, OperatingExpense = 0, CoverageBreach = false };
            CapitalRequire(FundStudioLoan(60_000, 1_000_000, months: 36, underwrite: _ => (1_000_000d, .06d)), "workout bank funding fixture");
        } finally {
            Kernel.Finance.Statements[^1] = closed;
            Array.Copy(ebitda, Kernel.Finance.RollingEbitda, ebitda.Length);
        }
        book.Bonds.Add(new(30_000m, .05m, 36, GameMonth, 0, 120m));
        CapitalRequire(TryStartPlayerCompanyWorkout(), "start restructuring");
        var preview = PreviewPlayerCompanyWorkout(CompanyWorkoutPlan.DebtForEquity);
        decimal claim = Loan.Payoff + book.BondPrincipal + book.BondInterestDue;
        decimal before = CapitalProbeCash;
        int rows = _res.CashbookRevision, shares = IssuerShares, founders = IssuerFounderShares;
        CapitalRequire(preview.Available && preview.Claim == claim && preview.NewShares > 0 &&
            TryChoosePlayerCompanyWorkout(CompanyWorkoutPlan.DebtForEquity), "exercise signed claim conversion");
        CapitalRequire(book.Plan == CompanyWorkoutPlan.DebtForEquity && Loan.Payoff == 0 && book.BondPrincipal == 0 &&
            book.BondInterestDue == 0 && IssuerShares == shares + preview.NewShares && IssuerFounderShares == founders &&
            book.CreditorShares == preview.NewShares && CapitalProbeCash == before && _res.CashbookRevision == rows,
            "converted claims did not extinguish debt or preserve the exact cash wallet");
        return new { claim, preview.NewShares, before, after = CapitalProbeCash };
    }

    internal CorporateWorkoutProjection CapitalProbeDeadlineInput(bool funded)
    {
        // Both branches have the same recognized cost shock. Change only available cash at the
        // checkpoint already used by the production finance close, before the solvency review.
        var row = KernelLastStatement;
        Kernel.Finance.Statements[^1] = row with { OperatingExpense = row.OperatingExpense + 3_000_000 };
        CapitalProbeSetCash(funded ? 100_000_000 : 0);
        return ReadPlayerCorporateCapital().Workout;
    }

    internal string CapitalProbeRollbackState() => JsonSerializer.Serialize(new {
        cash = CapitalProbeCash, rows = _res.CashbookRevision,
        lastPosting = _res.Cashbook.LastOrDefault(), principal = Loan.ExactPrincipal, bonds = GetCompanyFinance().Bonds,
        finance = GetCompanyFinance(), shares = IssuerShares, founder = IssuerFounderShares,
        request = PlayerCompanyEquityApplication, result = PlayerCompanyEquityResult,
        Industry.F22LastEquityClose, Industry.F22EquityPoolYear, Industry.F22EquityPoolSpent, Industry.CorporateIntegrations
    });
}
#endif
