using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record CompetitorCoalitionOrder(int Target, int[] Complaints, int[] Victims)
{
    public int? ResearchSponsor { get; init; }
    public bool EndResearchAlliance { get; init; }
}
public sealed record CompetitorSubstitutionOrder(int Buyer, int Supplier, int ResearchQuarters);
public sealed record CompetitorKnightOrder(int LenderId, double Principal, double BidPrice);
public sealed record CompetitorRivalKnightOrder(int SignedMonth, int AcquirerId, int TargetId,
    int BidSignedMonth, double Bid, int LenderId, double Principal);
public sealed record CompetitorSuitTerms(bool Counter, double Probability, double Damages, double Bond)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? FilingFee { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TechnologyPatentClaim TechnologyClaim { get; init; }
}
public sealed record CompetitorSuitOrder(int Plaintiff, int Defendant, bool Freeze)
{
    public CompetitorSuitTerms Terms { get; init; }
}
public sealed record CompetitorDiplomacyOrders(int SignedMonth, List<CompetitorCoalitionOrder> Coalitions,
    List<CompetitorSuitOrder> Suits, bool Defend)
{
    public string Bidder { get; init; }
    public int BidUntil { get; init; } = -1;
    public CompetitorKnightOrder Knight { get; init; }
    public CompetitorSubstitutionOrder[] Substitutions { get; init; } = Array.Empty<CompetitorSubstitutionOrder>();
}

public partial class IndustryCampaignData
{
    public int DiplomacyDecisionQuarter { get; set; } = -1;
    public CompetitorDiplomacyOrders DiplomacyOrders { get; set; }
    public List<CompetitorRivalKnightOrder> RivalKnightOrders { get; set; }
}

public partial class GameManager
{
    private void PlanIndustryDiplomacyOrders()
    {
        if (!HasIndustryCampaign || _competitor == null) return;
        var time = new DiplomacyDecisionTime(GameMonth, RivalQuarter, KernelPhase != null);
        Industry.RivalKnightOrders = CaptureIndustryRivalKnights(time.Month);
        if (Industry.DiplomacyOrders?.SignedMonth == time.Month ||
            !time.Staggered && Industry.DiplomacyDecisionQuarter >= time.Quarter) return;
        if (Industry.DiplomacyOrders != null) throw new InvalidOperationException("Unsettled diplomatic decisions");
        PlanTechnologyPatentFilings();
        PlanAiPatentAssignments();
        var coalitions = CaptureDiplomacyCoalitions(time);
        var suits = CaptureDiplomacySuits(time);
        var (knight, bidder, until) = time.Reviews(0) ? CaptureIndustryPlayerKnight(time.Month) : default;
        var substitutions = CaptureDiplomacySubstitutions(time);
        Industry.DiplomacyDecisionQuarter = time.Quarter;
        if (coalitions.Count > 0 || suits.Count > 0 || knight != null || substitutions.Length > 0)
            Industry.DiplomacyOrders = new(time.Month, coalitions, suits, knight != null) {
                Bidder = bidder,
                BidUntil = knight == null ? -1 : until,
                Knight = knight,
                Substitutions = substitutions
            };
    }

    private void ExecuteDiplomacySubstitution(CompetitorSubstitutionOrder order)
    {
        if (!CanExecuteDiplomacyOrder(order.Buyer) || !CanExecuteDiplomacyOrder(order.Supplier) ||
            Diplomacy.Company(order.Buyer) is not {} buyer || Diplomacy.PairById(order.Buyer,order.Supplier) is not {} pair) return;
        var side = order.Buyer < order.Supplier ? pair.LowerBuys : pair.UpperBuys;
        if (side.Replaced || side.ResearchDue != 0 || side.Pain < DipRule("substitutionThreshold")) return;
        side.ResearchDue = order.ResearchQuarters;
        Industry.Intelligence.Record(buyer.Id,new("jobs","substitute",GameMonth,GameMonth,Feature:"engineering"));
        RecordCompetitorRecruitment(buyer.Name,"supplier-replacement");
        Empire.Note(GameMonth,EmpireSeverity.Brief,"substitute_hiring",buyer.Name);
        // A quarter that has yet to close will post the first tranche during that close.
        if ((GameMonth % 3 != 0 || Diplomacy.Quarter >= RivalQuarter) && DipExpense(buyer.Name,(float)DipRule("researchQuarterCost")))
            side.FundedQuarters++;
    }

