using System;
using System.Collections.Generic;
using System.Linq;

public sealed record FixF02ChannelQuote(string Region, bool Enable, bool Enabled, bool Open, long Entry, long Monthly,
    long DueNow, string BlockReason);

public partial class GameManager
{
    private const string F02UnrecordedHome = "NA";

    private string F02StudioHome(AIStudio studio) => StudioOfficeRegion(studio) ?? F02UnrecordedHome;
    private AIStudio F02ChannelStudio(string owner) => owner?.StartsWith("studio/", StringComparison.Ordinal) == true
        ? _competitor?.Studios.FirstOrDefault(s => F02Rival(s) == owner) : null;
    private string F02ChannelHome(string owner) => owner == F02Player ? HomeRegion :
        F02ChannelStudio(owner) is { } studio ? F02StudioHome(studio) : F02UnrecordedHome;

    private decimal F02PurchasingPower(string region) => (decimal)OpeningRegionalRules.Regions.First(r => r.Id == region).Power;

    private FixF02ChannelQuote F02ChannelQuote(string owner, string region, bool enable, AIStudio studio)
    {
        if (!HasIndustryCampaign || !MarketChannelState.ValidRegion(region) || ModDecisionReadOnly || region == F02ChannelHome(owner))
            return new(region, enable, false, region == F02ChannelHome(owner), 0, 0, 0, Loc.Tr(FixF02Text.Key("unavailable")));
        var accounts = MarketLifecycle.Channels;
        var account = accounts.Accounts.Find(a => a.OwnerId == owner && a.Kind == MarketChannelKind.Game && a.RegionId == region);
        var fee = MarketChannelState.Quote(MarketChannelKind.Game, F02PurchasingPower(region));
        long entry = account?.EnteredMonth == null ? (long)fee.Entry : 0;
        long monthly = (long)fee.Monthly;
        long due = enable && account?.PaidThrough != GameMonth ? entry + monthly : 0;
        return new(region, enable, account?.Enabled == true, accounts.IsOpen(owner, MarketChannelKind.Game, region, GameMonth),
            entry, monthly, due, due > F02Cash(studio) ? Loc.Tr(FixF02Text.Key("cash")) : null);
    }

    internal FixF02ChannelQuote FixF02PreviewGameChannel(string region, bool enable) => F02ChannelQuote(F02Player, region, enable, null);

    private bool F02SetChannel(FixF02ChannelQuote quote, string owner, AIStudio studio)
    {
        if (quote.BlockReason != null) return false;
        var book = MarketLifecycle.Channels;
#if DEBUG
        MarketChannelCharge observedCharge = null;
        EcoChannelObservation.Account accountBefore = null;
        decimal? cashBefore = null, cashAfter = null;
        bool Pay(MarketChannelCharge charge)
        {
            bool observe = EcoChannelObservation.Enabled;
            if (observe)
            {
                observedCharge = charge;
                accountBefore = EcoChannelAccount(charge);
                cashBefore = EcoChannelCash(studio, owner);
            }
            bool accepted = F02Pay(studio, (long)(charge.Entry + charge.Monthly), charge.RegionId, "publishing");
            if (observe) cashAfter = EcoChannelCash(studio, owner);
            return accepted;
        }
        bool paid = !quote.Enable || quote.DueNow <= 0 || book.PayGameNow(owner, quote.Region, GameMonth, F02PurchasingPower(quote.Region), Pay);
        if (paid) book.SetEnabled(owner, MarketChannelKind.Game, quote.Region, quote.Enable);
        if (observedCharge != null)
            EcoChannels.Payment("set-channel", observedCharge, accountBefore, EcoChannelAccount(observedCharge),
                paid, cashBefore, cashAfter, (long)(observedCharge.Entry + observedCharge.Monthly));
        return paid;
#else
        if (quote.Enable && quote.DueNow > 0 && !book.PayGameNow(owner, quote.Region, GameMonth, F02PurchasingPower(quote.Region),
                charge => F02Pay(studio, (long)(charge.Entry + charge.Monthly), charge.RegionId, "publishing"))) return false;
        book.SetEnabled(owner, MarketChannelKind.Game, quote.Region, quote.Enable);
        return true;
#endif
    }

