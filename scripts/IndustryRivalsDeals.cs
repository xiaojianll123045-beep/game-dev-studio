using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class RivalAcquisitionOffer(string target, bool hostile, double price, int month)
{
    internal string Target { get; } = target;
    internal bool Hostile { get; } = hostile;
    internal double AskingPrice { get; } = price;
    internal CorporateIntegration Integration { get; init; }
    internal int Month { get; } = month;
    internal double Price { get; set; } = price;
    internal bool CounterUsed { get; set; }
}

internal readonly record struct RivalAcquisitionResult(string Reason, double Price = 0, RivalAcquisitionOffer Offer = null)
{
    internal bool Success => Reason == null;
}

public partial class GameManager
{
    private double RivalAcquisitionBasePrice(IndustryRivalFirm f, AIStudio s, string holder, bool legacy = false)
    {
        double stake = s.IsListed ? s.SharePrice * Math.Max(0, s.SharesOutstanding / 2 + 1 - s.Shareholders.GetValueOrDefault(holder)) :
            legacy ? Math.Max(s.Audited ? s.MarketCap : 0, EstimatePrivateAcquisitionStake(s.Money, s.EmployeeCount, s.Reputation)) :
            CompanyEquityValue(CompetitorCompanyId(s.Name), s);
        if (!s.IsListed && s.SharesOutstanding > 0 && s.Shareholders.Count > 0)
            stake *= (s.SharesOutstanding / 2 + 1 - s.Shareholders.GetValueOrDefault(holder)) / (double)s.SharesOutstanding;
        return Math.Max(1, stake) * IndustryRolloverAcquisitionFactor(f.Name, holder) *
            (RivalAtValidation(f) && IndustryEndlessRuleEnabled("poison") ? 12 : 1);
    }

    private double RivalDealPrice(IndustryRivalFirm f, AIStudio s, bool hostile, string holder = StudioShares.Player) =>
        AcquisitionRules.Value.Ask(RivalAcquisitionBasePrice(f, s, holder), hostile);

    // The negotiated asking price is disclosed only after the player asks for terms.
    private double DisclosedRivalAsk(IndustryRivalFirm firm, bool hostile) =>
        Math.Max(RivalDealPrice(firm, RivalStudio(firm.Name), hostile), CompetitorStandingBid(firm.Name));
    private double RivalDealPrice(IndustryRivalFirm f) => RivalDealPrice(f, RivalStudio(f.Name), false);
    private RivalAcquisitionOffer ActiveRivalAcquisitionOffer(IndustryRivalFirm firm) =>
        firm.AcquisitionOffer is { } offer && offer.Month == GameMonth ? offer : null;

    private bool RivalAcquisitionLocked(IndustryRivalFirm firm, RivalAcquisitionOffer offer = null) =>
        Endings?.PendingTakeover == firm.Name ||
        ActiveRivalAcquisitionOffer(firm) is { } active && !ReferenceEquals(active, offer);

    private string RivalRestriction(IndustryRivalFirm f, string buyer, RivalAcquisitionOffer offer = null, bool checkLock = true)
    {
        if (f == null || !IndependentRival(f) || RivalStudio(f.Name) is not { } s || f.Name == buyer) return "closed";
        if (checkLock && RivalAcquisitionLocked(f, offer)) return "locked";
        string control = RivalControlRestriction(f, buyer);
        return control.Length == 0 ? RivalRegisterRestriction(s, buyer) : control;
    }

    private string RivalControlRestriction(IndustryRivalFirm f, string buyer)
    {
        if (f.Name == buyer) return "closed";
        if (buyer != RivalPlayer && (f.DivestedLines.Count > 0 && !PopulationCanAcquire(buyer,EmpireKind.Fab) ||
            f.EmpireHoldings.Any(h => !PopulationCanAcquire(buyer,h.Kind)) ||
            PopulationCompany(f.Name)?.Divisions.Any(d => !PopulationCanAcquire(buyer,d.Kind)) == true)) return "veto";
        if (!RivalAtValidation(f)) return "";
        double buyerShare = buyer == RivalPlayer ? Math.Max(Industry.Hardware.LastMarketShare, IndustryRivalPlayerShare) : MarketRivals.Firms.Find(p => p.Name == buyer)?.MarketShare ?? 0;
        if (buyerShare >= RivalLimit("rival_antitrust_share", .70f) && IndustryEndlessRuleEnabled("antitrust")) return "veto";
        return IndustryEndlessRuleEnabled("poison") ? "poison" : "";
    }

