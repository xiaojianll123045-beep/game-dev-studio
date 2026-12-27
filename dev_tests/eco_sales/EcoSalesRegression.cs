#if DEBUG
using System;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    internal bool EcoRegionalBuyChannel(AIStudio studio, string region)
    {
        string owner = GameRegionRivalOwner(studio.Name);
        var quote = F02ChannelQuote(owner, region, true, studio);
        var wallet = studio.Wallet;
        decimal reserve = GameMediaFixturePayroll(studio);
        string reason = quote.BlockReason ?? (wallet.Available - reserve < quote.DueNow ? "payroll-reserve" : null);
        bool opened = reason == null && F02SetChannel(quote, owner, studio) && GameRegionAccess(owner, region, GameMonth);
        decimal paid = -studio.Wallet.ChangeFrom(wallet);
        if (opened && paid != quote.DueNow || !opened && paid != 0)
            throw new InvalidOperationException($"eco_sales: channel payment mismatch for {studio.Name}/{region}");
        Godot.GD.Print($"ECO_REGIONAL_ADMISSION region={region} home={StudioOfficeRegion(studio)} studio={studio.Name} opened={opened} due={quote.DueNow} paid={paid} reserve={reserve} reason={reason ?? (opened ? "approved" : "channel-not-open")}");
        return opened;
    }

    private static decimal GameMediaFixturePayroll(AIStudio studio) =>
        (decimal)studio.SeniorPayrollDue + (decimal)studio.MonthlyStaffCost;

    internal void EcoRegionalPrepareDestination(GameProject game, AIStudio studio, string region) =>
        F02PursueLicensedRegion(game, studio, region);

    internal EngineExport EcoRegionalDesktopBuild(AIStudio studio, string region, bool buySdk)
    {
        string company = RivalTechCompany(studio.Name);
        var cohorts = GameDeviceCohorts(region, Platform.PC, GameMonth).Where(cohort => cohort.Units >= 34).ToArray();
        foreach (var system in TechAvailability.AvailableSystemIds.Order(StringComparer.Ordinal))
        foreach (var route in EcosystemDevelopmentRoutes(system, GameMonth))
        {
            if (MarketSystemForm(system, MarketDeviceForm.Computer) != MarketDeviceForm.Computer) continue;
            var game = new GameProject { Platform = Platform.PC, B02RequiresExplicitSystems = true, WizardPlan = new()
                { SystemIds = [system], SystemMajors = new() { [system] = route.MajorVersion } } };
            if (!cohorts.Any(cohort => GameRunsInCohort(game, null, Platform.PC, cohort, GameMonth))) continue;
            var languages = TechAvailability.AvailableLanguageIds.Where(language => F11LanguageEntitled(company, language) &&
                LanguageResearch.Supplement.QueryLanguageSystem(language, system, CalendarYearAt(GameMonth),
                    LanguageResearchSupplement.SystemProfile(language)) == TechSupportStatus.Supported).ToArray();
            if (languages.Any(language => EcosystemEngineBuild(language, route, company, GameMonth)))
                return new(system, route.MajorVersion);
            if (!buySdk || languages.Length == 0 || HasSoftwarePlatformSdk(company, route)) continue;
            if (OsProjects.FindProduct(system) is { } product &&
                !B06OsLicenseAllowed(product, product.FindVersion(route.MajorVersion), company, GameMonth, null)) continue;
            var quote = B02BestStudioSdkQuote(studio, SystemSdkTarget(system, route.MajorVersion));
            decimal reserve = GameMediaFixturePayroll(studio);
            var before = studio.Wallet;
            if (quote.CanBuy && quote.Due <= studio.Wallet.Available - reserve && TryBuyPlatformSdk(quote, studio) &&
                languages.Any(language => EcosystemEngineBuild(language, route, company, GameMonth)))
            {
                Godot.GD.Print($"ECO_REGIONAL_SDK region={region} studio={studio.Name} system={system} major={route.MajorVersion} paid={-studio.Wallet.ChangeFrom(before)}");
                return new(system, route.MajorVersion);
            }
        }
        return null;
    }

    partial void DebugEcoConsoleSales(IndustryRivalFirm firm, AIStudio studio, IndustryPlatformTarget target, string region, int units)
    {
        GetNode<GameDevManager>("GameDevManager").EcoConsoleSettlement(studio, target, region, units);
    }
}

