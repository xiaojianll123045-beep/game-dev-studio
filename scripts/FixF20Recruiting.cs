using System;
using System.Collections.Generic;
using System.Linq;

internal static class FixF20Recruiting
{
    internal static double Commitment(double deposit, double offer, int market, int successFee, int releaseFee = 0) =>
        deposit + Math.Max(0, offer - market) + successFee + releaseFee;
}

public partial class GameManager
{
    private int PlayerTalentSearchWage(long personId) => Recruitment.Searches
        .Where(s => s.Company == TalentMarket.Player && s.Results?.Contains(personId) == true)
        .OrderBy(s => s.Id).Select(s => s.ReferenceWage).FirstOrDefault();

    private bool IsAutomaticTalentOffer(TalentRivalOffer offer) => offer.Buyer == null && (offer.Automatic ||
        !offer.FeeTermsRecorded && Automation.Poaching.GetValueOrDefault(offer.Person) == offer.Company);

    private IEnumerable<TalentRivalOffer> InFlightAutomaticTalentOffers() => TalentHr.RivalOffers
        .Where(o => IsAutomaticTalentOffer(o) && Recruitment.Roster(o.Company).Any(p => p.Id == o.Person));

    internal readonly record struct TalentPoachingPreview(int MarketWage, int MaximumWage, double Deposit,
        int SuccessFee, int ReleaseFee, int OutreachFee, double Commitment, string Reason)
    {
        internal bool Available => Reason == null;
    }

    internal TalentPoachingPreview PreviewTalentPoaching(string company, long personId, float offer) =>
        QuoteTalentedTransfer(company, personId, offer, null, PlayerTalentSearchWage(personId));

    private TalentPoachingPreview QuoteTalentedTransfer(string company, long personId, float offer, AIStudio buyer, int referenceWage)
    {
        if (!HasIndustryCampaign || _gameOver || (buyer == null && ModDecisionReadOnly) ||
            !ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem) || TalentHr.RivalOffers.Any(o => o.Person == personId) ||
            RivalStudio(company) is not { IsOperating: true, IsAcquired: false } seller ||
            Recruitment.Roster(company).FirstOrDefault(p => p.Id == personId) is not {} person || !HasMarketSeat(seller, person))
            return new(0, 0, 0, 0, 0, 0, 0, Loc.Tr("recruitment.insufficient"));

        if (PoolBarsDirectedSolicitation(buyer?.Name ?? TalentMarket.Player, company))
            return new(0, 0, 0, 0, 0, 0, 0, Loc.Tr("r2.b11.poaching_block"));
        string area = buyer == null ? HomeRegion : StudioOfficeRegion(buyer) ?? HomeRegion;
        int market = MarketWage(person, area);
        int max = (int)Math.Min(int.MaxValue, MaxTalentPoachingQuote(market, TalentAiLevel));
        int salary = float.IsFinite(offer) && offer > 0 && offer < int.MaxValue ? (int)Math.Floor(offer) : 0;
        double deposit = buyer == null ? (float)TalentHrRules.Deposit(salary) : Math.Ceiling(TalentHrRules.Deposit(salary));
        int successFee = TalentMarket.SuccessFee(referenceWage);
        int outreachFee = referenceWage > 0 ? 0 : TalentMarket.PostingFee;
        int releaseFee = TalentReleaseFee(person, company, buyer?.Name ?? TalentMarket.Player);
        string reason = salary <= person.Salary || salary > max ? Loc.Tr("recruitment.insufficient") :
            (buyer == null ? (double)_res.Money : (double)buyer.Wallet.Available) < deposit + successFee + releaseFee + outreachFee
                ? Loc.Tr("ui.insufficient_funds") : null;
        return new(market, max, deposit, successFee, releaseFee, outreachFee,
            FixF20Recruiting.Commitment(deposit + outreachFee, salary, market, successFee, releaseFee), reason);
    }
}
