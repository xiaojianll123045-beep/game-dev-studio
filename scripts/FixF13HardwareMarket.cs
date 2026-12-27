using System;
using System.Collections.Generic;
using System.Linq;

internal static class FixF13HardwarePricing
{
    internal static double Minimum(double cost, double margin, double cash, int expectedUnits, double recurringSoftware, long activeUnits)
    {
        double safe = cost / (1 - margin);
        if (expectedUnits <= 0 || activeUnits <= 0 || recurringSoftware <= 0) return safe;
        double reserve = HardwareEngineeringBalance.Get("f13SubsidyCashShare") * Math.Max(0, cash) / expectedUnits;
        double lifetime = HardwareEngineeringBalance.Int("f13SubsidyPaybackMonths") * recurringSoftware / activeUnits;
        return Math.Max(1, cost - Math.Min(reserve, lifetime));
    }
}

public partial class GameManager
{
    private double PlayerHardwareSoftwareReceipts => _res.Cashbook.Where(e => e.ReasonKey == "industry.target.ai.fee" &&
        e.AccountingMonth >= GameMonth - 2 && e.AccountingMonth <= GameMonth).Sum(e => Math.Max(0, (double)e.Amount)) / 3 +
        (Distribution.GameTradeIncome?.B01MonthlyHardware(GameMonth) ?? 0);

    private bool EligibleHardwareSubsidy(IndustryHardwareBlueprint board) =>
        IndustryHardwareDesign.IsPlatform(board.Form) && !IndustryCommercialEdition(board);

    private double PlayerHardwarePriceFloor(IndustryHardwareBlueprint board, IndustryHardwareQuote quote,
        IndustryHardwareProduct model, double commissioning = 0)
    {
        double cost = model is { Overflow: false } ? quote.FabInvoice : quote.FoundryInvoice;
        if (board.ChipId != null) {
            if (model == null) cost = quote.OutsourcedBom;
            else {
                string buffer = PlayerAssemblyOrder(model);
                int units = HardwareDevelopment.AllocatedChips.GetValueOrDefault(buffer);
                cost += units > 0 && HardwareDevelopment.F13ChipBasis.TryGetValue(buffer, out double basis)
                    ? basis / units : LegacyAssemblyChipCost(model);
            }
        }
        if (model?.Runout == true) cost = IndustryHardwareMarkets.StockUnitBasis(model) * .5;
        return PlayerHardwareFloor(board, cost, commissioning);
    }

    private double PlayerHardwareFloor(IndustryHardwareBlueprint board, double cost, double commissioning = 0) =>
        FixF13HardwarePricing.Minimum(cost, CompetitorConfig.Value.SafeMargin, _res.Money - commissioning,
            (int)Math.Clamp(Hardware.Products.Where(p => !p.Retired).Sum(p => (long)p.LastSale.Orders), 1, int.MaxValue),
            EligibleHardwareSubsidy(board) ? PlayerHardwareSoftwareReceipts : 0, Hardware.Products.Sum(p => p.PlayerUnits));

    internal (bool Allowed, double Price, double Floor, string Reason) PreviewHardwareRetailPrice(int id, double price)
    {
        var model = Hardware.Products.Find(p => p.Id == id && !p.Retired);
        if (model == null || !double.IsFinite(price) || price is < 1 or > HardwareRetailPriceMaximum)
            return (false, price, 0, Loc.Tr("fix.f13.invalid"));
        var board = model.Blueprint with { Price = price };
        var quote = HardwareQuote(board, HardwareEfficiency(board), model.CrossArchitecture);
        double floor = PlayerHardwarePriceFloor(board, quote, model);
        double realized = quote.Retail * OpeningRegionalRules.Regions.Min(r => RegionPrice(r.Id));
        bool allowed = price >= model.Blueprint.Price || realized >= floor;
        return (allowed, price, floor, allowed ? "" : Loc.Tr("fix.f13.margin"));
    }

    internal (bool Allowed, double Floor, string Reason) PreviewHardwareLaunchPrice(IndustryHardwareBlueprint board, IndustryHardwareQuote quote)
    {
        double floor = PlayerHardwarePriceFloor(board, quote, null, quote.Nre);
        bool allowed = quote.Retail * CheapestHardwareRegion >= floor;
        return (allowed, floor, allowed ? "" : Loc.Tr("fix.f13.margin"));
    }

    internal (bool Allowed, double Floor, string Reason) PreviewHardwareRegionalPrice(string region, double ratio)
    {
        if (!HasIndustryCampaign || !IndustryDistributionState.Regions.Contains(region) || !IndustryDistributionState.ValidPrice(ratio))
            return (false, 0, Loc.Tr("fix.f13.invalid"));
        if (ratio >= RegionPrice(region)) return (true, 0, "");
        double lowest = 0;
        foreach (var model in Hardware.Products.Where(p => !p.Retired || p.Inventory > 0 || Channels.Shelves.Any(s => s.Device == p.Id))) {
            var board = model.Blueprint;
            var quote = HardwareQuote(board, HardwareEfficiency(board), model.CrossArchitecture);
            lowest = Math.Max(lowest, PlayerHardwarePriceFloor(board, quote, model) / Math.Max(1, quote.Retail));
            if (board.Binning && model.BinBook.Listed)
                lowest = Math.Max(lowest, PlayerHardwareFloor(board, CutHardwareCost(model)) / EffectiveHardwareCutPrice(model));
        }
        return (ratio >= lowest, lowest, ratio >= lowest ? "" : Loc.Tr("fix.f13.margin"));
    }

