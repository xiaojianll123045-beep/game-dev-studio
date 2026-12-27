#if DM_SAVINGS_PROBE
using System;
using System.Linq;
using System.Text.Json;
using static CountryFundingProbe;

internal static class PotentialPurchaseProbe
{
    internal static void Verify()
    {
        Require(Run(restore: false) == Run(restore: true), "First purchase and original-household refund replay after archive restore");
        Console.WriteLine("PASS potential first purchase, funding ceiling and original-household refund");
    }

    private static string Run(bool restore)
    {
        var manager = Create();
        var state = manager.DynamicMarket.Cohorts;
        long residents = state.Groups.Sum(group => group.Count);
        var first = HouseholdWallet.Open([120 * residents, 0, 0], 0);
        manager.OpenCountryProbe(1, first);
        var group = state.Groups.Single(g => g.EconomyId == "AUS" && DmCountryUnits.IsOpeningPotentialPopulation(g));
        var parent = group.Layers.OrderByDescending(layer => layer.HardwareSavingRoomMinor).First();
        var (saver, others) = DmCohortService.Split(parent, 1, 147, 1, "first-purchase", 0, "save");
        group.Layers.Remove(parent);
        group.Layers.Add(saver);
        if (others != null) group.Layers.Add(others);
        long deposit = saver.HardwareSavingRoomMinor;
        long price = deposit + deposit / 2;
        long ordinary = price - deposit;
        Require(deposit >= 2, "Australian potential slot has positive first-purchase funding");
        var slot = DmCountryUnits.Households(saver).Single();
        var purchase = new DmCohortAction(price, 0, UseHardwareSavings: true,
            AddDevice: new("first", "PC"), Grant: new("right-first", "included", "primary", "first", 2));
        Require(saver.Devices.Count == 0 && saver.HardwareSavingsMinor == 0 &&
            !DmCohortService.TryQuoteActionPayment(saver, purchase, out _), "No gifted first device and no affordable M1 order");
        var offer = new DmExposureOffer("first-quote", "pc", "machine", "hardware", price, DmExposureProductKind.Hardware)
            { PlatformId = "PC", ExpectedValue = 1 };
        bool intent = false;
        for (ulong seed = 1; seed <= 128 && !intent; seed++)
        {
            var pool = DmExposurePools.Freeze(seed, 1, [new(offer, group.EconomyId, DmExposureSource.PhysicalShelf)]);
            var decision = DmExposureDecision.Decide(pool, new(saver.Id, group.EconomyId, saver.Count, saver.AvailableMinor, 180)
                { KnowsProduct = _ => true, Fit = _ => 1 }, 0, _ => DmExposureEligibility.Allowed);
            intent = decision.Actions.Any(action => action.SaveTargetOfferId == offer.OfferId && action.Count == 1);
        }
        Require(intent, "Production exposure yields a fixed deterministic targeted saving draw");
        manager.RecordDmHardwareSavingsIntent(group, saver, 1, offer.OfferId, 0);
        Require(GameManager.ApplyDmHardwareSavings(first, group, saver, 1) == deposit && first.HardwareSavingsClosing == deposit &&
            saver.HardwareSavingsMinor == 0 && saver.HardwareSavingsPendingMinor == deposit, "Earned first month deposit");
        Require(GameManager.ApplyDmHardwareSavings(first, group, saver, 1) == 0, "Deposit replay does not charge again");

        var second = HouseholdWallet.Open([120 * residents, 0, 0], 0, first.HardwareSavingsClosing, 1);
        manager.OpenCountryProbe(2, second);
        saver = Find(group, slot);
        Require(DmCohortService.TryQuoteActionPayment(saver, purchase, out var paid) && paid == new DmUnitCashPayment(ordinary, deposit),
            "Only earned savings plus same-household ordinary funds buy the first device");
        Require(group.Layers.Where(layer => layer != saver).All(layer => !DmCohortService.TryQuoteActionPayment(layer, purchase, out _)),
            "Neighbouring households cannot spend the deposit");
        var shortage = DmCohortService.PlanFulfilment(saver, 1, 0, purchase, 147, 2, "first-purchase", 0, "first");
        Require(shortage.Units == 0 && shortage.Blocked.HardwareSavingsMinor == deposit, "No-stock action does not debit savings");
        var result = DmCohortService.PlanFulfilment(saver, 1, 1, purchase, 147, 2, "first-purchase", 0, "first");
        Require(result.Units == 1 && result.Delivered.Devices.ContainsKey("first") && result.Delivered.HardwareSavingsMinor == 0,
            "Only selected household receives the PC");
        second.Post(HouseholdUse.Hardware, "payment", new(price, 0, 0, null, deposit));
        bool rejected = false;
        try { second.Post(HouseholdUse.Hardware, "overdraft", new(second.Available(HouseholdUse.Hardware) + 1, 0, 0, null)); }
        catch (InvalidOperationException) { rejected = true; }
        Require(rejected && second.HardwareSavingsClosing == 0, "Authoritative region rejects overspend");
        group.Layers[group.Layers.IndexOf(saver)] = result.Delivered;
        var receipt = new DmRetailReceipt("first", "pc", "hardware", 2, 1, price)
        {
            HardwareId = "pc", Region = "AU", RegionalPaymentId = "payment", CashUse = DmUnitCashUse.Hardware,
            Payers = [new(group.EconomyId, group.CurrencyId, slot, ordinary, deposit)],
        };
        DmCohortService.PackSavings(state);
        if (restore)
        {
            var loaded = JsonSerializer.Deserialize<DmCohortState>(JsonSerializer.Serialize(state));
            state.Groups = loaded.Groups;
            receipt = JsonSerializer.Deserialize<DmRetailReceipt>(JsonSerializer.Serialize(receipt));
        }
        var third = HouseholdWallet.Open([120 * residents, 0, 0], 0);
        manager.SetCountryProbePeriod(3, third);
        manager.RefundCountryProbe(receipt, "original-return", 3);
        DmCohortService.MaterializeSavings(state);
        group = state.Groups.Single(candidate => candidate.Id == group.Id);
        var original = Find(group, slot);
        Require(original.OrdinaryRefundCarry?.Hardware == ordinary && original.HardwareSavingsDeferredRefundMinor == deposit &&
            original.Devices.Count == 0 && DmCohortService.HasLicense(original, "included", "primary", 3) == DmCohortEligibility.No,
            "Production refund credits and revokes only the original first purchaser");
        Require(group.Layers.Where(layer => layer != original).All(layer => layer.OrdinaryRefundCarry == null &&
            layer.HardwareSavingsDeferredRefundMinor == 0) && third.HardwareRefunds.Count == 1 &&
            third.HardwareOrdinaryRefundCents == ordinary && third.HardwareSavingsDeferredRefundCents == deposit, "Refund matches the sole regional posting");
        manager.OpenCountryProbe(3, third);
        original = Find(group, slot);
        Require(original.HardwareSavingsMinor == 0 && original.HardwareSavingsPendingMinor == deposit &&
            original.CashByUse?.Hardware >= ordinary, "Original ordinary refund is carried once and savings remain pending");
        return JsonSerializer.Serialize(new { state, first, second, third });
    }

    private static DmCohortLayer Find(DmCohortGroup group, DmCountryHouseholdSpan slot) => group.Layers.Single(layer =>
        DmCountryUnits.Households(layer).Any(span => span.SourceId == slot.SourceId && span.Start <= slot.Start && span.End >= slot.End));
}
#endif
