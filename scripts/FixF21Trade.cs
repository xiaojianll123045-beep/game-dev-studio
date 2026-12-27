using System;
using System.Linq;
using WorldEconomy;

public partial class GameManager
{
    private static int F21CalendarMonth(int month) => Math.Max(0, month - 1) % 12 + 1;

    private FixF21Currency F21Currency(string region, int month) =>
        FixF21Exchange.Market(region == "EU" && CalendarYearAt(month - 1) < 1999 ? "DEM" : region);

    private decimal F21Rate(FixF21Currency market, int month) =>
        FixF21Exchange.Rate(market, CalendarYearAt(month - 1), F21CalendarMonth(month));

    private decimal F21InvoiceRate(DistributionInvoice invoice, int month) => invoice.Foreign == null ? 1 :
        F21Rate(invoice.Foreign.Currency == "DEM" ? FixF21Exchange.Market("DEM") : F21Currency(invoice.Region, month), month);

    internal decimal F21RetailTax(string region, int month, double gross) =>
        F21TaxPolicy(region, month).IncludedRetailTax((decimal)gross);

    private void F21RecordRetail(AIStudio studio, double gross, decimal tax, bool platform, int month, decimal platformTax = 0)
    {
        if (gross <= 0) return;
        var ledger = studio?.FinanceBook?.Period(month);
        var player = Kernel.Finance.Pending;
        var totals = (studio == null ? player.TradeTaxes : ledger?.TaxDetails) ?? new();
        totals = totals with { RetailGross = totals.RetailGross + (decimal)gross, RetailTax = totals.RetailTax + tax,
            PlatformRemittance = totals.PlatformRemittance + (platform ? tax : platformTax) };
        if (studio == null) player.TradeTaxes = totals;
        else if (ledger != null) ledger.TaxDetails = totals;
    }

    private decimal F21BookRetail(AIStudio studio, string region, double gross, bool platform = false)
    {
        int month = studio == null ? KernelNextBookMonth : StudioPostingMonth;
        decimal tax = F21RetailTax(region, month, gross);
        F21RecordRetail(studio, gross, tax, platform, month);
        return tax;
    }

    private FixF21ForeignAmount F21ForeignUnit(string origin, string destination, decimal unit, int month, bool fixedHome = false)
    {
        if (origin == destination || fixedHome) return null;
        var currency = F21Currency(origin, month);
        decimal rate = F21Rate(currency, month);
        return new(currency.Code, unit / rate, rate);
    }

    private FixF21ForeignAmount F21SpotForeignUnit(string origin, string destination, decimal unit, int month)
    {
        if (origin == destination) return null;
        var currency = F21Currency(origin, month);
        return new(currency.Code, unit / currency.ReferenceRate, currency.ReferenceRate);
    }

    private decimal F21FoundryUnit(string origin, decimal homeUnit, FixF21ForeignAmount foreign, int month) =>
        foreign?.Convert(F21Rate(foreign.Currency == "DEM" ? FixF21Exchange.Market("DEM") : F21Currency(origin, month), month)) ?? homeUnit;

    private static FixF21ForeignAmount F21ScaleForeign(FixF21ForeignAmount unit, int count) =>
        unit == null ? null : unit with { Units = unit.Units * count };

    private double F21CollectDealerInvoices(IndustryDistributionState dealer, AIStudio studio)
    {
        double cash = dealer.Collect(GameMonth, F21InvoiceRate, out decimal fx);
        F21BookExchange(studio, fx);
        return cash;
    }

    private void F21BookExchange(AIStudio studio, decimal fx)
    {
        if (fx == 0) return;
        if (studio == null) {
            var book = Kernel.Finance.Pending;
            book.TradeTaxes = (book.TradeTaxes ?? new()) with { ForeignExchangeGain = (book.TradeTaxes?.ForeignExchangeGain ?? 0) + fx };
        } else if (studio.FinanceBook?.Period(StudioPostingMonth) is {} row) {
            var totals = row.TaxDetails ?? new();
            row.TaxDetails = totals with { ForeignExchangeGain = totals.ForeignExchangeGain + fx };
        }
    }

