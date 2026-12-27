using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public enum DistributionRights { Exclusive, Timed, Multi }
public sealed record DistributionBid(string Region, string Category, string Item, int Close, int Budget, int RivalBid, string Rival, bool FinalOffer = false, bool Raised = false, FixF13DealerPlan HardwarePlan = FixF13DealerPlan.Standard);
public sealed record DistributionAward(DistributionBid Bid, bool Won, bool Unfunded = false, double RivalPaid = 0);
public sealed record DistributionInvoice(int Due, double Amount, string Region = null, double OverdueShare = 0, bool Overdue = false, bool Accrued = false)
{
    public FixF21ForeignAmount Foreign { get; init; }
    public string Origin { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string DepartureRegion { get; init; }
    public decimal ImportDuty { get; init; }
}
public sealed record DistributionCollection(int Month, double Amount, string Region, bool Accrued = false)
{
    public decimal ForeignExchangeGain { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool B12PaidAtShipment { get; init; }
}
public sealed record DistributionMarkdownAccount(double Due, double Received, double WrittenOff = 0);
public sealed record DistributionShelf(int Device, string Region, int Units, double ProtectedPrice)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? UnitBasis { get; init; }
    public string Origin { get; init; }
}
public sealed record DistributionReceipt(int Month, string Region, string Item, int Units, int Gray, double Gross, double Tax, double Cash, string Name = null, string Origin = null, double LostPremium = 0, double Delivery = 0, bool Hosted = false)
{
    public decimal RetailTax { get; init; }
    public decimal PlatformTax { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public decimal ImportDuty { get; init; }
}

public sealed class IndustryDistributionState : IJsonOnDeserialized
{
    public List<DistributionBid> Bids { get; set; } = new();
    public List<DistributionAward> Awards { get; set; } = new();
    public List<DistributionStandingBid> StandingBids { get; set; } = new();
    public Dictionary<string, RegionalPublisherDeal> RegionalPublishers { get; set; } = new();
    public Dictionary<string, DistributionExclusiveRenewal> ExclusiveRenewals { get; set; } = new();
    public List<DistributionShelf> Shelves { get; set; } = new();
    public List<FixF13Wholesale> F13Wholesale { get; set; } = new();
    public List<FixF13DealerLoss> F13BadDebts { get; set; } = new();
    public List<DistributionInvoice> Invoices { get; set; } = new();
    public List<DistributionCollection> Payments { get; set; } = new();
    public List<DistributionReceipt> Receipts { get; set; } = new();
    public Dictionary<string,int> FirstPartyWindows { get; set; } = new();
    public Dictionary<int,string> Flagships { get; set; } = new();
    public HashSet<string> StudioSignings { get; set; } = new();
    public int LastClose { get; set; } = -1;
    public bool ExternalDigital { get; set; }
    public bool? LockObserved { get; set; }
    public double ProtectionDue { get; set; }
    public double ProtectionPaid { get; set; }
    public double Collections { get; set; }
    // Each account is the regional dealer's receivable from this manufacturer.
    public Dictionary<string,DistributionMarkdownAccount> MarkdownAccounts { get; set; } = new();
    public List<DistributionCollection> MarkdownPayments { get; set; } = new();
    internal double MarkdownDue => MarkdownAccounts.Values.Sum(a => a.Due);
    internal double MarkdownPaid => MarkdownAccounts.Values.Sum(a => a.Received);
    internal static readonly Lazy<double> MarkdownRate = new(() => {
        using var config = JsonDocument.Parse(Godot.FileAccess.GetFileAsString("res://scripts/IndustryDistributionBalance.json"));
        double rate = config.RootElement.GetProperty("k_mdf").GetDouble();
        return double.IsFinite(rate) && rate >= 0 ? rate : throw new JsonException("Invalid k_mdf");
    });

