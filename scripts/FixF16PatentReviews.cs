using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed record PatentReviewOrder(string Petitioner, string Respondent, string Technology, int Granted,
    int Filed, int Due, double Fee, double InvalidityChance, int? Resolved = null, bool Invalidated = false);

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<PatentReviewOrder> PatentReviews { get; set; }
}

public partial class GameManager
{
    private const string LegacyIpTrust = "IP Trust";
    private const string LegacyNpeClaim = "legacy-ip-trust-claim";

    internal (PatentReviewOrder Order, string Reason) PreviewTechnologyPatentReview(string petitioner, string respondent)
    {
        if (!HasIndustryCampaign || _gameOver || ModDecisionReadOnly) return (null, Loc.Tr("fix.f16.unavailable"));
        var relation = respondent == LegacyIpTrust ? null : DipPair(petitioner, respondent);
        var claim = relation?.TechnologyClaim;
        bool legacy = petitioner == RivalPlayer && respondent == LegacyIpTrust && Empire.NpeDemandUntil >= GameMonth;
        if (!legacy && (!DipNpe(respondent) || relation == null || relation.Plaintiff != respondent ||
            relation.CaseUntil <= GameMonth || claim == null)) return (null, Loc.Tr("fix.f16.no_patent_basis"));
        var patent = legacy ? null : FindClaimPatent(claim);
        if (!legacy && (patent == null || patent.Invalidated.HasValue)) return (null, Loc.Tr("fix.f16.no_patent_basis"));
        string technology = patent?.Technology ?? LegacyNpeClaim;
        int granted = patent?.Granted ?? 0;
        if ((Industry.PatentReviews ?? []).Any(r => r.Petitioner == petitioner && r.Respondent == respondent &&
            r.Technology == technology && r.Granted == granted)) return (null, Loc.Tr("fix.f16.unavailable"));
        bool outside = petitioner == RivalPlayer ? !Empire.Has(EmpireKind.Legal) :
            PopulationCompany(petitioner)?.Divisions.Any(d => d.Kind == EmpireKind.Legal && d.Staff > 0) != true;
        double fee = DiplomacyLegalPolicy(petitioner).ReviewFee(outside);
        var rules = F16Patents.Value;
        var order = new PatentReviewOrder(petitioner, respondent, technology, granted, GameMonth,
            checked(GameMonth + rules.ReviewMonths), fee,
            FixF16Rules.PatentInvalidityChance(patent?.Validity ?? rules.Validity, rules.ReviewSuccessScale));
        double cash = petitioner == RivalPlayer ? GovernanceCash : DipBalance(petitioner);
        return (order, cash < fee ? Loc.Tr("fix.f16.insufficient_cash") : null);
    }

    internal bool StartTechnologyPatentReview(PatentReviewOrder quoted)
    {
        if (quoted == null || quoted.Filed != GameMonth) return false;
        var (order, reason) = PreviewTechnologyPatentReview(quoted.Petitioner, quoted.Respondent);
        if (order != quoted || reason != null || !DipExpense(order.Petitioner, (float)order.Fee)) return false;
        (Industry.PatentReviews ??= []).Add(order);
        return true;
    }

    private TechnologyPatent FindClaimPatent(TechnologyPatentClaim claim) => (Industry.TechnologyPatents ?? [])
        .Find(p => p.Owner == claim.Owner && p.Technology == claim.Technology && p.Granted == claim.Granted);

    private bool PatentReviewPending(string petitioner, string respondent, TechnologyPatentClaim claim = null) =>
        (Industry.PatentReviews ?? []).Any(r => r.Resolved == null && r.Petitioner == petitioner && r.Respondent == respondent &&
            r.Technology == (claim?.Technology ?? LegacyNpeClaim) && r.Granted == (claim?.Granted ?? 0));

    private void SettleTechnologyPatentReviews()
    {
        if (Industry.PatentReviews is not {} reviews) return;
        for (int i = 0; i < reviews.Count; i++) {
            var order = reviews[i];
            if (order.Resolved.HasValue || GameMonth < order.Due) continue;
            var seed = Industry.Replay.DomainSeed($"patent-review/{order.Petitioner}/{order.Respondent}/{order.Technology}/{order.Granted}");
            bool invalid = EmpireState.Draw(unchecked((int)seed), order.Due, 71) < order.InvalidityChance;
            bool dismissed = false;
            if (invalid && order.Technology == LegacyNpeClaim && order.Respondent == LegacyIpTrust) {
                dismissed = Empire.NpeDemandUntil >= 0;
                Empire.NpeDemandUntil = -1;
            } else if (invalid) {
                string owner = PatentParty(order.Respondent);
                int index = Industry.TechnologyPatents?.FindIndex(p => p.Owner == owner && p.Technology == order.Technology && p.Granted == order.Granted) ?? -1;
                if (index < 0) invalid = false;
                else {
                    var patent = Industry.TechnologyPatents[index];
                    Industry.TechnologyPatents[index] = patent with { Invalidated = patent.Invalidated ?? GameMonth };
                    foreach (var relation in Diplomacy.Relations.Where(r => r is { CaseUntil: > 0, TechnologyClaim: { } claim } &&
                        claim.Owner == owner && claim.Technology == patent.Technology && claim.Granted == patent.Granted)) {
                        if (relation == DipPair(RivalPlayer, order.Respondent)) dismissed = true;
                        if (relation.Bond > 0) ReleaseDiplomacyBond(relation.Plaintiff, relation.Bond);
                        relation.CaseUntil = 0;
                        relation.Bond = 0;
                        relation.Plaintiff = "";
                        relation.Counter = false;
                        relation.TechnologyClaim = null;
                    }
                }
            }
            reviews[i] = order with { Resolved = GameMonth, Invalidated = invalid };
            if (dismissed) RecordTechnologyPatentDismissal(order.Respondent);
        }
    }

    private void PlanAiPatentReviews()
    {
        foreach (var petitioner in Diplomacy.Actors.Where(a => a.Id > 0 && CanExecuteDiplomacyOrder(a.Id)))
            foreach (int other in Diplomacy.Peers(petitioner.Id)) {
                var respondent = Diplomacy.Company(other);
                if (respondent == null || DipPair(petitioner.Name, respondent.Name) is not { CaseUntil: > 0 } relation ||
                    relation.Plaintiff != respondent.Name || !DipNpe(respondent.Name)) continue;
                var (order, reason) = PreviewTechnologyPatentReview(petitioner.Name, respondent.Name);
                if (reason == null && order != null && order.Due <= relation.CaseUntil &&
                    relation.Damages * order.InvalidityChance > order.Fee) StartTechnologyPatentReview(order);
            }
    }

    private void RecordTechnologyPatentDismissal(string respondent)
    {
        var review = Empire.Note(GameMonth, EmpireSeverity.Chronicle, "patent_review", respondent);
        var decision = AwardDecision(review);
        RecognizeSettledAward(() => _achMgr?.TryUnlockV231("ach_npe_nightmare", decision));
    }
}
