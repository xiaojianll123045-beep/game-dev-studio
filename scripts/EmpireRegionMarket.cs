using System;
using System.Collections.Generic;
using System.Linq;

public sealed class EmpireRegionalModel
{
    public int Form { get; set; }
    public MarketDeviceForm DeviceForm { get; set; }
    public int SalesThisMonth { get; set; }
    public long LifetimeSales { get; set; }
    public double Owned { get; set; }
    public double Eligible { get; set; }
    public Dictionary<int, double> Vintages { get; set; } = new();
}

public sealed class EmpireRegionalSales
{
    public int Month { get; set; }
    public double[] Opening { get; set; } = new double[3];
    public double[] Disconnected { get; set; } = new double[3];
    public int[] Sales { get; set; } = new int[3];
    public double[] Replacements { get; set; } = new double[3];
    public double[] CrossRetirements { get; set; } = new double[3];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double[] HistoricalReplacements { get; set; }
}

internal readonly record struct HistoricalHardwareCohort(int Form, int OpeningAge, double Opening, double PriorRetention, double Retention)
{
    internal int Key => Form * 1000 + OpeningAge;
    internal bool Eligible(int month) => month + OpeningAge >= MarketDeviceLife.Lifetime(DeviceForm(Form));
    internal static MarketDeviceForm DeviceForm(int form) => form switch
    {
        0 => MarketDeviceForm.Console, 1 => MarketDeviceForm.Computer, 2 => MarketDeviceForm.Mobile,
        _ => throw new ArgumentOutOfRangeException(nameof(form))
    };
}

public sealed class EmpireRegionMarket : System.Text.Json.Serialization.IJsonOnDeserialized
{
    public int[] StockoutBuyers { get; set; } = new int[3];
    public int[] RetryingBuyers { get; set; } = new int[3];
    internal int ReturningBuyers(int form) => RetryingBuyers[form];
    internal double NewDemand(int form) => Math.Max(0, Available(form) - RetryingBuyers[form]);
    internal void RecordStockout(int? form, int buyers)
    {
        if (form is not int index || buyers <= 0) return;
        // Mature historical households re-enter the same cohort on the next quote.
        if (_historicalOrders[index] > 0 && Orders[index] > 0)
            buyers = (int)Math.Floor(buyers * (1 - _historicalOrders[index] / Orders[index]));
        StockoutBuyers[index] = (int)Math.Min(int.MaxValue, (long)StockoutBuyers[index] + buyers);
    }
    public double[] MonthCrossRates { get; set; }
    public double[] UnfilledCross { get; set; } = new double[3];
    public double[] Installed { get; set; } = new double[3];
    public double[] Eligible { get; set; } = new double[3];
    public double[] Orders { get; set; } = new double[3];
    public double[] ReplacementDemand { get; set; } = new double[3];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<int, double> HistoricalDeviceConversions { get; set; }
    public Dictionary<string, EmpireRegionalModel> Models { get; set; } = new();
    public List<EmpireRegionalSales> Books { get; set; } = new();

    private IReadOnlyList<HistoricalHardwareCohort> _historicalCohorts;
    private readonly double[] _historicalOrders = new double[3];
    private readonly double[] _firstOrders = new double[3];
    internal double HistoricalOrders(int form) => _historicalOrders[form];
    internal double FirstOrders(int form) => _firstOrders[form];

    internal double HistoricalUnconvertedShare(HistoricalHardwareCohort cohort)
    {
        double converted = HistoricalDeviceConversions?.GetValueOrDefault(cohort.Key) ?? 0;
        if (converted > cohort.Opening + 1e-7)
            throw new System.Text.Json.JsonException("Historical hardware conversions exceed their opening cohort");
        return Math.Max(0, 1 - converted / cohort.Opening);
    }

    internal IReadOnlyList<(int Form, int OpeningAge, double Opening, double PriorActive, double Active)>
        HistoricalHardwareObservation(IReadOnlyList<HistoricalHardwareCohort> census)
    {
        ValidateHistoricalCensus(census);
        return census.Select(cohort =>
        {
            double remaining = cohort.Opening * HistoricalUnconvertedShare(cohort);
            return (cohort.Form, cohort.OpeningAge, cohort.Opening,
                remaining * cohort.PriorRetention, remaining * cohort.Retention);
        }).ToArray();
    }