    internal static IReadOnlyList<string> Regions => EconomicRegionCatalog.ActiveIds;
    internal static bool ValidPrice(double ratio) => double.IsFinite(ratio) && ratio >= .4 && ratio <= 2;
    internal static int Deadline(int month) => month - month % 3 + 3;
    internal bool Place(DistributionBid bid, Func<double,bool> canCover)
    {
        if (Bids.Any(b => b.Region == bid.Region && b.Category == bid.Category) || !canCover(Bids.Sum(b => (double)b.Budget) + bid.Budget)) return false;
        Bids.Add(bid);
        return true;
    }
    internal bool Raise(int month, string region, string category, int amount, double cash)
    {
        int index = Bids.FindIndex(b => b.Region == region && b.Category == category);
        if (index < 0) return false;
        var bid = Bids[index];
        if (month != bid.Close - 1 || !bid.FinalOffer || bid.Raised || amount <= bid.Budget || amount > 1_000_000 ||
            Bids.Sum(b => (double)b.Budget) + amount - bid.Budget > cash) return false;
        Bids[index] = bid with { Budget = amount, Raised = true };
        return true;
    }
    internal void Award(int month, Func<DistributionBid,bool> pay)
    {
        foreach (var bid in Bids.Where(b => b.Close <= month).OrderBy(b => b.Region,StringComparer.Ordinal).ThenBy(b => b.Category,StringComparer.Ordinal).ToArray()) {
            bool won = bid.Budget > bid.RivalBid;
            bool unfunded = won && !pay(bid);
            Awards.Add(new(bid, won && !unfunded, unfunded));
            Bids.Remove(bid);
        }
        Awards.RemoveAll(a => month - a.Bid.Close >= 12);
    }
    internal double PreviewProtection(string region, Func<int,string,double> price) => Shelves.Where(lot => lot.Region == region)
        .Sum(lot => ProtectionFor(lot, price(lot.Device, lot.Region))) * (1 + MarkdownRate.Value);

    private static double ProtectionFor(DistributionShelf lot, double next) =>
        next > 0 && next < lot.ProtectedPrice ? (lot.ProtectedPrice - next) * lot.Units : 0;

    internal void Protect(Func<int,string,double> price)
    {
        for (int i = 0; i < Shelves.Count; i++) {
            var lot = Shelves[i];
            double next = price(lot.Device, lot.Region);
            double protection = ProtectionFor(lot, next);
            if (protection <= 0) continue;
            double allowance = protection * MarkdownRate.Value;
            ProtectionDue += protection;
            if (allowance > 0) {
                var account = MarkdownAccounts.GetValueOrDefault(lot.Region) ?? new(0,0);
                MarkdownAccounts[lot.Region] = account with { Due = account.Due + allowance };
            }
            Shelves[i] = lot with { ProtectedPrice = next };
        }
    }
    internal void PayMarkdown(int month, Func<float> cash, Func<string,float,bool> debit)
    {
        foreach (string region in Regions) {
            if (!MarkdownAccounts.TryGetValue(region,out var account) || account.Due <= 0) continue;
            float opening = cash();
            if (opening <= 0) continue;
            double limit = Math.Min(account.Due, opening);
            // Legacy float-based player settlement; AI uses the exact-wallet overload below.
            float target = (float)(opening - limit);
            if (opening - (double)target > limit) target = MathF.BitIncrement(target);
            float tender = (float)(opening - (double)target);
            if (opening - (double)(opening - tender) > limit) tender = MathF.BitDecrement(tender);
            if (opening - tender >= opening || !debit(region,tender)) continue;
            double paid = opening - (double)cash();
            if (paid <= 0) continue;
            MarkdownAccounts[region] = account with { Due = account.Due - paid, Received = account.Received + paid };
            MarkdownPayments.Add(new(month,paid,region));
        }
    }
    internal decimal PayMarkdownExact(int month, Func<decimal> cash, Action<string, decimal> debit)
    {
        decimal total = 0;
        foreach (string region in Regions) {
            if (!MarkdownAccounts.TryGetValue(region, out var account) || account.Due <= 0) continue;
            decimal paid = ExactTradeTender(account.Due, cash());
            if (paid <= 0) continue;
            debit(region, paid);
            MarkdownAccounts[region] = account with { Due = ExactTradeRemainder(account.Due, paid), Received = account.Received + (double)paid };
            MarkdownPayments.Add(new(month, (double)paid, region));
            total += paid;
        }
        return total;
    }

