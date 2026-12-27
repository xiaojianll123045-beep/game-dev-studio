#if ATLAS_STOCK_CHECKS
using System;
using System.Collections.Generic;
using System.Text.Json;

var release = new DateOnly(1999, 9, 1);
var delivery = new DateOnly(2000, 1, 20);
var local = new WorldAnnualContract("game-local", "seller", "buyer-na", "game", "NA", 3, 0, 18m, 0m, delivery, delivery, "NA", false);
var second = local with { Id = "game-local-second", Quantity = 2, Total = 12m };
var imported = new WorldAnnualContract("software-import", "seller", "buyer-eu", "software", "EU", 4, 0, 44m, 0m, delivery, delivery.AddDays(50), "NA", false);
var previouslyDelivered = local with { Id = "already-delivered", Quantity = 7, Delivered = 7, Total = 42m };
WorldAnnualProduct[] products =
[
    new("game", "seller", WorldAnnualProductKind.Game, release, "sdk", 2.25m, 6m,
        [new("NA", 17, 5, 0, 7, 0, 7, 0, 0)], "Game", release.AddYears(4), "computer", 24, 0),
    new("software", "seller", WorldAnnualProductKind.Software, release, "console_os", 3.75m, 10m,
        [new("NA", 10, 0, 0, 0, 0, 0, 0, 0), new("EU", 0, 0, 4, 0, 0, 0, 0, 0)],
        "Software", release.AddYears(4), "computer", 14, 0),
    new("computer", "seller", WorldAnnualProductKind.Computer, release.AddYears(-1), "device.Desktop", 20m, 40m,
        [new("NA", 5, 2, 0, 0, 0, 0, 0, 0)], "Computer", release.AddYears(4), null, 5, 0)
];
WorldAnnualContract[] orders = [local, second, imported, previouslyDelivered];
var stock = WorldAnnualStockHandoff.Open(products);
var delivered = new HashSet<string>(StringComparer.Ordinal);
Require(stock.Count == 2 && !stock.ContainsKey("computer"), "Hardware remains in the existing reserve book");
Require(stock["game"]["NA"] == new WorldAnnualStockBalance(12, 5, 0, 2.25m), "Opening available copies exclude locked copies");
Require(stock["software"]["EU"] == new WorldAnnualStockBalance(0, 0, 4, 3.75m), "In-transit goods remain at their designated destination");
Require(Value() == 90.75m, "Opening capitalized inventory");
stock = Reload();
Require(Apply(local) == 6.75m && Value() == 84m, "Delivery removes exact direct cost");
stock = Reload();
Require(Apply(local) == 0 && Value() == 84m, "Completed event IDs prevent re-delivery after reload");
Require(Apply(imported) == 15m && Value() == 69m, "Import consumes destination transit and leaves origin stock alone");
Require(stock["software"]["NA"].Free == 10 && stock["software"]["EU"].InTransit == 0, "No cross-region duplication");
Require(Apply(second) == 4.50m && Value() == 64.50m, "Separate orders consume same SKU reservation independently");
decimal before = Value();
Expect<InvalidOperationException>(() => WorldAnnualStockHandoff.Deliver(stock, previouslyDelivered));
Expect<InvalidOperationException>(() => WorldAnnualStockHandoff.Deliver(stock, imported with { RegionId = "NA" }));
Require(Value() == before, "Failed delivery must leave inventory unchanged");
Expect<JsonException>(() => WorldAnnualStockHandoff.Read(stock, products, [local, second, imported with { RegionId = "NA" }], delivered));
var migrated = WorldAnnualStockHandoff.Read(null, products, orders, delivered);
Require(JsonSerializer.Serialize(migrated) == JsonSerializer.Serialize(Reload()), "Older save can reconstruct inventory from original orders and receipts");
stock["game"]["NA"] = stock["game"]["NA"] with { Free = 13 };
Expect<JsonException>(() => Reload());
stock = migrated;
stock["software"]["EU"] = stock["software"]["EU"] with { UnitCost = 4m };
Expect<JsonException>(() => Reload());
Console.WriteLine("Annual stock conservation passed");

Dictionary<string, Dictionary<string, WorldAnnualStockBalance>> Reload() => WorldAnnualStockHandoff.Read(
    JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, WorldAnnualStockBalance>>>(JsonSerializer.Serialize(stock)),
    products, orders, delivered);

decimal Apply(WorldAnnualContract order)
{
    if (delivered.Contains(order.Id)) return 0;
    decimal cost = WorldAnnualStockHandoff.Deliver(stock, order);
    delivered.Add(order.Id);
    return cost;
}

decimal Value()
{
    decimal total = 0;
    foreach (var regions in stock.Values)
        foreach (var row in regions.Values) total += (row.Free + row.Locked + row.InTransit) * row.UnitCost;
    return total;
}

static void Require(bool result, string reason)
{
    if (!result) throw new InvalidOperationException(reason);
}

static void Expect<TError>(Action action) where TError : Exception
{
    try { action(); }
    catch (TError) { return; }
    throw new InvalidOperationException("Expected " + typeof(TError).Name);
}
#endif
