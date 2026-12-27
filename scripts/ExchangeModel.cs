using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

internal readonly record struct ExchangeText(string Zh, string En)
{
    // The save contains only the original bilingual text. Live receipts retain their arguments.
    internal ExchangeReceipt Receipt { get; init; }
    internal string JournalDay { get; init; }

    public bool Equals(ExchangeText other) => Zh == other.Zh && En == other.En;
    public override int GetHashCode() => HashCode.Combine(Zh, En);
}

internal abstract record ExchangeReceipt
{
    internal abstract string Format(Func<string, string> term, Func<FormattableString, string> format);

    // A loaded journal supplies already formatted numbers. Passing them through the same templates
    // as the live numeric values preserves the recorded amounts, including their original separators.
    internal sealed record Risk(string Code, string Action, object Filled, object Quantity, string Average, object Fee, bool Cancelled) : ExchangeReceipt
    {
        internal override string Format(Func<string, string> term, Func<FormattableString, string> format) =>
            format($"{Code} {term(Action)} · {Filled}/{Quantity} shares · avg {Average} · fee ¥{Fee:N0}") +
            (Cancelled ? term(" · remainder cancelled") : "");
    }

    internal sealed record Spot(object Id, string Code, bool Buy, object Filled, object Quantity, string Status,
        string Average, object Fee, object Cash, object Held) : ExchangeReceipt
    {
        internal override string Format(Func<string, string> term, Func<FormattableString, string> format)
        {
            string held = Buy ? format($"¥{Held:N0} held") : format($"{Held:N0} shares held");
            return format($"#{Id} {Code} {term(Buy ? "Buy" : "Sell")} · {Filled}/{Quantity} shares executed, {term(Status)}.\nAvg {Average} · fee ¥{Fee:N0} · cash {term(Buy ? "out" : "in")} ¥{Cash:N0} · {held}");
        }
    }

    private const string JournalDay = @"\A(?<day>D[0-9]+  )";
    private static readonly Regex RiskRow = new(JournalDay +
        @"(?<code>\w+) (?<action>Margin buy|Margin sale|Short sale|Cover) · (?<filled>\d+)/(?<qty>\d+) shares · " +
        @"avg (?<avg>[^·\r\n]+) · fee ¥(?<fee>[^·\r\n]+?)(?<cancel> · remainder cancelled)?\z");
    private static readonly Regex SpotRow = new(JournalDay +
        @"#(?<id>\d+) (?<code>\w+) (?<side>Buy|Sell) · (?<filled>\d+)/(?<qty>\d+) shares executed, " +
        @"(?<status>filled|remainder resting|remainder cancelled)\.\nAvg (?<avg>[^·\r\n]+) · fee ¥(?<fee>[^·\r\n]+) · " +
        @"cash (?:out|in) ¥(?<cash>[^·\r\n]+) · (?:¥(?<held>[^·\r\n]+) held|(?<held>[^·\r\n]+) shares held)\z");

    internal static ExchangeReceipt FromJournal(string row, out string day)
    {
        day = "";
        if (row?.StartsWith('D') != true) return null;
        var m = SpotRow.Match(row);
        if (!m.Success) m = RiskRow.Match(row);
        if (!m.Success) return null;
        string Part(string name) => m.Groups[name].Value;
        day = Part("day");
        if (m.Groups["id"].Success)
            return new Spot(Part("id"), Part("code"), Part("side") == "Buy", Part("filled"), Part("qty"),
                Part("status"), Part("avg"), Part("fee"), Part("cash"), Part("held"));
        return new Risk(Part("code"), Part("action"), Part("filled"), Part("qty"), Part("avg"), Part("fee"), m.Groups["cancel"].Success);
    }
}

internal readonly record struct ExchangeLevel(int Price, int Shares);
internal sealed record ExchangeStory(int Day, int Sector, int Issuer, int Bps, int Sessions, ExchangeText Headline);
internal interface IExchangeWallet
{
    long Available { get; }
    bool Spend(long yuan, string reasonKey, string detail = null);
    void Credit(long yuan, string reasonKey, string detail = null);
}