    // Existing contracts persist double claims. Tender and reduction share the same decimal
    // conversion, so fully funded claims close even if the float projection cannot move.
    internal static decimal ExactTradeTender(double due, decimal available) =>
        due > 0 && available > 0 ? due >= (double)decimal.MaxValue ? available : Math.Min((decimal)due, available) : 0;

    internal static double ExactTradeRemainder(double due, decimal paid) => paid <= 0 ? due :
        due >= (double)decimal.MaxValue ? Math.Max(0, due - (double)paid) : (double)Math.Max(0, (decimal)due - paid);

    internal double WriteOffMarkdown()
    {
        double due = MarkdownDue;
        foreach (string region in Regions)
            if (MarkdownAccounts.TryGetValue(region,out var account) && account.Due > 0)
                MarkdownAccounts[region] = account with { Due = 0, WrittenOff = account.WrittenOff + account.Due };
        return due;
    }
    internal static int DealerTerm(string region) => EconomicRegionCatalog.LegacyId(region) == "EM" ? 4 : region == "NA" ? 2 : 3;
    internal void Deliver(int device, string region, int units, double price, int month, int term, double? unitBasis = null, decimal? invoice = null, FixF21ForeignAmount foreign = null,
        string origin = null, decimal duty = 0, string departureRegion = null)
    {
        if (units <= 0 || !(price > 0) || term is < 2 or > 4) throw new ArgumentOutOfRangeException();
        Shelves.Add(new(device, region, units, price) { UnitBasis = unitBasis, Origin = origin });
        Invoices.Add(new(month + term, invoice.HasValue ? (double)invoice.Value : units * price, region) { Foreign = foreign, Origin = origin, ImportDuty = duty, DepartureRegion = departureRegion });
    }
    internal double DeliverWholesale(int device, string region, int units, double retail, int month,
        FixF13DealerPlan plan, double unitBasis, double excessCover, DistributionInvoice shipment = null)
    {
        double revenue = shipment?.Amount ?? units * retail * (1 - FixF13DealerTerms.Commission(plan));
        Shelves.Add(new(device, region, units, retail) { UnitBasis = unitBasis, Origin = shipment?.Origin });
        F13Wholesale.Add(new(month, device, region, revenue, units * unitBasis));
        int term = FixF13DealerTerms.Months(region, plan);
        if (term > 0) {
            Invoices.Add((shipment ?? new(month + term, revenue, region)) with {
                Due = month + term, OverdueShare = FixF13DealerTerms.OverdueShare(region, excessCover), Accrued = true
            });
            return 0;
        }
        Payments.Add(new(month, revenue, region, true) { B12PaidAtShipment = true });
        Collections += revenue;
        return revenue;
    }

    internal double Collect(int month) => Collect(month, null, out _);

