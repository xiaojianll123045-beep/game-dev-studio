using System;
using System.Collections.Generic;
using System.Linq;

public sealed partial class IndustryHardwareDevelopmentState
{
    public int InstitutionMonth { get; set; } = -1;
    public long InstitutionBudgetCents { get; set; }
    public long InstitutionSpentCents { get; set; }
    public Dictionary<string, long> InstitutionReceipts { get; set; } = new(StringComparer.Ordinal);
}

public partial class GameManager
{
    private double[] DeviceFirstHazards(string region)
    {
        var rates = KernelRules.FirstHazard.ToArray();
        for (int i = 0; i < 3 && GameMonth > 0; i++) {
            var platform = i == 0 ? Platform.Console : i == 1 ? Platform.PC : Platform.Mobile;
            rates[i] *= 1 + .25 * Math.Clamp(ClosedGamePull(region, platform, GameMonth - 1), 0, 1);
        }
        return rates;
    }

    private static long DeviceUnitCents(double price) => checked((long)Math.Ceiling(Math.Max(0, price) * 100));

    internal static int DeviceAffordableUnits(int demand, long cents, decimal basket, long budget)
    {
        if (demand <= 0 || budget <= 0 || cents <= 0) return 0;
        if (basket <= budget) return demand;
        return (int)Math.Min(budget / cents, decimal.Floor((decimal)demand * budget / basket));
    }

    private void ChargeDeviceRetail(string region, string key, double gross)
    {
        if (gross > 0) ChargeHousehold(region, GameMonth, HouseholdUse.Hardware, key,
            checked((long)Math.Round(gross * 100, MidpointRounding.AwayFromZero)));
    }

    // Business purchases renew throughout the year. Schools concentrate the same annual
    // allowance at the start of each term. Only installed systems count against next month.
    internal static (double Business, double Education) DeviceInstitutionNeed(double seats, double active, int month)
    {
        double vacant = Math.Max(0, seats - active);
        double term = month % 12 is 0 or 7 ? 3 : .6;
        return (vacant * .75 / 12, vacant * .25 / 12 * term);
    }

    private bool ChargeInstitution(string receipt, double gross)
    {
        var state = HardwareDevelopment;
        long amount = checked((long)Math.Round(gross * 100, MidpointRounding.AwayFromZero));
        if (state.InstitutionMonth == GameMonth && state.InstitutionReceipts.TryGetValue(receipt, out long prior)) {
            if (prior != amount) throw new InvalidOperationException("Conflicting institution receipt");
            return false;
        }
        if (state.InstitutionMonth != GameMonth || amount < 0 || amount > state.InstitutionBudgetCents - state.InstitutionSpentCents)
            throw new InvalidOperationException("Institution hardware budget exceeded");
        state.InstitutionReceipts.Add(receipt, amount);
        state.InstitutionSpentCents += amount;
        return true;
    }

    private IndustryHardwareMarket QuoteInstitutionDevices(IndustryHardwareMarket market,
        IReadOnlyList<IndustryHardwareOffer> offers, IEnumerable<RivalRetailSku> rivals)
    {
        var ids = Hardware.Products.Where(p => p.Blueprint.Workstation).Select(RivalHardwareId)
            .Concat(rivals.Where(s => s.Product.Blueprint.Workstation).Select(s => s.Flagship.Id)).ToHashSet(StringComparer.Ordinal);
        bool IsStation(string id) => ids.Contains(FixF10HardwareRoot(id));
        if (!offers.Any(o => IsStation(o.Id))) return market;
        var installed = HardwareDevelopment.HardwareSystemSales.Where(s => s.B06Workstation == true && s.Month < GameMonth)
            .ToLookup(s => s.Region, StringComparer.Ordinal);
        double business = 0, education = 0;
        foreach (var r in OpeningRegionalRules.Regions) {
            double seats = EmpireState.Tam(r, IndustryYear + GameMonth % 12 / 12d) * r.Pc * .08;
            double active = installed[r.Id].Sum(s => s.Units * MarketDeviceLife.Retention(MarketForm(s.Form), 0, GameMonth - s.Month));
            var need = DeviceInstitutionNeed(seats, active, GameMonth);
            double access = Math.Clamp(r.Power * EconomyDemand(r.Id), 0, 1.5);
            business += need.Business * access;
            education += need.Education * access;
        }
        var orders = offers.ToDictionary(o => o.Id, o => market.Orders(o.Id), StringComparer.Ordinal);
        // External employers and school districts fund vacant seats at the reference PC price. No household debit.
        var state = HardwareDevelopment;
        double reference = IndustryHardwareDesign.Envelope(IndustryDevice.Desktop).Price;
        if (state.InstitutionMonth != GameMonth) {
            state.InstitutionMonth = GameMonth;
            state.InstitutionBudgetCents = checked((long)Math.Floor((business + education) * IndustryCrisisDemandFactor * reference * 100));
            state.InstitutionSpentCents = 0;
            state.InstitutionReceipts.Clear();
        }
        long available = state.InstitutionBudgetCents - state.InstitutionSpentCents;
        double maxPrice = Math.Max(1, EmpireRules.Value.Regions.Max(r => RegionPrice(r.Id)));
        foreach (var o in offers.Where(o => IsStation(o.Id))) {
            var share = market.Shares[o.Id];
            double need = business * share.Performance + education * share.Experience;
            double funded = need * IndustryCrisisDemandFactor / Math.Max(1, o.PriceRatio);
            long cents = DeviceUnitCents(o.PriceRatio * reference * maxPrice);
            orders[o.Id] = cents <= 0 ? 0 : (int)Math.Min(available / cents, Math.Min(orders[o.Id], Math.Max(0, funded)));
            available -= orders[o.Id] * cents;
        }
        return market with { OrderOverrides = orders };
    }

    internal IEnumerable<EcoCostOffer> EcoDeviceOffers(string business)
    {
        if (!HasIndustryCampaign) yield break;
        int month = GameMonth;
        if (business == "chip") {
            foreach (var quote in ChipEdaOffers().Where(q => PreviewChipEdaPurchase(q) == F15ChipIssue.None)) {
                long cost = (long)Math.Ceiling(quote.Price);
                yield return new EcoCostOffer($"chip/{quote.Seller}/{quote.TechId}", "invest", quote.TechId, cost, 0, 0, 1,
                    () => GameMonth == month && BuyChipEda(quote)) { Vendor = quote.Seller, Purchase = cost };
            }
        }
        if (business != "factory") yield break;
        int tier = Engineering.InstalledTier + 1;
        if (!CanCommissionEquipment(tier) || DeliveredPlayerEquipment(tier) != null) yield break;
        long price = (long)Math.Ceiling(HardwareEngineeringBalance.At("capex", tier));
        yield return new EcoCostOffer($"factory/{tier}", "invest", HardwareFabTechnology(tier), price, 0, 0, 1,
            () => GameMonth == month && Engineering.InstalledTier + 1 == tier && DeliveredPlayerEquipment(tier) == null && EngineeringExpand())
            { Purchase = price };
    }
}