    internal bool FixF02SetGameChannel(string region, bool enable) => F02SetChannel(FixF02PreviewGameChannel(region, enable), F02Player, null);

    private void F02PlanRivalChannels(AIStudio studio)
    {
        if (studio.Releases.Count(r => r.MarketSales is { AwaitingMarketOpen: false }) < F02Balance.RivalExpansionMinReleases) return;
        string owner = GameRegionRivalOwner(studio.Name);
        var next = OpeningRegionalRules.Regions.OrderByDescending(r => r.Power).ThenBy(r => r.Id, StringComparer.Ordinal)
            .Where(r => r.Id != F02StudioHome(studio)).Select(r => F02ChannelQuote(owner, r.Id, true, studio))
            .FirstOrDefault(q => !q.Enabled);
        if (next != null && F02Cash(studio) >= next.DueNow * F02Balance.RivalExpansionReserve)
            F02SetChannel(next, owner, studio);
    }

    private bool F02RenewAccount(string owner, string route, AIStudio studio)
    {
        var prior = F02.Account(owner, route);
        if (prior == null) return true;
        if (prior.B02ProgramTarget is { } target && !B02RenewPublicationProgram(prior, target, studio)) return false;
        if (prior.ExpiresMonth > GameMonth) return true;
        long annual = F02Annual(prior);
        if (!prior.AutoRenew || !F02Pay(studio, annual, route)) return false;
        F02.Enroll(prior with { ExpiresMonth = GameMonth + 12 });
        F02Credit(prior.Recipient, annual, route);
        return true;
    }

    private long F02Annual(FixF02Enrollment prior) => prior.Owner == prior.Recipient || prior.B02ProgramTarget != null ? 0 : prior.Route.StartsWith("store/", StringComparison.Ordinal)
        ? F02StorePolicyFor(prior.Recipient).Annual : F02Balance.Contract(prior.Route.Split('/')[0], CalendarYearAt(GameMonth))?.Annual ?? 0;

    internal IReadOnlyList<FixF02Enrollment> FixF02DeveloperAccounts() => !HasIndustryCampaign ? [] :
        F02.Accounts.Values.Where(a => a.Owner == F02Player).OrderBy(a => a.Route, StringComparer.Ordinal).ToArray();

    internal (FixF02Enrollment Account, long Fee, string BlockReason) FixF02PreviewDeveloperAccount(string route)
    {
        var account = HasIndustryCampaign && route != null ? F02.Account(F02Player, route) : null;
        if (account == null || ModDecisionReadOnly) return (account, 0, Loc.Tr(FixF02Text.Key("unavailable")));
        if (account.B02ProgramTarget is { } target)
        {
            var sdk = B02PreviewSdk(PlayerTechCompany, target, B02SdkMode.RenewProgram);
            return sdk.CanBuy ? (account, sdk.Due, null) : (account, 0, sdk.BlockKey == SdkCash ? sdk.Reason : null);
        }
        long fee = account.ExpiresMonth > GameMonth ? 0 : F02Annual(account);
        return (account, fee, fee > F02Cash(null) ? Loc.Tr(FixF02Text.Key("cash")) : null);
    }

    internal bool FixF02SetDeveloperAccount(string route, bool autoRenew, bool renewNow)
    {
        var quote = FixF02PreviewDeveloperAccount(route);
        if (quote.Account == null || ModDecisionReadOnly || renewNow && quote.BlockReason != null) return false;
        if (renewNow && quote.Account.B02ProgramTarget is { } target)
        {
            if (!B02RenewPublicationProgram(quote.Account with { AutoRenew = true }, target, null)) return false;
        }
        else if (renewNow && !F02Pay(null, quote.Fee, route)) return false;
        F02.Enroll(quote.Account with { AutoRenew = autoRenew,
            ExpiresMonth = renewNow && quote.Account.ExpiresMonth <= GameMonth ? GameMonth + 12 : quote.Account.ExpiresMonth });
        if (renewNow && quote.Account.B02ProgramTarget == null) F02Credit(quote.Account.Recipient, quote.Fee, route);
        return true;
    }