public partial class GameDevManager
{
    internal void EcoRegionalDesktopPayments(string selectedRegion = null) =>
        EcoRegionalDesktopPayments(selectedRegion, foreignOnly: false, localOnly: false);

    internal void EcoRegionalForeignDesktopPayment(string region) =>
        EcoRegionalDesktopPayments(region ?? throw new ArgumentNullException(nameof(region)), foreignOnly: true, localOnly: false);

    internal void EcoRegionalLocalDesktopPayment(string region) =>
        EcoRegionalDesktopPayments(region ?? throw new ArgumentNullException(nameof(region)), foreignOnly: false, localOnly: true);

    private void EcoRegionalDesktopPayments(string selectedRegion, bool foreignOnly, bool localOnly)
    {
        if (selectedRegion != null && selectedRegion is not ("CAS" or "SAS"))
            throw new ArgumentOutOfRangeException(nameof(selectedRegion));
        int month = _gm.GameMonth;
        var roster = _gm.GetNode<CompetitorAI>("CompetitorAI").OperatingStudios.ToArray();
        var studios = roster.Where(studio => !_gm.CourtFrozen(studio.Name))
            .OrderByDescending(studio => studio.Wallet.Available).ToArray();
        foreach (string region in selectedRegion == null ? new[] { "CAS", "SAS" } : new[] { selectedRegion })
        {
            string other = region == "CAS" ? "SAS" : "CAS";
            var local = studios.Where(studio => _gm.StudioOfficeRegion(studio) == region).ToArray();
            var admitted = studios.Where(studio => _gm.GameRegionAccess(_gm.GameRegionRivalOwner(studio.Name), region, month)).ToArray();
            var cohorts = _gm.GameDeviceCohorts(region, Platform.PC, month).ToArray();
            var natural = local.Intersect(admitted).Select(studio => (Studio: studio, Build: _gm.EcoRegionalDesktopBuild(studio, region, false)))
                .Where(candidate => candidate.Build != null).ToArray();
            var blocked = studios.FirstOrDefault(studio => !admitted.Contains(studio));
            if (blocked == null) throw new InvalidOperationException($"eco_sales: missing closed-channel control for {region}");
            var control = new GameProject { Platform = Platform.PC };
            if (_gm.B02GameCohortReach(control, _gm.GameRegionRivalOwner(blocked.Name), region, Platform.PC, month, null) != 0)
                throw new InvalidOperationException($"eco_sales: closed channel reached {region}");
            Godot.GD.Print($"ECO_REGIONAL_ROSTER region={region} operating={roster.Length} registeredLocal={roster.Count(studio => _gm.StudioOfficeRegion(studio) == region)} activeLocal={local.Length} admitted={admitted.Length} naturalQualified={natural.Length} cohorts={cohorts.Length} cohortsAtLeast34={cohorts.Count(cohort => cohort.Units >= 34)} devices={cohorts.Sum(cohort => cohort.Units)} rejected={blocked.Name}");
            var eligible = foreignOnly ? (Studio: (AIStudio)null, Build: (EngineExport)null) : natural.FirstOrDefault();
            if (!foreignOnly && !localOnly && eligible.Studio == null)
                eligible = local.Intersect(admitted).Select(studio => (Studio: studio, Build: _gm.EcoRegionalDesktopBuild(studio, region, true)))
                    .FirstOrDefault(candidate => candidate.Build != null);
            if (!localOnly && eligible.Studio == null)
            {
                var destinationLanguages = _gm.GameLocalizationLanguages(region);
                foreach (var studio in studios.Except(local).OrderByDescending(studio => admitted.Contains(studio)))
                {
                    string home = _gm.StudioOfficeRegion(studio);
                    if (home == null || !destinationLanguages.Contains(_gm.GameLocalizationLanguages(home).FirstOrDefault())) continue;
                    string owner = _gm.GameRegionRivalOwner(studio.Name);
                    if (AtlasSales.Coverage(_gm.GameSellerEconomy(owner), region, _gm.CalendarYearAt(month), null, month % 12 + 1) <= 0) continue;
                    var build = _gm.EcoRegionalDesktopBuild(studio, region, false);
                    if (build == null) continue;
                    if (!admitted.Contains(studio) && !_gm.EcoRegionalBuyChannel(studio, region)) continue;
                    eligible = (studio, build);
                    break;
                }
            }
            if (eligible.Studio == null)
                throw new InvalidOperationException($"eco_sales: no qualified {(localOnly ? "natural local" : "local or paid-channel")} desktop publisher in {region}");
            string publisherHome = _gm.StudioOfficeRegion(eligible.Studio);
            if (foreignOnly && (publisherHome == null || publisherHome == region))
                throw new InvalidOperationException($"eco_sales: expected a foreign publisher for {region}");
            if (localOnly && publisherHome != region)
                throw new InvalidOperationException($"eco_sales: expected a local publisher for {region}");
            long before = _gm.HouseholdAvailableCents(region, month, HouseholdUse.Games);
            long otherBefore = _gm.HouseholdAvailableCents(other, month, HouseholdUse.Games);
            EcoConsoleSettlement(eligible.Studio, null, region, 34, eligible.Build, regional: true);
            long paid = before - _gm.HouseholdAvailableCents(region, month, HouseholdUse.Games);
            if (paid <= 0 || _gm.HouseholdAvailableCents(other, month, HouseholdUse.Games) != otherBefore ||
                _gm.StudioOfficeRegion(eligible.Studio) != publisherHome)
                throw new InvalidOperationException($"eco_sales: {region} payment affected {other} household funds");
            Godot.GD.Print($"ECO_REGIONAL_PAYMENT region={region} home={publisherHome} studio={eligible.Studio.Name} other={other} paidCents={paid} otherDebit=0 foreignOnly={foreignOnly} localOnly={localOnly}");
        }
    }

