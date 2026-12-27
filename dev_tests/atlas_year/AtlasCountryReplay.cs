using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

internal static class AtlasCountryReplay
{
    internal sealed record Snapshot(Dictionary<string, string> Countries,
        Dictionary<(string Country, string Currency), string> Wallets, long PendingPopulation);

    private sealed record Layer(string Group, string Id, string Parent, string Root, long Count,
        DmCountryHouseholdSpan[] Spans, long Wallet, long Locked, DmUnitCashWallet? Uses, long Savings,
        long Pending, long DeferredRefund, DmUnitCashWallet? OrdinaryRefund);

    internal static Snapshot Capture(GameManager game, string path, string branch)
    {
        var market = game.DynamicMarket;
        var units = market.CountryUnits;
        Check(game.GameMonth == 1 && units.Month == 1 && units.Economies.Count > 0, $"{branch} has a frozen M1 country state");
        DmCountryUnits.Validate(units, 1);
        var slots = units.CohortsBySource.Values.SelectMany(runs => runs).ToLookup(run => run.EconomyId, StringComparer.Ordinal);
        var countries = units.Economies.ToDictionary(pair => pair.Key, pair => Digest(new
        {
            Row = pair.Value, pair.Value.UserUnits, pair.Value.PotentialUnits, pair.Value.RepresentedUserUnits,
            pair.Value.RepresentedPotentialUnits,
            Slots = slots[pair.Key].OrderBy(run => run.Households.SourceId, StringComparer.Ordinal).ThenBy(run => run.Households.Start)
        }), StringComparer.Ordinal);

        var wallets = new Dictionary<(string Country, string Currency), string>();
        var savingsByRegion = new Dictionary<string, Int128>(StringComparer.Ordinal);
        var allSpans = new List<DmCountryHouseholdSpan>();
        var uses = Enum.GetValues<DmUnitCashUse>();
        foreach (var key in market.Cohorts.Groups.GroupBy(group => (Country: group.EconomyId, Currency: group.CurrencyId)))
        {
            var layers = key.OrderBy(group => group.Id, StringComparer.Ordinal).SelectMany(ReadLayers).ToArray();
            var totals = new Int128[14];
            foreach (var layer in layers)
            {
                Check(layer.Count == layer.Spans.Sum(span => span.Count), $"{branch}/{key.Key} stable slot count for {layer.Id}");
                Check(layer.Uses == null || layer.Uses.Value.TotalMinor == layer.Wallet - layer.Locked,
                    $"{branch}/{key.Key} four uses reconcile to unlocked wallet for {layer.Id}");
                allSpans.AddRange(layer.Spans);
                totals[0] += layer.Count;
                totals[1] += (Int128)layer.Count * layer.Wallet;
                totals[2] += (Int128)layer.Count * layer.Locked;
                totals[3] += (Int128)layer.Count * layer.Savings;
                totals[4] += (Int128)layer.Count * layer.Pending;
                totals[5] += (Int128)layer.Count * layer.DeferredRefund;
                for (int i = 0; i < uses.Length; i++)
                {
                    totals[6 + i] += (Int128)layer.Count * (layer.Uses?.For(uses[i]) ?? 0);
                    totals[10 + i] += (Int128)layer.Count * (layer.OrdinaryRefund?.For(uses[i]) ?? 0);
                }
            }
            wallets.Add(key.Key, Digest(new { Totals = totals, Layers = layers }));
            foreach (var group in key)
            {
                long savings = DmCohortService.SavingsTotal(group);
                if (savings == 0) continue;
                string region = GameManager.DmCohortRegion(group.EconomyId, countryCode: group.HardConstraintId != "legacy-region");
                Check(region != null, $"{branch}/{key.Key} savings has a known operating region");
                savingsByRegion[region] = savingsByRegion.GetValueOrDefault(region) + savings;
            }
        }
        Check(wallets.Count > 0 && allSpans.Count > 0, $"{branch} has exact household slots and wallets");
        foreach (var source in allSpans.GroupBy(span => span.SourceId, StringComparer.Ordinal))
        {
            long end = 0;
            foreach (var span in source.OrderBy(span => span.Start))
            {
                Check(span.Count > 0 && span.Start >= end, $"{branch} invalid or overlapping household slots in {source.Key}");
                end = span.End;
            }
        }

        // ApplySaveSlot already invokes the production validator for payment, refund and deposit journals.
        // Reconcile precise household savings independently against its durable regional closing balance.
        using var saved = SaveFileIO.Read(path);
        var campaign = saved.RootElement.GetProperty("industryCampaign");
        Check(campaign.TryGetProperty("HouseholdBook", out var bookNode), $"{branch} missing durable household flow evidence");
        var book = bookNode.Deserialize<HouseholdMonth>();
        Check(book?.Month == 1 && book.Regions.Count > 0, $"{branch} missing M1 household flow evidence");
        Check(savingsByRegion.Keys.All(book.Regions.ContainsKey) && book.Regions.All(pair =>
            (Int128)pair.Value.HardwareSavingsClosing == savingsByRegion.GetValueOrDefault(pair.Key)),
            $"{branch} regional savings flows reconcile to exact country cohort closing balances");
        GD.Print($"ATLAS_YEAR M1_HOUSEHOLD_FLOW branch={branch} regions={book.Regions.Count} regionalSavingsReconciled=true countryOpeningAllocation=notPersisted");
        return new(countries, wallets, units.PendingJurisdictionPopulation);
    }

