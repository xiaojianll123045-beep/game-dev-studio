using System;
using System.Linq;
using System.Collections.Generic;

internal sealed class ExchangeLoan { public int Shares; public long Collateral; public bool Liquidating; }
internal sealed partial class ExchangeModel
{
    internal long Interest => Up(S.InterestUnits, 10000);
    internal long Debt => S.Principal + Interest;
    internal long LongValue => S.Long.Sum(p => Gross(p.Value.Shares, Mark(p.Key)));
    internal long Assets => S.MarginCash + LongValue;
    private void PayDebt(long payment)
    {
        long interest = Math.Min(Interest, payment);
        S.InterestUnits = Math.Max(0, S.InterestUnits - interest * 10000);
        S.Principal -= payment - interest;
    }
    private void MarginProceeds(long net)
    {
        long paid = Math.Min(net, Debt); PayDebt(paid); S.MarginCash += net - paid;
    }
    internal ExchangeText Fund(long amount, bool deposit)
    {
        if (amount <= 0 || amount > 1_000_000_000 || (deposit && S.MarginCash > 1_000_000_000 - amount)) return new("转账金额无效。", "Invalid transfer amount.");
        if (deposit)
        {
            if (!Wallet.Spend(amount)) return ErrorCash;
            S.MarginCash += amount;
        }
        else
        {
            if (Debt != 0 || S.MarginCash < amount) return new("转出须清偿全部负债且余额充足。", "Clear all debt and check available cash before withdrawing.");
            S.MarginCash -= amount; Wallet.Credit(amount);
        }
        Reassess(); Log($"融资账户{(deposit ? "转入" : "转出")} ¥{amount}", $"Margin {(deposit ? "deposit" : "withdrawal")} ¥{amount}");
        return Done;
    }
    internal ExchangeText Repay(long amount)
    {
        if (amount <= 0 || amount > Math.Min(Debt, S.MarginCash)) return new("还款超出负债或账户余额。", "Amount exceeds debt or margin cash.");
        S.MarginCash -= amount; PayDebt(amount); Reassess();
        Log($"融资还款 ¥{amount}", $"Margin repayment ¥{amount}"); return Done;
    }
    internal ExchangeText MarginTrade(int id, bool buy, int qty, int leverage = 200)
    {
        if (!Open || !Tradable(id)) return ErrorSession;
        if (!ValidSize(qty)) return ErrorSize;
        var h = S.Long.GetValueOrDefault(id);
        if (!buy && qty > (h?.Shares ?? 0) - (h?.Today ?? 0)) return ErrorHold;
        var fills = Preview(id, buy, qty); if (fills.Sum(l => l.Shares) != qty) return ErrorBook;
        long gross = FillGross(fills), fee = Fee(buy, gross);
        if (buy)
        {
            if (S.CallDay > 0 || leverage is not (100 or 150 or 200)) return new("追保中或杠杆档位无效。", "Margin call active or invalid leverage.");
            long own = Up(gross * 100, leverage) + fee, borrowed = gross + fee - own;
            long value = Gross(qty, Mark(id)), total = LongValue + value;
            if (own > S.MarginCash || (S.MarginCash - own + total) < 2 * (Debt + borrowed)) return new("融资现金不足或初始担保比例低于 200%。", "Insufficient margin cash or initial coverage below 200%.");
            if (total > 1_000_000 || Gross((h?.Shares ?? 0) + qty, Mark(id)) > 500_000 || S.Principal + borrowed > 500_000 || (h?.Shares ?? 0) + qty > 50_000 || (h == null && S.Long.Count >= 48)) return new("超过融资风险上限。", "Margin exposure limit exceeded.");
            S.MarginCash -= own; S.Principal += borrowed; AddPosition(S.Long, id, qty, gross + fee);
        }
        else
        {
            RemovePosition(S.Long, id, qty); MarginProceeds(NetSale(gross));
        }
        Consume(id, buy, qty); Reassess();
        Log($"融资{(buy ? "买入" : "卖出")} {Stocks[id].Code} ×{qty} · ¥{gross} + 费用 ¥{fee}", $"Margin {(buy ? "buy" : "sale")} {Stocks[id].Code} ×{qty} · gross ¥{gross}, fee ¥{fee}");
        return Done;
    }
    private void Reassess()
    {
        if (Debt == 0 || Assets * 100 >= Debt * 150) { S.CallDay = 0; return; }
        if (S.CallDay > 0) return;
        S.CallDay = Day; Log("担保比例跌破 150%，下个交易日可能强平。", "Coverage below 150%. Liquidation may start next session.");
    }
    private static int CodeHash(int id) { int h = 0; foreach (char c in Stocks[id].Code) h = unchecked(31 * h + c); return h & int.MaxValue; }
    internal static int BorrowRate(int id) => 600 + 50 * (CodeHash(id) % 13);
    internal static int BorrowPool(int id) => (100 + CodeHash(id) % 301) * Lot;
    internal ExchangeText ShortTrade(int id, bool cover, int qty, int limit)
    {
        if (!Open || !Tradable(id)) return ErrorSession;
        if (!ValidSize(qty)) return ErrorSize;
        if (limit < 0 || limit > MaxPrice) return new("价格无效。", "Invalid price.");
        var loan = S.Shorts.GetValueOrDefault(id);
        if (cover && qty > (loan?.Shares ?? 0)) return new("还券股数超过借券持仓。", "Cover exceeds borrowed shares.");
        if (!cover && (S.ShortDebt > 0 || loan?.Liquidating == true || qty + (loan?.Shares ?? 0) > BorrowPool(id) || (loan == null && S.Shorts.Count >= 32)))
            return new("欠款、强平或券源上限阻止借券。", "Borrow blocked by arrears, liquidation, or stock-loan availability.");
        var fills = Preview(id, cover, qty, limit); int n = fills.Sum(l => l.Shares);
        if (n == 0) return ErrorBook;
        long gross = FillGross(fills);
        if (!cover)
        {
            long margin = Up(gross, 2);
            if (!Wallet.Spend(margin)) return ErrorCash;
            if (loan == null) S.Shorts[id] = loan = new();
            loan.Collateral += margin + NetSale(gross); loan.Shares += n;
            Log($"融券 {Stocks[id].Code} ×{n} · 缴存 ¥{margin}", $"Short {Stocks[id].Code} ×{n} · posted ¥{margin}");
        }
        else
        {
            long cost = gross + Fee(true, gross);
            if (cost - loan.Collateral * n / loan.Shares > Wallet.Available) return ErrorCash;
            CloseShort(id, n, cost, "买券归还", "Cover");
        }
        Consume(id, cover, n);
        return new($"成交 {n}/{qty} 股。", $"Executed {n}/{qty} shares.");
    }
    private long Collect(long due)
    {
        long paid = Math.Min(due, Wallet.Available);
        return paid > 0 && Wallet.Spend(paid) ? paid : 0;
    }
    private void CloseShort(int id, int qty, long cost, string zh, string en)
    {
        var loan = S.Shorts[id]; long released = loan.Collateral * qty / loan.Shares;
        loan.Shares -= qty; loan.Collateral -= released;
        if (loan.Shares == 0) S.Shorts.Remove(id);
        if (released >= cost) { if (released > cost) Wallet.Credit(released - cost); }
        else S.ShortDebt += cost - released - Collect(cost - released);
        Log($"{zh} {Stocks[id].Code} ×{qty} · 成本 ¥{cost}，解冻 ¥{released}", $"{en} {Stocks[id].Code} ×{qty} · cost ¥{cost}, released ¥{released}");
    }
    private void ChargeShort(int id, long fee, string zh, string en)
    {
        if (fee <= 0) return;
        var loan = S.Shorts[id]; long missing = fee - Collect(fee), held = Math.Min(loan.Collateral, missing);
        loan.Collateral -= held; S.ShortDebt += missing - held;
        Log($"{Stocks[id].Code} {zh} ¥{fee}", $"{Stocks[id].Code} {en} ¥{fee}");
    }
    private void AccrueRisk()
    {
        S.InterestUnits += S.Principal * 3;
        foreach (var p in S.Shorts) ChargeShort(p.Key, Up(Gross(p.Value.Shares, S.Bars[p.Key].Close) * BorrowRate(p.Key), 3_650_000), "借券费", "borrow fee");
        S.ShortDebt -= Collect(S.ShortDebt);
    }
    private void CheckRisk()
    {
        Reassess();
        if (!Open) return;
        foreach (var id in S.Long.Keys.OrderBy(id => id).ToArray())
        {
            if (S.CallDay == 0 || S.CallDay >= Day) break;
            var h = S.Long[id];
            var fills = Preview(id, false, Math.Min(MaxOrder, h.Shares - h.Today));
            int n = fills.Sum(l => l.Shares); if (n == 0) continue;
            Consume(id, false, n); RemovePosition(S.Long, id, n); MarginProceeds(NetSale(FillGross(fills))); Reassess();
            Log($"融资强平 {Stocks[id].Code} ×{n}", $"Margin liquidation {Stocks[id].Code} ×{n}");
        }
        foreach (var (id, loan) in S.Shorts.OrderBy(p => p.Key).ToArray())
        {
            long value = Gross(loan.Shares, Mark(id));
            if (loan.Collateral * 100 < value * 130) loan.Liquidating = true;
            if (!loan.Liquidating) continue;
            var fills = Preview(id, true, Math.Min(MaxOrder, loan.Shares)); int n = fills.Sum(l => l.Shares);
            if (n == 0) continue;
            long gross = FillGross(fills); Consume(id, true, n); CloseShort(id, n, gross + Fee(true, gross), "融券强平", "Forced cover");
        }
    }
}