    internal void EcoDesktopMediaComparison()
    {
        foreach (var studio in _gm.GetNode<CompetitorAI>("CompetitorAI").OperatingStudios.OrderByDescending(s => s.Wallet.Available))
        {
            if (_gm.CourtFrozen(studio.Name) || _gm.B02RivalDesktopBuild(studio, -1) is not { } build) continue;
            var game = new GameProject { Platform = Platform.PC, B02RequiresExplicitSystems = true,
                WizardPlan = new() { SystemIds = [build.SystemId], SystemMajors = new() { [build.SystemId] = build.SystemMajor } } };
            foreach (var area in RegionalMarket.Regions)
            {
                if (!_gm.GameRegionAccess(_gm.GameRegionRivalOwner(studio.Name), area, _gm.GameMonth)) continue;
                if (!_gm.GameDeviceCohorts(area, Platform.PC, _gm.GameMonth).Any(c => c.Units >= 34 &&
                    _gm.GameRunsInCohort(game, null, Platform.PC, c, _gm.GameMonth))) continue;
                EcoConsoleSettlement(studio, null, area, 34, build);
                return;
            }
        }
        throw new InvalidOperationException("eco_sales: no compatible desktop cohort and licensed studio");
    }

    // Controlled launch order after the SDK and installed-device checks in EcoDeviceProbe.
    internal void EcoConsoleSettlement(AIStudio studio, IndustryPlatformTarget target, string region, int units, EngineExport desktop = null, bool regional = false)
    {
        int month = _gm.GameMonth;
        var form = desktop == null ? Platform.Console : Platform.PC;
        var stock = new GameTradeInventory { Mix = GameTradeMix.PhysicalOnly, AutoReorder = false };
        var sku = _gm.TradeSkuFor(stock, form, target, month);
        var account = new GameSalesAccount { TradeInventory = stock, UnitValue = 22, BaseReferencePrice = 40 };
        var release = new AIStudio.AIGameRelease { Name = "Console settlement fixture", WorkSerial = long.MaxValue - 1,
            ReleaseMonth = month, Score = 80, EngineSlot = -1, Genre = GameInitialUnlocks.StartGenres.First(),
            Theme = GameInitialUnlocks.StartThemes.First(), MarketSales = new() { Account = account, Target = target,
                B02DesktopBuild = desktop, Quality = 80, Review = 80, EngineSlot = -1, Lifetime = 36 } };
        var seller = new StudioGameSeller(_gm, _gm.GetNode<CompetitorAI>("CompetitorAI"), studio, release);
        var game = seller.Product();
        if (regional)
        {
            string owner = _gm.GameRegionRivalOwner(studio.Name);
            string reason = _gm.FixF02PrepareGame(game, studio);
            if (reason != null) throw new InvalidOperationException($"eco_sales: publication blocked for {region}: {reason}");
            _gm.FixF02RecordGamePublication(game);
            _gm.EcoRegionalPrepareDestination(game, studio, region);
            if (!_gm.CanAdapt(game, owner, region, month) || !_gm.GameRegionAccess(owner, region, month) ||
                _gm.B02GameCohortReach(game, owner, region, form, month, target) <= 0 ||
                !_gm.B02GameRouteApproved(game, owner, region, form, month, target, sku.Medium))
                throw new InvalidOperationException($"eco_sales: physical route not eligible in {region}");
        }
        var terms = new GameReleasePriceTerms(PriceModel.BuyToPlay, 22, 22, 22, 0, 0, 0, 0);
        var order = new GameRegionOrder(region, form, units, terms.SalePrice)
            { B01System = desktop?.SystemId, B01SystemMajor = desktop?.SystemMajor ?? 0 };
        long opening = _gm.HouseholdAvailableCents(region, month, HouseholdUse.Games);
        var control = QuoteGameTrade(game, account, [order], null, null, units, 0, 0, terms, month, seller, null).Close;
        var rules = GameTradeRules.Settings.Media[sku.Medium];
        int batchUnits = Math.Max(rules.Minimum, units);
        var minimumBatch = _gm.QuoteGameMediaBatch(game, stock, sku, target, seller, rules.Minimum, month - rules.Lead)
            ?? throw new InvalidOperationException("eco_sales: minimum launch batch unavailable");
        var minimumStock = stock.Copy();
        minimumStock.Orders.Add(minimumBatch);
        account.TradeInventory = minimumStock;
        var minimum = QuoteGameTrade(game, account, [order], null, null, units, 0, 0, terms, month, seller, null);
        account.TradeInventory = stock;
        var batch = _gm.QuoteGameMediaBatch(game, stock, sku, target, seller, batchUnits, month - rules.Lead)
            ?? throw new InvalidOperationException("eco_sales: console launch batch unavailable");
        var initialWallet = studio.Wallet;
        decimal cost = (decimal)(batch.Manufacturing + batch.License);
        decimal reserve = (decimal)(studio.SeniorPayrollDue + studio.MonthlyStaffCost * rules.Lead) + 100;
        if (BuyLaunchMedia(game, stock, batch, seller, null, initialWallet.Available) || stock.Orders.Count != 0 ||
            studio.Wallet != initialWallet || !BuyLaunchMedia(game, stock, batch, seller, null, reserve) ||
            studio.Wallet.ChangeFrom(initialWallet) != -cost || studio.Wallet.Available < reserve)
            throw new InvalidOperationException("eco_sales: payroll reserve or purchase amount");
        var deal = new OriginalProductOrder(studio.Name, "fixture", studio.Name, release.Name, release.Genre, release.Theme,
            OriginalProductAgreement.CoProduction, null, month - rules.Lead, month, 300, 300, .5, 3, 3, 0)
            { PendingWorkSerial = release.WorkSerial, EcoLaunchMedia = stock, EcoMediaPublisher = studio.Name };
        deal = JsonSerializer.Deserialize<OriginalProductOrder>(JsonSerializer.Serialize(deal));
        var restored = _gm.GetNode<CompetitorAI>("CompetitorAI").OriginalMediaProduct(studio, deal, month);
        account.TradeInventory = restored.TradeBeforeRelease;
        if (account.TradeInventory.Orders.Single() != batch || account.TradeInventory.OnHand(sku) != 0 ||
            batch.Arrives != month || studio.Wallet.ChangeFrom(initialWallet) != -cost)
            throw new InvalidOperationException("eco_sales: restored launch order");
        var (close, inventory) = QuoteGameTrade(game, account, [order], null, null, units, 0, 0, terms, month, seller, null);
        int paid = close.Lines.Sum(l => l.Paid);
        if (paid <= 0 || paid > units || close.Net <= 0 || close.Lines.Any(l => l.Paid > 0 && l.Sku != sku))
            throw new InvalidOperationException($"eco_sales: console paid={paid} supply={units} net={close.Net} sku={sku}");
        if (regional)
        {
            foreach (var line in close.Lines)
                Godot.GD.Print($"ECO_REGIONAL_TRADE_LINE region={line.Region} route={line.Route} gross={line.Gross} retailTax={line.RetailTax} channelFee={line.ChannelFee} platformFee={line.PlatformFee} delivery={line.Delivery} net={line.Net}");
            Godot.GD.Print($"ECO_REGIONAL_TRADE_CLOSE region={region} dealerPaid={close.DealerPaid} net={close.Net}");
        }
        var receipt = new GameSalesReceipt(month, 0, 1, 1, 1, 0, 1, 1, 1, 1, close.Lines.Sum(l => l.Units),
            close.Lines.Sum(l => l.Gross), (float)close.Net, null, 0) { Trade = close, Pricing = terms, NextTradeInventory = inventory };
        CommitGameTrade(game, receipt, seller);
        if (regional)
        {
            long settled = _gm.HouseholdAvailableCents(region, month, HouseholdUse.Games);
            EcoChargeGame(_gm, game, receipt);
            if (_gm.HouseholdAvailableCents(region, month, HouseholdUse.Games) != settled)
                throw new InvalidOperationException($"eco_sales: duplicate receipt debited {region}");
        }
        account.Receipts.Add(receipt);
        var before = studio.Wallet;
        seller.SchedulePayout(month, month, receipt.Net);
        decimal received = studio.Wallet.ChangeFrom(before);
        int lost = control.Lines.Sum(l => l.Stockout), missing = close.Lines.Sum(l => l.Stockout);
        int minimumPaid = minimum.Close.Lines.Sum(l => l.Paid);
        int minimumLost = minimum.Close.Lines.Sum(l => l.Stockout);
        if (minimumPaid > rules.Minimum || minimumPaid > paid || minimumLost < missing ||
            minimum.Close.Lines.Sum(l => l.Paid + l.Stockout + l.Pirated + l.Refunds) != units ||
            minimumStock.Orders.Count != 1 || minimumStock.OnHand(sku) != 0)
            throw new InvalidOperationException("eco_sales: paired launch stock quote diverged");
        double minimumCost = minimumBatch.Manufacturing + minimumBatch.License;
        double expandedCost = batch.Manufacturing + batch.License;
        Godot.GD.Print($"ECO_MEDIA_PAIRED orders={units} minimum={minimumBatch.Units} minimumPaid={minimumPaid} minimumLost={minimumLost} minimumCost={minimumCost} minimumQuotedAfterMedia={minimum.Close.Net - minimumCost} expanded={batch.Units} expandedPaid={paid} expandedLost={missing} expandedCost={expandedCost} expandedQuotedAfterMedia={close.Net - expandedCost}");
        int pirates = close.Lines.Sum(l => l.Pirated), returned = close.Lines.Sum(l => l.Refunds);
        int remaining = inventory.OnHand(sku) + inventory.Dealers.Where(d => d.Sku == sku).Sum(d => d.Units);
        if (control.Lines.Any(l => l.Paid > 0) || lost <= missing || remaining + paid != batchUnits ||
            units != paid + missing + pirates + returned || stock.Orders.Count != 1)
            throw new InvalidOperationException("eco_sales: launch stock comparison");
        Godot.GD.Print($"ECO_MEDIA_COMPARE simulatedOrderMonth={batch.Ordered} chargedMonth={month} arrivalMonth={batch.Arrives} orders={units} baselineLost={lost} ordered={batchUnits} manufacture={batch.Manufacturing} license={batch.License} reserve={reserve} arrived={batch.Units} paid={paid} missing={missing} piracy={pirates} refunds={returned} remaining={remaining} received={received} walletDelta={studio.Wallet.ChangeFrom(initialWallet)}");
        if (received <= 0 || account.GroupNetByMonth?[month] != received ||
            opening - _gm.HouseholdAvailableCents(region, month, HouseholdUse.Games) != paid * 2200L)
            throw new InvalidOperationException("eco_sales: console payout or household charge diverged");
        Godot.GD.Print($"ECO_CONSOLE_ORDER controlled={units} paid={paid} net={received} sku={sku}");
        EcoCheckGameMediaPayroll(game, seller, sku, target, month);
    }