    private bool TryExecuteIndustryRivalKnightOrder(string acquirer, string target, IndustryCompetitorProject bid)
    {
        if (bid is not { Hostile: true } || Industry.RivalKnightOrders is not { Count: > 0 } orders) return false;
        int acquirerId = CompetitorCompanyId(acquirer);
        int targetId = CompetitorCompanyId(target);
        int index = orders.FindIndex(order => order.SignedMonth == GameMonth - 1 && order.AcquirerId == acquirerId &&
            order.TargetId == targetId && order.BidSignedMonth == bid.SignedMonth && order.Bid == bid.Bid);
        if (index < 0) return false;
        var signed = orders[index];
        orders.RemoveAt(index);
        return CanExecuteDiplomacyOrder(signed.LenderId) && Diplomacy.Company(signed.LenderId) is {} lender &&
            FundDipKnight(lender.Name, target, signed.Principal) > 0;
    }

    private bool ExecuteIndustryKnightOrder(CompetitorDiplomacyOrders orders)
    {
        // Older queued defenses carry no signed lender or principal and simply expire.
        if (!orders.Defend || orders.Knight is not {} knight || !_devMgr.IsListed || orders.BidUntil < GameMonth ||
            orders.BidUntil != Empire.BidUntil || string.IsNullOrEmpty(orders.Bidder) || orders.Bidder != Empire.Bidder ||
            knight.BidPrice != Empire.BidPrice || !CanExecuteDiplomacyOrder(knight.LenderId) ||
            Diplomacy.Company(knight.LenderId) is not {} lender || lender.Name == orders.Bidder) return false;
        return Empire.DefendWithKnight(GameMonth, () => FundDipKnight(lender.Name, RivalPlayer, knight.Principal));
    }

    private HashSet<int> ActiveDiplomacyMajors()
    {
        var majors = new HashSet<int>(Industry.Population.Active.Where(c => CanExecuteDiplomacyOrder(c.Id)).Select(c => c.Id));
        majors.Add(0);
        return majors;
    }

    private bool CanExecuteDiplomacyOrder(int id) => id == 0 || PopulationById(id) is { InRestructuring: false } company &&
        RivalStudio(company.Name) is { IsOperating: true } studio && !ControlsCorporateStudio(studio) && !CourtFrozen(id);

    private void ApplyIndustryDiplomacyOrders(bool directFixture = false)
    {
        var orders = Industry.DiplomacyOrders;
        if (orders == null || !directFixture && orders.SignedMonth >= GameMonth) return;
        Industry.DiplomacyOrders = null;
        if (orders.SignedMonth < GameMonth - 1) return;
        foreach (var order in orders.Coalitions) {
            if (!CanExecuteDiplomacyOrder(order.Target)) continue;
            // Preserve the signatories selected at close. Opening checks cover identity, eligibility and payment.
            var complaints = order.Complaints.Where(CanExecuteDiplomacyOrder).Distinct().ToArray();
            var victims = order.Victims.Where(CanExecuteDiplomacyOrder).ToArray();
            if (complaints.Length >= 2 || victims.Length >= 2 || order.EndResearchAlliance)
                CloseDiplomacyCoalitions(order with { Complaints = complaints, Victims = victims });
        }
        foreach (var order in orders.Suits) {
            if (order.Terms == null || !CanExecuteDiplomacyOrder(order.Plaintiff) || !CanExecuteDiplomacyOrder(order.Defendant) ||
                Diplomacy.Company(order.Plaintiff) is not {} plaintiff || Diplomacy.Company(order.Defendant) is not {} defendant ||
                DipPair(plaintiff.Name,defendant.Name) is not {} pair || pair.CaseUntil > 0 || pair.NextSuitMonth > GameMonth ||
                BroadPatentStandstill(plaintiff.Name, defendant.Name)) continue;
            FileDiplomacySuit(plaintiff.Name, defendant.Name, order.Freeze, signed: order.Terms);
        }
        foreach (var order in orders.Substitutions) ExecuteDiplomacySubstitution(order);
        ExecuteIndustryKnightOrder(orders);
    }

