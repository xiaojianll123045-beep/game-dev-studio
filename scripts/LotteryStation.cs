using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

// Offline lottery model. Day 1 is January 1 of the selected start year.
internal sealed partial class LotteryStation
{
    internal const long LOTTO_PRICE = 2;
    internal const int LOTTO_FRONT_PICKS = 5, LOTTO_FRONT_MAX = 35;
    internal const int LOTTO_BACK_PICKS = 2, LOTTO_BACK_MAX = 12;
    internal const int LOTTO_INTERVAL = 7;
    private const long LOTTO_TOP_PRIZE = 1_000_000;
    private const int LOTTO_OUTCOMES = 21_425_712; // C(35, 5) * C(12, 2)
    private const long LOTTO_FRONT_MASK = (1L << LOTTO_FRONT_MAX) - 1;
    internal const long SCRATCH_PRICE = 5;
    internal const long DRAW_PRICE = 2;
    internal const long DIGIT_PRICE = 3;
    internal const int DIGIT_PICKS = 3;
    internal const long DIGIT_TOP_PRIZE = 1200, DIGIT_PAIR_PRIZE = 50, DIGIT_SINGLE_PRIZE = 6;
    private const int DIGIT_OUTCOMES = 1000;
    internal const int DRAW_PICKS = 3;
    internal const int DRAW_MAX_NUMBER = 15;
    internal const int DRAW_INTERVAL = 7;
    internal const int CLAIM_DAYS = 90;
    internal const int SCRATCH_CELLS = 6;
    internal const int MAX_TICKETS = 200;
    internal const int MAX_BULK_TICKETS = 100;
    // Older saves can contain orders larger than the current purchase limit.
    private const int MAX_SAVED_BATCH_TICKETS = 10_000;
    private const int MAX_BULK_RETAINED = 100_000;
    private const int MAX_BATCHES = 256;
    private const int MAX_PAGE_SIZE = 50;
    private const int MAX_SAVE_LENGTH = 24_000 + MAX_BATCHES * 80 + MAX_BULK_RETAINED * 11;
    private const int BULK_SYMBOL_BITS = SCRATCH_CELLS * 3;

    private const int ALL_CELLS = (1 << SCRATCH_CELLS) - 1;
    private const int SYMBOLS = 6;
    private const int SCRATCH_HEADER_FIELDS = 13 + SYMBOLS;
    private const int LOTTO_HEADER_FIELDS = SCRATCH_HEADER_FIELDS + 2;
    private const int SCRATCH_OUTCOMES = 1_000;
    private const int DRAW_OUTCOMES = 455; // C(15, 3)
    private const long LEGACY_MAX_PURCHASES = long.MaxValue / DIGIT_TOP_PRIZE;
    private const long MAX_PURCHASES = long.MaxValue / LOTTO_TOP_PRIZE;
    internal delegate bool Wallet(long delta, string label);
    internal enum Kind { SCRATCH, DRAW, DIGIT, LOTTO }
    internal static long Price(Kind kind) => kind switch { Kind.SCRATCH => SCRATCH_PRICE, Kind.DIGIT => DIGIT_PRICE, _ => DRAW_PRICE };
    internal static string NameZh(Kind kind) => kind switch { Kind.SCRATCH => "刮刮乐", Kind.DIGIT => "尾号签", Kind.DRAW => "三号签", _ => "体育大乐透" };
    internal static string NameEn(Kind kind) => kind switch { Kind.SCRATCH => "Scratch card", Kind.DIGIT => "Lucky suffix", Kind.DRAW => "Pick three", _ => "Sports Lotto" };
    internal enum Status { SEALED, PENDING, WIN, LOST, CLAIMED, EXPIRED }
    internal enum Code {
        OK, UNAVAILABLE, INVALID_NUMBERS, INVALID_CELL, NOT_FOUND, WRONG_KIND,
        ALREADY_SCRATCHED, NOT_READY, NO_PRIZE, ALREADY_CLAIMED, EXPIRED,
        WALLET_REJECTED, TICKET_LIMIT, INVALID_QUANTITY
    }

    internal sealed class Result {
        internal readonly Code code;
        internal readonly string message;
        internal readonly long ticketId, payout, revealedPrize;
        internal readonly int claimedCount;

        internal Result(Code code, string message, long ticketId) : this(code, message, ticketId, 0, 0, 0) { }

        internal Result(Code code, string message, long ticketId, int claimedCount, long payout) : this(code, message, ticketId, claimedCount, payout, 0) { }

        internal Result(Code code, string message, long ticketId, int claimedCount, long payout, long revealedPrize) {
            this.code = code;
            this.message = message;
            this.ticketId = ticketId;
            this.claimedCount = claimedCount;
            this.payout = payout;
            this.revealedPrize = revealedPrize;
        }

        internal bool Ok() { return code == Code.OK; }
    }

    internal sealed class Prize {
        internal readonly string name;
        internal readonly long amount;
        internal readonly int outcomes, totalOutcomes, matches;

        internal Prize(string name, long amount, int outcomes, int totalOutcomes, int matches) {
            this.name = name;
            this.amount = amount;
            this.outcomes = outcomes;
            this.totalOutcomes = totalOutcomes;
            this.matches = matches;
        }
    }

    // Listed in descending prize order, including the no-prize outcome.
    private static readonly IReadOnlyList<Prize> SCRATCH_PRIZES = Array.AsReadOnly(new Prize[] {
            new Prize("三颗钻石", 500, 1, SCRATCH_OUTCOMES, -1),
            new Prize("三个太阳", 60, 15, SCRATCH_OUTCOMES, -1),
            new Prize("三个月亮", 15, 80, SCRATCH_OUTCOMES, -1),
            new Prize("三颗星星", 5, 300, SCRATCH_OUTCOMES, -1),
            new Prize("未中奖", 0, 604, SCRATCH_OUTCOMES, -1) });

    // The ticket station backs fixed per-ticket prizes. Unsold, unclaimed and
    // expired prizes do not carry over or increase any other ticket’s award.
    private static readonly IReadOnlyList<Prize> DRAW_PRIZES = Array.AsReadOnly(new Prize[] {
            new Prize("中 3 个", 500, 1, DRAW_OUTCOMES, 3),
            new Prize("中 2 个", 5, 36, DRAW_OUTCOMES, 2),
            new Prize("中 1 个", 0, 198, DRAW_OUTCOMES, 1),
            new Prize("中 0 个", 0, 220, DRAW_OUTCOMES, 0) });

    internal static IReadOnlyList<Prize> ScratchPrizes() { return SCRATCH_PRIZES; }
    private static readonly IReadOnlyList<Prize> DIGIT_PRIZES = Array.AsReadOnly(new Prize[] {
            new Prize("三位全中", DIGIT_TOP_PRIZE, 1, DIGIT_OUTCOMES, 3),
            new Prize("仅末两位相同", DIGIT_PAIR_PRIZE, 9, DIGIT_OUTCOMES, 2),
            new Prize("仅末一位相同", DIGIT_SINGLE_PRIZE, 90, DIGIT_OUTCOMES, 1),
            new Prize("末位不同", 0, 900, DIGIT_OUTCOMES, 0) });

    private static readonly long[] LOTTO_AMOUNTS = {
            0, LOTTO_TOP_PRIZE, 100_000, 10_000, 3_000, 300, 200, 100, 15, 5
    };
    private static readonly string[] LOTTO_TIER_NAMES = {
            "未中奖", "一等奖 · 5+2", "二等奖 · 5+1", "三等奖 · 5+0", "四等奖 · 4+2",
            "五等奖 · 4+1", "六等奖 · 3+2", "七等奖 · 4+0", "八等奖 · 3+1 / 2+2",
            "九等奖 · 3+0 / 2+1 / 1+2 / 0+2"
    };
    // Rows are front matches (0 to 5), columns are back matches (0 to 2).
    private static readonly int[,] LOTTO_TIERS = {
            {0, 0, 9}, {0, 0, 9}, {0, 9, 8}, {9, 8, 6}, {7, 5, 4}, {3, 2, 1}
    };
    private static readonly IReadOnlyList<Prize> LOTTO_PRIZES = BuildLottoPrizes();

