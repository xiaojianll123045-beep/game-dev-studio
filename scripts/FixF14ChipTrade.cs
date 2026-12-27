using System;
using System.Collections.Generic;
using System.Linq;

public sealed record IndustryChipSupplyTerms(double WholesaleUnitPrice, double ContractUnitPrice, int MinimumUnits);
public sealed record IndustryChipSupplyAgreement(string ChipId, string BuyerId, int StartMonth, int EndMonth, int MonthlyUnits, double UnitPrice)
{
    public double B08ShortfallCreditShare { get; init; }
}
public sealed record IndustryChipSale(int Month, string ChipId, string SupplierId, string BuyerId, int Units,
    double UnitPrice, double ManufacturingCost, string OrderId)
{
    public double? InvoiceTotal { get; init; }
    public bool B08CutChip { get; init; }
    public double Revenue => InvoiceTotal ?? Units * UnitPrice;
    public double GrossMargin => Revenue - ManufacturingCost;
}

internal sealed record ChipTradePreview(string Reason, int Units, double UnitPrice, double Total, int DeliveryMonth, int ContractUnits)
{
    internal bool Available => Reason == null;
}
internal sealed record ChipTermsPreview(string Reason, IndustryChipSupplyTerms Terms, double ManufacturingUnitCost);
internal sealed record ChipAgreementPreview(string Reason, IndustryChipSupplyAgreement Agreement, double MonthlyValue, double ContractValue);

internal static class FixF14ChipTrade
{
    internal static bool ValidTerms(IndustryChipSupplyTerms terms) => terms != null &&
        terms.WholesaleUnitPrice is > 0 and <= 1e12 && terms.ContractUnitPrice is > 0 and <= 1e12 && terms.MinimumUnits > 0;

    internal static double StockBasis(IndustryHardwareProduct stock) => stock is { Inventory: > 0 }
        ? Math.Max(0, stock.InventoryValue / stock.Inventory) : 0;
}

public partial class GameManager
{
    private static string ChipReason(string code) => Loc.Tr("fix.f14." + code);
    private const string InvalidChip = "invalid";
    private const string UnavailableChip = "unavailable";
    private const string InsufficientChipFunds = "funds";
    private const string NoChipCapacity = "capacity";
    private const string IncompatibleChip = "incompatible";
    private const string ChipLicenseRefused = "license";
    private const string ChipMinimumOrder = "minimum";

    private double ChipManufacturingUnitCost(IndustryChipProject chip)
    {
        double actual = FixF14ChipTrade.StockBasis(chip.Stock);
        if (actual > 0) return actual;
        var stock = chip.Stock ?? NewChipStock(chip.Spec);
        var firm = MarketRivals.Firms.Find(f => RivalTechCompany(f.Name) == chip.Spec.OwnerId);
        var quote = firm == null ? HardwareQuote(stock.Blueprint, 1, false) : RivalBoardQuote(firm, stock.Blueprint);
        return Math.Max(.01, quote.FoundryInvoice - quote.Extras);
    }

    private double ChipExpectedUnitCost(IndustryChipProject chip, string buyer) => chip.Spec.OwnerId == buyer
        ? ChipManufacturingUnitCost(chip) : ReadChipSupplyTerms(chip).WholesaleUnitPrice;

    internal IndustryChipSupplyTerms ReadChipSupplyTerms(IndustryChipProject chip)
    {
        if (FixF14ChipTrade.ValidTerms(chip.SupplyTerms)) return chip.SupplyTerms;
        double price = Math.Round(ChipManufacturingUnitCost(chip) * HardwareEngineeringBalance.Get("f14ChipWholesaleMarkup"), 2);
        return new(Math.Max(.01, price), Math.Max(.01, Math.Round(price * HardwareEngineeringBalance.Get("f14ChipContractPriceShare"), 2)), 1);
    }

    internal ChipTermsPreview PreviewChipSupplyTerms(string chipId, IndustryChipSupplyTerms terms)
    {
        var chip = HardwareDevelopment.Chips.Find(c => c.Id == chipId && c.Spec.OwnerId == PlayerTechCompany);
        if (chip == null || !FixF14ChipTrade.ValidTerms(terms)) return new(ChipReason(InvalidChip), terms, 0);
        return new(CanStartPlayerProductResearch ? null : ChipReason(UnavailableChip), terms, ChipManufacturingUnitCost(chip));
    }

    internal bool TrySetChipSupplyTerms(string chipId, IndustryChipSupplyTerms terms)
    {
        if (PreviewChipSupplyTerms(chipId, terms).Reason != null) return false;
        HardwareDevelopment.Chips.Find(c => c.Id == chipId).SupplyTerms = terms;
        return true;
    }

    private string ChipBuyerRegion(string company) => company == PlayerTechCompany ? HomeRegion :
        HardwareCompanyStudio(company) is { } studio ? BankArea(studio.Name).ToString() : HomeRegion;