    private static double CutHardwareCost(IndustryHardwareProduct model)
    {
        var book = model.BinBook;
        long units = book.Stock + book.Pending.Sum(l => (long)l.Units);
        double basis = units > 0 ? book.TotalInventoryValue / units : 0;
        return basis + HardwareEngineeringBalance.Get("cutVariableCost");
    }

    internal (bool Allowed, double Price, double Floor, string Reason) PreviewHardwareCutPrice(int id, double price)
    {
        var model = Hardware.Products.Find(p => p.Id == id && p.Blueprint.Binning && !p.Retired);
        if (model == null || !double.IsFinite(price) || price is < 1 or > HardwareRetailPriceMaximum)
            return (false, price, 0, Loc.Tr("fix.f13.invalid"));
        double floor = PlayerHardwareFloor(model.Blueprint, CutHardwareCost(model)) / CheapestHardwareRegion;
        return (price >= floor, price, floor, price >= floor ? "" : Loc.Tr("fix.f13.margin"));
    }

    internal bool SetHardwareCutPrice(int id, double price)
    {
        if (!PreviewHardwareCutPrice(id, price).Allowed) return false;
        Hardware.Products.Find(p => p.Id == id).Blueprint.CutRetail = price;
        return true;
    }

    private double CheapestHardwareRegion => OpeningRegionalRules.Regions.Min(r => RegionPrice(r.Id));

    private double EffectiveHardwareCutPrice(IndustryHardwareProduct model, IndustryRivalFirm firm = null) =>
        Math.Max(model.Blueprint.CutPrice, firm == null ? PlayerHardwareFloor(model.Blueprint, CutHardwareCost(model)) / CheapestHardwareRegion :
            RivalHardwarePriceFloor(firm, model.Blueprint, CutHardwareCost(model)));

    internal bool SetHardwareRetailPrice(int id, double price)
    {
        if (!PreviewHardwareRetailPrice(id, price).Allowed) return false;
        Hardware.Products.Find(p => p.Id == id).Blueprint.Price = price;
        return true;
    }

    internal (bool Allowed, double Cost, string Model, string Reason) PreviewPeripheralCompatibility(int target)
    {
        if (Hardware.Draft.Form != IndustryDevice.Peripheral || target < 0)
            return (false, 0, "", Loc.Tr("fix.f13.invalid"));
        if (target == 0) return (true, 0, "", "");
        var device = Hardware.Products.Find(p => p.Id == target && IndustryHardwareDesign.IsPlatform(p.Blueprint.Form) && !IndustryCommercialEdition(p.Blueprint));
        return device == null ? (false, 0, "", Loc.Tr("fix.f13.invalid")) : (true, 0, device.Name, "");
    }

    internal bool SetPeripheralCompatibility(int target)
    {
        if (!PreviewPeripheralCompatibility(target).Allowed) return false;
        Hardware.Draft.F13PeripheralTarget = target;
        return true;
    }

    private IndustryHardwareMarket ApplyPeripheralDemand(IndustryHardwareMarket market, IReadOnlyList<IndustryHardwareOffer> offers,
        IEnumerable<RivalRetailSku> competitors)
    {
        OpenRegionalHardwareMonth();
        var targets = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var p in Hardware.Products.Where(p => p.Blueprint.Form == IndustryDevice.Peripheral)) {
            targets[RivalHardwareId(p)] = p.Blueprint.F13PeripheralTarget;
            targets[EngineeringCutId(RivalHardwareId(p))] = p.Blueprint.F13PeripheralTarget;
        }
        foreach (var sku in competitors)
            foreach (var offer in sku.Offers()) targets[offer.Id] = sku.Product.Blueprint.F13PeripheralTarget;
        double attach = HardwareEngineeringBalance.Get("f13PeripheralAttach"), replacement = HardwareEngineeringBalance.Get("f13PeripheralReplacement");
        double Pool(IEnumerable<EmpireRegionalModel> models) => models.Sum(m => m.Owned * replacement + m.Vintages.GetValueOrDefault(GameMonth - 1) * attach);
        var populations = Empire.Markets.Values.SelectMany(area => area.Models).ToArray();
        var dedicated = offers.Select(o => targets.GetValueOrDefault(o.Id)).Where(id => id > 0).Distinct().ToDictionary(id => id, id => {
            string model = "hw/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Pool(populations.Where(row => row.Key == model || row.Key == EngineeringCutId(model)).Select(row => row.Value));
        });
        double wide = Pool(populations.Select(row => row.Value));
        var orders = offers.ToDictionary(o => o.Id, _ => 0d);
        void Allocate(double demand, IndustryHardwareOffer[] listings)
        {
            if (demand <= 0 || listings.Length == 0) return;
            var allocation = IndustryHardwareMarkets.Allocate(listings, IndustryYear, GameMonth);
            foreach (var offer in listings) {
                var share = allocation.Shares[offer.Id];
                orders[offer.Id] += demand * (share.Performance + share.Experience) / 2;
            }
        }
        var wait = Industry.B08PeripheralWaitPool;
        foreach (int id in dedicated.Keys.Union(wait.Where(row => row.Key > 0 && row.Value.Month == GameMonth - 1).Select(row => row.Key)))
            Allocate(dedicated.GetValueOrDefault(id) + B08RetainedStockouts(wait.GetValueOrDefault(id)),
                offers.Where(o => targets.GetValueOrDefault(o.Id) is 0 || targets[o.Id] == id).ToArray());
        Allocate(Math.Max(0, wide - dedicated.Values.Sum()) + B08RetainedStockouts(wait.GetValueOrDefault(0)),
            offers.Where(o => targets.GetValueOrDefault(o.Id) == 0).ToArray());
        return market with { OrderOverrides = orders.ToDictionary(p => p.Key, p => (int)Math.Clamp(Math.Floor(p.Value), 0, int.MaxValue)) };
    }
}
