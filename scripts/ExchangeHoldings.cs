using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record ExchangeTarget(string Zh, string En, int Value, int Yield, int Swing, int Team, string IpZh, string IpEn);
internal sealed class ExchangeStake
{
    public int Percent, Eligible, Policy, NextPolicy, Growth;
    public long Reserve, Paid;
    public bool Integrated;
    public List<ExchangeReport> Reports = new();
}
internal sealed record ExchangeReport(int Day, long Profit, long Distributed, long Retained, long Invested);
internal sealed record ExchangeOffer(int Target, int From, int To, long Delta, int Quoted, int Review, int Expires, long Value, long LastProfit);
internal sealed partial class ExchangeModel
{
    internal static readonly ExchangeTarget[] Targets = {
        new("纸格工作室","Stencil Studio",5800,10,12,2,"纸城仓库","Paper City Warehouse"), new("铜哨工房","Copper Whistle",10500,16,38,3,"铜哨巡夜","Copper Night Watch"),
        new("榫木互动","Timber Joint",17000,11,15,2,"阁楼来信","Letters from the Attic"), new("零号港游戏组","Port Zero",33000,18,43,4,"星港航图","Starport Atlas"),
        new("豆芽灯游戏社","Sprout Lamp",42000,10,14,3,"晴窗摆件","Sunny Windowsill"), new("失线风筝互动","Lost Kite",92000,17,47,4,"风脊信使","Windridge Courier"),
        new("雪松拾音社","Cedar Audio",85000,12,17,3,"夜班节拍","Night Shift Beat"), new("潮线协作社","Tideline",205000,17,40,5,"回声海岸","Echo Coast"),
        new("丝线沙盘社","Silk Sandbox",114000,11,16,3,"轨道工位","Orbital Workshop"), new("琥珀键研究室","Amber Key",284000,18,49,5,"折光旅店","Prism Inn")
    };
    internal ExchangeStake Stake(int id) => S.Stakes.GetValueOrDefault(id) ?? new();
    internal long Valuation(int id)
    {
        var h = Stake(id); var t = Targets[id];
        int market = 95 + Mix(Calendar.MonthOf(Day), id + 804) % 13;
        return t.Value * (long)market * (10000 + h.Growth) / 1_000_000 * (h.Integrated ? 75 : 100) / 100 + h.Reserve;
    }
    internal ExchangeOffer Plan(int id, int to)
    {
        if ((uint)id >= Targets.Length || to is < 0 or > 100) return null;
        var h = Stake(id); int from = h.Percent;
        if (to == from || to > from && to < 5 || S.Offers.Any(offer => offer.Target == id)) return null;
        long value = Valuation(id);
        long delta = to < from ? value * (from - to) * 88 / 10000 : -Up(value * (to - from), 100);
        if (to >= 51 && from < 51) delta -= Up(value * 51 * 16, 10000);
        int delay = Math.Abs(delta) >= 100_000 ? 5 : (from >= 51) != (to >= 51) ? 3 : 0;
        return new(id, from, to, delta, Day, Day + delay, Day + delay + 7, value, h.Reports.LastOrDefault()?.Profit ?? 0);
    }
    internal ExchangeText OfferStake(int id, int to)
    {
        var offer = Plan(id, to);
        if (offer == null) return new("目标股比无效或已有审批。", "Invalid target stake or offer already pending.");
        if (offer.Delta < -Wallet.Available) return ErrorCash;
        if (offer.Review == Day) return SettleStake(offer);
        S.Offers.Add(offer);
        return new($"报价锁定，D{offer.Review} 起可交割，尚未划款。", $"Price locked. Close from D{offer.Review}. No cash transferred yet.");
    }
    internal ExchangeText ConfirmOffer(int id = -1)
    {
        var o = id < 0 ? S.Offers.FirstOrDefault() : S.Offers.Find(offer=>offer.Target==id);
        if (o == null || Day < o.Review || Day > o.Expires) return new("尚未到交割日或报价已失效。", "Offer is under review or has expired.");
        return SettleStake(o);
    }
    internal ExchangeText CancelOffer(int id = -1)
    {
        var offer = id < 0 ? S.Offers.FirstOrDefault() : S.Offers.Find(o=>o.Target==id);
        if (offer != null) S.Offers.Remove(offer);
        return Done;
    }
    private ExchangeText SettleStake(ExchangeOffer o)
    {
        if (o.From != Stake(o.Target).Percent) return new("持股已变动。", "Ownership changed.");
        var target = Targets[o.Target];
        string detail = $"{target.Zh} / {target.En} · {o.From}% → {o.To}%";
        if (o.Delta < 0 && !Wallet.Spend(-o.Delta, "cashbook.exchange.stake_purchase", detail)) return ErrorCash;
        if (o.Delta > 0) Wallet.Credit(o.Delta, "cashbook.exchange.stake_sale", detail);
        if (!S.Stakes.TryGetValue(o.Target, out var h)) S.Stakes[o.Target] = h = new();
        h.Percent = o.To; h.Eligible = Math.Min(h.Eligible, o.To);
        if (o.To < 51) h.Policy = h.NextPolicy = 0;
        S.Offers.Remove(o);
        Log($"{target.Zh} 持股 {o.To}% · 现金 {o.Delta:+#;-#;0}", $"{target.En} stake {o.To}% · cash {o.Delta:+#;-#;0}");
        return Done;
    }
    internal ExchangeText SetPolicy(int id, int policy)
    {
        if (!S.Stakes.TryGetValue(id, out var h) || h.Percent < 51 || policy is < 0 or > 2) return new("须控股 51% 才可设置政策。", "A controlling stake of 51% is required.");
        h.NextPolicy = policy; return new("经营政策将于下月生效。", "Policy takes effect next month.");
    }
    internal ExchangeText Integrate(int id, Func<bool> installTeam)
    {
        if (!S.Stakes.TryGetValue(id, out var h) || h.Percent < 51 || h.Integrated || S.Offers.Any(offer => offer.Target == id)) return new("请先控股并完成审批，团队只能整合一次。", "Control and close pending offers first. A team can transfer once.");
        if (!installTeam()) return new("母公司无法接收团队。", "The parent studio could not receive the team.");
        h.Integrated = true;
        Log($"{Targets[id].Zh} 制作组已并入母公司。", $"{Targets[id].En} team transferred to the studio."); return Done;
    }
    private void AdvanceHoldings()
    {
        S.Offers.RemoveAll(offer => Day > offer.Expires);
        int month = Calendar.MonthOf(Day);
        if (Day != Calendar.Start(month) + 1) return;
        foreach (var (id, h) in S.Stakes)
        {
            var t = Targets[id]; int cycle = 100 + (Mix(month, id + 90) % 9 - 4) * t.Swing;
            long profit = (long)t.Value * t.Yield * cycle * (10000 + h.Growth) / 1_200_000_000;
            if (h.Integrated) profit = profit * 75 / 100;
            long positive = Math.Max(0, profit), invested = h.Policy == 2 ? positive * 75 / 100 : 0;
            long retained = profit < 0 ? -Math.Min(h.Reserve, -profit) : h.Policy == 1 ? profit : 0;
            long payout = h.Policy == 1 ? 0 : positive - invested;
            long earned = payout * h.Eligible / 100;
            h.Reserve += retained; h.Growth = Math.Min(3500, h.Growth * 92 / 100 + (int)(invested * 60000 / t.Value));
            h.Paid += earned;
            if (earned > 0)
            {
                Wallet.Credit(earned, "cashbook.exchange.stake_dividend", $"{t.Zh} / {t.En}");
                Log($"{t.Zh} 股权分红 ¥{earned}", $"{t.En} stake distribution ¥{earned}");
            }
            if (h.Reports.Count == 6) h.Reports.RemoveAt(0);
            h.Reports.Add(new(Day - 1, profit, payout, retained, invested));
            h.Eligible = h.Percent; h.Policy = h.NextPolicy;
        }
    }
}