// All prices are fen. One lot is 100 shares, so its gross value is an exact number of yuan.
internal sealed partial class ExchangeModel
{
    internal const int Lot = 100, MaxOrder = 20_000, MaxPrice = 1_000_000;
    internal static readonly ExchangeIssuer[] Stocks = ExchangeCatalog.Stocks;
    internal readonly IExchangeWallet Wallet;
    internal ExchangeState S { get; private set; }
    private StudioCalendar Calendar { get; init; }
    internal int Day => S.Day;
    internal bool Open => Weekday(Day);
    internal static bool Weekday(int day) => (day - 1) % 7 < 5;
    private static int NextOpen(int day) { while (!Weekday(day)) day++; return day; }
    internal static long Up(long n, long divisor) => (n + divisor - 1) / divisor;
    internal static long Gross(int shares, int cents) => (long)shares * cents / 100;
    internal static long Fee(bool buy, long gross)
    {
        if (gross == 0) return 0;
        long commission = Math.Max(5, Up(gross * 3, 10000));
        long cost = buy ? commission : Math.Min(gross, commission + Up(gross * 5, 10000));
        return !GameplayInterceptors.Listening(GameplayInterceptors.Fee) ? cost : (long)GameplayInterceptors.Number(
            GameplayInterceptors.Fee, new() { ["buy"] = buy, ["gross"] = gross }, () => cost, 0, buy ? 1000000000 : gross);
    }
    internal static bool ValidSize(int shares) => shares is >= Lot and <= MaxOrder && shares % Lot == 0;
    internal static bool ValidId(int id) => (uint)id < Stocks.Length;
    internal static ExchangeText ErrorCash => new("工作室资金不足。", "Insufficient studio cash.");
    internal static ExchangeText ErrorSize => new("每单须为 100 至 20,000 股的整手。", "Enter 100–20,000 shares in lots of 100.");
    internal static ExchangeText ErrorBook => new("该价位可用盘口深度不足。", "Insufficient depth at that price.");
    internal static ExchangeText ErrorSession => new("休市、停牌或退市，当前无法交易。", "Trading is closed for this security.");
    internal static ExchangeText ErrorHold => new("可卖股数不足，当日买入与委托冻结的股份不可卖。", "Insufficient sellable shares after T+1 and order locks.");
    internal static ExchangeText Done => new("已办理。", "Completed.");
    internal ExchangeModel(IExchangeWallet wallet, int day = 1, int seed = 1)
        : this(wallet, new ExchangeState { Day = Math.Max(1, day), Seed = seed })
    {
        for (int id = 0; id < Stocks.Length; id++) S.Bars[id] = new ExchangeBar { Close = Stocks[id].Issue };
        // Opening an old slot initializes a short quote history without replaying financial transfers.
        int through = S.Day;
        for (S.Day = Math.Max(1, through - 7); S.Day <= through; S.Day++) Publish();
        S.Day = through;
    }
    internal int Mix(int day, int lane)
    {
        uint x = unchecked((uint)(S.Seed ^ day * 0x45d9f3b ^ lane * 0x19660d));
        x = unchecked((x ^ x >> 16) * 0x7feb352d);
        x = unchecked((x ^ x >> 15) * 0x846ca68b);
        return (int)((x ^ x >> 16) & int.MaxValue);
    }
    private readonly int[] _halts = new int[Stocks.Length], _exits = new int[Stocks.Length];
    private void IndexListingDates()
    {
        for (int id = 0; id < Stocks.Length; id++)
        {
            int schedule = Mix(id, 56);
            _halts[id] = id >= 96 ? int.MaxValue : NextOpen(Stocks[id].FirstDay + 230 + schedule % 150);
            _exits[id] = id >= 96 || schedule % 7 != 0 ? int.MaxValue : NextOpen(Stocks[id].FirstDay + 520 + schedule % 650);
        }
    }
    internal int HaltDay(int id) => _halts[id];
    internal int ExitDay(int id) => _exits[id];
    internal bool Tradable(int id) => ValidId(id) && Day >= Stocks[id].FirstDay && Day < ExitDay(id) && (Day < HaltDay(id) || Day - HaltDay(id) >= 5);
    internal int Mark(int id) => Day >= ExitDay(id) ? Math.Max(1, S.Bars[id].Close / 2) : S.Bars[id].Close;
    internal IEnumerable<ExchangeStory> News(int day)
    {
        int sector = Mix(day, 1) % 12;
        bool up = Mix(day, 2) % 2 == 0;
        yield return new(day, sector, -1, up ? 56 : -56, 2, new(
            ExchangeCatalog.SectorsZh[sector] + (up ? "获渠道加单" : "渠道下调采购预算"),
            ExchangeCatalog.SectorsEn[sector] + (up ? " distributors raise orders" : " buyers cut budgets")));
        if (day % 10 == 0)
        {
            int policySector = Mix(day, 6) % 12;
            bool relief = Mix(day, 7) % 2 == 0;
            yield return new(day, policySector, -1, relief ? 68 : -68, 3, new(
                ExchangeCatalog.SectorsZh[policySector] + (relief ? "获设备更新补贴" : "须满足新认证要求"),
                ExchangeCatalog.SectorsEn[policySector] + (relief ? " qualifies for upgrade grants" : " faces new certification costs")));
        }
        if (day % 7 == 3)
        {
            bool easing = Mix(day, 8) % 2 == 0;
            yield return new(day, -1, -1, easing ? 32 : -32, 1, new(
                easing ? "信贷环境转松，市场融资成本回落" : "信贷趋紧，企业延后投资",
                easing ? "Easier credit lowers funding costs across the market" : "Tighter credit delays investment across sectors"));
        }
        if (Mix(day, 3) % 3 == 0)
        {
            int id = Mix(day, 4) % 96;
            if (day < Stocks[id].FirstDay || day >= ExitDay(id)) yield break;
            bool win = Mix(day, 5) % 2 == 0;
            yield return new(day, Stocks[id].Sector, id, win ? 78 : -78, 1, new(
                Stocks[id].Zh + (win ? "签下年度合同" : "核心项目延期"), Stocks[id].En + (win ? " wins annual contract" : " delays key project")));
        }
    }
    internal static (int start, int end) ImpactWindow(ExchangeStory n)
    {
        int start = NextOpen(n.Day + (n.Issuer >= 0 ? 1 : 0)), end = start;
        for (int i = 1; i < n.Sessions; i++) end = NextOpen(end + 1);
        return (start, end);
    }
    internal static int EconomicBps(WorldEconomy.RegionalClose report, WorldEconomy.Rules rules, int sector)
    {
        var product = sector switch {
            4 => WorldEconomy.Product.Chips,
            1 or 6 => WorldEconomy.Product.Games,
            _ => WorldEconomy.Product.Devices
        };
        var market = report.Markets.FirstOrDefault(row => row.Next.Product == product);
        decimal momentum = market == null ? 0 : market.PriceChange;
        decimal confidence = report.Next.Confidence - 1;
        decimal interest = report.NextAnnualLoanRate - rules.BaseAnnualRate;
        decimal growth = Math.Clamp(report.Growth ?? 0, -.2m, .2m);
        return (int)Math.Clamp(decimal.Round((confidence + momentum + growth - interest) * rules.EquitySensitivity), -100, 100);
    }

