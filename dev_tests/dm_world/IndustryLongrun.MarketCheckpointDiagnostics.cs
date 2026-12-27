#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

public partial class IndustryLongrun
{
    private static readonly MethodInfo CheckpointDiagnosticSku = typeof(GameManager).GetMethod("RivalSkuId",
        BindingFlags.NonPublic | BindingFlags.Static);

    private void EmitCheckpointCompetitorPrices(int month)
    {
        const int detailLimit = 32;
        const int priorSaveFailureCompanyId = 438;
        var state = World.Competitors;
        var closes = state.Firms.Select((desk, index) => (desk, index, source: "firms"))
            .Concat(state.PendingDecisions.Select((desk, index) => (desk, index, source: "pendingDecisions")))
            .Where(row => row.desk.Close != null).ToArray();
        var nonPositive = closes.Where(row => row.desk.Close.Price <= 0).ToArray();
        var first = nonPositive
            .OrderBy(row => IndustryReplay.StudioKey(row.desk.Name), StringComparer.Ordinal)
            .ThenBy(row => row.desk.Name, StringComparer.Ordinal).FirstOrDefault();
        var firstInSaveOrder = nonPositive.FirstOrDefault();
        var firstZeroInSaveOrder = nonPositive.FirstOrDefault(row => row.desk.Close.Price == 0);
        var priorFailure = closes.Where(row => ReadEnterpriseCompanyId(row.desk.Name) == priorSaveFailureCompanyId)
            .Select(row => CheckpointCompetitorPriceSample(month, row.desk, row.source, row.index)).ToArray();
        var details = nonPositive.Take(detailLimit).Select(row => {
            var firm = World.Rivals.Firms.FirstOrDefault(candidate => candidate.Name == row.desk.Name);
            return new { row.source, row.index, firmKey = IndustryReplay.StudioKey(row.desk.Name),
                companyId = ReadEnterpriseCompanyId(row.desk.Name), price = CheckpointNumber(row.desk.Close.Price),
                row.desk.Close.HasModel, row.desk.Close.Unlisted, modelCount = firm?.Manufacturing?.Models.Count,
                shippedModelCount = firm?.ShippedModels.Count };
        }).ToArray();
        Emit(new { kind = "profile_checkpoint_competitor_prices", month,
            firms = CheckpointCompetitorPriceCounts(closes.Where(row => row.source == "firms").Select(row => row.desk.Close)),
            pendingDecisions = CheckpointCompetitorPriceCounts(closes.Where(row => row.source == "pendingDecisions").Select(row => row.desk.Close)),
            nonPositivePriceCount = nonPositive.Length, detailLimit, detailsTruncated = nonPositive.Length > details.Length,
            nonPositivePriceDetails = details,
            firstNonPositivePrice = CheckpointCompetitorPriceSample(month, first.desk, first.source, first.index),
            firstNonPositivePriceInSaveOrder = CheckpointCompetitorPriceSample(month, firstInSaveOrder.desk, firstInSaveOrder.source, firstInSaveOrder.index),
            firstZeroPriceInSaveOrder = CheckpointCompetitorPriceSample(month, firstZeroInSaveOrder.desk, firstZeroInSaveOrder.source, firstZeroInSaveOrder.index),
            priorSaveFailure = new { companyId = priorSaveFailureCompanyId, closes = priorFailure } });
    }

    private static object CheckpointCompetitorPriceCounts(IEnumerable<IndustryCompetitorFrame> closes)
    {
        var frames = closes.ToArray();
        return new { closeCount = frames.Length, nonPositivePriceCount = frames.Count(frame => frame.Price <= 0),
            unlistedCount = frames.Count(frame => frame.Unlisted),
            nonPositiveUnlistedCount = frames.Count(frame => frame.Unlisted && frame.Price <= 0) };
    }

