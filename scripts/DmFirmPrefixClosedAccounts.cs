using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;

public sealed record DmFirmClosedRow(int Company, string Group, long? Revenue, long? Profit, long? Cash);
public sealed record DmFirmClosedTotals(string Group, int Companies, long Revenue, long PositiveProfit, long Loss,
    long NetCash, int RevenueKnown, int ProfitKnown, int CashKnown);
public sealed record DmFirmClosedMonth(DmFirmClosedRow[] Rows, DmFirmClosedTotals[] Groups);

public sealed partial class DmFirmPrefixState
{
    private const string ClosedTemplate = "closed-company-observation";
    private static readonly DmFirmPrefixVector UnitMultiplier = new(1, 1, 1);
    public SortedDictionary<int, DmFirmClosedMonth> ClosedAccounts { get; set; } = new();
    private readonly ConditionalWeakTable<StudioCashBook, CashCursor> _cashCursors = new();
    private sealed class CashCursor
    {
        internal int Index;
        internal int Through;
        internal StudioWallet Wallet;
        internal decimal? Change;
    }

    internal void ClearCashCursorsAfterRollback() => _cashCursors.Clear();

    internal decimal? ClosedCash(StudioCashBook book, int month)
    {
        // The first journal month may begin partway through the accounting period.
        if (book == null || book.Month >= month) return null;
        var cursor = _cashCursors.GetValue(book, b => new CashCursor
            { Through = b.Month - 1, Wallet = new StudioWallet(b.Opening, b.OpeningRemainder) });
        if (cursor.Through == month) return cursor.Change;
        if (cursor.Through > month) throw new InvalidOperationException("AI cash observation moved backward");
        AdvanceBefore(month);
        var opening = cursor.Wallet;
        AdvanceBefore((long)month + 1);
        cursor.Through = month;
        return cursor.Change = cursor.Wallet.ChangeFrom(opening);

        void AdvanceBefore(long limit)
        {
            while (cursor.Index < book.Vouchers.Count && book.Vouchers[cursor.Index].Month < limit)
            {
                var voucher = book.Vouchers[cursor.Index++];
                cursor.Wallet = cursor.Wallet.Post(voucher.Amount, voucher.Round, voucher.ExactAmount);
            }
        }
    }

    internal void RecordClosedMonth(int month, DmFirmClosedRow[] rows)
    {
        if (ClosedAccounts.TryGetValue(month, out var prior))
        {
            if (!prior.Rows.SequenceEqual(rows)) throw new InvalidOperationException("Closed company accounts changed after recording");
            return;
        }
        var totals = ClosedTotals(rows);
        foreach (var row in rows)
        {
            string stream = ClosedStream(row);
            int from = month - 1;
            if (Positions.TryGetValue(stream, out var opening) && opening.Boundary < from)
                TryClose(stream, new("unobserved", opening.Boundary, default), opening.Boundary, from, UnitMultiplier, out _);
            // This is an observation of an already sealed ledger. Unknown fields are excluded
            // from the projection and are carried as null in the coverage rows.
            TryClose(stream, new(row.Group, from, ClosedRate(row)), from, month, UnitMultiplier, out _);
        }
        ClosedAccounts.Add(month, new(rows, totals));
    }

    private static string ClosedStream(DmFirmClosedRow row) => StreamId(row.Company, "SIM", ClosedTemplate);

    private static DmFirmPrefixVector ClosedRate(DmFirmClosedRow row) => new(
        checked((row.Revenue ?? 0) * Denominator), checked((row.Profit ?? 0) * Denominator),
        checked((row.Cash ?? 0) * Denominator));

    private sealed class ClosedAccumulator
    {
        internal int Companies, RevenueKnown, ProfitKnown, CashKnown;
        internal long Revenue, PositiveProfit, Loss, NetCash;
    }