    private static List<Prize> BuildLottoPrizes() {
        int[] outcomes = new int[LOTTO_AMOUNTS.Length];
        for (int front = 0; front <= LOTTO_FRONT_PICKS; front++) {
            int frontWays = Choose(LOTTO_FRONT_PICKS, front)
                    * Choose(LOTTO_FRONT_MAX - LOTTO_FRONT_PICKS, LOTTO_FRONT_PICKS - front);
            for (int back = 0; back <= LOTTO_BACK_PICKS; back++) {
                int backWays = Choose(LOTTO_BACK_PICKS, back)
                        * Choose(LOTTO_BACK_MAX - LOTTO_BACK_PICKS, LOTTO_BACK_PICKS - back);
                outcomes[LOTTO_TIERS[front, back]] += frontWays * backWays;
            }
        }
        List<Prize> prizes = new();
        for (int tier = 1; tier < LOTTO_AMOUNTS.Length; tier++) {
            prizes.Add(new Prize(LOTTO_TIER_NAMES[tier], LOTTO_AMOUNTS[tier], outcomes[tier], LOTTO_OUTCOMES, -1));
        }
        prizes.Add(new Prize(LOTTO_TIER_NAMES[0], 0, outcomes[0], LOTTO_OUTCOMES, -1));
        return prizes;
    }

    private static int Choose(int n, int k) {
        int result = 1;
        for (int i = 1; i <= k; i++) result = result * (n - i + 1) / i;
        return result;
    }

    internal static IReadOnlyList<Prize> LottoPrizes() { return LOTTO_PRIZES; }
    internal static IReadOnlyList<Prize> DrawPrizes() { return DRAW_PRIZES; }
    internal static IReadOnlyList<Prize> DigitPrizes() { return DIGIT_PRIZES; }

    internal sealed class Statistics {
        internal readonly long purchased, spent, received, claimable;
        internal readonly bool complete;

        internal Statistics(long purchased, long spent, long received, long claimable, bool complete) {
            this.purchased = purchased;
            this.spent = spent;
            this.received = received;
            this.claimable = claimable;
            this.complete = complete;
        }

        internal long Net() { return received - spent; }
    }

    internal sealed class ScratchStatistics {
        internal long purchased, finished, won, received, claimable;
        internal bool complete = true;
        internal readonly long[] symbols = new long[SYMBOLS + 1];

        internal long Spent() { return purchased * SCRATCH_PRICE; }
        internal long Net() { return received - Spent(); }
        internal long SymbolCount(int symbol) { return symbols[symbol]; }

        internal void Add(Entry entry, long prize) {
            purchased++;
            if (entry.openedMask == ALL_CELLS) {
                finished++;
                if (prize > 0) won++;
            }
            if (entry.claimed) received += prize;
            for (int i = 0; i < entry.symbols.Length; i++) {
                if ((entry.openedMask & (1 << i)) != 0) symbols[entry.symbols[i]]++;
            }
        }

        internal ScratchStatistics Copy() {
            ScratchStatistics result = new ScratchStatistics();
            result.purchased = purchased;
            result.finished = finished;
            result.won = won;
            result.received = received;
            result.complete = complete;
            symbols.CopyTo(result.symbols, 0);
            return result;
        }
    }

    internal sealed class Draw {
        internal readonly int day, issue;
        private readonly int[] numbers, backNumbers;

        internal Draw(int day, int issue, int[] numbers) : this(day, issue, numbers, Array.Empty<int>()) { }

        internal Draw(int day, int issue, int[] numbers, int[] backNumbers) {
            this.day = day;
            this.issue = issue;
            this.numbers = numbers;
            this.backNumbers = backNumbers;
        }

        internal int[] Numbers() { return (int[])numbers.Clone(); }
        internal int[] FrontNumbers() { return Numbers(); }
        internal int[] BackNumbers() { return (int[])backNumbers.Clone(); }
    }

    internal sealed class Ticket {
        internal readonly long id, prize;
        internal readonly Kind kind;
        internal readonly Status status;
        internal readonly int purchaseDay, drawDay, issue, claimUntilDay, matches;
        internal readonly int frontMatches, backMatches, prizeTier;
        private readonly int[] numbers, winningNumbers, scratchCells, backNumbers, winningBackNumbers;

        internal Ticket(Entry entry, Status status, long prize, int matches, int issue,
                       int[] numbers, int[] winningNumbers, int[] scratchCells) : this(entry, status, prize, matches, issue, numbers, winningNumbers, scratchCells,
                    Array.Empty<int>(), Array.Empty<int>(), -1, -1, 0) { }

        internal Ticket(Entry entry, Status status, long prize, int matches, int issue,
                       int[] numbers, int[] winningNumbers, int[] scratchCells, int[] backNumbers,
                       int[] winningBackNumbers, int frontMatches, int backMatches, int prizeTier) {
            id = entry.id;
            kind = entry.kind;
            purchaseDay = entry.purchaseDay;
            drawDay = entry.drawDay;
            this.issue = issue;
            claimUntilDay = entry.ClaimUntilDay();
            this.status = status;
            this.prize = prize;
            this.matches = matches;
            this.numbers = numbers;
            this.winningNumbers = winningNumbers;
            this.scratchCells = scratchCells;
            this.backNumbers = backNumbers;
            this.winningBackNumbers = winningBackNumbers;
            this.frontMatches = frontMatches;
            this.backMatches = backMatches;
            this.prizeTier = prizeTier;
        }

        internal int[] FrontNumbers() { return Numbers(); }
        internal int[] BackNumbers() { return (int[])backNumbers.Clone(); }
        internal int[] WinningFrontNumbers() { return WinningNumbers(); }
        internal int[] WinningBackNumbers() { return (int[])winningBackNumbers.Clone(); }
        internal int[] Numbers() { return (int[])numbers.Clone(); }
        internal int[] WinningNumbers() { return (int[])winningNumbers.Clone(); }
        internal int[] ScratchCells() { return (int[])scratchCells.Clone(); }
    }

    internal sealed class Entry {
        internal readonly long id;
        internal readonly Kind kind;
        internal readonly int purchaseDay, drawDay;
        internal readonly long numbersMask;
        internal readonly int[] symbols;
        internal int openedMask;
        internal bool claimed;

        internal Entry(long id, Kind kind, int purchaseDay, int drawDay, long numbersMask, int[] symbols) {
            this.id = id;
            this.kind = kind;
            this.purchaseDay = purchaseDay;
            this.drawDay = drawDay;
            this.numbersMask = numbersMask;
            this.symbols = symbols;
        }

        internal int ClaimUntilDay() {
            int firstDay = kind == Kind.SCRATCH ? purchaseDay : drawDay;
            return (int) Math.Min(int.MaxValue, (long) firstDay + CLAIM_DAYS);
        }
    }

    /** Summary of an order. Won includes all prize tickets, even after claim or expiry. */
    internal sealed class Batch {
        internal readonly long id, spent, received, claimable, totalPrize;
        internal readonly Kind kind;
        internal readonly int quantity, purchaseDay, drawDay, issue, claimUntilDay;
        internal readonly int covered, pending, won, winning, lost, claimed, expired;

        internal Batch(BatchOrder order, int issue, int[] counts, int won, long received,
                      long claimable, long totalPrize) {
            Entry first = order.tickets[0];
            id = first.id;
            kind = first.kind;
            purchaseDay = first.purchaseDay;
            drawDay = first.drawDay;
            claimUntilDay = first.ClaimUntilDay();
            this.issue = issue;
            quantity = order.tickets.Length;
            spent = Price(kind) * quantity;
            this.received = received;
            this.claimable = claimable;
            this.totalPrize = totalPrize;
            this.won = won;
            covered = counts[(int)Status.SEALED];
            pending = counts[(int)Status.PENDING];
            winning = counts[(int)Status.WIN];
            lost = counts[(int)Status.LOST];
            claimed = counts[(int)Status.CLAIMED];
            expired = counts[(int)Status.EXPIRED];
        }

