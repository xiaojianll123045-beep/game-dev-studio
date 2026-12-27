using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static string F02StoreRoute(string owner) => "store/" + owner;

    private FixF02StorePolicy F02StorePolicyFor(string owner)
    {
        if (F02.Stores.TryGetValue(owner, out var policy)) return policy;
        var fee = F02Balance.Contract("managed-store", CalendarYearAt(GameMonth));
        return fee == null ? new(0, 0, 0, 0, 0, int.MaxValue, FixF02Age.Adult, F02Balance.StoreQueuePerMonth)
            : new(fee.Annual, fee.Listing, fee.Certification, fee.Resubmission, fee.Months, fee.MaxDefects,
                (FixF02Age)fee.MaxAge, F02Balance.StoreQueuePerMonth, F02Balance.StoreRecoveryCopies);
    }

    internal FixF02StorePolicy FixF02GetStorePolicy() => HasIndustryCampaign ? F02StorePolicyFor(F02Player) : null;

    internal string FixF02PreviewStorePolicy(FixF02StorePolicy policy)
    {
        if (!HasIndustryCampaign || !CommerceOperating("store") || ModDecisionReadOnly || policy == null ||
            new[] { policy.Annual, policy.Listing, policy.Certification, policy.Resubmission }.Any(fee => fee is < 0 or > 1_000_000) ||
            policy.Months is < 1 or > 12 || policy.MaxDefects < 0 || !Enum.IsDefined(policy.MaximumAge) || policy.ReviewsPerMonth is < 1 or > 100 ||
            policy.RecoveryCopies is < 0 or > 10_000_000 || policy.WaiveListingUpToEmployees is < 0 or > 1_000)
            return Loc.Tr(FixF02Text.Key("unavailable"));
        return null;
    }

    internal bool FixF02SetStorePolicy(FixF02StorePolicy policy)
    {
        if (FixF02PreviewStorePolicy(policy) != null) return false;
        F02.Stores[F02Player] = policy;
        return true;
    }

    private int F02StoreEarliest(string owner, FixF02StorePolicy policy)
    {
        string route = F02StoreRoute(owner);
        int due = GameMonth + policy.Months;
        var workload = F02.Reviews.Values.Where(r => r.Quote.Route == route && r.At(GameMonth) == FixF02ReviewStatus.Pending)
            .GroupBy(r => r.Quote.DueMonth).ToDictionary(g => g.Key, g => g.Count());
        while (workload.GetValueOrDefault(due) >= policy.ReviewsPerMonth) due++;
        return due;
    }

    private FixF02ReviewQuote F02QuoteStore(GameProject project, AIStudio developer, string store, bool remediation, bool relist = false)
    {
        var policy = F02StorePolicyFor(store);
        string owner = F02Owner(developer);
        var contract = policy.Contract;
        if (owner == store) contract = contract with { Annual = 0, Listing = 0, Certification = 0, Resubmission = 0 };
        bool waived = contract.Listing > 0 && policy.WaiveListingUpToEmployees > 0 &&
            (developer?.EmployeeCount ?? _empMgr.Employees.Count) <= policy.WaiveListingUpToEmployees;
        if (waived) contract = contract with { Listing = 0 };
        var quote = F02.Quote(owner, project.DesktopId, project.DesktopId, F02StoreRoute(store), store, GameMonth,
            F02Cash(developer), contract, project.BugCount, F02Age(project, F02Plan(project)), remediation,
            F02Balance, F02StoreEarliest(store, policy), delisted: relist);
        return quote with { RecoveryCopies = F02.Recovery(owner, project.DesktopId, store)?.CopiesRequired ??
            (quote.Listing > 0 ? policy.RecoveryCopies : 0), ListingWaived = waived };
    }

    internal FixF02ReviewQuote FixF02PreviewStoreApplication(GameProject project, bool remediation = false, bool relist = false)
    {
        if (!HasIndustryCampaign || project?.IsReleased != true || !_devMgr.ReleasedGameSources().Contains(project) ||
            !CommerceOperating("store") || !B02CanUseStore(project, Distribution, F02Player) || ModDecisionReadOnly) return null;
        return F02QuoteStore(project, null, F02Player, remediation, relist);
    }

    internal string FixF02PreviewStoreSubmission(GameProject project, bool remediation = false, bool relist = false)
    {
        var quote = FixF02PreviewStoreApplication(project, remediation, relist);
        return quote == null || quote.Status == FixF02ReviewStatus.Approved
            ? Loc.Tr(FixF02Text.Key("unavailable")) : FixF02Text.Localize(quote.BlockKey);
    }

    internal string FixF02SubmitStoreApplication(GameProject project, bool remediation = false, bool relist = false)
    {
        if (FixF02PreviewStoreSubmission(project, remediation, relist) is { } blocker) return blocker;
        var quote = FixF02PreviewStoreApplication(project, remediation, relist);
        return F02Submit(quote, null) ? null : Loc.Tr(FixF02Text.Key("unavailable"));
    }

    internal IReadOnlyList<FixF02ReviewReceipt> FixF02StoreApplications() => !HasIndustryCampaign ? [] :
        F02.Reviews.Values.Where(r => r.Quote.Route == F02StoreRoute(F02Player))
            .OrderBy(r => r.Quote.DueMonth).ThenBy(r => r.Quote.Build, StringComparer.Ordinal).ToArray();

    internal string FixF02PreviewStoreDecision(string owner, string build, FixF02ReviewDecision decision)
    {
        if (!HasIndustryCampaign || !CommerceOperating("store") || ModDecisionReadOnly || !Enum.IsDefined(decision) ||
            owner == null || build == null || F02.Receipt(owner, build, F02StoreRoute(F02Player)) is not { } row)
            return Loc.Tr(FixF02Text.Key("unavailable"));
        var expected = decision == FixF02ReviewDecision.Delist ? FixF02ReviewStatus.Approved : FixF02ReviewStatus.Pending;
        return row.At(GameMonth) == expected ? null : Loc.Tr(FixF02Text.Key("unavailable"));
    }

    internal bool FixF02DecideStoreApplication(string owner, string build, FixF02ReviewDecision decision) =>
        FixF02PreviewStoreDecision(owner, build, decision) == null && F02.Decide(owner, build, F02StoreRoute(F02Player), F02Player, GameMonth, decision);

    private bool F02StoreListed(GameProject product, AIStudio developer, string store) =>
        F02ApprovalActive(F02Owner(developer), product.DesktopId, F02StoreRoute(store), GameMonth);

    private bool F02StoreListed(CommerceRivalGame game, string store)
    {
        var product = new StudioGameSeller(this, _competitor, game.Owner, game.Release).Product();
        return F02StoreListed(product, game.Owner, store);
    }

    internal IReadOnlyList<FixF02ListingRecovery> FixF02StoreRecoveries() => !HasIndustryCampaign ? [] :
        F02.Recoveries.Values.Where(row => row.Store == F02Player || row.Owner == F02Player).ToArray();

    private sealed record F02StoreSale(string Owner, string Work, double Copies);

    internal void FixF02RecordSettledStoreSales(GameProject game, AIStudio developer, GameTradeClose close)
    {
        if (!HasIndustryCampaign || F02.Recoveries.Count == 0) return;
        string owner = F02Owner(developer);
        foreach (var channel in close.Lines.Where(line => line.Route == GameTradeRoute.DigitalStore && line.Paid > 0)
            .GroupBy(line => line.ChannelOwner))
        {
            var operatorStudio = channel.Key == PlayerGamePayee ? null : GameTradeStudio(channel.Key);
            if (operatorStudio == null && channel.Key != PlayerGamePayee) continue;
            if (F02.Recovery(owner, game.DesktopId, F02Owner(operatorStudio)) is { RefundedMonth: null })
                F02BookStoreSales(operatorStudio, [new(owner, game.DesktopId, channel.Sum(line => (double)line.Paid))]);
        }
    }

    private void F02BookStoreSales(AIStudio operatorStudio, IReadOnlyList<F02StoreSale> sales)
    {
        if (ModDecisionReadOnly) return;
        string store = F02Owner(operatorStudio);
        foreach (var sale in sales)
            if (F02.Recovery(sale.Owner, sale.Work, store) is { RefundedMonth: null } row)
                F02.UpdateRecovery(row with { Copies = row.Copies + sale.Copies });
        foreach (var row in F02.Recoveries.Values.Where(r => r.Store == store && r.RefundedMonth == null &&
            r.Copies >= r.CopiesRequired).OrderBy(r => r.Work, StringComparer.Ordinal).ToArray())
        {
            if (row.Owner != F02Player && !_competitor.Studios.Any(s => F02Rival(s) == row.Owner)) continue;
            if (!F02Pay(operatorStudio, row.Fee, row.Work)) continue;
            F02.UpdateRecovery(row with { RefundedMonth = GameMonth });
            F02Credit(row.Owner, row.Fee, row.Work);
        }
    }

    private void F02UpdateStore(IndustryCommerceState state, CommerceMarket market, AIStudio operatorStudio = null)
    {
        if (market == null || ModDecisionReadOnly) return;
        string store = F02Owner(operatorStudio);
        var policy = F02StorePolicyFor(store);
        int added = 0;
        void Invite(GameProject project, AIStudio developer, double buyers)
        {
            if (added >= policy.ReviewsPerMonth || !B02CanUseStore(project, state, store)) return;
            var quote = F02QuoteStore(project, developer, store, false);
            if (quote.Status is FixF02ReviewStatus.Approved or FixF02ReviewStatus.Pending or FixF02ReviewStatus.Delisted) return;
            if (quote.Owner == store)
            {
                if ((developer != null || F02Plan(project).Automatic) && F02Submit(quote, developer)) added++;
                return;
            }
            if (developer == null)
            {
                if (F02.B02StoreInvitations.Any(i => i.Store == store && i.Build == project.DesktopId)) return;
                F02.B02StoreInvitations.Add(new(store, project.DesktopId, GameMonth + F02Balance.B02StoreInvitationMonths));
                added++;
                return;
            }
            if (quote.Status == FixF02ReviewStatus.Rejected) quote = F02QuoteStore(project, developer, store, true);
            var pricing = GameReleasePricing.At(project, project.Market, GameMonth);
            double monthlyNet = buyers * Math.Clamp(state.LastShare, 0, 1) * pricing.UnitValue * (1 - Math.Clamp(state.Fee / 100d, 0, 1));
            if (quote.FindingKey == null && B02StoreApplicationWorthwhile(quote, monthlyNet, F02Cash(developer),
                project.SalesLifetimeMonths - project.MonthsOnMarket) && F02Submit(quote, developer)) added++;
        }
        foreach (var row in market.Games) Invite(row.Product, null, row.Buyers);
        foreach (var row in market.Rivals.OrderByDescending(r => r.Buyers))
        {
            if (added >= policy.ReviewsPerMonth) break;
            var product = new StudioGameSeller(this, _competitor, row.Owner, row.Release).Product();
            Invite(product, row.Owner, row.Buyers);
        }
    }
}
