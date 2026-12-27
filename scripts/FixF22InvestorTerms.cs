using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record F22AngelIntroduction(int Target, string Name, CompetitorBelief Intelligence, double TrustBefore,
    double TrustAfter, string Reason);

public partial class IndustryCampaignData
{
    public Dictionary<int, int> F22AngelIntroductions { get; set; } = new();
}

public partial class GameManager
{
    private bool HasF22AngelContact(int id) => HasIndustryCampaign &&
        (GetCompanyFinance(id).RaisedRounds & (1 << (int)CompanyEquityRound.Angel)) != 0;

    internal int? PlayerF22AngelIntroduction => HasF22AngelContact(0) && Industry.F22AngelIntroductions.TryGetValue(0, out var target)
        ? target : null;

    internal F22AngelIntroduction PreviewF22AngelIntroduction(int target) => ReadF22AngelIntroduction(0, target);

    internal bool TryUseF22AngelIntroduction(int target) => !_closingMonth && !ModDecisionReadOnly && UseF22AngelIntroduction(0, target);

    private F22AngelIntroduction ReadF22AngelIntroduction(int id, int target)
    {
        var unavailable = new F22AngelIntroduction(target, null, null, 0, 0, Loc.Tr(F22Unavailable));
        if (id == target || !HasF22AngelContact(id) || !CanFinanceCompany(id, out _) || GetCompanyFinance(id).Frozen ||
            !CanFinanceCompany(target, out _) || GetCompanyFinance(target).Frozen || CourtName(id) is not {} observer ||
            CourtName(target) is not {} peer || Diplomacy.CompanyId(observer) < 0 || Diplomacy.CompanyId(peer) < 0) return unavailable;
        var intel = ObserveCompetitorIntelligence(observer, peer);
        double current = DipPair(observer, peer)?.Trust ?? 0;
        double proposed = Math.Min(1, current + DipRule("trustDelivery"));
        return new(target, peer, intel, current, proposed,
            Industry.F22AngelIntroductions.ContainsKey(id) || proposed <= current ? unavailable.Reason : null);
    }

    private bool UseF22AngelIntroduction(int id, int target)
    {
        var quote = ReadF22AngelIntroduction(id, target);
        if (quote.Reason != null || DipPair(CourtName(id), quote.Name, true) is not {} relation) return false;
        relation.Trust = quote.TrustAfter;
        Industry.F22AngelIntroductions.Add(id, target);
        return true;
    }

    private void PlanF22AngelIntroduction(int id)
    {
        if (!HasF22AngelContact(id) || Industry.F22AngelIntroductions.ContainsKey(id)) return;
        var contact = Population.Active.Select(c => ReadF22AngelIntroduction(id, c.Id)).Where(c => c.Reason == null)
            .OrderByDescending(c => c.Intelligence?.FilingMonth ?? -1).ThenByDescending(c => c.TrustBefore).ThenBy(c => c.Target).FirstOrDefault();
        if (contact != null) UseF22AngelIntroduction(id, contact.Target);
    }
    private bool F22RoundUnderwritten(AIStudio studio, CompanyEquityRound round)
    {
        if (round == CompanyEquityRound.Angel)
            return studio == null ? IssuerWorks > 0 || _economySys?.IndustryReputation > 0 : studio.Releases.Count > 0 || studio.Reputation > 0;
        int through = KernelLastStatement?.Month ?? Kernel.Month;
        var periods = FinancePeriods(studio, through);
        if (round == CompanyEquityRound.Venture) {
            double recent = periods.Where(r => r.Month > through - 12).Sum(r => r.Income);
            double prior = periods.Where(r => r.Month > through - 24 && r.Month <= through - 12).Sum(r => r.Income);
            return recent > prior || CompanyFinanceTechnology(studio == null ? 0 : CompetitorCompanyId(studio.Name), studio)
                .Any(t => !t.OpenSource && (t.AnnualLicenseRevenue > 0 || t.AdoptionPercent > 0 || t.InstalledDevices > 0));
        }
        int existing = studio == null ? IssuerShares : StudioPlacementBase(studio);
        int founders = studio == null ? IssuerFounderShares : studio.Shareholders.Count == 0 ? existing : studio.Shareholders.GetValueOrDefault(StudioShares.Founder);
        return founders > 0 && founders <= existing && CompanyFinanceRules.ProfitableQuarters(periods, through - through % 3);
    }

