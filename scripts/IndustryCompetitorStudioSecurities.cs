using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

public sealed record IndustryStudioListing(int CompanyId, string Company, int Shares, int FounderShares,
    float Quote, float DividendRate, float ExpectedProfit);

public sealed record IndustryStudioTrade(int InvestorId, string Investor, int IssuerId, string Issuer, int Shares, float Quote);

public sealed record IndustryStudioSecuritiesOrders(int SignedMonth, List<IndustryStudioListing> Listings, List<IndustryStudioTrade> Trades)
{
    public List<StudioFiling> Filings { get; init; } = new();
}

public partial class IndustryCampaignData
{
    public IndustryStudioSecuritiesOrders StudioSecuritiesOrders { get; set; }
}

public partial class GameManager
{
    internal IndustryStudioSecuritiesOrders PendingStudioSecuritiesOrders {
        get => Industry.StudioSecuritiesOrders;
        set => Industry.StudioSecuritiesOrders = value;
    }

    internal bool CanReadSecuritiesClose(AIStudio studio, int companyId)
    {
        if (KernelPhase == IndustryKernelPhase.Rivals && _rivalDecisionStudios.TryGetValue(studio.Name, out var closed) &&
            ReferenceEquals(studio, closed.Studio)) return closed.Eligible && !closed.Controlled && !closed.InCourt;
        return !ControlsCorporateStudio(studio) && (!HasIndustryCampaign || !CourtFrozen(companyId)) && IndustryDecisionRosterIncludes(studio.Name);
    }

    internal double StudioInvestorIndependence(AIStudio studio, int id, ulong seed)
    {
        // Own staff and company size determine research capacity. Keep the personal component stable across reviews.
        double aptitude = CompetitorBoardPolicy.Draw(seed, 0, id, 310);
        int management = 0;
        foreach (var person in Recruitment.Roster(studio.Name))
            management = Math.Max(management, F19RivalManagementAbility(person));
        double scale = Math.Clamp(Math.Log2(1 + studio.EmployeeCount / 20d) / 4, 0, 1);
        return Math.Clamp(.45 * aptitude + .35 * scale + .4 * management / 100d, 0, 1);
    }

    internal CompetitorFiling ReadStudioSecuritiesFiling(int id, int month) =>
        Intel.ReleasedFiling(id, month, true, IntelConfig.Value);

    private static void ValidateIndustryStudioSecurities(IndustryCampaignData state)
    {
        if (state.StudioOfferings == null || state.StudioOfferings.Any(p => p.Key <= 0 || p.Key > state.CompanyRegister.Companies.Count ||
            p.Value == null || string.IsNullOrEmpty(p.Value.Company) || p.Value.BaseShares <= 0 || p.Value.DueDay <= 0 || p.Value.OfferCents is < 0 or > 10000000 ||
            !float.IsFinite(p.Value.DividendRate) || p.Value.DividendRate is < 0 or > .25f || !float.IsFinite(p.Value.ExpectedProfit)))
            throw new JsonException("Invalid competitor offering");
        if (state.StudioSecuritiesOrders is not {} orders) return;
        if (orders.SignedMonth < 0 || orders.SignedMonth > state.LastMonth || orders.Listings == null || orders.Trades == null ||
            orders.Listings.Any(o => o == null || o.CompanyId <= 0 || string.IsNullOrEmpty(o.Company) || o.Shares is < 10000 or > 20000 ||
                o.FounderShares <= 0 || o.FounderShares >= o.Shares || !float.IsFinite(o.Quote) || o.Quote < 3 ||
                !float.IsFinite(o.DividendRate) || o.DividendRate is < 0 or > .25f || !float.IsFinite(o.ExpectedProfit)) ||
            orders.Trades.Any(o => o == null || o.InvestorId <= 0 || o.IssuerId <= 0 || o.InvestorId == o.IssuerId ||
                string.IsNullOrEmpty(o.Investor) || string.IsNullOrEmpty(o.Issuer) || o.Shares == 0 || o.Shares == int.MinValue ||
                !float.IsFinite(o.Quote) || o.Quote <= 0) ||
            orders.Filings == null || orders.Filings.Any(o => o == null || o.CompanyId <= 0 || string.IsNullOrEmpty(o.Company)) ||
            orders.Listings.Select(o => o.CompanyId).Concat(orders.Filings.Select(o => o.CompanyId)).Concat(orders.Trades.Select(o => o.InvestorId)).Distinct().Count() != orders.Listings.Count + orders.Trades.Count + orders.Filings.Count)
            throw new JsonException("Invalid queued studio securities decisions");
    }
}

