using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public sealed record FixF17OutreachQuote(string Studio, string Title, long WorkSerial, int Cost, float AcceptanceChance, string DisabledReason);

public partial class GameDevManager
{
    private CompetitorAI PublishingCompetitors => _gm.GetNodeOrNull<CompetitorAI>("CompetitorAI");

    private bool CanStartEarlyPublishing => _gm.ProducerAvailable && CompletedProjects.Count < 2 && PublishedGameCount == 0 &&
        PublishedProjects.Count == 0 && (CompletedProjects.Count == 1 || _gm.HasUnreleasedOriginalGame);

    private static long EarlyPublishingPromotionLimit => FixF17Balance.Value.MaximumPromotion / 2L;

    private (AIStudio studio, AIStudio.AIGameRelease game, int monthsUntil) PublishingCandidate(AIStudio studio)
    {
        if (studio == null || !studio.IsOperating || _gm.ControlsCorporateStudio(studio) || PublishingCompetitors == null) return default;
        return PublishingCompetitors.UpcomingReleases.Where(row => row.studio == studio && row.monthsUntil > 0 &&
            row.game.WorkSerial > 0 && row.game.Distribution?.Exclusive != true && row.game.Score >= FixF17Balance.Value.QualificationReview &&
            !_gm.B10HasAcquiredGameFunding(row.studio, row.game.WorkSerial) &&
            !PublishedProjects.Any(p => p.StudioName == studio.Name && p.WorkSerial == row.game.WorkSerial))
            .OrderBy(row => row.monthsUntil).ThenBy(row => row.game.WorkSerial).FirstOrDefault();
    }

    private bool IsLivePublishingOffer(PublishedDeal deal) => deal != null &&
        _gm.GameMonth - deal.DealMonth < FixF17Balance.Value.OfferMonths && PublishingCompetitors?.UpcomingReleases.Any(row =>
            row.studio.Name == deal.StudioName && row.studio.IsOperating && !_gm.ControlsCorporateStudio(row.studio) &&
            row.game.WorkSerial == deal.WorkSerial && row.game.Distribution?.Exclusive != true && row.monthsUntil > 0 &&
            !PublishedProjects.Any(p => p.StudioName == deal.StudioName && p.WorkSerial == deal.WorkSerial)) == true;

