#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class DmRetailQuoteSkipProbe : Node
{
    public override async void _Ready()
    {
        try
        {
            string profile = System.Environment.GetEnvironmentVariable("DM_RETAIL_PROFILE");
            string user = System.IO.Path.GetFullPath(OS.GetUserDataDir());
            if (string.IsNullOrEmpty(profile) || !user.StartsWith(System.IO.Path.GetFullPath(profile) +
                System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Quote skip probe requires an isolated DM_RETAIL_PROFILE");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.TutorialCompleted = true;
            GD.Seed(20261215);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(20261215);
            game.Founder.HasCreated = true;
            game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 180 && game.Engines.Count == 0; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            game.Paused = true;
            GD.Print($"DM RETAIL QUOTE SKIP START mvid={typeof(GameManager).Assembly.ManifestModule.ModuleVersionId}");
            game.DmRetailRunQuoteSkipProbe();
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    private sealed record QuoteSkipCase(string Name, DmRetailOffer[] Offers, DmRetailOffer Target, DmUnitCashWallet Cash,
        long Savings, long SavingRoom, int Stock, bool ExpectedIntent, bool ExpectedSaving = false, bool Device = false,
        long MinimumSkippedBlocks = 0);

    internal void DmRetailRunQuoteSkipProbe()
    {
        const string region = "NA";
        const int seed = 20261215;
        string economy = EconomicRegionCatalog.DefaultEconomy(region);
        string platform = nameof(Platform.Console);
        string market = DmRetailPoolEconomy(economy, region);
        int month = Math.Max(Kernel.Month + 1, GameMonth + 1);
        GameMonth = month;
        var trust = DmTrust.Freeze(DynamicMarket.Trust, month);
        var cash = new DmUnitCashWallet(0, 40, 0, 0);
        var hardware = new DmRetailOffer(region, "probe-device", "hardware", DmExposureProductKind.Hardware, 100)
        { DeviceId = "quote-skip-device", PlatformId = platform, Coverage = 1 };
        // One license and one product can appear at different prices.
        var expensiveSame = hardware with { UnitMinor = 999 };
        var content = new DmRetailOffer(region, "probe-free-title", "action", DmExposureProductKind.Content, 0)
        { PlatformId = platform, RequiredDeviceId = hardware.DeviceId, Coverage = 1, ActualQuality = .8 };
        var shelfOnly = content with { PublicShelf = false, PlatformShelf = true };
        var hidden = shelfOnly with { PlatformShelf = false };
        var noise = Enumerable.Range(0, 32).Select(i =>
            new DmRetailOffer(region, $"probe-expensive-{i:D2}", "software", DmExposureProductKind.Software, 1000 + i)
            { Coverage = 1, PublicShelf = false, PlatformShelf = true, PlatformId = nameof(Platform.PC) }).ToArray();
        var cases = new QuoteSkipCase[]
        {
            new("32nd row", [.. noise.Take(31), hardware], hardware, cash, 60, 0, 7, true),
            new("33rd row and two quotes", [.. noise.Take(31), expensiveSame, hardware], hardware, cash, 60, 0, 7, true, MinimumSkippedBlocks: 1),
            new("empty stock retains intent", [hardware], hardware, cash, 60, 0, 0, true),
            new("only saving", [hardware], hardware, cash, 0, 40, 7, false, ExpectedSaving: true),
            new("free after unaffordable block", [.. noise, content], content, default, 0, 0, 7, true, Device: true, MinimumSkippedBlocks: 1),
            new("changed to platform shelf", [shelfOnly], shelfOnly, default, 0, 0, 7, true, Device: true),
            new("platform shelf without access", [shelfOnly], shelfOnly, default, 0, 0, 7, false),
            new("changed to hidden", [hidden], hidden, default, 0, 0, 7, false, Device: true)
        };

        foreach (var test in cases)
        {
            string reference = Run(test, optimized: false);
            string optimized = Run(test, optimized: true);
            Check(reference == optimized, test.Name, "intent, stable payer slots, receipt and ledger replay must match");
        }
        GD.Print($"DM RETAIL QUOTE SKIP PASS cases={cases.Length}");

        string Run(QuoteSkipCase test, bool optimized)
        {
            const string buyerId = "quote-skip-households";
            const string receiptId = "quote-skip-receipt";
            var layer = new DmCohortLayer
            {
                Id = buyerId, RootId = buyerId, Count = 65536, WalletMinor = test.Cash.TotalMinor, CashByUse = test.Cash,
                HardwareSavingsMinor = test.Savings, HardwareSavingRoomMinor = test.SavingRoom,
                Attention = 15, TimeMinutes = 60, HouseholdSpans = [new(buyerId, 0, 65536)]
            };
            if (test.Device) layer.Devices.Add("installed", new("installed", platform, HardwareId: hardware.DeviceId));
            var group = new DmCohortGroup
            {
                Id = "quote-skip-group", EconomyId = economy, CurrencyId = DmRetailCurrency, ClassId = "2", Layers = [layer]
            };
            DynamicMarket.Cohorts.Groups.Clear();
            DynamicMarket.Cohorts.Groups.Add(group);
            DynamicMarket.Retail.Receipts.Clear();
            Check(DynamicMarket.CountryUnits?.Month != month, test.Name, "single exact layer controls the representative seed in both paths");
            var wallet = new HouseholdWallet
            {
                IncomeCents = [0, 0, 10000000], HardwareSavingsOpeningCents = test.Savings * layer.Count,
                Parts = Enum.GetValues<HouseholdUse>().Select(use => new HouseholdPart(use, 10000000, 0, 0, 0)).ToArray()
            };
            Industry.HouseholdBook = new(month, new(StringComparer.Ordinal) { [region] = wallet });
            var retail = new DmRetailMonth
            {
                Offers = test.Offers.ToDictionary(offer => offer.Key, DmRetailOrdinal), Diagnostics = new(),
                Pools = DmExposurePools.Freeze(seed, month, test.Offers.SelectMany(offer => DmRetailListings(offer, market)),
                    new DmExposureSettings { PoolCapacity = 50, MaxExtraPulls = 30 })
            };
            foreach (var offer in test.Offers)
            {
                retail.Managed.Add((offer.Region, offer.ProductId));
                if (offer.PublicShelf) retail.PublicListings.TryAdd((offer.Region, offer.ProductId), offer);
            }
            DynamicMarketMonth = new(month, seed) { Retail = retail, Trust = trust };
            FreezeDmGenre([new(economy, "2", group.Count)]);
            var buyer = new DmRetailLayer(group, layer);
            // Compare the previous linear activity filter with the production round on identical inputs.
            if (optimized)
            {
                DecideDmRetailRepresentatives(DynamicMarketMonth, [buyer], 0, useOnly: false);
                Check(retail.Diagnostics.ActivityQuoteBlocksSkipped >= test.MinimumSkippedBlocks, test.Name, "rejected blocks were skipped");
            }
            else if (DmQuoteSkipScanAll(DynamicMarketMonth, buyer, test.Offers))
            {
                var candidates = DmExposureDecision.PullShared(retail.Pools, new(buyerId, market, 0, 0, 0)
                { AccessiblePlatforms = test.Device ? [platform] : [] }, 0);
                var result = DecideDmRetailProfile(DynamicMarketMonth, buyer, DmExposurePools.Key(buyerId, DmRetailProfileKey(buyer)),
                    layer.Count, 0, useOnly: false, contentOnly: false, candidates);
                RecordDmRetailShelfSamples(DynamicMarketMonth, group, layer, result);
                ApplyDmRetailActions(DynamicMarketMonth, buyer, result.Actions, 0);
            }

            var intents = retail.Intents.Values.SelectMany(rows => rows).Select(intent => new
            { intent.Offer.Key, intent.Remaining, Slots = DmCountryUnits.Households(intent.Buyer.Layer).ToArray() }).ToArray();
            int demand = DmRetailLimit(region, test.Target.ProductId, int.MaxValue, test.Target.UnitMinor, offerKey: test.Target.Key);
            Check((demand > 0) == test.ExpectedIntent, test.Name, "target intent outcome");
            Check(intents.All(row => row.Key == test.Target.Key), test.Name, "unaffordable alternate quotes stay unselected");
            bool saved = group.Layers.Any(row => row.HardwareSavingIntentMonth == month && row.HardwareSavingTargetId == test.Target.ProductId);
            Check(saved == test.ExpectedSaving, test.Name, "saving target outcome");
            if (test.Target.Kind == DmExposureProductKind.Hardware && demand > 0)
                Check(DmRetailHardwareDemand(region, test.Target.ProductId, 0, test.Target.UnitMinor / 100d) == demand, test.Name, "regional funding matches exact demand");
            int fills = AllocateCompetitorStock([demand], test.Stock, month)[0];
            if (fills > 0)
            {
                if (test.Target.Kind == DmExposureProductKind.Hardware)
                    BookDmRetailHardwarePayment(region, test.Target.ProductId, receiptId, fills, test.Target.UnitMinor / 100d);
                DmRetailDelivered(region, test.Target.ProductId, receiptId, fills, test.Target.UnitMinor, offerKey: test.Target.Key);
                DmRetailDelivered(region, test.Target.ProductId, receiptId, fills, test.Target.UnitMinor, offerKey: test.Target.Key);
            }
            var receipt = DynamicMarket.Retail.Receipts.GetValueOrDefault(receiptId);
            Check((receipt != null) == (test.ExpectedIntent && test.Stock > 0), test.Name, "stock controls receipt");
            Check(retail.HardwareCheckouts.Count == 0, test.Name, "no unmatched checkout");
            if (receipt != null)
            {
                Check(receipt.Units == fills && receipt.Payers.Sum(payer => payer.Household.Count) == fills, test.Name, "exact filled slots");
                Check(receipt.Payers.All(payer => payer.SavingsMinorPerUnit == test.Savings &&
                    payer.OrdinaryMinorPerUnit == test.Target.UnitMinor - test.Savings), test.Name, "per-household funding");
            }
            Check(wallet.Payments.Count == (fills > 0 && test.Target.UnitMinor > 0 ? 1 : 0), test.Name, "regional posting occurs once");
            return JsonSerializer.Serialize(new
            {
                Intents = intents, Receipt = receipt, Payments = wallet.Payments,
                ShelfSamples = retail.ShelfSamples.OrderBy(key => key.Economy, DmRetailOrdinal)
                    .ThenBy(key => key.Class, DmRetailOrdinal).ThenBy(key => key.Root, DmRetailOrdinal)
                    .ThenBy(key => key.Product, DmRetailOrdinal).ToArray(),
                Observations = retail.Diagnostics.Counters.OrderBy(entry => entry.Key.Region, DmRetailOrdinal)
                    .ThenBy(entry => entry.Key.Kind).Select(entry => new
                    { entry.Key.Region, entry.Key.Kind, entry.Value.CandidateEvents, entry.Value.ReachedContacts,
                        entry.Value.BuyerQualifications, entry.Value.Decisions }),
                Layers = group.Layers.Select(row => new
                { row.Id, row.Count, row.HardwareSavingTargetId, row.HardwareSavingIntentMonth, row.WalletMinor, row.CashByUse,
                    row.HardwareSavingsMinor, row.HouseholdSpans, row.Devices, row.Entitlements })
            });
        }
    }

    private bool DmQuoteSkipScanAll(DmCoreMonth active, DmRetailLayer buyer, IEnumerable<DmRetailOffer> offers)
    {
        foreach (var offer in offers)
        {
            if ((!offer.PublicShelf && (!offer.PlatformShelf || string.IsNullOrEmpty(offer.PlatformId))) ||
                !offer.OnSale || !offer.HouseholdRetail || !active.Retail.Managed.Contains((offer.Region, offer.ProductId)) ||
                active.Retail.ClosedGames.Contains(offer.ProductId)) continue;
            bool canSaveForOffer = buyer.Layer.HardwareSavingRoomMinor > 0 && offer.Kind == DmExposureProductKind.Hardware;
            if (!canSaveForOffer && !TryDmRetailPayment(buyer.Layer, offer, out _)) continue;
            var blocked = DmRetailEligibility(buyer.Layer, offer, active.Month).Block;
            if (blocked == DmExposureBlock.None || canSaveForOffer && (blocked & ~DmExposureBlock.Wallet) == DmExposureBlock.None)
                return true;
        }
        return false;
    }

    private static void Check(bool passed, string scenario, string invariant)
    {
        if (!passed) throw new InvalidOperationException($"DM RETAIL QUOTE SKIP [{scenario}] {invariant}");
    }
}
#endif