public partial class CompetitorAI
{
    private static bool StudioEligibleToList(AIStudio studio, int month) => !studio.IsListed && !studio.MarketRecord.Delisted &&
        studio.Shareholders.Count == 0 && studio.Reputation >= 55 && month - studio.FoundedMonth > 24 && studio.Money > 50000;

    private readonly record struct StudioSecuritiesActor(int Id, int StudioIndex, bool Scheduled, bool Suspended, bool CanIssue);
    private readonly record struct StudioSecuritiesIssuer(int Id, string Name, float Quote, int PublicShares,
        double CrowdSignal, double FundamentalSignal);
    private readonly record struct StudioSecuritiesHolding(int IssuerIndex, int Shares);
    private readonly record struct StudioSecuritiesInvestor(int Id, string Name, float Cash, double InvestmentCash, bool Suspended,
        bool CanFile, bool HasPortfolio, int HoldingStart, int HoldingCount, List<int> ExcludedBuys, double Independence);

    private readonly List<StudioSecuritiesActor> _securitiesActors = new();
    private readonly List<StudioSecuritiesInvestor> _securitiesInvestors = new();
    private readonly List<StudioSecuritiesIssuer> _securitiesIssuers = new();
    private readonly List<StudioSecuritiesHolding> _securitiesHoldings = new();
    private readonly HashSet<string> _securitiesTradingNames = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (int Index, Dictionary<string, int> Shares)> _securitiesRegisters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<int>> _securitiesExcludedBuys = new(StringComparer.Ordinal);
    private readonly List<List<int>> _securitiesExclusionLists = new();
    private readonly Dictionary<AIStudio, int> _securitiesPayrollMonths = new();
    private readonly Dictionary<string, double> _securitiesCommitments = new(StringComparer.Ordinal);

    internal void PlanIndustryStudioSecurities(int month)
    {
        if (_gm.PendingStudioSecuritiesOrders != null) return;
        try {
            ReadStudioSecuritiesClose(month);
            if (_securitiesInvestors.Count == 0) return;
            var orders = DecideStudioSecuritiesOrders(month, IndustrySeed, _securitiesInvestors, _securitiesIssuers, _securitiesHoldings);
            if (orders != null) _gm.PendingStudioSecuritiesOrders = orders;
        } finally {
            for (int i = 0; i < _securitiesExcludedBuys.Count; i++) _securitiesExclusionLists[i].Clear();
            _securitiesExcludedBuys.Clear();
            _securitiesRegisters.Clear();
            _securitiesTradingNames.Clear();
            _securitiesPayrollMonths.Clear();
            _securitiesCommitments.Clear();
            _securitiesInvestors.Clear();
            _securitiesIssuers.Clear();
            _securitiesHoldings.Clear();
            _securitiesActors.Clear();
        }
    }

    private void ExcludeSecuritiesBuy(string holder, int issuer)
    {
        if (!_securitiesExcludedBuys.TryGetValue(holder, out var excluded)) {
            int index = _securitiesExcludedBuys.Count;
            if (index == _securitiesExclusionLists.Count) _securitiesExclusionLists.Add(new());
            excluded = _securitiesExclusionLists[index];
            _securitiesExcludedBuys.Add(holder, excluded);
        }
        excluded.Add(issuer);
    }