    private static string RivalRegisterRestriction(AIStudio s, string buyer)
    {
        if (s.IsListed && !s.CanTradeShares) return "register";
        if (s.IsListed || s.Shareholders.Count > 0) {
            int held = s.Shareholders.GetValueOrDefault(buyer == RivalPlayer ? StudioShares.Player : buyer);
            int available = s.Shareholders.GetValueOrDefault(StudioShares.Founder) + (s.IsListed ? s.Shareholders.GetValueOrDefault(StudioShares.Public) : 0);
            if (FixF26AcquisitionRules.ControlShares(s.SharesOutstanding, held, available) == 0) return "register";
        }
        return "";
    }
    private bool RivalAtValidation(IndustryRivalFirm f) => Frontiers.Races.Any(r => r.Studio == f.Name && !r.Beaten &&
            (r.StrikeMonth < 0 ? r.Deadline <= GameMonth + 12 : GameMonth - r.StrikeMonth <= 36)) ||
            f.Stage >= 2 && (f.StageQuarter < 0 || RivalQuarter - f.StageQuarter <= 12);
    private bool CanBuyRival(IndustryRivalFirm f, string buyer) => RivalRestriction(f, buyer).Length == 0;
    // Shared with the existing hostile takeover UI. Null follows CorporateActions.BlockReason's contract.
    internal string IndustryTakeoverBlockReason(AIStudio studio)
    {
        if (!HasIndustryCampaign || studio == null) return null;
        var target = MarketRivals.Firms.Find(f => f.Name == studio.Name);
        if (target == null) return null;
        var pending = ActiveRivalAcquisitionOffer(target);
        string reason = RivalRestriction(target, RivalPlayer, pending);
        return reason.Length > 0 ? RivalAcquisitionFailureText(studio.Name, new(reason)) : null;
    }

    // Direct share purchases need review only when the order would cross into control.
    internal string IndustryShareControlBlockReason(AIStudio issuer, int quantity)
    {
        return IndustryShareControlBlockReason(issuer, RivalPlayer, quantity);
    }

    internal string IndustryShareControlBlockReason(AIStudio issuer, string buyer, int quantity)
    {
        if (!HasIndustryCampaign || issuer == null || quantity <= 0) return null;
        int held = issuer.Shareholders.GetValueOrDefault(buyer == RivalPlayer ? StudioShares.Player : buyer);
        if (held > issuer.SharesOutstanding / 2 || (long)held + quantity <= issuer.SharesOutstanding / 2) return null;
        var f = MarketRivals.Firms.Find(f => f.Name == issuer.Name);
        if (f == null) return null;
        if (CourtFrozen(f.Name)) return RivalText("block.closed", f.Name);
        if (RivalAcquisitionLocked(f)) return RivalAcquisitionFailureText(f.Name, new("locked"));
        string reason = RivalControlRestriction(f, buyer);
        return reason.Length == 0 ? null : RivalText("block." + reason, f.Name);
    }

    internal RivalAcquisitionResult RequestRivalAcquisitionOffer(string target, bool hostile = false)
    {
        if (_closingMonth || ModDecisionReadOnly) return new("offer_expired");
        var firm = HasIndustryCampaign ? MarketRivals.Firms.Find(f => f.Name == target) : null;
        string reason = RivalRestriction(firm, RivalPlayer);
        if (reason.Length > 0) return new(reason);
        double price = DisclosedRivalAsk(firm, hostile);
        if (!(price > 0) || !float.IsFinite((float)price)) return new("price_changed");
        var integration = QuoteCorporateIntegration(RivalStudio(target), null, hostile);
        if (!CorporateAcquisitionApproved(null, price + integration.Cost)) return new("vote_declined");
        var offer = new RivalAcquisitionOffer(target, hostile, price, GameMonth) { Integration = integration };
        firm.AcquisitionOffer = offer;
        return new(null, price, offer);
    }

    private double RivalCounterMinimum(IndustryRivalFirm firm) => Math.Max(
        Math.Ceiling(RivalAcquisitionBasePrice(firm, RivalStudio(firm.Name), StudioShares.Player)), CompetitorStandingBid(firm.Name));

    internal RivalAcquisitionResult CounterRivalAcquisitionOffer(RivalAcquisitionOffer offer, double price)
    {
        var failure = CheckRivalAcquisitionOffer(offer, out var firm);
        if (!failure.Success) return failure;
        if (offer.CounterUsed) return new("counter_used", offer.Price, offer);
        if (!double.IsFinite(price) || price <= 0 || price >= offer.AskingPrice || price != Math.Floor(price))
            return new("invalid_counter", offer.Price, offer);

        offer.CounterUsed = true;
        // Shareholders may waive the offer markup. Their unmarked stake and any competing bid still apply.
        if (price < RivalCounterMinimum(firm)) return new("counter_too_low", offer.Price, offer);
        offer.Price = price;
        return new(null, price, offer);
    }

    internal RivalAcquisitionResult AcceptRivalAcquisitionOffer(RivalAcquisitionOffer offer)
    {
        var failure = CheckRivalAcquisitionOffer(offer, out var firm);
        if (!failure.Success) return failure;
        var result = CloseRivalAcquisition(firm, RivalPlayer, offer.Hostile, offer: offer);
        if (result.Reason != "funds") firm.AcquisitionOffer = null;
        return result;
    }

    internal bool CancelRivalAcquisitionOffer(RivalAcquisitionOffer offer)
    {
        if (offer == null || !HasIndustryCampaign || MarketRivals.Firms.Find(f => f.Name == offer.Target) is not { } firm ||
            !ReferenceEquals(firm.AcquisitionOffer, offer)) return false;
        firm.AcquisitionOffer = null;
        return true;
    }