    private bool HasChipAgreement(IndustryChipProject chip, string buyer) => HardwareDevelopment.ChipAgreements.Any(a =>
        a.ChipId == chip.Id && a.BuyerId == buyer && a.StartMonth <= GameMonth + 1 && a.EndMonth > GameMonth);

    private ChipTradePreview PreviewChipTrade(IndustryChipProject chip, string buyer, int units, int deliveryMonth)
    {
        if (units <= 0 || chip == null) return new(ChipReason(InvalidChip), 0, 0, 0, deliveryMonth, 0);
        bool internalTransfer = buyer == chip.Spec.OwnerId;
        var agreement = HardwareDevelopment.ChipAgreements.Find(a => a.ChipId == chip.Id && a.BuyerId == buyer &&
            a.StartMonth <= deliveryMonth && deliveryMonth < a.EndMonth);
        if (!CanSupplyChip(chip, buyer, ChipBuyerRegion(buyer), agreement != null))
            return new(ChipReason(ChipLicenseRefused), 0, 0, 0, deliveryMonth, 0);
        if (internalTransfer) return new(null, units, 0, 0, deliveryMonth, 0);
        var terms = ReadChipSupplyTerms(chip);
        if (agreement != null) {
            long booked = HardwareDevelopment.Orders.Where(o => o.BuyerId == buyer && o.ChipId == chip.Id &&
                o.DeliveryMonth == deliveryMonth && o.ContractUnits > 0).Sum(o => (long)o.Units);
            int available = (int)Math.Min(units, Math.Max(0, agreement.MonthlyUnits - booked));
            if (available > 0) return new(null, available, agreement.UnitPrice, agreement.UnitPrice * available, deliveryMonth, available);
        }
        if (units < terms.MinimumUnits) return new(ChipReason(ChipMinimumOrder), 0, terms.WholesaleUnitPrice,
            terms.WholesaleUnitPrice * terms.MinimumUnits, deliveryMonth, 0);
        if (!chip.OperatingPolicy.SellExternally)
            return new(ChipReason(ChipLicenseRefused), 0, 0, 0, deliveryMonth, 0);
        return new(null, units, terms.WholesaleUnitPrice, terms.WholesaleUnitPrice * units, deliveryMonth, 0);
    }

    internal ChipAgreementPreview PreviewChipSupplyAgreement(string chipId, int monthlyUnits, int months) =>
        PreviewChipSupplyAgreement(PublishedChip(chipId), PlayerTechCompany, monthlyUnits, months);

    private ChipAgreementPreview PreviewChipSupplyAgreement(IndustryChipProject chip, string buyer, int monthlyUnits, int months)
    {
        var rules = FoundryMarketRules.Config.Value;
        if (chip == null || monthlyUnits <= 0 || buyer == chip.Spec.OwnerId || months < rules.MinMonths || months > rules.MaxMonths)
            return new(ChipReason(InvalidChip), null, 0, 0);
        int start = GameMonth + 1;
        var terms = ReadChipSupplyTerms(chip);
        var agreement = new IndustryChipSupplyAgreement(chip.Id, buyer, start, start + months, monthlyUnits, terms.ContractUnitPrice) {
            B08ShortfallCreditShare = HardwareEngineeringBalance.Get("b08ChipShortfallCreditShare")
        };
        double monthly = agreement.UnitPrice * monthlyUnits;
        string reason = !CanSupplyChip(chip, buyer, ChipBuyerRegion(buyer)) ? ChipLicenseRefused :
            monthlyUnits < terms.MinimumUnits ? ChipMinimumOrder :
            HardwareDevelopment.ChipAgreements.Any(a => a.ChipId == chip.Id && a.BuyerId == buyer && a.EndMonth > start) ? InvalidChip : null;
        int available = ChipProductionAvailability(chip, start) - (int)Math.Min(int.MaxValue, HardwareDevelopment.ChipAgreements
            .Where(a => a.ChipId == chip.Id && a.EndMonth > start).Sum(a => (long)a.MonthlyUnits));
        if (reason == null && monthlyUnits > available) reason = NoChipCapacity;
        double cash = buyer == PlayerTechCompany ? _res.Money : HardwareCompanyStudio(buyer)?.Money ?? 0;
        if (reason == null && cash < monthly) reason = InsufficientChipFunds;
        return new(reason == null ? null : ChipReason(reason), agreement, monthly, monthly * months);
    }

    internal bool TrySignChipSupplyAgreement(string chipId, int monthlyUnits, int months)
    {
        if (!CanStartPlayerProductResearch) return false;
        return AcceptChipSupplyAgreement(PreviewChipSupplyAgreement(chipId, monthlyUnits, months));
    }

    private bool AcceptChipSupplyAgreement(ChipAgreementPreview preview)
    {
        if (preview.Reason != null || preview.Agreement == null) return false;
        HardwareDevelopment.ChipAgreements.Add(preview.Agreement);
        return true;
    }
}
