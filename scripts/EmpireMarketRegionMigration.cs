using System;
using System.Linq;
using System.Text.Json;

public sealed partial class EmpireState
{
    internal void MigrateLegacyRegionalMarkets(int year)
    {
        if (!Markets.TryGetValue("EM", out var old)) return;
        if (old.HistoricalDeviceConversions is { Count: > 0 })
            throw new JsonException("Legacy EM hardware market cannot contain historical device conversions");
        var ids = EconomicRegionCatalog.EmergingIds;
        if (ids.Any(Markets.ContainsKey)) throw new JsonException("Mixed legacy and active hardware markets");
        var projected = ids.Select(id => {
            double share = EmpireRegionalEconomyData.MarketShare(id, year);
            double[] Scale(double[] vector) => vector.Select(value => value * share).ToArray();
            return new EmpireRegionMarket {
                Installed = Scale(old.Installed), Eligible = Scale(old.Eligible), Orders = Scale(old.Orders),
                ReplacementDemand = Scale(old.ReplacementDemand), UnfilledCross = Scale(old.UnfilledCross),
                MonthCrossRates = old.MonthCrossRates?.ToArray(),
                Books = old.Books.Select(book => new EmpireRegionalSales {
                    Month = book.Month, Opening = Scale(book.Opening), Disconnected = Scale(book.Disconnected),
                    Replacements = Scale(book.Replacements), CrossRetirements = Scale(book.CrossRetirements)
                }).ToList()
            };
        }).ToArray();
        for (int form = 0; form < 3; form++) {
            var stockout = EmpireRegionalEconomyData.SplitMarketUnits(old.StockoutBuyers[form], year);
            var retrying = EmpireRegionalEconomyData.SplitMarketUnits(old.RetryingBuyers[form], year);
            for (int i = 0; i < ids.Count; i++) {
                projected[i].StockoutBuyers[form] = (int)stockout[i];
                projected[i].RetryingBuyers[form] = (int)retrying[i];
            }
            for (int n = 0; n < old.Books.Count - 1; n++) {
                var sales = EmpireRegionalEconomyData.SplitMarketUnits(old.Books[n].Sales[form], year);
                for (int i = 0; i < ids.Count; i++) projected[i].Books[n].Sales[form] = (int)sales[i];
            }
        }
        foreach (var (key, model) in old.Models.OrderBy(x => x.Key, StringComparer.Ordinal)) {
            var current = EmpireRegionalEconomyData.SplitMarketUnits(model.SalesThisMonth, year);
            var history = EmpireRegionalEconomyData.SplitMarketUnits(model.LifetimeSales - model.SalesThisMonth, year);
            for (int i = 0; i < ids.Count; i++) {
                double share = EmpireRegionalEconomyData.MarketShare(ids[i], year);
                var part = projected[i];
                part.Models.Add(key, new EmpireRegionalModel {
                    Form = model.Form, DeviceForm = model.DeviceForm, SalesThisMonth = (int)current[i],
                    LifetimeSales = history[i] + current[i], Owned = model.Owned * share, Eligible = model.Eligible * share,
                    Vintages = model.Vintages.ToDictionary(row => row.Key, row => row.Value * share)
                });
                part.Books[^1].Sales[model.Form] = checked(part.Books[^1].Sales[model.Form] + (int)current[i]);
            }
        }
        Markets.Remove("EM");
        for (int i = 0; i < ids.Count; i++) Markets.Add(ids[i], projected[i]);
    }
}
