using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData
{
    public IndustryWarehouseBook Warehouse { get; set; } = new();
}

// Each owner's book survives a SKU running out or being removed from the factory catalogue.
public sealed record IndustryWarehouseRow(int Owner, int Sku, int Month, int Units, double Rate,
    double OpeningDue, double Expense, double Paid, double WrittenOff, double ClosingDue)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IndustryWarehouseAmounts Exact { get; init; }

    internal IndustryWarehouseRow WithExact(IndustryWarehouseAmounts amounts) => this with
    {
        Exact = amounts, OpeningDue = (double)amounts.OpeningDue, Expense = (double)amounts.Expense,
        Paid = (double)amounts.Paid, WrittenOff = (double)amounts.WrittenOff, ClosingDue = (double)amounts.ClosingDue
    };
}

public sealed record IndustryWarehouseAmounts(decimal OpeningDue, decimal Expense, decimal Paid, decimal WrittenOff, decimal ClosingDue);

public sealed partial class IndustryWarehouseBook
{
    public int LastMonth { get; set; } = -1;
    public SortedDictionary<int,List<IndustryWarehouseRow>> Accounts { get; set; } = new();
    internal double Due => Accounts.Values.Sum(rows => rows[^1].ClosingDue);
    internal double Expense(int from, int through)
    {
        double total = 0;
        foreach (var rows in Accounts.Values)
            for (int i = rows.Count - 1; i >= 0 && rows[i].Month >= from; --i)
                if (rows[i].Month <= through) total += rows[i].Expense;
        return total;
    }
    internal double CashPaid(int month) => Accounts.Values.Sum(rows => rows[^1].Month == month ? rows[^1].Paid : 0);

    internal void ClosePlayer(int month, IEnumerable<IndustryHardwareProduct> products, double rate, Func<int, decimal, decimal> pay)
    {
        if (month <= LastMonth) return;
        if (rate > 0) foreach (var product in products.Where(p => p.Inventory > 0 && (p.LaunchMonth <= month || p.FirstSale != null)))
        {
            if (!Accounts.TryGetValue(product.Id, out var rows)) Accounts.Add(product.Id, rows = new());
            var row = PlayerRow(rows, product.Id, month);
            if (row.Exact is { } exact)
            {
                decimal fee = product.Inventory * WarehouseDecimal(rate);
                rows[^1] = (row with { Units = product.Inventory, Rate = rate }).WithExact(exact with
                    { Expense = fee, ClosingDue = exact.ClosingDue + fee });
            }
            else
            {
                double fee = product.Inventory * rate;
                rows[^1] = row with { Units = product.Inventory, Rate = rate, Expense = fee, ClosingDue = row.ClosingDue + fee };
            }
        }
        PayPlayerOutstanding(month, pay);
        LastMonth = month;
    }

    internal void PayPlayerOutstanding(int month, Func<int, decimal, decimal> pay)
    {
        foreach (var (sku, rows) in Accounts)
        {
            var prior = rows[^1];
            if (prior.Month > month) throw new InvalidOperationException($"Cannot pay a future warehouse invoice for SKU {sku}");
            decimal due = prior.Exact?.ClosingDue ?? WarehouseDecimal(prior.ClosingDue);
            if (due <= 0) continue;
            decimal paid = pay(sku, due);
            if (paid < 0 || paid > due) throw new InvalidOperationException($"Invalid warehouse payment for SKU {sku}");
            if (paid == 0) continue;
            var row = PlayerRow(rows, sku, month);
            // A same-month legacy invoice keeps its original accounting basis. Carry its saved debt forward exactly.
            rows[^1] = row.Exact is { } exact ? row.WithExact(exact with { Paid = exact.Paid + paid, ClosingDue = due - paid }) :
                row with { Paid = row.Paid + (double)paid, ClosingDue = (double)(due - paid) };
        }
    }

    private static IndustryWarehouseRow PlayerRow(List<IndustryWarehouseRow> rows, int sku, int month)
    {
        var previous = rows.LastOrDefault();
        if (previous?.Month == month) return previous;
        decimal balance = previous?.Exact?.ClosingDue ?? WarehouseDecimal(previous?.ClosingDue ?? 0);
        var row = new IndustryWarehouseRow(0, sku, month, 0, 0, 0, 0, 0, 0, 0)
            .WithExact(new(balance, 0, 0, 0, balance));
        rows.Add(row);
        return row;
    }