    private void Publish(Func<int, int> economicBps = null)
    {
        if (!Open)
        {
            foreach (var bar in S.Bars)
            {
                bar.HourCache = null;
                bar.AsksUsed = bar.BidsUsed = bar.Dividend = 0;
            }
            return;
        }
        Span<int> sectorMove = stackalloc int[12];
        Span<int> issuerMove = stackalloc int[Stocks.Length];
        sectorMove.Clear();
        issuerMove.Clear();
        for (int d = Math.Max(1, Day - 5); d <= Day; d++) foreach (var n in News(d))
            {
                var (start, end) = ImpactWindow(n);
                if (Day < start || Day > end) continue;
                if (n.Issuer >= 0) issuerMove[n.Issuer] += n.Bps;
                else if (n.Sector >= 0) sectorMove[n.Sector] += n.Bps;
                else for (int sector = 0; sector < sectorMove.Length; sector++) sectorMove[sector] += n.Bps;
            }
        var marketBps = economicBps == null ? null : Enumerable.Range(0, ExchangeCatalog.SectorsEn.Length).Select(economicBps).ToArray();
        for (int id = 0; id < Stocks.Length; id++)
        {
            var b = S.Bars[id]; var co = Stocks[id];
            b.HourCache = null; b.AsksUsed = b.BidsUsed = b.Dividend = 0;
            if (!Tradable(id)) continue;
            b.Previous = b.Close;
            // Quarterly ex-date: settle overnight positions before any new fills.
            if (Day > 7 && (Day - 1) % 91 == 0) b.Dividend = Math.Min(b.Close / 10, co.Payout * Math.Max(1, b.Close / 100));
            int reference = b.Previous - b.Dividend;
            b.Lower = Math.Max(1, reference * 9 / 10); b.Upper = Math.Min(MaxPrice, (reference * 11 + 9) / 10);
            int At(double bp) => Math.Clamp((int)Math.Round(reference * (1 + bp / 10000)), b.Lower, b.Upper);
            b.NewsBps = sectorMove[co.Sector] + issuerMove[id] + (marketBps?[co.Sector] ?? (co.Sector == 1 ? S.StudioBps : 0));
            int noise = Mix(Day, co.Salt) % 761 - 380;
            double cycle = marketBps == null ? 130 * Math.Sin((Day + co.Sector * 7) / 15.0) : 0;
            double drift = Math.Clamp((co.Issue - (double)reference) / reference * 150, -200, 200);
            b.Open = At(noise / 4 + b.NewsBps / 2);
            b.Close = At(noise + cycle + drift + b.NewsBps);
            b.High = Math.Min(b.Upper, Math.Max(b.Open, b.Close) + Math.Max(1, reference / 150));
            b.Low = Math.Max(b.Lower, Math.Min(b.Open, b.Close) - Math.Max(1, reference / 170));
            b.Volume = (100 + Mix(Day, co.Salt + 1) % 280) * 6500;
            b.Date = Day;
            if (b.History.Count == MaxHistory)
            {
                int expired = b.History.Dequeue().Day;
                if (b.Executions.Count > 0)
                    for (int slot = 0; slot < 7; slot++) b.Executions.Remove(expired * 8 + slot);
            }
            b.History.Enqueue(b.Print());
        }
    }
    // Five stable price slots, with 2:3:4:5:6 weights as in StockDepth.ladder.
    internal List<ExchangeLevel> Book(int id, bool asks, bool auction = false, bool fullDepth = false)
    {
        var levels = new List<ExchangeLevel>(5);
        if (!Open || !Tradable(id)) return levels;
        var b = S.Bars[id]; var session = Session(id, auction); int center = auction ? session.Open : session.Close;
        int edge = asks ? b.Upper : b.Lower;
        if (center == edge) return levels;
        int tick = Math.Max(1, center / 1250), sign = asks ? 1 : -1;
        int halfSpread = tick, lots = session.Volume / 6500;
        if (!S.LegacyBook)
        {
            // Quiet names and wide intraday ranges cost more to cross. Demand pressure
            // thins the offer side on up moves and the bid side on down moves.
            int activity = Math.Clamp(b.Volume / 6500, 100, 380);
            int rangeBps = (int)Math.Min(2500, (long)(b.High - b.Low) * 10000 / b.Previous);
            int spreadBps = 8 + (380 - activity) / 10 + rangeBps / 32;
            halfSpread = (int)Up((long)center * spreadBps, 10000);
            tick = Math.Max(1, (halfSpread + 1) / 2);
            int pressure = Math.Clamp((center - b.Previous) * 400 / b.Previous, -18, 18);
            if (lots > 0) lots = Math.Max(1, lots * (82 - sign * pressure) / 100);
        }
        int offset = auction ? -2 * tick : halfSpread;
        int first = Math.Clamp(center + offset * sign, b.Lower, b.Upper);
        int count = Math.Min(Math.Min(5, lots), 1 + Math.Abs(edge - first) / tick);
        int weights = count * (count + 3) / 2, assigned = 0;
        int used = auction || fullDepth ? 0 : asks ? b.AsksUsed : b.BidsUsed;
        for (int i = 0; i < count; i++)
        {
            int qty = i == count - 1 ? lots - assigned : 1 + (lots - count) * (2 + i) / weights;
            assigned += qty;
            int available = Math.Max(0, qty * Lot - used);
            used = Math.Max(0, used - qty * Lot);
            if (available > 0) levels.Add(new(first + i * sign * tick, available));
        }
        return levels;
    }
    internal List<ExchangeLevel> Preview(int id, bool buy, int qty, int limit = 0)
    {
        var fills = new List<ExchangeLevel>();
        foreach (var l in Book(id, buy))
        {
            if (qty <= 0 || (limit > 0 && (buy ? l.Price > limit : l.Price < limit))) break;
            int n = Math.Min(qty, l.Shares);
            if (n > 0) { fills.Add(new(l.Price, n)); qty -= n; }
        }
        return fills;
    }
    private ExchangeText LogReceipt(string zh, ExchangeReceipt receipt)
    {
        var text = new ExchangeText(zh, receipt.Format(term => term, template => template.ToString())) { Receipt = receipt };
        Log(text);
        return text;
    }
    internal void Log(string zh, string en) => Log(new ExchangeText(zh, en));
    private void Log(ExchangeText text)
    {
        if (S.Log.Count == 512) S.Log.RemoveAt(0);
        string day = $"D{Day}  ";
        S.Log.Add(text with { Zh = day + text.Zh, En = day + text.En, JournalDay = day });
    }
    internal void Advance(int to, int studioBps = 0, Func<int, int> economicBps = null)
    {
        while (Day < to)
        {
            S.Day++; S.LegacyBook = S.LegacyDailyDepth = false; S.StudioBps = Math.Clamp(economicBps?.Invoke(1) ?? studioBps, -100, 100);
            // Friday purchases remain unsettled throughout the weekend.
            if (Open)
                foreach (var h in S.Spot.Values.Concat(S.Long.Values)) h.Today = 0;
            // Borrow cost uses the last mark, including closed days.
            AccrueRisk();
            Publish(economicBps);
            CorporateEvents();
            MatchPending();
            CheckRisk();
            AdvanceHoldings();
        }
    }
}
internal sealed class ExchangeBar
{
    public int Date, Open, High, Low, Close, Previous, Lower, Upper, Dividend, Volume, NewsBps, AsksUsed, BidsUsed;
    public Queue<ExchangeCandle> History = new();
    public Dictionary<int, ExchangeExecution> Executions = new();
    internal ExchangeCandle[] HourCache;
    internal ExchangeCandle Print() => new(Date, -1, Open, High, Low, Close, Volume);
}
internal sealed class ExchangePosition { public int Shares, Today; public long Cost; }
internal sealed class ExchangeOrder
{
    public long Id, FilledGross, Escrow;
    public int Issuer, Qty, Remaining, Limit; public bool Buy;
}
internal sealed class ExchangeState
{
    public int Day, Seed, CallDay, StudioBps;
    public bool LegacyDailyDepth, LegacyBook;
    public long NextId = 1, Realized, Dividends, MarginCash, Principal, InterestUnits, ShortDebt;
    public ExchangeBar[] Bars = new ExchangeBar[ExchangeModel.Stocks.Length];
    public Dictionary<int, ExchangePosition> Spot = new(), Long = new();
    public Dictionary<int, ExchangeLoan> Shorts = new();
    public List<ExchangeOrder> Orders = new();
    public Dictionary<int, ExchangeStake> Stakes = new();
    public ExchangeOffer Offer;
    public List<ExchangeOffer> Offers = new();
    public List<ExchangeText> Log = new();
}