    private RivalAcquisitionResult CheckRivalAcquisitionOffer(RivalAcquisitionOffer offer, out IndustryRivalFirm firm)
    {
        firm = offer != null && HasIndustryCampaign ? MarketRivals.Firms.Find(f => f.Name == offer.Target) : null;
        if (_closingMonth || ModDecisionReadOnly || firm == null || !ReferenceEquals(firm.AcquisitionOffer, offer)) return new("offer_expired");
        string reason = offer.Month != GameMonth ? "offer_expired" : RivalRestriction(firm, RivalPlayer, offer);
        if (reason.Length == 0 && (DisclosedRivalAsk(firm, offer.Hostile) != offer.AskingPrice ||
            offer.Integration != QuoteCorporateIntegration(RivalStudio(firm.Name), null, offer.Hostile)))
            reason = "price_changed";
        if (reason.Length == 0 && offer.Price < offer.AskingPrice &&
            offer.Price < RivalCounterMinimum(firm))
            reason = "price_changed";
        if (reason.Length == 0) return new(null);
        firm.AcquisitionOffer = null;
        return new(reason);
    }

    internal RivalAcquisitionResult PurchaseRivalAcquisition(string target, bool hostile, int actionCost = 0) =>
        CloseRivalAcquisition(HasIndustryCampaign ? MarketRivals.Firms.Find(f => f.Name == target) : null,
            RivalPlayer, hostile, actionCost: actionCost, endingAction: true);

    private bool BuyRival(IndustryRivalFirm firm, string buyer, bool hostile, IndustryCompetitorProject signedBid = null) =>
        CloseRivalAcquisition(firm, buyer, hostile, signedBid).Success;

    private RivalAcquisitionResult CloseRivalAcquisition(IndustryRivalFirm f, string buyer, bool hostile,
        IndustryCompetitorProject signedBid = null, RivalAcquisitionOffer offer = null, int actionCost = 0, double clearingPremium = 0, bool endingAction = false)
    {
        string reason = RivalRestriction(f, buyer, offer);
        if (reason.Length > 0) return new(reason);
        var target = RivalStudio(f.Name);
        bool player = buyer == RivalPlayer;
        var acquirer = player ? null : RivalStudio(buyer);
        if (!player) {
            var buyerFirm = MarketRivals.Firms.Find(firm => firm.Name == buyer);
            int buyerId = CompetitorCompanyId(buyer);
            if (buyerId <= 0 || acquirer == null || buyerFirm == null || !IndependentRival(buyerFirm) ||
                !CanApplyIndustryStudioAction(acquirer, buyerId)) return new("closed");
        }
        string holder = player ? StudioShares.Player : buyer;
        double ask = endingAction ? Math.Max(AcquisitionRules.Value.Ask(RivalAcquisitionBasePrice(f, target, holder, legacy: true), hostile),
            CompetitorStandingBid(f.Name)) : offer?.Price ?? RivalDealPrice(f, target, hostile, holder);
        if (!double.IsFinite(ask) || ask <= 0 || ask >= (double)decimal.MaxValue || actionCost < 0 || !double.IsFinite(clearingPremium) || clearingPremium < 0)
            return new("price_changed");
        double cost = endingAction ? (float)ask : ask;
        var integration = endingAction ? null : QuoteCorporateIntegration(target, player ? null : acquirer, hostile);
        double integrationCost = integration?.Cost ?? 0;
        double consideration = cost + actionCost + clearingPremium;
        double required = consideration + integrationCost;
        float payment = (float)consideration;
        if (!double.IsFinite(required) || required >= (double)decimal.MaxValue || integrationCost < 0) return new("price_changed");
        decimal equityPayment = (decimal)consideration, integrationPayment = (decimal)integrationCost;
        if (!endingAction && !CorporateAcquisitionApproved(player ? null : acquirer, required)) return new("vote_declined");
        if (player ? _res.Money - StudioDue < Math.Max(required, payment) : RivalResearchAvailableCash(acquirer) < equityPayment + integrationPayment)
            return new("funds", required, offer);
        if (hostile && target.IsListed && (player
            ? DipKnight(target.Name, buyer, Math.Max(40000, cost * .25)) > 0
            : TryExecuteIndustryRivalKnightOrder(buyer, target.Name, signedBid))) return new("rescue_loan");
        if (player) {
            if (endingAction) {
                if (!_res.SpendMoney(payment, "buy_stock", target.Name, RivalPrefix + "expense.acquisition")) return new("funds", required, offer);
            } else {
                decimal equity = (decimal)consideration, costToIntegrate = (decimal)integration.Cost;
                if (_res.AvailableForBank(equity + costToIntegrate) < equity + costToIntegrate ||
                    !_res.PostExactCorporateCash(-equity, "buy_stock", RivalPrefix + "expense.acquisition")) return new("funds", required, offer);
                _res.MonthlyCapitalOutflow += (float)equity;
                _res.PostExactCorporateCash(-costToIntegrate, "acquisition_integration", RivalPrefix + "expense.acquisition");
            }
        } else {
            acquirer.PostCash(-consideration, StudioCashKind.Acquisition, target.Name, exact: -equityPayment);
            if (integrationPayment > 0) acquirer.PostCash(-integrationCost, StudioCashKind.Expense, "acquisition-integration/" + target.Name,
                exact: -integrationPayment);
        }
        if (integration != null) Industry.CorporateIntegrations[player ? PlayerIntegrationKey : "rival/" + buyer] = integration;
        if (target.IsListed || target.Shareholders.Count > 0)
        {
            int needed = target.SharesOutstanding / 2 + 1 - target.Shareholders.GetValueOrDefault(holder);
            foreach (string from in new[] { StudioShares.Public, StudioShares.Founder })
            {
                if (!target.IsListed && from == StudioShares.Public) continue;
                int qty = Math.Min(needed, target.Shareholders.GetValueOrDefault(from));
                if (qty > 0) StudioShares.Transfer(target, from, holder, qty);
                needed -= qty;
            }
            if (!player) acquirer.Portfolio[target.Name] = target.Shareholders[buyer];
        }
        else
        {
            target.SharesOutstanding = 100;
            target.Shareholders[holder] = 100;
            if (!player) acquirer.Portfolio[target.Name] = 100;
        }
        RegisterRivalControl(f, target, buyer, hostile);
        if (player) Endings?.RecordRetainedTakeover(target);
        return new(null, cost);
    }