    private void ValidateHistoricalCensus(IReadOnlyList<HistoricalHardwareCohort> census)
    {
        if (HistoricalDeviceConversions == null) return;
        foreach (int key in HistoricalDeviceConversions.Keys)
            if (!census.Any(cohort => cohort.Key == key))
                throw new System.Text.Json.JsonException("Unknown historical hardware conversion cohort");
    }

    void System.Text.Json.Serialization.IJsonOnDeserialized.OnDeserialized()
    {
        static bool Vector(double[] v, int size) => v?.Length == size && v.All(n => double.IsFinite(n) && n >= 0);
        if (StockoutBuyers is not { Length: 3 } || StockoutBuyers.Any(n => n < 0) ||
            RetryingBuyers is not { Length: 3 } || RetryingBuyers.Any(n => n < 0) ||
            MonthCrossRates != null && (!Vector(MonthCrossRates,9) || MonthCrossRates.Any(x => x > 1)) ||
            !Vector(UnfilledCross,3) || !Vector(Installed,3) || !Vector(Eligible,3) || !Vector(Orders,3) || !Vector(ReplacementDemand,3) ||
            HistoricalDeviceConversions?.Any(entry => entry.Key is < 0 or >= 3000 ||
                !double.IsFinite(entry.Value) || entry.Value <= 0) == true ||
            Models == null || Models.Any(p => string.IsNullOrEmpty(p.Key) || p.Value == null || p.Value.SalesThisMonth < 0 || p.Value.LifetimeSales < p.Value.SalesThisMonth ||
                p.Value.Form is < 0 or > 2 || !Enum.IsDefined(p.Value.DeviceForm) || !double.IsFinite(p.Value.Owned) || p.Value.Owned < 0 ||
                !double.IsFinite(p.Value.Eligible) || p.Value.Eligible < 0 || p.Value.Eligible > p.Value.Owned + 1e-6 ||
                p.Value.Vintages == null || p.Value.Vintages.Any(v => v.Key < 0 || !double.IsFinite(v.Value) || v.Value < 0)) ||
            Books == null || Books.Count > 48 || Books.Any(b => b == null || b.Month < 0 || !Vector(b.Opening,3) || !Vector(b.Disconnected,3) ||
            !Vector(b.Replacements,3) || !Vector(b.CrossRetirements,3) || b.Sales?.Length != 3 || b.Sales.Any(n => n < 0)) ||
            Books.Any(b => b.HistoricalReplacements != null && (!Vector(b.HistoricalReplacements, 3) ||
                b.HistoricalReplacements.Where((units, form) => units > b.Sales[form] + 1e-7).Any())) ||
            Books.Zip(Books.Skip(1)).Any(pair => pair.First.Month >= pair.Second.Month) || Books.Count == 0 && Models.Count > 0)
            throw new System.Text.Json.JsonException("Invalid regional household ledger");
        if (Books.LastOrDefault() is not {} last) return;
        if (Models.Values.Any(model => model.Vintages.Keys.Any(vintage => vintage > last.Month)))
            throw new System.Text.Json.JsonException("Unsettled regional device vintage");
        for (int form = 0; form < 3; form++)
            if (Models.Values.Where(m => m.Form == form).Sum(m => (long)m.SalesThisMonth) != last.Sales[form])
                throw new System.Text.Json.JsonException("Regional SKU receipts do not match the sales ledger");
    }

