using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData
{
    public IndustryCompetitorIntelligence Intelligence { get; set; } = new();
}

internal sealed record CompetitorIntelRules(int QuarterMonths, int DisclosureDelay, double PrivateCashBand,
    double ListedCashBand, double SalesBand, double ExpoBand, double TeardownBand, double PoachBand,
    int PatentDelayMin, int PatentDelayMax, double PatentAccuracy, int ExpoLeadMin, int ExpoLeadMax, int ExpoInterval,
    int ReverseDelay, double PrivatePrior, double SalesCashMultiple, double DistressCash, int MaxPromiseLead,
    int GraceMonths, double PerformanceShortfall, double OwnWait, double RivalWait, double CredibilityAfterMiss,
    double BrandLoss, double ClaimPremium, int GameReleaseDelay, double GameThemeAccuracy);

public sealed record CompetitorSegment(string Division, double Revenue, double Ebitda);
public sealed record CompetitorFiling(int Month, double Cash, double Revenue, double Ebitda, double? DebtRatio,
    double MarketCap, double? Inventory, CompetitorSegment[] Segments, long Sales = 0)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CompetitorAuditSummary Audit { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PatentRevenueWindow? PatentRevenue { get; init; }
}
public sealed record CompetitorSignal(string Channel, string Subject, int Month, int Available, double Value = 0,
    int? Recipient = null, string Feature = "")
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string Project { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ResearchCommitment { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? JobOpenings { get; init; }
}
public sealed record CompetitorPromise(string Product, int Announced, int Due, double Claim);
public sealed record CompetitorPublicAnnouncement(int Announced, int Due, double Claim);
public sealed record CompetitorRetailQuote(int Month, double Price, double? MinimumPriceRatio);
public sealed class CompetitorDisclosures
{
    public int Id { get; set; }
    public bool Listed { get; set; }
    public bool ForcedPrivate { get; set; }
    public int LastMonth { get; set; } = -1;
    public double RetailPrice { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CompetitorRetailQuote> RetailQuotes { get; set; }
    public long Sales { get; set; }
    public double MarketTurnover { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PatentRevenueWindow? MarketPatentRevenue { get; set; }
    public double Credibility { get; set; } = 1;
    public CompetitorPromise Promise { get; set; }
    public int LastMiss { get; set; } = -1;
    public List<CompetitorFiling> Filings { get; set; } = [];
    public List<CompetitorSignal> Signals { get; set; } = [];
}
public readonly record struct CompetitorIntelRange(double Minimum, double Maximum);
public readonly record struct CompetitorResearchObservation(int Month, int Available, string Direction,
    double DirectionConfidence, CompetitorIntelRange? Funding);
public readonly record struct CompetitorExpoObservation(int Month, int Available, string Feature,
    int FirstLaunchMonth, int LastLaunchMonth, CompetitorIntelRange Compute, double PublisherCredibility);
public readonly record struct CompetitorRecruitmentObservation(int Month, int Available, string Direction, int? Openings);

public sealed record CompetitorBelief(int Observer, int Target, bool Listed, double EstimatedCash, double CashErrorBand,
    int FilingMonth, double RetailPrice, long EstimatedSales, CompetitorFiling Accounts, double? EstimatedPerformance,
    double? PerformanceBand, string SuspectedRoute, double? ProcessD0, int LastPoachMonth, string Jobs, string Feature, string Department, double? InterviewD0)
{
    public CompetitorResearchObservation? Research { get; init; }
    internal PatentRevenueWindow? EstimatedPatentRevenue { get; init; }
    public CompetitorExpoObservation? Expo { get; init; }
    public CompetitorRecruitmentObservation? Recruitment { get; init; }
    public int? TeardownMonth { get; init; }
    public CompetitorDatedRange? CashRange { get; init; }
    public CompetitorDatedRange? Valuation { get; init; }
    public CompetitorDatedRange? PlatformShare { get; init; }
    public double? Trailing12Revenue { get; init; }
    public CompetitorPublicAnnouncement Announcement { get; init; }
    public int? LastPublicMiss { get; init; }
    public double PublisherCredibility { get; init; }
}

public sealed partial class IndustryCompetitorIntelligence
{
    public List<CompetitorDisclosures> Companies { get; set; } = [];
    public int Month { get; set; } = -1;
    public CompetitorSegment HardwareQuarter { get; set; } = new("Hardware",0,0);
    public CompetitorSegment StoreQuarter { get; set; } = new("Store",0,0);
    public CompetitorSegment GraphicsQuarter { get; set; } = new("GraphicsAPI",0,0);
    internal CompetitorFiling ReleasedFiling(int id, int month, bool listed, CompetitorIntelRules rules)
    {
        var row = Find(id);
        return listed && row is { Listed: true, ForcedPrivate: false }
            ? ReadReleasedFiling(row, month - rules.DisclosureDelay) : null;
    }

    private static CompetitorFiling ReadReleasedFiling(CompetitorDisclosures row, int cutoff)
    {
        for (int i = row.Filings.Count - 1; i >= 0; i--)
            if (row.Filings[i].Month <= cutoff) return row.Filings[i];
        return null;
    }

    private static double? ReadTrailingYearRevenue(CompetitorDisclosures row, int through, int period)
    {
        if (12 % period != 0) return null;
        int expected = through;
        double total = 0;
        for (int i = row.Filings.Count - 1; i >= 0; i--) {
            var filing = row.Filings[i];
            if (filing.Month > expected) continue;
            if (filing.Month != expected) return null;
            total += filing.Revenue;
            expected -= period;
            if (expected == through - 12) return double.IsFinite(total) ? total : null;
        }
        return null;
    }

    // Keep stable company ordering in the save; observer-specific estimates are derived from released evidence.
    private int FindCompanyIndex(int id)
    {
        int low = 0, high = Companies.Count - 1;
        while (low <= high) {
            int index = low + (high - low) / 2;
            int candidate = Companies[index].Id;
            if (candidate == id) return index;
            if (candidate < id) low = index + 1;
            else high = index - 1;
        }
        return ~low;
    }

    internal CompetitorDisclosures Find(int id)
    {
        int index = FindCompanyIndex(id);
        return index < 0 ? null : Companies[index];
    }

    internal CompetitorDisclosures Register(int id)
    {
        int index = FindCompanyIndex(id);
        if (index >= 0) return Companies[index];
        var row = new CompetitorDisclosures { Id = id };
        Companies.Insert(~index, row);
        return row;
    }
    partial void ValidateGameReleases(int month);

    internal void Validate(int month)
    {
        if (Month < -1 || Month > month || Companies == null || HardwareQuarter == null || StoreQuarter == null || GraphicsQuarter == null)
            throw new JsonException("Invalid competitor intelligence close");
        ValidateGameReleases(month);
        ValidateMarketEvidence(month);
        int previous = -1;
        foreach (var row in Companies) {
            if (row == null || row.Id <= previous || row.LastMonth > month || row.LastMonth < -1 ||
                !double.IsFinite(row.Credibility) || row.Credibility < 0 || row.Credibility > 1 ||
                !double.IsFinite(row.RetailPrice + row.MarketTurnover) || row.Sales < 0 || row.RetailPrice < 0 ||
                row.MarketPatentRevenue is {} market && !market.Valid ||
                row.RetailQuotes is {} quotes && (quotes.Count == 0 || quotes[^1]?.Month != row.LastMonth ||
                    quotes.Where((quote, index) => quote == null || quote.Month < 0 ||
                        index > 0 && quotes[index - 1].Month >= quote.Month ||
                        !double.IsFinite(quote.Price) || quote.Price < 0 ||
                        quote.MinimumPriceRatio is {} ratio && (!double.IsFinite(ratio) || ratio < 0)).Any()) ||
                row.Filings == null || row.Signals == null || row.ForcedPrivate && row.Listed || !row.Listed && row.Filings.Count > 0 ||
                row.Promise is {} p && (p.Announced > month || p.Due <= p.Announced || !double.IsFinite(p.Claim) || p.Claim <= 0 || string.IsNullOrEmpty(p.Product)) ||
                row.Filings.Any(q => q == null || q.Month > row.LastMonth || q.Month < 0 || q.Segments == null || q.Sales < 0 ||
                    !double.IsFinite(q.Cash + q.Ebitda + q.Revenue + q.MarketCap + (q.DebtRatio ?? 0) + (q.Inventory ?? 0)) ||
                    q.Audit is {} audit && !audit.Valid || q.PatentRevenue is {} legal && !legal.Valid || q.Segments.Any(s => s == null || !double.IsFinite(s.Revenue + s.Ebitda))) ||
                row.Signals.Any(s => s == null || s.Month < 0 || s.Month > month || s.Available < s.Month || !double.IsFinite(s.Value) ||
                    s.Channel is not ("patent" or "jobs" or "expo" or "reverse" or "poach" or "trust" or "catalog" or "tech") || (s.Channel == "poach") != s.Recipient.HasValue ||
                    s.Project != null && (s.Channel != "patent" || string.IsNullOrWhiteSpace(s.Project)) ||
                    s.ResearchCommitment is {} amount && (s.Project == null || !double.IsFinite(amount) || amount <= 0) ||
                    s.JobOpenings is {} seats && (s.Channel != "jobs" || seats <= 0)))
                throw new JsonException("Invalid competitor disclosure");
            previous = row.Id;
        }
    }
    internal void Listing(int id, bool listed)
    {
        var row = Register(id);
        row.Listed = listed && !row.ForcedPrivate;
        if (!row.Listed) row.Filings.Clear();
    }
    internal CompetitorRetailQuote ReleasedRetailQuote(int issuer, int month, CompetitorIntelRules rules)
    {
        var row = Find(issuer);
        if (row == null) return null;
        int cutoff = month - rules.GameReleaseDelay;
        if (row.RetailQuotes is {} quotes) return quotes.FindLast(quote => quote.Month <= cutoff);
        return row.LastMonth >= 0 && row.LastMonth <= cutoff ? new(row.LastMonth, row.RetailPrice, null) : null;
    }

    internal void Close(int id, int month, double price, long sales, double turnover, CompetitorFiling filing, CompetitorIntelRules r,
        PatentRevenueWindow? marketPatentRevenue = null, double? minimumPriceRatio = null)
    {
        var row = Register(id);
        if (month <= row.LastMonth) return;
        if (row.RetailQuotes == null && row.LastMonth >= 0 && row.RetailPrice > 0)
            row.RetailQuotes = [new(row.LastMonth, row.RetailPrice, null)];
        row.LastMonth = month;
        row.RetailPrice = price;
        if (price > 0 || row.RetailQuotes != null) {
            var quotes = row.RetailQuotes ??= [];
            quotes.Add(new(month, price, minimumPriceRatio));
            int released = quotes.FindLastIndex(quote => quote.Month <= month - r.GameReleaseDelay);
            if (released > 0) quotes.RemoveRange(0, released);
        }
        row.Sales = sales;
        row.MarketTurnover = turnover;
        row.MarketPatentRevenue = marketPatentRevenue;
        if (row.Listed && filing != null && filing.Month == month && month % r.QuarterMonths == 0) row.Filings.Add(filing with { Sales = sales });
        // A trailing-year figure needs all four reported quarters, plus the still sealed filings.
        int published = row.Filings.FindLastIndex(x => x.Month <= month - r.DisclosureDelay);
        int discard = published - (12 / r.QuarterMonths - 1);
        if (discard > 0) row.Filings.RemoveRange(0, discard);
        // Only pending and most recent released evidence per recipient/channel survive a close.
        for (int i = row.Signals.Count - 1; i >= 0; --i) {
            var s = row.Signals[i];
            if (s.Available > month) continue;
            for (int j = i + 1; j < row.Signals.Count; j++) {
                var n = row.Signals[j];
                if (n.Channel != s.Channel || n.Recipient != s.Recipient || n.Available > month ||
                    (s.Channel is "catalog" or "tech") && n.Subject != s.Subject) continue;
                row.Signals.RemoveAt(i);
                break;
            }
        }
    }
    internal void Record(int target, CompetitorSignal signal)
    {
        var rows = Register(target).Signals;
        int i = rows.FindIndex(s => s.Channel == signal.Channel && s.Month == signal.Month && s.Recipient == signal.Recipient &&
            (s.Channel is not ("catalog" or "tech") || s.Subject == signal.Subject));
        if (i >= 0) rows[i] = signal; else rows.Add(signal);
    }
    internal void WithdrawUnreleasedResearch(int target, string project, int month)
    {
        Find(target)?.Signals.RemoveAll(s => s.Project == project && s.Available > month);
    }
    private static CompetitorIntelRange EstimateRange(double estimate, double band) =>
        new(estimate / (1 + band), estimate / (1 - band));

    internal static double Draw(int seed, int observer, int target, int month, int channel)
    {
        uint h = unchecked((uint)seed);
        unchecked { h = (h ^ (uint)observer) * 16777619; h = (h ^ (uint)target) * 16777619;
            h = (h ^ (uint)month) * 16777619; h = (h ^ (uint)channel) * 16777619;
            h ^= h >> 16; h *= 0x85ebca6b; h ^= h >> 13; }
        return h / ((double)uint.MaxValue + 1);
    }
    internal CompetitorBelief Observe(int observer, int target, int month, int seed, bool forcePrivate, CompetitorIntelRules r)
    {
        var row = Find(target);
        if (month < 0 || row == null || observer == target) return null;
        bool listed = row.Listed && !row.ForcedPrivate && !forcePrivate;
        var filing = listed ? ReadReleasedFiling(row, month - r.DisclosureDelay) : null;
        double? trailing = filing == null ? null : ReadTrailingYearRevenue(row, filing.Month, r.QuarterMonths);
        const int publicObserver = 0;
        double Signed(double band, int date, int channel, int viewer = publicObserver) =>
            Draw(seed, viewer, target, date, channel) < .5 ? -band : band;
        var financials = ObserveMarketFinancials(observer, target, month, filing, listed, r);
        double cash = financials.Cash is {} value ? value.Range.Minimum / 2 + value.Range.Maximum / 2 : r.PrivatePrior;
        double band = financials.Cash is {} bounds && cash > 0 ? (bounds.Range.Maximum - cash) / cash : 0;
        long sales = financials.Units;
        var market = ReleasedMarketSample(target, month, r);
        CompetitorSignal expo = null, teardown = null, poach = null, patent = null, jobs = null;
        int pending = 5;
        for (int i = row.Signals.Count - 1; i >= 0 && pending > 0; i--) {
            var signal = row.Signals[i];
            if (signal.Month > month || signal.Available > month || signal.Recipient.HasValue && signal.Recipient != observer) continue;
            switch (signal.Channel) {
                case "expo" when expo == null: expo = signal; break;
                case "reverse" when teardown == null: teardown = signal; break;
                case "poach" when poach == null: poach = signal; break;
                case "patent" when patent == null: patent = signal; break;
                case "jobs" when jobs == null: jobs = signal; break;
                default: continue;
            }
            pending--;
        }
        var perf = expo != null && (teardown == null || expo.Month >= teardown.Month) ? expo : teardown;
        double? perfBand = perf == null ? null : perf.Channel == "expo" ? r.ExpoBand : r.TeardownBand;
        string route = patent != null && Draw(seed,publicObserver,target,patent.Month,4) < r.PatentAccuracy ? patent.Subject : "";
        CompetitorIntelRange? funding = null;
        if (patent?.ResearchCommitment is {} amount) {
            // Use the existing allowance for unaudited money estimates. This draw is separate from cash and patent direction.
            const int researchFundingChannel = 8;
            double error = (2 * Draw(seed,publicObserver,target,patent.Month,researchFundingChannel) - 1) * r.PrivateCashBand;
            funding = EstimateRange(amount * (1 + error), r.PrivateCashBand);
        }
        bool clearHiring = jobs != null && Draw(seed,publicObserver,target,jobs.Month,11) < r.PatentAccuracy;
        string hiringDirection = clearHiring ? jobs.Subject : "";
        int? openings = jobs?.JobOpenings is int seats ?
            (int)Math.Clamp(Math.Round(seats * (1 + Signed(r.SalesBand,jobs.Month,12))), 1, int.MaxValue) : null;
        double? performance = perf?.Value * (1 + Signed(perfBand ?? 0,perf?.Month ?? month,3));
        return new(observer,target,listed,cash,band,filing?.Month ?? -1,ReleasedRetailQuote(target, month, r)?.Price ?? 0,sales,
            filing == null ? null : filing with { Segments = (CompetitorSegment[])filing.Segments.Clone() },
            performance,perfBand,route,
            poach?.Value * (1 + Signed(r.PoachBand,poach?.Month ?? month,5,observer)),poach?.Month ?? -1,
            hiringDirection,expo?.Feature ?? "",poach?.Subject ?? "",null) {
            CashRange = financials.Cash, Valuation = financials.Value, PlatformShare = PublicPlatformShare(target, month, r), Trailing12Revenue = trailing,
            Announcement = row.Promise is {} promise && promise.Announced <= month ? new(promise.Announced, promise.Due, promise.Claim) : null,
            LastPublicMiss = row.LastMiss >= 0 && row.LastMiss <= month ? row.LastMiss : null,
            PublisherCredibility = row.Credibility,
            EstimatedPatentRevenue = filing?.PatentRevenue ?? (market == null ? null :
                new PatentRevenueWindow(market.Turnover, market.CoveredTurnover)),
            Research = patent == null ? null : new(patent.Month,patent.Available,route,r.PatentAccuracy,funding),
            Expo = expo == null ? null : new(expo.Month,expo.Available,expo.Feature,
                expo.Month + r.ExpoLeadMin,expo.Month + r.ExpoLeadMax,
                EstimateRange(expo.Value * (1 + Signed(r.ExpoBand,expo.Month,3)), r.ExpoBand),row.Credibility),
            Recruitment = jobs == null ? null : new(jobs.Month,jobs.Available,hiringDirection,openings),
            TeardownMonth = teardown == null || perf != teardown ? null : teardown.Month
        };
    }
    internal bool Announce(int id, string product, int month, int due, double claim, CompetitorIntelRules r)
    {
        var row = Register(id);
        if (row.Promise != null || string.IsNullOrWhiteSpace(product) || !double.IsFinite(claim) || claim <= 0 || due <= month || due - month > r.MaxPromiseLead) return false;
        row.Promise = new(product,month,due,claim);
        return true;
    }
    internal double Waiting(int maker, int month, CompetitorIntelRules r)
    {
        double own = 0, rival = 0;
        foreach (var row in Companies) if (row.Promise is {} p && p.Announced <= month && month <= p.Due + r.GraceMonths) {
            if (maker == row.Id) own = r.OwnWait * row.Credibility;
            else rival = Math.Max(rival,r.RivalWait * row.Credibility);
        }
        return own + rival;
    }
    // Return a brand debit once. Only shipment of the announced product can satisfy its promise.
    internal double Resolve(int id, int month, string shipped, double performance, CompetitorIntelRules r)
    {
        var row = Find(id);
        if (row?.Promise is not {} p) return 0;
        bool delivered = shipped == p.Product && performance > 0 && double.IsFinite(performance);
        bool missed = month > p.Due + r.GraceMonths || delivered && performance < p.Claim * (1 - r.PerformanceShortfall);
        if (!delivered && !missed) return 0;
        row.Promise = null;
        if (!missed) return 0;
        row.LastMiss = month;
        row.Credibility *= r.CredibilityAfterMiss;
        return r.BrandLoss;
    }
}