        internal bool CanArchive(bool allowExpired) {
            return covered + pending + winning == 0 && (allowExpired || expired == 0);
        }
    }

    internal sealed class BatchOrder {
        internal readonly Entry[] tickets;
        internal Batch summary;
        internal ScratchStatistics scratchStats;
        internal SortedDictionary<long, long> prizeCounts;
        internal int summaryDay;

        internal BatchOrder(int quantity) { tickets = new Entry[quantity]; }
    }

    private readonly Wallet wallet;
    private readonly Func<bool> canSell;
    private static readonly int[] NO_SYMBOLS = Array.Empty<int>();
    private readonly DrawRandom random;
    private readonly SortedList<long, Entry> entries = new();
    private readonly SortedList<long, BatchOrder> orders = new();
    private int bulkCount;
    private int startYear, day;
    // First scheduled draw for each stream. Zero means this cycle has never started.
    // A recorded cycle fixes ticket outcomes; it grants no permission to sell another ticket.
    private int firstDrawDay, firstDigitDay, firstLottoDay;
    private long drawSeed, nextId;
    // Totals for removed tickets. Retained tickets contribute from their validated records.
    private long archivedCount, archivedSpent, archivedReceived;
    private long archivedLottoCount, archivedLottoReceived;
    private bool legacyHistoryMissing;
    private ScratchStatistics archivedScratch;

    internal LotteryStation(Wallet wallet, long? campaignSeed = null, Func<bool> canSell = null) {
        this.wallet = wallet;
        this.canSell = canSell;
        random = campaignSeed.HasValue ? new DrawRandom(campaignSeed.Value) : new DrawRandom();
        Reset(1, 1);
    }

    internal void Reset(int year, int day) {
        startYear = Math.Max(1, year);
        this.day = Math.Max(1, day);
        firstDrawDay = firstDigitDay = firstLottoDay = 0;
        drawSeed = random.NextLong();
        nextId = 1;
        archivedCount = archivedSpent = archivedReceived = 0;
        archivedLottoCount = archivedLottoReceived = 0;
        legacyHistoryMissing = false;
        archivedScratch = new ScratchStatistics();
        entries.Clear();
        orders.Clear();
        bulkCount = 0;
    }

    internal int Day => day;
    internal int StartYear => startYear;
    /** Draws settle on their scheduled day, even when advance skips several rounds. */
    internal void Advance(int day) {
        this.day = Math.Max(this.day, day);
        if (firstDrawDay == 0 || firstDigitDay == 0 || firstLottoDay == 0) SalesAvailable();
    }

    internal bool SalesAvailable() {
        if (canSell?.Invoke() != true) return false;
        if (day <= int.MaxValue - DRAW_INTERVAL) {
            if (firstDrawDay == 0) firstDrawDay = day + DRAW_INTERVAL;
            if (firstDigitDay == 0) firstDigitDay = day + DRAW_INTERVAL;
            if (firstLottoDay == 0) firstLottoDay = day + LOTTO_INTERVAL;
        }
        return true;
    }

    /** Largest individual prize newly drawn since the booth's previous update. */
    internal long LargestDrawPrizeSince(int previousDay) {
        if (previousDay >= day) return 0;
        // Skip the binder entirely on days without a draw. Inspect only newly drawn orders' tickets.
        if (!DrawOccurredSince(previousDay, firstDrawDay, DRAW_INTERVAL)
                && !DrawOccurredSince(previousDay, firstDigitDay, DRAW_INTERVAL)
                && !DrawOccurredSince(previousDay, firstLottoDay, LOTTO_INTERVAL)) return 0;

        long largest = 0;
        foreach (Entry entry in entries.Values) {
            if (NewlyDrawn(entry, previousDay)) largest = Math.Max(largest, AmountFor(entry, day));
        }
        foreach (BatchOrder order in orders.Values) {
            Entry first = order.tickets[0];
            if (!NewlyDrawn(first, previousDay)) continue;
            long winning = WinningSelection(first, day);
            foreach (Entry entry in order.tickets) {
                largest = Math.Max(largest, SettledPrize(entry, day, winning));
            }
        }
        return largest;
    }

    internal const int ClaimReminderDays = 7;

    internal bool HasUnclaimedDraw(int drawnOn) => HasUnclaimed(t => t.kind != Kind.SCRATCH && t.drawDay == drawnOn);
    internal bool HasUnclaimedDeadline(int deadline) => day <= deadline && HasUnclaimed(t => t.ClaimUntilDay() == deadline);

    private bool HasUnclaimed(Func<Entry, bool> matches)
    {
        bool Wins(Entry ticket, long winning) => !ticket.claimed && matches(ticket) && day <= ticket.ClaimUntilDay() &&
            SettledPrize(ticket, day, winning) > 0;
        if (entries.Values.Any(ticket => matches(ticket) && Wins(ticket, WinningSelection(ticket, day)))) return true;
        return orders.Values.Any(order => matches(order.tickets[0]) &&
            order.tickets.Any(ticket => Wins(ticket, WinningSelection(order.tickets[0], day))));
    }

    internal (SortedDictionary<int, long> Draws, SortedDictionary<int, long> Deadlines) PrizeRemindersSince(int previousDay)
    {
        var draws = new SortedDictionary<int, long>();
        var deadlines = new SortedDictionary<int, long>();
        if (day <= previousDay) return (draws, deadlines);

        bool Due(Entry ticket)
        {
            int deadline = ticket.ClaimUntilDay();
            int reminder = deadline - ClaimReminderDays;
            return day <= deadline && reminder > previousDay && reminder <= day;
        }

        void Count(Entry ticket, long winning)
        {
            if (ticket.claimed) return;
            bool drawn = NewlyDrawn(ticket, previousDay);
            bool due = Due(ticket);
            if (!drawn && !due) return;
            long prize = SettledPrize(ticket, day, winning);
            if (prize <= 0) return;
            if (drawn) draws[ticket.drawDay] = draws.GetValueOrDefault(ticket.drawDay) + prize;
            if (due) deadlines[ticket.ClaimUntilDay()] = deadlines.GetValueOrDefault(ticket.ClaimUntilDay()) + prize;
        }

        foreach (Entry ticket in entries.Values)
            if (NewlyDrawn(ticket, previousDay) || Due(ticket)) Count(ticket, WinningSelection(ticket, day));
        foreach (BatchOrder order in orders.Values)
        {
            Entry first = order.tickets[0];
            if (!NewlyDrawn(first, previousDay) && !Due(first)) continue;
            long winning = WinningSelection(first, day);
            foreach (Entry ticket in order.tickets) Count(ticket, winning);
        }
        return (draws, deadlines);
    }

    private bool DrawOccurredSince(int previousDay, int firstDay, int interval) {
        int next = NextDrawAfter(previousDay, firstDay, interval);
        return next > 0 && next <= day;
    }

    private bool NewlyDrawn(Entry entry, int previousDay) {
        return entry.kind != Kind.SCRATCH && entry.drawDay > previousDay && entry.drawDay <= day;
    }

    internal int NextDrawDay() {
        return SalesAvailable() ? NextDrawAfter(day, firstDrawDay) : 0;
    }

    internal int NextDigitDay() {
        return SalesAvailable() ? NextDrawAfter(day, firstDigitDay) : 0;
    }

    internal int NextDigitIssue() {
        int next = NextDigitDay();
        return next == 0 ? 0 : Issue(next, firstDigitDay);
    }

    internal int NextLottoDay() {
        return SalesAvailable() ? NextDrawAfter(day, firstLottoDay, LOTTO_INTERVAL) : 0;
    }

    internal int NextLottoIssue() {
        int next = NextLottoDay();
        return next == 0 ? 0 : LottoIssue(next);
    }