    private void ReadStudioSecuritiesClose(int month)
    {
        int phase = month % 3;
        var actors = _securitiesActors;
        var tradingNames = _securitiesTradingNames;
        var registers = _securitiesRegisters;
        var issuers = _securitiesIssuers;
        bool hasScheduled = false, canDrawTrade = false, inCompanyOrder = true;
        for (int i = 0; i < Studios.Count; i++) {
            var studio = Studios[i];
            if (!studio.IsOperating) continue;
            int id = _gm.CompetitorCompanyId(studio.Name);
            if (id <= 0) continue;
            bool scheduled = id % 3 == phase;
            bool listed = studio.IsListed && !studio.MarketRecord.Delisted && studio.SharesOutstanding > 0;
            if ((!scheduled && !listed) || !_gm.CanReadSecuritiesClose(studio, id)) continue;
            bool suspended = studio.MarketStatus == StudioMarketStatus.Suspended;
            bool canIssue = listed && !suspended;
            if (scheduled) {
                hasScheduled = true;
                if (!suspended) {
                    canDrawTrade = true;
                    if (CanAffordSecuritiesReserve(studio.Money)) tradingNames.Add(studio.Name);
                }
            }
            if (scheduled || canIssue) {
                if (actors.Count > 0 && id < actors[^1].Id) inCompanyOrder = false;
                actors.Add(new(id, i, scheduled, suspended, canIssue));
            }
        }
        if (!hasScheduled) return;
        // Preserve source order for equal IDs, even when a migrated roster needs sorting.
        if (!inCompanyOrder) actors.Sort(static (left, right) => left.Id == right.Id
            ? left.StudioIndex.CompareTo(right.StudioIndex) : left.Id.CompareTo(right.Id));

        bool hasBuyers = tradingNames.Count != 0;
        float cheapestBuyQuote = float.PositiveInfinity;
        if (canDrawTrade) foreach (var (id, studioIndex, _, _, canIssue) in actors) {
            if (!canIssue) continue;
            var studio = Studios[studioIndex];
            float quote = _gm.ReadRivalDecisionQuote(studio);
            if (!float.IsFinite(quote) || quote <= 0) continue;
            string name = studio.Name;
            var shares = studio.Shareholders;
            int index = issuers.Count;
            int publicShares = shares.GetValueOrDefault(StudioShares.Public);
            double crowd = hasBuyers ? ReadStudioCrowdSignal(studio, month) : 0;
            var filing = hasBuyers ? _gm.ReadStudioSecuritiesFiling(id, month) : null;
            issuers.Add(new(id, name, quote, publicShares, crowd, ReadStudioFundamentalSignal(filing, quote, studio.SharesOutstanding)));
            if (publicShares >= 5) cheapestBuyQuote = Math.Min(cheapestBuyQuote, quote);
            if (!hasBuyers) continue;
            registers.Add(name, (index, shares));
            if (tradingNames.Contains(name)) ExcludeSecuritiesBuy(name, index);
            int outstanding = studio.SharesOutstanding;
            foreach (var (holder, count) in shares) {
                if (holder != name && holder is not (StudioShares.Player or StudioShares.Founder or StudioShares.Public or
                    StudioShares.Institution or StudioShares.Creditors) && count / (double)outstanding > .15 && tradingNames.Contains(holder))
                    ExcludeSecuritiesBuy(holder, index);
            }
        }
        bool readCommitments = true;
        foreach (var (id, studioIndex, scheduled, suspended, _) in actors) {
            if (!scheduled) continue;
            var studio = Studios[studioIndex];
            string name = studio.Name;
            float cash = studio.Money;
            bool canFile = !suspended && !studio.MarketRecord.Delisted &&
                (studio.IsListed ? studio.SharesOutstanding > 0 && studio.Money < studio.MonthlyStaffCost : _gm.GetCompanyFinance(id).CanRaiseCapital) &&
                !_gm.HasStudioOffering(id) && (studio.FinanceBook?.RetryDay ?? 0) <= _gm.BusinessDay;

            // A stale portfolio entry still enables the sell draw. Only registered shares can actually be sold.
            bool hasPortfolio = studio.Portfolio.Count > 0;
            bool trade = !suspended && CanAffordSecuritiesReserve(cash);
            int holdingStart = _securitiesHoldings.Count;
            if (trade && hasPortfolio && registers.Count > 0) {
                foreach (var issuerName in studio.Portfolio.Keys) {
                    if (!registers.TryGetValue(issuerName, out var register) || issuers[register.Index].Id == id) continue;
                    int held = register.Shares.GetValueOrDefault(name);
                    if (held > 0) _securitiesHoldings.Add(new(register.Index, held));
                }
            }
            int holdingCount = _securitiesHoldings.Count - holdingStart;
            if (holdingCount > 1) _securitiesHoldings.Sort(holdingStart, holdingCount, SecuritiesHoldingOrder);

            _securitiesExcludedBuys.TryGetValue(name, out var excluded);
            double investmentCash = 0;
            // A buy needs five public shares even at the largest possible reserve. The RNG still sees the full issuer pool.
            if (issuers.Count > (excluded?.Count ?? 0) && tradingNames.Contains(name) &&
                !(cash * (30 / 100f) / (double)cheapestBuyQuote < 5)) {
                if (readCommitments) {
                    ReadSecuritiesPayrollAndCommitments();
                    readCommitments = false;
                }
                investmentCash = _gm.ReadSecuritiesInvestmentCash(studio, _securitiesPayrollMonths.GetValueOrDefault(studio),
                    _securitiesCommitments.GetValueOrDefault(name));
            }
            double independence = investmentCash > 0 ? _gm.StudioInvestorIndependence(studio, id, IndustrySeed) : 0;
            _securitiesInvestors.Add(new(id, name, cash, investmentCash, suspended, canFile, hasPortfolio, holdingStart, holdingCount, excluded, independence));
        }
    }

