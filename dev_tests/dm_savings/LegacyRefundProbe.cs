#if DM_SAVINGS_PROBE
using System;
using System.Linq;
using System.Text.Json;

internal static class LegacyRefundProbe
{
    internal static void Verify()
    {
        var oldSpan = new DmCountryHouseholdSpan("legacy-source", 4, 2);
        var neighbourSpan = new DmCountryHouseholdSpan("neighbour", 0, 1);
        var entitlement = new DmCohortEntitlement("right", "game-license", "primary", "legacy-receipt", 1);
        var merged = new DmCohortLayer
        {
            Id = "merged-after-close",
            Count = 3,
            WalletMinor = 240,
            HouseholdSpans = [neighbourSpan, oldSpan],
            Entitlements = { [entitlement.Id] = entitlement }
        };
        var group = new DmCohortGroup { Id = "legacy-group", EconomyId = "AUS", CurrencyId = "AUD", Layers = [merged] };
        var receipt = new DmRetailReceipt("legacy-receipt", "pc", "hardware", 1, 2, 100)
        {
            Region = "AU",
            CashUse = DmUnitCashUse.Hardware,
            Payers = [new("AUS", "AUD", oldSpan, 40, 60)]
        };

        Require(!group.Layers.Any(layer => layer.Id == "legacy-source"), "Month-end merge removes the old physical layer id");
        var payer = receipt.Payers.Single();
        var located = group.Layers.Single(layer => DmCountryUnits.Households(layer).Any(span => span.SourceId == payer.Household.SourceId &&
            span.Start <= payer.Household.Start && span.End >= payer.Household.End));
        Require(located.Id == "merged-after-close" && located.Count == 3, "Receipt payer resolves through the original household span after merge");
        Require(located.Devices.Count == 0 && located.Entitlements["right"].OrderId == receipt.Id, "Legacy household has no device entitlement but keeps historical order reference");
        Require(DmCohortService.RevokeOrderRights(located, receipt.Id, 3), "Refund consumes the historical order reference");
        Require(located.Entitlements["right"].RevokedMonth == 3, "Refund revokes the original entitlement on the merged layer");

        var payment = new DmUnitCashPayment(payer.OrdinaryMinorPerUnit, payer.SavingsMinorPerUnit);
        Require(payment == new DmUnitCashPayment(40, 60), "Receipt preserves the original ordinary and savings wallet split");
        var ordinary = DmUnitCash.Refund(payment, 0, 55);
        var savings = DmUnitCash.Refund(payment, 55, 45);
        Require(ordinary == new DmUnitCashPayment(0, 55) && savings == new DmUnitCashPayment(40, 5), "Cross-month refund amount preserves the payer wallet split");

        var reloaded = JsonSerializer.Deserialize<DmCohortGroup>(JsonSerializer.Serialize(group));
        var reloadedLayer = reloaded.Layers.Single();
        var reloadedPayer = receipt.Payers.Single();
        Require(DmCountryUnits.Households(reloadedLayer).Any(span => span.SourceId == reloadedPayer.Household.SourceId &&
            span.Start <= reloadedPayer.Household.Start && span.End >= reloadedPayer.Household.End), "Pack/read retains the original payer span");
        Require(reloadedLayer.Entitlements["right"].RevokedMonth == 3, "Pack/read retains refund revocation");
        VerifyMixedExplicitImplicitPacking();
        Console.WriteLine("PASS legacy receipt payer span, merged layer, order refund and wallet split population=3 refund=100");
    }

    private static void VerifyMixedExplicitImplicitPacking()
    {
        VerifyPackedCase("mixed", new DmCohortLayer
        { Id = "old-explicit", Count = 2, WalletMinor = 100, HouseholdSpans = [new("legacy-source", 10, 2)] },
            new DmCohortLayer { Id = "old-implicit", Count = 3, WalletMinor = 100 },
            expectedSources: ["legacy-source", "old-implicit"], expectedPeople: 5);

        VerifyPackedCase("implicit",
            new DmCohortLayer { Id = "implicit-a", Count = 2, WalletMinor = 100 },
            new DmCohortLayer { Id = "implicit-b", Count = 3, WalletMinor = 100 },
            expectedSources: ["implicit-a", "implicit-b"], expectedPeople: 5);

        VerifyPackedCase("explicit-control",
            new DmCohortLayer { Id = "safe-a", Count = 2, WalletMinor = 100, HouseholdSpans = [new("safe-source", 0, 1), new("safe-source", 1, 1)] },
            new DmCohortLayer { Id = "safe-b", Count = 3, WalletMinor = 100, HouseholdSpans = [new("safe-source", 2, 3)] },
            expectedSources: ["safe-source"], expectedPeople: 5);
    }

    private static void VerifyPackedCase(string id, DmCohortLayer first, DmCohortLayer second, string[] expectedSources, long expectedPeople)
    {
        var state = new DmCohortState { Groups = [new DmCohortGroup { Id = id, EconomyId = "AUS", CurrencyId = "AUD", Layers = [first, second] }] };
        var payer = new DmCountryHouseholdSpan(DmCountryUnits.Households(first).Single().SourceId,
            DmCountryUnits.Households(first).Single().Start, 1);
        DmCohortService.PackSavings(state);
        var reloaded = JsonSerializer.Deserialize<DmCohortState>(JsonSerializer.Serialize(state));
        DmCohortService.MaterializeSavings(reloaded);
        var group = reloaded.Groups.Single();
        var spans = group.Layers.SelectMany(DmCountryUnits.Households).ToArray();
        Require(group.Count == expectedPeople && spans.Sum(span => span.Count) == expectedPeople, id + " preserves population after pack/read");
        Require(spans.Select(span => span.SourceId).Distinct(StringComparer.Ordinal).Order().SequenceEqual(expectedSources.Order()), id + " preserves explicit and implicit source IDs");
        var returned = group.Layers.Single(layer => DmCountryUnits.Households(layer).Any(span => span.SourceId == payer.SourceId &&
            span.Start <= payer.Start && span.End >= payer.End));
        Require(returned.Count > 0, id + " locates the original payer after reopening");
        Require(DmUnitCash.Refund(new DmUnitCashPayment(40, 60), 0, 100) == new DmUnitCashPayment(40, 60), id + " refunds the original payer wallet");
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
#endif