    private bool F21DeliverHardware(IndustryDistributionState dealer, IndustryHardwareProduct model, AIStudio studio,
        string destination, int units, double grossUnitPrice, FixF13DealerPlan? plan = null, double excessCover = 0)
    {
        if (units <= 0 || units > model.Inventory) return false;
        string fallback = studio == null ? HomeRegion : StudioOfficeRegion(studio);
        var shipments = FixF21HardwareOrigin.Take(model, units, fallback).Select(lot => {
            double gross = grossUnitPrice * lot.Units;
            decimal invoice = Math.Round((decimal)gross - F21RetailTax(destination, GameMonth, gross), 2);
            string departure = lot.ClearedRegion ?? lot.Origin;
            decimal wholesale = plan.HasValue ? Math.Round(invoice * (decimal)(1 - FixF13DealerTerms.Commission(plan.Value)), 2) : invoice;
            return (Lot: lot, Invoice: wholesale, Departure: departure, Duty: F21FinishedDuty(destination, departure, wholesale));
        }).ToArray();
        if (!F21PayFinishedDuty(studio, shipments.Sum(row => row.Duty))) return false;
        var currency = F21Currency(destination, GameMonth);
        decimal rate = F21Rate(currency, GameMonth);
        double cash = 0;
        foreach (var (lot, invoice, departure, duty) in shipments) {
            var foreign = fallback != destination && invoice > 0 ? new FixF21ForeignAmount(currency.Code, invoice / rate, rate) : null;
            double basis = IndustryHardwareMarkets.StockUnitBasis(model);
            if (plan.HasValue) {
                var shipment = new DistributionInvoice(GameMonth, (double)invoice, destination) {
                    Foreign = foreign, Origin = lot.Origin, DepartureRegion = departure, ImportDuty = duty
                };
                cash += dealer.DeliverWholesale(model.Id, destination, lot.Units, grossUnitPrice, GameMonth, plan.Value, basis, excessCover, shipment);
            } else dealer.Deliver(model.Id, destination, lot.Units, grossUnitPrice, GameMonth, IndustryDistributionState.DealerTerm(destination),
                basis, invoice, foreign, lot.Origin, duty, departure);
            F21BookImport(studio, destination, departure, $"dealer/{model.Id}", EconomyProduct(model.Blueprint),
                lot.Units, foreign, invoice, duty, invoice + duty);
        }
        if (studio == null) ReceiveHardwareDealerPayment(cash);
        else if (cash > 0) ReceiveStudioRevenue(studio, (float)cash, StudioCashKind.Hardware, "dealer-invoices");
        return true;
    }

    private string F21RivalFactoryRegion(IndustryRivalFirm firm) =>
        FindRivalFabRegion(firm.Name) ?? (RivalStudio(firm.Name) is { } studio
            ? StudioOfficeRegion(studio) : BankArea(firm.Name).ToString());

    private decimal F21FinishedDuty(string destination, string origin, decimal invoice) => origin == destination ? 0 :
        Math.Round(invoice * (F21TaxPolicy(destination, GameMonth).FinishedGoodsDuty + (decimal)EconomicTradeRisk(destination)), 2);

    private bool F21PayFinishedDuty(AIStudio studio, decimal duty)
    {
        if (duty <= 0) return true;
        if (studio == null) return _res.PostExactCorporateCash(-duty, "industry_hardware", "world_economy.tax.customs");
        if (studio.Wallet.Available < duty) return false;
        studio.OpenOperatingBooks(StudioPostingMonth);
        studio.PostCash(-(double)duty, StudioCashKind.Expense, "dealer-customs", exact: -duty);
        return true;
    }

    private (int Units, double Basis, decimal Duty) F21ReexportHardware(IndustryDistributionState dealers,
        IndustryHardwareProduct model, AIStudio studio, string source, string destination, int requested, double unitPrice)
    {
        if (source == destination || requested <= 0) return default;
        int units = Math.Min(requested, dealers.Shelves.Where(l => l.Device == model.Id && l.Region == source).Sum(l => l.Units));
        if (units <= 0) return default;
        // This shipment clears from the source outlet, without changing the original production origin of unsold units.
        double gross = unitPrice * units;
        decimal value = Math.Round((decimal)gross - F21RetailTax(source, GameMonth, gross), 2);
        decimal duty = F21FinishedDuty(destination, source, value);
        if (!F21PayFinishedDuty(studio, duty)) return default;
        dealers.TakeStock(model.Id, source, units, IndustryHardwareMarkets.StockUnitBasis(model), out double basis);
        F21BookImport(studio, destination, source, $"gray/{model.Id}", EconomyProduct(model.Blueprint), units, null, value, duty, value + duty);
        return (units, basis, duty);
    }

    private void F21BookImport(AIStudio studio, string destination, string origin, string document, Product product,
        int units, FixF21ForeignAmount foreign, decimal invoice, decimal duty, decimal paid, decimal freight = 0)
    {
        if (origin == destination || units <= 0 || invoice <= 0) return;
        if (studio == null) Empire.PendingCustomsDuty += duty;
        else if (studio.FinanceBook is {} book) book.Period(StudioPostingMonth).CustomsDuty += duty;
        PostEconomy(GameMonth, studio == null ? "player" : IndustryReplay.StudioKey(studio.Name), "import", document, EconomyArea(destination),
            new ImportClearance(EconomyArea(origin), product, foreign?.Currency ?? "CNY", units, units,
                foreign?.Units ?? invoice, invoice, duty, freight, paid));
    }
}