    internal string RivalAcquisitionFailureText(string target, RivalAcquisitionResult result) => result.Reason switch
    {
        null => null,
        "funds" => Loc.TrF("ui.need_money", result.Price),
        "vote_declined" => Loc.Tr(CorporateGovernance.VoteDeclined),
        "locked" => Loc.UiText("该公司已有一笔待处理的收购。", "This company already has a pending acquisition."),
        "rescue_loan" => Loc.UiText("目标公司获得救援贷款，拒绝了本次敌意收购。", "The target secured a rescue loan and rejected the hostile takeover."),
        "offer_expired" => Loc.UiText("报价已失效，请重新询价。", "The offer expired. Request a new quote."),
        "price_changed" => Loc.UiText("交易价格已变，请重新询价。", "The price changed. Request a new quote."),
        "counter_used" => Loc.UiText("本次报价已还价一次。", "This offer has already received a counteroffer."),
        "invalid_counter" => Loc.UiText("还价须为低于原报价的正整数。", "Enter a positive whole amount below the asking price."),
        "counter_too_low" => Loc.UiText("股东认为还价太低，拒绝了还价。", "The shareholders rejected the counteroffer because it was too low."),
        _ => RivalText("block." + result.Reason, target)
    };
    internal bool HasIndustryTakeoverIssuer(AIStudio studio) => HasIndustryCampaign && studio != null &&
        MarketRivals.Firms.Exists(f => f.Name == studio.Name);

    private string RivalShareController(AIStudio issuer)
    {
        if (issuer.SharesOutstanding <= 0) return "";
        string holder = issuer.Shareholders.FirstOrDefault(s => s.Value > issuer.SharesOutstanding / 2).Key;
        return holder == StudioShares.Player ? RivalPlayer : RivalStudio(holder)?.Name ?? "";
    }

    internal void ReconcileIndustryShareControl(AIStudio issuer)
    {
        if (!HasIndustryCampaign || MarketRivals.Firms.Find(f => f.Name == issuer.Name) is not { } firm ||
            issuer.SharesOutstanding <= 0 || issuer.Shareholders.Count == 0) return;
        ReconcileIndustryShareControl(firm, issuer);
    }

    private void ReconcileIndustryShareControl(IndustryRivalFirm firm, AIStudio issuer)
    {
        string owner = RivalShareController(issuer);
        if (owner.Length == 0) firm.Parent = "";
        else RegisterRivalControl(firm, issuer, owner, false);
    }

    private void RegisterRivalControl(IndustryRivalFirm f, AIStudio target, string buyer, bool hostile)
    {
        if (buyer == f.Parent || buyer != RivalShareController(target)) return;
        bool player = buyer == RivalPlayer;
        if (hostile) DipBreach(buyer,target.Name);
        CompetitorGovernanceControl(f,target,buyer,hostile);
        f.Parent = buyer;
        f.Move = "";
        bool flight = hostile && IndustryEndlessRuleEnabled("poison") && RivalDraw(MarketRivals.Seed, RivalQuarter, f.Name, 100) < 80;
        SettleAcquiredTalent(target, friendly: !hostile);
        if (flight)
        {
            foreach (var person in MarketRivals.Scientists.Where(s => s.Employer == f.Name)) person.Employer = "";
        }
        int integrated = player || flight ? 0 : IntegrateAcquiredResearchStaff(target, RivalStudio(buyer));
        int rights = TransferAcquiredTechnology(target, buyer);
        if (integrated > 0 || rights > 0 || f.Asset == "foundry" && f.DivestedLines.Count > 0)
            RecordCompetitorPuzzleAcquisition(buyer, f.Asset);
        RecordIndustryChronicleAcquisition(buyer, target.Name);
        RivalMilestone("deal/" + f.Name, player ? (flight ? "history.flight" : "history.deal") : "history.merge", player ? f.Name : buyer, f.Name);
    }

