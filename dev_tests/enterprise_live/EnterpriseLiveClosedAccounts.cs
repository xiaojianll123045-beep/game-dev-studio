#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class GameManager
{
    private const string EnterpriseQaRevenueSource = "qa-closed-earned-revenue";
    private const string EnterpriseQaExpenseSource = "qa-closed-operating-expense";
    private const decimal EnterpriseQaRevenue = 4_000_000m;
    private const decimal EnterpriseQaExpense = 750_000m;

    private void EnterpriseQaPostClosedFixture(int[] pair)
    {
        // Post isolated QA accounting facts through the normal company voucher path.
        // Production still owns payroll, tax, statements, cash reconciliation and enterprise publication.
        var earner = RivalStudio(PopulationById(pair[0]).Name);
        var spender = RivalStudio(PopulationById(pair[1]).Name);
        earner.OpenOperatingBooks(GameMonth);
        spender.OpenOperatingBooks(GameMonth);
        var earningPeriod = earner.FinanceBook.Months.Single(row => row.Month == GameMonth);
        var spendingPeriod = spender.FinanceBook.Months.Single(row => row.Month == GameMonth);
        double incomeBefore = earningPeriod.Income;
        double costBefore = spendingPeriod.Cost;
        earner.PostCash((double)EnterpriseQaRevenue, StudioCashKind.Contract, EnterpriseQaRevenueSource, exact: EnterpriseQaRevenue);
        spender.PostCash(-(double)EnterpriseQaExpense, StudioCashKind.Expense, EnterpriseQaExpenseSource, exact: -EnterpriseQaExpense);
        EnterpriseLiveProbe.Check(earningPeriod.Income == incomeBefore + (double)EnterpriseQaRevenue &&
            spendingPeriod.Cost == costBefore + (double)EnterpriseQaExpense,
            "each controlled voucher reaches its own operating statement once");
    }

    internal void EnterpriseQaVerifyClosedSave(string path)
    {
        using var saved = SaveFileIO.Read(path);
        var month = saved.RootElement.GetProperty("industryCampaign").GetProperty("Kernel").GetProperty("DynamicMarket")
            .GetProperty("Enterprise").GetProperty("Prefix").GetProperty("ClosedAccounts").GetProperty("1");
        var actual = month.Deserialize<DmFirmClosedMonth>();
        var expected = DynamicMarket.Enterprise.Prefix.ClosedAccounts[1];
        EnterpriseLiveProbe.Check(actual != null && actual.Rows.SequenceEqual(expected.Rows) && actual.Groups.SequenceEqual(expected.Groups),
            "M1 persists exact closed account rows and group totals");
    }

    private void EnterpriseQaVerifyClosedAccounts(DmFirmUnitsState frozen, int[] pair)
    {
        int month = GameMonth;
        var prefix = DynamicMarket.Enterprise.Prefix;
        EnterpriseLiveProbe.Check(prefix.ClosedAccounts.TryGetValue(month, out var published),
            $"M{month} exposes committed enterprise closed accounts");
        var groups = new Dictionary<int, string>();
        foreach (var unit in frozen.Units)
        {
            var key = unit.Key;
            string name = FormattableString.Invariant($"unit/{key.Economy}/{(int)key.Industry}/{key.SizeBand}/{key.TechnologyBand}/{key.Currency}/{unit.Ordinal}");
            foreach (int id in unit.Members) groups.Add(id, name);
        }
        var roster = groups.Keys.Concat(frozen.Independent.Select(row => row.CompanyId)).Distinct().Order().ToArray();
        EnterpriseLiveProbe.Check(published.Rows.Select(row => row.Company).SequenceEqual(roster),
            $"M{month} published company accounts cover each frozen member once");
        var studios = _competitor.Studios.Where(studio => CompetitorCompanyId(studio.Name) > 0)
            .GroupBy(studio => CompetitorCompanyId(studio.Name)).ToDictionary(group => group.Key, group => group.First());
        var player = Kernel.Finance.Statements.SingleOrDefault(row => row.Month == month);
        EnterpriseLiveProbe.Check(player != null, $"M{month} has a sealed player statement");
        foreach (var row in published.Rows)
        {
            int id = row.Company;
            string group = groups.GetValueOrDefault(id) ?? FormattableString.Invariant($"company/{id}");
            DmFirmClosedRow expected;
            if (id == 0)
                expected = new(id, group, Minor(player.Income), Minor(player.Profit), Minor(player.Receipts - player.Payments));
            else
            {
                var studio = studios.GetValueOrDefault(id);
                var statement = studio?.FinanceBook?.Months.SingleOrDefault(period => period.Month == month);
                var cash = EnterpriseQaReplayMonthCash(studio?.CashCompany?.CashBook, month);
                expected = new(id, group, statement == null ? null : Minor(statement.Income),
                    statement == null ? null : Minor(statement.Income - statement.StatementCost - (double)statement.IncomeTax), cash);
            }
            EnterpriseLiveProbe.Check(row == expected, $"M{month} company {id} closed statement / cash journal mismatch expected={expected} actual={row}");
        }

        var totals = new List<DmFirmClosedTotals>();
        foreach (var cohort in published.Rows.GroupBy(row => row.Group).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var incomes = cohort.Where(row => row.Revenue.HasValue).Select(row => row.Revenue.Value).ToArray();
            var profits = cohort.Where(row => row.Profit.HasValue).Select(row => row.Profit.Value).ToArray();
            var cash = cohort.Where(row => row.Cash.HasValue).Select(row => row.Cash.Value).ToArray();
            totals.Add(new(cohort.Key, cohort.Count(), incomes.Sum(), profits.Where(value => value > 0).Sum(),
                -profits.Where(value => value < 0).Sum(), cash.Sum(), incomes.Length, profits.Length, cash.Length));
        }
        EnterpriseLiveProbe.Check(totals.SequenceEqual(published.Groups),
            $"M{month} group sums preserve revenue, separate gains and losses, cash and source coverage");
        if (month == 1)
        {
            var winner = published.Rows.Single(row => row.Company == pair[0]);
            var loser = published.Rows.Single(row => row.Company == pair[1]);
            CheckFixtureVoucher(pair[0], EnterpriseQaRevenueSource, EnterpriseQaRevenue);
            CheckFixtureVoucher(pair[1], EnterpriseQaExpenseSource, -EnterpriseQaExpense);
            EnterpriseLiveProbe.Check(winner.Group == loser.Group && groups.GetValueOrDefault(pair[0]) == winner.Group &&
                winner.Revenue >= Minor((double)EnterpriseQaRevenue) && winner.Profit > 0 && loser.Profit < 0 &&
                winner.Cash > 0 && loser.Cash < 0,
                $"M1 shared group has actual positive and negative results: earner={winner}; spender={loser}");
            var combined = published.Groups.Single(row => row.Group == winner.Group);
            GD.Print($"ENTERPRISE_LIVE CLOSED FIXTURE {winner} {loser} {combined}");
        }
        GD.Print($"ENTERPRISE_LIVE CLOSED M{month} companies={published.Rows.Length} groups={published.Groups.Length} " +
            $"cash_known={published.Rows.Count(row => row.Cash.HasValue)} cash_unknown={published.Rows.Count(row => !row.Cash.HasValue)}");

        static long Minor(double value) => checked((long)decimal.Round((decimal)value * 100m, 0, MidpointRounding.ToEven));

        void CheckFixtureVoucher(int id, string source, decimal exact)
        {
            var matching = studios.Values.Where(studio => studio.CashCompany?.CashBook != null)
                .SelectMany(studio => studio.CashCompany.CashBook.Vouchers
                    .Where(voucher => voucher.Source == source).Select(voucher => (studio.CashCompany.Id, Voucher: voucher)))
                .ToArray();
            EnterpriseLiveProbe.Check(matching.Length == 1 && matching[0].Id == id &&
                matching[0].Voucher.Month == month && matching[0].Voucher.ExactAmount == exact,
                $"M{month} controlled source {source} belongs to company {id} and posts exactly once");
        }
    }

    private static long? EnterpriseQaReplayMonthCash(StudioCashBook book, int month)
    {
        if (book == null || book.Month >= month) return null;
        var cash = new StudioWallet(book.Opening, book.OpeningRemainder);
        foreach (var voucher in book.Vouchers.TakeWhile(row => row.Month < month))
            cash = cash.Post(voucher.Amount, voucher.Round, voucher.ExactAmount);
        var opening = cash;
        foreach (var voucher in book.Vouchers.Where(row => row.Month == month))
            cash = cash.Post(voucher.Amount, voucher.Round, voucher.ExactAmount);
        return checked((long)decimal.Round(cash.ChangeFrom(opening) * 100m, 0, MidpointRounding.ToEven));
    }
}
#endif