    private int LottoIssue(int drawDay) { return 1 + (drawDay - firstLottoDay) / LOTTO_INTERVAL; }

    private static int NextDrawAfter(int soldOn, int firstDay) {
        return NextDrawAfter(soldOn, firstDay, DRAW_INTERVAL);
    }

    private static int NextDrawAfter(int soldOn, int firstDay, int interval) {
        if (firstDay == 0) return 0;
        long next = soldOn < firstDay ? firstDay : (long) soldOn + interval - (soldOn - firstDay) % interval;
        return next <= int.MaxValue ? (int) next : 0;
    }

    private static int Issue(int drawDay, int firstDay) {
        return 1 + (drawDay - firstDay) / DRAW_INTERVAL;
    }

    private static int LatestDrawDay(int day, int firstDay) {
        return day - (day - firstDay) % DRAW_INTERVAL;
    }

    internal Draw LatestLottoDraw() {
        if (firstLottoDay == 0 || day < firstLottoDay) return null;
        int drawnOn = day - (day - firstLottoDay) % LOTTO_INTERVAL;
        int issue = LottoIssue(drawnOn);
        long winning = WinningLotto(issue);
        return new Draw(drawnOn, issue, NumbersFromMask(LottoFront(winning)), NumbersFromMask(LottoBack(winning)));
    }

    internal Draw LatestDraw() {
        if (firstDrawDay == 0 || day < firstDrawDay) return null;
        int drawnOn = LatestDrawDay(day, firstDrawDay);
        return new Draw(drawnOn, Issue(drawnOn, firstDrawDay), NumbersFromMask(WinningMask(drawnOn)));
    }

    internal Draw LatestDigitDraw() {
        if (firstDigitDay == 0 || day < firstDigitDay) return null;
        int drawnOn = LatestDrawDay(day, firstDigitDay);
        int issue = Issue(drawnOn, firstDigitDay);
        return new Draw(drawnOn, issue, Digits(WinningDigits(issue)));
    }

    internal List<Ticket> Tickets() {
        List<Ticket> snapshots = new(entries.Count);
        foreach (Entry entry in entries.Values) snapshots.Add(Snapshot(entry));
        snapshots.Reverse();
        return snapshots;
    }

    internal Ticket GetTicket(long id) {
        Entry entry = FindTicket(id);
        return entry == null ? null : Snapshot(entry);
    }

    private Entry FindTicket(long id) {
        Entry single = entries.GetValueOrDefault(id);
        if (single != null) return single;
        BatchOrder order = OrderForTicket(id);
        return order == null ? null : order.tickets[(int) (id - order.tickets[0].id)];
    }
    private BatchOrder OrderForTicket(long id) {
        int i = orders.IndexOfKey(id);
        if (i < 0) {
            int lo = 0, hi = orders.Count;
            while (lo < hi) {
                int mid = lo + (hi - lo) / 2;
                if (orders.Keys[mid] <= id) lo = mid + 1; else hi = mid;
            }
            i = lo - 1;
        }
        return i >= 0 && id - orders.Keys[i] < orders.Values[i].tickets.Length ? orders.Values[i] : null;
    }
    internal Batch GetBatch(long id) {
        BatchOrder order = orders.GetValueOrDefault(id);
        return order == null ? null : Summarize(order);
    }

    internal int BatchCount(Kind? kind) { return CountBatches(kind, false); }

    internal int ClaimableBatchCount() { return CountBatches(null, true); }

    internal int CountBatches(Kind? kind, bool onlyClaimable) {
        if (kind == null && !onlyClaimable) return orders.Count;
        int count = 0;
        foreach (BatchOrder order in orders.Values) {
            if (MatchesBatch(order, kind, onlyClaimable)) count++;
        }
        return count;
    }

    internal List<Batch> Batches(Kind? kind, int offset, int limit) {
        return Batches(kind, offset, limit, false);
    }

    internal List<Batch> Batches(Kind? kind, int offset, int limit, bool descending) {
        return BatchPage(kind, false, offset, limit, descending);
    }

    internal List<Batch> ClaimableBatches(int offset, int limit) {
        return ClaimableBatches(offset, limit, false);
    }

    internal List<Batch> ClaimableBatches(int offset, int limit, bool descending) {
        return BatchPage(null, true, offset, limit, descending);
    }

    internal List<Batch> BatchPage(Kind? kind, bool onlyClaimable, int offset, int limit, bool descending) {
        if (offset < 0 || limit <= 0) return new();
        var rows = orders.Values.Reverse().Where(o => MatchesBatch(o, kind, onlyClaimable)).Select(Summarize);
        if (descending) rows = rows.OrderByDescending(b => onlyClaimable ? b.claimable : b.totalPrize);
        return rows.Skip(offset).Take(Math.Min(limit, MAX_PAGE_SIZE)).ToList();
    }

    private bool MatchesBatch(BatchOrder order, Kind? kind, bool onlyClaimable) {
        return (kind == null || order.tickets[0].kind == kind) && (!onlyClaimable || Summarize(order).winning > 0);
    }

    internal List<Ticket> BatchTickets(long batchId, int offset, int limit) {
        return BatchTickets(batchId, null, offset, limit);
    }

    internal List<Ticket> BatchClaimableTickets(long batchId, int offset, int limit) {
        return BatchTickets(batchId, Status.WIN, offset, limit);
    }

    internal List<Ticket> BatchClaimableTickets(long batchId, int offset, int limit, bool descending) {
        return BatchTickets(batchId, Status.WIN, offset, limit, descending);
    }

    internal List<Ticket> BatchTickets(long batchId, int offset, int limit, bool descending) {
        return BatchTickets(batchId, null, offset, limit, descending);
    }

    internal List<Ticket> BatchTickets(long batchId, Status? filter, int offset, int limit) {
        return BatchTickets(batchId, filter, offset, limit, false);
    }

    internal List<Ticket> BatchTickets(long batchId, Status? filter, int offset, int limit, bool descending) {
        BatchOrder order = orders.GetValueOrDefault(batchId);
        if (order == null || offset < 0 || offset >= order.tickets.Length || limit <= 0) return new();
        int size = Math.Min(limit, MAX_PAGE_SIZE);
        if (descending) return SortedTicketPage(order, filter, offset, size);
        List<Ticket> page = new(size);
        int first = filter == null ? offset : 0;
        long winning = filter == null ? 0 : WinningSelection(order.tickets[0], day);
        for (int index = first; index < order.tickets.Length; index++) {
            Entry ticket = order.tickets[index];
            if (filter != null && (GetStatus(ticket, SettledPrize(ticket, day, winning)) != filter || offset-- > 0)) continue;
            page.Add(Snapshot(ticket));
            if (page.Count == size) break;
        }
        return page;
    }

    private List<Ticket> SortedTicketPage(BatchOrder order, Status? filter, int offset, int size) {
        long winning = WinningSelection(order.tickets[0], day);
        return order.tickets.Select(e => (entry: e, amount: SettledPrize(e, day, winning)))
            .Where(x => filter == null || GetStatus(x.entry, x.amount) == filter)
            .OrderByDescending(x => x.amount).Skip(offset).Take(size).Select(x => Snapshot(x.entry)).ToList();
    }

    /** Outcomes for retained singles and orders, with the largest amount first. */
    internal SortedDictionary<long, long> PrizeCounts() {
        SortedDictionary<long, long> counts = NewHistogram();
        foreach (Entry entry in entries.Values) {
            if (HasKnownOutcome(entry)) AddPrizeCount(counts, AmountFor(entry, day), 1);
        }
        foreach (BatchOrder order in orders.Values) {
            Summarize(order);
            foreach (var count in order.prizeCounts) {
                AddPrizeCount(counts, count.Key, count.Value);
            }
        }
        return counts;
    }

    internal SortedDictionary<long, long> BatchPrizeCounts(long batchId) {
        BatchOrder order = orders.GetValueOrDefault(batchId);
        if (order == null) return NewHistogram();
        Summarize(order);
        return order.prizeCounts;
    }

