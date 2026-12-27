using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static readonly IReadOnlyList<string> InstalledComputerSources = Array.AsReadOnly(new[]
    {
        "annual-world/opening-computer-stock", "career/annual-handoff-delivery-ledger",
        "career/regional-hardware-book", "career/installed-workstation-batches"
    });

    private void UpdateRepairStock()
    {
        if (AnnualHistory?.Snapshot == null || Industry.AnnualHandoff is not { } ledger || ledger.ClosedMonth < GameMonth) return;
        var households = new Dictionary<string, long>(StringComparer.Ordinal);
        var computers = new HashSet<string>(StringComparer.Ordinal);
        double survival = Math.Pow(.985, GameMonth);
        foreach (var product in AnnualHistory.Snapshot.Products)
        {
            if (product.Kind != WorldAnnualProductKind.Computer) continue;
            computers.Add(product.Id);
            foreach (var stock in product.Stocks)
                households[stock.RegionId] = checked(households.GetValueOrDefault(stock.RegionId) +
                    (long)Math.Floor(stock.ActiveUnits * survival));
        }
        foreach (var receipt in ledger.Deliveries.Values)
            if (!receipt.Institutional && receipt.CloseMonth <= GameMonth && computers.Contains(receipt.ProductId))
                households[receipt.RegionId] += (long)Math.Floor(receipt.Units * MarketDeviceLife.Retention(
                    MarketDeviceForm.Computer, 0, GameMonth - receipt.CloseMonth));
        foreach (var region in Industry.Background.Regions)
            if (Industry.Empire.Markets.TryGetValue(region.Id, out var market) && market.Books.LastOrDefault()?.Month == GameMonth)
            {
                region.HouseholdComputers = Math.Max(0L, checked((long)market.Installed[1] + households.GetValueOrDefault(region.Id)));
                region.HouseholdConsoles = Math.Max(0L, checked((long)market.Installed[0]));
                region.HouseholdMobiles = Math.Max(0L, checked((long)market.Installed[2]));
            }
    }

    private Dictionary<string, double> ReadWorldMapInstalledComputers(IndustryCampaignData industry, int closed)
    {
        var stock = new Dictionary<string, double>(StringComparer.Ordinal);
        if (industry?.AnnualHistory?.Snapshot is not { Products: not null, Regions: not null } opening ||
            industry.AnnualHandoff is not { Deliveries: not null } handoff || handoff.ClosedMonth < closed ||
            industry.Empire?.Markets is not { } markets ||
            industry.Hardware?.Development?.HardwareSystemSales is not { } liveBatches)
            return stock;

        // The frozen stock predates retail vintages and the handoff receipts are keyed by contract.
        var computerProducts = opening.Products.Where(product => product.Kind == WorldAnnualProductKind.Computer).ToArray();
        var computerIds = computerProducts.Select(product => product.Id).ToHashSet(StringComparer.Ordinal);
        var openingRegions = opening.Regions.Select(row => row.RegionId).ToHashSet(StringComparer.Ordinal);
        var openingStocks = computerProducts.SelectMany(product => product.Stocks).ToLookup(row => row.RegionId, StringComparer.Ordinal);
        var deliveries = handoff.Deliveries.Values.Where(row => row.CloseMonth <= closed && computerIds.Contains(row.ProductId))
            .ToLookup(row => row.RegionId, StringComparer.Ordinal);
        // Segment 3 workstations bypass the household market. The installation batch is the device receipt.
        // A workstation without a buyer classification cannot be added safely because it may overlap retail.
        var workstations = liveBatches.Where(row => row.Month <= closed && row.Form == IndustryDevice.Desktop && row.B06Workstation != false)
            .ToLookup(row => row.Region, StringComparer.Ordinal);

        foreach (string region in EconomicRegionCatalog.ActiveIds)
        {
            if (!openingRegions.Contains(region) || !markets.TryGetValue(region, out var market) ||
                market.Books.LastOrDefault()?.Month != closed ||
                workstations[region].Any(row => row.B06Workstation == null)) continue;

            // Opening household cohorts follow the existing handoff retirement rule. The institutional ledger
            // carries opening and delivered institutional devices without applying household retirement to them.
            long openingHouseholds = AnnualHandoffHouseholdSources(region, closed).Sum(row => row.Units);
            long institutions = checked(openingStocks[region].Sum(row => row.InstitutionalUnits) +
                deliveries[region].Where(row => row.Institutional).Sum(row => row.Units));
            double deliveredHouseholds = deliveries[region].Where(row => !row.Institutional)
                .Sum(row => Math.Floor(row.Units * MarketDeviceLife.Retention(MarketDeviceForm.Computer, 0, closed - row.CloseMonth)));
            double installedWorkstations = workstations[region].Sum(row =>
                row.Units * MarketDeviceLife.Retention(MarketDeviceForm.Computer, 0, closed - row.Month));
            stock.Add(region, market.Installed[1] + openingHouseholds + deliveredHouseholds + institutions + installedWorkstations);
        }
        return stock;
    }
}