    private static DmFirmClosedTotals[] ClosedTotals(DmFirmClosedRow[] rows)
    {
#if DEBUG
        bool verify = SteamManager.QaIsolationActive && Environment.GetEnvironmentVariable("GDT_VERIFY_CLOSED") == "1";
        long start = verify ? GC.GetAllocatedBytesForCurrentThread() : 0;
#endif
        var groups = new Dictionary<string, ClosedAccumulator>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (!groups.TryGetValue(row.Group, out var sum)) groups.Add(row.Group, sum = new());
            checked
            {
                sum.Companies++;
                if (row.Revenue is long revenue) { sum.RevenueKnown++; sum.Revenue += revenue; }
                if (row.Cash is long cash) { sum.CashKnown++; sum.NetCash += cash; }
                if (row.Profit is long profit)
                {
                    sum.ProfitKnown++;
                    if (profit >= 0) sum.PositiveProfit += profit;
                    else sum.Loss += -profit;
                }
            }
        }
        var totals = new DmFirmClosedTotals[groups.Count];
        int index = 0;
        foreach (var (key, s) in groups)
            totals[index++] = new(key, s.Companies, s.Revenue, s.PositiveProfit, s.Loss, s.NetCash,
                s.RevenueKnown, s.ProfitKnown, s.CashKnown);
        Array.Sort(totals, static (a, b) => StringComparer.Ordinal.Compare(a.Group, b.Group));
#if DEBUG
        if (verify)
        {
            long split = GC.GetAllocatedBytesForCurrentThread();
            if (!totals.SequenceEqual(ReferenceClosedTotals(rows))) throw new JsonException("Closed totals mismatch");
            Godot.GD.Print($"TOTALS PASS rows={rows.Length} groups={groups.Count} bytes={split-start} old={GC.GetAllocatedBytesForCurrentThread()-split}");
        }
#endif
        return totals;
    }

#if DEBUG
    private static DmFirmClosedTotals[] ReferenceClosedTotals(DmFirmClosedRow[] rows) => rows
        .GroupBy(row => row.Group, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal)
        .Select(group => new DmFirmClosedTotals(group.Key, group.Count(), group.Sum(row => row.Revenue ?? 0),
            group.Sum(row => Math.Max(0, row.Profit ?? 0)), group.Sum(row => checked(-Math.Min(0, row.Profit ?? 0))),
            group.Sum(row => row.Cash ?? 0), group.Count(row => row.Revenue.HasValue), group.Count(row => row.Profit.HasValue),
            group.Count(row => row.Cash.HasValue))).ToArray();
#endif

    private DmFirmPrefixReceipt FindClosedReceipt(DmFirmClosedRow row, int month)
    {
        // Both keys are transient during reconciliation. Keep the persisted format unchanged.
        Span<char> stream = stackalloc char[64];
        Span<char> key = stackalloc char[112];
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (Receipts.TryGetAlternateLookup<ReadOnlySpan<char>>(out var lookup) &&
            stream.TryWrite(culture, $"{row.Company}/3:SIM/{ClosedTemplate}", out int n) &&
            key.TryWrite(culture, $"{n}:{stream[..n]}/{month - 1}/{month}", out int length))
            return lookup.TryGetValue(key[..length], out var receipt) ? receipt : null;
        return FindReceipt(ClosedStream(row), month - 1, month);
    }

    private void ValidateClosedMonth(int month)
    {
        if (!ClosedAccounts.TryGetValue(month, out var book)) return;
        if (book?.Rows == null || book.Groups == null)
            throw new JsonException("Invalid closed firm accounts");
        int previous = -1;
        foreach (var row in book.Rows)
        {
            if (row == null || row.Company <= previous || string.IsNullOrWhiteSpace(row.Group))
                throw new JsonException("Invalid closed firm accounts");
            previous = row.Company;
            var receipt = FindClosedReceipt(row, month);
            if (receipt?.Curve is not { } curve || curve.Version != row.Group || curve.Origin != month - 1 ||
                curve.MonthlyRate != ClosedRate(row) ||
                receipt.Multiplier != UnitMultiplier || receipt.Amount != new DmFirmPrefixVector(
                    row.Revenue ?? 0, row.Profit ?? 0, row.Cash ?? 0))
                throw new JsonException("Closed firm accounts do not reconcile to their projection receipt");
        }
        if (!book.Groups.SequenceEqual(ClosedTotals(book.Rows)))
            throw new JsonException("Invalid closed firm accounts");
#if DEBUG
        if (Environment.GetEnvironmentVariable("GDT_VERIFY_CLOSED") == "1") {
            long start = GC.GetAllocatedBytesForCurrentThread();
            if (!book.Rows.Select(row => row.Company).SequenceEqual(book.Rows.Select(row => row.Company).Distinct().OrderBy(id => id)))
                throw new JsonException("Closed account ordering mismatch");
            foreach (var row in book.Rows)
                if (FindReceipt(ClosedStream(row), month - 1, month).Curve != new DmFirmPrefixCurve(row.Group, month - 1, ClosedRate(row)))
                    throw new JsonException("Closed account curve mismatch");
            Godot.GD.Print($"CLOSED CHECK month={month} rows={book.Rows.Length} referenceBytes={GC.GetAllocatedBytesForCurrentThread()-start}");
        }
#endif
    }

    internal void ValidateClosedHistory(int effectiveMonth, int committedMonth)
    {
        if (ClosedAccounts == null || ClosedAccounts.Keys.Any(month => month < effectiveMonth || month > committedMonth))
            throw new JsonException("Invalid closed firm account watermark");
        foreach (int month in ClosedAccounts.Keys) ValidateClosedMonth(month);
    }
}