    internal static void Compare(Snapshot direct, Snapshot replay)
    {
        Check(direct.PendingPopulation == replay.PendingPopulation, "pending jurisdiction population differs");
        Check(direct.Countries.Count == replay.Countries.Count && direct.Wallets.Count == replay.Wallets.Count,
            "country or currency coverage count differs");
        foreach (var (country, evidence) in direct.Countries)
            Check(replay.Countries.GetValueOrDefault(country) == evidence, $"{country} frozen population, unit tiers, partitions or slots differ");
        foreach (var (key, evidence) in direct.Wallets)
            Check(replay.Wallets.GetValueOrDefault(key) == evidence, $"{key} exact layers or weighted wallets differ");
        GD.Print($"ATLAS_YEAR M1_COUNTRY_REPLAY countries={direct.Countries.Count} countryCurrencies={direct.Wallets.Count} closingSnapshotsEqual=true");
    }

    private static IEnumerable<Layer> ReadLayers(DmCohortGroup cohort)
    {
        IEnumerable<Layer> rows = cohort.SavingsBuckets == null
            ? cohort.Layers.Select(layer => new Layer(cohort.Id, layer.Id, layer.ParentId, layer.RootId, layer.Count,
                OrderedSpans(DmCountryUnits.Households(layer)), layer.WalletMinor, layer.LockedMinor, layer.CashByUse,
                layer.HardwareSavingsMinor, layer.HardwareSavingsPendingMinor, layer.HardwareSavingsDeferredRefundMinor, layer.OrdinaryRefundCarry))
            : from bucket in cohort.SavingsBuckets from cell in bucket.Cells from run in cell.Runs
              select new Layer(cohort.Id, run.LayerId, run.ParentId, run.RootId, run.Count, OrderedSpans(run.Households),
                  cell.WalletMinor, cell.LockedMinor, cell.CashByUse, cell.SavingsMinor, cell.PendingMinor,
                  cell.DeferredRefundMinor, cell.OrdinaryRefundCarry);
        return rows.OrderBy(row => row.Id, StringComparer.Ordinal);
    }

    private static DmCountryHouseholdSpan[] OrderedSpans(IEnumerable<DmCountryHouseholdSpan> spans) =>
        spans.OrderBy(span => span.SourceId, StringComparer.Ordinal).ThenBy(span => span.Start).ToArray();

    private static string Digest<T>(T value) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException($"M1 country replay: {description}");
    }
}
