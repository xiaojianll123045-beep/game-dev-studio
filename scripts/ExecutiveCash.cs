using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private sealed record ExecutiveFunds(double Cash, double OperatingDue, double Tax, decimal DebtDue,
        double Construction, double Payroll, double Premises, double Systems, decimal[] Payments)
    {
        internal double Fixed => Payroll + Premises + Systems;
        internal long Balance(int months, long upfront = 0, long monthly = 0)
        {
            double value = Cash - OperatingDue - Tax - Construction - Math.Max(0, upfront)
                - months * (Fixed + Math.Max(0, monthly)) - (double)(DebtDue + Payments.Take(months).Sum());
            if (value >= long.MaxValue) return long.MaxValue;
            return value > long.MinValue ? (long)Math.Floor(value) : long.MinValue;
        }
    }

    private ExecutiveFunds ExecutiveCashSnapshot(int horizon = 3)
    {
        var finance = GetCompanyFinance();
        decimal due = finance.BondDue + (_loan?.Installments.Sum(i => i.Total) ?? 0);
        var payments = new decimal[Math.Clamp(horizon, 1, 120)];
        int known = payments.Length;
        // Settle existing bills only on a copy. Billed capital is already part of principal.
        if (_loan is { HasActiveLoan: true })
        {
            var copy = LoanSystem.Deserialize(_loan.Serialize());
            while (copy.FirstDueExact > 0)
                copy.ApplyPayment(copy.QuotePayment(copy.FirstDueExact), player: false);
            for (int i = 0; i < payments.Length && copy.HasActiveLoan; i++)
            {
                copy.BillNext();
                if (copy.FirstDueExact <= 0) { known = i; break; }
                payments[i] += copy.FirstDueExact;
                copy.ApplyPayment(copy.QuotePayment(copy.FirstDueExact), player: false);
            }
        }
        foreach (var bond in finance.Bonds)
        {
            var next = bond.Due > 0 || bond.DueInterest > 0 ? AfterBondPayment(bond) : bond;
            if (next.Months <= 0 && next.Principal > 0) known = 0;
            for (int i = 0; i < payments.Length && next.Months > 0 && next.Principal > 0; i++)
            {
                var bill = CompanyFinanceRules.BillBond(next);
                payments[i] += bill.Due + bill.DueInterest;
                next = AfterBondPayment(bill);
            }
        }

        if (known < payments.Length) Array.Resize(ref payments, known);
        double payroll = _empMgr.Employees.Sum(B11RegularEmployeeCost);
        double premises = _roomMgr.TotalMonthlyRent;
        double systems = (_serverMgr?.MonthlyCost ?? 0) + (double)(_computers?.Seats.Values.Sum(s => s.Active?.Rent ?? 0) ?? 0);
        if (ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem)) systems += Engines.Sum(EngineMaintenance);
        if (!HasIndustryCampaign)
            return new(_res.Money, SeniorDue, 0, due, 0, payroll, premises, systems, payments);

        payroll += Empire.Divisions.Sum(d =>
        {
            double wage = EmpireState.RegionalPayroll(1, WorkplaceWageIndex(d), d.Principal, _devMgr.IsListed ? Empire.Sbc : 0, Empire.Scar);
            return B11Staffing.B11RegionalEmployerPayroll(d.Staff, wage, insured => F19SocialInsurance(insured, d.Hub, GameMonth));
        });
        premises += Estate.Floors.Where(f => f.TitleId == 0).Sum(f => f.MonthlyRent(CR, GameMonth))
            + Estate.Sites().Where(s => s.Layout.HostLease != null).Sum(s => s.HostLeaseRent)
            + WorkplaceSiteIds().Sum(id => WorkplaceSiteStats(id).Upkeep);
        double construction = Estate.Sites().Sum(s => s.Job?.RemainingCost ?? 0);
        // CapitalPayables includes SeniorDue, including unpaid wages, rent and maintenance.
        return new(_res.Money, CapitalPayables, (double)B12PlayerIncomeTaxDue, due, construction, payroll, premises, systems, payments);
    }

    // No inflows in this scenario, so the third close is the low point.
    internal long ExecutiveCashFloor(long upfront = 0, long monthly = 0) =>
        ExecutiveCashSnapshot().Balance(3, upfront, monthly);

    internal void FillExecutiveCash(VBoxContainer body)
    {
        var accounts = WorkspaceUi.Card(body);
        ExecText(accounts, BusinessText("现金与账款", "Cash and bills"), true);
        var balances = ExecText(accounts, "");
        var costs = ExecText(accounts, "");
        var plan = WorkspaceUi.Card(body);
        ExecText(plan, BusinessText("三个月投资试算 · 不扣款", "Three-month scenario · no charges"), true);
        var inputs = ExecRow(plan);
        inputs.AddChild(WorkspaceUi.Text(BusinessText("一次投入 ¥", "Upfront ¥")));
        var upfront = U08Number(inputs, 0, 0, 1e15, 1);
        inputs.AddChild(WorkspaceUi.Text(BusinessText("新增月支出 ¥", "Extra per month ¥")));
        var monthly = U08Number(inputs, 0, 0, 1e15, 1);
        var result = ExecText(plan, "", true);
        var path = ExecText(plan, "");
        void Refresh()
        {
            var q = ExecutiveCashSnapshot();
            double invoices = HasIndustryCampaign ? B12DealerFinance.B12NetReceivables(Industry.ExternalChannels) : 0;
            balances.Text = Loc.TrF("loc.dynamic.2", q.Cash, invoices, q.OperatingDue, q.Tax, q.DebtDue, q.Construction);
            costs.Text = Loc.TrF("loc.dynamic.3", q.Fixed, q.Payroll, q.Premises, q.Systems);
            long Balance(int i) => q.Balance(i, (long)upfront.Value, (long)monthly.Value);
            long low = Balance(3);
            result.Text = Loc.TrF("loc.dynamic.4", q.Balance(3), low);
            if (low < 0) result.Text += Loc.TrF("loc.dynamic.5", -(decimal)low);
            result.AddThemeColorOverride("font_color", low < 0 ? new Color("a43a24") : DeskTeal);
            path.Text = Loc.TrF("loc.dynamic.6", Balance(0));
            for (int i = 1; i <= 3; i++)
                path.Text += Loc.TrF("loc.dynamic.7", i, q.Payments[i-1], Balance(i));
        }
        upfront.ValueChanged += _ => Refresh();
        monthly.ValueChanged += _ => Refresh();
        ExecAction(inputs, BusinessText("重新试算", "Recalculate"), Refresh);
        ExecAction(inputs, BusinessText("重置", "Reset"), () => { upfront.Value = monthly.Value = 0; Refresh(); });
        Refresh();
        ExecText(plan, BusinessText("假设销售和应收均未回款，先预留全部应付、欠税、已出账本息和在建余款。按现有人员、租金、用量和利率估算三个月，另扣银行贷款及公司债分期。未列的采购、研发、营销及其他支出请自行加到试算中。",
            "Assumes no collections or sales. Reserves bills, taxes and construction now. Holds staffing, rent, usage and rates steady for three months and adds loan and bond payments. Enter any other costs such as purchases, R&D or marketing above."));
        var links = ExecRow(body);
        ExecAction(links, BusinessText("银行贷款", "Bank loans"), OpenStudioCredit).Disabled = _gameOver || !ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem);
        ExecAction(links, BusinessText("上市融资", "Listing"), ShowIssuerDesk);
        ExecAction(links, BusinessText("查看账本", "Ledger"), ShowFinancePanel);
        if (HasIndustryCampaign) U08Section(body, BusinessText("股权融资与公司债", "Equity and bonds"), panel => U08Finance(panel));
    }
}
