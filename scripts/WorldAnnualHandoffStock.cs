using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record WorldAnnualStockBalance(long Free, long Locked, long InTransit, decimal UnitCost);

internal static class WorldAnnualStockHandoff
{
    internal static bool Owns(WorldAnnualProduct product) =>
        product.Kind is WorldAnnualProductKind.Game or WorldAnnualProductKind.Software;

    internal static Dictionary<string, Dictionary<string, WorldAnnualStockBalance>> Open(IEnumerable<WorldAnnualProduct> products, bool includeEmpty = false)
    {
        var balances = new Dictionary<string, Dictionary<string, WorldAnnualStockBalance>>(StringComparer.Ordinal);
        foreach (var product in products.Where(Owns))
        {
            var regions = new Dictionary<string, WorldAnnualStockBalance>(StringComparer.Ordinal);
            foreach (var stock in product.Stocks)
                if (includeEmpty || stock.OnHand != 0 || stock.InTransit != 0)
                    regions.Add(stock.RegionId, new(stock.OnHand - stock.Locked, stock.Locked, stock.InTransit, product.UnitCost));
            if (includeEmpty || regions.Count > 0) balances.Add(product.Id, regions);
        }
        return balances;
    }

    internal static decimal Deliver(Dictionary<string, Dictionary<string, WorldAnnualStockBalance>> balances, WorldAnnualContract order)
    {
        if (order.Delivered != 0 || order.Paid != 0 || order.Quantity <= 0 || order.ProductId == null ||
            !balances.TryGetValue(order.ProductId, out var regions) || !regions.TryGetValue(order.RegionId, out var stock))
            throw new InvalidOperationException($"Invalid inherited inventory delivery {order.Id}");
        bool imported = order.RegionId != order.OriginRegionId;
        if ((imported ? stock.InTransit : stock.Locked) < order.Quantity)
            throw new InvalidOperationException($"Missing inherited inventory reservation {order.Id}");
        decimal cost = order.Quantity * stock.UnitCost;
        regions[order.RegionId] = imported ? stock with { InTransit = stock.InTransit - order.Quantity } :
            stock with { Locked = stock.Locked - order.Quantity };
        return cost;
    }

    internal static Dictionary<string, Dictionary<string, WorldAnnualStockBalance>> Read(
        Dictionary<string, Dictionary<string, WorldAnnualStockBalance>> saved, IEnumerable<WorldAnnualProduct> products,
        IEnumerable<WorldAnnualContract> productContracts, IReadOnlySet<string> delivered)
    {
        var stockProducts = products.Where(Owns).ToArray();
        var stockProductIds = stockProducts.Select(product => product.Id).ToHashSet(StringComparer.Ordinal);
        var expected = Open(stockProducts);
        var orders = productContracts.Where(order => order.Delivered == 0 && order.ProductId != null && stockProductIds.Contains(order.ProductId)).ToArray();
        var reserved = orders.GroupBy(order => (order.ProductId, order.RegionId)).ToDictionary(group => group.Key, group => (
            Locked: group.Where(order => order.OriginRegionId == order.RegionId).Sum(order => order.Quantity),
            Transit: group.Where(order => order.OriginRegionId != order.RegionId).Sum(order => order.Quantity)));
        foreach (var (productId, regions) in expected)
            foreach (var (regionId, stock) in regions)
                if (reserved.GetValueOrDefault((productId, regionId)) != (stock.Locked, stock.InTransit))
                    throw new JsonException($"Inherited inventory reservations disagree at {productId}/{regionId}");
        if (reserved.Keys.Any(key => !expected.TryGetValue(key.ProductId, out var regions) || !regions.ContainsKey(key.RegionId)))
            throw new JsonException("Inherited inventory reservation has no regional balance");
        foreach (var order in orders.Where(order => delivered.Contains(order.Id)))
            Deliver(expected, order);
        if (saved == null) return expected;
        if (Matches(expected)) return saved;

        // Older saves contain zero balances for delivered or scrapped stock at the opening date.
        var full = Open(stockProducts, includeEmpty: true);
        foreach (var order in orders.Where(order => delivered.Contains(order.Id)))
            Deliver(full, order);
        if (!Matches(full))
            throw new JsonException("Invalid inherited game or software inventory");
        return saved;

        bool Matches(Dictionary<string, Dictionary<string, WorldAnnualStockBalance>> balances) =>
            saved.Count == balances.Count && balances.All(product => saved.TryGetValue(product.Key, out var regions) &&
                regions != null && regions.Count == product.Value.Count && product.Value.All(region =>
                    regions.TryGetValue(region.Key, out var stock) && stock == region.Value));
    }
}