    private double B10Close(int month, int owner, IEnumerable<IndustryHardwareProduct> products, double rate,
        Func<IndustryWarehouseRow, int, decimal> pay)
    {
        if (month <= LastMonth) return 0;
        // Inventory counts received, completed units. InTransit, binned dies and invoiced dealer lots have other owners/stages.
        if (rate > 0) foreach (var p in products.Where(p => p.Inventory > 0 && (p.LaunchMonth <= month || p.FirstSale != null))) {
            if (!Accounts.TryGetValue(p.Id, out var rows)) Accounts.Add(p.Id, rows = new());
            double opening = rows.LastOrDefault()?.ClosingDue ?? 0;
            double fee = p.Inventory * rate;
            if (rows.Count > 0 && rows[^1].Month == month) {
                // A court receipt can settle an older debt before the final count of finished units.
                var row = rows[^1];
                rows[^1] = row.Exact is { } exact
                    ? (row with { Units = p.Inventory, Rate = rate }).WithExact(exact with
                        { Expense = p.Inventory * WarehouseDecimal(rate), ClosingDue = exact.ClosingDue + p.Inventory * WarehouseDecimal(rate) })
                    : row with { Units = p.Inventory, Rate = rate, Expense = fee, ClosingDue = opening + fee };
            } else {
                var row = new IndustryWarehouseRow(owner,p.Id,month,p.Inventory,rate,opening,fee,0,0,opening + fee);
                if (rows.LastOrDefault()?.Exact is { } previous) {
                    decimal exactFee = p.Inventory * WarehouseDecimal(rate);
                    row = row.WithExact(new(previous.ClosingDue, exactFee, 0, 0, previous.ClosingDue + exactFee));
                }
                rows.Add(row);
            }
        }
        double paid = B10PayOutstanding(month, pay);
        LastMonth = month;
        return paid;
    }

    private double B10PayOutstanding(int month, Func<IndustryWarehouseRow, int, decimal> pay)
    {
        double total = 0;
        foreach (var (sku, rows) in Accounts) {
            var row = rows[^1];
            if (row.ClosingDue <= 0) continue;
            decimal exactPayment = pay(row, sku);
            double paid = (double)exactPayment;
            if (exactPayment < 0 || (row.Exact is { } balance ? exactPayment > balance.ClosingDue : paid > row.ClosingDue))
                throw new InvalidOperationException($"Warehouse wallet {row.Owner}/{sku}: debited {paid} against {row.ClosingDue} due");
            if (paid == 0) continue;
            row = ForMonth(rows,month);
            rows[^1] = row.Exact is { } exact ? row.WithExact(exact with
                { Paid = exact.Paid + exactPayment, ClosingDue = exact.ClosingDue - exactPayment }) :
                row with { Paid = row.Paid + paid, ClosingDue = row.ClosingDue - paid };
            total += paid;
        }
        return total;
    }

    internal IndustryWarehouseBook TransferTo(int owner) => new() {
        LastMonth = LastMonth,
        Accounts = new(Accounts.ToDictionary(entry => entry.Key, entry => entry.Value.Select(row => row with { Owner = owner }).ToList()))
    };

    internal void SettleAcquisitionDue(int month)
    {
        foreach (var rows in Accounts.Values.Where(rows => rows[^1].ClosingDue > 0)) {
            var row = ForMonth(rows, month);
            rows[^1] = row.Exact is { } exact ? row.WithExact(exact with { Paid = exact.Paid + exact.ClosingDue, ClosingDue = 0 }) :
                row with { Paid = row.Paid + row.ClosingDue, ClosingDue = 0 };
        }
    }

    internal double WriteOff(int month)
    {
        double total = 0;
        foreach (var rows in Accounts.Values.Where(rows => rows[^1].ClosingDue > 0)) {
            var r = ForMonth(rows,month);
            total += r.ClosingDue;
            rows[^1] = r.Exact is { } exact ? r.WithExact(exact with { WrittenOff = exact.WrittenOff + exact.ClosingDue, ClosingDue = 0 }) :
                r with { WrittenOff = r.WrittenOff + r.ClosingDue, ClosingDue = 0 };
        }
        return total;
    }

    private static IndustryWarehouseRow ForMonth(List<IndustryWarehouseRow> rows, int month)
    {
        var r = rows[^1];
        if (r.Month != month)
        {
            var next = new IndustryWarehouseRow(r.Owner, r.Sku, month, 0, 0, r.ClosingDue, 0, 0, 0, r.ClosingDue);
            rows.Add(r.Exact is { } exact ? next.WithExact(new(exact.ClosingDue, 0, 0, 0, exact.ClosingDue)) : next);
        }
        return rows[^1];
    }

