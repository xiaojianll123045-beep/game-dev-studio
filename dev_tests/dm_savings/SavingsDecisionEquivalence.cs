#if DM_SAVINGS_PROBE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;

internal static class SavingsDecisionEquivalence
{
    private const int Month = 2;
    private const int Seed = 491;
    private const int FamilyCount = 192;
    private static int fitReads;

    private sealed record RunResult(string Decisions, string ClosedBook, string Layers, long Intended, long Deposits, int Reads);

    internal static void Run()
    {
        var baseline = Evaluate(shared: false, keepEvidence: true);
        var reused = Evaluate(shared: true, keepEvidence: true);
        Assert(baseline with { Reads = 0 } == reused with { Reads = 0 }, "Decision, receipt and layer equality");
        Assert(reused.Reads < baseline.Reads && reused.Intended > 0 && reused.Deposits > 0, "Exercise caching and real deposits");
        VerifyPrivateInputs();

        // Alternate order across samples. Timing excludes evidence serialization.
        var direct = new List<(double Time, long Bytes)>();
        var shared = new List<(double Time, long Bytes)>();
        for (int i = 0; i < 9; i++)
        {
            if (i % 2 == 0) { direct.Add(Measure(false)); shared.Add(Measure(true)); }
            else { shared.Add(Measure(true)); direct.Add(Measure(false)); }
        }
        var a = direct.OrderBy(x => x.Time).ElementAt(4);
        var b = shared.OrderBy(x => x.Time).ElementAt(4);
        Console.WriteLine(FormattableString.Invariant($"Savings equivalence PASS families={FamilyCount} intentPeople={reused.Intended} receipts={reused.Deposits} lookup={baseline.Reads}->{reused.Reads} medianMs={a.Time:F3}->{b.Time:F3} allocatedBytes={a.Bytes}->{b.Bytes}"));
    }

    private static (double Time, long Bytes) Measure(bool shared)
    {
        long begin = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        Evaluate(shared, keepEvidence: false);
        return (Stopwatch.GetElapsedTime(start).TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - begin);
    }

    private static DmExposurePools Catalog()
    {
        DmExposureOffer[] offers = [
            new("hardware", "shared-machine", "machine", "devices", 140, DmExposureProductKind.Hardware) { PlatformId = "PC", ExpectedValue = .95 },
            new("game", "shared-game", "game-license", "games", 20) { PlatformId = "PC", ExpectedValue = 1 },
        ];
        return DmExposurePools.Freeze(Seed, Month, offers.Select(offer => new DmExposureListing(offer, "USA", DmExposureSource.PhysicalShelf)));
    }

    private static RunResult Evaluate(bool shared, bool keepEvidence)
    {
        var pools = Catalog();
        var book = HouseholdWallet.Open([3000000, 0, 0], 0);
        var output = new List<DmExposureResult>();
        var groups = new List<DmCohortGroup>();
        var commonFrozenFits = new Dictionary<string, double>(StringComparer.Ordinal);
        fitReads = 0;
        long intended = 0;
        for (int i = 0; i < FamilyCount; i++)
        {
            var group = new DmCohortGroup { Id = "group-" + i, EconomyId = "USA", ClassId = "1" };
            var layer = Family(i);
            group.Layers.Add(layer);
            groups.Add(group);
            // Like retail, the baseline keeps the frozen expectation lookup within each buyer.
            // Reuse only the frozen value for the same group context and offer.
            var lookup = shared ? commonFrozenFits : new Dictionary<string, double>(StringComparer.Ordinal);
            var decision = Decide(pools, layer, lookup);
            if (keepEvidence) output.Add(decision);
            var save = decision.Actions.SingleOrDefault(action => action.Kind == DmExposureActionKind.Save && action.SaveTargetOfferId == "hardware");
            if (save == null || save.Count == 0) continue;
            var (saving, rest) = DmCohortService.Split(layer, save.Count, Seed, Month, "saving", 0, save.SaveTargetOfferId);
            saving.HardwareSavingIntentMonth = Month;
            saving.HardwareSavingTargetId = save.SaveTargetOfferId;
            group.Layers = rest == null ? [saving] : [saving, rest];
            intended += save.Count;
            GameManager.ApplyDmHardwareSavings(book, group, saving, Month);
        }
        return new(keepEvidence ? JsonSerializer.Serialize(output) : null, keepEvidence ? JsonSerializer.Serialize(book) : null,
            keepEvidence ? JsonSerializer.Serialize(groups) : null, intended, book.HardwareSavingsDeposits.Count, fitReads);
    }

    private static DmCohortLayer Family(int i)
    {
        var layer = new DmCohortLayer { Id = $"family-{i:D3}", Count = 10 + i % 9, WalletMinor = 20 + i % 4 * 30,
            TimeMinutes = 180, HardwareSavingRoomMinor = 12, HardwareSavingsMinor = i % 3 == 0 ? 30 : 0 };
        if (i % 2 == 0) layer.Devices.Add("pc", new("pc", "PC"));
        if (i % 5 == 0) layer.Entitlements.Add("right", new("right", "game-license", "primary", "paid-" + i, 1));
        return layer;
    }

    private static DmExposureResult Decide(DmExposurePools pools, DmCohortLayer layer, Dictionary<string, double> frozenFit)
    {
        double Fit(DmExposureOffer offer)
        {
            if (frozenFit.TryGetValue(offer.OfferId, out double value)) return value;
            fitReads++;
            value = .15 + .35 * .5 + .25 * offer.ExpectedValue;
            frozenFit.Add(offer.OfferId, value);
            return value;
        }
        return DmExposureDecision.Decide(pools, new(layer.Id, "USA", layer.Count, layer.AvailableMinor, layer.TimeMinutes)
        {
            HardwareSavingsMinor = layer.HardwareSavingsMinor,
            Fit = Fit, KnowsProduct = _ => true,
            Owns = target => DmCohortService.HasLicense(layer, target.ScopeId, target.SeatId, Month) == DmCohortEligibility.Yes,
            AccessiblePlatforms = layer.Devices.Values.Select(device => device.PlatformId).ToArray(),
            HasUsableDevice = platform => layer.Devices.Values.Any(device => device.PlatformId == platform),
            HasCompatibleDevice = offer => layer.Devices.Values.Any(device => device.PlatformId == offer.PlatformId),
        }, 0, _ => DmExposureEligibility.Allowed);
    }

    private static void VerifyPrivateInputs()
    {
        var pools = Catalog();
        var layer = Family(12);
        layer.Count = 300;
        layer.WalletMinor = 10;
        var frozenFits = new Dictionary<string, double>(StringComparer.Ordinal);
        string Result() => JsonSerializer.Serialize(Decide(pools, layer, frozenFits));
        string before = Result();
        layer.WalletMinor = 180;
        Assert(before != Result(), "Same ID and shared fit cannot hide changed wallet");
        before = Result();
        layer.Entitlements.Add("test", new("test", "game-license", "primary", "order", 1));
        Assert(before != Result(), "Same ID and shared fit cannot hide changed entitlement");
        var withoutDevice = Family(12);
        withoutDevice.Devices.Clear();
        Assert(JsonSerializer.Serialize(Decide(pools, withoutDevice, frozenFits)) !=
            JsonSerializer.Serialize(Decide(pools, Family(12), frozenFits)), "Do not share device qualification");
        layer.Entitlements.Clear();
        before = Result();
        layer.Id = "changed-id";
        Assert(before != Result(), "Do not share per-family random outcome");
    }

    private static void Assert(bool check, string message)
    {
        if (!check) throw new InvalidOperationException(message);
    }
}
#endif