    private void IntegratePurchasedPatent()
    {
        if (MarketRivals.Assets.Add("patent")) IndustryTech.ProcessMaturity = Math.Min(100, IndustryTech.ProcessMaturity + 8);
    }
    private static double RealizedCompetitorOperatingCash(List<StudioCashVoucher> vouchers, int month)
    {
        double net = 0;
        for (int i = vouchers.Count - 1; i >= 0; i--) {
            var v = vouchers[i];
            if (v.Month <= month - 3) break;
            if (v.Kind is StudioCashKind.Payroll or StudioCashKind.Expense or StudioCashKind.Interest or StudioCashKind.Royalty or
                StudioCashKind.Contract or StudioCashKind.Sale or StudioCashKind.Port or StudioCashKind.PublishedSale or StudioCashKind.Hardware ||
                v.Kind == StudioCashKind.Investment && v.Amount < 0 && v.Source.StartsWith("production/",StringComparison.Ordinal)) net += v.Amount;
        }
        return net;
    }

    private void SettleRivalHoldings()
    {
        // Holdings can change at the exchange as well as through the industry desk.
        foreach (var firm in MarketRivals.Firms)
            if (RivalStudio(firm.Name) is { IsListed: true } issuer && issuer.SharesOutstanding > 0)
                ReconcileIndustryShareControl(firm, issuer);
        if (GameMonth % 3 != 0 || MarketRivals.PrivateDividendQuarter >= RivalQuarter) return;
        MarketRivals.PrivateDividendQuarter = RivalQuarter;
        foreach (var sub in _competitor.OperatingStudios) {
            if (sub.IsListed || sub.MarketRecord.Delisted || sub.LastQuarterProfit <= 0) continue;
            var f = MarketRivals.Firms.Find(r => r.Name == sub.Name);
            string parent = f?.Parent ?? "";
            var company = PopulationCompany(sub.Name);
            if (company?.InRestructuring == true || CourtFrozen(sub.Name)) continue;
            bool registered = sub.SharesOutstanding > 0 && sub.Shareholders.Count > 0;
            if (parent.Length == 0 && (!registered || company?.Funding == null)) continue;
            var owner = RivalStudio(parent);
            if (parent.Length > 0 && parent != RivalPlayer && owner == null) continue;
            double profit = sub.LastQuarterProfit;
            // An independent VC-backed issuer needs realized operating receipts. Its seed,
            // borrowing and equity trades never qualify as earnings for a distribution.
            if (parent.Length == 0) {
                if (sub.Audited) {
                    profit = Math.Min(profit,RealizedCompetitorOperatingCash(company.CashBook.Vouchers,GameMonth));
                } else profit = Math.Min(profit,CompetitorAI.RealizedPrivateTitleProfit(sub,GameMonth));
            }
            double available = CompetitorInvestmentCash(sub);
            double debt = sub.SeniorPayrollDue + (company == null ? 0 : Court.Companies.GetValueOrDefault(company.Id)?.BankPayoff ?? 0) +
                CourtLoans(sub.Name).Sum(l => l.Contract.KnightLoan) + CourtTradeDue(f?.Manufacturing);
            available = Math.Min(available,sub.Money - sub.EmployeeCount * 24000d - debt);
            float remittance = (float)Math.Min(available,profit * .20);
            if (remittance <= 0) continue;
            if (registered) {
                sub.PostCash(-remittance,StudioCashKind.Dividend,"share-register");
                foreach (var (holder,shares) in sub.Shareholders.OrderBy(h => h.Key,StringComparer.Ordinal)) {
                    double payment = remittance * ((double)shares / sub.SharesOutstanding);
                    if (holder == StudioShares.Player) _res.EarnMoney((float)payment,"stock",sub.Name,RivalPrefix + "income.subsidiary");
                    else if (RivalStudio(holder) is {} investor) investor.PostCash(payment,StudioCashKind.Dividend,sub.Name);
                    else CreditRegionalShareholder(holder,payment,dividend:true);
                }
            } else {
                sub.PostCash(-remittance,StudioCashKind.Dividend,parent);
                if (parent == RivalPlayer) _res.EarnMoney(remittance,"stock",sub.Name,RivalPrefix + "income.subsidiary");
                else owner.PostCash(remittance,StudioCashKind.Dividend,sub.Name);
            }
        }
    }

    private bool CanOpenRivalReview() => !UsesUnifiedPressureAntitrust && IndustryEndlessRuleEnabled("antitrust") &&
        RivalQuarter >= MarketRivals.ReviewAfter && MarketRivals.Complainant.Length == 0;

