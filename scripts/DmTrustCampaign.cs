using System.Collections.Generic;

public partial class GameManager
{
    // Adapt only published promises, media items and independently observable previews.
    // Underlying product quality belongs in post-use evidence, never in this feed.
    internal bool PublishDmTrustSignal(DmTrustSignal signal) =>
        HasIndustryCampaign && DmTrust.PublishSignal(DynamicMarket.Trust, signal);

    internal DmTrustExpectation ReadDmTrustExpectation(DmTrustContext context,
        IReadOnlyList<DmTrustIdentity> identities, string workId) =>
        DynamicMarketMonth?.Trust?.Expect(context, identities, workId: workId);

    internal bool RecordDmTrustFeedback(DmTrustEvidence evidence, IEnumerable<DmTrustRoute> routes) =>
        DynamicMarketMonth is { } active && evidence != null && evidence.ObservedMonth == active.Month &&
        DmTrust.Enqueue(DynamicMarket.Trust, evidence, routes);
}
