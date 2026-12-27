using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private void DrawCampusAwardEvidence(VBoxContainer face, string key)
    {
        var owner = Industry;
        void SourceButton(string title, Action open)
        {
            face.AddChild(WorkspaceUi.ActionButton(title, () => { if (ReferenceEquals(owner, Industry)) open(); }));
        }
        if (owner.AwardEvidence?.GetValueOrDefault(key) is not { } evidence) {
            face.AddChild(WorkspaceUi.Text(Loc.Tr("campus.archive.award_receipt"), 13, WorkspaceUi.Muted));
            return;
        }
        face.AddChild(WorkspaceUi.Text(ArchiveDate(evidence.Month)));
        if (!string.IsNullOrEmpty(evidence.Subject)) face.AddChild(WorkspaceUi.Text(evidence.Subject));
        if (evidence.Division is { } division) face.AddChild(WorkspaceUi.Text(EmpireName(division)));
        foreach (var fact in evidence.Facts ?? []) {
            string value = fact.Format switch {
                "template" => Loc.TrF(fact.Key, fact.Value, fact.Second.GetValueOrDefault()),
                "money" => Loc.Tr(fact.Key) + "  " + ReportMoney(fact.Value),
                "P1" => Loc.Tr(fact.Key) + $"  {fact.Value:P1}",
                _ => Loc.Tr(fact.Key) + $"  {fact.Value:N0}"
            };
            face.AddChild(WorkspaceUi.Text(value));
        }
        if (evidence.Decision is { } decision) face.AddChild(WorkspaceUi.Text(EmpireNoticeText(decision)));
        var sources = evidence.Archives ?? [];
        if (sources.Length > 0) {
            var cards = ArchiveCards();
            foreach (var id in sources.Distinct(StringComparer.Ordinal)) {
                if (cards.Find(c => c.Id == id) is { } card)
                    SourceButton(card.Title, () => OpenCampusExhibit(card.Id));
                else if (id.StartsWith("event/", StringComparison.Ordinal) && Industry.Milestones.Find(m => m.Id == id[6..]) is { } milestone)
                    face.AddChild(WorkspaceUi.Text(ArchiveDate(milestone.Month) + " · " + IndustryMilestoneText(milestone)));
                else face.AddChild(WorkspaceUi.Text(Loc.Tr("campus.archive.award_receipt"), 13, WorkspaceUi.Muted));
            }
        }
        bool openedReceipt = false;
        if (evidence.RuntimeFeeMonth is int month && Industry.RuntimeFee is { Published: true, CommercialVerified: true } fee && fee.Month == month) {
            openedReceipt = true;
            string title = Loc.Tr("industry.runtime_fee.event_title");
            SourceButton(title, () => {
                var receipt = CampusWindowBody(title, "CampusAwardReceipt");
                WorkspaceUi.Heading(receipt, title, ArchiveDate(fee.Month));
                receipt.AddChild(WorkspaceUi.Text(Loc.TrF("industry.runtime_fee.event_detail", fee.AffectedCompanyIds.Length, fee.ActiveInstalls, fee.Amount)));
            });
        }
        if (evidence.Patent is { } patent && Crisis.Standards.Find(w => w.Medium == patent.Medium)?.PatentInvoices
            .Find(i => i.Quarter == patent.Quarter && i.Buyer == patent.Buyer && i.Paid > 0) is { } invoice) {
            openedReceipt = true;
            string title = Loc.Tr("eng.Royalty") + " · " + invoice.Buyer;
            SourceButton(title, () => {
                var receipt = CampusWindowBody(title, "CampusAwardReceipt");
                WorkspaceUi.Heading(receipt, title, ArchiveDate(invoice.CollectedMonth));
                receipt.AddChild(WorkspaceUi.Text(Loc.Tr("cashbook.amount") + "  " + ReportMoney(invoice.Paid)));
            });
        }
        if (!openedReceipt && (evidence.RuntimeFeeMonth.HasValue || evidence.Patent != null))
            face.AddChild(WorkspaceUi.Text(Loc.Tr("campus.archive.award_receipt"), 13, WorkspaceUi.Muted));
    }
}