    private void EcoCheckGameMediaPayroll(GameProject game, StudioGameSeller seller, GameTradeSku sku,
        IndustryPlatformTarget target, int month)
    {
        if (GameMediaPayrollReserve(75m, 100m, 2, 200m) != 275m ||
            GameMediaPayrollReserve(75m, 100m, 2, 400m) != 400m ||
            GameMediaPayrollReserve(75m, 100m, 0, 0m) != 175m)
            throw new InvalidOperationException("eco_sales: overdue payroll, lead or cooperation reserve");

        var stock = new GameTradeInventory();
        var rules = GameTradeRules.Settings.Media[sku.Medium];
        int order = checked(rules.Minimum * 2);
        var minimum = _gm.QuoteGameMediaBatch(game, stock, sku, target, seller, rules.Minimum, month)
            ?? throw new InvalidOperationException("eco_sales: payroll minimum quote unavailable");
        var full = _gm.QuoteGameMediaBatch(game, stock, sku, target, seller, order, month)
            ?? throw new InvalidOperationException("eco_sales: payroll full quote unavailable");
        decimal minimumCost = (decimal)(minimum.Manufacturing + minimum.License);
        decimal fullCost = (decimal)(full.Manufacturing + full.License);
        var wallet = seller.Owner.Wallet;
        decimal tightReserve = wallet.Available - minimumCost;
        if (minimumCost <= 0 || fullCost <= minimumCost ||
            BuyPlannedGameMedia(game, stock, sku, target, seller, null, order, rules.Minimum, month, wallet.Available) ||
            seller.Owner.Wallet != wallet || stock.Orders.Count != 0 ||
            !BuyPlannedGameMedia(game, stock, sku, target, seller, null, order, rules.Minimum, month, tightReserve) ||
            stock.Orders.Single() != minimum || seller.Owner.Wallet.ChangeFrom(wallet) != -minimumCost ||
            seller.Owner.Wallet.Available < tightReserve)
            throw new InvalidOperationException("eco_sales: payroll purchase reduction or rejection");

        var restored = JsonSerializer.Deserialize<GameTradeInventory>(JsonSerializer.Serialize(stock));
        var paidWallet = seller.Owner.Wallet;
        if (BuyPlannedGameMedia(game, restored, sku, target, seller, null, order, rules.Minimum, month) ||
            restored.Orders.Single() != minimum || restored.Pipeline(sku, month - 1) != minimum.Units)
            throw new InvalidOperationException("eco_sales: restored purchase duplicated");
        restored.Deliver(minimum.Arrives, minimum.Arrives - 1);
        restored.Deliver(minimum.Arrives, minimum.Arrives);
        if (restored.OnHand(sku) != minimum.Units || seller.Owner.Wallet != paidWallet)
            throw new InvalidOperationException("eco_sales: restored delivery or cash duplicated");
        Godot.GD.Print($"ECO_MEDIA_PAYROLL proposed={order} reduced={minimum.Units} paid={minimumCost} retained={paidWallet.Available} arrived={restored.OnHand(sku)} replayCharge=0");
    }

