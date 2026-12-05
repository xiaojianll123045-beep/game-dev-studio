using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

public enum StudioMarketStatus { Private, Listed, LowPriceWatch, LiquidityWatch, Suspended, Delisted, Bankrupt }

// Persist the receipt with the issuer. Loading a closed register never dispatches a second payment.
public sealed class StudioMarketRecord
{
    public int LowPriceQuarters { get; set; }
    public bool Delisted { get; set; }
    public bool Bankrupt { get; set; }
    // After cash sales, before any future recovery on collateral transferred in kind.
    // Old closure receipts may have no surviving evidence of the amount.
    public float? UnpaidDebtAtClosure { get; set; }
    public float RedemptionPrice { get; set; }
    public int SettlementMonth { get; set; } = -1;
    public int PlayerSharesClosed { get; set; }
    public float PlayerCashPaid { get; set; }
}

public partial class AIStudio
{
    public const float LowQuote = 5f;
    internal const int SuspensionQuarters = 2, ExitQuarters = 3;
    public StudioMarketRecord MarketRecord { get; internal set; } = new();
    public bool IsOperating => !IsAcquired && !MarketRecord.Bankrupt;
    public StudioMarketStatus MarketStatus
    {
        get
        {
            if (MarketRecord.Bankrupt) return StudioMarketStatus.Bankrupt;
            if (MarketRecord.Delisted) return StudioMarketStatus.Delisted;
            if (IsListed && Math.Max(BankruptcyCounter, MarketRecord.LowPriceQuarters) >= SuspensionQuarters) return StudioMarketStatus.Suspended;
            if (BankruptcyCounter > 0) return StudioMarketStatus.LiquidityWatch;
            if (IsListed && MarketRecord.LowPriceQuarters > 0) return StudioMarketStatus.LowPriceWatch;
            return IsListed ? StudioMarketStatus.Listed : StudioMarketStatus.Private;
        }
    }
    public bool CanTradeShares => IsOperating && IsListed && !MarketRecord.Delisted && MarketStatus != StudioMarketStatus.Suspended
        && SharesOutstanding > 0 && float.IsFinite(SharePrice) && SharePrice > 0;
    public int PlayerShares => Shareholders.GetValueOrDefault(StudioShares.Player);

    private static string Text(string zh, string en) => Loc.UiText(zh, en);
    public string MarketStatusLabel => MarketStatus switch
    {
        StudioMarketStatus.LowPriceWatch => Text("低价预警", "Low price"),
        StudioMarketStatus.LiquidityWatch => Text("流动性预警", "Cash shortfall"),
        StudioMarketStatus.Suspended => Text("停牌", "Suspended"),
        StudioMarketStatus.Delisted => Text("已摘牌", "Delisted"),
        StudioMarketStatus.Bankrupt => Text("已破产", "Bankrupt"),
        StudioMarketStatus.Listed => Loc.Tr("comp.detail_listed"),
        _ => Loc.Tr("comp.detail_private")
    };

    public string MarketRiskDetail
    {
        get
        {
            var lines = new List<string>();
            if (MarketRecord.Bankrupt)
            {
                lines.Add(Text("工作室已停业。剩余资产移交债权人，股东清偿额为零。", "Operations ended. Remaining assets pass to creditors. Shareholders receive zero."));
                if (MarketRecord.UnpaidDebtAtClosure is float debt)
                    lines.Add(Text($"清算时未获现金偿付的债权 ¥{debt:N2}。", Loc.InlineFormat($"Debt still owed in cash at closure was ¥{debt:N2}.")));
                else lines.Add(Text("旧清算记录未记载未偿金额。", "The unpaid amount was not recorded at closure."));
            }
            else
            {
                if (MarketRecord.Delisted) lines.Add(Text("已结束挂牌，工作室继续经营。", "The listing has ended. The studio continues operating."));
                if (MarketRecord.Delisted && Shareholders.Count > 0 && MarketRecord.RedemptionPrice > 0)
                    lines.Add(Text($"股份转为非上市持股。季末现金足额时按每股 ¥{MarketRecord.RedemptionPrice:N2} 兑付。", Loc.InlineFormat($"Shares are held privately. Redemption at ¥{MarketRecord.RedemptionPrice:N2} per share is due when quarter-end cash covers the register.")));
                if (IsListed && MarketRecord.LowPriceQuarters > 0)
                    lines.Add(Text($"季末股价 ≤ ¥{LowQuote}，已连续 {MarketRecord.LowPriceQuarters} 季。第 2 季停牌，第 3 季摘牌。按末价兑付前保留股权。",
                        Loc.InlineFormat($"Closed at ¥{LowQuote} or below for {MarketRecord.LowPriceQuarters} quarter(s). Trading halts at 2. At 3, the stock delists. Holders keep their shares until redemption at the final quote.")));
                if (BankruptcyCounter > 0)
                    lines.Add(Text($"季末现金已连续 {BankruptcyCounter} 季为负。上市股票第 2 季停牌，第 3 季变现可交易持仓偿债。停牌持仓有足额现金支持时延后清算，否则资不抵债即停业。",
                        Loc.InlineFormat($"Cash was negative for {BankruptcyCounter} quarter(s). Listed shares halt at 2. At 3, marketable holdings are sold to cover debts. Cash-backed frozen holdings can defer liquidation. Uncovered debt closes the studio.")));
            }
            if (MarketRecord.SettlementMonth >= 0)
                lines.Add(Text($"{CompetitorAI.NewsDate(MarketRecord.SettlementMonth)} 股东结算 · 玩家 {MarketRecord.PlayerSharesClosed:N0} 股，实收 ¥{MarketRecord.PlayerCashPaid:N2}。",
                    Loc.InlineFormat($"{CompetitorAI.NewsDate(MarketRecord.SettlementMonth)} settlement · your {MarketRecord.PlayerSharesClosed:N0} shares paid ¥{MarketRecord.PlayerCashPaid:N2}.")));
            return string.Join("\n", lines);
        }
    }