    internal void Open(int month, double tam, EmpireRegion region, double price, bool locked, double cycle,
        double[] firstHazard, double[] replaceHazard, double[] cross, IReadOnlyList<HistoricalHardwareCohort> historicalCohorts = null)
    {
        var previous = Books.LastOrDefault();
        if (previous != null && previous.Month >= month) {
            if (previous.Month == month && MonthCrossRates == null && cross != null) {
                MonthCrossRates = (double[])cross.Clone();
                if (previous.Sales.All(n => n == 0)) Quote(tam, region, price, locked, cycle, firstHazard, replaceHazard);
            }
            return;
        }
        double retention = HardwareEngineeringBalance.Get("f13StockoutReturn");
        for (int i = 0; i < 3; i++) {
            RetryingBuyers[i] = previous?.Month == month - 1 ? (int)(StockoutBuyers[i] * retention) : 0;
            StockoutBuyers[i] = 0;
        }
        MonthCrossRates = (double[])cross?.Clone();
        Array.Clear(UnfilledCross);
        _historicalCohorts = historicalCohorts;
        Array.Clear(_historicalOrders);
        if (historicalCohorts != null) ValidateHistoricalCensus(historicalCohorts);
        var book = new EmpireRegionalSales { Month = month, Opening = (double[])Installed.Clone(),
            HistoricalReplacements = historicalCohorts == null ? null : new double[3] };
        Books.Add(book);
        if (Books.Count > 48) Books.RemoveAt(0);
        Array.Clear(Installed);
        Array.Clear(Eligible);
        foreach (var model in Models.Values) {
            model.SalesThisMonth = 0;
            if (previous != null)
                foreach (int vintage in model.Vintages.Keys.ToArray()) {
                    double active = model.Vintages[vintage] * MarketDeviceLife.Retention(model.DeviceForm, previous.Month - vintage, month - previous.Month);
                    if (active == 0) model.Vintages.Remove(vintage);
                    else model.Vintages[vintage] = active;
                }
            model.Owned = model.Vintages.Values.Sum();
            model.Eligible = model.Vintages.Where(v => month - v.Key >= MarketDeviceLife.Lifetime(model.DeviceForm)).Sum(v => v.Value);
            Installed[model.Form] += model.Owned;
            Eligible[model.Form] += model.Eligible;
        }
        for (int form = 0; form < 3; form++) book.Disconnected[form] = Math.Max(0, book.Opening[form] - Installed[form]);
        Quote(tam, region, price, locked, cycle, firstHazard, replaceHazard);
    }

    private void Quote(double tam, EmpireRegion region, double price, bool locked, double cycle, double[] firstHazard, double[] replaceHazard)
    {
        Span<double> historicOwned = stackalloc double[3];
        historicOwned.Clear();
        if (_historicalCohorts != null)
        {
            Array.Clear(_historicalOrders);
            int month = Books[^1].Month;
            foreach (var cohort in _historicalCohorts)
            {
                double active = cohort.Opening * HistoricalUnconvertedShare(cohort) * cohort.Retention;
                historicOwned[cohort.Form] += active;
                if (cohort.Eligible(month)) _historicalOrders[cohort.Form] += active * replaceHazard[cohort.Form];
            }
        }
        for (int i = 0; i < 3; i++) {
            double weight = i == 0 ? region.Console : i == 1 ? region.Pc : 1 - region.Console - region.Pc;
            double displaced = 0;
            for (int other = 0; other < 3; other++) if (i != other)
                displaced += (MonthCrossRates?[i * 3 + other] ?? 0) * (Installed[other] + historicOwned[other]);
            double available = Math.Max(0, tam * weight - Installed[i] - historicOwned[i] - displaced);
            double access = locked ? .96 : 1 + region.Gray * Math.Max(0, 1 - price);
            double first = available * Math.Min(1, firstHazard[i] * cycle * Math.Clamp(region.Power / price, .2, 1.3) * access);
            _firstOrders[i] = first;
            ReplacementDemand[i] = Eligible[i] * replaceHazard[i];
            Orders[i] = first + ReplacementDemand[i] + RetryingBuyers[i] + _historicalOrders[i];
        }
    }

    // Governance closes after membership bundles have finalized their consumer count. The game saves at month boundaries.
    internal Action SettleRetail;
    public void Close(int month, double tam, EmpireRegion region, double price, bool locked, double cycle)
    {
        Open(month, tam, region, price, locked, cycle, [.009,.009,.009], [.035,.035,.035], null);
        var settle = SettleRetail;
        SettleRetail = null;
        settle?.Invoke();
    }

    internal double Available(int form) => Math.Max(0, Orders[form] - (Books.LastOrDefault()?.Sales[form] ?? 0));

