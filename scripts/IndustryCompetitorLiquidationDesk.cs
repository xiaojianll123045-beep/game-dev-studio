using System;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class GameManager
{
    private static string CourtKindName(CompetitorLotKind kind) => kind switch {
        CompetitorLotKind.Division => BusinessText("事业部","Division"), CompetitorLotKind.Line => BusinessText("二手设备","Used equipment"),
        CompetitorLotKind.Platform => BusinessText("平台权利","Platform rights"), CompetitorLotKind.IP => "IP",
        CompetitorLotKind.Technology => Loc.Tr("fix.f22.technology_rights"),
        CompetitorLotKind.Patent => BusinessText("专利包","Patent portfolio"), _ => BusinessText("已剥离业务","Divested business") };
    private static string CourtLotTitle(CompetitorCourtLot lot)
    {
        if (lot.Kind == CompetitorLotKind.Line) return BusinessText("二手设备","Used equipment") + " #" + lot.Key;
        if (lot.Kind is CompetitorLotKind.Division or CompetitorLotKind.Patent && int.TryParse(lot.Key,out int kind)) return EmpireName((EmpireKind)kind);
        if (lot.Kind == CompetitorLotKind.Holding && lot.Department is {} department) return EmpireName(department);
        return lot.Title;
    }
    public void BuildCompetitorLiquidation(VBoxContainer body)
    {
        U08Legacy(body);
        var summary = WorkspaceUi.Card(body);
        summary.AddChild(WorkspaceUi.Text(BusinessText("破产法院与二手设备","Bankruptcy court and used equipment"),16));
        var open = Court.Auctions.Where(a => a.Result == CompetitorLotResult.Open).ToArray();
        if (open.Length == 0) summary.AddChild(WorkspaceUi.Text(BusinessText("目前没有待拍资产。","No assets are open for bidding.")));
        foreach (var lot in open) {
            var card = WorkspaceUi.Card(body);
            card.AddChild(WorkspaceUi.Text($"#{lot.Id}  {CourtName(lot.Seller)} · {CourtKindName(lot.Kind)} · {CourtLotTitle(lot)}"));
            card.AddChild(WorkspaceUi.Text(CompetitionText("lot_balance",lot.Book,lot.Liability,lot.Reserve,Math.Max(0,lot.ClosedAt-GameMonth))));
            if (lot.Kind == CompetitorLotKind.Line) card.AddChild(WorkspaceUi.Text(CompetitionText("lot_depreciation",Math.Max(0,lot.EndOfLife-GameMonth),lot.D0Penalty)));
            if (lot.Seller == 0) continue;
            var highest = WorkspaceUi.Text("");
            card.AddChild(highest);
            var bid = new SpinBox { MinValue = lot.Reserve, MaxValue = Math.Max(lot.Reserve,_res.Money), Step = 1,
                Value = lot.Bids.TryGetValue(0,out float pending) ? pending : lot.Reserve };
            card.AddChild(bid);
            var feedback = WorkspaceUi.Text("");
            void UpdateBidReceipt()
            {
                highest.Visible = lot.Bids.Count > 0;
                if (highest.Visible) highest.Text = CompetitionText("highest_bid", lot.Bids.Values.Max());
                feedback.Text = lot.Bids.TryGetValue(0, out float own) ? CompetitionText("your_bid", own) : "";
            }
            UpdateBidReceipt();
            RivalButton(card,BusinessText("提交报价","Submit bid"),() => {
                bool ok = BidCompetitorCourtLot(lot.Id,0,(float)bid.Value);
                if (ok) {
                    if (body.FindParent("IndustryChronicle*") != null) UpdateBidReceipt();
                    else ShowIndustryDesk("rivals");
                    return;
                }
                feedback.Text = BusinessText("报价未受理，请核对资金、归属和截止日期。","Bid declined. Check funds, ownership and deadline.");
            });
            card.AddChild(feedback);
        }
        foreach (var lot in Court.Auctions.Where(a => a.Result != CompetitorLotResult.Open).TakeLast(5)) {
            string outcome = lot.Result == CompetitorLotResult.Sold ? $"{(lot.Winner == 0 ? BusinessText("玩家","Player") : CourtName(lot.Winner) ?? "#" + lot.Winner)} · ¥{lot.Paid:N0}" :
                lot.Result == CompetitorLotResult.NoBid ? BusinessText("流拍","Unsold") : BusinessText("撤回","Withdrawn");
            summary.AddChild(WorkspaceUi.Text($"#{lot.Id} · {CourtLotTitle(lot)} · {outcome}"));
        }
    }
    internal static void ValidateCompetitorLiquidation(IndustryCampaignData data,int month)
    {
        var court = data.Liquidation;
        int max = data.CompanyRegister.Companies.Count;
        if (court == null || court.Month < -1 || court.Month > month || court.LastLot < 0 || court.Companies == null || court.Auctions == null ||
            court.Companies.Any(p => p.Key < 1 || p.Key > max || p.Value is not {} c || c.Quarter < -1 || c.Quarter > month/3 || !Enum.IsDefined(c.Stage) ||
                c.Cleared < 0 || c.Denials < 0 || c.LastBankBill < -1 || c.LastBankBill > month || !SaveAmount(c.StaffWriteOff) ||
                c.BankRegion is {} bankRegion && !Enum.IsDefined(bankRegion) ||
                c.TermLoan != null && (c.TermLoan.ExactPrincipal != c.BankPrincipal || c.LastBankBill < 0) || c.BankPrincipal < 0 || !SaveAmount(c.BadDebt) || c.BankRecovery < 0 ||
                !SaveAmount(c.WarehouseWriteOff) || !SaveAmount(c.MarkdownWriteOff) || !SaveAmount(c.BankWriteOff) || !SaveAmount(c.OverdraftWriteOff) || !SaveAmount(c.SupplierWriteOff) || !SaveAmount(c.ProtectionWriteOff) || c.LenderWriteOffs == null || c.LenderWriteOffs.Any(l => l.Key < 0 || l.Key > max || !SaveAmount(l.Value)) ||
                !SaveAmount(c.ClearanceCash) || !SaveAmount(c.Shock) || c.Shock > 1 || c.ClearedByForm == null || c.ClearedByForm.Any(k => !Enum.IsDefined(k.Key) || k.Value < 0) || c.ClearedByForm.Values.Sum(n => (long)n) != c.Cleared) ||
            court.Auctions.Any(a => a == null || a.Id <= 0 || a.Id > court.LastLot || a.Seller < 0 || a.Seller > max ||
                (a.Seller == 0 ? data.F22PlayerLiquidation == null : !court.Companies.ContainsKey(a.Seller)) ||
                string.IsNullOrWhiteSpace(a.Key) || string.IsNullOrWhiteSpace(a.Title) || a.Department is {} dept && !Enum.IsDefined(dept) || !Enum.IsDefined(a.Kind) || !Enum.IsDefined(a.Result) || !SaveAmount(a.Book) ||
                !SaveAmount(a.Liability) || !SaveAmount(a.D0Penalty) || a.OpenedAt < 0 || a.OpenedAt > month || a.ClosedAt <= a.OpenedAt ||
                a.PendingBids is {} pending && (a.Result != CompetitorLotResult.Open || pending.SignedMonth < a.OpenedAt ||
                    pending.SignedMonth >= a.ClosedAt || pending.SignedMonth > month || pending.Offers is not { Count: > 0 } ||
                    pending.Offers.Any(b => b.Key <= 0 || b.Key > max || b.Key == a.Seller || !float.IsFinite(b.Value) || b.Value < a.Reserve)) ||
                a.Bids == null || a.Bids.Any(b => b.Key < 0 || b.Key > max ||
                    b.Key == a.Seller || !float.IsFinite(b.Value) || b.Value < a.Reserve) || (a.Result == CompetitorLotResult.Sold ?
                    !a.Bids.TryGetValue(a.Winner,out var price) || !float.IsFinite(a.Paid) || a.Paid < a.Reserve || Math.Abs(a.Paid) > Math.Abs(price) || Math.Sign(a.Paid) != Math.Sign(price) : a.Winner != -1 || a.Paid != 0)) ||
            court.Auctions.DistinctBy(a => a.Id).Count() != court.Auctions.Count) throw new JsonException("Invalid competitor court register");
        ValidateF22PlayerCourt(data, month);
    }
}