    public FixF17PublishingQuote PreviewPublishingDeal(PublishedDeal deal, bool fundDevelopment = false)
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.PublishingSystem) || deal == null || !AvailableDeals.Contains(deal) || !IsLivePublishingOffer(deal))
            return new(deal?.StudioName, 0, 0, 0, Loc.Tr("fix.f17.unavailable"));
        var row = PublishingCompetitors.UpcomingReleases.First(row => row.studio.Name == deal.StudioName && row.game.WorkSerial == deal.WorkSerial);
        bool early = _gm.ProducerAvailable && CompletedProjects.Count < 2 && !deal.SponsoredEngineSlot.HasValue && !_gm.F17HasFirstLook(deal.StudioName);
        if (early && (!CanStartEarlyPublishing || !EarlyPublishingCandidateEligible(row.studio, row.game)))
            return new(deal.StudioName, 0, 0, 0, Loc.Tr("fix.f17.unavailable"));

        float promotion = deal.PlayerOfferMarketing > 0 ? deal.PlayerOfferMarketing : deal.MarketingCost;
        var rules = FixF17Balance.Value;
        if (!float.IsFinite(promotion) || promotion < 0 || promotion > 2L * rules.MaximumPromotion)
            return new(deal.StudioName, 0, 0, 0, Loc.Tr("fix.f17.terms"));
        long marketing = (long)promotion;
        float share = deal.PlayerOfferRoyalty > 0 ? deal.PlayerOfferRoyalty : deal.RoyaltyRate;
        long advance = fundDevelopment ? _gm.F17Advance(row.monthsUntil) : 0;
        if (early && (fundDevelopment || promotion < rules.MinimumPromotion || promotion > EarlyPublishingPromotionLimit))
            return new(deal.StudioName, advance, marketing, share, Loc.TrF("loc.dynamic.15",
                rules.MinimumPromotion, EarlyPublishingPromotionLimit));
        string reason = _res.Money < advance + marketing || early && !_gm.CanSpendOnEarlyPublishing(marketing) ? Loc.Tr("fix.f17.funds") :
            deal.StudioSatisfaction < .3f || !float.IsFinite(share) || share < rules.MinimumShare || share > rules.MaximumShare ? Loc.Tr("fix.f17.terms") : null;
        return new(deal.StudioName, advance, marketing, share, reason);
    }

    public bool SignPublishingDeal(PublishedDeal deal, bool fundDevelopment, FixF17PublishingQuote expected)
    {
        var quote = PreviewPublishingDeal(deal, fundDevelopment);
        if (!quote.Available || quote != expected) return false;
        var studio = PublishingCompetitors.Studios.Find(s => s.Name == deal.StudioName);
        if (studio == null || !_res.SpendMoney(quote.TotalCommitment, "publishing", deal.GameName)) return false;
        var account = FixF17PublishingAccount.Sign(quote);
        studio.PostCash(quote.SigningPayment, StudioCashKind.Contract, "publishing/signing/" + deal.WorkSerial);
        AvailableDeals.Remove(deal);
        PublishedProjects.Add(new() {
            ContractSerial = ++PublishedGameCount, GameName = deal.GameName, StudioName = deal.StudioName,
            WorkSerial = deal.WorkSerial, Funding = account, SponsoredEngineSlot = deal.SponsoredEngineSlot,
            Genre = deal.Genre, Theme = deal.Theme, ExpectedScore = deal.ExpectedScore, MarketingCost = quote.Promotion,
            RoyaltyRate = quote.PublisherShare, ReleaseMonth = _gm.GameMonth + deal.EstReleaseMonths, IsPublished = true
        });
        IsPublisher = true;
        if (deal.IsNegotiating)
            PublisherReputation = Mathf.Clamp(PublisherReputation + deal.StudioSatisfaction * .04f - .02f, 0, 1);
        _gm.ShowToast(Loc.Tr("development.publisher.signed"), Loc.TrF("development.publisher.signed_detail", deal.GameName,
            deal.EstReleaseMonths, quote.PublisherShare), new Color(.3f, .8f, .5f));
        return true;
    }

    public FixF17OutreachQuote PreviewPublishingOutreach(AIStudio studio)
    {
        var row = PublishingCandidate(studio);
        int cost = PublishingOfferCost;
        bool early = CompletedProjects.Count < 2 && !_gm.F17HasFirstLook(studio?.Name);
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.PublishingSystem) || row.studio == null ||
            early && (!CanStartEarlyPublishing || !EarlyPublishingCandidateEligible(studio, row.game)) || !HasPublishingCandidate(studio))
            return new(studio?.Name, row.game.Name, row.game.WorkSerial, cost, 0, Loc.Tr("fix.f17.unavailable"));
        float chance = PublisherReputation * .6f + Math.Clamp(studio.Money / 5_000_000f, 0, 1) * .2f +
            Math.Clamp(PublishedGameCount / 10f, 0, .2f);
        long promotion = early ? EarlyPublishingPromotion(row.game.Score) : 0;
        string reason = _res.Money < cost + promotion || early && !_gm.CanSpendOnEarlyPublishing(cost + promotion) ? Loc.Tr("fix.f17.funds") : null;
        return new(studio.Name, row.game.Name, row.game.WorkSerial, cost, chance, reason);
    }

    public bool ProposePublishingOutreach(AIStudio studio, FixF17OutreachQuote expected)
    {
        var quote = PreviewPublishingOutreach(studio);
        if (quote != expected || quote.DisabledReason != null) return false;
        bool early = CompletedProjects.Count < 2 && !_gm.F17HasFirstLook(studio.Name);
        var deal = CreatePublishingOutreachDeal(studio, early);
        if (deal == null || !_res.SpendMoney(quote.Cost, "publishing_propose", studio.Name)) return false;
        IsPublisher = true;
        if (IndustryReplay.For("development").NextDouble() > quote.AcceptanceChance)
        {
            _gm.ShowToast(Loc.Tr("development.publisher.refused"), Loc.TrF("development.publisher.refused_detail", studio.Name, PublisherReputation), new Color(.8f, .4f, .3f));
            PublisherReputation = Math.Max(0, PublisherReputation - .03f);
            return false;
        }
        deal.IsPlayerOffer = deal.IsNegotiating = true;
        AvailableDeals.Add(deal);
        _gm.ShowToast(Loc.Tr("development.publisher.accepted"), Loc.TrF("development.publisher.accepted_detail", studio.Name), new Color(.3f, .7f, .5f));
        PublisherReputation = Math.Min(1, PublisherReputation + .02f);
        return true;
    }

    internal bool HasPublishingCandidate(AIStudio studio) => PublishingCandidate(studio) is var row && row.studio != null &&
        !AvailableDeals.Any(d => d.StudioName == studio.Name && d.WorkSerial == row.game.WorkSerial && IsLivePublishingOffer(d));

    private bool EarlyPublishingCandidateEligible(AIStudio studio, AIStudio.AIGameRelease game) => studio is { IsAcquired: false } &&
        !_gm.CourtFrozen(studio.Name) && game.Score >= FixF17Balance.Value.QualificationReview && !_gm.B10HasAcquiredGameFunding(studio, game.WorkSerial);

    private long EarlyPublishingPromotion(float score) => Math.Min(_gm.F17Promotion(score), EarlyPublishingPromotionLimit);

    private PublishedDeal CreatePublishingOutreachDeal(AIStudio studio, bool early = false)
    {
        var row = PublishingCandidate(studio);
        if (row.studio == null || !HasPublishingCandidate(studio) || early && !EarlyPublishingCandidateEligible(studio, row.game)) return null;
        var rules = FixF17Balance.Value;
        return new() {
            StudioName = studio.Name, WorkSerial = row.game.WorkSerial, GameName = row.game.Name,
            Genre = row.game.Genre, Theme = row.game.Theme, ExpectedScore = row.game.Score,
            MarketingCost = early ? EarlyPublishingPromotion(row.game.Score) : _gm.F17Promotion(row.game.Score), RoyaltyRate = rules.DefaultShare,
            EstReleaseMonths = row.monthsUntil, MonthsRemaining = rules.OfferMonths, DealMonth = _gm.GameMonth,
            StudioSatisfaction = .7f
        };
    }

    internal PublishedProject F17PortfolioTitle(string studio, long serial) => F17PortfolioTitle(studio, serial, out _);

    private PublishedProject F17PortfolioTitle(string studio, long serial, out FixF26Subsidiary acquiredPublisher)
    {
        acquiredPublisher = null;
        if (serial <= 0) return null;
        return PublishedProjects.Find(p => p.StudioName == studio && p.WorkSerial == serial && p.IsPublished) ??
            _gm.AcquiredPublishingTitle(studio, serial, out acquiredPublisher);
    }

    internal void F17UpdateProduction(AIStudio studio, AIStudio.AIGameRelease game, int remaining, bool advanced)
    {
        if (F17PortfolioTitle(studio.Name, game.WorkSerial) is not { Funding: {} funding } p || funding.Closed) return;
        p.ReleaseMonth = _gm.GameMonth + Math.Max(0, remaining);
        if (advanced && remaining <= 1)
            studio.PostCash(funding.AcceptMilestone(), StudioCashKind.Contract, "publishing/milestone/" + game.WorkSerial);
    }

    internal long F17PrepareLaunch(AIStudio studio, AIStudio.AIGameRelease game)
    {
        if (F17PortfolioTitle(studio.Name, game.WorkSerial) is not { Funding: {} funding } p) return 0;
        F17UpdateProduction(studio, game, 0, true);
        funding.Launch();
        return funding.PromotionSpent;
    }

    internal void F17RecordLaunch(AIStudio studio, AIStudio.AIGameRelease game)
    {
        if (F17PortfolioTitle(studio.Name, game.WorkSerial, out var acquiredPublisher) is not {} p || p.IsReleased) return;
        p.IsReleased = true;
        p.ReleaseMonth = _gm.GameMonth;
        p.ActualScore = game.Score;
        p.Sales = game.Sales;
        _gm.F17FrameworkDelivery(studio.Name, p.ReleaseMonth);
        if (acquiredPublisher != null)
        {
            acquiredPublisher.PublisherReputation = PublishingReputationAfterRelease(acquiredPublisher.PublisherReputation, game.Score);
            return;
        }
        PublisherReputation = Math.Clamp(PublisherReputation + (game.Score >= 80 ? .05f : game.Score >= 65 ? .02f : game.Score >= 50 ? -.02f : -.06f), 0, 1);
        var label = Labels.Find(l => l.Name == DefaultPublishingLabelId);
        if (label == null && PublishedGameCount >= 3)
        {
            label = new() { Name = DefaultPublishingLabelId, FoundedMonth = _gm.GameMonth };
            Labels.Add(label);
        }
        if (label != null) { label.GameCount++; label.TotalScore += game.Score; label.Reputation = PublisherReputation; }
        _gm.ShowToast(Loc.Tr("development.publisher.launch"), Loc.TrF("development.publisher.launch_detail", p.GameName, p.StudioName,
            p.ActualScore, game.Score >= 80 ? "🔥" : game.Score >= 65 ? "👍" : "👎", p.Sales, p.TotalRoyaltyEarned), new Color(.3f, .7f, 1));
    }

    internal float F17SplitStudioPayout(AIStudio studio, AIStudio.AIGameRelease game, float amount)
    {
        if (F17PortfolioTitle(studio.Name, game.WorkSerial, out var acquiredPublisher) is not { Funding: {} funding } p) return amount;
        float publisher = funding.Allocate(amount);
        F17CreditPublisher(p, publisher, acquiredPublisher);
        return amount - publisher;
    }

    private void F17CreditPublisher(PublishedProject p, float amount, FixF26Subsidiary acquiredPublisher = null)
    {
        if (p.LastPublishingReceipt != _gm.GameMonth)
        {
            p.MonthlyRoyaltyHistory.Add(0);
            p.LastPublishingReceipt = _gm.GameMonth;
        }
        p.MonthlyRoyaltyHistory[^1] += amount;
        p.TotalRoyaltyEarned += amount;
        if (amount <= 0) return;
        if (acquiredPublisher == null) _res.EarnMoney(amount, "publishing_royalty", p.GameName);
        else _gm.F17CreditStudioParty(acquiredPublisher.Name, amount, StudioCashKind.Contract, "publishing/" + p.ContractSerial);
    }

    private void ProcessF17Publishing()
    {
        foreach (var deal in AvailableDeals)
            deal.MonthsRemaining = Math.Max(0, FixF17Balance.Value.OfferMonths - (_gm.GameMonth - deal.DealMonth));
        AvailableDeals.RemoveAll(deal => !IsLivePublishingOffer(deal));
        var projects = PublishedProjects.ToArray();
        for (int projectIndex = 0; projectIndex < projects.Length; projectIndex++)
        {
            var p = projects[projectIndex];
            if (!p.IsReleased)
            {
                if (p.WorkSerial > 0 && PublishingCompetitors?.UpcomingReleases.Any(row => row.studio.Name == p.StudioName &&
                    row.game.WorkSerial == p.WorkSerial && row.studio.IsOperating) == true) continue;
                if (_gm.HasIndustryCampaign && p.WorkSerial > 0 && _gm.F17ArchivedTitlePending(p.StudioName, p.WorkSerial)) continue;
                var refund = p.Funding?.Cancel() ?? 0;
                if (refund > 0) _res.EarnMoney(refund, "publishing", p.GameName);
                p.IsPublished = false;
                if (p.WorkSerial == 0) PublishedProjects.Remove(p);
                continue;
            }
            int age = Math.Max(0, _gm.GameMonth - p.ReleaseMonth);
            if (p.WorkSerial == 0 && age > p.MonthsOnMarket && age <= 24)
            {
                float decay = age <= 6 ? .8f : age <= 12 ? .5f : age <= 18 ? .3f : .1f;
                float gross = (int)(p.Sales * .08f * decay) * 50f;
                float publisher = Math.Clamp(gross * p.RoyaltyRate, 0, gross);
                // Legacy rows without a serial can share both a title and a release month.
                string receipt = p.ContractSerial == 0
                    ? FormattableString.Invariant($"legacy-migrated/{_gm.GameMonth}/{projectIndex}")
                    : $"legacy/{p.ContractSerial}/{p.GameName}/{p.ReleaseMonth}/{age}";
                _gm.F17CreditStudioParty(p.StudioName, gross - publisher, StudioCashKind.PublishedSale, receipt);
                F17CreditPublisher(p, publisher);
            }
            p.MonthsOnMarket = Math.Max(p.MonthsOnMarket, age);
            if (p.WorkSerial > 0)
            {
                var owner = PublishingCompetitors?.Studios.Find(s => s.Name == p.StudioName);
                int slot = owner?.Releases.FindIndex(r => r.WorkSerial == p.WorkSerial) ?? -1;
                if (slot >= 0) p.Sales = owner.Releases[slot].Sales;
            }
            else if (age > 24) PublishedProjects.Remove(p);
        }
        _gm.F17UpdatePlayerPublishing();
        if (PublishingCompetitors != null)
        {
            foreach (var studio in PublishingCompetitors.OperatingStudios.Where(studio => _gm.F17HasFirstLook(studio.Name)))
            {
                var deal = CreatePublishingOutreachDeal(studio);
                if (deal != null) AvailableDeals.Add(deal);
            }
        }
        RefreshEarlyPublishingOffer();
        if (++_dealRefreshCounter >= FixF17Balance.Value.OfferMonths)
        {
            _dealRefreshCounter = 0;
            RefreshPublishingDeals();
        }
    }

    private void RefreshEarlyPublishingOffer()
    {
        if (!CanStartEarlyPublishing || !ModAPI.IsFeatureEnabled(ModAPI.Features.PublishingSystem) || PublishingCompetitors == null ||
            AvailableDeals.Any(deal => !deal.SponsoredEngineSlot.HasValue && !_gm.F17HasFirstLook(deal.StudioName))) return;
        foreach (var studio in PublishingCompetitors.OperatingStudios.Where(s => !_gm.F17HasFirstLook(s.Name))
            .OrderByDescending(s => s.Reputation).ThenBy(s => s.Name, StringComparer.Ordinal))
        {
            var deal = CreatePublishingOutreachDeal(studio, early: true);
            if (deal == null) continue;
            AvailableDeals.Add(deal);
            break;
        }
    }

    private void RefreshPublishingDeals()
    {
        if (PublishingCompetitors == null || CompletedProjects.Count < 2) return;
        int needed = Math.Max(0, 3 - AvailableDeals.Count(d => !d.IsPlayerOffer));
        foreach (var studio in PublishingCompetitors.Studios.Where(HasPublishingCandidate)
            .OrderByDescending(studio => _gm.F17HasFirstLook(studio.Name)).ThenByDescending(studio => studio.Reputation).Take(needed))
        {
            var deal = CreatePublishingOutreachDeal(studio);
            if (deal != null) AvailableDeals.Add(deal);
        }
    }
}