    private void PlanRivalReview()
    {
        RecordRivalReviewTrustSurvey();
        var state = MarketRivals;
        if (state.PendingReview != null || !CanOpenRivalReview()) return;
        bool highFee = state.Commission > RivalLimit("rival_store_fee", .30f) + .00001;
        double baseline = RivalLimit("rival_antitrust_share", .70f);
        double share = Industry.Hardware.LastMarketShare;
        if (share <= baseline - .10 && !highFee && Empire.Antitrust < .5) return;
        var ranked = state.Firms.Where(IndependentRival).OrderByDescending(f => f.MarketShare)
            .ThenBy(f => f.Name, StringComparer.Ordinal).ToArray();
        var lead = ranked.FirstOrDefault(f => RivalSpecies(f) == CompetitorSpecies.ECOSYSTEM_HEGEMON) ?? ranked.FirstOrDefault();
        if (lead == null) return;
        double trust = ObserveRivalReviewTrust(lead.Name);
        double neutral = IndustryCompetitorIntelligence.NeutralTrust;
        double threshold = baseline - .10 * Math.Clamp((neutral - trust) / neutral, 0, 1);
        if (share <= threshold && !highFee && Empire.Antitrust < .5) return;
        var coalition = ranked.Where(f => f != lead).Take(2).Prepend(lead).ToArray();
        double frontier = coalition.Max(f => f.Performance);
        state.PendingReview = new(GameMonth + 1, highFee, coalition.Select(f => new IndustryRivalReviewMember(f.Name,
            f == lead ? f.Performance : f.Performance + .25 * (frontier - f.Performance))).ToList());
    }

    private void ApplyRivalReview()
    {
        var state = MarketRivals;
        if (state.Complainant.Length > 0 && (!IndustryEndlessRuleEnabled("antitrust") ||
            FindRivalFirm(state.Complainant) is not {} previous || !IndependentRival(previous))) {
            state.Complainant = "";
            state.Coalition.Clear();
        }
        if (state.PendingReview is not {} order || order.DueMonth > GameMonth) return;
        state.PendingReview = null;
        if (order.DueMonth != GameMonth || !CanOpenRivalReview() ||
            FindRivalFirm(order.Members[0].Company) is not {} lead || !IndependentRival(lead)) return;
        var members = new List<string> { lead.Name };
        foreach (var planned in order.Members.Skip(1)) {
            if (FindRivalFirm(planned.Company) is not {} member || !IndependentRival(member)) continue;
            members.Add(member.Name);
            member.Performance = Math.Max(member.Performance, planned.TargetPerformance);
            RivalReport(RivalQuarter, member.Name, "patent", "alliance", RivalQuarter);
        }
        ActivateRivalReview(members, order.HighFee);
    }

    private void ActivateRivalReview(List<string> members, bool highFee = false)
    {
        MarketRivals.Complainant = members[0];
        MarketRivals.Coalition = members;
        RivalMilestone("review/" + RivalQuarter, highFee ? "history.fee" : "history.review", members[0]);
    }
    private bool ResolveRivalReview(string remedy)
    {
        var state = MarketRivals;
        if (state.Complainant.Length == 0 || !IndustryEndlessRuleEnabled("antitrust")) return false;
        string complainant = state.Complainant;
        switch (remedy)
        {
            case "license":
                foreach (var f in state.Firms.Where(IndependentRival)) f.Performance += .5 * Math.Max(0, Industry.Hardware.PeakPerformance - f.Performance);
                break;
            case "access": Industry.Commerce.Fee = Math.Min(25, Industry.Commerce.Fee); Industry.Commerce.Platform = "open"; break;
            case "split":
                if (!DivestRivalBusiness(complainant)) return false;
                Industry.Commerce.Platform = "open";
                break;
            default: return false;
        }
        state.Remedy = remedy;
        state.ReviewAfter = RivalQuarter + 12;
        state.Complainant = "";
        Empire.Antitrust = Math.Max(0, Empire.Antitrust - .35);
        ResolveInboxItem(InboxEventKind.AntitrustOpened, "baseline:review/" + complainant);
        RecordInboxItem(InboxEventKind.AntitrustClosed, "baseline:review/" + complainant, complainant);
        RivalMilestone("remedy/" + RivalQuarter, "history." + remedy, complainant);
        return true;
    }

