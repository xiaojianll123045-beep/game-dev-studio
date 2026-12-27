using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json.Serialization;

public sealed record StudioDatacenterBasis(int Owner, int Month, double Paid);

public sealed partial record EmpireTransferredHolding
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StudioDatacenterBasis DatacenterBasis { get; init; }
}

public sealed partial class CompetitorLegalCompany
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StudioFinanceBook AuditedOperatingBook { get; set; }
}

public sealed record CompetitorAuditSummary(double Revenue, double Expense, double Ebitda, double Depreciation,
    double InventoryChange, double FacilityCashPaid, double FacilityExpense, double WarehouseExpense, double WarehousePaid,
    double HardwareReceipts, double HardwareContribution)
{
    internal double Profit => Revenue - Expense;
    internal bool Valid => double.IsFinite(Revenue + Expense + Ebitda + Depreciation + InventoryChange + FacilityCashPaid + FacilityExpense +
        WarehouseExpense + WarehousePaid + HardwareReceipts + HardwareContribution) && Depreciation >= 0 &&
        WarehouseExpense >= 0 && WarehousePaid >= 0 && FacilityCashPaid >= 0;
}

public partial class GameManager
{
    private static double StudioInventoryBasis(CompetitorManufacturingBook factory) => factory?.Models.Sum(p =>
        p.InventoryValue + p.InTransit.Sum(lot => lot.Cost) + p.BinBook.TotalInventoryValue) ?? 0;

    private void BindAuditedOperatingBook(CompetitorLegalCompany company, AIStudio studio, bool restoring,
        IReadOnlyDictionary<string, IndustryRivalFirm> openingFirms = null)
    {
        if (restoring && company.AuditedOperatingBook != null) {
            studio.FinanceBook = company.AuditedOperatingBook;
            return;
        }
        int month = restoring ? GameMonth + 1 : StudioPostingMonth;
        bool newBook = studio.FinanceBook == null;
        studio.OpenOperatingBooks(month);
        if (newBook) studio.FinanceBook.PriorBankInterest = Court.Companies.GetValueOrDefault(company.Id)?.TermLoan?.DueInterest ?? 0;
        company.AuditedOperatingBook = studio.FinanceBook;
        var opening = studio.FinanceBook.Period(month);
        if (!restoring && GameMonth > 0 && studio.FoundedMonth < GameMonth) return;
        opening.OpeningInventory ??= StudioInventoryBasis((openingFirms == null || KernelPhase == IndustryKernelPhase.Rivals
            ? FindRivalFirm(studio.Name) : openingFirms.GetValueOrDefault(studio.Name))?.Manufacturing);
    }

    private double StudioAssetDepreciation(IndustryKernelAssetKind kind, int start, double paid, int? life = null)
    {
        if (paid <= 0 || GameMonth < start || life <= 0) return 0;
        var asset = new IndustryKernelAsset(kind, start, paid) { RemainingLifeMonths = life };
        return Kernel.Finance.CarryingValue(KernelRules, asset, GameMonth - 1) -
            Kernel.Finance.CarryingValue(KernelRules, asset, GameMonth);
    }

    private double StudioEquipmentDepreciation(AIStudio studio, IndustryRivalFirm firm)
    {
        double expense = 0;
        // Award and installation are separate paid vintages in the player's capital book.
        // A court sale retires the installed vintages and starts the buyer's remaining-life basis.
        foreach (var auction in Engineering.EquipmentAuctions) {
            foreach (var bid in auction.Bids) {
                if (!bid.Awarded || bid.Recipient != studio.Name) continue;
                if (bid.InstalledLineId > 0 && (firm == null || !firm.DivestedLines.Exists(l => l.CapitalId == bid.InstalledLineId))) continue;
                var sale = bid.InstalledLineId > 0 ? CourtJudgment(CompetitorLotKind.Line, CourtNumber(bid.InstalledLineId)) : null;
                if (sale != null && bid.Installed <= sale.ClosedAt) continue;
                if (bid.Buyer == studio.Name)
                    expense += StudioAssetDepreciation(IndustryKernelAssetKind.Equipment, auction.Cleared, bid.Paid);
                if (bid.Result == EquipmentBidResult.Installed)
                    expense += StudioAssetDepreciation(bid.Tier == 3 ? IndustryKernelAssetKind.Packaging : IndustryKernelAssetKind.Equipment,
                        bid.Installed, bid.InstallationPaid);
            }
        }
        if (firm != null) foreach (var line in firm.DivestedLines) {
            var sale = CourtJudgment(CompetitorLotKind.Line, CourtNumber(line.CapitalId));
            if (sale?.Winner == studio.CashCompany.Id)
                expense += StudioAssetDepreciation(IndustryKernelAssetKind.Equipment, sale.ClosedAt, sale.Paid, sale.EndOfLife - sale.ClosedAt);
        }
        if (firm != null) foreach (var holding in firm.EmpireHoldings) {
            if (holding.CourtReceiptId > 0 && CourtJudgment(CompetitorLotKind.Holding, CourtNumber(holding.CourtReceiptId)) != null) continue;
            if (holding.DatacenterBasis is {} basis && basis.Owner == studio.CashCompany.Id)
                expense += StudioAssetDepreciation(IndustryKernelAssetKind.Datacenter, basis.Month, basis.Paid);
        }
        return expense;
    }