public partial class GameManager
{
    internal bool CanSpendOnEarlyPublishing(long amount) => !_gameOver && !CourtFrozen(0) && !PlayerFinanceFrozen &&
        _res.Money >= amount && ExecutiveCashFloor(amount) >= 0;

    internal long F17Advance(int remaining) => Math.Min(FixF17Balance.Value.MaximumAdvance,
        (long)Math.Max(1, remaining) * FixF17Balance.Value.AdvancePerRemainingMonth);

    internal long F17Promotion(float quality) => (long)Math.Clamp(FixF17Balance.Value.MaximumPromotion * quality / 100,
        FixF17Balance.Value.MinimumPromotion, FixF17Balance.Value.MaximumPromotion);

    internal bool F17ArchivedTitlePending(string studio, long serial) =>
        Population.SignedTitles.Any(order => order.Order.Studio == studio && order.Order.WorkSerial == serial);

    internal void F17CreditStudioParty(string name, float amount, StudioCashKind kind, string source)
    {
        if (amount <= 0) return;
        if (RivalStudio(name) is { } studio)
            ReceiveStudioRevenue(studio, amount, kind, source);
        else if (HasIndustryCampaign && Population.LegacyHistory.TryGetValue(name, out var receipt))
        {
            Population.Sectors[receipt.Region].Cash += amount;
            AddRegionalEarnings(name, amount);
        }
        else if (HasIndustryCampaign && Court.Companies.TryGetValue(CompetitorCompanyId(name), out var estate))
            estate.ClearanceCash += amount;
    }
}