    private static readonly IComparer<StudioSecuritiesHolding> SecuritiesHoldingOrder = Comparer<StudioSecuritiesHolding>.Create(
        static (left, right) => left.IssuerIndex.CompareTo(right.IssuerIndex));

    private void ReadSecuritiesPayrollAndCommitments()
    {
        _gm.ReadSecuritiesCommitments(_securitiesCommitments);
        foreach (var work in UpcomingReleases) {
            if (!_securitiesPayrollMonths.TryGetValue(work.studio, out int months) || work.monthsUntil > months)
                _securitiesPayrollMonths[work.studio] = work.monthsUntil;
        }
    }

    // Only omit holding data when every possible reserve would reject the trade. The draw still runs.
    private static bool CanAffordSecuritiesReserve(float cash) => !(cash * (30 / 100f) < 5000);

    private static double ReadStudioCrowdSignal(AIStudio studio, int month)
    {
        // Use chart closes already visible before this decision and aggregate executed volume.
        // Trading volume has no side, so it confirms attention only.
        var latest = studio.PriceHistory.FindLast(row => row.month < month);
        var previous = studio.PriceHistory.FindLast(row => row.month <= month - 4);
        if (latest.month < month - 2 || previous.month < month - 7 || latest.month <= previous.month ||
            !float.IsFinite(latest.price) || !float.IsFinite(previous.price) || latest.price <= 0 || previous.price <= 0) return 0;
        double trend = Math.Clamp(Math.Log(latest.price / (double)previous.price) * 3, -1, 1);
        double turnover = float.IsFinite(studio.TradingVolume)
            ? Math.Clamp(studio.TradingVolume / (double)studio.SharesOutstanding * 8, 0, 1) : 0;
        return trend * (.65 + .35 * turnover);
    }

    private static double ReadStudioFundamentalSignal(CompetitorFiling filing, float quote, int shares)
    {
        if (filing == null || !double.IsFinite(filing.Ebitda)) return 0;
        double earningsYield = 4 * filing.Ebitda / (quote * (double)shares);
        double debtRisk = filing.DebtRatio is double debt && double.IsFinite(debt) ? Math.Clamp(debt, 0, 1) : 0;
        return Math.Clamp(earningsYield * 4, -1, 1) - .5 * debtRisk;
    }

