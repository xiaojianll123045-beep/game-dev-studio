using System;
using System.Collections.Generic;

public partial class GameManager
{
    private static bool DmBoundedRetailEnabled => Environment.GetEnvironmentVariable("GDT_BOUNDED_RETAIL") != "0";

    private sealed class DmRetailCohortBudget(DmCoreMonth active, int round)
    {
        // Shelf exposure is shared by at most 32 stable representatives per original market group.
        // Exact profiles beneath a representative still determine affordability and eligibility.
        private const uint RepresentativeMask = 31;
        private readonly Dictionary<DmCohortGroup, Int128> _wholeLayerCarry = new();

        internal string Representative(DmRetailLayer buyer)
        {
            var span = DmCountryUnits.Households(buyer.Layer)[0];
            uint slot = SlotHash(span.SourceId, span.Start) & RepresentativeMask;
            return DmExposurePools.Key("household-retail-v2", buyer.Group.Id, DmExposurePools.Number(slot));
        }

        private static uint SlotHash(string source, long start)
        {
            uint hash = 2166136261U;
            foreach (char c in source) hash = unchecked((hash ^ c) * 16777619U);
            return unchecked((uint)IndustryReplayState.Mix(hash ^ (ulong)start));
        }

        internal DmExposureRandom Draw(DmRetailLayer buyer)
        {
            var span = DmCountryUnits.Households(buyer.Layer)[0];
            ulong seed = unchecked(((ulong)(uint)active.Seed << 32) | (uint)active.Month);
            ulong slot = ((ulong)SlotHash(span.SourceId, span.Start) << 32) | (uint)round;
            return new(IndustryReplayState.Mix(seed ^ slot));
        }

        // Carry rounding error across the original group in this pass. Save/Use each
        // commit on a whole existing layer and cannot create new persistent layers.
        internal bool TakeWhole(DmRetailLayer buyer, long wanted, ref DmExposureRandom random)
        {
            long count = buyer.Layer.Count;
            if (wanted == 0) return false;
            if (wanted == count) return true;
            if (!_wholeLayerCarry.TryGetValue(buyer.Group, out var carry))
                carry = (Int128)random.Below(count) - count / 2;
            Int128 adjusted = carry + wanted;
            bool take = adjusted * 2 >= count;
            _wholeLayerCarry[buyer.Group] = adjusted - (take ? count : 0);
            return take;
        }
    }

    private void ApplyBoundedDmRetailActions(DmCoreMonth active, DmRetailLayer buyer,
        List<(DmExposureAction Action, long Count)> slices, int round, DmRetailLayerIndices layerIndices,
        DmRetailCohortBudget budget)
    {
        long whole = 0, purchases = 0;
        foreach (var (action, count) in slices)
        {
            if (IsWholeAction(action)) whole = checked(whole + count);
            else if (IsPurchase(action)) purchases = checked(purchases + count);
        }
        if (whole == 0 && purchases == 0) return;

        var random = budget.Draw(buyer);
        if (budget.TakeWhole(buyer, whole, ref random))
        {
            var action = Pick(whole, selectWhole: true, ref random);
            var layer = buyer.Layer;
            if (action.Kind == DmExposureActionKind.Save)
            {
                var target = active.Retail.Offers[action.SaveTargetOfferId];
                int slot = layerIndices.For(buyer.Group).GetValueOrDefault(layer, -1);
                if (slot < 0) throw new InvalidOperationException("Stale saving cohort");
                RecordDmHardwareSavingsIntent(buyer.Group, layer, layer.Count, target.ProductId, round, slot);
            }
            else if (DmRetailPlayableOffer(buyer.Group, layer, action) is { } played)
                UseDmRetailProduct(active, buyer, played, layer.Count, round, action.Id, layerIndices);
            return;
        }

        if (purchases == 0) return;
        var chosen = Pick(purchases, selectWhole: false, ref random);
        var offer = active.Retail.Offers[chosen.Options[0].Offer.OfferId];
        // One exclusive order per layer, limited to the originally selected purchase quantity.
        // Checkout caps by stock and creates exact payer/entitlement spans only for delivered units.
        var key = (offer.Region, offer.ProductId);
        if (!active.Retail.Intents.TryGetValue(key, out var intents)) active.Retail.Intents.Add(key, intents = new());
        intents.Add(new(new(buyer.Group, buyer.Layer), offer, purchases, round));

        bool IsWholeAction(DmExposureAction action) => action.Kind == DmExposureActionKind.Use ||
            round == 0 && action.Kind == DmExposureActionKind.Save && buyer.Layer.HardwareSavingRoomMinor > 0 &&
            action.SaveTargetOfferId != null && active.Retail.Offers.TryGetValue(action.SaveTargetOfferId, out var target) &&
            target is { Kind: DmExposureProductKind.Hardware, OnSale: true, HouseholdRetail: true };

        static bool IsPurchase(DmExposureAction action) =>
            action.Kind == DmExposureActionKind.Purchase && action.Options.Count > 0;

        DmExposureAction Pick(long total, bool selectWhole, ref DmExposureRandom draw)
        {
            long position = draw.Below(total);
            foreach (var (action, count) in slices)
            {
                if (selectWhole ? !IsWholeAction(action) : !IsPurchase(action)) continue;
                if (position < count) return action;
                position -= count;
            }
            throw new InvalidOperationException("Retail representative action count did not reconcile");
        }
    }
}