    internal void Sell(int month, string id, int form, int households, MarketDeviceForm deviceForm)
    {
        if (households == 0) return;
        var book = Books.Last();
        if (month != book.Month || households < 0 || households > Available(form) + 1e-7)
            throw new InvalidOperationException("Regional sales exceed this month's household demand");
        if (Models.TryGetValue(id, out var buyer) && (buyer.Form != form || buyer.DeviceForm != deviceForm))
            throw new InvalidOperationException("Regional hardware model changed form");
        if (book.HistoricalReplacements != null && _historicalCohorts == null)
            throw new InvalidOperationException("A settled historical hardware month cannot accept further sales after reload");
        long lifetimeSales = checked((buyer?.LifetimeSales ?? 0) + households);
        double historical = _historicalOrders[form] > 0 ? households * _historicalOrders[form] / Orders[form] : 0;
        if (historical > 0) MoveHistoricalBuyers(book, form, historical);
        if (buyer == null) Models[id] = buyer = new() { Form = form, DeviceForm = deviceForm };
        buyer.SalesThisMonth += households;
        buyer.LifetimeSales = lifetimeSales;
        buyer.Owned += households;
        buyer.Vintages[month] = buyer.Vintages.GetValueOrDefault(month) + households;
        Installed[form] += households;
        book.Sales[form] += households;

        double repeat = households * (ReplacementDemand[form] / Orders[form]);
        book.Replacements[form] += repeat;
        for (int target = 0; target < 3; target++) {
            double cross = target == form ? 0 : (households - historical) * (MonthCrossRates?[target * 3 + form] ?? 0);
            if (target != form && cross == 0) continue;
            double requested = UnfilledCross[target] + cross;
            double retired = Math.Min(requested, Math.Max(0, Installed[target] - (target == form ? repeat : 0)));
            UnfilledCross[target] = requested - retired;
            book.CrossRetirements[target] += retired;
            RetireHouseholds(book, target, retired + (target == form ? repeat : 0));
        }
    }

    private void MoveHistoricalBuyers(EmpireRegionalSales book, int form, double households)
    {
        if (households <= 0) return;
        var candidates = _historicalCohorts.Where(cohort => cohort.Form == form && cohort.Retention > 0 && cohort.Eligible(book.Month))
            .Select(cohort => (Cohort: cohort, Live: cohort.Opening * HistoricalUnconvertedShare(cohort) * cohort.Retention))
            .Where(row => row.Live > 0).ToArray();
        double live = candidates.Sum(row => row.Live);
        if (!(live > 0) || households > live + 1e-7)
            throw new InvalidOperationException("Regional sales exceed the eligible historical device cohort");
        HistoricalDeviceConversions ??= new();
        foreach (var (cohort, units) in candidates)
        {
            double converted = HistoricalDeviceConversions.GetValueOrDefault(cohort.Key);
            HistoricalDeviceConversions[cohort.Key] = Math.Min(cohort.Opening, converted + households * units / live / cohort.Retention);
        }
        book.HistoricalReplacements[form] += households;
    }

    // Retire the oldest households first, sharing each vintage across its actual owners.
    // Replacements have first claim on mature machines. A later receipt in the same month
    // can satisfy previously unfilled substitution without retiring the same machine twice.
    private void RetireHouseholds(EmpireRegionalSales book, int form, double units)
    {
        var models = Models.Values.Where(model => model.Form == form).ToArray();
        if (units == 0 && book.Sales[form] == 0) return;
        double current = models.Sum(model => model.Vintages.GetValueOrDefault(book.Month));
        if (units == 0 && current == book.Sales[form]) return;
        Installed[form] = Math.Max(0, Installed[form] - units);
        var vintages = models.SelectMany(model => model.Vintages.Keys).Where(vintage => vintage < book.Month).Distinct().Order();
        foreach (int vintage in vintages.ToArray()) {
            if (units <= 0) break;
            double active = models.Sum(model => model.Vintages.GetValueOrDefault(vintage));
            if (active <= 0) continue;
            double retired = Math.Min(units, active);
            foreach (var model in models) {
                if (!model.Vintages.TryGetValue(vintage, out double before)) continue;
                double after = before * (1 - retired / active);
                double lost = before - after;
                if (after == 0) model.Vintages.Remove(vintage);
                else model.Vintages[vintage] = after;
                model.Owned = Math.Max(0, model.Owned - lost);
                if (book.Month - vintage >= MarketDeviceLife.Lifetime(model.DeviceForm)) {
                    model.Eligible = Math.Max(0, model.Eligible - lost);
                    Eligible[form] = Math.Max(0, Eligible[form] - lost);
                }
            }
            units -= retired;
        }
        // Redistribute any non-gross surviving first-month stock consistently across split receipts.
        int sales = book.Sales[form];
        if (sales == 0 || units == 0 && current == sales) return;
        double closing = Math.Max(0, current - units);
        foreach (var model in models.Where(model => model.SalesThisMonth > 0)) {
            double after = model.SalesThisMonth * (closing / sales);
            model.Owned = Math.Max(0, model.Owned + after - model.Vintages.GetValueOrDefault(book.Month));
            model.Vintages[book.Month] = after;
        }
    }
}
