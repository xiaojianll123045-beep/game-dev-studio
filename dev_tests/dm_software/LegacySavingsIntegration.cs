#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Text.Json;

public partial class LegacySavingsIntegration : Node
{
    public override void _Ready()
    {
        try
        {
            VerifyCase("mixed", new DmCohortLayer { Id = "old-explicit", Count = 2, WalletMinor = 100, HouseholdSpans = [new("legacy-source", 10, 2)] }, new DmCohortLayer { Id = "old-implicit", Count = 3, WalletMinor = 100 }, ["legacy-source", "old-implicit"]);
            VerifyCase("implicit", new DmCohortLayer { Id = "implicit-a", Count = 2, WalletMinor = 100 }, new DmCohortLayer { Id = "implicit-b", Count = 3, WalletMinor = 100 }, ["implicit-a", "implicit-b"]);
            VerifyCase("explicit-control", new DmCohortLayer { Id = "safe-a", Count = 2, WalletMinor = 100, HouseholdSpans = [new("safe-source", 0, 1), new("safe-source", 1, 1)] }, new DmCohortLayer { Id = "safe-b", Count = 3, WalletMinor = 100, HouseholdSpans = [new("safe-source", 2, 3)] }, ["safe-source"]);
            GD.Print("LEGACY_SAVINGS_INTEGRATION_PASS population=15 refunds=300");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("LEGACY_SAVINGS_INTEGRATION_FAIL " + error);
            GetTree().Quit(1);
        }
    }

    private static void VerifyCase(string id, DmCohortLayer first, DmCohortLayer second, string[] sources)
    {
        var originalSpans = DmCountryUnits.Households(first).ToArray();
        var oldSpan = originalSpans[0];
        var receipt = new DmRetailReceipt(id + "-receipt", "pc", "hardware", 1, 2, 100)
        { Payers = [new("AUS", "AUD", new(oldSpan.SourceId, oldSpan.Start, 1), 40, 60)] };
        var state = new DmCohortState { Groups = [new DmCohortGroup { Id = id, EconomyId = "AUS", CurrencyId = "AUD", Layers = [first, second] }] };
        DmCohortService.PackSavings(state);
        var loaded = JsonSerializer.Deserialize<DmCohortState>(JsonSerializer.Serialize(state));
        DmCohortService.MaterializeSavings(loaded);
        var group = loaded.Groups.Single();
        var spans = group.Layers.SelectMany(DmCountryUnits.Households).ToArray();
        Require(group.Count == 5 && spans.Sum(span => span.Count) == 5, id + " population");
        Require(spans.Select(span => span.SourceId).Distinct(StringComparer.Ordinal).Order().SequenceEqual(sources.Order()), id + " source ids");
        var ordered = spans.OrderBy(span => span.SourceId, StringComparer.Ordinal).ThenBy(span => span.Start).ToArray();
        Require(ordered.Sum(span => span.Count) == 5 && ordered.Zip(ordered.Skip(1), (left, right) => left.SourceId != right.SourceId || left.End <= right.Start).All(value => value), id + " ordered non-overlap");
        Require(ordered.Select(span => span.SourceId).Distinct(StringComparer.Ordinal).Count() == sources.Length, id + " source coverage");
        var payer = receipt.Payers.Single().Household;
        var returned = group.Layers.Single(layer => DmCountryUnits.Households(layer).Any(span => span.SourceId == payer.SourceId && span.Start <= payer.Start && span.End >= payer.End));
        Require(returned.Count > 0, id + " payer span");
        var right = new DmCohortEntitlement("right", "game-license", "primary", receipt.Id, 1);
        returned.Entitlements[right.Id] = right;
        Require(DmCohortService.RevokeOrderRights(returned, receipt.Id, 3), id + " order refund");
        Require(returned.Entitlements[right.Id].RevokedMonth == 3, id + " revocation");
        Require(DmUnitCash.Refund(new(40, 60), 0, 100) == new DmUnitCashPayment(40, 60), id + " wallet refund");
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
#endif
