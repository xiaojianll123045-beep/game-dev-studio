#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal object RunDmB04NaturalProbe(bool small = false)
    {
        const int month = 1;
        const int households = 100_000, smallLimit = 3;
        const string id = "qa-dm-b04-natural";
        const string hardware = "qa-dm-natural-pc";
        const string economy = "USA";
        DmProbeOpen(month);
        DmBusinessOpenMonth();
        DynamicMarketMonth.Retail = null;
        var plan = new SoftwareProject { DesktopId = id, Name = "QA DM Natural Media", Mode = SoftwareMode.Buyout,
            Price = 10, Year = 2010, LaunchDay = 1, Genre = (int)SoftwareCategory.Media,
            ProductLine = new() { LanguageId = "C", EngineId = "history/commercial_native_1998", EngineVersionId = "commercial_native_1998",
                ChannelChoice = SoftwareChannelChoice.Boxed } };
        // Use an installed, sellable desktop OS from the frozen opening inventory.
        var system = DmCohortOpeningSources(DmProbeRegion, 0)
            .Where(source => source.PlatformId == Platform.PC.ToString() && !string.IsNullOrEmpty(source.SystemId))
            .OrderByDescending(source => source.Units).ThenBy(source => source.Id, StringComparer.Ordinal)
            .Select(source => new SoftwareSystemSupport(source.SystemId, source.SystemMajor)).Distinct()
            .FirstOrDefault(target => PreviewSoftwareChannels(plan, target, DmProbeRegion, CalendarYearAt(0), SoftwarePlayerOwner,
                installedForm: MarketDeviceForm.Computer, salesMonth: 0).Any(channel => channel.Kind == SoftwareChannelKind.Boxed));
        DmProbeCheck(system != null, "natural B04 opening has no installed OS with a legal boxed channel");
        plan.ProductLine.Targets = [system];
        var release = new SoftwareRelease { Plan = plan, Rating = 80 };
        SoftwareProductLine.InitializeRelease(release, 0);
        _software.Library.Add(release);
        HardwareDevelopment.HardwareSystemSales.Add(new(month, system.SystemId, system.MajorVersion, hardware,
            IndustryDevice.Desktop, DmProbeRegion, households, 1));
        var household = DmProbeHousehold("qa-dm-natural", hardware, system.SystemId, system.MajorVersion, households, economy: economy);
        var originalLayer = household.Layers.Single();
        originalLayer.Attention = 45;
        DynamicMarket.Cohorts.OpeningDeviceCoverage[DmProbeRegion] = [new(Platform.PC.ToString(), system.SystemId, hardware, system.MajorVersion, households)];
        var listing = WithSoftwareChannels(SoftwarePlayerOwner, HomeRegion, month,
            new(release, 1, 0, 0, 0, 1, 1, 0, 0, 1, plan.ProductLine.RegionalPrice));
        var runtime = B06SoftwareRuntime(release, system, hardware, month);
        var channels = listing.Channels(system, DmProbeRegion, MarketDeviceForm.Computer);
        Godot.GD.Print("DM_SOFTWARE_SHELF " + System.Text.Json.JsonSerializer.Serialize(new
        {
            small, HomeRegion, HomeEconomy, listing.OpenRegions, system.SystemId, system.MajorVersion,
            channelOpen = MarketChannelOpen(SoftwarePlayerOwner, MarketChannelKind.Software, DmProbeRegion, month, HomeRegion),
            reach = channels.Sum(channel => channel.Share * channel.ReachMultiplier),
            channels = channels.Select(channel => new { Kind = channel.Kind.ToString(), channel.Share, channel.ReachMultiplier }),
            catalog = SoftwareMarketCatalog().Any(entry => entry.Release == release),
            launchDay = plan.LaunchDay, closeDay = _calendar.Start(month),
            distribution = B07SoftwareDistributionAllowed(release, month),
            orders = IndustryServiceLifeAcceptsOrders(id),
            target = SoftwareRuntimeTargets(release).Contains(system), runtime.CanRun, runtime.MarketWeight,
            hardwareQualified = runtime.MeetsRequirements(1, 0, plan.ProductLine.MinimumPerformance, plan.ProductLine.MinimumMemoryMb)
        }));
        FreezeDmRetail();
        string sku = DmSoftwareSku(release);
        var retail = DynamicMarketMonth.Retail;
        DmProbeCheck(retail.PublicListings.ContainsKey((DmProbeRegion, sku)), "natural B04 did not publish a regional shelf offer");
        DmProbeCheck(DmRetailManaged(DmProbeRegion, sku), "natural B04 shelf offer has no compatible regional household");
        if (DmRetailDiagnosticsEnabled)
        {
            var active = DynamicMarketMonth;
            var layer = originalLayer;
            var quote = retail.PublicListings[(DmProbeRegion, sku)];
            var counter = retail.Diagnostics.Counters.GetValueOrDefault((DmProbeRegion, DmExposureProductKind.Software));
            string market = DmRetailPoolEconomy(economy, DmProbeRegion);
            string derived = new DmRetailCohortBudget(active, 0).Representative(new(household, layer));
            var buyer = new DmRetailLayer(household, layer);
            var buffer = new System.Buffers.ArrayBufferWriter<byte>();
            using var writer = new System.Text.Json.Utf8JsonWriter(buffer);
            string profile = WriteRetailProfileKey(buyer, buffer, writer, layer.HardwareSavingsMinor);
            object CompareDecision(string key)
            {
                var candidates = DmExposureDecision.PullShared(retail.Pools,
                    new DmExposureBuyer(key, market, 0, 0, 0) { AccessiblePlatforms = [Platform.PC.ToString()] }, 0);
                var result = DecideDmRetailProfile(active, buyer, DmExposurePools.Key(key, profile), layer.Count, 0, false, false, candidates);
                return new
                {
                    key, candidates = candidates.SelectMany(batch => batch).Count(candidate => candidate.Offer.OfferId == quote.Key),
                    observations = result.Observations.Where(row => row.ProductId == sku).Select(row => new
                    { row.Reached, row.Aware, row.Considered, row.Eligible, row.Selected, Block = row.Block.ToString() }),
                    actions = result.Actions.Select(row => new { Kind = row.Kind.ToString(), row.Count })
                };
            }
            Godot.GD.Print("DM_SOFTWARE_DECISION " + System.Text.Json.JsonSerializer.Serialize(new
            {
                small, bounded = DmBoundedRetailEnabled, layer.Id, derived,
                original = CompareDecision(layer.Id), derivedDecision = CompareDecision(derived),
                countryRuns = DynamicMarket.CountryUnits?.Month == active.Month
                    ? DmCountryUnits.CohortRuns(DynamicMarket.CountryUnits, household, layer).Count() : 0,
                reach = counter?.ProductReach.GetValueOrDefault(sku),
                incompatible = counter?.ProductIncompatible.GetValueOrDefault(sku),
                wallet = counter?.ProductWallet.GetValueOrDefault(sku),
                other = counter?.ProductOtherBlocks.GetValueOrDefault(sku),
                price = quote.UnitMinor, block = DmRetailEligibility(layer, quote, active.Month).Block.ToString()
            }));
        }
        var intents = retail.Intents.GetValueOrDefault((DmProbeRegion, sku));
        long desired = intents?.Sum(x => x.Remaining) ?? 0;
        DmProbeCheck(desired > 0, "natural B04 did not draw a purchase intent for the managed shelf offer");
        if (small)
        {
            long price = retail.PublicListings[(DmProbeRegion, sku)].UnitMinor;
            DmProbeCheck(price > 0 && desired > smallLimit, "small B04 must have paid demand above its settlement cap");
            // The software budget is 10% of wallet income. Cap settlement after the real draw.
            Industry.HouseholdBook.Regions[DmProbeRegion] = HouseholdWallet.Open([smallLimit * price * 10, 0, 0], 1);
        }
        SettleRegionalSoftwareMarket();
        var receipts = DynamicMarket.Retail.Receipts.Values.Where(row => row.ProductId == sku).ToArray();
        DmProbeCheck(receipts.Length > 0 && receipts.Sum(x => x.Units) <= desired && receipts.All(row => row.Audiences.Single().EconomyId == economy),
            "natural B04 intent did not produce a regional payment and receipt");
        var account = release.ProductLine.Regions[DmProbeRegion];
        DmProbeCheck(account.Orders == receipts.Sum(x => x.Units) && account.Returns == receipts.Sum(x => x.RevokedUnits),
            "natural B04 receipts and returns do not reconcile");
        if (small)
        {
            var receipt = receipts.Single();
            var wallet = Industry.HouseholdBook.Regions[DmProbeRegion];
            string paymentId = $"{HouseholdUse.Software}:{receipt.Id}";
            long rights = household.Layers.Where(layer => layer.Entitlements.Values.Any(right =>
                right.OrderId == receipt.Id && right.RevokedMonth == null)).Sum(layer => layer.Count);
            DmProbeCheck(receipt.Units == smallLimit && receipt.UnitMinor > 0 &&
                wallet.Payments.TryGetValue(paymentId, out var payment) && payment.Gross == smallLimit * receipt.UnitMinor &&
                payment.Immediate == receipt.RevokedUnits * receipt.UnitMinor && rights == receipt.Units - receipt.RevokedUnits &&
                household.Count == households, "small B04 payment, rights, or household population did not reconcile");
            int receiptCount = DynamicMarket.Retail.Receipts.Count, paymentCount = wallet.Payments.Count;
            SettleRegionalSoftwareMarket();
            DmProbeCheck(receiptCount == DynamicMarket.Retail.Receipts.Count && paymentCount == wallet.Payments.Count &&
                account.Orders == smallLimit && account.Returns == receipt.RevokedUnits, "same-month small B04 replay duplicated checkout");
        }
        return new { desired, account.Orders, account.Returns };
    }
}
#endif
