#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal readonly record struct DmRetailWorkSnapshot(int Month, long RepresentativeSplits, long InactiveLayers, long Decisions,
    long DecisionIndexBuilds, long DecisionIndexRows, long DecisionObservations,
    long ActivityBlocks, long ActivityBlocksSkipped, long ActivityRows);

internal sealed class DmRetailDiagnostics
{
    internal sealed class Counter
    {
        internal Dictionary<string, decimal> ProductReach { get; } = new(StringComparer.Ordinal);
        internal Dictionary<string, decimal> ProductIncompatible { get; } = new(StringComparer.Ordinal);
        internal Dictionary<string, decimal> ProductWallet { get; } = new(StringComparer.Ordinal);
        internal Dictionary<string, decimal> ProductOtherBlocks { get; } = new(StringComparer.Ordinal);
        internal decimal CandidateEvents, ReachedContacts, BuyerQualifications, Decisions, Delivered;
        internal decimal DenominatorPersonOffers, AwarePersonOffers, ConsideredPersonOffers;
        internal decimal Unreached, Unaware, Unconsidered, RejectedAfterConsideration, EligibleUnselected;
        internal decimal StockRequested, StockCapable, LegacyOrders, LegacyDelivered;
        internal bool StockObserved, LegacyOrdersObserved, LegacyDeliveryObserved;
        internal Dictionary<DmExposureBlock, decimal> Blocks { get; } = new();
    }
    internal static readonly DmExposureBlock[] BlockReasons = Enum.GetValues<DmExposureBlock>();
    internal Dictionary<(string Region, DmExposureProductKind Kind), Counter> Counters { get; } = new();
    private Dictionary<(string Region, string Product), DmExposureProductKind> _firstQuoteKind;
    internal long DecisionQuoteIndexBuilds, DecisionQuoteIndexRows, DecisionObservationRows;
    internal long ActivityQuoteBlocks, ActivityQuoteBlocksSkipped, ActivityQuoteRows;

    internal bool TryGetQuoteKind(DmRetailMonth retail, string region, string product, out DmExposureProductKind kind)
    {
        if (_firstQuoteKind == null)
        {
            _firstQuoteKind = new();
            foreach (var quote in retail.Offers.Values)
                _firstQuoteKind.TryAdd((quote.Region, quote.ProductId), quote.Kind);
            DecisionQuoteIndexBuilds++;
            DecisionQuoteIndexRows += retail.Offers.Count;
        }
        return _firstQuoteKind.TryGetValue((region, product), out kind);
    }
    internal Counter Get(DmExposureProductKind kind, string region = "all")
    {
        var key = (region ?? "unknown", kind);
        if (!Counters.TryGetValue(key, out var counter)) Counters.Add(key, counter = new());
        return counter;
    }
}

public partial class GameManager
{
    // Read on the month-close thread. The sampled work can still belong to an uncommitted month.
    internal DmRetailWorkSnapshot? ReadDmRetailWorkSnapshot()
    {
        var active = DynamicMarketMonth;
        if (active?.Retail is not { Diagnostics: { } diagnostics } retail) return null;
        return new DmRetailWorkSnapshot(active.Month, retail.RepresentativeSplits, retail.RepresentativeInactiveLayers,
            retail.RepresentativeDecisions, diagnostics.DecisionQuoteIndexBuilds, diagnostics.DecisionQuoteIndexRows,
            diagnostics.DecisionObservationRows, diagnostics.ActivityQuoteBlocks, diagnostics.ActivityQuoteBlocksSkipped,
            diagnostics.ActivityQuoteRows);
    }

    private static void ObserveDmRetailDecisions(DmRetailMonth retail, DmExposureResult result, string region)
    {
        if (retail.Diagnostics is not { } diagnostics) return;
        foreach (var observed in result.Observations)
        {
            diagnostics.DecisionObservationRows++;
            if (!diagnostics.TryGetQuoteKind(retail, region, observed.ProductId, out var kind)) continue;
            Accumulate(diagnostics.Get(kind));
            Accumulate(diagnostics.Get(kind, region));
            void Accumulate(DmRetailDiagnostics.Counter counter)
            {
                counter.CandidateEvents++;
                counter.DenominatorPersonOffers += observed.Denominator;
                counter.ReachedContacts += observed.Reached;
                counter.AwarePersonOffers += observed.Aware;
                counter.ConsideredPersonOffers += observed.Considered;
                counter.BuyerQualifications += observed.Eligible;
                counter.Decisions += observed.Selected;
                counter.Unreached += observed.Denominator - observed.Reached;
                counter.Unaware += observed.Reached - observed.Aware;
                counter.Unconsidered += observed.Aware - observed.Considered;
                counter.EligibleUnselected += Math.Max(0, observed.Eligible - observed.Selected);
                long rejected = Math.Max(0, observed.Considered - observed.Eligible);
                counter.RejectedAfterConsideration += rejected;
                counter.ProductReach[observed.ProductId] = counter.ProductReach.GetValueOrDefault(observed.ProductId) + observed.Reached;
                if (observed.Block == DmExposureBlock.None || rejected == 0) return;
                if ((observed.Block & DmExposureBlock.Incompatible) == DmExposureBlock.Incompatible) counter.ProductIncompatible[observed.ProductId] =
                    counter.ProductIncompatible.GetValueOrDefault(observed.ProductId) + rejected;
                if ((observed.Block & DmExposureBlock.Wallet) == DmExposureBlock.Wallet) counter.ProductWallet[observed.ProductId] =
                    counter.ProductWallet.GetValueOrDefault(observed.ProductId) + rejected;
                var other = observed.Block & ~(DmExposureBlock.Incompatible | DmExposureBlock.Wallet);
                if (other != DmExposureBlock.None) counter.ProductOtherBlocks[observed.ProductId] =
                    counter.ProductOtherBlocks.GetValueOrDefault(observed.ProductId) + rejected;
                foreach (var reason in DmRetailDiagnostics.BlockReasons)
                    if (reason != DmExposureBlock.None && (observed.Block & reason) == reason)
                        counter.Blocks[reason] = counter.Blocks.GetValueOrDefault(reason) + rejected;
            }
        }
    }

