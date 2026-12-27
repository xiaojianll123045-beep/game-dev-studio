#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

public partial class DmRetailProbe : Node
{
    public override async void _Ready()
    {
        try
        {
            string profile = System.Environment.GetEnvironmentVariable("DM_RETAIL_PROFILE");
            string userDirectory = System.IO.Path.GetFullPath(OS.GetUserDataDir());
            if (string.IsNullOrEmpty(profile) || !userDirectory.StartsWith(System.IO.Path.GetFullPath(profile) + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Retail probe requires the isolated workspace profile configured by run.ps1");
            GlobalSettings.EnsureLoaded();
            var original = new DmCohortLayer { Id = "test/家庭", Count = 100, WalletMinor = 550 };
            original.Products.Add("x", new() { UseMinutes = 7 });
            var firstCut = DmCohortService.Split(original, 10, 701, 1, "retail-intent", 0, "item");
            var expectedTail = firstCut.Remainder;
            var ownedTail = firstCut.Remainder;
            for (int i=0; i<40; i++)
            {
                var expectedCut = DmCohortService.Split(expectedTail, 2, 701, 1, "retail-intent", i, "item");
                var actualCut = DmCohortService.SplitRetailRemainder(ownedTail, 2, 701, 1, "retail-intent", i, "item", true);
                if (!ReferenceEquals(ownedTail, actualCut.Remainder) ||
                    JsonSerializer.Serialize(expectedCut.Selected) != JsonSerializer.Serialize(actualCut.Selected) ||
                    JsonSerializer.Serialize(expectedCut.Remainder) != JsonSerializer.Serialize(actualCut.Remainder))
                    throw new InvalidOperationException("Retail remainder diverged");
                actualCut.Selected.Products["x"].UseMinutes++;
                if (ownedTail.Products["x"].UseMinutes != 7 || original.Products["x"].UseMinutes != 7)
                    throw new InvalidOperationException("Retail memory leaked between branches");
                expectedTail = expectedCut.Remainder;
            }
            GD.Print("RETAIL REMAINDER PASS cuts=40");
            if (DmExposureDecision.HistoryDraw is {} sampleHistory)
            {
                var randomHistory = new System.Random(701);
                for (int i = 0; i < 2048; i++)
                {
                    long n = i % 4 == 0 ? long.MaxValue : i % 4 == 1 ? (1L << 62) + 1 : randomHistory.Next(2, 4096);
                    long owned = randomHistory.NextInt64(1, n);
                    long take = randomHistory.NextInt64(1, Math.Min(129, n));
                    if ((i & 2) != 0) take = n - take;
                    string key = "history/持有者/🌐/" + i.ToString(CultureInfo.InvariantCulture);
                    ulong seed = (ulong)randomHistory.NextInt64();
                    long expected = DmCohortService.SampleHistoryReference(n, owned, take, seed, key);
                    if (sampleHistory(n, owned, take, seed, key, key.Length) != expected)
                        throw new InvalidOperationException("History replay mismatch: " + i);
                }
                GD.Print("HISTORY PASS cases=2048");
            }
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
            GD.Print($"DM RETAIL START mvid={typeof(GameManager).Assembly.ManifestModule.ModuleVersionId} user={OS.GetUserDataDir()}");
            game.DmRetailRunProbe();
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
    internal void DmRetailRunProbe()
    {
        const string machineId = "dm-probe-console";
        const string license = "dm-probe-game-license";
        const string gameId = "dm-probe-game";
        const string genre = "Action";
        string region = "NA", economy = EconomicRegionCatalog.DefaultEconomy(region);
        string poland = EconomicRegionCatalog.CanonicalEconomy("PL");
        string namibia = EconomicRegionCatalog.CanonicalEconomy("NA");
        string console = Platform.Console.ToString();
        int month = Math.Max(1, GameMonth + 1), checks = 0;
        GameMonth = month;
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("DM RETAIL: " + name);
            checks++;
        }
        Check(DmCohortRegion("EU") == "EU" && DmCohortRegion(poland, countryCode: true) == "EU", "market-region and Poland country keys");
        Check(poland == "POL" && DmCohortRegion("PL", countryCode: true) == "EU", "raw ISO2 Poland resolves to its canonical market");
        Check(DmCohortRegion("NA") == "NA" && namibia == "NAM" && DmCohortRegion(namibia, countryCode: true) == "SAF" &&
            DmCohortRegion("NA", countryCode: true) == "SAF", "regional NA and raw country NA retain their respective meanings");
        Check(DmCohortRegion(HomeEconomy, countryCode: true) == HomeRegion && DmCohortRegion(HomeRegion) == HomeRegion,
            $"home scope country={HomeEconomy} region={HomeRegion}");
        CheckDmRetailOpeningBally(region, economy, month, Check);
        var cohort = new DmCohortGroup { Id = "dm-probe-group", EconomyId = economy, ClassId = "2", CurrencyId = DmRetailCurrency };
        var cash = new DmUnitCashWallet(2500, 2500, 2500, 2500);
        var layer = new DmCohortLayer { Id = "dm-probe-buyers", RootId = "dm-probe-buyers", Count = 4096,
            WalletMinor = cash.TotalMinor, CashByUse = cash, Attention = 15, TimeMinutes = 60 };
        var missing = new DmCohortLayer { Id = "dm-probe-missing", RootId = "dm-probe-missing", Count = 128,
            WalletMinor = cash.TotalMinor, CashByUse = cash, Attention = 15, TimeMinutes = 60 };
        cohort.Layers.AddRange([layer, missing]);
        DynamicMarket.Cohorts.Groups.Clear();
        DynamicMarket.Cohorts.Groups.Add(cohort);
        DynamicMarket.Cohorts.OpeningDeviceCoverage[region] = [new(console, "", machineId, 0, 128)];
        var hardware = new DmRetailOffer(region, machineId, "hardware", DmExposureProductKind.Hardware, 100)
        { DeviceId = machineId, PlatformId = console, VendorId = PlayerTechCompany, Coverage = 1 };
        var game = new DmRetailOffer(region, gameId, genre, DmExposureProductKind.Content, 90)
        { LicenseId = license, RequiredDeviceId = machineId, PlatformId = console, VendorId = PlayerTechCompany, ActualQuality = .75, Coverage = 1 };
        var wrong = game with { RequiredDeviceId = "different-model" };
        var timeboxed = new DmRetailOffer(region, "dm-probe-subscription", "software", DmExposureProductKind.Software, 200)
        { LicenseId = "dm-probe-term", TermMonths = 2 };
        var renewal = timeboxed with { ProductId = "dm-probe-renewal", Kind = DmExposureProductKind.Renewal };
        const double halfCentPrice = 1.005;
        var rounding = new DmRetailOffer(region, "rounding-console", "hardware", DmExposureProductKind.Hardware,
            EcoGameSales.Cents(1, halfCentPrice)) { DeviceId = "rounding-console", PlatformId = console, VendorId = PlayerTechCompany };
        var terms = new[] { hardware, game, wrong, timeboxed, renewal, rounding };
        void Open(int yearMonth)
        {
            GameMonth = yearMonth;
            HouseholdFor(region, yearMonth);
            DynamicMarketMonth = new(yearMonth, 20261215);
            DynamicMarketMonth.Trust = DmTrust.Freeze(DynamicMarket.Trust, yearMonth);
            string poolEconomy = DmRetailPoolEconomy(economy, region);
            var retail = new DmRetailMonth
            {
                Offers = terms.ToDictionary(o => o.Key, StringComparer.Ordinal),
                Pools = DmExposurePools.Freeze(20261215, yearMonth, terms.SelectMany(offer => DmRetailListings(offer, poolEconomy)))
            };
            foreach (var offer in terms) retail.Managed.Add((region, offer.ProductId));
            DynamicMarketMonth.Retail = retail;
            FreezeDmGenre([new(economy, "2", cohort.Count)]);
        }
        void Assign(DmCohortLayer source, DmRetailOffer offer, int count)
        {
            var intents = DynamicMarketMonth.Retail.Intents;
            var key = (region, offer.ProductId);
            if (!intents.TryGetValue(key, out var rows)) intents[key] = rows = new();
            rows.Add(new(new(cohort, source), offer, count, 0));
        }
        void Pay(DmRetailOffer offer, string invariant, int count, HouseholdUse use)
        {
            Check(DmRetailLimit(region, offer.ProductId, count, offer.UnitMinor, offerKey: offer.Key) == count, invariant + " quote");
            long opening = HouseholdAvailableCents(region, GameMonth, use);
            if (offer.Kind == DmExposureProductKind.Hardware)
                BookDmRetailHardwarePayment(region, offer.ProductId, invariant, count, offer.UnitMinor / 100d);
            else
                ChargeHousehold(region, GameMonth, use, invariant, checked(count * offer.UnitMinor));
            DmRetailDelivered(region, offer.ProductId, invariant, count, offer.UnitMinor, offerKey: offer.Key);
            Check(opening - HouseholdAvailableCents(region, GameMonth, use) == count * offer.UnitMinor, invariant + " authority charged exactly once");
        }
        Open(month);
        foreach (var (testRegion, testEconomy) in new[] { ("EU", poland), ("SAF", namibia), (HomeRegion, HomeEconomy) }.Distinct())
        {
            var scoped = new DmCohortGroup { Id = "scope/" + testEconomy, EconomyId = testEconomy, ClassId = "2" };
            scoped.Layers.Add(new() { Id = scoped.Id, Count = 40 });
            DynamicMarket.Cohorts.Groups.Add(scoped);
            const string legacyMachine = "dm-probe-legacy-economy-device";
            var prior = DynamicMarket.Cohorts.OpeningDeviceCoverage.GetValueOrDefault(testRegion);
            DynamicMarket.Cohorts.OpeningDeviceCoverage[testRegion] = [new(console, "", legacyMachine, 0, 31)];
            Check(DmRetailLegacyGameUnits(testRegion, console, null, legacyMachine, 0) == 31 &&
                DmCohortOpeningDeviceUnits(testEconomy, console, hardwareId: legacyMachine) == 31,
                $"region and country scope retain the same opening residual; {testRegion}/{testEconomy}");
            Check(DmCohortAvailableMinor(testEconomy, month, HouseholdUse.Hardware) ==
                HouseholdAvailableCents(testRegion, month, HouseholdUse.Hardware), "region and country map to the same authorized cash");
            if (prior == null) DynamicMarket.Cohorts.OpeningDeviceCoverage.Remove(testRegion);
            else DynamicMarket.Cohorts.OpeningDeviceCoverage[testRegion] = prior;
            DynamicMarket.Cohorts.Groups.Remove(scoped);
        }
        long legacyUnits = DmRetailLegacyGameUnits(region, console, null, machineId, 0);
        Check(legacyUnits == 128, $"opening legacy device capacity region={region} economy={economy} found={legacyUnits}");
        var sku = new GameTradeSku(Platform.Console, true, IndustryMedium.Digital, machineId);
        var firstPurchase = new ConsumerPurchaseKey(month, 1, gameId, region, "direct", "first");
        var secondPurchase = firstPurchase with { Slice = "second" };
        var pool = new ConsumerPoolKey(month, region, 2);
        var legacy = new GameTradeLine(sku, region, default, null, null, 0, 0, 128, 0, 0, 0, 0, .9, 115.2, 0, 0, 0, 115.2)
        {
            B01Device = machineId,
            ConsumerAuthorizations = [new(firstPurchase, pool, 64, 90, null), new(secondPurchase, pool, 64, 90, null)]
        };
        long legacyCash = HouseholdAvailableCents(region, month, HouseholdUse.Games);
        Check(!DmRetailHasLegacyBuyerLinks(legacy), "same count, exact SKU and funding band are insufficient for legacy buyer identity");
        var repeatedBuyer = legacy with { DmLegacyBuyers = [new(firstPurchase, cohort.Id, missing.Id, machineId),
            new(secondPurchase, cohort.Id, missing.Id, machineId)] };
        Check(!DmRetailHasLegacyBuyerLinks(repeatedBuyer) && HouseholdAvailableCents(region, month, HouseholdUse.Games) == legacyCash,
            "duplicate routes cannot reuse one buyer layer or post another payment");
        int stocked = (int)Math.Min(2048, HouseholdAvailableCents(region, month, HouseholdUse.Hardware) / hardware.UnitMinor);
        Check(stocked >= 128, "fixture hardware budget");
        Assign(layer, hardware, stocked);
        Assign(missing, hardware, 128);
        Check(DmRetailHardwareDemand(region, machineId, 0, 1) >= stocked, "device orders replace zero legacy demand");
        Check(!DynamicMarketMonth.Retail.Intents.ContainsKey((region, gameId)), "no content before successful hardware receipt");
        Pay(hardware, "hardware-delivered", stocked, HouseholdUse.Hardware);
        var newGameOrders = DynamicMarketMonth.Retail.Intents.GetValueOrDefault((region, gameId));
        Check(newGameOrders?.Sum(i => i.Remaining) > 0, "compatible second-round content after device checkout");
        Check(newGameOrders.All(row => row.Buyer.Layer.Id != missing.Id) && missing.WalletMinor == 10000 && missing.Devices.Count == 0,
            "stockout neither charges nor opens compatibility");
        Check(DmRetailLimit(region, gameId, 1, game.UnitMinor, offerKey: wrong.Key) == 0, "same-price incompatible offer cannot consume checkout");
        Check(DmRetailLegacyGameUnits(region, console, null, machineId, 0) == 128, "opening legacy capacity does not contain this month shipments");
        Pay(game, "game-paid", 2, HouseholdUse.Games);
        DmRetailDelivered(region, gameId, "game-paid", 2, game.UnitMinor, offerKey: game.Key);
        long Active(string sku) => cohort.Layers.Where(l => DmCohortService.HasLicense(l, sku, "primary", GameMonth) == DmCohortEligibility.Yes).Sum(l => l.Count);
        Check(Active(license) == 2, "original receipt replay grants no additional licenses");
        void Refund(string original, string id, long amount, HouseholdUse use)
        {
            RefundHousehold(region, GameMonth, use, id, amount);
            DmRetailRefund(original, id, amount, revoke: true);
        }
        Refund("game-paid", "game-refund-a", 45, HouseholdUse.Games);
        Check(Active(license) == 2, "part refund below price keeps rights");
        Refund("game-paid", "game-refund-b", 45, HouseholdUse.Games);
        Refund("game-paid", "game-refund-b", 45, HouseholdUse.Games);
        Check(Active(license) == 1 && DynamicMarket.Retail.Receipts["game-paid"].RefundedMinor == 90, "split cumulative refund revokes once");
        Assign(missing, timeboxed, 2);
        Pay(timeboxed, "sub-paid", 2, HouseholdUse.Services);
        var holder = cohort.Layers.Single(l => l.Entitlements.ContainsKey("sub-paid"));
        Check(DynamicMarket.Retail.Receipts["sub-paid"].CashUse == DmUnitCashUse.Services &&
            holder.CashByUse == cash.Add(DmUnitCashUse.Services, -timeboxed.UnitMinor), "subscription debits only service cash");
        Check(DmRetailRenewable(holder, timeboxed.License, month) == null, "outside early renewal window");
        Check(DmRetailRenewable(cohort.Layers.First(l => l.Entitlements.ContainsKey("hardware-delivered")), machineId, month + 1) == null,
            "permanent licenses cannot renew");
        CloseDmRetail();
        Check(DynamicMarket.Genre.ClosedMonth == month, "retail closes experience and genre before next month");
        Open(month + 1);
        Assign(holder, renewal, 2);
        Pay(renewal, "sub-renewed", 2, HouseholdUse.Services);
        var renewed = cohort.Layers.Single(l => l.Entitlements.GetValueOrDefault("sub-paid")?.RenewalTerms.ContainsKey("sub-renewed") == true);
        Check(DynamicMarket.Retail.Receipts["sub-renewed"].CashUse == DmUnitCashUse.Services &&
            renewed.CashByUse == cash.Add(DmUnitCashUse.Services, -timeboxed.UnitMinor - renewal.UnitMinor), "renewal debits only service cash");
        Check(renewed.Entitlements.Count == 1 && renewed.Entitlements["sub-paid"].EndMonthExclusive == month + 4,
            "early renewal extends existing seat without creating an additional entitlement");
        Refund("sub-renewed", "sub-refund", renewal.UnitMinor, HouseholdUse.Services);
        var endpoints = cohort.Layers.SelectMany(l => l.Entitlements.Values.Where(right => right.Id == "sub-paid")).Select(right => right.EndMonthExclusive).Order().ToArray();
        Check(endpoints.SequenceEqual(new int?[] { month + 2, month + 4 }), "partial renewal refund rolls back only the purchased extension for one holder");
        var remainingBuyer = cohort.Layers.Single(l => l.Count == missing.Count - 2 && l.Entitlements.Count == 0);
        var reserveWallet = HouseholdFor(region, GameMonth);
        var (saving, unreserved) = DmCohortService.Split(remainingBuyer, 3, 21, GameMonth, "probe-saving", 0, "selected");
        ReplaceDmRetailLayer(new(cohort, remainingBuyer), saving, unreserved);
        saving.HardwareSavingRoomMinor = 70;
        RecordDmHardwareSavingsIntent(cohort, saving, 3, rounding.ProductId, 0);
        Check(ApplyDmHardwareSavings(reserveWallet, cohort, saving, GameMonth) == 70 &&
            ApplyDmHardwareSavings(reserveWallet, cohort, saving, GameMonth) == 0, "targeted hardware deposit is balanced and replay safe");
        Check(saving.HardwareSavingsPendingMinor == 70 && saving.HardwareSavingsMinor == 0 &&
            unreserved.HardwareSavingsPendingMinor == 0 && unreserved.HardwareSavingsMinor == 0, "only selected members reserve funds");
        Check(HouseholdHardwareSavingsAvailable(region, GameMonth) == 0 && reserveWallet.HardwareSavingsClosing == 210,
            "new deposits mature after the current month closes");
        CloseDmRetail();
        Open(month + 2);
        DmCohortService.PromotePendingSavings(saving);
        Check(HouseholdHardwareSavingsAvailable(region, GameMonth) == 210, "sealed deposits become next month purchasing reserve");
        Assign(saving, rounding, 3);
        double clearedUnit = DmRetailHardwareCashPrice(region, rounding.ProductId, halfCentPrice);
        long before = HouseholdAvailableCents(region, GameMonth, HouseholdUse.Hardware);
        long protectedBefore = HouseholdHardwareSavingsAvailable(region, GameMonth);
        Check(DmRetailHardwareDemand(region, rounding.ProductId, 0, halfCentPrice) == 3, "exact saved offer affordability");
        BookDmRetailHardwarePayment(region, rounding.ProductId, "retail-rounding", 3, clearedUnit);
        DmRetailDelivered(region, rounding.ProductId, "retail-rounding", 3, rounding.UnitMinor);
        BookDmRetailHardwarePayment(region, rounding.ProductId, "retail-rounding", 3, clearedUnit);
        DmRetailDelivered(region, rounding.ProductId, "retail-rounding", 3, rounding.UnitMinor);
        var exact = DynamicMarket.Retail.Receipts["retail-rounding"];
        var paid = cohort.Layers.Single(l => l.Entitlements.ContainsKey("retail-rounding"));
        Check(exact.UnitMinor == 101 && exact.Units * exact.UnitMinor == 303 &&
            exact.Region == region && exact.RegionalPaymentId == "retail-rounding" &&
            exact.Payers.Sum(p => p.Household.Count) == 3 &&
            exact.Payers.All(p => p.EconomyId == economy && p.CurrencyId == DmRetailCurrency &&
                p.OrdinaryMinorPerUnit == 31 && p.SavingsMinorPerUnit == 70) &&
            before - HouseholdAvailableCents(region, GameMonth, HouseholdUse.Hardware) == 93 &&
            protectedBefore - HouseholdHardwareSavingsAvailable(region, GameMonth) == 210 &&
            paid.HardwareSavingsMinor == 0 && paid.WalletMinor == saving.WalletMinor - 31,
            "three half-cent tickets post 303 total with 210 from selected reserves and 93 from free cash");
        Check(cohort.Count == layer.Count + missing.Count, "all population conserved");
        var ledgerBytes = JsonSerializer.SerializeToUtf8Bytes(DynamicMarket.Retail);
        var restoredLedger = JsonSerializer.Deserialize<DmRetailState>(ledgerBytes);
        Check(ledgerBytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(restoredLedger)), "retail ledger round trip");
        var restoredMachine = restoredLedger.Receipts["retail-rounding"];
        Check(restoredMachine.Payers.Sum(p => p.Household.Count * p.SavingsMinorPerUnit) == 210 &&
            restoredMachine.Payers.Sum(p => p.Household.Count * p.OrdinaryMinorPerUnit) == 93, "restored hardware payment sources");
        var refundsForGame = restoredLedger.Refunds.Values.Where(r => r.ReceiptId == "game-paid").ToArray();
        Check(refundsForGame.Length == 2 && refundsForGame.Sum(r => r.Minor) == 90 &&
            restoredLedger.Receipts["game-paid"].RefundedMinor == 90, "restored split refund unique");
        GD.Print($"RETAIL LEDGER PASS receipts={restoredLedger.Receipts.Count} refunds={restoredLedger.Refunds.Count}");
        CheckDmRetailPcEvidence(region, economy, Check);
        CheckDmRetailFirmStockout(region, economy, Check);
        CheckDmRetailCheckoutRuns(region, economy, Check);
        GD.Print($"DM RETAIL PASS assertions={checks}");
    }

    private static void CheckDmRetailCheckoutRuns(string region, string economy, Action<bool, string> check)
    {
        const int month = 7;
        const string supplier = "probe-survey", vendor = "studio/probe-pc", other = "studio/probe-other", sku = "probe-checkout-pc";
        var offer = new DmRetailOffer(region, sku, "hardware", DmExposureProductKind.Hardware, 100)
            { VendorId = vendor, PlatformId = nameof(Platform.PC) };
        var changedPrice = offer with { UnitMinor = 120 };
        var otherOffer = offer with { VendorId = other, UnitMinor = 130 };
        var active = new DmCoreMonth(month, 1) { Retail = new DmRetailMonth { Offers = new() } };
        foreach (var listing in new[] { offer, changedPrice, otherOffer }) active.Retail.Offers.Add(listing.Key, listing);
        var period = new DmSurveyPeriod { Escrow = 1, Terms = new(new(DmUnitSurveyClassification.Stockout, [economy]),
            DmSurveyMethod.Convenience, month, month, month, month, month, month, month, 1, 1, 0, 1, 0) };
        var contract = new DmSurveyContract { Id = "probe-checkout-contract", Buyer = "probe-buyer", Supplier = supplier,
            BuyerConfirmed = true, SupplierConfirmed = true, Status = DmSurveyContractStatus.Signed, Periods = [period] };
        var quote = new DmUnitMarketQuote(economy, region, sku, DmRetailCurrency, 100, vendor);
        var evidence = active.UnitMarketEvidence;
        evidence.RecordCheckoutWalletBlock(quote, new("probe-slots", 0, 4));
        evidence.Record(quote, DmUnitMarketOutcome.Stockout, new("probe-slots", 0, 3));
        evidence.Record(quote, DmUnitMarketOutcome.Stockout, new("probe-slots", 1, 2));
        evidence.Record(quote with { UnitMinor = 120 }, DmUnitMarketOutcome.Purchased, new("probe-slots", 0, 1));
        evidence.Record(quote with { VendorId = other, UnitMinor = 130 }, DmUnitMarketOutcome.Purchased, new("probe-slots", 1, 1));
        evidence.Record(quote with { VendorId = "studio/unverified" }, DmUnitMarketOutcome.Purchased, new("probe-slots", 2, 1));
        check(ReadCheckoutRuns(active, contract, period, period.Version, supplier, null, 1).Count == 0,
            "checkout frame is unavailable before retail closes");
        active.Retail.Closed = true;
        check(ReadCheckoutRuns(active, contract, period, period.Version, supplier, vendor, 1).Count == 0 &&
            ReadCheckoutRuns(active, contract, period, period.Version, supplier, null, 0).Count == 0 &&
            ReadCheckoutRuns(active, contract, period, period.Version + 1, supplier, null, 1).Count == 0,
            "checkout frame rejects discretionary vendor, zero invitations, and wrong period version");
        var runs = ReadCheckoutRuns(active, contract, period, period.Version, supplier, null, 1);
        check(runs.Count == 4 && runs.All(run => run.Month == month) &&
            runs.Count(run => run.Outcome == DmUnitMarketOutcome.Purchased) == 2,
            "market scope retains the whole frame and excludes unverified vendor observations");
        check(runs.Single(run => run.Outcome == DmUnitMarketOutcome.Stockout) is var shortage &&
            shortage.Quote.VendorId == vendor && shortage.Households == new DmCountryHouseholdSpan("probe-slots", 1, 2) &&
            runs.Single(run => run.Outcome == DmUnitMarketOutcome.WalletBlocked).Households.Start == 3,
            "only same vendor purchase clears stockout and overlapping wallet and stockout spans are deduplicated");
    }

    private void CheckDmRetailPcEvidence(string region, string economy, Action<bool, string> check)
    {
        var active = DynamicMarketMonth;
        var retail = active.Retail;
        const long ticket = 100;
        var buyers = new DmCohortLayer
        {
            Id = "dm-probe-pc-buyers", RootId = "dm-probe-pc-buyers", Count = 2, WalletMinor = 1000,
            CashByUse = new DmUnitCashWallet(0, 1000, 0, 0),
            HouseholdSpans = [new("dm-probe-pc-source", 0, 2)]
        };
        var group = new DmCohortGroup
        {
            Id = "dm-probe-pc-group", EconomyId = economy, ClassId = "2", PurposeId = "household",
            CurrencyId = DmRetailCurrency, Layers = [buyers]
        };
        DynamicMarket.Cohorts.Groups.Add(group);
        DynamicMarket.CountryUnits = DmCountryUnits.Freeze(null, active.Month, [new(economy, 2, "retail-probe")],
            [new(economy, buyers.HouseholdSpans.Single(), DmCountryComputerAccess.WithoutComputer)]);
        var pc = Hardware("dm-probe-pc", Platform.PC);
        var secondPc = Hardware("dm-probe-pc-second", Platform.PC);
        var console = Hardware("dm-probe-console-evidence", Platform.Console);
        var wallet = HouseholdFor(region, active.Month);
        long opening = wallet.Available(HouseholdUse.Hardware);
        int paymentCount = wallet.Payments.Count;
        int receiptCount = DynamicMarket.Retail.Receipts.Count;

        var pcIntent = Assign(buyers, pc, 2);
        RecordDmUnitHardwareStockout(region, pc.ProductId, ticket, 2, 1);
        RecordDmUnitHardwareStockout(region, pc.ProductId, ticket, 2, 1);
        check(Counts(pc) is { Stockout: 1, Purchased: null } && wallet.Payments.Count == paymentCount &&
            wallet.Available(HouseholdUse.Hardware) == opening && DynamicMarket.Retail.Receipts.Count == receiptCount &&
            buyers.WalletMinor == 1000 && buyers.Devices.Count == 0, "unpaid PC stockout records one household without charging or granting a device");

        Deliver(pc, "dm-probe-pc-paid");
        var first = group.Layers.Single(layer => layer.Devices.ContainsKey("dm-probe-pc-paid"));
        var original = DynamicMarket.Retail.Receipts["dm-probe-pc-paid"];
        check(Counts(pc) is { Purchased: 1, Stockout: 1 } && original.Payers.Single().Household.Start == 0 &&
            first.WalletMinor == 900 && wallet.Available(HouseholdUse.Hardware) == opening - ticket &&
            wallet.Payments.Count == paymentCount + 1, "paid PC delivery records the exact paying household and charges once");
        Deliver(pc, "dm-probe-pc-paid");
        check(Counts(pc) is { Purchased: 1, Stockout: 1 } && DynamicMarket.Retail.Receipts.Count == receiptCount + 1 &&
            wallet.Payments.Count == paymentCount + 1 && wallet.Available(HouseholdUse.Hardware) == opening - ticket &&
            first.WalletMinor == 900, "replaying a real PC receipt adds neither payments nor purchases");

        Assign(first, secondPc, 1);
        Deliver(secondPc, "dm-probe-pc-second-paid");
        check(Counts(secondPc) is { Purchased: 1 } && Statistics().Countries.Single().Counts.Purchased == 1 &&
            wallet.Available(HouseholdUse.Hardware) == opening - 2 * ticket,
            "two genuinely paid PC products count one household in the country total");

        Assign(pcIntent.Buyer.Layer, console, 1);
        RecordDmUnitHardwareStockout(region, console.ProductId, ticket, 1, 0);
        check(Counts(console) == null, "unpaid console stockout is outside PC evidence");
        Deliver(console, "dm-probe-console-evidence-paid");
        check(Counts(console) == null && Statistics().Countries.Single().Counts.Purchased == 1 &&
            wallet.Available(HouseholdUse.Hardware) == opening - 3 * ticket,
            "a different household pays for a console without entering PC evidence");

        Assign(group.Layers.Single(layer => layer.Devices.ContainsKey("dm-probe-console-evidence-paid")), pc, 1);
        Deliver(pc, "dm-probe-pc-restocked");
        var restocked = DynamicMarket.Retail.Receipts["dm-probe-pc-restocked"];
        check(Counts(pc) is { Purchased: 2, Stockout: 0 } && Statistics().Countries.Single().Counts.Purchased == 2 &&
            restocked.Payers.Single().Household.Start == 1 && wallet.Available(HouseholdUse.Hardware) == opening - 4 * ticket &&
            wallet.Payments.Count == paymentCount + 4, "same-month PC restock removes only the filled shortage and pays its own receipt");

        DmRetailOffer Hardware(string id, Platform platform)
        {
            var offer = new DmRetailOffer(region, id, "hardware", DmExposureProductKind.Hardware, ticket)
            { DeviceId = id, PlatformId = platform.ToString(), VendorId = PlayerTechCompany };
            retail.Offers.Add(offer.Key, offer);
            retail.Managed.Add((region, id));
            return offer;
        }
        DmRetailIntent Assign(DmCohortLayer layer, DmRetailOffer offer, long count)
        {
            var intent = new DmRetailIntent(new(group, layer), offer, count, 0);
            retail.Intents[(region, offer.ProductId)] = [intent];
            return intent;
        }
        void Deliver(DmRetailOffer offer, string id)
        {
            BookDmRetailHardwarePayment(region, offer.ProductId, id, 1, ticket / 100d);
            DmRetailDelivered(region, offer.ProductId, id, 1, ticket);
        }
        DmUnitMarketStatistics Statistics() => active.UnitMarketEvidence.Summarize(active.Month, []);
        DmUnitMarketCount Counts(DmRetailOffer offer) =>
            Statistics().Quotes.SingleOrDefault(row => row.Quote.ProductId == offer.ProductId).Counts;
    }

    private void CheckDmRetailOpeningBally(string region, string economy, int month, Action<bool, string> check)
    {
        string console = Platform.Console.ToString();
        var group = new DmCohortGroup { Id = "dm-probe-opening-bally", EconomyId = economy, ClassId = "2",
            Layers = [new() { Id = "dm-probe-opening-bally", Count = 40 }] };
        var bareSource = new DmCohortOpeningSource(region, console, BallySystemId, "", 0, -24, false, 8);
        var readySource = bareSource with { PurchaseMonth = -12, BallyBasicReady = true, Units = 12 };
        var opening = new DmCohortState();
        DmCohortService.SeedOpeningAssets(opening, [group], DmCohortGroupRegion, [bareSource, readySource], 20261215);
        var loaded = JsonSerializer.Deserialize<DmCohortState>(JsonSerializer.Serialize(opening));
        var layers = loaded.Groups.Single().Layers;
        var bare = layers.Single(layer => layer.Devices.ContainsKey(bareSource.Id));
        var ready = layers.Single(layer => layer.Devices.ContainsKey(readySource.Id));
        var game = new GameProject { Platform = Platform.Console, WizardPlan = new() { LanguageId = "BASIC", SystemIds = [BallySystemId] } };
        var offer = new DmRetailOffer(region, "dm-probe-bally-title", "Action", DmExposureProductKind.Content, 90)
        { PlatformId = console, SystemId = BallySystemId, Game = game };
        check(!DmRetailCompatible(bare, offer) && DmRetailCompatible(ready, offer),
            "the same loaded Bally model runs BASIC tapes only with BASIC readiness");
        var bareVintage = DmRetailGameCohort(bare.Devices[bareSource.Id], month);
        var readyVintage = DmRetailGameCohort(ready.Devices[readySource.Id], month);
        var noVintage = DmRetailGameCohort(ready.Devices[readySource.Id] with { OpeningPurchaseMonth = null }, month);
        check(bareVintage.B04PurchaseMonth == -24 && readyVintage.B04PurchaseMonth == -12 && noVintage.B04PurchaseMonth == null,
            "read-back compatibility cohorts preserve both opening vintages and absent vintage");
        var bareCoverage = new DmCohortDeviceCoverage(console, BallySystemId, "", 0, 13, false, bareSource.Id);
        var readyCoverage = new DmCohortDeviceCoverage(console, BallySystemId, "", 0, 12, true, readySource.Id);
        DmCohortDeviceCoverage[] coverage = [bareCoverage, readyCoverage];
        long exact = bare.Count + ready.Count;
        long anonymous = DmCohortService.AnonymouslyInstalledUnits(loaded.Groups, coverage, console, BallySystemId, "", 0);
        check(exact == 20 && anonymous == 5 && exact + anonymous == coverage.Sum(row => row.Units) && ready.Count == 12,
            "anonymous capacity excludes both exact Bally cohorts even without a hardware ID");
        check(DmCohortService.AnonymouslyInstalledUnits(loaded.Groups, [bareCoverage with { Units = 8 }, readyCoverage],
            console, BallySystemId, "", 0) == 0,
            "fully represented opening stock leaves no anonymous capacity");
        CheckDmRetailBallyLegacyRoute(loaded.Groups.Single(), bareCoverage, readyCoverage, month, check);
    }

    private void CheckDmRetailBallyLegacyRoute(DmCohortGroup group, DmCohortDeviceCoverage bare,
        DmCohortDeviceCoverage ready, int month, Action<bool, string> check)
    {
        var state = DynamicMarket.Cohorts;
        string region = DmCohortGroupRegion(group);
        var priorCoverage = state.OpeningDeviceCoverage.GetValueOrDefault(region);
        var priorGroups = state.Groups;
        var priorMonth = DynamicMarketMonth;
        state.Groups = [group];
        state.OpeningDeviceCoverage[region] = [bare, ready];
        try
        {
            OpenFixture();
            check(DmRetailLegacyGameUnits(region, ready.PlatformId, ready.SystemId, null, 0, ballyBasicReady: null) == 5 &&
                DmRetailLegacyGameUnits(region, ready.PlatformId, ready.SystemId, null, 0) == 0 &&
                DmRetailLegacyGameUnits(region, bare.PlatformId, bare.SystemId, null, 0, ballyBasicReady: false) == 5,
                "Bally BASIC checkout sees no anonymous units when only bare machines remain");
            state.OpeningDeviceCoverage[region] = [bare, ready with { Units = 15 }];
            OpenFixture();
            check(DmRetailLegacyGameUnits(region, ready.PlatformId, ready.SystemId, null, 0) == 3 &&
                DmRetailLegacyGameUnits(region, bare.PlatformId, bare.SystemId, null, 0, ballyBasicReady: false) == 5 &&
                DmRetailLegacyGameUnits(region, ready.PlatformId, ready.SystemId, null, 0, ballyBasicReady: null) == 8 &&
                DmRetailLegacyGameUnits(region, ready.PlatformId, ready.SystemId, null, 0) == 3,
                "Bally BASIC, bare and unfiltered opening capacities cache separately");
        }
        finally
        {
            DynamicMarketMonth = priorMonth;
            state.Groups = priorGroups;
            if (priorCoverage == null) state.OpeningDeviceCoverage.Remove(region);
            else state.OpeningDeviceCoverage[region] = priorCoverage;
        }
        void OpenFixture() => DynamicMarketMonth = new(month, 20261215) { Retail = new DmRetailMonth() };
    }
}
#endif
