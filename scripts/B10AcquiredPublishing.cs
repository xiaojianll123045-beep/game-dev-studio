using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed partial record FixF26Subsidiary
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<long, FixF17PublishingAccount> B10GameFunding { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, long> B10DeferredFundingTitles { get; init; }
}

public partial class GameManager
{
    private void B10ClosePlayerPublishingTransfer(AIStudio issuer, Dictionary<long, FixF17PublishingAccount> funding)
    {
        foreach (var (id, account) in Industry.GamePublishingFinance)
            if (funding?.ContainsValue(account) != true)
                F17CreditStudioParty(account.Counterparty, account.Cancel(), StudioCashKind.Contract, "publishing/refund/" + id);
        Industry.GamePublishingFinance.Clear();

        // Close the first-look framework at change of control, releasing any unearned retainer to the buyer's subsidiary.
        foreach (var (developer, framework) in Industry.StudioFrameworks)
            if (framework.Remaining > 0)
                issuer.PostCash(framework.Remaining, StudioCashKind.Contract, "publishing/framework-refund/" + developer,
                    exact: framework.Remaining);
        Industry.StudioFrameworks.Clear();
    }

    private FixF17PublishingAccount B10AcquiredFunding(AIStudio issuer, long serial) => HasIndustryCampaign
        ? Acquisition.Subsidiaries.Find(company => company.Name == issuer.Name)?.B10GameFunding?.GetValueOrDefault(serial) : null;

    internal bool B10HasAcquiredGameFunding(AIStudio issuer, long serial) => B10AcquiredFunding(issuer, serial) is { Closed: false };

    internal long B10PrepareAcquiredGameLaunch(AIStudio issuer, long serial)
    {
        if (B10AcquiredFunding(issuer, serial) is not { Closed: false, Launched: false } account) return 0;
        long accepted = account.AcceptMilestone();
        if (accepted > 0) issuer.PostCash(accepted, StudioCashKind.Contract, "publishing/milestone/" + serial, exact: accepted);
        account.Launch();
        return account.PromotionSpent;
    }

    internal static decimal? B10AcquiredPayoutExact(float amount) =>
        amount >= 0 && amount < (double)decimal.MaxValue ? (decimal)(double)amount : null;

    internal float B10SplitAcquiredGamePayout(AIStudio issuer, long serial, float gross)
    {
        if (B10AcquiredFunding(issuer, serial) is not { } account) return gross;
        float publisher = account.Allocate(gross);
        string source = "publishing/acquired/" + issuer.Name + "/" + serial;
        if (publisher > 0 && RivalStudio(account.Counterparty) is { } studio)
            ReceiveStudioRevenue(studio, publisher, StudioCashKind.Royalty, source, exact: B10AcquiredPayoutExact(publisher));
        else
            F17CreditStudioParty(account.Counterparty, publisher, StudioCashKind.Royalty, source);
        return gross - publisher;
    }

    private void B10CloseAcquiredGameFunding(FixF26Subsidiary company, AIStudio issuer)
    {
        if (company.B10GameFunding == null) return;
        foreach (var (serial, account) in company.B10GameFunding) {
            if (account.Closed || account.Launched) continue;
            var project = _competitor.UpcomingReleases.Find(row => row.studio == issuer && row.game.WorkSerial == serial);
            if (issuer.IsOperating && project.studio != null) {
                if (project.monthsUntil <= 1) {
                    long accepted = account.AcceptMilestone();
                    if (accepted > 0) issuer.PostCash(accepted, StudioCashKind.Contract, "publishing/milestone/" + serial, exact: accepted);
                }
                continue;
            }
            if (F17ArchivedTitlePending(issuer.Name, serial)) continue;
            F17CreditStudioParty(account.Counterparty, account.Cancel(), StudioCashKind.Contract, "publishing/refund/" + issuer.Name + "/" + serial);
        }
    }
}
