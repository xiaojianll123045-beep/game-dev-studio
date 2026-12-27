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
    internal bool IsTradeableIssuer => IsOperating && IsListed && !MarketRecord.Delisted && MarketStatus != StudioMarketStatus.Suspended && SharesOutstanding > 0;
    public bool CanTradeShares => IsTradeableIssuer && SharePrice is > 0 and < float.PositiveInfinity;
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
        RemoveF05ScheduledTitles(studio => !Studios.Contains(studio) || !studio.IsOperating);
        foreach (var s in Studios.Where(s => s.MarketRecord.Bankrupt)) TransferIlliquidHoldings(s);
        RebuildStudioPortfolios();
        CompanyMarketChanged?.Invoke();
    }

    internal Dictionary<string, AIStudio> CourtPortfolioScratch;
    internal bool CourtBatchPortfolioDirty;
    private void RebuildStudioPortfolios()
    {
        var owners = CourtPortfolioScratch ?? new Dictionary<string, AIStudio>(Studios.Count, StringComparer.Ordinal);
        owners.Clear();
        foreach (var owner in Studios) {
            owner.Portfolio.Clear();
            if (owner.Name != null) owners.TryAdd(owner.Name, owner);
        }
        foreach (var issuer in Studios)
            foreach (var (holder, shares) in issuer.Shareholders)
                if (shares > 0 && PortfolioOwner(owners, holder) is { } owner)
                    owner.Portfolio[issuer.Name] = shares;
        RestoreRegionalHoldings(owners);
#if DEBUG
        if (CheckPortfolioIndex) GD.Print($"PORTFOLIO CHECK studios={Studios.Count} owners={owners.Count}");
#endif
    }

    internal void RebuildCourtPortfoliosAfterBatch()
    {
        RebuildStudioPortfolios();
        CourtBatchPortfolioDirty = false;
    }

    private AIStudio PortfolioOwner(Dictionary<string, AIStudio> owners, string holder)
    {
        var owner = owners.GetValueOrDefault(holder);
#if DEBUG
        if (CheckPortfolioIndex && !ReferenceEquals(owner, Studios.Find(s => s.Name == holder)))
            throw new InvalidOperationException("Portfolio owner mismatch");
#endif
        return owner;
    }
#if DEBUG
    private static readonly bool CheckPortfolioIndex = System.Environment.GetEnvironmentVariable("GDT_CHECK_PORTFOLIO") == "1";
#endif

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
        Dictionary<string, List<AIStudio>> quarterHoldings = null;
        foreach (var s in operating.Where(s => s.BankruptcyCounter >= AIStudio.ExitQuarters && s.Money < 0))
        {
            // Use the registers even on the first tick after loading. A halted quote is not spendable cash.
            quarterHoldings ??= IndexCourtHoldings(Studios);
            var issuers = QuarterIssuers(s.Name, quarterHoldings, Studios);
            foreach (var issuer in issuers)
            {
                if (issuer == s || !issuer.CanTradeShares) continue;
                int held = issuer.Shareholders.GetValueOrDefault(s.Name);
                if (held <= 0) continue;
                int quantity = (int)Math.Min(held, Math.Ceiling(-s.Money / (double)issuer.SharePrice));
                StudioShares.Transfer(issuer, s.Name, StudioShares.Public, quantity);
                issuer.TradingVolume += quantity;
                s.PostCash(quantity * issuer.SharePrice, StudioCashKind.EquityTrade, issuer.Name);
                if (s.Money >= 0) break;
            }
            if (s.Money < 0 && _gm.HasIndustryCampaign) foreach (var (issuer,security) in _gm.IndustryPopulationSecurities) {
                int held=security.Holders.GetValueOrDefault(s.Name);
                if (!security.Tradable || held<=0) continue;
                _gm.SellRegionalPosition(issuer,s.Name,(int)Math.Min(held,Math.Ceiling(-s.Money/(security.Quote*.99))),security.Quote);
                if(s.Money>=0) break;
            }
            if (s.Money < 0 && FrozenCollateral(s, issuers) < -s.Money && !_gm.CourtDefersClosure(s) &&
                !_gm.CourtHandlesSpecialistDefault(s)) CloseInsolventStudio(s);
        }
        for (int i = 0; i < operating.Length; i++)
        {
            var s = operating[i];
            if (s.IsOperating && s.Money >= 0) s.BankruptcyCounter = 0;
            if (s.MarketStatus != previous[i].MarketStatus || (s.MarketRecord.PlayerSharesClosed > 0 && s.MarketRecord.SettlementMonth != previous[i].SettlementMonth))
                PushNews(s.IsOperating ? "📊" : "💀", $"{s.Name} · {s.MarketStatusLabel}", s.MarketRiskDetail, s.CanTradeShares ? Colors.SeaGreen : Colors.DarkOrange);
        }
    }

    // Court sales only move shares to public/creditor accounts. Always recheck the live register.
    internal Dictionary<string, List<AIStudio>> CourtHoldings;
    internal Dictionary<string, List<AIStudio>> CourtPortfolioOwners;
    internal static Dictionary<string, List<AIStudio>> IndexCourtOwners(IEnumerable<AIStudio> studios)
    {
        var owners = new Dictionary<string, List<AIStudio>>(StringComparer.Ordinal);
        foreach (var studio in studios)
            foreach (var issuer in studio.Portfolio.Keys)
            {
                if (!owners.TryGetValue(issuer, out var list)) owners.Add(issuer, list = new());
                list.Add(studio);
            }
        return owners;
    }
    internal static Dictionary<string, List<AIStudio>> IndexCourtHoldings(IEnumerable<AIStudio> studios)
    {
        var index = new Dictionary<string, List<AIStudio>>(StringComparer.Ordinal);
        foreach (var issuer in studios)
            foreach (var holder in issuer.Shareholders.Keys)
            {
                if (holder is StudioShares.Public or StudioShares.Creditors or StudioShares.Player or StudioShares.Founder or StudioShares.Institution) continue;
                if (!index.TryGetValue(holder, out var list)) index.Add(holder, list = new());
                list.Add(issuer);
            }
        return index;
    }
    private static IEnumerable<AIStudio> QuarterIssuers(string holder, Dictionary<string, List<AIStudio>> index, IEnumerable<AIStudio> all) =>
        holder is null or StudioShares.Public or StudioShares.Creditors or StudioShares.Player or StudioShares.Founder or StudioShares.Institution
            ? all : index.TryGetValue(holder, out var held) ? held : Array.Empty<AIStudio>();

    private IEnumerable<AIStudio> CourtIssuers(string holder) => CourtHoldings == null ? Studios :
        CourtHoldings.TryGetValue(holder, out var issuers) ? issuers : Array.Empty<AIStudio>();