    private void CloseAuditedStudioAccounts(AIStudio studio, IndustryRivalFirm firm)
    {
        if (!studio.Audited || GameMonth < 1) return;
        var book = studio.FinanceBook;
        var row = book.Period(GameMonth);
        if (row.ClosingInventory.HasValue) return;
        var factory = firm?.Manufacturing;
        row.OpeningInventory ??= book.Months.Find(m => m.Month == GameMonth - 1)?.ClosingInventory;
        double stock = StudioInventoryBasis(factory);
        row.InventoryChange = IndustryStatementAmounts.InventoryChange(stock, row.OpeningInventory);
        row.ClosingInventory = stock;
        row.B12OperatingCashReceipts = row.Income;
        if (factory != null) {
            var dealers = factory.Dealers;
            row.F13HardwareAccrual = dealers.F13Wholesale.Where(r => r.Month == GameMonth).Sum(r => r.Revenue) -
                dealers.Payments.Where(r => r.Month == GameMonth && r.Accrued).Sum(r => r.Amount - (double)r.ForeignExchangeGain);
            row.Income = Math.Max(0, row.Income + row.F13HardwareAccrual);
            row.HardwareReceipts = Math.Max(0, row.HardwareReceipts + row.F13HardwareAccrual);
            row.F13HardwareExpense = dealers.F13BadDebts.Where(r => r.Month == GameMonth).Sum(r => r.Amount) +
                factory.Models.Sum(p => p.F13Service.Retail.Where(b => b.Month == GameMonth).Sum(b => b.WarrantyReserve) -
                    (p.F13Service.LastMonth == GameMonth ? p.F13Service.LastPayment : 0));
        }
        row.WarehouseExpense = factory?.Warehouse.Expense(GameMonth, GameMonth) ?? 0;
        row.Depreciation = StudioEquipmentDepreciation(studio, firm) + RivalSoftwareTestEquipmentDepreciation(studio, GameMonth);
    }

    private CompetitorAuditSummary ReadStudioAuditQuarter(AIStudio studio)
    {
        int length = IntelConfig.Value.QuarterMonths;
        if (!studio.Audited || GameMonth % length != 0) return null;
        var rows = studio.FinanceBook.Months.Where(m => m.Month > GameMonth - length && m.Month <= GameMonth).ToArray();
        if (rows.Length != length || rows.Any(m => !m.OpeningInventory.HasValue || !m.ClosingInventory.HasValue)) return null;
        return new(rows.Sum(m => m.Income), rows.Sum(m => m.StatementCost), rows.Sum(m => m.Income - m.OperatingCost),
            rows.Sum(m => m.Depreciation), rows.Sum(m => m.InventoryChange), rows.Sum(m => m.FacilityCashPaid),
            rows.Sum(m => m.FacilityCashPaid + m.RentPayableChange + m.BundledRentExpense), rows.Sum(m => m.WarehouseExpense), rows.Sum(m => m.WarehousePaid), rows.Sum(m => m.HardwareReceipts),
            rows.Sum(m => m.HardwareReceipts - m.FactoryPaid + m.InventoryChange - m.WarehouseExpense - m.F13HardwareExpense));
    }

}