    private bool HasKnownOutcome(Entry entry) {
        return entry.kind == Kind.SCRATCH ? entry.openedMask == ALL_CELLS : day >= entry.drawDay;
    }

    private static void AddPrizeCount(SortedDictionary<long, long> counts, long prize, long count) {
        counts[prize] = counts.GetValueOrDefault(prize) + count;
    }

    private Batch Summarize(BatchOrder order) {
        if (order.summary != null && order.summaryDay == day) return order.summary;
        Entry first = order.tickets[0];
        long winning = WinningSelection(first, day);
        int[] counts = new int[Enum.GetValues<Status>().Length];
        int won = 0;
        long received = 0, claimable = 0, totalPrize = 0;
        SortedDictionary<long, long> prizeCounts = NewHistogram();
        ScratchStatistics scratch = first.kind == Kind.SCRATCH ? new ScratchStatistics() : null;
        foreach (Entry entry in order.tickets) {
            long prize = SettledPrize(entry, day, winning);
            Status status = GetStatus(entry, prize);
            counts[(int)status]++;
            if (prize > 0) won++;
            totalPrize += prize;
            if (HasKnownOutcome(entry)) AddPrizeCount(prizeCounts, prize, 1);
            if (status == Status.CLAIMED) received += prize;
            if (status == Status.WIN) claimable += prize;
            if (scratch != null) scratch.Add(entry, prize);
        }
        order.scratchStats = scratch;
        order.prizeCounts = prizeCounts;
        order.summaryDay = day;
        order.summary = new Batch(order, TicketIssue(first), counts, won, received, claimable, totalPrize);
        return order.summary;
    }

    /** Removes settled tickets from the binder while preserving lifetime statistics. */
    internal int ClearSettledTickets() {
        int count = 0;
        foreach (Entry entry in entries.Values.ToArray()) {
            long prize = AmountFor(entry, day);
            Status status = GetStatus(entry, prize);
            if (status != Status.LOST && status != Status.CLAIMED) continue;
            Archive(entry, prize);
            entries.Remove(entry.id);
            count++;
        }
        return count + ArchiveSettledBatches(false, false);
    }

    internal int ClearableBatchCount() {
        int count = 0;
        foreach (BatchOrder order in orders.Values) {
            if (Summarize(order).CanArchive(true)) count++;
        }
        return count;
    }

    internal bool CanClearBatch(long id) {
        BatchOrder order = orders.GetValueOrDefault(id);
        return order != null && Summarize(order).CanArchive(true);
    }

    internal bool ClearSettledBatch(long id) {
        BatchOrder order = orders.GetValueOrDefault(id);
        if (order == null || !Summarize(order).CanArchive(true)) return false;
        ArchiveBatch(order);
        orders.Remove(id);
        return true;
    }

    /** Removes orders with no pending, unopened, or claimable tickets left to handle. */
    internal int ClearSettledBatches() { return ArchiveSettledBatches(true, true); }

    private int ArchiveSettledBatches(bool allowExpired, bool countOrders) {
        int count = 0;
        foreach (BatchOrder order in orders.Values.ToArray()) {
            if (!Summarize(order).CanArchive(allowExpired)) continue;
            ArchiveBatch(order);
            orders.Remove(order.tickets[0].id);
            count += countOrders ? 1 : order.tickets.Length;
        }
        return count;
    }

    internal Statistics GetStatistics() {
        long spent = archivedSpent, received = archivedReceived, claimable = 0;
        foreach (Entry entry in entries.Values) {
            spent += Price(entry.kind);
            long prize = AmountFor(entry, day);
            if (entry.claimed) received += prize;
            else if (GetStatus(entry, prize) == Status.WIN) claimable += prize;
        }
        foreach (BatchOrder order in orders.Values) {
            Batch batch = Summarize(order);
            spent += batch.spent;
            received += batch.received;
            claimable += batch.claimable;
        }
        return new Statistics(archivedCount + entries.Count + bulkCount, spent, received, claimable, !legacyHistoryMissing);
    }

    internal Statistics LottoStatistics() {
        long count = archivedLottoCount, received = archivedLottoReceived, claimable = 0;
        foreach (Entry entry in entries.Values) {
            if (entry.kind != Kind.LOTTO) continue;
            count++;
            long prize = AmountFor(entry, day);
            if (entry.claimed) received += prize;
            else if (GetStatus(entry, prize) == Status.WIN) claimable += prize;
        }
        foreach (BatchOrder order in orders.Values) {
            if (order.tickets[0].kind != Kind.LOTTO) continue;
            Batch batch = Summarize(order);
            count += batch.quantity;
            received += batch.received;
            claimable += batch.claimable;
        }
        // All saves that can contain Lotto also track its archive totals.
        return new Statistics(count, count * LOTTO_PRICE, received, claimable, true);
    }

    internal ScratchStatistics GetScratchStatistics() {
        ScratchStatistics result = archivedScratch.Copy();
        foreach (Entry entry in entries.Values) {
            if (entry.kind != Kind.SCRATCH) continue;
            long prize = AmountFor(entry, day);
            result.Add(entry, prize);
            if (GetStatus(entry, prize) == Status.WIN) result.claimable += prize;
        }
        foreach (BatchOrder order in orders.Values) {
            if (order.tickets[0].kind != Kind.SCRATCH) continue;
            Batch batch = Summarize(order);
            result.purchased += batch.quantity;
            result.finished += order.scratchStats.finished;
            result.won += batch.won;
            result.received += batch.received;
            result.claimable += batch.claimable;
            for (int symbol = 1; symbol <= SYMBOLS; symbol++) result.symbols[symbol] += order.scratchStats.symbols[symbol];
        }
        return result;
    }

    private Ticket Snapshot(Entry entry) {
        if (entry.kind == Kind.LOTTO) return LottoSnapshot(entry);
        int issue = TicketIssue(entry);
        bool drawn = issue != 0 && day >= entry.drawDay;
        bool digit = entry.kind == Kind.DIGIT;
        int winning = drawn ? (digit ? WinningDigits(issue) : WinningMask(entry.drawDay)) : 0;
        int matches = drawn ? Matches(entry, winning) : -1;
        long prize = entry.kind == Kind.SCRATCH ? AmountFor(entry, day) : DrawPrize(entry.kind, matches);
        int[] cells = new int[entry.symbols.Length];
        for (int i = 0; i < cells.Length; i++) {
            if ((entry.openedMask & (1 << i)) != 0) cells[i] = entry.symbols[i];
        }
        return new Ticket(entry, GetStatus(entry, prize), prize, matches, issue,
                digit ? Digits((int) entry.numbersMask) : NumbersFromMask(entry.numbersMask),
                digit && drawn ? Digits(winning) : NumbersFromMask(winning), cells);
    }

    private Ticket LottoSnapshot(Entry entry) {
        int issue = LottoIssue(entry.drawDay);
        bool drawn = day >= entry.drawDay;
        long winning = drawn ? WinningLotto(issue) : 0;
        long matched = entry.numbersMask & winning;
        int frontMatches = drawn ? LottoFrontMatches(matched) : -1;
        int backMatches = drawn ? LottoBackMatches(matched) : -1;
        int tier = drawn ? LOTTO_TIERS[frontMatches, backMatches] : 0;
        long prize = LOTTO_AMOUNTS[tier];
        return new Ticket(entry, GetStatus(entry, prize), prize, drawn ? frontMatches + backMatches : -1, issue,
                NumbersFromMask(LottoFront(entry.numbersMask)), NumbersFromMask(LottoFront(winning)), Array.Empty<int>(),
                NumbersFromMask(LottoBack(entry.numbersMask)), NumbersFromMask(LottoBack(winning)),
                frontMatches, backMatches, tier);
    }

