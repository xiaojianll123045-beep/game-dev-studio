using System;
using System.Collections.Generic;
using System.Linq;

// A spot ticket quotes only the visible contra-side and reserves only its resting remainder.
internal sealed class ExchangeSpotQuote
{
    internal List<ExchangeLevel> Fills = new();
    internal int Filled, Resting;
    internal long Gross, Fee, Held, Debit;
    internal ExchangeText Error;
}
internal sealed partial class ExchangeModel
{
    internal int Sellable(int id) => S.Spot.TryGetValue(id, out var h) ? h.Shares - h.Today - S.Orders.Where(o => o.Issuer == id && !o.Buy).Sum(o => o.Remaining) : 0;
    internal static long Reserve(int remaining, int limit, long prior)
    {
        long gross = Gross(remaining, limit);
        return gross + Fee(true, prior + gross) - Fee(true, prior);
    }
    internal static long FillGross(IEnumerable<ExchangeLevel> fills) => fills.Sum(l => Gross(l.Shares, l.Price));
    private static ExchangeText ErrorLimit => new("限价超出今日涨跌停范围。", "Limit is outside today’s price band.");
    private bool ValidLimit(int id, int limit) => limit == 0 || limit >= S.Bars[id].Lower && limit <= S.Bars[id].Upper;
    internal ExchangeSpotQuote QuoteSpot(int id, bool buy, int qty, int limit)
    {
        var q = new ExchangeSpotQuote();
        if (!Open || !Tradable(id)) q.Error = ErrorSession;
        else if (!ValidSize(qty)) q.Error = ErrorSize;
        else if (!ValidLimit(id, limit)) q.Error = ErrorLimit;
        else if (!buy && qty > Sellable(id)) q.Error = ErrorHold;
        else if (buy && (S.Spot.GetValueOrDefault(id)?.Shares ?? 0) + S.Orders.Where(o => o.Buy && o.Issuer == id).Sum(o => o.Remaining) + qty > 5_000_000)
            q.Error = new("超过单只持仓上限。", "Position limit exceeded.");
        if (q.Error != default) return q;

        q.Fills = Preview(id, buy, qty, limit);
        q.Filled = q.Fills.Sum(l => l.Shares);
        q.Resting = limit == 0 ? 0 : qty - q.Filled;
        q.Gross = FillGross(q.Fills);
        q.Fee = Fee(buy, q.Gross);
        q.Held = buy ? Reserve(q.Resting, limit, q.Gross) : 0;
        q.Debit = buy ? q.Gross + q.Fee + q.Held : 0;
        if (limit == 0 && q.Filled == 0) q.Error = ErrorBook;
        else if (q.Resting > 0 && S.Orders.Count >= 64) q.Error = new("在途委托已满。", "Open order limit reached.");
        else if (q.Debit > Wallet.Available) q.Error = ErrorCash;
        return q;
    }
    internal static string AveragePrice(long gross, int filled) => filled == 0 ? "—" : $"¥{(decimal)gross / filled:N3}";
    private static string OrderReference(int id, long orderId) => $"{Stocks[id].Code} #{orderId}";
    internal ExchangeText Submit(int id, bool buy, int qty, int limit)
    {
        var q = QuoteSpot(id, buy, qty, limit);
        if (q.Error != default) return q.Error;
        if (q.Debit > 0)
        {
            string reasonKey = q switch {
                { Filled: 0 } => "cashbook.exchange.buy_hold",
                { Held: > 0 } => "cashbook.exchange.spot_buy_and_hold",
                _ => "cashbook.exchange.spot_buy"
            };
            if (!Wallet.Spend(q.Debit, reasonKey, OrderReference(id, S.NextId))) return ErrorCash;
        }
        var o = new ExchangeOrder { Id = S.NextId++, Issuer = id, Qty = qty, Remaining = qty, Buy = buy, Limit = limit, Escrow = q.Debit };
        foreach (var l in q.Fills) Settle(o, l, false);
        if (q.Resting > 0) S.Orders.Add(o);
        string zh = q.Filled == qty ? "全部成交" : limit == 0 ? "余量已撤销" : "余量挂单";
        string en = q.Filled == qty ? "filled" : limit == 0 ? "remainder cancelled" : "remainder resting";
        string heldZh = buy ? $"冻结 ¥{q.Held:N0}" : $"冻结 {q.Resting:N0} 股";
        string heldEn = buy ? $"¥{q.Held:N0} held" : $"{q.Resting:N0} shares held";
        string avg = AveragePrice(q.Gross, q.Filled);
        var receipt = new ExchangeText($"#{o.Id} {Stocks[id].Code} {(buy ? "买入" : "卖出")} · 成交 {q.Filled}/{qty} 股，{zh}。\n均价 {avg} · 费用 ¥{q.Fee:N0} · 现金{(buy ? "支出" : "入账")} ¥{(buy ? q.Debit : NetSale(q.Gross)):N0} · {heldZh}",
            $"#{o.Id} {Stocks[id].Code} {(buy ? "Buy" : "Sell")} · {q.Filled}/{qty} shares executed, {en}.\nAvg {avg} · fee ¥{q.Fee:N0} · cash {(buy ? "out" : "in")} ¥{(buy ? q.Debit : NetSale(q.Gross)):N0} · {heldEn}");
        Log(receipt.Zh, receipt.En);
        return receipt;
    }
    private static ExchangePosition AddPosition(Dictionary<int, ExchangePosition> holdings, int id, int shares, long cost)
    {
        if (!holdings.TryGetValue(id, out var h)) holdings[id] = h = new();
        h.Shares += shares; h.Today += shares; h.Cost += cost;
        return h;
    }
    private static long RemovePosition(Dictionary<int, ExchangePosition> holdings, int id, int shares)
    {
        var h = holdings[id]; long basis = h.Cost * shares / h.Shares;
        h.Cost -= basis; h.Shares -= shares;
        if (h.Shares == 0) holdings.Remove(id);
        return basis;
    }
    private void Settle(ExchangeOrder o, ExchangeLevel fill, bool auction)
    {
        long gross = Gross(fill.Shares, fill.Price), prior = o.FilledGross;
        o.FilledGross += gross; o.Remaining -= fill.Shares;
        long fee = Fee(o.Buy, o.FilledGross) - Fee(o.Buy, prior);
        RecordExecution(o.Issuer, o.Buy, fill, auction);
        if (o.Buy)
        {
            long cost = gross + fee;
            AddPosition(S.Spot, o.Issuer, fill.Shares, cost);
            o.Escrow -= cost;
            if (o.Limit > 0)
            {
                long keep = Reserve(o.Remaining, o.Limit, o.FilledGross);
                if (o.Escrow > keep)
                {
                    Wallet.Credit(o.Escrow - keep, "cashbook.exchange.buy_excess_refund", OrderReference(o.Issuer, o.Id));
                    o.Escrow = keep;
                }
            }
        }
        else
        {
            // Compute the change in cumulative net proceeds even for tiny gross values.
            long net = NetSale(o.FilledGross) - NetSale(prior);
            if (net > 0) Wallet.Credit(net, "cashbook.exchange.spot_sale", OrderReference(o.Issuer, o.Id));
            S.Realized += net - RemovePosition(S.Spot, o.Issuer, fill.Shares);
        }
        string clock = auction ? "08:00" : $"{_sessionHour:00}:00";
        string row = $"{clock} #{o.Id} {Stocks[o.Issuer].Code} {fill.Shares} × ¥{fill.Price / 100m:F2}";
        Log($"{(o.Buy ? "买" : "卖")} {row} · 费用 ¥{fee}", $"{(o.Buy ? "Buy" : "Sell")} {row} · fee ¥{fee}");
    }
    private static long NetSale(long gross) => Math.Max(0, gross - Fee(false, gross));
    internal ExchangeText Cancel(long id, bool delisting = false)
    {
        var o = S.Orders.Find(x => x.Id == id);
        if (o == null) return new("委托已完成或已撤销。", "Order already filled or cancelled.");
        S.Orders.Remove(o);
        if (o.Escrow > 0) Wallet.Credit(o.Escrow, delisting ? "cashbook.exchange.delist_cancel_refund" : "cashbook.exchange.cancel_refund",
            OrderReference(o.Issuer, o.Id));
        string held = o.Buy ? $"¥{o.Escrow:N0}" : $"{o.Remaining:N0}";
        var receipt = new ExchangeText($"#{id} 已撤销余单 {o.Remaining:N0} 股，解冻 {held}{(o.Buy ? "" : " 股")}。",
            $"#{id} cancelled {o.Remaining:N0} remaining shares. Released {held}{(o.Buy ? "" : " shares")}.");
        Log(receipt.Zh, receipt.En);
        return receipt;
    }
    private static bool Cross(bool buy, int limit, int price) => buy ? limit >= price : limit <= price;
    private void MatchPending()
    {
        if (!Open) return;
        foreach (var group in S.Orders.GroupBy(o => o.Issuer).ToArray())
        {
            if (!Tradable(group.Key)) continue;
            var queue = group.OrderBy(o => !o.Buy).ThenBy(o => o.Buy ? -o.Limit : o.Limit).ThenBy(o => o.Id).ToArray();
            MatchAuction(group.Key, queue);
            // A business-day tick publishes a full session in order. The book exposed
            // to new tickets is the unconsumed 15:00 book. It survives save/load.
            for (int hour = FirstHour; hour <= LastHour; hour++)
            {
                _sessionHour = hour;
                S.Bars[group.Key].AsksUsed = S.Bars[group.Key].BidsUsed = 0;
                foreach (var o in queue.Where(o => o.Remaining > 0))
                {
                    foreach (var fill in Preview(o.Issuer, o.Buy, o.Remaining, o.Limit)) Settle(o, fill, false);
                    if (o.Remaining == 0) S.Orders.Remove(o);
                }
            }
            S.Orders.RemoveAll(o => o.Remaining == 0); // Fully allocated in the opening auction.
        }
    }
    // Opening pool and continuous book are separate sessions. Only simulated participants may be counterparties.
    private void MatchAuction(int id, ExchangeOrder[] orders)
    {
        var b = S.Bars[id]; var bids = Book(id, false, true); var asks = Book(id, true, true);
        var prices = bids.Concat(asks).Select(l => l.Price).Concat(orders.Select(o => o.Limit)).Append(b.Open)
            .Where(p => p >= b.Lower && p <= b.Upper).Distinct().OrderBy(p => p);
        int price = b.Open, volume = 0, imbalance = int.MaxValue;
        int Eligible(IEnumerable<ExchangeLevel> levels, bool buy, int p) => levels.Where(l => Cross(buy, l.Price, p)).Sum(l => l.Shares);
        foreach (var p in prices)
        {
            int eb = Eligible(bids, true, p), ea = Eligible(asks, false, p);
            int demand = eb + orders.Where(o => o.Buy && o.Limit >= p).Sum(o => o.Remaining);
            int supply = ea + orders.Where(o => !o.Buy && o.Limit <= p).Sum(o => o.Remaining);
            int v = Math.Min(Math.Min(demand, supply), eb + ea), diff = Math.Abs(demand - supply);
            if (v > volume || (v == volume && (diff < imbalance || (diff == imbalance && Math.Abs(p - b.Open) < Math.Abs(price - b.Open)))))
            {
                price = p; volume = v; imbalance = diff;
            }
        }
        foreach (bool buy in new[] { true, false })
        {
            int capacity = Eligible(buy ? asks : bids, !buy, price), left = volume, i = 0;
            var levels = buy ? bids : asks;
            foreach (var o in orders.Where(o => o.Buy == buy && Cross(buy, o.Limit, price)))
            {
                while (i < levels.Count && Cross(buy, levels[i].Price, o.Limit)) left -= levels[i++].Shares;
                int n = Math.Min(capacity, Math.Min(left, o.Remaining));
                if (n <= 0) break;
                Settle(o, new(price, n), true); left -= n; capacity -= n;
            }
        }
    }
    private void CorporateEvents()
    {
        if (!Open) return;
        for (int id = 0; id < Stocks.Length; id++)
        {
            if (Day == ExitDay(id))
            {
                foreach (var o in S.Orders.Where(o => o.Issuer == id).ToArray()) Cancel(o.Id, delisting: true);
                int price = Mark(id);
                if (S.Spot.Remove(id, out var spot))
                {
                    long cash = Gross(spot.Shares, price);
                    Wallet.Credit(cash, "cashbook.exchange.spot_delisting", Stocks[id].Code);
                    S.Realized += cash - spot.Cost;
                    Log($"{Stocks[id].Code} 退市清算 ¥{cash}", $"{Stocks[id].Code} delisting settlement ¥{cash}");
                }
                if (S.Long.Remove(id, out var h))
                {
                    long cash = Gross(h.Shares, price); MarginProceeds(cash);
                    Log($"{Stocks[id].Code} 融资仓退市清算 ¥{cash}，优先偿债。", $"{Stocks[id].Code} margin delisting settlement ¥{cash}, applied to debt first.");
                }
                if (S.Shorts.TryGetValue(id, out var loan)) CloseShort(id, loan.Shares, Gross(loan.Shares, price), ShortClose.Delisting);
                continue;
            }
            int div = S.Bars[id].Dividend;
            if (div <= 0) continue;
            if (S.Spot.TryGetValue(id, out var pos))
            {
                long cash = Gross(pos.Shares, div);
                Wallet.Credit(cash, "cashbook.exchange.spot_dividend", Stocks[id].Code);
                S.Dividends += cash;
                Log($"{Stocks[id].Code} 分红 ¥{cash}", $"{Stocks[id].Code} dividend ¥{cash}");
            }
            if (S.Long.TryGetValue(id, out var margin)) S.MarginCash += Gross(margin.Shares, div);
            if (S.Shorts.TryGetValue(id, out var shorted)) ChargeShort(id, Gross(shorted.Shares, div), "股息补偿", "Dividend owed", "cashbook.exchange.dividend_owed");
        }
    }
}