    internal void ObserveDmRetailInventory(DmExposureProductKind kind, int requested, int stockCapable)
    {
        if (DynamicMarketMonth?.Retail?.Diagnostics is not { } diagnostics) return;
        var counter = diagnostics.Get(kind);
        counter.StockObserved = true;
        counter.StockRequested += requested;
        counter.StockCapable += stockCapable;
    }

    internal void ObserveDmRetailLegacy(DmExposureProductKind kind, int? orders, int? delivered)
    {
        if (DynamicMarketMonth?.Retail?.Diagnostics is not { } diagnostics) return;
        var counter = diagnostics.Get(kind);
        if (orders is int attempted) { counter.LegacyOrdersObserved = true; counter.LegacyOrders += attempted; }
        if (delivered is int paid) { counter.LegacyDeliveryObserved = true; counter.LegacyDelivered += paid; }
    }

    private void PublishDmRetailDiagnostics(DmCoreMonth active)
    {
        if (active.Retail.Diagnostics is not { } diagnostics || Kernel.InFlight != active.Month) return;
        var retail = active.Retail;
        string representativeWork = FormattableString.Invariant($"DM_RETAIL_WORK month={active.Month} representativeSplits={retail.RepresentativeSplits} inactiveLayers={retail.RepresentativeInactiveLayers} decisions={retail.RepresentativeDecisions}");
        PublishAfterMonth(() => GD.Print(representativeWork));
        string quoteWork = FormattableString.Invariant($"DM_RETAIL_QUOTE_WORK month={active.Month} decisionIndexBuilds={diagnostics.DecisionQuoteIndexBuilds} decisionIndexRows={diagnostics.DecisionQuoteIndexRows} decisionObservations={diagnostics.DecisionObservationRows} activityBlocks={diagnostics.ActivityQuoteBlocks} activityBlocksSkipped={diagnostics.ActivityQuoteBlocksSkipped} activityRows={diagnostics.ActivityQuoteRows}");
        PublishAfterMonth(() => GD.Print(quoteWork));
        foreach (var kind in Enum.GetValues<DmExposureProductKind>()) diagnostics.Get(kind);
        foreach (var ((region, kind), counter) in diagnostics.Counters.OrderBy(pair => pair.Key.Region, StringComparer.Ordinal).ThenBy(pair => pair.Key.Kind))
        {
            string Number(decimal n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string Optional(bool observed, decimal n) => observed ? Number(n) : "unknown";
            string blocks = counter.CandidateEvents == 0 ? "unknown" : counter.Blocks.Count == 0 ? "none" :
                string.Join(",", counter.Blocks.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}:{Number(pair.Value)}"));
            string ByProduct(Dictionary<string, decimal> values) => values.Count == 0 ? "unknown" : string.Join(",", values.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}:{Number(pair.Value)}"));
            string line = FormattableString.Invariant($"DM_RETAIL_DIAGNOSTICS month={active.Month} phase=committed kind={kind} region={region} candidateEvents={counter.CandidateEvents} reachedPersonOffers={counter.ReachedContacts} eligiblePersonOffers={counter.BuyerQualifications} selectedPersonOffers={counter.Decisions} blockedPersonOffers={blocks} uniquePeople=unknown") +
                $" stockRequestedUnits={Optional(counter.StockObserved, counter.StockRequested)} stockCapableUnits={Optional(counter.StockObserved, counter.StockCapable)}" +
                $" legacyOrders={Optional(counter.LegacyOrdersObserved, counter.LegacyOrders)} legacyPaidUnits={Optional(counter.LegacyDeliveryObserved, counter.LegacyDelivered)} dynamicPaidOrFreeUnits={Optional(region == "all" || counter.Delivered > 0, counter.Delivered)}";
            line += $" productReached={ByProduct(counter.ProductReach)} productIncompatible={ByProduct(counter.ProductIncompatible)} productWallet={ByProduct(counter.ProductWallet)} productOtherBlocks={ByProduct(counter.ProductOtherBlocks)}";
            // Pull deduplicates alternate quotes by license scope and seat within this layer decision.
            // The same member can appear against multiple scopes and again in another round.
            line += FormattableString.Invariant($" candidateDedup=licenseScope+seatPerLayerDecision denominatorPersonOffers={counter.DenominatorPersonOffers} awarePersonOffers={counter.AwarePersonOffers} consideredPersonOffers={counter.ConsideredPersonOffers}");
            line += FormattableString.Invariant($" unreachedPersonOffers={counter.Unreached} unawarePersonOffers={counter.Unaware} unconsideredPersonOffers={counter.Unconsidered} rejectedAfterConsiderationPersonOffers={counter.RejectedAfterConsideration} eligibleUnselectedPersonOffers={counter.EligibleUnselected} blockFlagsOverlap=true");
            PublishAfterMonth(() => GD.Print(line));
        }
    }
}
#endif