    private int TicketIssue(Entry entry) {
        switch (entry.kind) {
            case Kind.SCRATCH: return 0;
            case Kind.DRAW: return Issue(entry.drawDay, firstDrawDay);
            case Kind.DIGIT: return Issue(entry.drawDay, firstDigitDay);
            case Kind.LOTTO: return LottoIssue(entry.drawDay);
            default: throw new ArgumentOutOfRangeException(null, "Unexpected value: " + entry.kind);
        }
    }

    private long WinningSelection(Entry entry, int settledDay) {
        if (settledDay < entry.drawDay) return 0;
        switch (entry.kind) {
            case Kind.SCRATCH: return 0;
            case Kind.DRAW: return WinningMask(entry.drawDay);
            case Kind.DIGIT: return WinningDigits(TicketIssue(entry));
            case Kind.LOTTO: return WinningLotto(TicketIssue(entry));
            default: throw new ArgumentOutOfRangeException(null, "Unexpected value: " + entry.kind);
        }
    }

    private long AmountFor(Entry entry, int settledDay) {
        return SettledPrize(entry, settledDay, WinningSelection(entry, settledDay));
    }

    private static long SettledPrize(Entry entry, int settledDay, long winning) {
        if (entry.kind == Kind.SCRATCH) return entry.openedMask == ALL_CELLS ? ScratchPrize(entry.symbols) : 0;
        if (settledDay < entry.drawDay) return 0;
        if (entry.kind == Kind.LOTTO) {
            long matched = entry.numbersMask & winning;
            return LOTTO_AMOUNTS[LOTTO_TIERS[LottoFrontMatches(matched), LottoBackMatches(matched)]];
        }
        return DrawPrize(entry.kind, Matches(entry, (int) winning));
    }

    private static int Matches(Entry entry, int winning) {
        if (entry.kind == Kind.DRAW) return Bits(entry.numbersMask & winning);
        if (entry.numbersMask == winning) return 3;
        if (entry.numbersMask % 100 == winning % 100) return 2;
        return entry.numbersMask % 10 == winning % 10 ? 1 : 0;
    }

    private static long DrawPrize(Kind kind, int matches) {
        if (matches < 0) return 0;
        return (kind == Kind.DIGIT ? DIGIT_PRIZES : DRAW_PRIZES)[3 - matches].amount;
    }

    private Status GetStatus(Entry entry, long prize) {
        if (entry.claimed) return Status.CLAIMED;
        if (entry.kind != Kind.SCRATCH && day < entry.drawDay) return Status.PENDING;
        bool expired = day > entry.ClaimUntilDay();
        if (entry.kind == Kind.SCRATCH && entry.openedMask != ALL_CELLS) {
            return expired ? Status.EXPIRED : Status.SEALED;
        }
        if (prize == 0) return Status.LOST;
        return expired ? Status.EXPIRED : Status.WIN;
    }

    internal Result BuyScratch() {
        if (!SalesAvailable()) return Outcome(Code.UNAVAILABLE, "刮刮乐尚未开放。", 0);
        return Purchase(Kind.SCRATCH, 0, 0);
    }

    internal int[] QuickPick() { return NumbersFromMask(RandomMask(random)); }

    internal Result BuyQuickPick() {
        int drawDay = NextDrawDay();
        if (drawDay == 0) return Outcome(Code.UNAVAILABLE, "当前没有可购买的开奖期。", 0);
        return Purchase(Kind.DRAW, drawDay, RandomMask(random));
    }

    internal Result BuyDraw(params int[] numbers) {
        int drawDay = NextDrawDay();
        if (drawDay == 0) return Outcome(Code.UNAVAILABLE, "当前没有可购买的开奖期。", 0);
        long mask = SelectionMask(numbers, DRAW_PICKS, DRAW_MAX_NUMBER);
        if (mask == 0) return Outcome(Code.INVALID_NUMBERS, "请选择 1 到 15 中的 3 个不同号码。", 0);
        return Purchase(Kind.DRAW, drawDay, mask);
    }

    internal int[] QuickPickDigits() { return Digits(random.NextInt(DIGIT_OUTCOMES)); }

    internal Result BuyDigit(params int[] digits) {
        int drawDay = NextDigitDay();
        if (drawDay == 0) return Outcome(Code.UNAVAILABLE, "尾号签当前没有可购买的期次。", 0);
        if (digits == null || digits.Length != DIGIT_PICKS) {
            return Outcome(Code.INVALID_NUMBERS, "请输入三个 0 到 9 的数字。", 0);
        }
        int number = 0;
        foreach (int digit in digits) {
            if (digit < 0 || digit > 9) return Outcome(Code.INVALID_NUMBERS, "请输入三个 0 到 9 的数字。", 0);
            number = number * 10 + digit;
        }
        return Purchase(Kind.DIGIT, drawDay, number);
    }

    internal int[][] QuickPickLotto() {
        long selection = RandomLotto(random);
        return new int[][]{NumbersFromMask(LottoFront(selection)), NumbersFromMask(LottoBack(selection))};
    }

    internal Result BuyLotto(int[] front, int[] back) {
        int drawDay = NextLottoDay();
        if (drawDay == 0) return Outcome(Code.UNAVAILABLE, "体育大乐透当前没有可购买的期次。", 0);
        long frontMask = SelectionMask(front, LOTTO_FRONT_PICKS, LOTTO_FRONT_MAX);
        long backMask = SelectionMask(back, LOTTO_BACK_PICKS, LOTTO_BACK_MAX);
        if (frontMask == 0 || backMask == 0) {
            return Outcome(Code.INVALID_NUMBERS, "前区请选择 1 到 35 的 5 个不同号码，后区请选择 1 到 12 的 2 个不同号码。", 0);
        }
        return Purchase(Kind.LOTTO, drawDay, frontMask | (backMask << LOTTO_FRONT_MAX));
    }

    internal Result BuyBulk(Kind kind, int quantity) {
        if (quantity < 1 || quantity > MAX_BULK_TICKETS) {
            return Outcome(Code.INVALID_QUANTITY, "每批可购买 1 至 " + MAX_BULK_TICKETS + " 张票。", 0);
        }
        if (!Enum.IsDefined(kind)) return Outcome(Code.WRONG_KIND, "无效的票种。", 0);
        int drawDay = 0;
        bool available;
        switch (kind) {
            case Kind.SCRATCH: available = SalesAvailable(); break;
            case Kind.DRAW: available = (drawDay = NextDrawDay()) != 0; break;
            case Kind.DIGIT: available = (drawDay = NextDigitDay()) != 0; break;
            case Kind.LOTTO: available = (drawDay = NextLottoDay()) != 0; break;
            default: throw new ArgumentOutOfRangeException(null, "Unexpected value: " + kind);
        }
        if (!available) return Outcome(Code.UNAVAILABLE, "当前没有可购买的" + NameZh(kind) + "。", 0);
        if (nextId > MAX_PURCHASES - quantity + 1) return Outcome(Code.TICKET_LIMIT, "票号已达上限。", 0);

        int retained = bulkCount;
        int orderCount = orders.Count;
        List<BatchOrder> removable = new();
        if (retained + quantity > MAX_BULK_RETAINED || orderCount >= MAX_BATCHES) {
            foreach (BatchOrder candidate in orders.Values) {
                if (!Summarize(candidate).CanArchive(true)) continue;
                removable.Add(candidate);
                retained -= candidate.tickets.Length;
                orderCount--;
                if (retained + quantity <= MAX_BULK_RETAINED && orderCount < MAX_BATCHES) break;
            }
        }
        if (retained + quantity > MAX_BULK_RETAINED || orderCount >= MAX_BATCHES) {
            return Outcome(Code.TICKET_LIMIT, "批量票夹已满，请先处理已有批次。", 0);
        }
        // Stage every ticket before charging. A rejected wallet transfer leaves the binder and IDs untouched.
        long id = nextId;
        BatchOrder order = new BatchOrder(quantity);
        for (int index = 0; index < quantity; index++) {
            order.tickets[index] = NewTicket(id + index, kind, drawDay, BulkSelection(kind));
        }
        string label = "票站·批量购买" + NameZh(kind) + " ×" + quantity;
        if (!wallet(-Price(kind) * quantity, label)) {
            return Outcome(Code.WALLET_REJECTED, "现金不足，批量购票未完成。", 0);
        }
        foreach (BatchOrder archived in removable) {
            ArchiveBatch(archived);
            orders.Remove(archived.tickets[0].id);
        }
        orders.Add(id, order);
        nextId += quantity;
        bulkCount += quantity;
        return Outcome(Code.OK, "已购买 " + quantity + " 张" + NameZh(kind) + "。", id);
    }