    internal void EcoCheckQuoteParity(int month)
    {
        var title = new GameProject { DesktopId = "eco_quote_parity", Name = "Quote parity", Platform = Platform.PC,
            IsReleased = true, OriginalReleaseMonth = month, SuggestedPrice = 22, FinalScore = 74,
            Genre = GameInitialUnlocks.StartGenres.First(), Theme = GameInitialUnlocks.StartThemes.First(),
            Market = new() { UnitValue = 22, BaseReferencePrice = 40, ReferencePrice = 40 } };
        var stock = new GameTradeInventory { Mix = GameTradeMix.PhysicalOnly, AutoReorder = false, GenericPcMedium = IndustryMedium.Disk };
        var sku = _gm.TradeSkuFor(stock, Platform.PC, null, month);
        var terms = new GameReleasePriceTerms(PriceModel.BuyToPlay, 22, 22, 22, 0, 0, 0, 0);
        foreach (int supply in new[] { 20, 100 })
        {
            title.Market.TradeInventory = stock.Copy();
            title.Market.TradeInventory.MoveStock(sku, supply);
            var row = new GameRegionOrder(_gm.HomeRegion, Platform.PC, 80, terms.SalePrice);
            var old = QuoteGameTrade(title, title.Market, [row], null, null, 80, 0, 0, terms, month, null, null);
            var current = QuoteGameTradeWithDenials(title, title.Market, [row], null, null, 80, 0, 0, terms, month, null, null);
            var lines = old.Close.Lines;
            if (!lines.Any(l => l.Paid > 0) || !lines.Select(l => (l.Price, l.Units, l.Paid, l.Gross, l.Net))
                    .SequenceEqual(current.Close.Lines.Select(l => (l.Price, l.Units, l.Paid, l.Gross, l.Net))) ||
                old.Close.Net != current.Close.Net || old.Inventory.OnHand(sku) != current.Inventory.OnHand(sku) ||
                title.Market.TradeInventory.OnHand(sku) != supply)
                throw new InvalidOperationException($"eco_sales: quote parity failed at stock {supply}");
        }
    }
}

