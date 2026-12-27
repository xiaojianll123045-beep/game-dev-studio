#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal static class ChronicleChecks
{
    internal static void Run()
    {
        DisclosureAndLineage();
        RetentionAndReplay();
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException("Chronicle: " + reason);
    }

    private static void DisclosureAndLineage()
    {
        var legacy = JsonSerializer.Deserialize<IndustryCampaignData>("{}");
        Require(legacy.Chronicle.ObservedMonth == -1 && legacy.Chronicle.Entries.Count == 0, "legacy archive is empty");

        IndustryChronicleEntry parent = new(3, 5, IndustryChronicleKind.Product, IndustryChronicleSource.PublicRelease,
            IndustryChronicleQuality.Confirmed, "game/first", "receipt/first", "studio/a", "Same Name", "Original");
        var child = parent with { Month = 9, AvailableMonth = 11, Subject = "game/second", Name = "Sequel",
            Evidence = "receipt/second", Related = parent.Subject, RelatedName = parent.Name };
        var merger = new IndustryChronicleEntry(10, 10, IndustryChronicleKind.Acquisition, IndustryChronicleSource.CompletedDeal,
            IndustryChronicleQuality.Confirmed, "studio/b", "control/1", "studio/a", "Same Name", Related: "studio/b", RelatedName: "Same Name");
        var share = new IndustryChronicleEntry(10, 11, IndustryChronicleKind.MarketShare, IndustryChronicleSource.MarketReport,
            IndustryChronicleQuality.Estimated, "platform-orders", "market", "studio/a", Value: .31, Low: .30, High: .32);
        var unknown = share with { Evidence = "no_market_sample", Company = "player", Quality = IndustryChronicleQuality.Unknown,
            Value = null, Low = null, High = null };
        var state = new IndustryChronicleData { ObservedMonth = 11, AcquisitionSequence = 1 };
        state.Merge(new Dictionary<string, IndustryChronicleEntry>(StringComparer.Ordinal) {
            ["original"] = parent, ["sequel"] = child, ["control/1"] = merger, ["sample"] = share, ["missing"] = unknown
        }, 11);
        Require(state.Query(4, IndustryChronicleKind.Product, null, null, 100).Length == 0, "release stays sealed");
        Require(state.Query(10, IndustryChronicleKind.Product, "studio/a", parent.Subject, 100).Single() == parent,
            "as-of filters the sequel");
        Require(state.Query(11, IndustryChronicleKind.Product, "studio/a", parent.Subject, 100).SequenceEqual(new[] { child, parent }),
            "direct lineage works in both directions");
        Require(state.Query(11, IndustryChronicleKind.Acquisition, "studio/b", null, 1).Single() == merger, "target identity filters acquisitions");
        Require(state.Query(11, IndustryChronicleKind.Product, "studio/b", null, 10).Length == 0, "same names do not merge IDs");
        Require(state.Query(10, IndustryChronicleKind.MarketShare, null, null, 10).Length == 0, "share stays sealed");
        Require(state.Query(11, IndustryChronicleKind.MarketShare, "player", null, 10).Single().Value == null,
            "zero denominator remains unknown");
        Require(state.Query(11, IndustryChronicleKind.MarketShare, "studio/a", null, 10).Single().Low == .30,
            "public estimated range is preserved");
        string json = JsonSerializer.Serialize(state);
        var restored = JsonSerializer.Deserialize<IndustryChronicleData>(json);
        restored.Validate(11, 11);
        Require(restored.Entries.SequenceEqual(state.Entries) && restored.AcquisitionSequence == 1, "round-trip retains entries and sequence");
        restored.Merge(new Dictionary<string, IndustryChronicleEntry> { ["missing"] = unknown with { Value = 0 } }, 11);
        Require(restored.Entries["missing"].Value == null, "repeat projection cannot overwrite evidence");
        restored.Entries = restored.Entries.SetItem("missing", unknown with { Value = 0 });
        try { restored.Validate(11, 11); }
        catch (JsonException) { return; }
        throw new InvalidOperationException("Chronicle: unknown values in a malformed save must be rejected");
    }

    private static void RetentionAndReplay()
    {
        var state = new IndustryChronicleData { ObservedMonth = 499, AcquisitionSequence = 7 };
        var samples = Enumerable.Range(1, 499).ToDictionary(month => "sample/" + month, month =>
            new IndustryChronicleEntry(month, month + 1, IndustryChronicleKind.MarketShare, IndustryChronicleSource.MarketReport,
                IndustryChronicleQuality.Estimated, "platform-orders", "market", "studio/a", Value: .45, Low: .4, High: .5));
        state.Merge(samples, 499);
        var snapshot = state.Entries;
        var controller = new IndustryChronicleEntry(500, 500, IndustryChronicleKind.Acquisition, IndustryChronicleSource.CompletedDeal,
            IndustryChronicleQuality.Confirmed, "studio/b", "control/8", "studio/a", Related: "studio/b");
        KeyValuePair<string, IndustryChronicleEntry>[] close = [new("control/8", controller)];
        state.Merge(close, 500);
        var expected = state.Entries;
        // The scene undo journal restores the old reference when a month fails.
        state.Entries = snapshot;
        state.Merge(close, 500);
        Require(state.Entries.SequenceEqual(expected) && !snapshot.ContainsKey("control/8") && state.Entries.ContainsKey("control/8"),
            "copy-on-write rollback and replay are equivalent");
        Require(state.Entries.Values.All(row => row.Month > 140), "rejects expired market samples");
        Require(state.Entries.Values.Where(row => row.Kind == IndustryChronicleKind.MarketShare && row.Month <= 476)
            .GroupBy(row => row.Month / 12).All(year => year.Count() == 1), "one original observation per old market year");
        var launches = Enumerable.Range(0, 750).ToDictionary(month => "product/" + month, month =>
            new IndustryChronicleEntry(month, month, IndustryChronicleKind.Product, IndustryChronicleSource.Shipment,
                IndustryChronicleQuality.Confirmed, "model/" + month, "shipment/" + month, "studio/a"));
        state.Merge(launches, 750);
        Require(state.Entries.Values.Count(row => row.Kind == IndustryChronicleKind.Product) == IndustryChronicleData.Limit(IndustryChronicleKind.Product),
            "product retention is bounded");
        Require(state.Query(750, IndustryChronicleKind.Product, null, null, int.MaxValue).Length == 500, "query bound is enforced");
    }
}
#endif