    private long BulkSelection(Kind kind) {
        switch (kind) {
            case Kind.SCRATCH: return 0;
            case Kind.DRAW: return RandomMask(random);
            case Kind.DIGIT: return random.NextInt(DIGIT_OUTCOMES);
            case Kind.LOTTO: return RandomLotto(random);
            default: throw new ArgumentOutOfRangeException(null, "Unexpected value: " + kind);
        }
    }

    private Entry NewTicket(long id, Kind kind, int drawDay, long number) {
        return new Entry(id, kind, day, drawDay, number, kind == Kind.SCRATCH ? ScratchSymbols() : NO_SYMBOLS);
    }

    private Result Purchase(Kind kind, int drawDay, long number) {
        Entry removable = null;
        if (entries.Count >= MAX_TICKETS) {
            foreach (Entry candidate in entries.Values) {
                Status status = GetStatus(candidate, AmountFor(candidate, day));
                if (status == Status.CLAIMED || status == Status.EXPIRED || status == Status.LOST) {
                    removable = candidate;
                    break;
                }
            }
            if (removable == null) return Outcome(Code.TICKET_LIMIT, "票夹已满，请先处理已有票券。", 0);
        }
        if (nextId > MAX_PURCHASES) return Outcome(Code.TICKET_LIMIT, "票号已达上限。", 0);
        string label = "票站·购买" + NameZh(kind);
        if (!wallet(-Price(kind), label)) {
            return Outcome(Code.WALLET_REJECTED, "现金不足，购票未完成。", 0);
        }
        if (removable != null) {
            Archive(removable, AmountFor(removable, day));
            entries.Remove(removable.id);
        }
        Entry entry = NewTicket(nextId++, kind, drawDay, number);
        entries.Add(entry.id, entry);
        return Outcome(Code.OK, "购票成功。", entry.id);
    }

    private void ArchiveBatch(BatchOrder order) {
        long winning = WinningSelection(order.tickets[0], day);
        foreach (Entry entry in order.tickets) Archive(entry, SettledPrize(entry, day, winning));
        bulkCount -= order.tickets.Length;
    }

    private void Archive(Entry entry, long prize) {
        archivedCount++;
        archivedSpent += Price(entry.kind);
        if (entry.claimed) archivedReceived += prize;
        if (entry.kind == Kind.SCRATCH) archivedScratch.Add(entry, prize);
        if (entry.kind == Kind.LOTTO) {
            archivedLottoCount++;
            if (entry.claimed) archivedLottoReceived += prize;
        }
    }

    internal Result Scratch(long id, int cell) {
        if (cell < 0 || cell >= SCRATCH_CELLS) return Outcome(Code.INVALID_CELL, "无效的刮开位置。", id);
        return Reveal(id, 1 << cell);
    }

    internal Result Scratch(long id) { return Reveal(id, ALL_CELLS); }

    private Result Reveal(long id, int mask) {
        Entry entry = FindTicket(id);
        if (entry == null) return Outcome(Code.NOT_FOUND, "找不到这张票。", id);
        if (entry.kind != Kind.SCRATCH) return Outcome(Code.WRONG_KIND, "这张票无法刮开。", id);
        if ((entry.openedMask & mask) == mask) return Outcome(Code.ALREADY_SCRATCHED, "这里已经刮开。", id);
        if (day > entry.ClaimUntilDay()) return Outcome(Code.EXPIRED, "这张票已过期。", id);
        entry.openedMask |= mask;
        InvalidateBatch(id);
        long revealedPrize = entry.openedMask == ALL_CELLS ? ScratchPrize(entry.symbols) : 0;
        return new Result(Code.OK, "已刮开。", id, 0, 0, revealedPrize);
    }

    internal Result Claim(long id) {
        Entry entry = FindTicket(id);
        if (entry == null) return Outcome(Code.NOT_FOUND, "找不到这张票。", id);
        Ticket ticket = Snapshot(entry);
        switch (ticket.status) {
            case Status.CLAIMED: return Outcome(Code.ALREADY_CLAIMED, "这张票已经兑过奖。", id);
            case Status.EXPIRED: return Outcome(Code.EXPIRED, "这张票已过兑奖期。", id);
            case Status.SEALED: return Outcome(Code.NOT_READY, "请先刮开所有格子。", id);
            case Status.PENDING: return Outcome(Code.NOT_READY, "本期尚未开奖。", id);
            case Status.LOST: return Outcome(Code.NO_PRIZE, "这张票未中奖。", id);
            case Status.WIN:
                string label = "票站·" + NameZh(entry.kind) + "兑奖";
                if (!wallet(ticket.prize, label)) {
                    return Outcome(Code.WALLET_REJECTED, "现金账户无法入账，可在兑奖期内重试。", id);
                }
                entry.claimed = true;
                InvalidateBatch(id);
                return new Result(Code.OK, "已领到 " + ticket.prize + " 游戏币。", id, 1, ticket.prize);
            default: throw new ArgumentOutOfRangeException(null, "Unexpected value: " + ticket.status);
        }
    }

    private void InvalidateBatch(long ticketId) {
        BatchOrder order = OrderForTicket(ticketId);
        if (order != null) order.summary = null;
    }

    internal Result ScratchBatch(long id) {
        BatchOrder order = orders.GetValueOrDefault(id);
        if (order == null) return Outcome(Code.NOT_FOUND, "找不到这个批次。", id);
        Entry first = order.tickets[0];
        if (first.kind != Kind.SCRATCH) return Outcome(Code.WRONG_KIND, "这个批次无法刮开。", id);
        if (day > first.ClaimUntilDay()) return Outcome(Code.EXPIRED, "这个批次已过期。", id);
        int opened = 0;
        long revealedPrize = 0;
        foreach (Entry entry in order.tickets) {
            if (entry.openedMask == ALL_CELLS) continue;
            entry.openedMask = ALL_CELLS;
            revealedPrize += ScratchPrize(entry.symbols);
            opened++;
        }
        if (opened == 0) return Outcome(Code.ALREADY_SCRATCHED, "这个批次已全部刮开。", id);
        order.summary = null;
        return new Result(Code.OK, "已刮开 " + opened + " 张票。", id, 0, 0, revealedPrize);
    }

    internal Result ClaimBatch(long id) {
        BatchOrder order = orders.GetValueOrDefault(id);
        if (order == null) return Outcome(Code.NOT_FOUND, "找不到这个批次。", id);
        Batch batch = Summarize(order);
        if (batch.winning == 0) {
            if (batch.pending > 0 || batch.covered > 0) return Outcome(Code.NOT_READY, "这个批次暂无可兑奖票。", id);
            if (batch.expired > 0) return Outcome(Code.EXPIRED, "这个批次已过兑奖期。", id);
            if (batch.claimed > 0) return Outcome(Code.ALREADY_CLAIMED, "这个批次已领完奖金。", id);
            return Outcome(Code.NO_PRIZE, "这个批次未中奖。", id);
        }
        if (!wallet(batch.claimable, "票站·" + NameZh(batch.kind) + "批量兑奖 ×" + batch.winning)) {
            return Outcome(Code.WALLET_REJECTED, "现金账户无法入账，可在兑奖期内重试。", id);
        }
        MarkBatchClaimed(order);
        return ClaimedResult(id, batch.winning, batch.claimable);
    }

