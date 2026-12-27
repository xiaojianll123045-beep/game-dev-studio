using System;
using System.Linq;

public partial class GameManager
{
    private string CapitalBankStatus()
    {
        var q = CapitalQuote(0);
        var f = Kernel.Finance;
        int month = KernelLastStatement?.Month ?? Kernel.Month;
        double ebitda = f.RollingEbitda.Sum() / 4;
        double sales = Enumerable.Range(0, 12).Sum(i => f.RollingIncome[(month + 35 - i) % 36]);
        double effective = Math.Max(ebitda, Math.Max(KernelRules.EbitdaFloor, KernelRules.RevenueFloorRatio * Math.Max(sales, f.RollingRecurring.Sum())));
        double annualInterest = ContractedCapitalInterest + Empire.RescueDebt * q.Rate;
        string coverage = annualInterest > 0 ? (effective / annualInterest).ToString("0.####") : "∞";
        bool stopped = GetCompanyFinance().StopsNewBankLoans || q.Stop || KernelLastStatement?.CoverageBreach == true;
        return (stopped ? BusinessText("银行停贷", "Lending suspended") : BusinessText("可申请贷款", "Accepting applications")) +
            $"   ·   EBITDA ¥{ebitda:N2}   ·   " + BusinessText("年利率", "Annual rate") + $" {q.Rate:P2}\n" +
            BusinessText("利息覆盖倍数 / 重组红线", "Interest coverage / restructuring threshold") + $"   {coverage} / {KernelRules.MinCoverage:G}" +
            (Empire.Cases.Sum(c => c.Bond) is > 0 and var frozen ? "\n" + BusinessText("法院冻结担保金（不可抵押）", "Court escrow excluded from collateral") + $"   ¥{frozen:N2}" : "") +
            (Empire.Find(EmpireKind.Fab)?.PendingWorkoutSale == true ? "\n" + BusinessText("晶圆厂待售，等待买家履约", "Fab awaiting a funded buyer") : "") +
            (Frontiers.RecoveryMonth >= 0 ? "\n" + BusinessText("重组月 / 剩余质押债权", "Restructuring month / outstanding pledged claims") +
                $"   {Frontiers.RecoveryMonth} / ¥{Frontiers.PledgedReceipts:N2}" : "");
    }

    private void SellWorkoutFab(EmpireDivision fab)
    {
        float opening = _res.Money;
        bool deferred = fab.PendingWorkoutSale;
        fab.PendingWorkoutSale = !Empire.DisposeDivision(EmpireContext(), fab, true, EmpireTerms.Standard);
        if (deferred && !fab.PendingWorkoutSale) PayWorkoutClaims(_res.Money - opening);
    }

    private void PayWorkoutClaims(float proceeds)
    {
        float payment = Math.Min(Frontiers.PledgedReceipts, proceeds);
        if (payment > 0 && _res.SpendMoney(payment, "corporate_investment", null, FrontierPrefix + "bill.creditors"))
            Frontiers.PledgedReceipts -= payment;
    }

    // The covenant is tested on the signed monthly statement. The workout and its cash
    // postings therefore belong to the next open ledger, including a sale on this same day.
    private void RestructureCapitalAtClose()
    {
        SuspendIndustryFrontier();
        if (Empire.Find(EmpireKind.Fab) is {} fab)
            SellWorkoutFab(fab);
        foreach (var line in Hardware.Lines.ToArray())
        {
            Hardware.Lines.Remove(line);
            SellCapitalEquipment(line.CapitalId, (float)(IndustryHardwareFactory.LinePrice(0, line.Process) * .35),
                "corporate_recovery", null, FrontierPrefix + "bill.liquidation");
        }
        IndustryMonthlyDepreciation = (float)IndustryHardwareMonthlyDepreciation;
        while (Engineering.InstalledTier > 0)
        {
            int tier = Engineering.InstalledTier--;
            SellCapitalEquipment(-tier, (float)(HardwareEngineeringBalance.At("capex", tier) * .35),
                "corporate_recovery", null, FrontierPrefix + "bill.liquidation");
        }
        foreach (var product in Hardware.Products.Where(p => p.Blueprint.Form is IndustryDevice.Home or IndustryDevice.Handheld or IndustryDevice.Arcade))
            if (product.LastSale == null || product.LastSale.NetCash - product.LastSale.WriteDown <= 0) product.Retired = true;

        SettleDue();
        var pending = Kernel.Finance.Pending;
        pending.ConvertedPayables += SeniorDue + (double)OperatingCompany.AdministrativeDue + Empire.Arrears;
        pending.ConvertedInterest += Loan.DueInterest;
        double claims = SeniorDue + (double)OperatingCompany.AdministrativeDue + (double)Loan.GetEarlyPayoff() + Hardware.DepreciationDue + Empire.Arrears + Empire.RescueDebt;
        _account.Rent = _account.Maintenance = _account.F19SocialInsuranceDue = _victoryMgr.WagesDue = 0;
        OperatingCompany.AdministrativeDue = 0;
        _account.Defaults = 0;
        Empire.Arrears = Empire.RescueDebt = Hardware.DepreciationDue = 0;
        if (Loan.HasActiveLoan) ConvertPlayerBankClaim();
        Frontiers.PledgedReceipts += (float)claims;
        PayWorkoutClaims(_res.Money);

        var team = _empMgr.Employees.OrderByDescending(e => e.IsFounder).ThenByDescending(e => e.IsChiefArchitect)
            .ThenByDescending(e => e.CanMentor).ThenByDescending(e => e.GetHighestLevel()).ThenBy(e => e.Id).ToArray();
        foreach (var employee in team.Skip(Math.Max(1, (team.Length + 2) / 3))) _empMgr.DismissEmployee(employee);
        _devMgr.IsPublisher = true;
        _techMgr.EngineOpenForLicense = true;
        Frontiers.RecoveryIp = _devMgr.ReleasedGameSources().Where(GameDevManager.UsesFullProduction)
            .OrderByDescending(p => p.Revenue * Math.Pow(.8, Math.Max(0, GameMonth - p.OriginalReleaseMonth) / 12))
            .ThenBy(p => p.DesktopId, StringComparer.Ordinal).FirstOrDefault()?.DesktopId ?? "";
        Frontiers.RecoveryMonth = GameMonth;
        Frontiers.Restructurings++;
        ScheduleIndustryCrisis("restructuring", FrontierConfig.RecoveryMonths);
        FrontierRecord("recovery:" + GameMonth, "event.recovery");
        FrontierNotice("event.recovery");
    }
}
