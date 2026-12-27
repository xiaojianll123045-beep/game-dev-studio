using System;
using System.Globalization;
using System.Text;
using System.Text.Json;

internal sealed partial class LotteryStation
{
    // Keep the compact Java row format inside a versioned object. Large historical orders
    // take one base-32 word per ticket. All numbers and claims are validated before installation.
    internal string SaveJson() => JsonSerializer.Serialize(new {
        version = 2, state = SaveState(), firstDrawDays = new[] { firstDrawDay, firstDigitDay, firstLottoDay },
        purchasePosition = random.Position
    });

    internal static LotteryStation ParseJson(string json, Wallet wallet, int initialYear, int? businessDay, long? campaignSeed = null, Func<bool> canSell = null) {
        var station = new LotteryStation(wallet, campaignSeed, canSell);
        if (json == "") {
            station.Reset(initialYear, businessDay ?? 1);
            station.SalesAvailable();
            return station;
        }
        if (json == null || json.Length > MAX_SAVE_LENGTH * 6 + 128) throw Damaged();
        using var doc = JsonDocument.Parse(json);
        var obj = doc.RootElement;
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty("version", out var ver)
            || ver.ValueKind != JsonValueKind.Number || !ver.TryGetInt32(out var version) || version is not (1 or 2)
            || !obj.TryGetProperty("state", out var body) || body.ValueKind != JsonValueKind.String) throw Damaged();
        int[] firstDrawDays = null;
        if (version == 2) {
            if (!obj.TryGetProperty("firstDrawDays", out var days) || days.ValueKind != JsonValueKind.Array || days.GetArrayLength() != 3) throw Damaged();
            firstDrawDays = days.Deserialize<int[]>();
        }
        station.ReadState(body.GetString(), businessDay, firstDrawDays);
        if (obj.TryGetProperty("purchasePosition", out var position)) {
            if (!position.TryGetInt64(out long cursor)) throw Damaged();
            station.random.Position = cursor;
        } else if (version == 1) {
            // Older slots recorded every ticket and drawSeed but no purchase cursor. Resume from saved history.
            byte[] hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(body.GetString()));
            ulong bits = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(hash);
            station.random.Position = (long)(bits & ((1UL << 48) - 1));
        } else throw Damaged();
        return station;
    }

    private static FormatException Damaged() => new("Invalid lottery save state.");
    private static int Int(string s) => int.Parse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
    private static long Long(string s) => long.Parse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
    private static Kind ReadKind(string s) => s switch {
        "SCRATCH" => Kind.SCRATCH, "DRAW" => Kind.DRAW, "DIGIT" => Kind.DIGIT, "LOTTO" => Kind.LOTTO, _ => throw Damaged()
    };
    internal static string Base32(long bits) {
        const string alphabet = "0123456789abcdefghijklmnopqrstuv";
        Span<char> buffer = stackalloc char[13];
        int pos = buffer.Length;
        do { buffer[--pos] = alphabet[(int)(bits & 31)]; bits >>>= 5; } while (bits != 0);
        return new string(buffer[pos..]);
    }
    private static long FromBase32(string text) {
        long bits = 0;
        foreach (char c in text) {
            int digit = c is >= '0' and <= '9' ? c - '0' : c is >= 'a' and <= 'v' ? c - 'a' + 10 : -1;
            if (digit < 0) throw Damaged();
            bits = checked(bits * 32 + digit);
        }
        return bits;
    }
    internal string SaveState() {
        StringBuilder state = new StringBuilder();
        var culture = CultureInfo.InvariantCulture;
        state.Append(culture, $"{startYear},{day},{drawSeed},{nextId},{archivedCount},{archivedSpent},{archivedReceived},{(legacyHistoryMissing ? 1 : 0)}");
        state.Append(culture, $",{archivedScratch.purchased},{archivedScratch.finished},{archivedScratch.won},{archivedScratch.received},{(archivedScratch.complete ? 1 : 0)}");
        for (int symbol = 1; symbol <= SYMBOLS; symbol++) state.Append(culture, $",{archivedScratch.symbols[symbol]}");
        state.Append(culture, $",{archivedLottoCount},{archivedLottoReceived}");
        foreach (Entry entry in entries.Values) {
            state.Append(culture, $"\n{entry.id},{entry.kind},{entry.purchaseDay},{entry.drawDay},{entry.numbersMask},{entry.openedMask},{(entry.claimed ? 1 : 0)},");
            foreach (int symbol in entry.symbols) state.Append((char)('0' + symbol));
        }
        foreach (BatchOrder order in orders.Values) {
            Entry first = order.tickets[0];
            state.Append(culture, $"\nB,{first.id},{first.kind},{first.purchaseDay},{first.drawDay},");
            // Each ticket stores its selection and claim bit. Scratch also stores its visible cells.
            for (int i = 0; i < order.tickets.Length; i++) {
                if (i > 0) state.Append('.');
                Entry ticket = order.tickets[i];
                long packed = ticket.numbersMask;
                if (ticket.kind == Kind.SCRATCH) {
                    for (int cell = 0; cell < SCRATCH_CELLS; cell++) {
                        packed |= (long) ticket.symbols[cell] << (3 * cell);
                    }
                    packed |= (long) ticket.openedMask << BULK_SYMBOL_BITS;
                }
                state.Append(Base32((packed << 1) | (ticket.claimed ? 1L : 0L)));
            }
        }
        return state.ToString();
    }
    // Version 1 inferred all cycles from the campaign epoch. Keep only cycles already running
    // at the saved day; unopened games can start immediately when the live sales condition is met.
    private static int LegacyOpeningDay(int year, int openingYear) => year >= openingYear ? 1 :
        1 + new DateOnly(openingYear, 1, 1).DayNumber - new DateOnly(year, 1, 1).DayNumber;

    private void ReadState(string state, int? businessDay, int[] firstDrawDays) {
        if (string.IsNullOrEmpty(state) || state.Length > MAX_SAVE_LENGTH) throw Damaged();
        string[] rows = state.Split('\n', MAX_TICKETS + MAX_BATCHES + 2);
        if (rows.Length > MAX_TICKETS + MAX_BATCHES + 1) throw Damaged();
        string[] header = rows[0].Split(',');
        bool legacy = header.Length == 4;
        bool hasLottoArchive = header.Length == LOTTO_HEADER_FIELDS;
        bool hasScratchArchive = header.Length == SCRATCH_HEADER_FIELDS || hasLottoArchive;
        if ((!legacy && header.Length != 8 && !hasScratchArchive)) throw Damaged();
        int savedDay = Int(header[1]);
        int year = Int(header[0]);
        if (year < 1 || year > 9999) throw Damaged();
        Reset(year, businessDay ?? savedDay);
        long savedNextId = Long(header[3]);
        if (savedDay < 1 || savedDay > this.day || savedNextId < 1 || savedNextId > LEGACY_MAX_PURCHASES + 1) throw Damaged();
        int scratchMinDay = 1;
        if (firstDrawDays == null) {
            int FirstLegacyDraw(int openingYear, int interval) {
                int opening = LegacyOpeningDay(year, openingYear);
                return opening <= savedDay ? opening + interval : 0;
            }
            scratchMinDay = LegacyOpeningDay(year, 1990);
            firstDrawDay = FirstLegacyDraw(1992, DRAW_INTERVAL);
            firstDigitDay = FirstLegacyDraw(2000, DRAW_INTERVAL);
            firstLottoDay = FirstLegacyDraw(2007, LOTTO_INTERVAL);
        } else {
            (firstDrawDay, firstDigitDay, firstLottoDay) = (firstDrawDays[0], firstDrawDays[1], firstDrawDays[2]);
            bool Valid(int first, int interval) => first == 0 || first > interval && first - interval <= savedDay;
            if (!Valid(firstDrawDay, DRAW_INTERVAL) || !Valid(firstDigitDay, DRAW_INTERVAL) || !Valid(firstLottoDay, LOTTO_INTERVAL)) throw Damaged();
        }
        drawSeed = Long(header[2]);
        long previousId = 0, lastBatchTicket = 0;
        for (int i = 1; i < rows.Length; i++) {
            if (rows[i].StartsWith("B,", StringComparison.Ordinal)) {
                if (!hasLottoArchive || savedNextId > MAX_PURCHASES + 1 || orders.Count >= MAX_BATCHES) {
                    throw Damaged();
                }
                BatchOrder order = ReadBatch(rows[i], savedDay, savedNextId, lastBatchTicket, scratchMinDay);
                long firstId = order.tickets[0].id;
                lastBatchTicket = firstId + order.tickets.Length - 1;
                foreach (long id in entries.Keys) {
                    if (id >= firstId && id <= lastBatchTicket) throw Damaged();
                }
                orders.Add(firstId, order);
                bulkCount += order.tickets.Length;
                continue;
            }
            if (orders.Count != 0 || entries.Count >= MAX_TICKETS) throw Damaged();
            Entry entry = ReadEntry(rows[i], savedDay, legacy, hasLottoArchive, scratchMinDay);
            if (entry.id <= previousId || entry.id >= savedNextId
                    || (entry.kind == Kind.LOTTO && savedNextId > MAX_PURCHASES + 1)) {
                throw Damaged();
            }
            entries.Add(entry.id, entry);
            previousId = entry.id;
        }
        long removed = savedNextId - 1 - entries.Count - bulkCount;
        if (legacy) {
            legacyHistoryMissing = removed > 0;
        } else {
            long count = Long(header[4]);
            long spent = Long(header[5]);
            long received = Long(header[6]);
            int missing = Int(header[7]);
            long lottoCount = hasLottoArchive ? Long(header[SCRATCH_HEADER_FIELDS]) : 0;
            long lottoReceived = hasLottoArchive ? Long(header[SCRATCH_HEADER_FIELDS + 1]) : 0;
            if (count < 0 || count > removed || lottoCount < 0 || lottoCount > count
                    || (lottoCount > 0 && (savedNextId > MAX_PURCHASES + 1 || firstLottoDay == 0 || savedDay < firstLottoDay))
                    || spent < count * DRAW_PRICE || spent > lottoCount * LOTTO_PRICE + (count - lottoCount) * SCRATCH_PRICE
                    || received < 0 || lottoReceived < 0 || lottoReceived > received
                    || lottoReceived > lottoCount * LOTTO_TOP_PRIZE
                    || received - lottoReceived > (count - lottoCount) * DIGIT_TOP_PRIZE
                    || missing < 0 || missing > 1 || (count < removed) != (missing == 1)) {
                throw Damaged();
            }
            if (hasScratchArchive) archivedScratch = ReadScratchArchive(header, count - lottoCount,
                    received - lottoReceived, missing == 1);
            archivedLottoCount = lottoCount;
            archivedLottoReceived = lottoReceived;
            archivedCount = count;
            archivedSpent = spent;
            archivedReceived = received;
            legacyHistoryMissing = missing == 1;
        }
        if (!hasScratchArchive) archivedScratch.complete = removed == 0;
        nextId = savedNextId;
    }
    private static ScratchStatistics ReadScratchArchive(string[] header, long count, long received, bool missing) {
        ScratchStatistics result = new ScratchStatistics();
        result.purchased = Long(header[8]);
        result.finished = Long(header[9]);
        result.won = Long(header[10]);
        result.received = Long(header[11]);
        int complete = Int(header[12]);
        if (result.purchased < 0 || result.purchased > count || result.finished < 0 || result.finished > result.purchased
                || result.won < 0 || result.won > result.finished || result.received < 0 || result.received > received
                || result.received > result.won * SCRATCH_PRIZES[0].amount
                || complete < 0 || complete > 1 || (complete == 1 && missing)) throw Damaged();
        result.complete = complete == 1;
        long cells = 0;
        long maxCells = result.purchased * SCRATCH_CELLS;
        for (int symbol = 1; symbol <= SYMBOLS; symbol++) {
            long amount = Long(header[12 + symbol]);
            if (amount < 0 || amount > maxCells - cells) throw Damaged();
            result.symbols[symbol] = amount;
            cells += amount;
        }
        if (cells < result.finished * SCRATCH_CELLS) throw Damaged();
        return result;
    }

    private Entry ReadEntry(string row, int savedDay, bool legacy, bool hasLottoArchive, int scratchMinDay) {
        string[] fields = row.Split(',');
        if (fields.Length != 8) throw Damaged();
        long id = Long(fields[0]);
        Kind kind = ReadKind(fields[1]);
        int purchaseDay = Int(fields[2]);
        int drawDay = Int(fields[3]);
        long numbersMask = Long(fields[4]);
        int openedMask = Int(fields[5]);
        int claimed = Int(fields[6]);
        if ((legacy && kind == Kind.DIGIT) || (kind == Kind.LOTTO && !hasLottoArchive)) {
            throw Damaged();
        }
        int[] symbols = kind == Kind.SCRATCH ? ReadSymbols(fields[7]) : NO_SYMBOLS;
        if (kind != Kind.SCRATCH && fields[7].Length != 0) throw Damaged();
        return ValidatedEntry(id, kind, purchaseDay, drawDay, numbersMask, openedMask, claimed, symbols, savedDay, scratchMinDay);
    }

    private BatchOrder ReadBatch(string row, int savedDay, long savedNextId, long lastBatchTicket, int scratchMinDay) {
        string[] fields = row.Split(',', 6);
        if (fields.Length != 6) throw Damaged();
        long firstId = Long(fields[1]);
        Kind kind = ReadKind(fields[2]);
        int purchaseDay = Int(fields[3]);
        int drawDay = Int(fields[4]);
        string[] tickets = fields[5].Split('.', MAX_SAVED_BATCH_TICKETS + 1);
        if (tickets.Length > MAX_SAVED_BATCH_TICKETS || bulkCount + tickets.Length > MAX_BULK_RETAINED
                || firstId <= lastBatchTicket || firstId > savedNextId - tickets.Length) {
            throw Damaged();
        }
        BatchOrder order = new BatchOrder(tickets.Length);
        for (int i = 0; i < tickets.Length; i++) {
            if (tickets[i].Length == 0 || tickets[i].Length > 10) throw Damaged();
            long bits = FromBase32(tickets[i]);
            if (bits < 0) throw Damaged();
            int claimed = (int) (bits & 1);
            long selection = bits >>> 1;
            int opened = 0;
            int[] symbols = NO_SYMBOLS;
            if (kind == Kind.SCRATCH) {
                opened = (int) (selection >>> BULK_SYMBOL_BITS);
                if (selection >>> (BULK_SYMBOL_BITS + SCRATCH_CELLS) != 0) throw Damaged();
                symbols = new int[SCRATCH_CELLS];
                for (int cell = 0; cell < symbols.Length; cell++) symbols[cell] = (int) (selection >>> (3 * cell)) & 7;
                ValidateSymbols(symbols);
                selection = 0;
            }
            order.tickets[i] = ValidatedEntry(firstId + i, kind, purchaseDay, drawDay,
                    selection, opened, claimed, symbols, savedDay, scratchMinDay);
        }
        return order;
    }

    private Entry ValidatedEntry(long id, Kind kind, int purchaseDay, int drawDay, long numbersMask,
                                 int openedMask, int claimed, int[] symbols, int savedDay, int scratchMinDay) {
        int openingDay = kind switch {
            Kind.SCRATCH => scratchMinDay,
            Kind.DRAW => firstDrawDay - DRAW_INTERVAL,
            Kind.DIGIT => firstDigitDay - DRAW_INTERVAL,
            Kind.LOTTO => firstLottoDay - LOTTO_INTERVAL,
            _ => throw Damaged()
        };
        if (openingDay < 1 || purchaseDay < openingDay || purchaseDay > savedDay || claimed < 0 || claimed > 1) {
            throw Damaged();
        }
        if (kind == Kind.SCRATCH) {
            if (drawDay != 0 || numbersMask != 0 || openedMask < 0 || openedMask > ALL_CELLS) {
                throw Damaged();
            }
            if (claimed == 1 && (openedMask != ALL_CELLS || ScratchPrize(symbols) == 0)) {
                throw Damaged();
            }
        } else {
            bool validNumbers;
            int expectedDrawDay;
            if (kind == Kind.LOTTO) {
                validNumbers = Bits(LottoFront(numbersMask)) == LOTTO_FRONT_PICKS
                        && LottoBack(numbersMask) < (1L << LOTTO_BACK_MAX)
                        && Bits(LottoBack(numbersMask)) == LOTTO_BACK_PICKS;
                expectedDrawDay = NextDrawAfter(purchaseDay, firstLottoDay, LOTTO_INTERVAL);
            } else if (kind == Kind.DIGIT) {
                validNumbers = numbersMask >= 0 && numbersMask < DIGIT_OUTCOMES;
                expectedDrawDay = NextDrawAfter(purchaseDay, firstDigitDay);
            } else {
                validNumbers = numbersMask > 0 && numbersMask < (1L << DRAW_MAX_NUMBER)
                        && Bits(numbersMask) == DRAW_PICKS;
                expectedDrawDay = NextDrawAfter(purchaseDay, firstDrawDay);
            }
            if (drawDay <= purchaseDay || drawDay != expectedDrawDay
                    || openedMask != 0 || !validNumbers) throw Damaged();
        }
        Entry entry = new Entry(id, kind, purchaseDay, drawDay, numbersMask, symbols);
        entry.openedMask = openedMask;
        entry.claimed = claimed == 1;
        if (entry.claimed && AmountFor(entry, savedDay) == 0) throw Damaged();
        return entry;
    }

    private static int[] ReadSymbols(string data) {
        if (data.Length != SCRATCH_CELLS) throw Damaged();
        int[] symbols = new int[SCRATCH_CELLS];
        for (int i = 0; i < symbols.Length; i++) symbols[i] = data[i] - '0';
        ValidateSymbols(symbols);
        return symbols;
    }

    private static void ValidateSymbols(int[] symbols) {
        int[] counts = new int[SYMBOLS + 1];
        int triples = 0;
        foreach (int symbol in symbols) {
            if (symbol < 1 || symbol > SYMBOLS) throw Damaged();
            int count = ++counts[symbol];
            if (count > 3 || (count == 3 && (symbol > 4 || ++triples > 1))) throw Damaged();
        }
    }
}