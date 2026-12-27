using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private int TalentAiLevel => (int)GlobalSettings.AiDecisionDifficulty;
    private bool CanPoachTalent(Employee e) => e.CanLeaveVoluntarily && !e.IsRetirementDue(GameMonth) &&
        !e.RaiseProtectionActive(GameMonth) && !e.ConsideringOffer && (e.PendingRaise == null || e.Hr.ReviewSince >= 0);

    private bool HasPoachingDemand(AIStudio bidder) => bidder is { IsOperating: true, IsAcquired: false, EmployeeCount: > 0 } &&
        (!HasIndustryCampaign || !CourtFrozen(bidder.Name)) &&
        (_competitor.UpcomingReleases.Any(r => r.studio == bidder && r.monthsUntil > 0) ||
            bidder.Releases.Any(r => r.Sales > 0 && GameMonth - r.ReleaseMonth is >= 0 and < 12));

    internal void RunTalentAiPoaching()
    {
        if (_gameOver || GameMonth < 4 || !ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem)) return;
        var rng = IndustryReplay.For("talent-ai-poaching");
        double chance = TalentHrRules.AiPoachingChance(TalentAiLevel);
        if (chance <= 0) return;
        foreach (var bidder in _competitor.OperatingStudios.Where(s => s.Money > 50000 && HasPoachingDemand(s))
                     .OrderBy(s => s.Name, StringComparer.Ordinal))
        {
            if (rng.NextDouble() >= chance) continue;
            TryIssueTalentPoachingOffer(bidder, rng.Next, 0);
        }
    }

    private bool TryIssueTalentPoachingOffer(AIStudio bidder, Func<int, int> draw, int countdownOffset)
    {
        if (GameMonth < 4 || !HasPoachingDemand(bidder)) return false;
        var lead = ReadTalentPoachingLeads(_empMgr.Employees.Where(CanPoachTalent), bidder.Name, GameMonth).FirstOrDefault();
        if (lead.Person == null) return false;
        int market = MarketWage(HeadhunterPlayerCandidate(lead.Person), StudioOfficeRegion(bidder) ?? HomeRegion);
        float salary = (float)MaxTalentPoachingQuote(market, TalentAiLevel);
        return SubmitIncomingTalentPoaching(bidder, lead.Person, salary, market, draw, countdownOffset, lead.ReferenceWage, lead.OutreachFee);
    }

    private bool SubmitIncomingTalentPoaching(AIStudio bidder, Employee target, float salary, float market,
        Func<int, int> draw, int countdownOffset, int referenceWage = 0, int outreachFee = 0)
    {
        if (!HasPoachingDemand(bidder) || !CanPoachTalent(target) ||
            PoolBarsDirectedSolicitation(bidder.Name, TalentMarket.Player)) return false;
        float deposit = (float)TalentHrRules.Deposit(salary);
        if (!float.IsFinite(salary) || market <= 0 || salary <= target.Salary ||
            (double)bidder.Wallet.Available < deposit + TalentCompetitionPenalty(target, bidder.Name) + TalentMarket.SuccessFee(referenceWage) + outreachFee) return false;
        if (outreachFee > 0 && !PayRivalMarketFee(bidder, outreachFee)) return false;
        bidder.PostCash(-deposit, StudioCashKind.Payroll, "signing-deposit");
        if (target.PendingRaise is {} old && !old.Reasons.HasFlag(PayReason.Training)) target.PendingRaise = null;
        target.ConsideringOffer = true;
        target.OfferAmount = salary;
        target.OfferCountdown = 1 + draw(4) + countdownOffset;
        target.TargetCompanyName = bidder.Name;
        target.Hr.OutsideMarketWage = market;
        target.Hr.OutsideSearchWage = referenceWage;
        RecordInboxItem(InboxEventKind.TalentPoaching, target.Id.ToString(), target.DisplayName);
        // A headhunter offer must be actionable even if a normal pay-review cooldown is active.
        if (countdownOffset == 1 && target.PendingRaise == null)
            QueueStaffSalaryQuote(target, GameMonth, PayReason.Rival, bidder.Name, salary);
        else OfferStaffRetention(target, PayReason.Rival, bidder.Name, salary);
        return true;
    }

    private bool WinsTalentPoaching(Employee staff, float offer)
    {
        float market = staff.Hr.OutsideMarketWage > 0 ? staff.Hr.OutsideMarketWage : StaffMarketPay(staff);
        if (market <= 0) return false;
        var buyer = TalentStudio(staff.TargetCompanyName);
        if (!HasIndustryCampaign || buyer == null) return IndustryReplay.For("talent-poaching-outcome").NextDouble() <
            TalentHrRules.PoachingChance(offer, market, staff.DepartureIntent, staff.RaiseProtectionActive(GameMonth));
        var domain = AutomationTalentDomain(staff);
        double baseline = TalentHrRules.PoachingChance(offer, market, staff.DepartureIntent, staff.RaiseProtectionActive(GameMonth));
        double chance = CareerMobility.MoveChance(offer, staff.Salary, baseline,
            CareerEmployerOpportunity(buyer, domain) - CareerEmployerOpportunity(null, domain),
            PlayerCareer(staff).Knowledge, CareerMobility.RelocationPremium(TalentWorkRegion(staff), StudioOfficeRegion(buyer), staff.Talent.Rank));
        return IndustryReplay.For("talent-poaching-outcome").NextDouble() < chance;
    }

    internal bool TrySubmitTalentPoaching(string company, long personId, float offer) =>
        TrySubmitTalentPoaching(company, personId, offer, null, PlayerTalentSearchWage(personId));

    private bool TrySubmitTalentPoaching(string company, long personId, float offer, AIStudio buyer, int referenceWage, bool automatic = false)
    {
        if (!HasIndustryCampaign || _gameOver || !ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem) ||
            !float.IsFinite(offer) || offer is <= 0 or >= int.MaxValue ||
            buyer != null && (!buyer.IsOperating || buyer.IsAcquired || buyer.Name == company ||
                CourtFrozen(CompetitorCompanyId(buyer.Name)))) return false;
        int level = TalentAiLevel;
        int salary = (int)Math.Floor(offer);
        string area = buyer == null ? null : StudioOfficeRegion(buyer);
        if (company == TalentMarket.Player) {
            if (buyer == null || _empMgr.Employees.FirstOrDefault(e => -(long)e.Id == personId) is not {} staff ||
                !CanPoachTalent(staff) || staff.PendingRaise?.Reasons.HasFlag(PayReason.Training) == true) return false;
            int marketPay = MarketWage(HeadhunterPlayerCandidate(staff), area);
            if (salary > MaxTalentPoachingQuote(marketPay, level)) return false;
            // TalentMarket closes before the personnel phase. Offset today's decrement.
            return SubmitIncomingTalentPoaching(buyer, staff, salary, marketPay,
                IndustryReplay.For("talent-headhunter-poaching").Next, 1, referenceWage);
        }
        var quote = QuoteTalentedTransfer(company, personId, offer, buyer, referenceWage);
        if (!quote.Available) return false;
        float upfront = (float)(quote.Deposit + quote.OutreachFee);
        bool paid = buyer != null ? PayRivalMarketFee(buyer, (int)quote.Deposit + quote.OutreachFee) : automatic
            ? Automation.B11TrySpendHiring(GameMonth, upfront, () => _res.SpendMoney(upfront, "salary"))
            : _res.SpendMoney(upfront, "salary");
        if (!paid) return false;
        int due = GameMonth + 1 + IndustryReplay.For(buyer == null ? "talent-player-poaching" : "talent-headhunter-poaching").Next(4);
        TalentHr.RivalOffers.Add(new(company, personId, due, salary, quote.MarketWage) {
            Buyer = buyer?.Name, SearchReferenceWage = referenceWage, FeeTermsRecorded = true, Automatic = automatic,
            ReleaseFeeCap = quote.ReleaseFee
        });
        return true;
    }

    private static double MaxTalentPoachingQuote(int market, int level) => Math.Floor(market * (1 + TalentHrRules.OfferPremium(level)) + .001);

    private void SettleTalentRivalOffers()
    {
        if (!HasIndustryCampaign) return;
        var rng = IndustryReplay.For("talent-player-poaching-result");
        foreach (var offer in TalentHr.RivalOffers.Where(o => o.Due <= GameMonth).OrderBy(o => o.Person).ToArray())
        {
            TalentHr.RivalOffers.Remove(offer);
            bool automatic = IsAutomaticTalentOffer(offer);
            if (Recruitment.Roster(offer.Company).FirstOrDefault(p => p.Id == offer.Person) is not { } target) {
                if (automatic) Automation.Poaching.Remove(offer.Person);
                continue;
            }
            AIStudio buyer = offer.Buyer == null ? null : TalentStudio(offer.Buyer);
            if (offer.Buyer != null && (buyer is not { IsAcquired: false } || CourtFrozen(CompetitorCompanyId(buyer.Name)))) continue;
            double baseline = TalentHrRules.PoachingChance(offer.Salary, offer.MarketPay, 100 - target.Satisfaction,
                GameMonth < target.RaiseProtectedUntil);
            double chance = CareerMobility.MoveChance(offer.Salary, target.Salary, baseline,
                CareerEmployerOpportunity(buyer, target.Domain) - CareerEmployerOpportunity(TalentStudio(offer.Company), target.Domain),
                target.Career?.Knowledge ?? 0, CareerMobility.RelocationPremium(CareerApplicantRegion(target),
                    buyer == null ? HomeRegion : StudioOfficeRegion(buyer), target.Rank));
            bool accepted = chance > 0 && rng.NextDouble() < chance;
            bool budgetBlocked = automatic && accepted && B11PoachingBudgetBlocked(offer, target);
            bool won = accepted && !budgetBlocked && TryTransferRivalTalent(offer.Company, offer.Person, offer.Salary, buyer,
                    offer.FeeTermsRecorded || buyer != null ? offer.SearchReferenceWage : automatic ? 0 : PlayerTalentSearchWage(offer.Person),
                    automatic, offer.FeeTermsRecorded ? offer.ReleaseFeeCap : automatic ? 0 : int.MaxValue);
            if (buyer != null) continue;
            if (won && TalentAiLevel >= 4 &&
                RivalStudio(offer.Company) is { IsOperating: true, IsAcquired: false, Money: > 50000 } bidder)
            {
                var response = IndustryReplay.For("talent-automation-counteroffer");
                if (TryIssueTalentPoachingOffer(bidder, response.Next, 1) && automatic)
                    RecordAutomationPoachingResponse(offer.Person, offer.Company);
            }
            if (automatic) Automation.Poaching.Remove(offer.Person);
            RecordInboxItem(InboxEventKind.TalentPoaching, offer.Person.ToString(), target.Name,
                "outgoing/" + GameMonth, requiresDecision: false);
            QueueStudioReport("talent", won ? "poached" : "poach_failed", GameMonth, offer.Person.ToString(),
                Loc.Tr(budgetBlocked ? "r2.b11.poaching_budget" : won ? "talent_hr.poached" : "talent_hr.poach_failed"), target.Name, won ? DeskTeal : DeskGold);
        }
    }

    internal void CreditTalentMarketHire(string former, Employee hire, string buyer = RivalPlayer, long personId = 0)
    {
        if (!HasIndustryCampaign || string.IsNullOrWhiteSpace(former) || buyer == former) return;
        SettlePoachingResearch(former is "player" or RivalPlayer ? PlayerTechCompany : RivalTechCompany(former),
            buyer == RivalPlayer ? PlayerTechCompany : RivalTechCompany(buyer), hire,
            personId is > 0 and <= 999_999_999 ? (int)personId + 1_000_000_000 : null);
    }
}