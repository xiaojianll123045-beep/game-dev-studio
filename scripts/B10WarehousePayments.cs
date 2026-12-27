using System;
using System.Collections.Generic;
using System.Globalization;

public sealed partial class IndustryWarehouseBook
{
    internal double B10CloseStudio(int month, int owner, IEnumerable<IndustryHardwareProduct> products,
        double rate, AIStudio studio) => B10Close(month, owner, products, rate, (row, sku) => B10PayStudio(row, sku, studio));

    internal double B10PayStudioOutstanding(int month, AIStudio studio) =>
        B10PayOutstanding(month, (row, sku) => B10PayStudio(row, sku, studio));

    internal static decimal WarehouseDecimal(double amount) =>
        decimal.Parse(amount.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);

    private static decimal B10PayStudio(IndustryWarehouseRow row, int sku, AIStudio studio)
    {
        var before = studio.Wallet;
        decimal available = before.Available;
        if (available == 0) return 0;
        double due = row.ClosingDue;
        decimal amount = available;
        if (row.Exact is { } exact) amount = Math.Min(amount, exact.ClosingDue);
        else if (due < (double)available) {
            // Round-trip conversion retains cents even when the invoice was accumulated in binary.
            amount = decimal.Parse(due.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
            if ((double)amount > due) return 0;
            amount = Math.Min(amount, available);
        }
        if (amount == 0) return 0;
        var expected = before.Post(-(double)amount, StudioCashRounding.Nearest, -amount);
        if (expected.ChangeFrom(before) != -amount) return 0;
        studio.PostCash(-(double)amount, StudioCashKind.Expense, GameManager.WarehouseSource(row.Owner, sku), exact: -amount);
        if (studio.Wallet != expected)
            throw new InvalidOperationException($"Warehouse wallet {row.Owner}/{sku}: failed to debit {amount}");
        return amount;
    }
}

public partial class GameManager
{
    private void PayPlayerWarehouseOutstanding() => Industry.Warehouse.PayPlayerOutstanding(GameMonth,
        (sku, due) => PayPlayerWarehouse(sku, due, court: true));

    private decimal PayPlayerWarehouse(int sku, decimal due, bool court)
    {
        decimal payment = _res.AvailableForBank(due);
        if (payment <= 0) return 0;
        string detail = $"{Hardware.Products.Find(product => product.Id == sku)?.Name} · {WarehouseSource(0,sku)}";
        return _res.PostExactCorporateCash(-payment, court ? "warehouse" : "industry_hardware",
            court ? null : HardwarePrefix + "cash.warehouse", detail: detail) ? payment : 0;
    }
}
