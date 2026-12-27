using System;
using System.Collections.Generic;
using System.Linq;

public sealed record B02StoreInvitation(string Store, string Build, int ExpiresMonth, bool B02Declined = false);

public sealed partial class FixF02PublicationState
{
    public List<B02StoreInvitation> B02StoreInvitations { get; set; } = new();
    public bool B02AccountsRestored { get; set; }

    internal static bool B02AccountRoute(string route) => route != null &&
        !route.StartsWith("rating/", StringComparison.Ordinal) && !route.StartsWith("permit/", StringComparison.Ordinal);

    internal void B02RestoreAccounts()
    {
        if (B02AccountsRestored) return;
        foreach (var receipt in History.Where(r => B02AccountRoute(r.Quote.Route)).OrderBy(r => r.Quote.DueMonth))
        {
            var q = receipt.Quote;
            if (Account(q.Owner, q.Route) == null) Enroll(new(q.Owner, q.Route, q.Recipient, q.DueMonth + 12));
        }
        B02AccountsRestored = true;
    }
}

public partial class GameManager
{
    internal IReadOnlyList<B02StoreInvitation> B02PlayerStoreInvitations() => !HasIndustryCampaign ? [] :
        F02.B02StoreInvitations.Where(i => !i.B02Declined && i.ExpiresMonth > GameMonth).ToArray();

    private bool B02CanUseStore(GameProject project, IndustryCommerceState state, string store) =>
        B02GameRoutes(project).Any(route => IndustryCommerceModel.Compatible(state.Platform, route.Form) &&
            (state.Platform != "closed" || route.Target != null && F02PlatformOwner(route.Target) == store) &&
            B02GameMedia(project, route.Form, route.Target, F02Plan(project), GameMonth).Any(m => m.Medium == FixF02Medium.Digital));

    internal FixF02ReviewQuote B02PreviewStoreInvitation(B02StoreInvitation invitation, bool remediation = false)
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly || invitation == null || invitation.B02Declined || invitation.ExpiresMonth <= GameMonth ||
            !F02.B02StoreInvitations.Contains(invitation)) return null;
        var developer = _devMgr.ReleasedGameSources().FirstOrDefault(g => g.DesktopId == invitation.Build);
        var studio = _competitor.OperatingStudios.FirstOrDefault(s => F02Rival(s) == invitation.Store);
        var state = studio == null ? null : FindRivalFirm(studio.Name)?.EntrantCommerce?.Channels;
        if (developer == null || state?.Trials.GetValueOrDefault("store") is not { Paused: false, Failed: < 0, Joined: >= 0 } trial ||
            trial.LastOperated < Math.Max(Math.Max(GameMonth - 1, state.LastMonth), trial.Joined) ||
            !B02CanUseStore(developer, state, invitation.Store)) return null;
        return F02QuoteStore(developer, null, invitation.Store, remediation);
    }

    internal string B02AcceptStoreInvitation(B02StoreInvitation invitation, FixF02ReviewQuote preview, bool remediation = false)
    {
        var live = B02PreviewStoreInvitation(invitation, remediation);
        if (live == null || live != preview) return Loc.Tr(FixF02Text.Key("unavailable"));
        if (live.BlockKey != null) return FixF02Text.Localize(live.BlockKey);
        if (!F02Submit(live, null)) return Loc.Tr(FixF02Text.Key("unavailable"));
        F02.B02StoreInvitations.Remove(invitation);
        return null;
    }

    internal bool B02DeclineStoreInvitation(B02StoreInvitation invitation)
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly || invitation == null || invitation.B02Declined || invitation.ExpiresMonth <= GameMonth) return false;
        var index = F02.B02StoreInvitations.IndexOf(invitation);
        if (index < 0) return false;
        F02.B02StoreInvitations[index] = invitation with { B02Declined = true };
        return true;
    }

    private static bool B02StoreApplicationWorthwhile(FixF02ReviewQuote quote, double monthlyNet, long available, int remaining) =>
        quote.BlockKey == null && available >= quote.Total * F02Balance.B02StoreApplicationReserve &&
        monthlyNet > 0 && monthlyNet * Math.Clamp(remaining, 0, 12) * F02Balance.B02StoreIncrementalShare > quote.Total;
}
