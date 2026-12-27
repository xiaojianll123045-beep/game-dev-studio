using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public sealed record IndustryStandardCounteroffer(int DueMonth, string Partner, float Subsidy, double Terms);

public sealed partial class IndustryFrontierStandard
{
    public string Medium { get; set; } = "";
    public string Sponsor { get; set; } = "";
    public int Opened { get; set; }
    public int Deadline { get; set; }
    public bool Read { get; set; }
    public string Result { get; set; } = "";
    public Dictionary<string, double> Partners { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Deals { get; set; } = new(StringComparer.Ordinal);
    public string Counterparty { get; set; } = "";
    public bool CounterReviewed { get; set; }
    public IndustryStandardCounteroffer PendingCounteroffer { get; set; }
    public double RoyaltyShare { get; set; } = 1;
    public double Impairment { get; set; }
    public double Royalties { get; set; }
    public double StockImpairment { get; set; }
    public double ToolingImpairment { get; set; }
    public List<IndustryFrontierPatentInvoice> PatentInvoices { get; set; } = [];
    internal static bool ValidHistory(List<IndustryFrontierStandard> rows, int month) => rows != null && rows.Count <= 2 &&
        rows.All(r => r != null && r.Medium is "disc" or "bus" && !string.IsNullOrWhiteSpace(r.Sponsor) && r.Opened >= 0 &&
            r.Opened <= month && r.Deadline > r.Opened && r.Result is "" or "won" or "lost" &&
            r.Partners != null && r.Counterparty != null && (r.Counterparty.Length == 0 || r.Partners.ContainsKey(r.Counterparty)) && r.Deals != null && r.Partners.All(k => k.Key.Length > 0 && double.IsFinite(k.Value) && k.Value > 0) &&
            r.Deals.All(k => r.Partners.ContainsKey(k.Key) && k.Value is "grant" or "share" or "cross") &&
            r.PatentInvoices != null && r.PatentInvoices.All(i => i != null && i.Valid(r, month)) &&
            r.PatentInvoices.DistinctBy(i => (i.Quarter, i.Buyer)).Count() == r.PatentInvoices.Count &&
            double.IsFinite(r.StockImpairment + r.ToolingImpairment) && Math.Min(r.StockImpairment, r.ToolingImpairment) >= 0 &&
            double.IsFinite(r.Impairment + r.Royalties + r.RoyaltyShare) && r.RoyaltyShare is >= 0 and <= 1 && Math.Min(r.Impairment,r.Royalties) >= 0) &&
        rows.Select(r => r.Medium).Distinct().Count() == rows.Count;
    public Dictionary<string,double> PlayerTerms { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string,double> SponsorTerms { get; set; } = new(StringComparer.Ordinal);
    internal bool ValidCounteroffer(int month) => PendingCounteroffer is not {} order ||
        (!CounterReviewed && Result.Length == 0 && order.DueMonth == (long)month + 1 && order.DueMonth < Deadline &&
            order.DueMonth >= (long)Opened + 7 && double.IsFinite(order.Terms) && order.Partner != null &&
            (order.Partner.Length == 0 ? order.Subsidy == 0 && order.Terms == 0 :
                Partners.TryGetValue(order.Partner, out double weight) && float.IsFinite(order.Subsidy) &&
                order.Subsidy == (float)Math.Ceiling(10000 * weight)));
    internal double PlayerBid(string partner) => PlayerTerms.GetValueOrDefault(partner) + (Deals.GetValueOrDefault(partner) switch {
        "grant" => 2.0, "share" => 1.3, "cross" => 2.2, _ => 0 });
    internal double RivalBid(string partner) => SponsorTerms.GetValueOrDefault(partner) + (partner == Counterparty ? 1.65 : 1);
    internal double Support => Deals.Keys.Where(k => PlayerBid(k) > RivalBid(k)).Order(StringComparer.Ordinal).Sum(k => Partners[k]);
    internal double Majority => Partners.OrderBy(k => k.Key, StringComparer.Ordinal).Sum(k => k.Value) / 2;
}

public partial class GameManager
{
    private static bool FrontierFormatUses(IndustryHardwareBlueprint b, string medium) =>
        medium == "disc" ? b.Medium == IndustryMedium.Disc : b.Accelerator != IndustryAccelerator.None;
    private const double WinningFormatBomFactor = .90;
    internal double IndustryFormatBomFactor(IndustryHardwareBlueprint b) => HasIndustryCampaign &&
        Crisis.Standards.Any(w => w.Result == "won" && FrontierFormatUses(b, w.Medium)) ? WinningFormatBomFactor : 1;

    internal double IndustryStandardCatalogFactor(string publisher)
    {
        if (!HasIndustryCampaign) return 1;
        double factor = 1;
        foreach (var war in Crisis.Standards) {
            if (war.Result.Length == 0) factor *= CrisisRules.WaveringCatalog;
            else if (war.Result == "lost" && publisher != null && B11StandardBacksPlayer(war, publisher))
                factor *= CrisisRules.LosingCatalog;
        }
        return factor;
    }

    private void PlanIndustryStandardCounteroffers()
    {
        foreach (var war in Crisis.Standards) {
            if (war.CounterReviewed || war.PendingCounteroffer != null || war.Result.Length > 0 ||
                GameMonth < war.Opened + 6 || GameMonth + 1 >= war.Deadline) continue;
            var sponsor = RivalStudio(war.Sponsor);
            var target = war.Partners.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal)
                .FirstOrDefault(k => sponsor != null && RivalStudio(k.Key) != null &&
                    sponsor.Money >= 30000 * k.Value && war.PlayerBid(k.Key) < 1.65 &&
                    CanCounterofferCommonStandard(CompetitorCompanyId(war.Sponsor), CompetitorCompanyId(k.Key), GameMonth));
            war.PendingCounteroffer = target.Key == null ? new(GameMonth + 1, "", 0, 0) :
                new(GameMonth + 1, target.Key, (float)Math.Ceiling(10000 * target.Value), DipVote(war.Sponsor, target.Key));
        }
    }

    private void ApplyIndustryStandardCounteroffers()
    {
        foreach (var war in Crisis.Standards) {
            if (war.PendingCounteroffer is not {} order || order.DueMonth > GameMonth) continue;
            war.PendingCounteroffer = null;
            if (order.DueMonth != GameMonth || war.Result.Length > 0 || GameMonth >= war.Deadline) continue;
            war.CounterReviewed = true;
            if (order.Partner.Length == 0 || FindRivalFirm(order.Partner) is not {} partner || !IndependentRival(partner) ||
                FindRivalFirm(war.Sponsor) is not {} firm || !IndependentRival(firm) ||
                RivalStudio(war.Sponsor) is not {} sponsor || sponsor.Money < order.Subsidy ||
                RivalStudio(order.Partner) is not {} recipient ||
                !CanCounterofferCommonStandard(CompetitorCompanyId(sponsor.Name), CompetitorCompanyId(recipient.Name), GameMonth)) continue;
            sponsor.PostCash(-order.Subsidy, StudioCashKind.Grant, recipient.Name);
            recipient.PostCash(order.Subsidy, StudioCashKind.Grant, sponsor.Name);
            war.Counterparty = recipient.Name;
            war.SponsorTerms[recipient.Name] = order.Terms;
            Industry.InitiatedResearchAlliances.Add(CompetitorCompanyId(sponsor.Name));
            DipDelivered(sponsor.Name, recipient.Name);
        }
    }

    private void TickIndustryStandards()
    {
        foreach (var war in Crisis.Standards)
        {
            if (war.Result.Length == 0 && GameMonth >= war.Deadline)
            {
                war.B11FinalVotes = B11StandardVotes(war);
                double support = B11StandardSupport(war);
                war.Result = support > war.Majority ? "won" : "lost";
                if (war.Result == "lost") ImpairFrontierStandard(war);
                if (war.Result == "won") Empire.StandardHolder = true;
                else if (support > 0) Empire.LockIn *= 1 - (1 - CrisisRules.LosingCatalog) * support / (2 * war.Majority);
            }
            if (war.Result == "won") CollectFrontierStandardInvoices(war);
            if (war.Result == "lost") AlignFrontierStockBasis(Hardware, war);
        }
        if (Crisis.Standards.Any(w => w.Result.Length == 0)) return;
        bool SponsorFor(IndustryRivalFirm firm, string standard) => firm.EntrantKey == (standard == "disc" ? 1 : 2);
        string medium = new[] { "disc", "bus" }.FirstOrDefault(id => Crisis.Standards.All(w => w.Medium != id) &&
            (id == "disc" ? HardwareMediumAvailable(IndustryMedium.Disc) : WorldTechnology.IsAvailable("industry.wall.graphics_api")) &&
            (Hardware.Products.Any(p => p.FirstSale is { } sale && sale.Month < GameMonth && FrontierFormatUses(p.Blueprint, id)) ||
             MarketRivals.Firms.Any(f => IndependentRival(f) && f.ShippedModels.Any(row =>
                 row.Value.TotalShipped > 0 && row.Value.FirstShipment < GameMonth &&
                 StoredRivalBlueprint(f, row.Key) is { } board && FrontierFormatUses(board, id)))));
        if (medium == null) return;
        var rivals = MarketRivals.Firms.Where(IndependentRival).OrderByDescending(f => SponsorFor(f,medium)).ThenByDescending(f => f.MarketShare).ThenBy(f => f.Name, StringComparer.Ordinal).ToArray();
        if (rivals.Length < 2) return;
        var proposal = new IndustryFrontierStandard { Medium = medium, Sponsor = rivals[0].Name, Opened = GameMonth, Deadline = GameMonth + 12 };
        foreach (var firm in rivals.Skip(1)) proposal.Partners.Add(firm.Name, 1 + Math.Clamp(firm.MarketShare, 0, 1) * 4 + Math.Clamp(firm.Sdk, 0, 1));
        Crisis.Standards.Add(proposal);
    }

    private bool NegotiateIndustryStandard(IndustryFrontierStandard war, string partner, string deal)
    {
        if (!Crisis.Standards.Contains(war) || war.Result.Length > 0 || GameMonth >= war.Deadline || !war.Partners.TryGetValue(partner, out var weight) ||
            (war.Deals.ContainsKey(partner) && !(partner == war.Counterparty && war.Deals[partner] == "share" && deal == "grant")) || !MarketRivals.Firms.Any(f => f.Name == partner && IndependentRival(f))) return false;
        switch (deal) {
            case "grant":
                float grant = (float)Math.Ceiling(16000 * weight);
                if (!FrontierCanFund(grant) || !_res.SpendMoney(grant, "publishing", partner, "industry.tech.tx.prototype")) return false;
                RivalStudio(partner).PostCash(grant, StudioCashKind.Grant, "player-standard");
                break;
            case "share":
                if (war.RoyaltyShare < .21) return false;
                war.RoyaltyShare -= .20;
                break;
            case "cross":
                if (Empire.Licenses.GetValueOrDefault(partner) <= GameMonth) return false;
                break;
            default: return false;
        }
        war.Read = true;
        war.Deals[partner] = deal;
        war.PlayerTerms[partner] = DipVote(RivalPlayer,partner);
        DipDelivered(RivalPlayer,partner);
        return true;
    }

    private void BuildIndustryStandards(VBoxContainer body)
    {
        foreach (var war in Crisis.Standards) {
            var card = WorkspaceUi.Card(body);
            var title = war.Medium == "disc" ? Loc.UiText("光盘格式联盟", "Optical media consortium") : Loc.UiText("图形接口联盟", "Graphics interface consortium");
            WorkspaceUi.Heading(card, title, Loc.UiText("竞争标准", "Competing standard") + " · " + war.Sponsor);
            card.AddChild(WorkspaceUi.Text(Loc.UiText("已获支持 / 过半票线", "Support / majority threshold") + $"  {B11StandardSupport(war):F1} / {war.Majority:F1}"));
            if (war.Result.Length > 0) {
                card.AddChild(WorkspaceUi.Text((war.Result == "won" ? Loc.UiText("胜出 · 累计版税", "Won · royalties") : Loc.UiText("落选 · 专线及库存减值", "Lost · tooling and inventory impairment")) + $"  {(war.Result == "won" ? war.Royalties : war.Impairment):N0}"));
                if (war.Result == "lost" && war.StockImpairment + war.ToolingImpairment > 0)
                    card.AddChild(WorkspaceUi.Text(Loc.UiText("库存 / 专用工装账面损失", "Inventory / tooling write-down") + $"  {war.StockImpairment:N0} / {war.ToolingImpairment:N0}"));
                if (war.PatentInvoices.Count > 0) {
                    int quarter = war.PatentInvoices[^1].Quarter;
                    var invoices = war.PatentInvoices.Where(i => i.Quarter == quarter).ToArray();
                    card.AddChild(WorkspaceUi.Text(Loc.UiText("最近交付季度 · 台数 / 本季版税 / 已到账 / 待收", "Latest delivery quarter · units / billed / received / outstanding") +
                        $"  {invoices.Sum(i => (long)i.Units):N0} / {invoices.Sum(i => i.Due):N2} / {invoices.Sum(i => i.Paid):N2} / {invoices.Sum(i => i.Outstanding):N2}"));
                }
                continue;
            }
            if (!war.Read) card.AddChild(WorkspaceUi.ActionButton(Loc.UiText("已阅，继续经营", "Acknowledge and continue"), () => { war.Read = true; ShowIndustryDesk("crisis"); }));
            card.AddChild(WorkspaceUi.Text(Loc.UiText("距表决（月）", "Months to vote") + $"  {war.Deadline - GameMonth}   ·   " + Loc.UiText("保留版税", "Retained royalties") + $"  {war.RoyaltyShare:P0}"));
            foreach (var pair in war.Partners.OrderBy(p => p.Key, StringComparer.Ordinal)) {
                card.AddChild(WorkspaceUi.Text(pair.Key + $"  ({pair.Value:F1})"));
                bool countered = pair.Key == war.Counterparty && war.PlayerBid(pair.Key) < war.RivalBid(pair.Key);
                if (countered) card.AddChild(WorkspaceUi.Text(Loc.UiText("对手已预付补贴；可追加内容资金争取该票。", "The rival prepaid a subsidy. A content grant can recover this vote.")));
                if (war.Deals.ContainsKey(pair.Key) && !countered) continue;
                var row = WorkspaceUi.Actions(); card.AddChild(row);
                void Offer(string id, string label, bool available) {
                    var button = WorkspaceUi.ActionButton(label, () => { NegotiateIndustryStandard(war, pair.Key, id); ShowIndustryDesk("crisis"); });
                    button.Disabled = !available; row.AddChild(button);
                }
                float grant = (float)Math.Ceiling(16000 * pair.Value);
                Offer("grant", Loc.UiText("内容补贴", "Content grant") + $"  {grant:N0}", FrontierCanFund(grant));
                Offer("share", Loc.UiText("让渡 20% 版税", "Concede 20% of royalties"), war.RoyaltyShare >= .21 && !war.Deals.ContainsKey(pair.Key));
                Offer("cross", Loc.UiText("行使交叉授权", "Use cross-license"), Empire.Licenses.GetValueOrDefault(pair.Key) > GameMonth && !war.Deals.ContainsKey(pair.Key));
            }
        }
    }
}
