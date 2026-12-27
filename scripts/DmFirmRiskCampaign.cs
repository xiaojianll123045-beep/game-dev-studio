using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private const string DmFirmRiskCurrency = "SIM";
    private const int DmFirmRiskOpening = 0;
    private const int DmFirmRiskClose = (int)MonthClosePhase.SolvencyReview + 1;
    private static readonly DmFirmRiskAccount DmFirmPlayerAccount = new(0, DmFirmRiskCurrency);
    private const int DmFirmRiskBusinessDayOffset = (int)MonthClosePhase.MonthlyReport + 1;
    private int _dmFirmRiskPhase;
    private int _dmFirmRiskPayment;
    private bool _dmFirmRiskPaying;
    private readonly Dictionary<int, string> _dmFirmRiskGroups = new();
    private Dictionary<string, AIStudio> _dmFirmRiskStudios;
    private DmFirmTransferPhase _dmFirmTransferPhase;
    private DmFirmRiskState DmFirmRiskOpen => HasIndustryCampaign &&
        DynamicMarket.Enterprise is { } enterprise && enterprise.OpenMonth == GameMonth ? enterprise.Risk : null;

    private static decimal DmFirmMinor(decimal amount) => checked(Math.Max(0m, amount) * 100m);
    private static decimal DmFirmMajor(double amount) =>
        double.IsFinite(amount) && amount > 0 ? checked((decimal)amount) : 0m;

    private DmFirmCashEvidence DmFirmPlayerCash()
    {
        // ResourceManager excludes funds already transferred to procurement and survey escrow.
        decimal spendable = DmFirmMinor(_res.AvailableForBank(decimal.MaxValue));
        return new(spendable, 0m, "player-operating-wallet");
    }

    private static DmFirmCashEvidence DmFirmRivalCash(AIStudio studio) =>
        new(DmFirmMinor(studio.Wallet.Available), 0m, "company-operating-wallet");

    private void SetDmFirmRiskPhase(MonthClosePhase phase)
    {
        _dmFirmRiskPhase = (int)phase + 1;
        _dmFirmRiskPayment = 0;
        if (phase == MonthClosePhase.OpenLedger) _dmFirmRiskPaying = false;
    }

    private sealed class DmFirmTransferPhase(GameManager game, MonthClosePhase phase) : IDisposable
    {
        internal readonly DmFirmRiskPoint At = new(game.GameMonth, (int)phase + 1);
        internal readonly SortedSet<int> Companies = new();

        public void Dispose()
        {
            Companies.Clear();
            if (ReferenceEquals(game._dmFirmTransferPhase, this)) game._dmFirmTransferPhase = null;
        }
    }

    private DmFirmTransferPhase TrackDmFirmTransfers(MonthClosePhase phase)
    {
        if (!_closingMonth || !HasIndustryCampaign || phase > MonthClosePhase.SolvencyReview) return null;
        return _dmFirmTransferPhase = new(this, phase);
    }

    private void MarkDmFirmTransfer(string from, string to)
    {
        if (DmFirmCashChangePhase is not { } phase) return;
        Mark(from);
        Mark(to);

        void Mark(string name)
        {
            int id = name == RivalPlayer ? 0 : Industry.CompanyRegister.Find(IndustryReplay.StudioKey(name));
            if (id >= 0) phase.Companies.Add(id);
        }
    }

    private void MarkDmFirmCashChanged(int id)
    {
        if (id >= 0 && DmFirmCashChangePhase is { } phase) phase.Companies.Add(id);
    }

    private DmFirmTransferPhase DmFirmCashChangePhase =>
        _dmFirmTransferPhase is { } phase && _closingMonth && !ModDecisionReadOnly &&
        phase.At == new DmFirmRiskPoint(GameMonth, _dmFirmRiskPhase) && DmFirmRiskOpen != null &&
        Kernel.InFlight == GameMonth ? phase : null;

    private void RecheckDmFirmCashAfterPhase(bool checkPlayerCash = true)
    {
        if (DmFirmRiskOpen is not { } risk) return;
        var at = new DmFirmRiskPoint(GameMonth, _dmFirmRiskPhase);
        if (at.Phase < DmFirmRiskClose) risk.EnsureDueCoverage(at);
        bool reviewedPlayer = false;
        if (_dmFirmTransferPhase is { } phase && phase.At == at)
        {
            foreach (int id in phase.Companies)
            {
                var account = new DmFirmRiskAccount(id, DmFirmRiskCurrency);
                var current = risk.Forecasts.GetValueOrDefault(DmFirmRiskState.AccountKey(account));
                var evidence = ObserveDmFirmLiquidity(account, at, DmFirmRiskClose);
                if (current?.CheckedAt == at) evidence = evidence with { CurveVersion = current.CurveVersion };
                risk.SetForecast(evidence);
                reviewedPlayer |= id == 0;
            }
            phase.Companies.Clear();
        }
        if (reviewedPlayer || !checkPlayerCash) return;
        var prior = risk.Forecasts.GetValueOrDefault(DmFirmRiskState.AccountKey(DmFirmPlayerAccount));
        if (prior == null || prior.Cash == DmFirmPlayerCash()) return;
        risk.SetForecast(ObserveDmFirmLiquidity(DmFirmPlayerAccount, at, DmFirmRiskClose));
    }

    private void OpenDmFirmRiskMonth()
    {
        if (DmFirmRiskOpen is not { } risk) return;
        risk.RebuildQueues();
        IndexDmFirmRiskStudios();
        _dmFirmRiskGroups.Clear();
        foreach (var unit in DynamicMarket.Enterprise.Units.Units)
        {
            var key = unit.Key;
            string dependency = FormattableString.Invariant($"{key.Economy}/{(int)key.Industry}/{key.SizeBand}/{key.TechnologyBand}/{key.Currency}");
            foreach (int member in unit.Members) _dmFirmRiskGroups.Add(member, dependency);
        }
        var at = new DmFirmRiskPoint(GameMonth, DmFirmRiskOpening);
        // These operating schedules can change every close. Reopen their estimates before the first bill.
        risk.CheckForecastsThrough(at, prior => ObserveDmFirmLiquidity(prior.Account, at, DmFirmRiskClose));
        risk.SetForecast(ObserveDmFirmLiquidity(DmFirmPlayerAccount, at, DmFirmRiskClose));
    }

    private void IndexDmFirmRiskStudios()
    {
        _dmFirmRiskStudios = new(StringComparer.Ordinal);
        if (_competitor == null) return;
        foreach (var studio in _competitor.Studios)
            if (studio.IsOperating) _dmFirmRiskStudios.TryAdd(studio.Name, studio);
    }

    private AIStudio DmFirmRiskStudio(string name) =>
        _dmFirmRiskStudios?.GetValueOrDefault(name) is { IsOperating: true } studio ? studio : null;

    private void CheckDmFirmBusinessDay(int day)
    {
        if (!HasIndustryCampaign || DynamicMarket.Enterprise?.Risk is not { } risk) return;
        int phase = checked(DmFirmRiskBusinessDayOffset + day - _calendar.Start(GameMonth));
        var at = new DmFirmRiskPoint(GameMonth, phase);
        risk.EnsureDueCoverage(at);
        risk.CheckForecastsThrough(at, prior => ObserveDmFirmLiquidity(prior.Account, at, DmFirmRiskClose));
        var previous = risk.Forecasts.GetValueOrDefault(DmFirmRiskState.AccountKey(DmFirmPlayerAccount));
        if (previous != null && previous.Cash != DmFirmPlayerCash())
            risk.SetForecast(ObserveDmFirmLiquidity(DmFirmPlayerAccount, at, DmFirmRiskClose));
    }

    private DmFirmRiskForecast ObserveDmFirmLiquidity(DmFirmRiskAccount account, DmFirmRiskPoint at, int nextPhase)
    {
        DmFirmCashEvidence cash;
        decimal due = 0;
        decimal warningFloor = 0;
        bool defaulted = false;
        bool available = true;
        DmFirmRiskPoint? nextDue = null;
        int nextMonth = checked(at.Month + 1);
        if (account.CompanyId == 0)
        {
            var company = Industry.CompanyFinance.GetValueOrDefault(0);
            cash = DmFirmPlayerCash();
            due = DmFirmMinor(DmFirmMajor(SeniorDue) + Loan.Installments.Sum(row => row.Total) +
                (company?.BondDue ?? 0m) + B12PlayerIncomeTaxDue + OperatingCompany.AdministrativeDue);
            defaulted = StudioDue > 0 || company is { BondDue: > 0 } || company is { Phase: not CompanyFinancePhase.Healthy };
            if (!PlayerFinanceFrozen && (FutureDmBankBill(Loan) && ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem) ||
                company?.Bonds.Any(bond => bond.Principal > 0 && bond.Months > 0) == true))
                nextDue = new(nextMonth, (int)MonthClosePhase.DebtService + 1);
            warningFloor = DmFirmMinor(DmFirmMajor(_empMgr.Employees.Sum(IndustryPayrollCost) + (_roomMgr?.TotalMonthlyRent ?? 0)));
        }
        else if (PopulationById(account.CompanyId) is { } legal && DmFirmRiskStudio(legal.Name) is { } studio)
        {
            var company = Industry.CompanyFinance.GetValueOrDefault(account.CompanyId);
            var loan = Court.Companies.GetValueOrDefault(account.CompanyId)?.TermLoan;
            cash = DmFirmRivalCash(studio);
            due = DmFirmMinor((studio.Payroll?.WageBalance ?? 0m) + (studio.Payroll?.RentBalance ?? 0m) +
                (studio.Payroll?.F19SocialInsuranceDue ?? 0m) + (studio.Payroll?.AdministrationDue ?? 0m) +
                (loan?.Installments.Sum(row => row.Total) ?? 0m) + (company?.BondDue ?? 0m) + B12RivalIncomeTaxDue(studio) +
                DmFirmMajor(CourtTradeDue(CourtFirm(account.CompanyId)?.Manufacturing)));
            defaulted = company is { Phase: not CompanyFinancePhase.Healthy };
            warningFloor = DmFirmMinor(DmFirmMajor(studio.MonthlyStaffCost));
        }
        else
        {
            available = false;
            cash = new(0, 0, "closed-or-unavailable-company");
        }

        string dependency = _dmFirmRiskGroups.GetValueOrDefault(account.CompanyId) ?? DmFirmRiskState.AccountKey(account);
        var wake = nextPhase > at.Phase ? new DmFirmRiskPoint(at.Month, nextPhase) : new(nextMonth, DmFirmRiskOpening);
        if (nextDue is { } hard && hard.CompareTo(wake) < 0) wake = hard;
        var (runway, recheck) = DmFirmRunway.Estimate(at, cash.Available, wake, [], warningFloor: warningFloor);
        DmUnitRisk status = !available ? DmUnitRisk.Missing : defaulted ? DmUnitRisk.Defaulted :
            cash.Available == 0 ? DmUnitRisk.Exhausted : cash.Available <= Math.Max(due, warningFloor) ? DmUnitRisk.Warning : DmUnitRisk.Safe;
        return new(account, at, 0, dependency, FormattableString.Invariant($"operating/{at.Month}"), cash, recheck,
            available ? runway : null, status, nextDue);
    }

    private static bool FutureDmBankBill(LoanSystem loan) => loan is { HasActiveLoan: true } && loan.RemainingMonths > loan.Installments.Count;

    private void RecheckDmFirmMacroShock()
    {
        if (DmFirmRiskOpen is not { } risk) return;
        var at = new DmFirmRiskPoint(GameMonth, _dmFirmRiskPhase);
        string version = FormattableString.Invariant($"macro/{GameMonth}");
        foreach (string group in _dmFirmRiskGroups.Values.Distinct(StringComparer.Ordinal).OrderBy(key => key, StringComparer.Ordinal))
            risk.InvalidateDependency(group, version, at);
        risk.CheckForecastsThrough(at, prior => ObserveDmFirmLiquidity(prior.Account, at, DmFirmRiskClose) with { CurveVersion = prior.CurveVersion });
    }

    private float SettleDmPlayerOperatingDue(string source, float amount, Func<float> settle)
    {
        if (DmFirmRiskOpen == null || amount <= 0 || !float.IsFinite(amount)) return settle();
        return (float)SettleDmPlayerHardDue(source, DmFirmMajor(amount), () => DmFirmMajor(settle()));
    }

    private decimal SettleDmPlayerHardDue(string source, decimal amount, Func<decimal> settle)
    {
        if (DmFirmRiskOpen is not { } risk || amount <= 0) return settle();
        if (_dmFirmRiskPaying) return amount;
        _dmFirmRiskPaying = true;
        try
        {
            var at = new DmFirmRiskPoint(GameMonth, _dmFirmRiskPhase);
            string id = FormattableString.Invariant($"{GameMonth}/{at.Phase}/0/{++_dmFirmRiskPayment}/{source}");
            var due = risk.QueueDue(id, DmFirmPlayerAccount, at, DmFirmMinor(amount), source);
            var receipt = risk.ResolveDue(due, at, DmFirmPlayerCash(), () => DmFirmMinor(settle()),
                earlierOwnedSource: DmBankSource);
            return receipt.Unpaid / 100m;
        }
        finally
        {
            _dmFirmRiskPaying = false;
        }
    }

    private void CheckDmRivalLiquidity()
    {
        if (DmFirmRiskOpen is not { } risk) return;
        var at = new DmFirmRiskPoint(GameMonth, _dmFirmRiskPhase);
        foreach (var company in Population.Active)
        {
            if (company.Id <= 0 || DmFirmRiskStudio(company.Name) == null) continue;
            var account = new DmFirmRiskAccount(company.Id, DmFirmRiskCurrency);
            risk.SetForecast(ObserveDmFirmLiquidity(account, at, DmFirmRiskClose));
        }
    }

    private void SealDmFirmRiskMonth()
    {
        if (DmFirmRiskOpen is not { } risk) return;
        var at = new DmFirmRiskPoint(GameMonth, DmFirmRiskClose);
        risk.EnsureDueCoverage(at);
        ScheduleDmPlayerBankDue();
        ScheduleDmRivalBankMonth();
        risk.CheckForecastsThrough(at, prior => ObserveDmFirmLiquidity(prior.Account, at, DmFirmRiskClose));
        risk.CommittedPlayer = risk.SetForecast(ObserveDmFirmLiquidity(DmFirmPlayerAccount, at, DmFirmRiskClose));
    }

    private void CompleteDmPlayerRiskReview()
    {
        var enterprise = HasIndustryCampaign ? DynamicMarket.Enterprise : null;
        if (enterprise?.LastCommittedMonth != GameMonth || enterprise.Risk.CommittedPlayer?.CheckedAt.Month != GameMonth) return;
        var at = new DmFirmRiskPoint(GameMonth, DmFirmRiskClose);
        enterprise.Risk.CommittedPlayer = enterprise.Risk.SetForecast(ObserveDmFirmLiquidity(DmFirmPlayerAccount, at, DmFirmRiskClose));
    }

    internal DmUnitPlayerRiskPublication ReadDmFirmPlayerRisk(int month)
    {
        var enterprise = HasIndustryCampaign ? DynamicMarket.Enterprise : null;
        if (enterprise?.LastCommittedMonth != month || Kernel.InFlight.HasValue || Kernel.Interrupted ||
            enterprise.Risk.CommittedPlayer is not { } row || row.CheckedAt.Month != month)
            return null;
        // The evidenced next bank or bond obligation does not certify coverage of every future trade bill.
        return new(month, row.Risk, row.RunwayMonth, row.NextDue?.Month, null);
    }
}
