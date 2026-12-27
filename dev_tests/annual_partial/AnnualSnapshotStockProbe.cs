#if DEBUG
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

public partial class AnnualSnapshotStockProbe : Node
{
    private const ulong Seed = 701;
    private const int Year = 1980;
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    public override async void _Ready()
    {
        try
        {
            Require(SteamManager.QaIsolationActive && DisplayServer.GetName() == "headless", "isolated headless profile");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            Loc.SetLang(1);
            GD.Seed(Seed);

            var candidate = WorldAnnualEngine.GenerateOpening(WorldAnnualEngine.Prepare(Year, Seed, rulesVersion: "annual-world/2"));
            GD.Print("ANNUAL_SNAPSHOT_STOCK IDENTITY " + JsonSerializer.Serialize(new { candidate.Cutoff, candidate.WorldSeed,
                candidate.RulesVersion, candidate.DataFingerprint, candidate.ModFingerprint, candidate.GenerationId, candidate.SnapshotHash }));
            var (game, state) = await OpenCareer(candidate);
            CheckDeliveryTerms(candidate);
            InspectStock(state, candidate, "annual/NA/firm/243", "annual/NA/firm/243/product/002", expectCaribbeanTransit: 24, report: true);
            InspectStock(state, candidate, "annual/EU/firm/173", "annual/EU/firm/173/product/003", report: true);
            var positive = FindFreeComputer(candidate);
            if (positive != null) InspectFreeComputer(state, candidate, positive);
            else GD.Print("ANNUAL_SNAPSHOT_STOCK COVERAGE no positive free computer inventory in 1980/701");
            CheckReplay(game, state);
            InspectStock(state, candidate, "annual/NA/firm/243", "annual/NA/firm/243/product/002", expectCaribbeanTransit: 24);
            InspectStock(state, candidate, "annual/EU/firm/173", "annual/EU/firm/173/product/003");
            GameManager.ValidateAnnualIndustryProgress(state, 0);
            GD.Print("ANNUAL_SNAPSHOT_STOCK NATURAL PASS contracts, inventory and replay");
            GetTree().CurrentScene = null;
            game.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await CheckReleasedBatchCost(candidate);
            GD.Print("ANNUAL_SNAPSHOT_STOCK PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ANNUAL_SNAPSHOT_STOCK FAILED: " + error);
            GetTree().Quit(1);
        }
    }

    private async Task<(GameManager Game, IndustryCampaignData State)> OpenCareer(WorldAnnualCandidate candidate)
    {
        var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.EnableIndustryHeadless();
        game.SetIndustryReplaySeed(candidate.WorldSeed);
        int year = candidate.Cutoff.Year;
        game.SetCareerOpening(year, "NA", WorldOpening.For(year).Area("NA").StandardCash);
        var history = WorldAnnualHistoryState.From(candidate);
        GameManager.ValidateAnnualIndustryHandoff(history);
        typeof(GameManager).GetField("_preparedAnnualOpening", PrivateInstance).SetValue(game, history);
        game.Founder.HasCreated = true;
        game.Founder.CompanyName = "Annual Snapshot QA";
        game.Paused = true;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        for (int frame = 0; frame < 300 && game.AnnualHistory == null; frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var state = (IndustryCampaignData)typeof(GameManager).GetProperty("Industry", PrivateInstance).GetValue(game);
        Require(game.GameMonth == 0 && game.AnnualHistory?.SnapshotHash == candidate.SnapshotHash &&
            state.AnnualHandoff?.GenerationId == candidate.GenerationId,
            $"matching production handoff at month zero (month={game.GameMonth}, history={game.AnnualHistory?.SnapshotHash}, handoff={state.AnnualHandoff?.GenerationId})");

        return (game, state);
    }

    private async Task CheckReleasedBatchCost(WorldAnnualCandidate original)
    {
        const string productId = "annual/NA/firm/243/product/002";
        var snapshot = original.Snapshot;
        var order = snapshot.Contracts.Single(row => row.ProductId == productId && row.RegionId == "CAR" && row.Delivered == 0);
        var product = snapshot.Products.Single(row => row.Id == productId);
        var seller = snapshot.Firms.Single(row => row.Id == order.SellerId);
        var origin = product.Stocks.Single(row => row.RegionId == order.OriginRegionId);
        var destination = product.Stocks.Single(row => row.RegionId == order.RegionId);
        Require(order.Quantity == 24 && !order.Institutional && order.Paid == 0 && origin.OnHand == origin.Locked &&
            destination.InTransit == order.Quantity && seller.InventoryCost >= order.Quantity * product.UnitCost,
            "actual paid manufacturing batch with a fully reserved, unpaid household order");

        // Model a one-unit cancellation and return before delivery. The buyer has not paid and
        // the seller has no receivable on this order, so the paid materials basis stays in inventory.
        var reducedOrder = order with { Quantity = order.Quantity - 1, Total = order.Total - order.Total / order.Quantity };
        var releasedProduct = product with { Stocks = product.Stocks.Select(row =>
            row.RegionId == origin.RegionId ? row with { OnHand = row.OnHand + 1 } :
            row.RegionId == destination.RegionId ? row with { InTransit = row.InTransit - 1 } : row).ToArray() };
        var releasedSnapshot = snapshot with {
            Products = snapshot.Products.Select(row => row.Id == product.Id ? releasedProduct : row).ToArray(),
            Contracts = snapshot.Contracts.Select(row => row.Id == order.Id ? reducedOrder : row).ToArray() };
        var fixture = original with { Snapshot = releasedSnapshot, SnapshotHash =
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(releasedSnapshot))) };
        WorldAnnualEngine.Validate(fixture);

