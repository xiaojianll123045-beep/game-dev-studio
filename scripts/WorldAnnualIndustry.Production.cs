using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class WorldAnnualEngine
{
    private sealed partial class Simulation
    {
        private readonly Dictionary<(string Product, string Region, bool Institutional), long> committedIndustryOrders = new();
        private readonly Dictionary<string, decimal> usedProductionWork = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string[]> industryMarketsByProduct = new(StringComparer.Ordinal);
        private int industryMarketYear;
        private readonly Dictionary<string, decimal> productionDisruptions = new(StringComparer.Ordinal);
        private DateOnly productionDisruptionDay;

        private readonly List<(WorldAnnualProduct Product, string Region)> finalOffers = new();
        private void RecordIndustrySale(string region, string industry, decimal value)
        {
            var key = (region, industry);
            salesByIndustry[key] = salesByIndustry.GetValueOrDefault(key) + value;
        }

        private string[] IndustryMarkets(WorldAnnualProduct product, string origin, DateOnly on)
        {
            if (industryMarketYear != on.Year)
            {
                industryMarketYear = on.Year;
                industryMarketsByProduct.Clear();
            }
            if (!industryMarketsByProduct.TryGetValue(product.Id, out var markets))
            {
                // The product's origin and kind are fixed, and routes and channel draws use the year.
                markets = Regions.Where(region => region != origin)
                    .Select(region => (Region: region, Access: Route(product, origin, region, on).Access))
                    .Where(market => market.Access > 0)
                    .OrderByDescending(market => Draw(on.Year, market.Region, "channels", product.Id, "retail") * market.Access)
                    .ThenBy(market => market.Region, StringComparer.Ordinal).Take(3)
                    .Select(market => market.Region).Prepend(origin).ToArray();
                industryMarketsByProduct.Add(product.Id, markets);
            }
            return markets;
        }

        private decimal ProductionDisruption(string region, DateOnly on)
        {
            if (productionDisruptionDay != on)
            {
                productionDisruptionDay = on;
                productionDisruptions.Clear();
            }
            if (!productionDisruptions.TryGetValue(region, out decimal disruption))
            {
                disruption = Math.Max(Stress(region, on, "EnergySupply"), Stress(region, on, "DeliverableCapacity"));
                productionDisruptions.Add(region, disruption);
            }
            return disruption;
        }

        private void ProduceIndustryBatch(WorldAnnualProduct product, DateOnly on)
        {
            var firm = firms[product.CompanyId];
            var environment = Environment(on.Year, firm.RegionId);
            bool hardware = product.Kind == WorldAnnualProductKind.Computer;
            bool desktop = hardware && product.TechId == "device.Desktop";
            bool household = desktop || !hardware;
            var markets = IndustryMarkets(product, firm.RegionId, on);
            Span<(SaleQuote Household, SaleQuote Institution)> quotes = stackalloc (SaleQuote, SaleQuote)[markets.Length];
            long payable = 0;
            for (int i = 0; i < markets.Length; i++)
            {
                string region = markets[i];
                if (household)
                {
                    var quote = QuoteSale(product, region, on, institutional: false);
                    quotes[i].Household = quote;
                    payable += quote.Units;
                }
                if (hardware)
                {
                    var quote = QuoteSale(product, region, on, institutional: true);
                    quotes[i].Institution = quote;
                    payable += quote.Units;
                }
            }

            // Empty quotes cannot produce or reserve any units. November still supplies the year-end gap calculation.
            if (payable == 0)
            {
                if (on.Month == 11 && household)
                    foreach (string region in markets) finalOffers.Add((product, region));
                return;
            }

            // Each round can use only work elapsed so far. An unused earlier allowance remains available.
            decimal annualWork = productionWork.GetValueOrDefault(firm.Id);
            decimal workUsed = usedProductionWork.GetValueOrDefault(firm.Id);
            var planningDay = new DateOnly(on.Year, 3, 1);
            int elapsedDays = on.DayNumber - planningDay.DayNumber;
            int serviceDays = serviceDelivery.TryGetValue(firm.Id, out var delivery) ?
                Math.Min(elapsedDays, delivery.DayNumber - planningDay.DayNumber) : 0;
            int workDays = new DateOnly(on.Year, 11, 1).DayNumber - planningDay.DayNumber;
            decimal availableWork = Math.Max(0, (annualWork * elapsedDays - serviceDays) / workDays - workUsed);
            decimal disruption = ProductionDisruption(firm.RegionId, on);
            decimal facility = firm.FixedAssets / (environment.SeedCapital * .22m);
            decimal outputPerWork = facility * (hardware ? desktop ? 115m : 36m : 125m) * (1 - disruption * .75m);
            bool representative = UsesPooledOpening(rulesVersion);
            if (representative) outputPerWork *= RepresentativeOutputWeight(product, on.Year);
            var stock = Stock(product.Id, firm.RegionId);
            long unmet = Math.Max(0, payable - (stock.OnHand - stock.Locked));
            decimal cash = firm.Cash - firm.RestrictedCash;
            // Limit a representative batch before converting to integer stock. Orders can
            // overlap across rounds, and playable handoff stores inventory in int counters.
            const int MaxRepresentativeInventory = int.MaxValue / 8;
            long units = representative
                ? Whole(Math.Min(Math.Min(unmet, Math.Max(0, MaxRepresentativeInventory - stock.OnHand)),
                    Math.Min(availableWork * outputPerWork, cash / product.UnitCost)))
                : Math.Min(unmet, Math.Min(Whole(availableWork * outputPerWork), Whole(cash / product.UnitCost)));
            if (units > 0)
            {
                decimal cost = units * product.UnitCost;
                usedProductionWork[firm.Id] = workUsed + units / outputPerWork;
                firms[firm.Id] = firm with { Cash = firm.Cash - cost, InventoryCost = firm.InventoryCost + cost };
                PostExternal(External("materials", firm.RegionId), cost);
                products[product.Id] = product with { Produced = product.Produced + units };
                SetStock(product.Id, firm.RegionId, stock with { OnHand = stock.OnHand + units });
            }
            // Production leaves quotes intact. Earlier bookings can reduce stock, but only change their own market channel.
            for (int i = 0; i < markets.Length; i++)
            {
                string region = markets[i];
                if (household && quotes[i].Household.Units > 0) AcceptSale(product, region, on, institutional: false, preparedQuote: quotes[i].Household);
                if (hardware && quotes[i].Institution.Units > 0) AcceptSale(product, region, on, institutional: true, preparedQuote: quotes[i].Institution);
                if (on.Month == 11 && household)
                    finalOffers.Add((product, region));
            }
        }
    }
}