    internal IReadOnlyList<F22InvestorAgreement> F22InvestorTerms(int id = 0) => HasIndustryCampaign &&
        Industry.F22InvestorAgreements.TryGetValue(id, out var terms) ? terms : Array.Empty<F22InvestorAgreement>();

    private void SignF22InvestorAgreement(int id, CompanyEquityRound round, int shares)
    {
        if (round == CompanyEquityRound.Angel) return;
        if (!Industry.F22InvestorAgreements.TryGetValue(id, out var agreements))
            Industry.F22InvestorAgreements.Add(id, agreements = new());
        var config = F22Policy.Value;
        bool venture = round == CompanyEquityRound.Venture;
        agreements.Add(new(round, GameMonth, shares, GameMonth + 3,
            GameMonth + (venture ? config.VentureResearchTermMonths : config.PrivateEquityListingMonths)) {
            ResearchShare = venture ? config.VentureResearchRevenueShare : 0,
            DebtToValue = venture ? 0 : config.PrivateEquityDebtToValue
        });
    }

    private void ReviewF22InvestorTerms(int id, AIStudio studio, int through)
    {
        // V1 recorded an aggregate private stake. Retain it and migrate only the applicable round obligations.
        int rounds = GetCompanyFinance(id).RaisedRounds;
        foreach (var round in new[] { CompanyEquityRound.Venture, CompanyEquityRound.PrivateEquity })
            if ((rounds & (1 << (int)round)) != 0 && F22InvestorTerms(id).All(a => a.Round != round))
                SignF22InvestorAgreement(id, round, 0);
        if (!Industry.F22InvestorAgreements.TryGetValue(id, out var agreements)) return;
        for (int i = 0; i < agreements.Count; i++) {
            var term = agreements[i];
            if (through < term.ReviewMonth) continue;
            bool breached;
            if (term.Round == CompanyEquityRound.Venture) {
                int first = Math.Max(term.SignedMonth + 1, through - 2);
                var revenue = FinancePeriods(studio, through).Where(r => r.Month >= first).Sum(r => r.Income);
                double research = studio == null
                    ? ReadCurrentPortfolio().Closed.Where(r => r.CloseMonth >= first && r.CloseMonth <= through)
                        .Sum(r => r.PortfolioPaid + r.Domains.Sum(d => ResearchNumber(d.GrantPaid)))
                    : EconomicHistory.Closed.Append(EconomicHistory.Pending).Where(r => r != null && r.Month >= first && r.Month <= through)
                        .Sum(r => r.ResearchDebits?.Where(d => d.CompanyId == id).Sum(d => d.Paid) ?? 0);
                breached = through <= term.Deadline && research < revenue * term.ResearchShare;
            } else {
                double debt = studio == null ? IndustryCompanyDebt : TierOneAssets(studio).Debt;
                breached = !(studio?.IsListed ?? _devMgr.IsListed) &&
                    (through >= term.Deadline || debt > CompanyEquityValue(id, studio, through) * term.DebtToValue);
            }
            agreements[i] = term with { ReviewMonth = through + 3, Breached = breached };
        }
    }

    private bool F22PrivateEquityDebtAllowed(int id, AIStudio studio, double draw)
    {
        var term = F22InvestorTerms(id).FirstOrDefault(a => a.Round == CompanyEquityRound.PrivateEquity);
        if (term == null || (studio?.IsListed ?? _devMgr.IsListed)) return true;
        double debt = studio == null ? IndustryCompanyDebt : TierOneAssets(studio).Debt;
        return !term.Breached && debt + draw <= CompanyEquityValue(id, studio) * term.DebtToValue;
    }

    private bool F22InvestorPayoutAllowed(int id) => F22InvestorTerms(id).All(a => !a.Breached);
    internal bool F22StudioPayoutAllowed(AIStudio studio) => !HasIndustryCampaign || F22InvestorPayoutAllowed(CompetitorCompanyId(studio.Name));
    private bool F22VentureBoardSeat => F22InvestorTerms().Any(a => a.Round == CompanyEquityRound.Venture);
    private double F22VentureCreditFactor(int id) => F22InvestorTerms(id).Any(a => a.Round == CompanyEquityRound.Venture &&
        !a.Breached && GameMonth <= a.Deadline) ? F22Policy.Value.VentureCreditFactor : 1;

    private int F22ReviewDays(int id) => HasIndustryCampaign && F22InvestorTerms(id).Any(a =>
        a.Round == CompanyEquityRound.PrivateEquity && GameMonth <= a.Deadline) ?
        Math.Min(IssueReviewDays, F22Policy.Value.PrivateEquityReviewDays) : IssueReviewDays;
}