#if DEBUG
    internal static void CheckCourtHoldings()
    {
        var rows = Enumerable.Range(0, 512).Select(i => new AIStudio { Name = $"firm{i}" }).ToArray();
        for (int i = 0; i < rows.Length; i++) {
            rows[i].Shareholders[rows[(i+1)%512].Name] = 7;
            rows[i].Shareholders[rows[(i+41)%512].Name] = 3;
        }
        var index = IndexCourtHoldings(rows);
        if (QuarterIssuers("absent", index, rows).Any() || !QuarterIssuers(StudioShares.Public, index, rows).SequenceEqual(rows))
            throw new InvalidOperationException("Quarter holder fallback");
        foreach (var owner in rows) {
            var candidates = QuarterIssuers(owner.Name, index, rows);
            if (!candidates.Where(x => x.Shareholders.ContainsKey(owner.Name)).SequenceEqual(rows.Where(x => x.Shareholders.ContainsKey(owner.Name))))
                throw new InvalidOperationException("Court issuer order");
            foreach (var issuer in candidates) {
                if (!issuer.Shareholders.TryGetValue(owner.Name, out int shares)) continue;
                StudioShares.Transfer(issuer, owner.Name, StudioShares.Public, 1);
                StudioShares.Transfer(issuer, owner.Name, StudioShares.Creditors, shares - 1);
                if (issuer.Shareholders.Values.Sum() != 10) throw new InvalidOperationException("Court share conservation");
            }
            owner.Shareholders.Clear();
        }
        var suspended = rows[0];
        suspended.IsListed = true; suspended.MarketRecord.LowPriceQuarters = 100;
        suspended.Money = 100; suspended.SharesOutstanding = 10; suspended.SharePrice = 6;
        suspended.Shareholders[rows[1].Name] = 3;
        rows[1].Portfolio[suspended.Name] = 3; rows[2].Portfolio[suspended.Name] = 1;
        rows[2].Portfolio[rows[3].Name] = 5;
        var owners = IndexCourtOwners(rows);
        var held = IndexCourtHoldings(rows);
        if (suspended.MarketStatus != StudioMarketStatus.Suspended || FrozenCollateral(rows[1], rows) != 18 ||
            FrozenCollateral(rows[1], held[rows[1].Name]) != 18) throw new InvalidOperationException("Suspended quote");
        suspended.SharePrice = 20;
        if (FrozenCollateral(rows[1], held[rows[1].Name]) != 30) throw new InvalidOperationException("Cash cap");
        RemoveCourtIssuer(owners, suspended.Name);
        if (rows[1].Portfolio.Count != 0 || rows[2].Portfolio.Count != 1 || rows[2].Portfolio[rows[3].Name] != 5)
            throw new InvalidOperationException("Court portfolio cleanup");
        GD.Print("COURT COLLATERAL PASS quote=18 cashCap=30 removed=2 kept=1");
        var regional = new[] {
            new RegionalSecurity(2, false, 10, new() { ["A"] = 3, [StudioShares.Creditors] = 7 }),
            new RegionalSecurity(1, true, 8, new() { ["A"] = 6, ["B"] = 2 }) };
        var register = IndexCourtRegional(regional);
        TransferRegional(register["A"], "A");
        TransferRegional(register["A"], "A");
        if (regional[0].Holders[StudioShares.Creditors] != 10 || regional[1].Holders[StudioShares.Creditors] != 6 ||
            regional[1].Holders["B"] != 2 || regional.Any(x => x.Holders.ContainsKey("A") || x.Holders.Values.Sum() != x.Outstanding))
            throw new InvalidOperationException("Regional share transfer mismatch");
        GD.Print("COURT REGIONAL PASS issues=2 transferred=9 repeat=0");
        GD.Print("COURT HOLDINGS PASS issuers=512 links=1024");
    }
