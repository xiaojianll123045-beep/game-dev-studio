using System.Linq;
using WorldEconomy;

public partial class GameManager
{
    partial void PostClimateEnergy(int close, string region, string site, ClimateUsage usage)
    {
        var area = EconomyArea(region);
        void Post(Factor factor, double quantity, double cost)
        {
            if (quantity <= 0) return;
            var id = new VoucherId(close, "player", "climate", site + "/" + factor);
            PostWorldEconomyReceipt(new(id, area, new FactorBill(factor, (decimal)quantity, (decimal)cost)));
        }
        Post(Factor.ElectricityKwh, usage.Kwh, usage.Electricity);
        Post(Factor.FuelMwh, usage.FuelKwh / 1000, usage.FuelCost);
    }
    partial void ReadClimateEnergyPrice(string region, int period, ref double electricity)
    {
        if (OpeningSnapshot?.Regions.FirstOrDefault(row => row.Id == region)?.CommercialElectricityCny is double openingTariff)
            electricity = openingTariff;
        var market = EconomyServiceRegion(region, period);
        if (market == null) return;
        if (market.Factors.FirstOrDefault(p => p.Factor == Factor.ElectricityKwh)?.UnitPrice is decimal quote && quote > 0)
            electricity = (double)(quote / market.BilledEnergyMultiplier);
        electricity *= (double)market.Next.EnergyPriceMultiplier;
    }
}