    private string RivalScientistName(int seat, int generation)
    {
        using var rng = new Godot.RandomNumberGenerator { Seed = (ulong)RivalDraw(MarketRivals.Seed, generation, "scientist/" + seat, int.MaxValue) + 1 };
        return EmployeeManager.GeneratePersonName(rng);
    }
    private void TickRivalTalent(int q)
    {
        var state = MarketRivals;
        int capacity = Math.Clamp(10 + Empire.Divisions.Sum(d => d.Staff) / 10000, 10, 30);
        var firms = state.Firms.Where(IndependentRival).ToArray();
        while (state.Scientists.Count < capacity)
        {
            int i = state.Scientists.Count;
            state.Scientists.Add(new() { Name = RivalScientistName(i, 0), Employer = firms.Length == 0 || i % 4 == 3 ? "" : firms[i % firms.Length].Name,
                Start = q - RivalDraw(state.Seed, i, "career", 96), Career = 120 + RivalDraw(state.Seed, i, "retire", 21) });
        }
        foreach (var s in state.Scientists)
        {
            if (s.Employer == RivalPlayer && !_empMgr.Employees.Any(e => e.Id == s.EmployeeId)) { s.DepartedEmployeeId = s.EmployeeId; s.Employer = ""; s.EmployeeId = 0; }
            if (s.Employer.Length > 0 && s.Employer != RivalPlayer && RivalStudio(s.Employer) == null) s.Employer = "";
            if (s.VacancyUntil > 0)
            {
                if (q < s.VacancyUntil) continue;
                s.VacancyUntil = 0;
                s.Name = RivalScientistName(state.Scientists.IndexOf(s), s.Generation + 1);
                s.Start = q;
                s.Generation++;
                s.Mentor = false;
                s.Career = 120 + RivalDraw(state.Seed, q, "scientist/" + state.Scientists.IndexOf(s) + "/" + s.Generation, 21);
                continue;
            }
            if (!IndustryEndlessRuleEnabled("retirement")) continue;
            if (q >= s.Start + s.Career - 20 && !s.Mentor)
            {
                s.Mentor = true;
                if (s.Employer == RivalPlayer && _empMgr.Employees.Find(e => e.Id == s.EmployeeId) is { } mentor)
                {
                    RivalMilestone("mentor/" + s.Name + q, "history.mentor", s.Name);
                }
            }
            if (q >= s.Start + s.Career)
            {
                if (s.Employer == RivalPlayer && _empMgr.Employees.Find(e => e.Id == s.EmployeeId) is { } mentor) mentor.IsChiefArchitect = false;
                if (s.Employer != RivalPlayer && RivalStudio(s.Employer) is {} retiring) {
                    string contract = "scientist/" + s.Name;
                    if (Recruitment.Roster(s.Employer).FirstOrDefault(p => p.Contract == contract) is {} incumbent) {
                        Recruitment.TakeIncumbent(s.Employer, incumbent.Id);
                        RemoveDepartedMarketProfile(retiring, incumbent);
                    }
                    retiring.ReleaseScientist(s.Name);
                }
                if (s.MarketPersonId > 0) Recruitment.DropApplicant(s.MarketPersonId);
                s.MarketPersonId = 0;
                s.FoundrySpecialist = false; s.DepartedEmployeeId = 0;
                s.Employer = ""; s.EmployeeId = 0; s.VacancyUntil = q + (state.PriorityHires > 0 ? 1 : 4);
            }
        }
        // Appointments are public 2–4 quarters ahead. The candidate can be hired in the meantime.
        foreach (var s in state.Scientists.Where(s => s.AppointmentDue >= 0 && s.AppointmentDue <= q))
        {
            float fee = ScientistSigningFee(false, false); // The priority seats were purchased by the player.
            var hire = PrepareIndustryScientistHire(s, "");
            hire.IsChiefArchitect = true;
            hire.EnsureCareerAge(GameMonth);
            if (s.Employer.Length == 0 && s.VacancyUntil == 0 && !s.Mentor && !hire.IsRetirementDue(GameMonth) &&
                RivalStudio(s.Recruiter) is { IsOperating: true } hiring && TryBookStudioHire(hiring, 1, fee, hiring.QuotedSalary(hire.Salary, IndustryDepartment.Research)))
            {
                hiring.PostCash(-fee, StudioCashKind.Payroll, "scientist-signing");
                string contract = "scientist/" + s.Name;
                hiring.SignStaff(contract, hire.Salary, IndustryDepartment.Research);
                if (Recruitment.FindApplicant(s.MarketPersonId) != null)
                    Recruitment.EmployApplicant(hiring.Name, s.MarketPersonId, GameMonth, contract);
                s.MarketPersonId = 0;
                s.Employer = hiring.Name;
                SettleRivalProcessAppointment(s.DepartedEmployeeId, hiring);
                s.DepartedEmployeeId = 0;
            }
            ObserveLeadershipAppointment(s.Recruiter, q, s.Employer == s.Recruiter);
            s.Recruiter = "";
            s.AppointmentDue = -1;
        }
    }
    private static float ScientistSigningFee(bool employed, bool priority) => employed ? 180000 : priority ? 35000 : 75000;
    private float ScientistOffer(IndustryRivalScientist s) => ScientistSigningFee(s.Employer.Length > 0, MarketRivals.PriorityHires > 0);
    private static Employee ScientistEmployee(IndustryRivalScientist s)
    {
        var hire = new Employee { Name = s.Name, IsChiefArchitect = true, IsHardwareEngineer = true, TalentRank = 4,
            Salary = s.Employer.Length > 0 ? 21000 : 16000, BirthMonth = s.Start * 3 - 24 * 12 };
        hire.SetSkill(SkillType.Program, 9);
        return hire;
    }
    private bool AvailableScientist(IndustryRivalScientist s) => s.VacancyUntil == 0 && !s.Mentor && s.Employer != RivalPlayer &&
        (s.Employer.Length == 0 || (!PoolBarsDirectedSolicitation(TalentMarket.Player, s.Employer) && RivalStudio(s.Employer) is { } employer && (employer.LastQuarterProfit < 0 ||
            MarketRivals.Firms.Any(f => f.Name == s.Employer && (f.Stage > 0 || f.Move is "fab" or "generation" or "research")))));
    private bool HireRivalScientist(IndustryRivalScientist s) => AvailableScientist(s) && SignIndustryScientist(s, ScientistOffer(s));
    private bool CanHireIndustryFrontierScientist(string studio) => IndustryCanRecruitChief && _roomMgr.FreeWorkstations > 0 &&
        !PoolBarsDirectedSolicitation(TalentMarket.Player, studio) && RivalStudio(studio) is { EmployeeCount: >= 2 } && MarketRivals.Scientists.Any(s => s.Employer == studio && !s.Mentor && s.VacancyUntil == 0);