    private static void ValidateIndustryDiplomacyOrders(IndustryCampaignData state)
    {
        if (state.DiplomacyDecisionQuarter < -1 || state.DiplomacyDecisionQuarter > state.LastMonth / 3)
            throw new JsonException("Invalid diplomacy decision quarter");
        if (state.RivalKnightOrders is {} rivalOrders && (rivalOrders.Any(o => o == null || o.SignedMonth != state.LastMonth ||
            o.AcquirerId <= 0 || o.TargetId <= 0 || o.LenderId <= 0 || o.AcquirerId == o.TargetId || o.AcquirerId == o.LenderId ||
            o.TargetId == o.LenderId || o.BidSignedMonth < 0 || o.BidSignedMonth > o.SignedMonth ||
            !double.IsFinite(o.Principal) || o.Principal < 40000 || !double.IsFinite(o.Bid) || o.Bid <= 0) ||
            rivalOrders.Select(o => (o.AcquirerId, o.TargetId, o.BidSignedMonth)).Distinct().Count() != rivalOrders.Count))
            throw new JsonException("Invalid queued competitor acquisition defense");
        if (state.InitiatedResearchAlliances == null || state.InitiatedResearchAlliances.Any(id => id <= 0))
            throw new JsonException("Invalid competitor alliance history");
        if (state.DiplomacyOrders is not {} orders) return;
        if (orders.SignedMonth != state.LastMonth || orders.Coalitions == null || orders.Suits == null || orders.Substitutions == null ||
            orders.Substitutions.Any(o => o == null || o.Buyer < 0 || o.Supplier < 0 || o.Buyer == o.Supplier ||
                o.ResearchQuarters < DipRule("researchQuartersMin") || o.ResearchQuarters > DipRule("researchQuartersMax")) ||
            orders.Substitutions.DistinctBy(o => (o.Buyer,o.Supplier)).Count() != orders.Substitutions.Length ||
            orders.Coalitions.Any(o => o == null || o.Target < 0 || o.Victims == null || o.Complaints == null ||
                o.Victims.Any(id => id < 0 || id == o.Target) || o.Complaints.Any(id => id < 0 || id == o.Target) ||
                o.Victims.Distinct().Count() != o.Victims.Length || o.Complaints.Distinct().Count() != o.Complaints.Length ||
                o.ResearchSponsor is int sponsor && !o.Victims.Contains(sponsor) || o.EndResearchAlliance && o.Victims.Length != 0) ||
            orders.Suits.Any(o => o == null || o.Plaintiff <= 0 || o.Defendant < 0 || o.Plaintiff == o.Defendant ||
                o.Terms is {} terms && (!double.IsFinite(terms.Probability) || terms.Probability is < 0 or > 1 ||
                    !double.IsFinite(terms.Damages) || terms.Damages < 0 || !double.IsFinite(terms.Bond) || terms.Bond < 0 ||
                    terms.FilingFee is double fee && (!double.IsFinite(fee) || fee <= 0) || !o.Freeze && terms.Bond != 0)) ||
            orders.Knight is {} knight && (!orders.Defend || string.IsNullOrEmpty(orders.Bidder) || orders.BidUntil < orders.SignedMonth ||
                knight.LenderId <= 0 || !double.IsFinite(knight.Principal) || knight.Principal < 40000 ||
                !double.IsFinite(knight.BidPrice) || knight.BidPrice < 0))
            throw new JsonException("Invalid queued diplomacy actions");
    }
}