public partial class GameManager
{
    private static readonly ConditionalWeakTable<DmFirmUnitsState, Dictionary<int, string>> DmFirmGroupKeys = new();

    private static string DmFirmAccountingGroup(DmFirmUnitsState units, int company)
    {
        var keys = DmFirmGroupKeys.GetValue(units, frozen =>
        {
            var byId = new Dictionary<int, string>();
            foreach (var unit in frozen.Units)
            {
                var key = unit.Key;
                string group = FormattableString.Invariant($"unit/{key.Economy}/{(int)key.Industry}/{key.SizeBand}/{key.TechnologyBand}/{key.Currency}/{unit.Ordinal}");
                foreach (int member in unit.Members) byId.Add(member, group);
            }
            return byId;
        });
        return keys.TryGetValue(company, out var membership) ? membership : FormattableString.Invariant($"company/{company}");
    }

    private void RecordDmFirmClosedAccounts(int month)
    {
        if (DynamicMarket?.Enterprise is not { } enterprise || enterprise.OpenMonth != month) return;
        var studios = new Dictionary<int, AIStudio>();
        foreach (var studio in _competitor.Studios)
        {
            int id = Industry.CompanyRegister.Find(IndustryReplay.StudioKey(studio.Name));
            if (id > 0) studios.TryAdd(id, studio);
        }
        var units = enterprise.Units;
        var companies = units.Units.SelectMany(unit => unit.Members).Concat(units.Independent.Select(row => row.CompanyId))
            .Append(0).Distinct().OrderBy(id => id);
        var player = Kernel.Finance.Statements.LastOrDefault(statement => statement.Month == month);
        var rows = new List<DmFirmClosedRow>();
        foreach (int id in companies)
        {
            string group = DmFirmAccountingGroup(units, id);
            if (id == 0)
            {
                // Post-close workouts already target the next finance journal. The wallet
                // and cashbook display-month labels can include those transfers today.
                rows.Add(new(id, group, ToMinor(player?.Income), ToMinor(player?.Profit),
                    ToMinor(player == null ? null : player.Receipts - player.Payments)));
                continue;
            }
            var studio = studios.GetValueOrDefault(id);
            var account = studio?.FinanceBook?.Months.LastOrDefault(row => row.Month == month);
            decimal? cash = enterprise.Prefix.ClosedCash(studio?.CashCompany?.CashBook, month);
            rows.Add(new(id, group, ToMinor(account?.Income),
                ToMinor(account == null ? null : account.Income - account.StatementCost - (double)account.IncomeTax),
                cash.HasValue ? checked((long)decimal.Round(cash.Value * 100m, 0, MidpointRounding.ToEven)) : null));
        }
        enterprise.Prefix.RecordClosedMonth(month, rows.ToArray());
    }

    private static long? ToMinor(double? value) => value.HasValue
        ? checked((long)decimal.Round((decimal)value.Value * 100m, 0, MidpointRounding.ToEven)) : null;
}
