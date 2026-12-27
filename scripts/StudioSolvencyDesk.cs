using System;
using Godot;

public partial class GameManager
{
    private string SolvencyStatus() => Defaults == 0
        ? BusinessText("正常 · 到期款已清", "Current · no bills outstanding")
        : BusinessText($"观察期 · 连续 {Defaults} 次月结欠款，剩余 {DefaultLimit - Defaults} 次月结", Loc.InlineFormat($"In default for {Defaults} closes · {DefaultLimit - Defaults} closes left"));

    private string DueBreakdown() => BusinessText(
        $"工资 ¥{_victoryMgr.WagesDue:N2} → 房租 ¥{_account.Rent:N2} → 引擎维护 ¥{_account.Maintenance:N2} → 贷款月供 ¥{Loan.Due:N2}",
        Loc.InlineFormat($"Payroll ¥{_victoryMgr.WagesDue:N2} → rent ¥{_account.Rent:N2} → engine upkeep ¥{_account.Maintenance:N2} → installments ¥{Loan.Due:N2}"));

    private string DefaultReport() => BusinessText(
        $"第 {GameMonth} 次月结 · 连续违约 {Defaults} 期\n现金 ¥{_res.Money:N2}　到期未付 ¥{StudioDue:N2}　经营净现金流 ¥{_account.OperatingFlow:N2}\n{DueBreakdown()}\n剩余贷款本金 ¥{Loan.Principal:N2}（含到期本金）",
        Loc.InlineFormat($"Close {GameMonth} · {Defaults} consecutive defaults\nCash ¥{_res.Money:N2} · unpaid ¥{StudioDue:N2} · operating cash flow ¥{_account.OperatingFlow:N2}\n{DueBreakdown()}\nOutstanding loan principal ¥{Loan.Principal:N2} (includes principal due)"));

    private Action AddSolvencyCard(Container parent)
    {
        var card = WorkspaceUi.Card(parent);
        WorkspaceUi.Heading(card, BusinessText("到期应付款", "Bills due"));
        var balance = WorkspaceUi.Text("", 17);
        var status = WorkspaceUi.Text("", 15);
        var split = WorkspaceUi.Text("", 13);
        var flow = WorkspaceUi.Text("", 13);
        foreach (var line in new[] { balance, status, split, flow }) card.AddChild(line);
        var actions = WorkspaceUi.Actions();
        card.AddChild(actions);
        Button pay = null, credit = null;
        pay = WorkspaceUi.ActionButton(BusinessText("偿付到期款", "Pay bills due"), () => {
            SettleDue();
            ClearObservationIfPaid();
            if (Defaults == 0) ResolveInboxItem(InboxEventKind.CompanyDefault, "baseline:player");
            Refresh();
        }, primary: true);
        pay.Name = "PayStudioBills";
        actions.AddChild(pay);
        credit = WorkspaceUi.ActionButton(BusinessText("贷款", "Loans"), OpenStudioCredit);
        actions.AddChild(credit);
        void Refresh()
        {
            balance.Text = BusinessText($"到期未付 ¥{StudioDue:N2}　·　扣除到期款后可用现金 ¥{Math.Max(0, _res.Money - StudioDue):N2}",
                Loc.InlineFormat($"Unpaid ¥{StudioDue:N2} · cash after bills ¥{Math.Max(0, _res.Money - StudioDue):N2}"));
            status.Text = SolvencyStatus();
            split.Text = DueBreakdown();
            flow.Text = BusinessText($"上次月结经营净现金流 ¥{_account.OperatingFlow:N2}　·　贷款本金余额 ¥{Loan.Principal:N2}",
                Loc.InlineFormat($"Last close operating cash flow ¥{_account.OperatingFlow:N2} · loan principal ¥{Loan.Principal:N2}"));
            pay.Disabled = _gameOver || StudioDue <= 0 || _res.Money <= 0;
            credit.Disabled = _gameOver || !ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem);
        }
        return Refresh;
    }

    private void OpenStudioCredit()
    {
        if (_gameOver || !ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem)) return;
        var panel = MakeWorkspaceWindow(BusinessText("贷款", "Loans"), new(580, 380), new(420, 290));
        RegisterLesson(panel, "loans", "money.loan");
        var page = WorkspaceUi.Stack();
        AddScroll(panel).AddChild(page);
        void Render() { WorkspaceUi.Clear(page); RenderCompetitionCredit(page, Render); }
        Render();
    }
}