    internal void RestoreMarketRecord(JsonElement save)
    {
        if (save.TryGetProperty("marketRisk", out var data)) MarketRecord = data.Deserialize<StudioMarketRecord>() ?? new();
        else
        {
            // Old bankruptcy cleared the register and quote but left outstanding stock behind.
            // An ordinary private studio or a surviving register is not proof of a liquidation.
            MarketRecord.Bankrupt = !IsListed && SharePrice == 0 && Money == 0 && SharesOutstanding > 0 && Shareholders.Count == 0 && BankruptcyCounter > 0;
            BankruptcyCounter = Money < 0 && BankruptcyCounter > 0 ? 1 : 0;
        }
        BankruptcyCounter = Math.Max(0, BankruptcyCounter);
        MarketRecord.LowPriceQuarters = Math.Clamp(MarketRecord.LowPriceQuarters, 0, ExitQuarters);
        if (MarketRecord.Bankrupt || MarketRecord.Delisted)
        {
            IsListed = false;
            SharePrice = 0;
            if (MarketRecord.Bankrupt)
            {
                if (Money < 0) MarketRecord.UnpaidDebtAtClosure ??= -Money;
                Money = 0;
                EmployeeCount = 0;
                Shareholders.Clear();
            }
            // A delisted private register may still carry residual equity rights from an older save.
            if (Shareholders.Count == 0) SharesOutstanding = 0;
        }
    }
}

public partial class CompetitorAI
{
    public event Action CompanyMarketChanged;

    public IEnumerable<AIStudio> OperatingStudios => Studios.Where(s => s.IsOperating);
    public bool HasPlayerRights(AIStudio studio) => studio != null && !studio.MarketRecord.Bankrupt &&
        (studio.PlayerShares > 0 || (studio.IsOperating && !studio.IsListed && _gm?.Endings?.IsRetained(studio.Name) == true));

    internal void RestoreCompanyMarket(int month)
    {
        _gameMonth = month;
        UpcomingReleases.RemoveAll(r => !Studios.Contains(r.studio) || !r.studio.IsOperating);
        foreach (var s in Studios.Where(s => s.MarketRecord.Bankrupt)) TransferIlliquidHoldings(s);
        RebuildStudioPortfolios();
        CompanyMarketChanged?.Invoke();
    }

    private void RebuildStudioPortfolios()
    {
        foreach (var owner in Studios) owner.Portfolio.Clear();
        foreach (var issuer in Studios)
            foreach (var (holder, shares) in issuer.Shareholders)
                if (shares > 0 && Studios.Find(s => s.Name == holder) is { } owner)
                    owner.Portfolio[issuer.Name] = shares;
    }