    private void F02PursueLicensedRegion(GameProject p, AIStudio studio, string region)
    {
        if (F02.Games.TryGetValue(p.DesktopId, out var plan) && plan.Published && plan.Automatic && !ModDecisionReadOnly)
            F02Process(F02GameQuotes(p, studio, region, false, true, true, GameMonth >= plan.DomesticResumeMonth), studio, true);
    }

    private void F02PursueRegions(GameProject p, AIStudio studio, string owner)
    {
        if (!F02.Games.TryGetValue(p.DesktopId, out var plan) || !plan.Published || !plan.Automatic) return;
        foreach (string region in RegionalMarket.Regions.Where(region => GameRegionAccess(owner, region, GameMonth)))
            F02PursueLicensedRegion(p, studio, region);
    }

    internal void FixF02ClosePublication()
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly || F02.LastClose >= GameMonth) return;
        F02.LastClose = GameMonth;
        var studios = _competitor.Studios.Where(s => s.IsOperating).ToArray();
        if (!F02.B02AccountsRestored)
        {
            F02.B02RestoreAccounts();
            foreach (var game in _devMgr.ReleasedGameSources()) B02LinkGameDeveloperPlans(game, null);
            foreach (var studio in studios)
            foreach (var game in studio.Releases.Where(r => r.MarketSales != null))
                B02LinkGameDeveloperPlans(new StudioGameSeller(this, _competitor, studio, game).Product(), studio);
        }
        F02.B02StoreInvitations.RemoveAll(invitation => !invitation.B02Declined && invitation.ExpiresMonth <= GameMonth);
        var active = studios.ToDictionary(F02Rival, StringComparer.Ordinal);
        foreach (var account in F02.Accounts.Values.OrderBy(a => a.Owner, StringComparer.Ordinal).ThenBy(a => a.Route, StringComparer.Ordinal).ToArray())
            if (account.Owner == F02Player) F02RenewAccount(account.Owner, account.Route, null);
            else if (active.TryGetValue(account.Owner, out var studio)) F02RenewAccount(account.Owner, account.Route, studio);
        foreach (var studio in studios) F02PlanRivalChannels(studio);
        foreach (var project in _devMgr.ReleasedGameSources()) F02PursueRegions(project, null, F02Player);
        foreach (var studio in studios)
        {
            string owner = GameRegionRivalOwner(studio.Name);
            foreach (var game in studio.Releases.Where(r => r.MarketSales is { AwaitingMarketOpen: false } terms && !terms.Finished(r.Distribution)))
                F02PursueRegions(new StudioGameSeller(this, _competitor, studio, game).Product(), studio, owner);
        }
        _devMgr.FixF02AdvancePatches();
    }
}

public sealed partial class MarketChannelState
{
    internal bool PayGameNow(string owner, string region, int month, decimal power, Func<MarketChannelCharge, bool> tryPay)
    {
        var account = Accounts.Find(a => a.OwnerId == owner && a.Kind == MarketChannelKind.Game && a.RegionId == region);
        if (account?.PaidThrough == month) return true;
        var fee = Quote(MarketChannelKind.Game, power);
        var charge = new MarketChannelCharge(owner, MarketChannelKind.Game, region, month,
            account?.EnteredMonth == null ? fee.Entry : 0, fee.Monthly);
        if (!tryPay(charge)) return false;
        if (account == null)
        {
            account = new() { OwnerId = owner, Kind = MarketChannelKind.Game, RegionId = region };
            Accounts.Add(account);
        }
        account.EnteredMonth ??= month;
        account.LastAttemptMonth = account.PaidThrough = month;
        return true;
    }
}