    /** Redeems all eligible singles and orders with one wallet transfer. */
    internal Result ClaimAll() {
        List<Entry> winningSingles = new();
        List<BatchOrder> winningOrders = new();
        long payout = 0;
        foreach (Entry entry in entries.Values) {
            long prize = AmountFor(entry, day);
            if (GetStatus(entry, prize) != Status.WIN) continue;
            winningSingles.Add(entry);
            payout += prize;
        }
        int count = winningSingles.Count;
        foreach (BatchOrder order in orders.Values) {
            Batch batch = Summarize(order);
            if (batch.winning == 0) continue;
            winningOrders.Add(order);
            count += batch.winning;
            payout += batch.claimable;
        }
        if (count == 0) return Outcome(Code.NO_PRIZE, "暂无可兑奖票。", 0);
        if (!wallet(payout, "票站·一键兑奖 ×" + count)) {
            return Outcome(Code.WALLET_REJECTED, "现金账户无法入账，可在兑奖期内重试。", 0);
        }
        foreach (Entry entry in winningSingles) entry.claimed = true;
        foreach (BatchOrder order in winningOrders) MarkBatchClaimed(order);
        return ClaimedResult(0, count, payout);
    }

    private void MarkBatchClaimed(BatchOrder order) {
        long winning = WinningSelection(order.tickets[0], day);
        foreach (Entry ticket in order.tickets) {
            if (GetStatus(ticket, SettledPrize(ticket, day, winning)) == Status.WIN) ticket.claimed = true;
        }
        order.summary = null;
    }

    private static Result ClaimedResult(long id, int count, long payout) {
        return new Result(Code.OK, "已兑 " + count + " 张票，共领取 " + payout + " 游戏币。", id, count, payout);
    }

    private static Result Outcome(Code code, string message, long id) { return new Result(code, message, id); }

    private static long SelectionMask(int[] numbers, int picks, int maxNumber) {
        if (numbers == null || numbers.Length != picks) return 0;
        long mask = 0;
        foreach (int number in numbers) {
            if (number < 1 || number > maxNumber) return 0;
            mask |= 1L << (number - 1);
        }
        return Bits(mask) == picks ? mask : 0;
    }

    private static int[] NumbersFromMask(long mask) {
        int[] numbers = new int[Bits(mask)];
        for (int i = 0; i < numbers.Length; i++) {
            numbers[i] = BitOperations.TrailingZeroCount((ulong)mask) + 1;
            mask &= mask - 1;
        }
        return numbers;
    }

    private static long LottoFront(long packed) { return packed & LOTTO_FRONT_MASK; }
    private static long LottoBack(long packed) { return packed >>> LOTTO_FRONT_MAX; }
    private static int LottoFrontMatches(long matched) { return Bits(LottoFront(matched)); }
    private static int LottoBackMatches(long matched) { return Bits(LottoBack(matched)); }

    private static long RandomLotto(DrawRandom rng) {
        long front = RandomSelection(rng, LOTTO_FRONT_PICKS, LOTTO_FRONT_MAX);
        long back = RandomSelection(rng, LOTTO_BACK_PICKS, LOTTO_BACK_MAX);
        return front | (back << LOTTO_FRONT_MAX);
    }

    private static long RandomSelection(DrawRandom rng, int picks, int maxNumber) {
        long mask = 0;
        while (Bits(mask) < picks) mask |= 1L << rng.NextInt(maxNumber);
        return mask;
    }

    private long WinningLotto(int issue) {
        // Dedicated save-stable stream, independent of quick picks and other draw games.
        long seed = drawSeed ^ (0x632be59bd9b4e019L * issue);
        seed = (seed ^ (seed >>> 30)) * unchecked((long)0xbf58476d1ce4e5b9UL);
        seed = (seed ^ (seed >>> 27)) * unchecked((long)0x94d049bb133111ebUL);
        return RandomLotto(new DrawRandom(seed ^ (seed >>> 31)));
    }

    private static int RandomMask(DrawRandom rng) {
        int mask = 0;
        while (Bits(mask) < DRAW_PICKS) mask |= 1 << rng.NextInt(DRAW_MAX_NUMBER);
        return mask;
    }

    private int WinningMask(int drawDay) {
        // Map each round to an independent stream. Extra quick picks, purchases and reloads
        // cannot change a round's numbers. Keep this mapping stable for the save version.
        long seed = drawSeed + drawDay * unchecked((long)0x9e3779b97f4a7c15UL);
        seed = (seed ^ (seed >>> 30)) * unchecked((long)0xbf58476d1ce4e5b9UL);
        seed = (seed ^ (seed >>> 27)) * unchecked((long)0x94d049bb133111ebUL);
        return RandomMask(new DrawRandom(seed ^ (seed >>> 31)));
    }

    private int WinningDigits(int issue) {
        // Separate numbered stream. Keep this mapping stable for issued tickets.
        long seed = drawSeed ^ (unchecked((long)0xd1b54a32d192ed03UL) * issue);
        seed = (seed ^ (seed >>> 30)) * unchecked((long)0xbf58476d1ce4e5b9UL);
        seed = (seed ^ (seed >>> 27)) * unchecked((long)0x94d049bb133111ebUL);
        return new DrawRandom(seed ^ (seed >>> 31)).NextInt(DIGIT_OUTCOMES);
    }

    private static int[] Digits(int number) {
        return new int[]{number / 100, number / 10 % 10, number % 10};
    }

    private int[] ScratchSymbols() {
        int roll = random.NextInt(SCRATCH_OUTCOMES);
        int winningSymbol = 0;
        for (int i = 0; i < SCRATCH_PRIZES.Count - 1; i++) {
            roll -= SCRATCH_PRIZES[i].outcomes;
            if (roll < 0) {
                winningSymbol = 4 - i;
                break;
            }
        }
        int[] cells = new int[SCRATCH_CELLS];
        int[] counts = new int[SYMBOLS + 1];
        int filled = 0;
        if (winningSymbol != 0) {
            counts[winningSymbol] = 3;
            while (filled < 3) cells[filled++] = winningSymbol;
        }
        while (filled < cells.Length) {
            int symbol = 1 + random.NextInt(SYMBOLS);
            if (counts[symbol] >= 2) continue;
            counts[symbol]++;
            cells[filled++] = symbol;
        }
        for (int i = cells.Length - 1; i > 0; i--) {
            int other = random.NextInt(i + 1);
            int value = cells[other];
            cells[other] = cells[i];
            cells[i] = value;
        }
        return cells;
    }

    private static long ScratchPrize(int[] symbols) {
        int[] counts = new int[SYMBOLS + 1];
        foreach (int symbol in symbols) counts[symbol]++;
        for (int symbol = 1; symbol <= 4; symbol++) {
            if (counts[symbol] == 3) return SCRATCH_PRIZES[4 - symbol].amount;
        }
        return 0;
    }

    private static SortedDictionary<long,long> NewHistogram() => new(Comparer<long>.Create((a,b) => b.CompareTo(a)));
    // java.util.Random's 48-bit generator. Its bounded rejection rule is part of the draw/save format.
    private sealed class DrawRandom {
        private const long Mask = (1L << 48) - 1, Multiplier = 0x5deece66dL;
        private long state;
        internal long Position {
            get => state;
            set => state = value is >= 0 and <= Mask ? value : throw Damaged();
        }
        internal DrawRandom(long seed) { state = (seed ^ Multiplier) & Mask; }
        internal DrawRandom() : this(Random.Shared.NextInt64() ^ DateTime.UtcNow.Ticks) { }
        private int NextBits(int bits) {
            state = unchecked(state * Multiplier + 11) & Mask;
            return (int)(state >> (48 - bits));
        }
        internal long NextLong() => unchecked(((long)NextBits(32) << 32) + NextBits(32));
        internal int NextInt(int bound) {
            if ((bound & -bound) == bound) return (int)((bound * (long)NextBits(31)) >> 31);
            int bits, value;
            do { bits = NextBits(31); value = bits % bound; } while (unchecked(bits - value + bound - 1) < 0);
            return value;
        }
    }
    private static int Bits(long mask) => BitOperations.PopCount((ulong)mask);
}
