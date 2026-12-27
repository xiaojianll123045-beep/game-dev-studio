using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static string DateAssetCounts(IEnumerable<string> kinds) => string.Join(Loc.Tr("industry.tech.separator"),
        kinds.GroupBy(kind => kind).OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => CT("receipt.count", CT("asset." + group.Key), group.Count())));

    private string PlayerRolloverReport()
    {
        string figures = RolloverFigures();
        if (Crisis.Rollover != "recall") return figures;
        var kinds = Crisis.Assets.Where(a => a.Exposed).Select(a => a.Kind);
        string assets = DateAssetCounts(kinds);
        return assets.Length == 0 ? figures : CT("receipt.cause", assets) + "\n" + figures;
    }

    private void BuildIndustryCrisisReceipts(VBoxContainer body)
    {
        BuildIndustryCrisis(body);
        if (!IndustryAuditWindow && Crisis.Rollover == null) return;
        var card = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(card, Loc.Tr("cashbook.topic.y2k"));
        var ledger = WorkspaceUi.ActionButton(CT("receipt.ledger"), () => OpenFinancePanel("y2k"));
        ledger.Name = "Y2kOpenCashbook";
        card.AddChild(ledger);
        if (Crisis.RivalDate == null) return;
        var recalls = Crisis.RivalDate.Where(pair => pair.Value.Rollover?.Result == "recall")
            .Select(pair => (Name: PopulationById(pair.Key)?.Name ?? Population.Archive.Find(c => c.Id == pair.Key)?.Name,
                Receipt: pair.Value.Rollover)).Where(row => row.Name != null)
            .OrderBy(row => row.Name, StringComparer.CurrentCulture).ToArray();
        if (recalls.Length == 0) return;
        WorkspaceUi.Heading(card, CT("receipt.recalls"));
        var picker = new OptionButton { Name = "Y2kRecallCompany", FitToLongestItem = false,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AccessibilityName = CT("receipt.recalls") };
        var report = WorkspaceUi.Text("");
        report.Name = "Y2kRecallDetail";
        foreach (var row in recalls) picker.AddItem(row.Name);
        void Select(int index) {
            var (name, receipt) = recalls[index];
            string text = CT("receipt.recall", TargetDate(receipt.Month), name, DateAssetCounts(receipt.Failed.Select(f => f.Kind)));
            if (receipt.ProductionResumes > receipt.Month)
                text += "\n" + CT("receipt.stop", TargetDate(receipt.ProductionResumes), receipt.ProductionResumes - receipt.Month);
            report.Text = text;
        }
        picker.ItemSelected += index => Select((int)index);
        card.AddChild(picker);
        card.AddChild(report);
        Select(0);
    }

    private void DrawControlledY2kAccounts(VBoxContainer card, int company, string name)
    {
        if (Crisis.RivalDate?.GetValueOrDefault(company) is not {} state || RivalStudio(name) is not {} studio ||
            !ControlsCorporateStudio(studio) || state.AuditPaid == 0 && state.Rollover == null) return;
        var summary = WorkspaceUi.Text(CT("receipt.audit_paid", state.AuditPaid));
        summary.Name = "Y2kAuditPaid";
        card.AddChild(summary);
        if (state.Rollover != null)
            card.AddChild(WorkspaceUi.Text(CT("receipt.claims", state.ClaimsPaid, state.ClaimsDue)));
        var vouchers = PopulationById(company)?.CashBook?.Vouchers;
        if (vouchers == null) return;
        foreach (var voucher in vouchers.Where(v => v.Kind == StudioCashKind.Expense && v.Source is "y2k-audit" or "y2k-claims").Reverse())
            card.AddChild(WorkspaceUi.Text(CT("receipt.posting", TargetDate(voucher.Month),
                voucher.Source == "y2k-audit" ? CT("audit") : CT("claims"), voucher.ExactAmount ?? (decimal)voucher.Amount)));
    }
}