internal static class EcoSalesRegression
{
    internal static void Live(GameManager game)
    {
        int month = game.GameMonth;
        string region = game.HomeRegion;
        long Games() => game.HouseholdAvailableCents(region, month, HouseholdUse.Games);
        long Services() => game.HouseholdAvailableCents(region, month, HouseholdUse.Services);
        long initial = Games(), service = Services();
        var dev = game.GetNode<GameDevManager>("GameDevManager");
        string trace = JsonSerializer.Serialize(dev.EcoSalesTrace(month));
        dev.EcoCheckQuoteParity(month);
        if (trace != JsonSerializer.Serialize(dev.EcoSalesTrace(month)))
            throw new InvalidOperationException("eco_sales: preview mutated sales trace");
        if (initial != Games()) throw new InvalidOperationException("eco_sales: preview charged household");
        var work = new GameProject { Market = new() };
        var line = new GameTradeLine(new(Platform.PC, false, IndustryMedium.Digital), region, GameTradeRoute.DirectDigital,
            null, null, 0, 0, 3, 0, 1, 0, 0, 2, 6, 0, 0, 0, 6, Preorders: 4);
        var receipt = new GameSalesReceipt(month, 0, 1, 1, 1, 0, 1, 1, 1, 1, 3, 6, 6, null, 0)
        {
            EcoAudience = new(3, 0), Pricing = new(PriceModel.BuyToPlay, 2, 2, 2, 0, 0, 0, 0),
            Trade = new([line], [], 0, 0), PreorderUnits = 4
        };
        GameDevManager.EcoChargeGame(game, work, receipt);
        work.Market.Receipts.Add(receipt with { Month = month - 1 });
        work.Market = JsonSerializer.Deserialize<GameSalesAccount>(JsonSerializer.Serialize(work.Market));
        if (initial - Games() != 600 || game.EcoRefundGame(work, "patch", 8) != 6)
            throw new InvalidOperationException("eco_sales: preorder and refund ceiling");
        work.Market = JsonSerializer.Deserialize<GameSalesAccount>(JsonSerializer.Serialize(work.Market));
        if (work.Market.EcoRefunds[0].SourceMonth != month - 1 || work.Market.EcoRefunds[0].Cents != 600 ||
            game.EcoRefundGame(work, "patch", 8) != 0 || game.EcoRefundGame(work, "again", 1) != 0)
            throw new InvalidOperationException("eco_sales: refund replay after restore");
        var legacy = new GameProject { Market = new() { Receipts = [receipt with { EcoAudience = null }] } };
        if (game.EcoRefundGame(legacy, "legacy", 6) != 0 || legacy.Market.EcoRefunds[0].UnmappedCents != 600)
            throw new InvalidOperationException("eco_sales: missing receipt cannot fund a refund");
        if (game.EcoServiceSales(work, 2, 3, $"addon/{work.DesktopId}/{month}", null) != 2 || service - Services() != 600)
            throw new InvalidOperationException("eco_sales: add-on");
        var pass = new FixF18Pass { StartMonth = month - 1, Price = 1, Season = new() { IsActive = true, DurationMonths = 3 } };
        FixF18Rules.ClosePass(pass, FixF18PassKind.Content, month, true, 1000, _ => true, _ => { }, false, game, work);
        pass = JsonSerializer.Deserialize<FixF18Pass>(JsonSerializer.Serialize(pass));
        long held = pass.Held;
        FixF18Rules.ClosePass(pass, FixF18PassKind.Content, month, true, 1000, _ => true, _ => { }, true, game, work);
        if (held <= 0 || pass.Refunded != held || pass.Held != 0 || service - Services() != 600 + held * 100)
            throw new InvalidOperationException("eco_sales: pass cancellation");
    }