#endif
    private double FrozenCollateral(AIStudio owner) => FrozenCollateral(owner, CourtIssuers(owner.Name));
    private static double FrozenCollateral(AIStudio owner, IEnumerable<AIStudio> issuers)
    {
        double value = 0;
        foreach (var issuer in issuers)
        {
            if (!issuer.IsOperating) continue;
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
        if (!s.IsOperating) return;
        float bankClaim = _gm?.WriteOffStudioBank(s) ?? 0;
        // The court wallet already contains its full adjudicated shortfall.
        s.MarketRecord.UnpaidDebtAtClosure ??= Math.Max(0,-s.Money) + bankClaim;
        if (s.IsListed) StudioShares.RecordClose(s.PriceHistory, _gm.GameMonth, s.SharePrice);
        if (_gm != null && !_gm.ArchivePopulationCompany(s)) _gm.ReleaseRivalTalent(s);
        s.MarketRecord.Bankrupt = true;
        // Illiquid holdings pass to creditors in kind. No sale or cash at a suspended quote.
        TransferIlliquidHoldings(s);
        if (!s.MarketRecord.Delisted || s.Shareholders.Count > 0) CloseRegister(s, 0);
        s.Money = 0;
        s.EmployeeCount = 0;
        s.PriceWarReleasesLeft = 0;
        s.FundedByPlayer = false;
        RemoveF05ScheduledTitles(studio => studio == s);
    }

    internal ILookup<string, RegionalSecurity> CourtRegional;
    internal static ILookup<string, RegionalSecurity> IndexCourtRegional(IEnumerable<RegionalSecurity> securities) =>
        securities.SelectMany(s => s.Holders.Keys, (s, holder) => (s, holder))
            .ToLookup(x => x.holder, x => x.s, StringComparer.Ordinal);

    private static void TransferRegional(IEnumerable<RegionalSecurity> securities, string holder)
    {
        foreach (var sec in securities)
            if (sec.Holders.Remove(holder, out int held))
                sec.Holders[StudioShares.Creditors] = checked(sec.Holders.GetValueOrDefault(StudioShares.Creditors) + held);
    }

    private void TransferIlliquidHoldings(AIStudio s)
    {
        if (_gm?.HasIndustryCampaign == true)
            TransferRegional(CourtRegional?[s.Name] ?? _gm.IndustryPopulationSecurities.Values, s.Name);
        foreach (var issuer in CourtIssuers(s.Name))
            if (issuer != s && issuer.Shareholders.TryGetValue(s.Name, out int shares) && shares > 0)
                StudioShares.Transfer(issuer, s.Name, StudioShares.Creditors, shares);
    }

    private static void RemoveCourtIssuer(Dictionary<string, List<AIStudio>> owners, string issuer)
    {
        if (owners.Remove(issuer, out var list))
            foreach (var owner in list) owner.Portfolio.Remove(issuer);
    }
    internal void RemoveStudioIssuerFromPortfolios(string issuer)
    {
        if (CourtPortfolioOwners != null) { RemoveCourtIssuer(CourtPortfolioOwners, issuer); return; }
        foreach (var owner in Studios) owner.Portfolio.Remove(issuer);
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
            else if (amount > 0 && Studios.Find(owner => owner.Name == holder && owner.IsOperating) is { } owner) owner.PostCash((float)amount, StudioCashKind.EquityTrade, s.Name);
            else if (amount > 0) _gm.CreditRegionalShareholder(holder,amount);
        }
        s.PostCash(-((float)paid), StudioCashKind.EquityTrade, "share-register");
        s.IsListed = false;
        s.SharePrice = 0;
        s.SharesOutstanding = 0;
        s.Shareholders.Clear();
        RemoveStudioIssuerFromPortfolios(s.Name);
        s.TradingVolume = 0;
    }
}