    private static int ReadEligibleIssuer(int position, List<int> excluded)
    {
        // Exclusions are sorted by issuer index.
        if (excluded != null) foreach (int blocked in excluded) {
            if (blocked > position) break;
            position++;
        }
        return position;
    }

    private static double StudioBuyPreference(StudioSecuritiesInvestor buyer, StudioSecuritiesIssuer issuer) =>
        (1 - buyer.Independence) * issuer.CrowdSignal + buyer.Independence * issuer.FundamentalSignal;

    private static int AffordableStudioShares(StudioSecuritiesIssuer issuer, double budget) =>
        (int)Math.Min(issuer.PublicShares, budget / issuer.Quote);

    private static IndustryStudioSecuritiesOrders DecideStudioSecuritiesOrders(int month, ulong seed,
        List<StudioSecuritiesInvestor> investors, List<StudioSecuritiesIssuer> issuers, List<StudioSecuritiesHolding> holdings)
    {
        List<StudioFiling> filings = null;
        List<IndustryStudioTrade> trades = null;
        using var random = new RandomNumberGenerator { Seed = seed ^ 0xe2ad4d2ba1f7c5b1UL ^ (uint)month };
        for (int i = 0; i < investors.Count; i++) {
            var investor = investors[i];
            if (investor.CanFile && random.RandiRange(0, 100) < 10) {
                (filings ??= new()).Add(new(investor.Id, investor.Name));
                continue;
            }
            if (issuers.Count == 0 || investor.Suspended || random.RandiRange(0, 100) > 60) continue;
            float reserve = investor.Cash * (random.RandiRange(10, 30) / 100f);
            if (reserve < 5000) continue;
            if (investor.HasPortfolio && random.RandiRange(0, 100) < 30) {
                if (investor.HoldingCount == 0) continue;
                var holding = holdings[investor.HoldingStart + random.RandiRange(0, investor.HoldingCount - 1)];
                var issuer = issuers[holding.IssuerIndex];
                int sale = random.RandiRange(Math.Max(1, holding.Shares / 4), holding.Shares);
                (trades ??= new()).Add(new(investor.Id, investor.Name, issuer.Id, issuer.Name, -sale, issuer.Quote));
            } else {
                var excluded = investor.ExcludedBuys;
                int eligible = issuers.Count - (excluded?.Count ?? 0);
                if (eligible == 0) continue;
                int position = ReadEligibleIssuer(random.RandiRange(0, eligible - 1), excluded);
                var issuer = issuers[position];
                double budget = Math.Min(reserve, investor.InvestmentCash);
                int maximum = AffordableStudioShares(issuer, budget);
                // Compare a small public watchlist. Independent draws keep this separate from the existing order RNG.
                if (maximum >= 5) {
                    int initialMaximum = maximum;
                    int quantity = random.RandiRange(Math.Max(1, initialMaximum / 4), initialMaximum);
                    double best = StudioBuyPreference(investor, issuer);
                    for (int lane = 0; lane < 3 && eligible > 1; lane++) {
                        int rank = (int)(CompetitorBoardPolicy.Draw(seed, month, investor.Id, 311, lane) * eligible);
                        var candidate = issuers[ReadEligibleIssuer(rank, excluded)];
                        if (candidate.Id == issuer.Id || candidate.CrowdSignal == 0 && candidate.FundamentalSignal == 0) continue;
                        double preference = StudioBuyPreference(investor, candidate);
                        if (preference <= best) continue;
                        int candidateMaximum = AffordableStudioShares(candidate, budget);
                        if (candidateMaximum < 5) continue;
                        maximum = candidateMaximum;
                        issuer = candidate;
                        best = preference;
                    }
                    if (maximum != initialMaximum)
                        quantity = Math.Clamp((int)((long)quantity * maximum / initialMaximum), Math.Max(1, maximum / 4), maximum);
                    (trades ??= new()).Add(new(investor.Id, investor.Name, issuer.Id, issuer.Name, quantity, issuer.Quote));
                }
            }
        }
        return filings != null || trades != null ? new IndustryStudioSecuritiesOrders(month, new(), trades ?? new()) { Filings = filings ?? new() } : null;
    }