    internal static void Run()
    {
        static void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException("eco_sales: " + label);
        }
        static T Restore<T>(T input) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(input));
        var sku = new GameTradeSku(Platform.PC, false, IndustryMedium.Disk);
        var media = new GameTradeInventory();
        media.Orders.Add(new(sku, 4, 5, 100, 150, 0, null));
        var deal = Restore(new OriginalProductOrder("A", "B", "A", "launch", default, default,
            OriginalProductAgreement.CoProduction, null, 1, 5, 50, 50, .5, 3, 3, 0)
            { EcoLaunchMedia = media, EcoMediaPublisher = "A", PendingWorkSerial = 1 });
        media = deal.EcoLaunchMedia;
        Check(deal.EcoMediaPublisher == "A" && media.Pipeline(sku, 4) == 100 && media.OnHand(sku) == 0, "launch pipeline");
        media.Deliver(5, -1);
        media.MoveStock(sku, -90);
        media.Orders.Add(new(sku, 5, 6, 40, 60, 0, null));
        media = Restore(media);
        media.Deliver(6, 5);
        media.Deliver(6, 6);
        Check(media.OnHand(sku) == 50 && media.Pipeline(sku, 6) == 0 && media.Orders.Sum(b => b.Manufacturing) == 210,
            "launch and replenishment conservation after restore");
        Check(EcoGameSales.Users([100, 0, 0]) == 100, "single device");
        Check(EcoGameSales.Users([100, 100, 0]) == 135 && EcoGameSales.Users([100, 100, 100]) == 170, "shared audience");
        var wallet = HouseholdWallet.Open([5000, 3000, 2000], 10);
        string key = EcoGameSales.Key("title", 4, 0);
        int filled = EcoGameSales.Affordable(12, 2.5, wallet.Available(HouseholdUse.Games));
        Check(filled == 4, "preorder delivery capped");
        wallet.Post(HouseholdUse.Games, key, new(EcoGameSales.Cents(filled, 2.5), 250, 0, Platform.PC));
        wallet = Restore(wallet);
        wallet.Post(HouseholdUse.Games, key, new(1000, 250, 0, Platform.PC));
        Check(EcoGameSales.Affordable(2, 2.5, wallet.Available(HouseholdUse.Games)) == 1, "refund and cross-device budget");
        var book = Restore(new GameSalesAccount { TradeInventory = new() { PreordersFilled = filled },
            Receipts = [new(4, 0, 1, 1, 1, 0, 1, 1, 1, 1, 3, 7.5, 6, null, 0) { EcoAudience = new(2, 1), PreorderUnits = 4 }],
            EcoRefunds = [new("patch", 5, 4, 0, 100)] });
        Check(book.TradeInventory.PreordersFilled == 4 && book.Receipts[0].EcoRepeatUnits == 1 &&
            book.Receipts[0].EcoUniqueUsers == 2 && book.EcoRefunds[0].SourceMonth == 4, "save reconciliation");
        var next = HouseholdWallet.Open([5000, 3000, 2000], 10);
        next.Post(HouseholdUse.Games, key + "/refund/patch", new(0, 0, 100, null));
        next = Restore(next);
        next.Post(HouseholdUse.Games, key + "/refund/patch", new(0, 0, 100, null));
        Check(next.Available(HouseholdUse.Games) == 1000 && next.Payments.Count == 1, "delayed refund replay");
    }
}
#endif