    // Run after all closing quotes and operating receipts, before any discretionary trades.
    private void ReviewCompanyMarket()
    {
        var operating = OperatingStudios.ToArray();
        var previous = operating.Select(s => (s.MarketStatus, s.MarketRecord.SettlementMonth)).ToArray();
        foreach (var s in operating)
        {
            s.BankruptcyCounter = s.Money < 0 ? Math.Min(s.BankruptcyCounter, int.MaxValue - 1) + 1 : 0;
            s.MarketRecord.LowPriceQuarters = s.IsListed && s.SharePrice <= AIStudio.LowQuote ? Math.Min(s.MarketRecord.LowPriceQuarters + 1, AIStudio.ExitQuarters) : 0;
        }
        // The closing quote fixes the redemption terms. Cash shortage freezes the register with
        // all rights intact. Cash received on a cross-holding can also avert insolvency this quarter.
        foreach (var s in operating.Where(s => s.IsListed && s.MarketRecord.LowPriceQuarters == AIStudio.ExitQuarters))
        {
            StudioShares.RecordClose(s.PriceHistory, _gm.GameMonth, s.SharePrice);
            s.MarketRecord.Delisted = true;
            s.MarketRecord.RedemptionPrice = s.SharePrice;
            s.IsListed = false;
            s.SharePrice = 0;
            s.TradingVolume = 0;
        }
        foreach (var s in operating.Where(s => s.MarketRecord.Delisted && s.Shareholders.Count > 0 && s.MarketRecord.RedemptionPrice > 0))
        {
            double price = s.MarketRecord.RedemptionPrice;
            long claims = Math.Max(s.SharesOutstanding, s.Shareholders.Values.Sum(n => (long)Math.Max(0, n)));
            if (s.Money >= claims * price) CloseRegister(s, price);
        }
        foreach (var s in operating.Where(s => s.BankruptcyCounter >= AIStudio.ExitQuarters && s.Money < 0))
        {
            // Use the registers even on the first tick after loading. A halted quote is not spendable cash.
            foreach (var issuer in Studios.Where(i => i != s && i.CanTradeShares))
            {
                int held = issuer.Shareholders.GetValueOrDefault(s.Name);
                if (held <= 0) continue;
                int quantity = (int)Math.Min(held, Math.Ceiling(-s.Money / (double)issuer.SharePrice));
                StudioShares.Transfer(issuer, s.Name, StudioShares.Public, quantity);
                issuer.TradingVolume += quantity;
                s.Money += quantity * issuer.SharePrice;
                if (s.Money >= 0) break;
            }
            if (s.Money < 0 && FrozenCollateral(s) < -s.Money) CloseInsolventStudio(s);
        }
        for (int i = 0; i < operating.Length; i++)
        {
            var s = operating[i];
            if (s.IsOperating && s.Money >= 0) s.BankruptcyCounter = 0;
            if (s.MarketStatus != previous[i].MarketStatus || (s.MarketRecord.PlayerSharesClosed > 0 && s.MarketRecord.SettlementMonth != previous[i].SettlementMonth))
                PushNews(s.IsOperating ? "📊" : "💀", $"{s.Name} · {s.MarketStatusLabel}", s.MarketRiskDetail, s.CanTradeShares ? Colors.SeaGreen : Colors.DarkOrange);
        }
    }

    private double FrozenCollateral(AIStudio owner)
    {
        double value = 0;
        foreach (var issuer in OperatingStudios)
        {
            int held = issuer.Shareholders.GetValueOrDefault(owner.Name);
            if (issuer == owner || held <= 0 || issuer.CanTradeShares || issuer.SharesOutstanding <= 0 || issuer.Money <= 0) continue;
            // Last quote alone isn't realizable. Count only the holder's share of actual positive cash.
            double cashPerShare = issuer.Money / (double)issuer.SharesOutstanding;
            double limit = issuer.IsListed ? issuer.SharePrice : issuer.MarketRecord.RedemptionPrice;
            value += held * (limit > 0 ? Math.Min(cashPerShare, limit) : cashPerShare);
        }
        return value;
    }

    private void CloseInsolventStudio(AIStudio s)
    {
        if (s.IsListed) StudioShares.RecordClose(s.PriceHistory, _gm.GameMonth, s.SharePrice);
        s.MarketRecord.Bankrupt = true;
        // Illiquid holdings pass to creditors in kind. No sale or cash at a suspended quote.
        TransferIlliquidHoldings(s);
        if (!s.MarketRecord.Delisted || s.Shareholders.Count > 0) CloseRegister(s, 0);
        s.MarketRecord.UnpaidDebtAtClosure = -s.Money;
        s.Money = 0;
        s.EmployeeCount = 0;
        s.PriceWarReleasesLeft = 0;
        s.FundedByPlayer = false;
        UpcomingReleases.RemoveAll(r => r.studio == s);
    }

    private void TransferIlliquidHoldings(AIStudio s)
    {
        foreach (var issuer in Studios.Where(i => i != s))
            if (issuer.Shareholders.TryGetValue(s.Name, out int shares) && shares > 0)
                StudioShares.Transfer(issuer, s.Name, StudioShares.Creditors, shares);
    }

    private void CloseRegister(AIStudio s, double perShare)
    {
        // External founder/public/institution accounts leave the simulation with their proceeds.
        // Round down each payment to cents, never distribute more than actual available cash.
        double paid = 0;
        s.MarketRecord.SettlementMonth = _gm.GameMonth;
        s.MarketRecord.PlayerSharesClosed = s.PlayerShares;
        foreach (var (holder, count) in s.Shareholders)
        {
            double amount = Math.Floor(Math.Max(0, count) * perShare * 100) / 100;
            paid += amount;
            if (holder == StudioShares.Player)
            {
                s.MarketRecord.PlayerCashPaid = (float)amount;
                if (amount > 0) _res.EarnMoney((float)amount, "stock", s.Name, "cashbook.tx.share_settlement");
            }
            else if (amount > 0 && Studios.Find(owner => owner.Name == holder && owner.IsOperating) is { } owner) owner.Money += (float)amount;
        }
        s.Money -= (float)paid;
        s.IsListed = false;
        s.SharePrice = 0;
        s.SharesOutstanding = 0;
        s.Shareholders.Clear();
        s.TradingVolume = 0;
    }
}