    internal void Validate(int owner, int month)
    {
        // Beyond the opening month, advance empty legacy books to the last observed month.
        if (month > 0 && LastMonth == -1 && Accounts?.Count == 0) LastMonth = month;
        if (LastMonth < -1 || LastMonth > month || Accounts == null || Accounts.Count > 0 && owner < 0) throw new JsonException($"Warehouse[{owner}]: invalid close");
        foreach (var (sku,rows) in Accounts) {
            if (sku < 1 || rows == null || rows.Count == 0) throw new JsonException($"Warehouse[{owner}]: invalid SKU {sku}");
            int prev = 0;
            double due = 0;
            decimal? exactDue = null;
            foreach (var r in rows) {
                if (r == null || r.Month <= prev || r.Month > month || r.Expense > 0 && r.Month > LastMonth || r.Owner != owner || r.Sku != sku || r.Units < 0 ||
                    !double.IsFinite(r.Rate) || r.Rate < 0 || r.Paid < 0 || r.WrittenOff < 0 ||
                    r.ClosingDue < 0 || !double.IsFinite(r.Expense + r.ClosingDue + r.Paid + r.WrittenOff) ||
                    (r.Exact is { } exact ? !ValidPreciseWarehouseRow(r, exact, exactDue, due) :
                        r.Expense != r.Units*r.Rate || r.OpeningDue != due ||
                        Math.Abs((due+r.Expense-r.Paid-r.WrittenOff)-r.ClosingDue) > 1e-10*Math.Max(1,due+r.Expense)))
                    throw new JsonException($"Warehouse[{owner}].SKU[{sku}]: inconsistent invoice at month {r?.Month}");
                prev = r.Month;
                due = r.ClosingDue;
                exactDue = r.Exact?.ClosingDue;
            }
        }
    }

    private static bool ValidPreciseWarehouseRow(IndustryWarehouseRow row, IndustryWarehouseAmounts amounts, decimal? previous, double legacyDue)
    {
        try
        {
            return amounts.OpeningDue == (previous ?? WarehouseDecimal(legacyDue)) &&
                amounts.Expense == row.Units * WarehouseDecimal(row.Rate) &&
                amounts.Paid >= 0 && amounts.WrittenOff >= 0 && amounts.ClosingDue >= 0 &&
                amounts.OpeningDue + amounts.Expense - amounts.Paid - amounts.WrittenOff == amounts.ClosingDue &&
                row.OpeningDue == (double)amounts.OpeningDue && row.Expense == (double)amounts.Expense &&
                row.Paid == (double)amounts.Paid && row.WrittenOff == (double)amounts.WrittenOff && row.ClosingDue == (double)amounts.ClosingDue;
        }
        catch (OverflowException) { return false; }
    }
}

public partial class GameManager
{
    private const string StorageRateKey = "finishedGoodsStoragePerUnitMonth";
    private static double StorageRate => HardwareEngineeringBalance.OptionalRate(StorageRateKey) ?? 0;
    internal static string WarehouseSource(int owner,int sku) => $"warehouse/{owner}/{sku}";
    private static void ValidateWarehouses(IndustryCampaignData state)
    {
        (state.Warehouse ?? throw new JsonException("Null player warehouse")).Validate(0,state.LastMonth);
        foreach (var f in state.Rivals.Firms.Where(f => f.Manufacturing != null)) {
            var book = f.Manufacturing.Warehouse ?? throw new JsonException($"Null warehouse: {f.Name}");
            string key = state.Replay?.StudioKeys.GetValueOrDefault(f.Name) ?? f.Name;
            int owner = state.CompanyRegister.Find(key);
            book.Validate(owner,state.LastMonth);
        }
    }
    private void ClosePlayerWarehouse()
    {
        Industry.Warehouse.ClosePlayer(GameMonth, Hardware.Products, StorageRate,
            (sku, due) => PayPlayerWarehouse(sku, due, court: false));
    }
    private void CloseRivalWarehouses()
    {
        foreach (var f in MarketRivals.Firms) {
            if (f.Manufacturing is not {} book || RivalStudio(f.Name) is not {} s) continue;
            int owner = CompetitorCompanyId(f.Name);
            if (owner < 1) throw new InvalidOperationException($"Warehouse: unknown owner {f.Name}");
            if (GameMonth <= book.Warehouse.LastMonth) continue;
            double paid = book.Warehouse.B10CloseStudio(GameMonth, owner, book.Models, StorageRate, s);
            double delta = -paid;
            if ((book.QuarterCloseMonth ?? book.MarketMonth) == GameMonth) book.ClosedCash += delta;
            else book.QuarterCash += delta;
            // The quarterly filing is sealed until its disclosure date. Finalize it with the same closing
            // factory count and payable, including any clearance sale completed at court this month.
            var filings = Intel.Find(owner)?.Filings;
            if (filings?.LastOrDefault() is {} filing && filing.Month == GameMonth &&
                (book.Warehouse.Expense(GameMonth,GameMonth) > 0 || book.Warehouse.CashPaid(GameMonth) > 0))
                filings[^1] = RivalFinancialFiling(owner, s, f) with {
                    Sales = filing.Sales,
                    PatentRevenue = EconomicHistory.PatentRevenue(CompetitorAI.IndustryStudioId(s), GameMonth, IntelConfig.Value.QuarterMonths)
                };
        }
    }
}