        GlobalSettings.NewGame = true;
        GlobalSettings.LoadGame = false;
        GD.Seed(fixture.WorldSeed);
        var (game, state) = await OpenCareer(fixture);
        GD.Print("ANNUAL_SNAPSHOT_STOCK COST_FIXTURE " + JsonSerializer.Serialize(new {
            SourceSnapshotHash = original.SnapshotHash, FixtureSnapshotHash = fixture.SnapshotHash,
            Order = order.Id, Returned = 1, Remaining = reducedOrder.Quantity, product.UnitCost, seller.InventoryCost }));
        InspectStock(state, fixture, seller.Id, product.Id, expectCaribbeanTransit: 23, report: true);
        CheckReplay(game, state);
        GameManager.ValidateAnnualIndustryProgress(state, 0);
        GD.Print("ANNUAL_SNAPSHOT_STOCK COST_FIXTURE PASS one returned unit at original warehouse basis");
    }

    private static WorldAnnualProduct FindFreeComputer(WorldAnnualCandidate candidate)
    {
        var active = candidate.Snapshot.Firms.Where(row => row.Active).Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
        return candidate.Snapshot.Products.Where(row => row.Kind == WorldAnnualProductKind.Computer &&
                active.Contains(row.CompanyId) && row.UnitCost > 0 && row.Stocks.Any(stock => stock.OnHand > stock.Locked))
            .OrderBy(row => row.Id, StringComparer.Ordinal).FirstOrDefault();
    }

    private static void InspectFreeComputer(IndustryCampaignData state, WorldAnnualCandidate candidate, WorldAnnualProduct product)
    {
        GD.Print($"ANNUAL_SNAPSHOT_STOCK POSITIVE_COST year={candidate.Cutoff.Year} seed={candidate.WorldSeed} " +
            $"rules={candidate.RulesVersion} snapshot={candidate.SnapshotHash} product={product.Id} " +
            $"free={product.Stocks.Sum(stock => stock.OnHand - stock.Locked)}");
        InspectStock(state, candidate, product.CompanyId, product.Id, report: true);
    }

    private static void CheckReplay(GameManager game, IndustryCampaignData state)
    {
        var ledger = state.AnnualHandoff;
        string beforeLedger = JsonSerializer.Serialize(ledger);
        string beforeStock = PhysicalStock(state);
        game.ApplyAnnualIndustryHandoff();
        Require(ReferenceEquals(ledger, state.AnnualHandoff) && beforeLedger == JsonSerializer.Serialize(state.AnnualHandoff),
            "repeated handoff preserves the entire serialized ledger");
        Require(beforeStock == PhysicalStock(state), "repeated handoff preserves all runtime manufacturing inventory and dealer stock");
    }

    private static string PhysicalStock(IndustryCampaignData state) =>
        JsonSerializer.Serialize(state.Rivals.Firms.OrderBy(firm => firm.Name, StringComparer.Ordinal)
            .Select(firm => new { firm.Name, firm.Manufacturing }));

    private static void CheckDeliveryTerms(WorldAnnualCandidate candidate)
    {
        var products = candidate.Snapshot.Products.Where(row => row.Kind == WorldAnnualProductKind.Computer)
            .ToDictionary(row => row.Id, StringComparer.Ordinal);
        var orders = candidate.Snapshot.Contracts.Where(row => row.ProductId != null && products.ContainsKey(row.ProductId)).ToArray();
        Require(orders.Length == 374, "1980/701 natural computer contract coverage");
        foreach (var order in orders)
        {
            var commitment = CommitmentDate(order);
            int deliveryDays = order.DeliverOn.DayNumber - commitment.DayNumber;
            int firstDeliveryDay = order.RegionId == order.OriginRegionId ? 20 : 65;
            Require(commitment >= products[order.ProductId].ReleasedOn && deliveryDays >= firstDeliveryDay &&
                deliveryDays <= firstDeliveryDay + 79 && order.PayOn == order.DeliverOn.AddDays(order.Institutional ? 55 : 0),
                $"release, lead time and payment terms for {order.Id}");
        }
        GD.Print("ANNUAL_SNAPSHOT_STOCK TERMS " + JsonSerializer.Serialize(orders
            .GroupBy(row => (Local: row.RegionId == row.OriginRegionId, row.Institutional))
            .Select(group => new { group.Key.Local, group.Key.Institutional, Contracts = group.Count() })));
    }

    private static void InspectStock(IndustryCampaignData state, WorldAnnualCandidate candidate, string sellerId,
        string productId, int? expectCaribbeanTransit = null, bool report = false)
    {
        var snapshot = candidate.Snapshot;
        var seller = snapshot.Firms.Single(row => row.Id == sellerId);
        var product = snapshot.Products.Single(row => row.Id == productId);
        Require(product.CompanyId == seller.Id && product.Kind == WorldAnnualProductKind.Computer && product.UnitCost > 0 && seller.Active,
            $"active seller and computer unit cost for {productId}");
        var pending = snapshot.Contracts.Where(row => row.ProductId == productId && row.Delivered < row.Quantity).ToArray();
        var eventsByOrder = snapshot.PendingEvents.ToLookup(row => row.ContractId, StringComparer.Ordinal);
        foreach (var order in pending)
        {
            DateOnly? commitment = candidate.RulesVersion == WorldAnnualEngine.LegacyRulesVersion ? null : CommitmentDate(order);
            var delivery = eventsByOrder[order.Id].Single(row => row.Kind == WorldAnnualEventKind.Delivery);
            var payment = eventsByOrder[order.Id].Single(row => row.Kind == WorldAnnualEventKind.Payment);
            Require(order.SellerId == seller.Id && order.OriginRegionId == seller.RegionId && order.Delivered == 0 &&
                (commitment == null || commitment < candidate.Cutoff) && delivery.EntityId == seller.Id && delivery.DueOn == order.DeliverOn &&
                payment.EntityId == seller.Id && payment.DueOn == order.PayOn && order.DeliverOn >= candidate.Cutoff,
                $"frozen contract and delivery/payment deadlines for {order.Id}");
            if (report)
                GD.Print("ANNUAL_SNAPSHOT_STOCK ORDER " + JsonSerializer.Serialize(new { order.Id, order.SellerId, order.BuyerId,
                    order.OriginRegionId, order.RegionId, CommittedOn = commitment, order.DeliverOn, order.PayOn, order.Quantity,
                    order.Delivered, Undelivered = order.Quantity - order.Delivered, product.UnitCost,
                    ReservedBasis = (order.Quantity - order.Delivered) * product.UnitCost, order.Total, order.Institutional }));
        }

        int model = state.AnnualHandoff.HardwareModels[productId];
        var firm = state.Rivals.Firms.Single(row => row.Name == seller.Name);
        var runtime = firm.Manufacturing.Models.Single(row => row.Id == model + 1);
        var shelves = firm.Manufacturing.Dealers.Shelves.Where(row => row.Device == runtime.Id).ToArray();
        Require(state.Replay.StudioKeys[seller.Name] == seller.Id && runtime.Name == product.Name, $"runtime identity for {productId}");
        long reserved = product.Stocks.Sum(stock => stock.Locked + stock.InTransit);
        Require(product.Produced == product.Scrapped + product.Stocks.Sum(stock => stock.OnHand + stock.InTransit + stock.SoldToDate),
            $"frozen production balance for {productId}");
        Require(state.AnnualHandoff.Deliveries.Values.All(row => row.ProductId != productId),
            $"no cutoff-day settlement receipt for {productId}");
        Require(reserved == pending.Sum(order => order.Quantity - order.Delivered) &&
            reserved == state.AnnualHandoff.ReservedInventory.GetValueOrDefault(productId), $"reserved contract total for {productId}");
        Require(runtime.InTransit.Count == 0, $"no annual commitments duplicated into the live inbound queue for {productId}");
        var regions = product.Stocks.Select(stock => stock.RegionId).Concat(pending.Select(order => order.RegionId))
            .Concat(shelves.Select(shelf => shelf.Region)).Append(seller.RegionId).Distinct(StringComparer.Ordinal);
        foreach (string region in regions.Order(StringComparer.Ordinal))
        {
            var stock = product.Stocks.SingleOrDefault(row => row.RegionId == region);
            var orders = pending.Where(order => order.RegionId == region);
            long locked = orders.Where(row => row.OriginRegionId == region).Sum(row => row.Quantity - row.Delivered);
            long transit = orders.Where(row => row.OriginRegionId != region).Sum(row => row.Quantity - row.Delivered);
            long free = (stock?.OnHand ?? 0) - (stock?.Locked ?? 0);
            var localShelves = shelves.Where(row => row.Region == region).ToArray();
            bool home = region == seller.RegionId;
            long direct = home ? runtime.Inventory : 0;
            long dealer = localShelves.Sum(row => (long)row.Units);
            Require(locked == (stock?.Locked ?? 0) && transit == (stock?.InTransit ?? 0), $"regional obligation balance for {productId}/{region}");
            Require(direct == (home ? free : 0) && dealer == (home ? 0 : free), $"only free inventory enters retail for {productId}/{region}");
            Require(localShelves.All(row => row.Origin == seller.RegionId && row.UnitBasis is double basis &&
                Math.Abs(basis - (double)product.UnitCost) < 1e-7) &&
                (!home || Math.Abs(runtime.InventoryValue - (double)(free * product.UnitCost)) < 1e-7),
                $"original unit cost for free retail stock {productId}/{region}");
            if (expectCaribbeanTransit is int units && region == "CAR")
                Require(transit == units && free == 0 && dealer == 0, "CAR 24 units remain reserved outside retail");
            if (report)
                GD.Print("ANNUAL_SNAPSHOT_STOCK REGION " + JsonSerializer.Serialize(new { ProductId = productId, Region = region,
                    OnHand = stock?.OnHand ?? 0, Locked = locked, InTransit = transit, Free = free, RuntimeDirect = direct, RuntimeDealer = dealer,
                    RuntimeDirectValue = home ? runtime.InventoryValue : 0, DealerUnitCost = localShelves.Select(row => row.UnitBasis).ToArray(),
                    Sold = stock?.SoldToDate ?? 0 }));
        }
        if (expectCaribbeanTransit is int expected)
            Require(pending.Where(row => row.RegionId == "CAR").Sum(row => row.Quantity - row.Delivered) == expected,
                "CAR commitment exists in the frozen snapshot");
        if (report)
            GD.Print("ANNUAL_SNAPSHOT_STOCK PRODUCT " + JsonSerializer.Serialize(new { product.Id, product.CompanyId, seller.RegionId,
                product.UnitCost, product.Produced, product.Scrapped, Model = model, RuntimeId = runtime.Id, Reserved = reserved }));
    }

    private static DateOnly CommitmentDate(WorldAnnualContract order)
    {
        string prefix = order.ProductId + "/order/";
        Require(order.Id.StartsWith(prefix, StringComparison.Ordinal), $"order ID prefix for {order.Id}");
        string[] parts = order.Id[prefix.Length..].Split('/');
        Require(parts.Length == 4 && parts[1] == order.RegionId &&
            parts[2] == (order.Institutional ? "institutions" : "households"), $"order ID suffix for {order.Id}");
        return DateOnly.ParseExact(parts[0] + "-" + parts[3], "yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static void Require(bool result, string message)
    {
        if (!result) throw new InvalidOperationException(message);
    }
}
#endif