    private object CheckpointCompetitorPriceSample(int month, IndustryCompetitorDesk desk, string source, int index)
    {
        if (desk == null) return null;
        var firm = World.Rivals.Firms.FirstOrDefault(row => row.Name == desk.Name);
        var factory = firm?.Manufacturing;
        var retail = factory?.RecentRetail.LastOrDefault(row => row.Month == month);
        return new { source, index, firmKey = IndustryReplay.StudioKey(desk.Name), companyId = ReadEnterpriseCompanyId(desk.Name),
            close = new { price = CheckpointNumber(desk.Close.Price), desk.Close.Orders, share = CheckpointNumber(desk.Close.Share),
                desk.Close.HasModel, desk.Close.Unlisted },
            runtime = firm == null ? null : new { price = CheckpointNumber(firm.Price), firm.LastOrders,
                marketShare = CheckpointNumber(firm.MarketShare), firm.ModelQuarter,
                shippedModelQuarters = firm.ShippedModels.Keys.OrderBy(quarter => quarter).ToArray(),
                shippedModels = firm.ShippedModels.OrderBy(row => row.Key)
                    .Select(row => new { quarter = row.Key, row.Value.FirstShipment, row.Value.Players }).ToArray() },
            factory = factory == null ? null : new { factory.PlanMonth, factory.ProductionMonth, factory.MarketMonth,
                factory.ObservedSales, factory.Built, factory.Sales, factory.RetailOrders,
                order = factory.Order is { } order ? new { order.Month, order.Model, order.Units } : null,
                currentMonthRetail = retail?.Products.Select(row => new { row.Model, row.Orders, row.Units }).ToArray(),
                models = factory.Models.OrderBy(model => model.Id).Select(model => new { model.Id, model.LaunchMonth,
                    model.Retired, model.Blueprint.Workstation, listedPrice = CheckpointNumber(model.Blueprint.Price) }).ToArray() } };
    }

    private static object CheckpointNumber(double value) => double.IsFinite(value) ? (object)value :
        value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private void EmitCheckpointInventory(int month, string boundary, HashSet<string> companies)
    {
        var firms = World.Rivals.Firms.Where(firm => companies.Contains(IndustryReplay.StudioKey(firm.Name)));
        foreach (var firm in firms)
        {
            string company = IndustryReplay.StudioKey(firm.Name);
            if (firm.Manufacturing is not { } factory) continue;
            foreach (var model in factory.Models)
                Emit(new { kind = "profile_checkpoint_inventory", month, boundary, company, model = model.Id,
                    offer = CheckpointDiagnosticSku.Invoke(null, [firm, model]),
                    factoryUnits = model.Inventory, cutUnits = model.BinBook.Stock,
                    factoryByOrigin = model.StockOrigins?.GroupBy(row => (row.Origin, row.ClearedRegion))
                        .Select(group => new { group.Key.Origin, group.Key.ClearedRegion, units = group.Sum(row => (long)row.Units) }).ToArray(),
                    shelves = factory.Dealers.Shelves.Where(row => row.Device == model.Id).GroupBy(row => row.Region)
                        .Select(group => new { region = group.Key, units = group.Sum(row => (long)row.Units) }).ToArray(),
                    inTransit = model.InTransit.GroupBy(row => (row.DueMonth, row.ClearedRegion))
                        .Select(group => new { group.Key.DueMonth, region = group.Key.ClearedRegion, units = group.Sum(row => (long)row.Units) }).ToArray() });
        }
    }

    private void EmitCheckpointHouseholdLedger(int month, HashSet<string> companies)
    {
        var retail = game.DynamicMarket.Retail;
        foreach (var receipt in retail.Receipts.Values)
        {
            if (receipt.Month != month || CheckpointReceiptCompany(receipt, companies) is not { } company) continue;
            var currencies = receipt.Payers.Where(row => row.Household.Count > 0 &&
                (row.OrdinaryMinorPerUnit > 0 || row.SavingsMinorPerUnit > 0)).GroupBy(row => row.CurrencyId)
                .Select(group => new { currency = group.Key, units = group.Sum(row => (long)row.Household.Count),
                    ordinaryMinor = group.Sum(row => (decimal)row.Household.Count * row.OrdinaryMinorPerUnit),
                    savingsMinor = group.Sum(row => (decimal)row.Household.Count * row.SavingsMinorPerUnit) }).ToArray();
            Emit(new { kind = "profile_checkpoint_household_payment", month, company, offer = receipt.ProductId,
                receipt.Region, receipt.Id, receipt.RegionalPaymentId, receipt.Units, currencies,
                payerAmountsComplete = true });
        }
        foreach (var (id, refund) in retail.Refunds)
        {
            if (refund.Month != month || !retail.Receipts.TryGetValue(refund.ReceiptId, out var receipt) ||
                CheckpointReceiptCompany(receipt, companies) is not { } company) continue;
            Emit(new { kind = "profile_checkpoint_household_refund", month, company, offer = receipt.ProductId,
                receipt.Region, id, refund.ReceiptId, receiptMonth = receipt.Month, refund.Minor, refund.Revokes,
                currency = (string)null });
        }
    }

    private static string CheckpointReceiptCompany(DmRetailReceipt receipt, HashSet<string> companies)
    {
        const string prefix = "studio/";
        if (receipt.HardwareId == null || receipt.Content ||
            receipt.VendorId?.StartsWith(prefix, StringComparison.Ordinal) != true) return null;
        string company = receipt.VendorId[prefix.Length..];
        return companies.Contains(company) ? company : null;
    }
}
#endif