    internal double Collect(int month, Func<DistributionInvoice,int,decimal> exchangeRate, out decimal exchangeGain)
    {
        exchangeGain = 0;
        var matured = Invoices.Where(i => i.Due <= month).ToArray();
        Invoices.RemoveAll(i => i.Due <= month);
        Payments.RemoveAll(p => month - p.Month >= 12);
        MarkdownPayments.RemoveAll(p => month - p.Month >= 12);
        F13Wholesale.RemoveAll(p => month - p.Month >= 12);
        F13BadDebts.RemoveAll(p => month - p.Month >= 12);
        double collected = 0;
        foreach (var invoice in matured) {
            double deferred = invoice.Overdue ? 0 : invoice.Amount * invoice.OverdueShare;
            double loss = invoice.Overdue ? B12DealerFinance.B12DefaultLoss(invoice) : 0;
            double booked = invoice.Amount - deferred - loss;
            double payment = booked;
            if (booked > 0 && invoice.Foreign is {} foreign && exchangeRate != null)
                payment = (double)(foreign with { Units = foreign.Units * (decimal)(booked / invoice.Amount) }).Convert(exchangeRate(invoice, month));
            decimal gain = (decimal)payment - (decimal)booked;
            exchangeGain += gain;
            if (payment > 0) Payments.Add(new(month, payment, invoice.Region, invoice.Accrued) { ForeignExchangeGain = gain });
            if (loss > 0) F13BadDebts.Add(new(month, invoice.Region, loss));
            if (deferred > 0) Invoices.Add(invoice with { Amount = deferred, Overdue = true, Due = month + 1,
                Foreign = invoice.Foreign is {} fx ? fx with { Units = fx.Units * (decimal)(deferred / invoice.Amount) } : null });
            collected += payment;
        }
        Collections += collected;
        return collected;
    }
    internal int TakeStock(int device, string region, int requested) => TakeStock(device, region, requested, 0, out _);
    internal int TakeStock(int device, string region, int requested, double legacyBasis, out double basis)
    {
        basis = 0;
        int left = requested;
        for (int i = 0; i < Shelves.Count && left > 0; i++) {
            var lot = Shelves[i];
            if (lot.Device != device || lot.Region != region) continue;
            int take = Math.Min(lot.Units, left);
            basis += take * (lot.UnitBasis ?? legacyBasis);
            Shelves[i] = lot with { Units = lot.Units - take };
            left -= take;
        }
        Shelves.RemoveAll(l => l.Units == 0);
        return requested - left;
    }
    internal (double Commission, double Bandwidth) StoreSettlement(int month)
    {
        var rows = Receipts.Where(r => r.Month == month && r.Hosted);
        return (rows.Sum(r => r.Tax), rows.Sum(r => r.Delivery));
    }
    internal void Record(DistributionReceipt receipt)
    {
        Receipts.Add(receipt);
    }
    void IJsonOnDeserialized.OnDeserialized()
    {
        static bool Amount(double v) => double.IsFinite(v) && v >= 0;
        static bool Bid(DistributionBid b) => b != null && Regions.Contains(b.Region) && !string.IsNullOrEmpty(b.Category) &&
            Enum.IsDefined(b.HardwarePlan) && !string.IsNullOrEmpty(b.Item) && b.Close > 0 && b.Close % 3 == 0 && b.Budget > 0 && b.RivalBid >= 0;
        if (LastClose < -1 || StandingBids == null ||
            StandingBids.Any(b => b == null || !Regions.Contains(b.Region) || string.IsNullOrWhiteSpace(b.Item) ||
                string.IsNullOrWhiteSpace(b.Category) || b.Initial < 1 || b.Limit < b.Initial || b.Limit > 1_000_000 || !Enum.IsDefined(b.HardwarePlan)) ||
            StandingBids.DistinctBy(b => (b.Region, b.Category)).Count() != StandingBids.Count ||
            RegionalPublishers == null || RegionalPublishers.Any(pair => !Regions.Contains(pair.Key) || pair.Value == null ||
                string.IsNullOrWhiteSpace(pair.Value.Name) || !double.IsFinite(pair.Value.Fee) || pair.Value.Fee is < 0 or > 1 || pair.Value.EndsBefore < 0 ||
                !double.IsFinite(pair.Value.Reach) || pair.Value.Reach <= 0 || pair.Value.SettlementMonths < 0) ||
            ExclusiveRenewals == null || ExclusiveRenewals.Any(pair => pair.Value == null ||
                !IndustryDistributionTerms.ValidExclusiveMonths(pair.Value.Months) || pair.Value.Advance <= 0) ||
            Bids == null || Bids.Any(b => !Bid(b) || b.Close <= LastClose) || Bids.DistinctBy(b => (b.Region,b.Category)).Count() != Bids.Count ||
            Awards == null || Awards.Any(a => a == null || !Bid(a.Bid) || !Amount(a.RivalPaid) || a.RivalPaid > a.Bid.RivalBid || a.Bid.Close > LastClose || a.Won != (a.Bid.Budget > a.Bid.RivalBid && !a.Unfunded)) ||
            Shelves == null || Shelves.Any(l => l == null || l.Device <= 0 || !Regions.Contains(l.Region) || l.Units <= 0 || !Amount(l.ProtectedPrice) || l.ProtectedPrice == 0 || !FixF21HardwareOrigin.ValidRegion(l.Origin) || l.UnitBasis is double basis && !Amount(basis)) ||
            F13Wholesale == null || F13Wholesale.Any(r => r == null || r.Month < 0 || r.Device <= 0 || !Regions.Contains(r.Region) || !Amount(r.Revenue) || !Amount(r.Basis)) ||
            F13BadDebts == null || F13BadDebts.Any(r => r == null || r.Month < 0 || !Regions.Contains(r.Region) || !Amount(r.Amount)) ||
            Invoices == null || Invoices.Any(i => i == null || i.Due <= LastClose || !Amount(i.Amount) || !Amount(i.OverdueShare) || i.OverdueShare > 1 || i.Region != null && !Regions.Contains(i.Region) ||
                i.ImportDuty < 0 || !FixF21HardwareOrigin.ValidRegion(i.Origin) || !FixF21HardwareOrigin.ValidRegion(i.DepartureRegion) ||
                i.Foreign is { } fx && (i.Region == null || string.IsNullOrWhiteSpace(fx.Currency) || fx.Units <= 0 || fx.BookingRate <= 0)) ||
            Payments == null || Payments.Any(p => p == null || p.Month < 0 || p.Month > LastClose || !Amount(p.Amount) || p.Region != null && !Regions.Contains(p.Region)) ||
            Receipts == null || Receipts.Any(r => r == null || r.Month > LastClose || r.Month < 0 || !Regions.Contains(r.Region) || r.Units < 0 || r.Gray < 0 || r.Gray > r.Units || !Amount(r.Gross) || !Amount(r.Tax) || !double.IsFinite(r.Cash) || !Amount(r.LostPremium) || !Amount(r.Delivery) || r.ImportDuty < 0) ||
            MarkdownPayments == null || MarkdownPayments.Any(p => p == null || p.Month < 0 || !Regions.Contains(p.Region) || !Amount(p.Amount)) ||
            MarkdownAccounts == null || MarkdownAccounts.Any(r => !Regions.Contains(r.Key) || r.Value == null || !Amount(r.Value.Due) || !Amount(r.Value.Received) || !Amount(r.Value.WrittenOff)) ||
            !Amount(ProtectionDue) || !Amount(ProtectionPaid) || !Amount(Collections) || FirstPartyWindows == null || FirstPartyWindows.Any(w => string.IsNullOrWhiteSpace(w.Key) || w.Value < 0) ||
            Flagships == null || Flagships.Any(p => p.Key <= 0 || string.IsNullOrWhiteSpace(p.Value)) || StudioSignings == null)
            throw new JsonException("Invalid regional distribution ledger");
    }
}

internal static class IndustryDistributionMarket
{
    internal static double GrayShare(double destination, double source, double connectivity, bool locked) => locked || source >= destination ? 0 :
        Math.Clamp((1 - source / destination) * connectivity, 0, .8);
    internal static DistributionRights Rights(bool exclusive, int until, int month) => !exclusive || until >= 0 && month > until ?
        DistributionRights.Multi : until < 0 ? DistributionRights.Exclusive : DistributionRights.Timed;
    internal static double ValueAppeal(double priceRatio, double bomRatio, double powerRatio, double review, double gameplay) =>
        Math.Clamp(1.25 - priceRatio, 0, 1) * Math.Clamp(1.3 - bomRatio, 0, 1) * Math.Clamp(1.4 - powerRatio, 0, 1) *
        Math.Clamp((review + gameplay - 100) / 80, 0, 1);
    internal static double PriceAdjustedPiracy(double baseline, double priceRatio, double purchasingPower)
    {
        if (priceRatio <= 0 || baseline <= 0) return 0;
        var rules = ProjectReleaseRules.Settings;
        double affordability = priceRatio / Math.Max(.01, purchasingPower);
        return Math.Clamp(baseline * Math.Pow(affordability, rules.PiracyPriceElasticity), 0, rules.PiracyRateCeiling);
    }

    internal static int Orders(double available, double appeal, double priceRatio, double purchasingPower, double piracy) =>
        (int)Math.Clamp(Math.Floor(Math.Max(0, available) * Math.Clamp(appeal,0,1) * Math.Clamp(purchasingPower / priceRatio,.2,2) * (1-piracy)),0,int.MaxValue);
}