    internal bool HireIndustryFrontierScientist(string studio, float signingFee)
    {
        var candidate = MarketRivals.Scientists.FirstOrDefault(s => s.Employer == studio && !s.Mentor && s.VacancyUntil == 0);
        return candidate != null && RivalStudio(studio) is { EmployeeCount: >= 2 } && SignIndustryScientist(candidate, signingFee);
    }
    private bool SignIndustryScientist(IndustryRivalScientist s, float signingFee)
    {
        if (!IndustryCanRecruitChief || !MarketRivals.Scientists.Contains(s) || s.Employer == RivalPlayer || s.VacancyUntil > 0 || s.Mentor ||
            !float.IsFinite(signingFee) || signingFee <= 0 || _res.Money - StudioDue < signingFee) return false;
        string former = s.Employer;
        if (former.Length > 0 && (PoolBarsDirectedSolicitation(TalentMarket.Player, former) || RivalStudio(former) is not { IsOperating: true, EmployeeCount: >= 2 } source ||
            !LegacyTalentTransferAllowed(source, "scientist/" + s.Name))) return false;
        var hire = PrepareIndustryScientistHire(s, former);
        hire.IsChiefArchitect = true;
        if (_empMgr.HireAtPrice(hire, signingFee) != EmployeeManager.DrawStatus.Ready) return false;
        if (former.Length == 0) {
            if (s.MarketPersonId > 0) Recruitment.DropApplicant(s.MarketPersonId);
            MarketRivals.PriorityHires = Math.Max(0, MarketRivals.PriorityHires - 1);
        }
        s.MarketPersonId = 0;
        s.DepartedEmployeeId = 0;
        s.FoundrySpecialist |= MarketRivals.Firms.Any(f => f.Name == former && f.Asset == "foundry");
        if (former.Length>0) DipBreach(RivalPlayer,former);
        s.Employer = RivalPlayer; s.EmployeeId = hire.Id; s.AppointmentDue = -1; s.Recruiter = "";
        if (former.Length > 0) SettleIndustryScientistDeparture(former, s, hire);
        if (MarketRivals.Firms.Find(f => f.Name == former) is { } f)
        {
            f.InsiderUntil = RivalQuarter + 4;
            var desk = Industry.Competitors.Firms.Find(d => d.Name == former);
            if (desk?.Project is {} project)
            {
                desk.Project = project with { Due = project.Due + 3 };
                f.Due = desk.Project.Due / 3;
            }
            else if (f.Move.Length > 0) f.Due++;
            RivalReport(RivalQuarter, former, "insider", f.Move, f.Due);
            RivalMilestone("hire/" + s.Name + GameMonth, "history.hire", s.Name, former);
        }
        return true;
    }
    private bool SponsorIndustryResearch()
    {
        if (MarketRivals.DonationYear == IndustryYear || MarketRivals.PriorityHires >= 2 || _res.Money - StudioDue < 65000 ||
            !_res.SpendMoney(65000, "research", null, RivalPrefix + "expense.donation")) return false;
        MarketRivals.DonationYear = IndustryYear;
        MarketRivals.PriorityHires++;
        foreach (var s in MarketRivals.Scientists.Where(s => s.VacancyUntil > RivalQuarter + 1)) s.VacancyUntil = RivalQuarter + 1;
        return true;
    }
}

public partial class CompetitorAI
{
    // Specialist issuers have a delivery register without a full T1 cash journal.
    internal static double RealizedPrivateTitleProfit(AIStudio studio, int month)
    {
        double receipts = studio.DelistedNet(month - 3, month) + studio.Releases.Sum(r => StudioGameReceipts(r,month - 3,month));
        double deliveredBasis = studio.Releases.Where(r => r.ReleaseMonth > month - 3 && r.ReleaseMonth <= month).Sum(r => r.ProductionCost ?? 0);
        deliveredBasis += studio.DelistedSales.Values.Where(r => r.Month > month - 3 && r.Month <= month).Sum(r => r.ProductionCost ?? 0);
        return receipts - Math.Max(deliveredBasis,studio.LastQuarterExpense);
    }
}
