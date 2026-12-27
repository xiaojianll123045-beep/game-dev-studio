using System;
using System.Collections.Generic;
using System.Linq;

internal static class B04SoftwareDemand
{
    internal static (int Breadth, int Band)[] B04Positions(IEnumerable<SoftwareMarketProduct> candidates,
        SoftwareMarketSegment segment, Func<SoftwareRelease, SoftwareSystemSupport, bool> canRun) => candidates
        .Select(product => (Product: product, Breadth: SoftwareMarket.Count(product.Release.Plan.Features),
            Band: product.Release.Plan.ProductLine.PriceBand))
        .Where(row => SoftwareRegionalSales.Eligible(row.Product, segment with { FeatureBreadth = row.Breadth, PriceBand = row.Band }, canRun))
        .Select(row => (row.Breadth, row.Band)).Distinct().OrderBy(row => row.Breadth).ThenBy(row => row.Band).ToArray();
}
