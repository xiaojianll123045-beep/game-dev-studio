using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static string EquipmentResultText(EquipmentBidResult result) => result switch {
        EquipmentBidResult.Pending => EngineeringLabel("已投标 · 待清算", "Submitted · awaiting close"),
        EquipmentBidResult.Outbid => EngineeringLabel("失标", "Outbid"),
        EquipmentBidResult.NoSupply => EngineeringLabel("零供给", "No supply"),
        EquipmentBidResult.Unfunded => EngineeringLabel("资金不足", "Insufficient funds"),
        EquipmentBidResult.Ineligible => EngineeringLabel("资格失效", "No longer eligible"),
        EquipmentBidResult.Sanctioned => EngineeringLabel("贸易管制", "Trade controls"),
        EquipmentBidResult.InTransit => EngineeringLabel("中标 · 在途", "Awarded · in transit"),
        EquipmentBidResult.Delivered => EngineeringLabel("已到货 · 待安装", "Delivered · awaiting installation"),
        _ => EngineeringLabel("已投产", "Commissioned") };

    private void DrawEquipmentAuctions(Container card)
    {
        card.AddChild(WorkspaceUi.Text(CurrentEquipmentAuction is { Sealed: false, Cleared: < 0 }
            ? EngineeringLabel("本年按存档既有条件竞价，按报价排序，中标时付款。", "This year retains the saved auction terms. Bids rank by price and winners pay at close.")
            : EngineeringLabel("每家公司每年可投一台。密封报价冻结资金，12 月按有效报价清算，同价按公司编号。失标解冻，中标按原报价购置。基准交期六个季度，按合同地区顺延。",
            "One sealed bid per company per year. Funds are held until December. Effective bids rank first, then company ID. Losing deposits are released. Winners pay their bid. Delivery starts at six quarters, plus regional delays.")));
        double reserve = EquipmentReserve;
        var bid = new SpinBox { MinValue = reserve, MaxValue = reserve * ToolRules.MaxReserveMultiple, Step = 1000, Value = reserve, Prefix = "¥" };
        StyleBusinessNumber(bid); card.AddChild(bid);
        var submit = WorkspaceUi.ActionButton(EngineeringLabel("投标", "Bid for equipment"), () => { EngineeringBid(bid.Value); ShowIndustryDesk("hardware"); });
        submit.Disabled = !CanBidForEquipment(bid.Value);
        bid.ValueChanged += value => submit.Disabled = !CanBidForEquipment(value);
        card.AddChild(submit);
        var watch = new Godot.Timer { WaitTime = .25, Autostart = true };
        submit.AddChild(watch);
        watch.Timeout += () => {
            if (submit.IsVisibleInTree()) submit.Disabled = !CanBidForEquipment(bid.Value);
        };
        var pending = OutstandingEquipment(RivalPlayer);
        string region = pending?.Region ?? (Engineering.EquipmentDue >= 0 && Engineering.EquipmentRegion.Length > 0 ? Engineering.EquipmentRegion : EngineeringFabRegion);
        var risk = EngineeringTradeRisk(region);
        string status = EngineeringLabel("收货地区", "Delivery region") + $"  {DistributionRegionName(region)} · {risk:P0}";
        if (pending != null ? EquipmentDeliveryBlocked(pending) : Engineering.EquipmentDue >= 0 ? LegacyEquipmentRouteBlocked : !BestEquipmentRoute(region, Math.Min(3, Engineering.InstalledTier + 1)).Available) status += " · " + EquipmentResultText(EquipmentBidResult.Sanctioned);
        if (Engineering.EquipmentDue >= 0) status += " · " + EngineeringLabel("既有机台交期", "Existing equipment delivery") + " " + EngineeringDate(Engineering.EquipmentDue);
        if (pending != null && region != EngineeringFabRegion) status += " · " + EngineeringLabel("须在原收货地区安装", "Commission in the original delivery region");
        card.AddChild(WorkspaceUi.Text(status));
        foreach (var order in OpenEquipmentOrders(RivalPlayer).Where(b => !b.DivisionOrder &&
                     (b.Buyer != RivalPlayer || b.Tier <= Engineering.InstalledTier))) {
            double cost = HardwareEngineeringBalance.At("capex", order.Tier);
            var label = $"{(order.Buyer == RivalPlayer ? EngineeringLabel("玩家", "Player") : order.Buyer)} · {DistributionRegionName(order.Region)} · {EngineeringTier(order.Tier)} · {EquipmentResultText(order.Result)} · {EngineeringDate(order.Due)}";
            card.AddChild(WorkspaceUi.Text(label));
            if (order.Result != EquipmentBidResult.Delivered) continue;
            var install = WorkspaceUi.ActionButton(EngineeringLabel("安装", "Commission") + $" {EngineeringTier(order.Tier)} · {DistributionRegionName(order.Region)} · ¥{cost:N0}",
                () => { CommissionPlayerEquipment(order); ShowIndustryDesk("hardware"); });
            void RefreshInstall() => install.Disabled = _res.Money < cost || order.Result != EquipmentBidResult.Delivered ||
                EquipmentRecipient(order) != RivalPlayer || !OpenEquipmentOrders(RivalPlayer).Contains(order) || EquipmentDeliveryBlocked(order);
            RefreshInstall();
            watch.Timeout += () => {
                if (IsInstanceValid(install) && install.IsVisibleInTree()) RefreshInstall();
            };
            card.AddChild(install);
        }
        var history = Engineering.EquipmentAuctions.AsEnumerable().Reverse().ToArray();
        if (history.Length == 0) { card.AddChild(WorkspaceUi.Text($"{IndustryYear} · " + EngineeringLabel("年度供给", "Annual supply") + $" {AnnualToolSupply}")); return; }
        var years = new OptionButton(); foreach (var a in history) years.AddItem(a.Year.ToString()); card.AddChild(years);
        var ledger = WorkspaceUi.Text(""); card.AddChild(ledger);
        void Review(HardwareEquipmentAuction a) {
            int won = a.Bids.Count(b => b.Awarded);
            var visible = a.Bids.Where(b => !a.Sealed || a.Cleared >= 0 || b.Buyer == RivalPlayer);
            var rows = visible.OrderByDescending(b => a.Sealed ? b.EffectiveBid : b.Price).ThenBy(b => b.CompanyId).ThenBy(b => IndustryReplay.StudioKey(b.Buyer), StringComparer.Ordinal).Select(b => {
                string buyer = b.Buyer == RivalPlayer ? EngineeringLabel("玩家", "Player") : b.Buyer;
                string line = $"{buyer} · {DistributionRegionName(b.Region)} · {(b.DivisionOrder ? EngineeringLabel("晶圆事业部", "Fab division") + " " + EngineeringTier(b.Tier) : EngineeringTier(b.Tier))} · ¥{b.Price:N0} · {EquipmentResultText(b.Result)}";
                if (a.Sealed) {
                    line += $" · #{b.CompanyId}";
                    if (b.Frozen > 0) line += $" · {EngineeringLabel("冻结", "Held")} ¥{b.Frozen:N0}";
                    if (b.Released > 0) line += $" · {EngineeringLabel("已解冻", "Released")} ¥{b.Released:N0}";
                    if (b.RefundDue > 0) line += $" · {EngineeringLabel("应退余款", "Refund due")} ¥{b.RefundDue:G}";
                    if (a.Cleared >= 0) line += $" · {EngineeringLabel("有效报价 / 历史份额 / 制裁", "Effective bid / order share / penalty")} ¥{b.EffectiveBid:N0} / {b.HistoricalShare:P0} / {b.SanctionPenalty:P0}";
                }
                string owner = EquipmentRecipient(b);
                if (owner != b.Buyer) line += " · " + EngineeringLabel("接手方", "Acquirer") + " " + (owner == RivalPlayer ? EngineeringLabel("玩家", "Player") : owner);
                if (b.Awarded) line += $" · {EngineeringLabel("实付", "Paid")} ¥{b.Paid:N0} · {EngineeringLabel("交期", "Due")} {EngineeringDate(b.Due)}";
                if (b.Arrival >= 0) line += $" · {EngineeringLabel("到货", "Arrived")} {EngineeringDate(b.Arrival)}";
                if (b.Installed >= 0) line += $" · {EngineeringDate(b.Installed)} (+${b.InstallationPaid:N0})";
                return line;
            });
            ledger.Text = EngineeringLabel("清算 / 供给 / 中标 / 余量", "Close / supply / awarded / remaining") +
                $"   {EngineeringDate(a.Close)} / {a.Supply} / {won} / {a.Supply - won}\n" + string.Join("\n", rows);
        }
        Review(history[0]); years.ItemSelected += i => Review(history[(int)i]);
    }
}