    private void ApplyIndustryStudioSecurities(int month)
    {
        if (_gm.PendingStudioSecuritiesOrders is not {} orders || orders.SignedMonth >= month) return;
        _gm.PendingStudioSecuritiesOrders = null;
        if (orders.SignedMonth != month - 1) return;
        var studios = OperatingStudios.ToDictionary(studio => studio.Name, StringComparer.Ordinal);
        foreach (var order in orders.Listings) {
            if (!studios.TryGetValue(order.Company, out var studio) || !_gm.CanApplyIndustryStudioAction(studio, order.CompanyId) ||
                !StudioEligibleToList(studio, month)) continue;
            // Already-signed legacy orders own their share counts and offer price.
            if (!_gm.CreditSignedStudioIssue(studio, order)) continue;
            studio.IsListed = true;
            studio.SharesOutstanding = order.Shares;
            studio.SharePrice = order.Quote;
            studio.Shareholders[StudioShares.Founder] = order.FounderShares;
            studio.Shareholders[StudioShares.Public] = order.Shares - order.FounderShares;
            _gm.Endings?.EnsureControl(studio);
            studio.ExpectedProfit = order.ExpectedProfit;
            studio.DividendRate = order.DividendRate;
            studio.PriceHistory.Clear();
            AnnounceStudioIssue(studio);
        }
        foreach (var filing in orders.Filings) {
            if (studios.TryGetValue(filing.Company, out var studio))
                _gm.FileStudioIssue(studio, filing.CompanyId, studio.DividendRate, studio.LastQuarterProfit);
        }

        var filled = new List<(AIStudio Issuer, int Shares)>();
        foreach (var order in orders.Trades) {
            if (!studios.TryGetValue(order.Investor, out var investor) || !studios.TryGetValue(order.Issuer, out var issuer) ||
                !_gm.CanApplyIndustryStudioAction(investor, order.InvestorId) || !_gm.CanApplyIndustryStudioAction(issuer, order.IssuerId) ||
                investor.MarketStatus == StudioMarketStatus.Suspended || !issuer.CanTradeShares || issuer.SharePrice != order.Quote) continue;
            int quantity = Math.Abs(order.Shares);
            bool buy = order.Shares > 0;
            string seller = buy ? StudioShares.Public : investor.Name;
            float amount = order.Shares * order.Quote;
            if (!float.IsFinite(amount) || issuer.Shareholders.GetValueOrDefault(seller) < quantity ||
                buy && (_gm.CompetitorInvestmentCash(investor) < amount || (double)investor.Wallet.Available < amount)) continue;
            if (buy && _gm.IndustryShareControlBlockReason(issuer, investor.Name, quantity) != null) continue;
            StudioShares.Transfer(issuer, seller, buy ? investor.Name : StudioShares.Public, quantity);
            investor.PostCash(-amount, StudioCashKind.EquityTrade, issuer.Name);
            int held = issuer.Shareholders.GetValueOrDefault(investor.Name);
            if (held > 0) investor.Portfolio[issuer.Name] = held;
            else investor.Portfolio.Remove(issuer.Name);
            _gm.ReconcileIndustryShareControl(issuer);
            filled.Add((issuer, order.Shares));
        }
        // Share availability is consumed in order, while every successful fill uses the same close quote.
        foreach (var (issuer, shares) in filled) ApplyStudioTrade(issuer, shares);
    }
    internal void AnnounceStudioIssue(AIStudio studio) =>
        PushNews("📈", Loc.TrF("news.ipo_title", studio.Name),
                Loc.TrF("comp.ipo_valuation", studio.SharePrice, studio.SharesOutstanding, studio.MarketCap), new Color(.3f, .85f, .5f));

}
