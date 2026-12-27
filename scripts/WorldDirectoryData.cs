using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

internal enum WorldProductCategory { Game, Software, Hardware, SystemLanguage }
internal enum WorldCompanySortColumn
{
    Rank, Name, Region, CoverageCount, Trailing12Revenue, MonthlyRevenue, LifetimeRevenue, Cash,
    ValuationOrMarketCap, ProductCount, StaffCount, TeamCount, Fans, Reputation, FoundedMonth, Status,
    MarketCap, Valuation, Type, GameCount, SoftwareCount, HardwareCount, SystemCount, Trust, FlagshipName, FlagshipRating, Listed
}
internal enum WorldProductSortColumn
{
    WorldRank, CategoryRank, Name, Category, CompanyName, CoverageCount, ActiveCount, AdoptionIndex,
    Revenue, Rating, ReleaseMonth, Status, Subcategory, PlatformOrTarget, MetricUnit
}

internal sealed record WorldCompanyRow
{
    public string StableId { get; init; }
    public int? CompanyId { get; init; }
    public bool IsPlayer { get; init; }
    public string Name { get; init; }
    public string Region { get; init; }
    public string RegionKey { get; init; }
    public string TypeKey { get; init; }
    public string StatusKey { get; init; }
    public bool IsOperating { get; init; }
    public bool IsListed { get; init; }
    public bool IsHistorical { get; init; }
    public int? Rank { get; init; }
    public int? FoundedMonth { get; init; }
    public long? CoverageCount { get; init; }
    public int ProductCount { get; init; }
    public int GameCount { get; init; }
    public int SoftwareCount { get; init; }
    public int HardwareCount { get; init; }
    public int SystemCount { get; init; }
    public int? StaffCount { get; init; }
    public int? TeamCount { get; init; }
    public long? Fans { get; init; }
    public double? Reputation { get; init; }
    public double? Trust { get; init; }
    public decimal? Cash { get; init; }
    public CompetitorDatedRange? CashRange { get; init; }
    public CompetitorDatedRange? ValuationRange { get; init; }
    public decimal? Valuation { get; init; }
    public decimal? MarketCap { get; init; }
    public decimal? MonthlyRevenue { get; init; }
    public decimal? Trailing12Revenue { get; init; }
    public decimal? LifetimeRevenue { get; init; }
    public string FlagshipName { get; init; }
    public double? FlagshipRating { get; init; }
    public IReadOnlyList<string> NoteLines { get; init; } = Array.Empty<string>();
    public IReadOnlyList<(string Key, string Value)> DetailFacts { get; init; } = Array.Empty<(string, string)>();
    internal WorldStudioDetailSource StudioDetail { get; init; }
}

// Keep snapshot-time values only. A detail opened after a month advances still describes this snapshot.
internal sealed record WorldStudioDetailSource(string Asset, string Controller, int? FounderParentId,
    int? FilingMonth, double? QuarterlyRevenue, CompetitorAuditSummary QuarterlyAudit, int? PrivateFundingMonth,
    string OfficeSource, string RegisteredRegion);

internal sealed record WorldProductRow
{
    public string StableId { get; init; }
    public WorldProductCategory Category { get; init; }
    public string SubcategoryKey { get; init; }
    public string Name { get; init; }
    public string CompanyStableId { get; init; }
    public int? CompanyId { get; init; }
    public string CompanyName { get; init; }
    public bool IsPlayer { get; init; }
    public int? WorldRank { get; init; }
    public int? CategoryRank { get; init; }
    public long? CoverageCount { get; init; }
    public string MetricUnitKey { get; init; }
    public double? ActiveCount { get; init; }
    public double? AdoptionIndex { get; init; }
    public decimal? Revenue { get; init; }
    public double? Rating { get; init; }
    public int? ReleaseMonth { get; init; }
    public string StatusKey { get; init; }
    public string PlatformOrTarget { get; init; }
    public string JumpDesktopId { get; init; }
    public IReadOnlyList<(string Key, string Value)> DetailFacts { get; init; } = Array.Empty<(string, string)>();
    // Same-kind supply units and adoption indices are ranked only within their own metric family.
    internal string RankFamily { get; init; } = "coverage";
}

internal sealed record WorldDirectorySummary(int? PlayerCompanyRank, int? PlayerBestProductRank, long? PlayerCoverageCount,
    string PlayerBestProductStableId);
internal sealed record WorldCompanyDetail(WorldCompanyRow Company, IReadOnlyList<WorldProductRow> Products);
internal sealed record WorldDirectorySnapshot(int AsOfMonth, int AsOfYear, int AsOfCalendarMonth,
    IReadOnlyList<WorldCompanyRow> Companies, IReadOnlyList<WorldProductRow> Products, WorldDirectorySummary Summary)
{
    internal ILookup<string, WorldProductRow> Portfolios { get; init; }
}

public sealed partial class IndustryCompetitorIntelligence
{
    // The directory needs financial disclosures for its columns, without computing research, hiring or other signals.
    internal (CompetitorFiling Filing, CompetitorDatedRange? Cash, CompetitorDatedRange? Valuation, double? TrailingRevenue)
        ReadWorldDirectoryFinancials(int target, int month, bool studioListed, CompetitorIntelRules rules)
    {
        const int observer = 0;
        if (target <= 0 || month < 0 || Find(target) is not { } disclosures) return default;
        bool listed = studioListed && disclosures.Listed && !disclosures.ForcedPrivate;
        var filing = listed ? ReadReleasedFiling(disclosures, month - rules.DisclosureDelay) : null;
        var (cash, valuation, _) = ObserveMarketFinancials(observer, target, month, filing, listed, rules);
        double? trailing = filing == null ? null : ReadTrailingYearRevenue(disclosures, filing.Month, rules.QuarterMonths);
        return (filing, cash, valuation, trailing);
    }
}

public partial class GameProject
{
    internal string WorldDirectoryDesktopId => desktopId;
}

public partial class GameManager
{
    // SoftwareProject is not partial; its public DesktopId getter allocates an ID on first use.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "desktopId")]
    private static extern ref string WorldDirectorySoftwareDesktopId(SoftwareProject project);

    private const string WorldPlayerId = "company:0";
    private static readonly CultureInfo WorldInvariant = CultureInfo.InvariantCulture;
    private static readonly IReadOnlyList<(string Key, string Value)> WorldSoftwareAsset =
        Array.AsReadOnly(new[] { ("asset", "software") });
    private static IReadOnlyList<T> WorldFreeze<T>(IEnumerable<T> values) => Array.AsReadOnly(values.ToArray());
    private static string WorldFormat(object value) => Convert.ToString(value, WorldInvariant);
    private static string WorldKey(object value) => WorldFormat(value)?.ToLowerInvariant();
    private static string WorldText(string value) => string.IsNullOrWhiteSpace(value) ? null : value;
    private static string WorldId(int id) => "company:" + WorldFormat(id);
    private static string WorldStudioKey(string name) => IndustryReplay.StudioKey(name);
    private static string WorldStudioId(string name, int founded)
    {
        string input = WorldFormat(founded) + ":" + WorldStudioKey(name);
        return "studio:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)).AsSpan(0, 16));
    }
    private static decimal? WorldMoney(double? amount) => amount is double n && double.IsFinite(n) &&
        n > (double)decimal.MinValue && n < (double)decimal.MaxValue ? (decimal)n : null;
    private static double? WorldFinite(double value) => double.IsFinite(value) ? value : null;
    private static long? WorldSum(IEnumerable<long?> values)
    {
        long? total = null;
        foreach (long? value in values)
            if (value is long n && n >= 0) total = (total ?? 0) > long.MaxValue - n ? long.MaxValue : (total ?? 0) + n;
        return total;
    }
    private static IReadOnlyList<(string Key, string Value)> WorldFacts(params (string Key, object Value)[] values) =>
        WorldFreeze(values.Where(x => x.Value != null && (x.Value is not string s || s.Length > 0))
            .Select(x => (x.Key, WorldFormat(x.Value))));

    internal static IReadOnlyList<WorldCompanyRow> SortCompanies(IEnumerable<WorldCompanyRow> rows,
        WorldCompanySortColumn column, bool ascending) => WorldSort(rows, r => r.StableId, r => column switch {
            WorldCompanySortColumn.Name => WorldText(r.Name), WorldCompanySortColumn.Region => WorldText(r.Region),
            WorldCompanySortColumn.CoverageCount => r.CoverageCount, WorldCompanySortColumn.MonthlyRevenue => r.MonthlyRevenue,
            WorldCompanySortColumn.Trailing12Revenue => r.Trailing12Revenue, WorldCompanySortColumn.LifetimeRevenue => r.LifetimeRevenue,
            WorldCompanySortColumn.Cash => r.Cash, WorldCompanySortColumn.ValuationOrMarketCap => r.MarketCap ?? r.Valuation,
            WorldCompanySortColumn.Valuation => r.Valuation, WorldCompanySortColumn.MarketCap => r.MarketCap,
            WorldCompanySortColumn.ProductCount => r.ProductCount, WorldCompanySortColumn.StaffCount => r.StaffCount,
            WorldCompanySortColumn.TeamCount => r.TeamCount, WorldCompanySortColumn.Fans => r.Fans,
            WorldCompanySortColumn.Reputation => r.Reputation, WorldCompanySortColumn.FoundedMonth => r.FoundedMonth,
            WorldCompanySortColumn.Status => WorldText(r.StatusKey), WorldCompanySortColumn.Type => WorldText(r.TypeKey),
            WorldCompanySortColumn.GameCount => r.GameCount, WorldCompanySortColumn.SoftwareCount => r.SoftwareCount,
            WorldCompanySortColumn.HardwareCount => r.HardwareCount, WorldCompanySortColumn.SystemCount => r.SystemCount,
            WorldCompanySortColumn.Trust => r.Trust, WorldCompanySortColumn.FlagshipName => WorldText(r.FlagshipName),
            WorldCompanySortColumn.FlagshipRating => r.FlagshipRating, WorldCompanySortColumn.Listed => r.IsListed,
            _ => r.Rank
        }, ascending);

    internal static IReadOnlyList<WorldProductRow> SortProducts(IEnumerable<WorldProductRow> rows,
        WorldProductSortColumn column, bool ascending) => WorldSort(rows, r => r.StableId, r => column switch {
            WorldProductSortColumn.CategoryRank => r.CategoryRank, WorldProductSortColumn.Name => WorldText(r.Name),
            WorldProductSortColumn.Category => r.Category, WorldProductSortColumn.CompanyName => WorldText(r.CompanyName),
            WorldProductSortColumn.CoverageCount => r.CoverageCount, WorldProductSortColumn.ActiveCount => r.ActiveCount,
            WorldProductSortColumn.AdoptionIndex => r.AdoptionIndex, WorldProductSortColumn.Revenue => r.Revenue,
            WorldProductSortColumn.Rating => r.Rating, WorldProductSortColumn.ReleaseMonth => r.ReleaseMonth,
            WorldProductSortColumn.Status => r.StatusKey == "on_sale" ? 0 : 1, WorldProductSortColumn.Subcategory => WorldText(r.SubcategoryKey),
            WorldProductSortColumn.PlatformOrTarget => WorldText(r.PlatformOrTarget), WorldProductSortColumn.MetricUnit => WorldText(r.MetricUnitKey),
            _ => r.WorldRank
        }, ascending);

    private static IReadOnlyList<T> WorldSort<T>(IEnumerable<T> rows, Func<T, string> id, Func<T, IComparable> key, bool ascending)
    {
        var comparer = Comparer<IComparable>.Create((a, b) => {
            if (a == null || b == null) return a == b ? 0 : a == null ? 1 : -1;
            if (!ascending) (a, b) = (b, a);
            return a is string x && b is string y ? StringComparer.CurrentCultureIgnoreCase.Compare(x, y) : a.CompareTo(b);
        });
        return WorldFreeze(rows.OrderBy(key, comparer).ThenBy(id, StringComparer.Ordinal));
    }

    // Competition ranks: 1, 1, 3. Stable IDs settle display order, never the rank itself.
    private static Dictionary<string, int> WorldRanks<T>(IEnumerable<(string Id, T Value)> values) where T : struct, IComparable<T>
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        int place = 0, rank = 0;
        T last = default;
        foreach (var entry in values.OrderByDescending(e => e.Value))
        {
            if (++place == 1 || entry.Value.CompareTo(last) != 0) rank = place;
            result.Add(entry.Id, rank);
            last = entry.Value;
        }
        return result;
    }

    internal static WorldCompanyDetail FindCompanyDetail(WorldDirectorySnapshot snapshot, string stableId)
    {
        var row = snapshot?.Companies.FirstOrDefault(c => c.StableId == stableId);
        if (row == null) return null;
        if (row.StudioDetail is { } source) {
            row = row with {
                DetailFacts = WorldFacts(("asset", source.Asset), ("controller", source.Controller),
                    ("founder_parent_id", source.FounderParentId), ("last_quarter_revenue", source.QuarterlyRevenue),
                    ("last_quarter_profit", source.QuarterlyAudit?.Profit), ("quarter_revenue_scope", source.FilingMonth.HasValue ? "studio_statement" : null),
                    ("revenue_through_month", source.FilingMonth), ("private_funding_month", source.PrivateFundingMonth),
                    ("registered_office_source", source.OfficeSource)),
                NoteLines = WorldFreeze(new[] { source.Controller, source.RegisteredRegion }.Where(n => WorldText(n) != null)),
                StudioDetail = null
            };
        }
        var products = snapshot.Portfolios?[stableId] ?? snapshot.Products.Where(p => p.CompanyStableId == stableId);
        return new(row, WorldFreeze(products));
    }
    internal static WorldProductRow FindProductDetail(WorldDirectorySnapshot snapshot, string stableId) =>
        snapshot?.Products.FirstOrDefault(p => p.StableId == stableId);

    private sealed record WorldOwner(string StableId, int? CompanyId, string Name, string Status = null);

    internal WorldDirectorySnapshot BuildWorldDirectorySnapshot()
    {
        int now = GameMonth;
        var state = HasIndustryCampaign ? Industry : null;
        var population = state?.Population;
        var register = state?.CompanyRegister;
        var studios = (_competitor?.Studios ?? []).Where(s => s != null && WorldText(s.Name) != null).ToArray();
        var firms = (state?.Rivals?.Firms ?? []).Where(f => f != null && WorldText(f.Name) != null).ToArray();
        var companies = new Dictionary<string, WorldCompanyRow>(StringComparer.Ordinal);
        var owners = new Dictionary<string, WorldOwner>(StringComparer.Ordinal);
        var rows = new Dictionary<string, WorldProductRow>(StringComparer.Ordinal);
        var economy = (state?.EconomicHistory?.Closed ?? []).Where(c => c != null && c.Month <= now).OrderBy(c => c.Month).ToArray();
        var player = new WorldOwner(WorldPlayerId, 0, Founder?.CompanyName ?? Loc.Tr("desk.studio_default"), "active");
        string home = Industry?.Acquisition?.Region ?? _opening?.HeadquartersRegion ?? _opening?.Region ?? "NA";
        owners["player"] = player;
        owners[RivalPlayer] = player;
        var unknown = new WorldOwner(null, null, null);

        void Alias(string key, WorldOwner owner)
        {
            if (WorldText(key) != null) owners.TryAdd(key, owner);
        }
        int? RegisteredId(string name)
        {
            int id = register?.Find(WorldStudioKey(name)) ?? -1;
            return id > 0 ? id : null;
        }
        WorldOwner Owner(string name, int? id = null, int? founded = null, string status = null)
        {
            if (id == 0) return player;
            if (WorldText(name) == null) return unknown;
            id ??= RegisteredId(name);
            string key = WorldStudioKey(name);
            string stable = id.HasValue ? WorldId(id.Value) : "company:studio:" + key;
            string registeredKey = id is int index && index <= (register?.Companies.Count ?? 0) ? register.Companies[index - 1] : key;
            var owner = new WorldOwner(stable, id, name, status);
            Alias(name, owner); Alias(key, owner); Alias(stable, owner); Alias(registeredKey, owner); Alias("studio/" + registeredKey, owner);
            if (founded is int start) {
                string studioId = WorldStudioId(name, start);
                Alias(studioId, owner); Alias("studio/" + studioId, owner);
            }
            return owner;
        }
        WorldOwner Resolve(string key)
        {
            if (WorldText(key) == null) return unknown;
            if (owners.TryGetValue(key, out var owner)) return owner;
            if (int.TryParse(key, NumberStyles.None, WorldInvariant, out int id))
                return id == 0 ? player : owners.Values.FirstOrDefault(o => o.CompanyId == id) ?? unknown;
            return unknown;
        }
        void Add(WorldOwner owner, WorldProductRow row)
        {
            if (owner.CompanyId != 0) {
                if (row.ReleaseMonth is int release && (long)release + IntelConfig.Value.GameReleaseDelay > now) return;
                row = row with {
                    Revenue = null, ActiveCount = null, DetailFacts = row.StableId.StartsWith("game:historical/", StringComparison.Ordinal) ? row.DetailFacts : [],
                    CoverageCount = row.CoverageCount is long count && count >= 100 ? count / 100 * 100 : null
                };
            }
            rows.TryAdd(row.StableId, row with {
                StatusKey = (row.StatusKey is "on_sale" or "runout" or "support_end_announced") &&
                    owner.Status is not ("bankrupt" or "acquired" or "archived" or "historical" or "regional_history")
                    ? "on_sale" : "archived",
                CompanyStableId = owner.StableId, CompanyId = owner.CompanyId, CompanyName = owner.Name, IsPlayer = owner.CompanyId == 0
            });
        }
        (decimal? Month, decimal? Year) RevenueWindow(string exact, string name)
        {
            if (economy.Length == 0) return (null, null);
            decimal? month = null;
            decimal? total = null;
            foreach (var close in economy.Where(c => c.Month > economy[^1].Month - 12)) {
                var item = (exact == null ? null : close.Companies?.GetValueOrDefault(exact)) ??
                    close.Companies?.Values.FirstOrDefault(c => c.Name == name);
                if (item == null || WorldMoney(item.Receipts - item.NonOperatingReceipts) is not decimal recorded) continue;
                if (close == economy[^1]) month = recorded;
                total = (total ?? 0) + recorded;
            }
            return (month, total);
        }

        var playerRevenue = RevenueWindow(IndustryEconomicHistory.Player, player.Name);
        var oldPlayerRevenue = _devMgr?.MonthlyProfitLog;
        bool listed = _devMgr?.IsListed == true;
        companies.Add(player.StableId, new() {
            StableId = player.StableId, CompanyId = 0, IsPlayer = true, Name = player.Name,
            Region = home, RegionKey = home, TypeKey = "full", StatusKey = "active", IsOperating = true, IsListed = listed,
            FoundedMonth = population?.Active?.Find(c => c.Id == 0)?.Founded,
            StaffCount = _empMgr?.Employees?.Count, TeamCount = _teamMgr?.Teams?.Count,
            Fans = _fanMgr?.TotalFans, Reputation = _devMgr?.PublisherReputation * 100d, Cash = WorldMoney(_res?.Money),
            MarketCap = listed ? WorldMoney(_devMgr.SharePrice * (double)_devMgr.SharesOutstanding) : null,
            MonthlyRevenue = playerRevenue.Month ?? (state == null && oldPlayerRevenue?.Count > 0 ? (decimal?)oldPlayerRevenue[^1].revenue : null),
            LifetimeRevenue = state == null ? WorldMoney(_res?.TotalRevenue) : null,
            Trailing12Revenue = playerRevenue.Year ?? (state == null && oldPlayerRevenue?.Count > 0 ? oldPlayerRevenue.Where(r => r.month > oldPlayerRevenue[^1].month - 12).Sum(r => (decimal)r.revenue) : null),
            DetailFacts = WorldFacts(("business_divisions", state?.Empire?.Divisions?.Count), ("revenue_through_month", economy.LastOrDefault()?.Month))
        });
        var firmsByName = firms.ToLookup(f => f.Name, StringComparer.Ordinal);
        var legalByName = (population?.Active ?? []).ToLookup(c => c.Name, StringComparer.Ordinal);
        foreach (var studio in studios) {
            var firm = firmsByName[studio.Name].FirstOrDefault();
            var legal = legalByName[studio.Name].FirstOrDefault();
            bool bankrupt = studio.MarketRecord?.Bankrupt == true;
            bool operating = !studio.IsAcquired && !bankrupt;
            string status = bankrupt ? "bankrupt" : studio.IsAcquired ? "acquired" : legal?.InRestructuring == true ? "restructuring" :
                WorldText(firm?.Parent) != null ? "controlled" : "active";
            var owner = Owner(studio.Name, legal?.Id, studio.FoundedMonth, status);
            if (companies.ContainsKey(owner.StableId)) continue;
            if (!operating) {
                // Keep the first row for this identity, including when it is excluded from the directory.
                companies.Add(owner.StableId, new() { StableId = owner.StableId, CompanyId = owner.CompanyId,
                    Name = owner.Name, StatusKey = status });
                continue;
            }
            double? trust = owner.CompanyId is int id ? state?.Diplomacy?.PairById(0, id)?.Trust : null;
            bool issued = studio.IsListed && studio.MarketRecord?.Delisted != true;
            // Resolve the same issuer as the intelligence adapter, without allocating company IDs in a read-only view.
            int issuer = KernelPhase == IndustryKernelPhase.Rivals && _rivalDecisionStudios.TryGetValue(studio.Name, out var closed)
                ? closed.Id : RegisteredId(studio.Name) ?? -1;
            var (lastFiling, cashRange, valuationRange, trailingRevenue) = state?.Intelligence != null && issuer > 0 && studio.Name != RivalPlayer
                ? state.Intelligence.ReadWorldDirectoryFinancials(issuer, now, RivalStudio(studio.Name)?.IsListed == true, IntelConfig.Value)
                : default;
            var office = legal?.RegisteredOffice;
            string region = office == null && legal?.Divisions is { Count: > 0 } ? legal.Divisions[0].Hub : office?.Region;
            string asset = legal?.Asset ?? firm?.Asset;
            companies.Add(owner.StableId, new() {
                StableId = owner.StableId, CompanyId = owner.CompanyId, Name = owner.Name,
                Region = region, RegionKey = region, TypeKey = firm?.Type ?? (legal == null ? WorldKey(studio.Strategy) : WorldKey(legal.Tier)),
                StatusKey = status, IsOperating = operating, IsListed = issued, FoundedMonth = studio.FoundedMonth,
                StaffCount = studio.EmployeeCount, Fans = studio.Fans, Reputation = studio.Reputation, Trust = trust,
                Cash = cashRange is {} funds ? WorldMoney(Midpoint(funds.Range)) : null, CashRange = cashRange,
                Valuation = valuationRange is {} value ? WorldMoney(Midpoint(value.Range)) : null, ValuationRange = valuationRange,
                MarketCap = WorldMoney(lastFiling?.MarketCap), Trailing12Revenue = WorldMoney(trailingRevenue),
                // The list caption uses the software asset marker independently of the legal type.
                DetailFacts = asset == "software" ? WorldSoftwareAsset : Array.Empty<(string, string)>(),
                StudioDetail = new(asset, firm?.Parent, legal?.ParentId >= 0 ? legal.ParentId : null, lastFiling?.Month,
                    lastFiling?.Revenue, lastFiling?.Audit, studio.FundedByPlayer ? studio.FundedMonth : null, office?.Source, office?.Region)
            });
        }
        void HistoryCompany(WorldOwner owner, string region, string type, int? founded, int? closed, int? staff, double? debt, int? parent = null)
        {
            companies.TryAdd(owner.StableId, new() {
                StableId = owner.StableId, CompanyId = owner.CompanyId, Name = owner.Name, Region = region, RegionKey = region,
                TypeKey = type, StatusKey = owner.Status, IsHistorical = true, FoundedMonth = founded, StaffCount = staff,
                DetailFacts = WorldFacts(("closed_or_migrated_month", closed), ("staff_at_closure", staff), ("founder_parent_id", parent))
            });
        }
        foreach (var closed in population?.Archive ?? []) {
            var owner = Owner(closed.Name, closed.Id, closed.Founded, "archived");
            HistoryCompany(owner, closed.RegisteredOffice?.Region, closed.Asset ?? WorldKey(closed.Tier), closed.Founded, closed.Closed,
                closed.Staff, closed.UnpaidDebt, closed.ParentId >= 0 ? closed.ParentId : null);
        }
        foreach (var historic in population?.LegacyHistory?.Values.AsEnumerable() ?? []) {
            var owner = Owner(historic.Name, historic.Id, status: "regional_history");
            string region = historic.Region >= 0 && historic.Region < (population.Regions?.Length ?? 0) ? population.Regions[historic.Region].Region : null;
            HistoryCompany(owner, region, null, null, historic.Month, null, null);
        }
        foreach (var legal in population?.Active ?? []) {
            if (legal.Id == 0 || Resolve(legal.Name).StableId != null) continue;
            var owner = Owner(legal.Name, legal.Id, legal.Founded, "unknown");
            companies.TryAdd(owner.StableId, new() { StableId = owner.StableId, CompanyId = owner.CompanyId, Name = owner.Name,
                StatusKey = owner.Status, Region = legal.RegisteredOffice?.Region, RegionKey = legal.RegisteredOffice?.Region,
                TypeKey = legal.Asset ?? WorldKey(legal.Tier), FoundedMonth = legal.Founded });
        }
        foreach (var firm in firms) {
            if (Resolve(firm.Name).StableId != null) continue;
            var owner = Owner(firm.Name, status: "unknown");
            companies.TryAdd(owner.StableId, new() { StableId = owner.StableId, CompanyId = owner.CompanyId, Name = owner.Name,
                StatusKey = owner.Status, TypeKey = firm.Type ?? firm.Asset });
        }
        foreach (var sale in state?.MarketDeviceSales ?? []) {
            if (Resolve(sale.Maker).StableId != null || WorldText(sale.Maker) == null) continue;
            var owner = Owner(sale.Maker, sale.CompanyId > 0 ? sale.CompanyId : null, status: "historical");
            HistoryCompany(owner, null, "hardware", null, null, null, null);
        }

        // These manufacturers are historical catalogue owners, not new AI studios or simulated sales.
        var historicalMakers = FixF01SdkBalance.Settings.HistoricalModels
            .Where(pair => HistoricalConsoleInOpening(pair.Key) && HistoricalConsoleLaunch(TechHistoryCatalog.Current.FindSystem(pair.Key)) <= now)
            .Select(pair => pair.Value.Maker)
            .Concat(FixF04MarketRules.HistoricalMicrocomputers.Where(model => HistoricalMicrocomputerInOpening(model) && HistoricalCalendarMonth(model.First) <= now).Select(model => model.Maker));
        foreach (string maker in historicalMakers.Distinct(StringComparer.Ordinal)) {
            if (Resolve(maker).StableId != null) continue;
            var owner = Owner(maker);
            HistoryCompany(owner, null, "hardware", null, null, null, null);
        }

        if (state != null) foreach (var history in IndustryOpeningGameHistory.BeforeOpening(CampaignStartYear)) {
            var owner = Resolve(history.Publisher);
            if (owner.StableId == null) {
                owner = Owner(history.Publisher, status: "historical");
                HistoryCompany(owner, null, "studio", (history.FoundingYear - CampaignStartYear) * 12, null, null, null);
            }
            Add(owner, new() {
                StableId = "game:historical/" + history.Id, Category = WorldProductCategory.Game,
                SubcategoryKey = WorldKey(history.Genre), Name = history.Title, StatusKey = "historical",
                ReleaseMonth = history.YearOnly ? null : history.CareerMonth(CampaignStartYear), PlatformOrTarget = history.Device,
                DetailFacts = WorldFacts(("known_by_year", history.Year), ("medium", history.Medium), ("source", history.Source))
            });
        }
        WorldDirectoryGames(state, player, studios, Resolve, Add);
        WorldDirectorySoftware(state, player, firms, Resolve, Add);
        WorldDirectoryHardware(state, player, firms, Resolve, Add, now);
        var techCompanies = companies.Values.Where(c => c.IsOperating)
            .Select(c => c.IsPlayer ? PlayerTechCompany : RivalTechCompany(c.Name)).Distinct(StringComparer.Ordinal).ToArray();
        WorldDirectorySystems(state, Resolve, Add, now, techCompanies);

        var worldRanks = WorldRanks(rows.Values.Where(p => p.RankFamily == "coverage" && p.CoverageCount.HasValue)
            .Select(p => (p.StableId, p.CoverageCount.Value)));
        var categoryRanks = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var group in rows.Values.GroupBy(p => (p.Category, p.RankFamily))) {
            var ranks = group.Key.RankFamily == "adoption_index" ? WorldRanks(group.Where(p => p.AdoptionIndex.HasValue).Select(p => (p.StableId, p.AdoptionIndex.Value))) :
                WorldRanks(group.Where(p => p.CoverageCount.HasValue).Select(p => (p.StableId, p.CoverageCount.Value)));
            foreach (var (id, rank) in ranks) categoryRanks.Add(id, rank);
        }
        var products = SortProducts(rows.Values.Select(p => p with {
            WorldRank = worldRanks.TryGetValue(p.StableId, out var rank) ? rank : null,
            CategoryRank = categoryRanks.TryGetValue(p.StableId, out var categoryRank) ? categoryRank : null
        }), WorldProductSortColumn.WorldRank, true);
        var portfolios = products.ToLookup(p => p.CompanyStableId, StringComparer.Ordinal);
        // Catalogue owners still identify historical products, but have no company rank.
        var enriched = companies.Values.Where(c => c.IsOperating && !c.IsHistorical).Select(company => {
            var portfolio = portfolios[company.StableId].ToArray();
            var flagship = portfolio.Where(p => p.WorldRank.HasValue).OrderBy(p => p.WorldRank).ThenBy(p => p.StableId, StringComparer.Ordinal).FirstOrDefault() ??
                portfolio.Where(p => p.Rating.HasValue).OrderByDescending(p => p.Rating).ThenBy(p => p.StableId, StringComparer.Ordinal).FirstOrDefault();
            return company with {
                CoverageCount = WorldSum(portfolio.Where(p => p.RankFamily == "coverage").Select(p => p.CoverageCount)),
                ProductCount = portfolio.Length, GameCount = portfolio.Count(p => p.Category == WorldProductCategory.Game),
                SoftwareCount = portfolio.Count(p => p.Category == WorldProductCategory.Software), HardwareCount = portfolio.Count(p => p.Category == WorldProductCategory.Hardware),
                SystemCount = portfolio.Count(p => p.Category == WorldProductCategory.SystemLanguage), FlagshipName = flagship?.Name, FlagshipRating = flagship?.Rating
            };
        }).ToArray();
        var companyRanks = WorldRanks(enriched.Where(c => c.CoverageCount.HasValue).Select(c => (c.StableId, c.CoverageCount.Value)));
        var ranked = enriched.Select(c => c with { Rank = companyRanks.TryGetValue(c.StableId, out var rank) ? rank : null }).ToArray();
        var yourCompany = ranked.First(c => c.IsPlayer);
        var best = portfolios[WorldPlayerId].Where(p => p.WorldRank.HasValue).OrderBy(p => p.WorldRank).ThenBy(p => p.StableId, StringComparer.Ordinal).FirstOrDefault();
        return new(now, _calendar.YearAt(now), ((now % 12) + 12) % 12 + 1,
            SortCompanies(ranked, WorldCompanySortColumn.Rank, true), products,
            new(yourCompany.Rank, best?.WorldRank, yourCompany.CoverageCount, best?.StableId)) { Portfolios = portfolios };
    }

    // Product readers use backing books/IDs, not getters which register, settle, or initialize simulation state.
    private static long? WorldBookedUnits(GameSalesAccount book) => book == null ? null : WorldSum(
        (book.Receipts ?? []).Select(r => (long?)r.Units).Concat((book.RegionalReceipts ?? []).Select(r => (long?)r.Units)));

    private void WorldDirectoryGames(IndustryCampaignData state, WorldOwner player, AIStudio[] studios,
        Func<string, WorldOwner> resolve, Action<WorldOwner, WorldProductRow> add)
    {
        var active = new Dictionary<GameProject, int>();
        var nameCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var game in _devMgr?.CompletedProjects ?? []) {
            if (!ServerData.IsGame(game) || !game.IsReleased || WorldText(game.Name) == null) continue;
            int n = nameCounts.GetValueOrDefault(game.Name);
            nameCounts[game.Name] = n + 1;
            string key = n > 0 ? "#" + WorldFormat(n) + ":" + game.Name : game.Name.StartsWith('#') ? "#" + game.Name : game.Name;
            if (_liveOpsSys?.GameMetrics?.GetValueOrDefault(key) is { LastReceipt: not null } metrics)
                active.TryAdd(game, metrics.ActivePlayers);
        }
        int ordinal = 0;
        foreach (var game in (_devMgr?.CompletedProjects ?? []).Concat(_devMgr?.Projects ?? []).Where(p => p?.IsReleased == true).Distinct()) {
            string desktop = game.WorldDirectoryDesktopId;
            string id = "game:" + (desktop ?? "legacy-player:" + WorldFormat(ordinal));
            ordinal++;
            int month = game.DesktopLaunchDay > 0 ? _calendar.MonthOf(game.DesktopLaunchDay) : game.OriginalReleaseMonth;
            bool market = ServerData.IsGame(game) || game.Market != null || game.Sales > 0;
            var book = game.Market;
            bool ended = desktop != null && state?.ServiceLife?.Contracts?.GetValueOrDefault("game/" + desktop)?.Ended >= 0;
            bool onSale = game.MonthsOnMarket < game.SalesLifetimeMonths && !ended;
            add(player, new() {
                StableId = id, Category = WorldProductCategory.Game, SubcategoryKey = WorldKey(game.Genre), Name = GameTitles.DisplayName(game),
                ReleaseMonth = month, CoverageCount = market ? game.Sales : null,
                MetricUnitKey = market ? (game.PriceModel == PriceModel.Free ? "downloads" : "copies") : null,
                Rating = market ? game.ReleaseReviewScore : null, Revenue = market ? WorldMoney(game.Revenue) : null,
                ActiveCount = active.TryGetValue(game, out int count) ? count : null,
                PlatformOrTarget = game.PlatformTarget?.Name ?? WorldKey(game.Platform),
                StatusKey = !market ? "released" : onSale ? "on_sale" : "catalogue_closed", JumpDesktopId = desktop,
                DetailFacts = WorldFacts(("theme", WorldKey(game.Theme)), ("franchise", game.IPName), ("edition", WorldKey(game.PostRelease)),
                    ("base_product", game.BaseProject?.Name), ("price_model", WorldKey(game.PriceModel)), ("gross_revenue", book?.Gross),
                    ("revenue_scope", "received"), ("regions", book == null ? null : string.Join(", ", (book.Receipts ?? [])
                        .SelectMany(r => r.RegionalTrades ?? []).Select(r => r.Region).Distinct(StringComparer.Ordinal))))
            });
        }
        var included = new HashSet<string>(StringComparer.Ordinal);
        foreach (var studio in studios) {
            var owner = resolve(studio.Name);
            string studioId = WorldStudioId(studio.Name, studio.FoundedMonth);
            int position = 0;
            foreach (var game in studio.Releases ?? []) {
                position++;
                string workId = studioId + "/" + WorldFormat(game.WorkSerial > 0 ? game.WorkSerial : position);
                included.Add(workId);
                var sale = game.MarketSales;
                int? release = FirstBookedRelease(sale?.Account);
                if (sale?.AwaitingMarketOpen == true || sale is { Account.Legacy: false } &&
                    (!release.HasValue || (long)release.Value + GameReleaseDisclosureDelay > GameMonth)) continue;
                var classification = ResolveGameClassification(studio, game);
                add(owner, new() {
                    StableId = "game:" + workId, Category = WorldProductCategory.Game, SubcategoryKey = classification.Genre is GameGenre genre ? WorldKey(genre) : null, Name = game.Name,
                    ReleaseMonth = game.ReleaseMonth, CoverageCount = sale?.Account is { Legacy: false } account ? account.Receipts
                        .Where(receipt => (long)receipt.Month + GameReleaseDisclosureDelay <= GameMonth).Sum(receipt => (long)receipt.Units) : game.Sales, MetricUnitKey = sale == null ? "sales" : sale.FreeToPlay ? "downloads" : "copies",
                    ActiveCount = sale?.F18Operations is { LastMonth: >= 0 } ops ? ops.Active : null,
                    Revenue = WorldMoney(sale?.Paid), Rating = WorldFinite(game.Score), PlatformOrTarget = sale?.Target?.Name ?? WorldKey(sale?.Target?.Platform),
                    StatusKey = owner.Status is "bankrupt" or "acquired" ? owner.Status : sale == null ? "historical" :
                        sale.AwaitingMarketOpen ? "awaiting_market" : StudioTitleSalesFinished(studio, game) ? "catalogue_closed" : "on_sale",
                    DetailFacts = WorldFacts(("theme", classification.Theme is GameTheme theme ? WorldKey(theme) : null), ("franchise", game.Franchise), ("quality", sale?.Quality),
                        ("gross_revenue", sale?.Account?.Gross), ("revenue_scope", sale == null ? null : "received"), ("distribution", game.Distribution),
                        ("regions", sale?.Account == null ? null : string.Join(", ", (sale.Account.Receipts ?? [])
                            .SelectMany(r => r.RegionalTrades ?? []).Select(r => r.Region).Distinct(StringComparer.Ordinal))))
                });
            }
            foreach (var (serial, title) in studio.DelistedSales ?? []) {
                string workId = studioId + "/" + WorldFormat(serial);
                included.Add(workId);
                add(owner, ArchivedGame(workId, title.Name, title.Month, "delisted", title.Sales));
            }
        }
        var archivedSales = state?.ArchivedOriginalSales;
        void AddWorks(string publisher, IEnumerable<CompetitorLegacyWork> works)
        {
            foreach (var work in works ?? []) {
                if (work == null || WorldText(work.Id) == null) continue;
                included.Add(work.Id);
                var sale = archivedSales?.GetValueOrDefault(work.Id)?.Terms;
                var archiveRow = ArchivedGame(work.Id, work.Title, work.Month, "archived", sale);
                var classification = ResolveGameClassification(publisher, work);
                add(resolve(publisher), archiveRow with {
                    SubcategoryKey = classification.Genre is GameGenre genre ? WorldKey(genre) : null,
                    Rating = WorldFinite(work.Score), CoverageCount = archiveRow.CoverageCount ?? work.Sales,
                    DetailFacts = WorldFreeze(archiveRow.DetailFacts.Concat(WorldFacts(
                        ("theme", classification.Theme is GameTheme theme ? WorldKey(theme) : null), ("distribution", work.Distribution))))
                });
            }
        }
        foreach (var archive in state?.Population?.Archive ?? []) AddWorks(archive.Name, archive.Works);
        foreach (var archive in state?.Population?.LegacyHistory?.Values.AsEnumerable() ?? []) AddWorks(archive.Name, archive.Works);
        foreach (var (id, sale) in archivedSales ?? []) {
            // The settlement account has no title string. Normally it augments the named work above.
            if (!included.Contains(id)) add(resolve(sale.Publisher), ArchivedGame(id, null, null, "archived", sale.Terms));
        }
    }

    private static WorldProductRow ArchivedGame(string workId, string title, int? month, string status, StudioTitleSales sale) => new() {
        StableId = "game:" + workId, Category = WorldProductCategory.Game, Name = title, ReleaseMonth = month,
        StatusKey = status, CoverageCount = WorldBookedUnits(sale?.Account), MetricUnitKey = sale == null ? "sales" : sale.FreeToPlay ? "downloads" : "copies",
        Revenue = WorldMoney(sale?.Paid), Rating = sale?.Review, PlatformOrTarget = sale?.Target?.Name ?? WorldKey(sale?.Target?.Platform),
        DetailFacts = WorldFacts(("gross_revenue", sale?.Account?.Gross), ("revenue_scope", sale == null ? null : "received"))
    };

    private void WorldDirectorySoftware(IndustryCampaignData state, WorldOwner player, IndustryRivalFirm[] firms,
        Func<string, WorldOwner> resolve, Action<WorldOwner, WorldProductRow> add)
    {
        int ordinal = 0;
        void Title(WorldOwner owner, SoftwareRelease release)
        {
            if (release?.Plan is not { } plan) return;
            string desktop = WorldDirectorySoftwareDesktopId(plan);
            string id = "software:" + (desktop ?? (owner.StableId ?? "unknown") + ":legacy:" + WorldFormat(ordinal));
            ordinal++;
            var line = release.ProductLine;
            add(owner, new() {
                StableId = id, Category = WorldProductCategory.Software, SubcategoryKey = WorldKey((SoftwareCategory)plan.Genre), Name = plan.Name,
                ReleaseMonth = line?.LaunchMonth ?? (plan.LaunchDay > 0 ? (int?)_calendar.MonthOf(plan.LaunchDay) : null),
                CoverageCount = release.Users, MetricUnitKey = "users", ActiveCount = WorldFinite(release.Active), Rating = release.Rating, Revenue = release.Revenue,
                StatusKey = line?.Retired == true ? "retired" : release.F09ServiceEnded ||
                    desktop != null && state?.ServiceLife?.Contracts?.GetValueOrDefault("software/" + desktop)?.Ended >= 0 ? "support_ended" :
                    owner.Status is "archived" or "regional_history" or "bankrupt" ? "publisher_closed" : "on_sale",
                PlatformOrTarget = line?.SupportedSystems is { Count: > 0 } systems ? string.Join(", ", systems.Select(s => s.SystemId)) : null,
                JumpDesktopId = owner.CompanyId == 0 ? desktop : null,
                DetailFacts = WorldFacts(("version", line == null ? null : WorldFormat(line.MajorVersion) + "." + WorldFormat(line.MinorVersion)),
                    ("business_model", WorldKey(plan.Mode)), ("orders", release.Orders), ("refunds", release.Refunds), ("gross_revenue", release.Gross),
                    ("revenue_scope", "net_revenue"), ("received", release.Paid), ("receivable", release.Pending), ("retired_day", line?.Retired == true ? line.RetiredDay : null),
                    ("regions", line?.Regions == null ? null : string.Join(", ", line.Regions.Keys)), ("contracts", line?.Contracts?.Count),
                    ("supported_systems", line?.SupportedSystems == null ? null : string.Join(", ", line.SupportedSystems.Select(s => s.SystemId + " " + WorldFormat(s.MajorVersion)))))
            });
        }
        foreach (var release in _software?.Library ?? []) Title(player, release);
        foreach (var entry in _rivalProductResearch?.SoftwareLibrary ?? []) Title(resolve(entry.CompanyId), entry.Release);
        void Enterprise(WorldOwner owner, EmpireState book)
        {
            foreach (var product in book?.Products ?? []) {
                var prototype = EmpireRules.Value.Products.FirstOrDefault(p => p.Id == product.Id);
                add(owner, new() {
                    StableId = "enterprise:" + owner.StableId + ":" + product.Id, Category = WorldProductCategory.Software,
                    SubcategoryKey = prototype?.Family ?? "enterprise", Name = WorldText(product.ProductName) ?? prototype?.En ?? product.Id,
                    ReleaseMonth = product.Launch, MetricUnitKey = "active_users", ActiveCount = WorldFinite(product.Users),
                    StatusKey = product.Frozen ? "frozen" : product.Notice >= 0 ? "support_end_announced" : "on_sale",
                    DetailFacts = WorldFacts(("region", product.Region), ("business_model", WorldKey(product.Model)), ("last_period_sales", product.LastSales),
                        ("last_period_costs", product.LastCosts), ("support_notice_month", product.Notice >= 0 ? product.Notice : null), ("architectures", product.Architectures))
                });
            }
        }
        Enterprise(player, state?.Empire);
        foreach (var firm in firms) Enterprise(resolve(firm.Name), firm.EntrantCommerce?.Enterprise);
    }

    private void WorldDirectoryHardware(IndustryCampaignData state, WorldOwner player, IndustryRivalFirm[] firms,
        Func<string, WorldOwner> resolve, Action<WorldOwner, WorldProductRow> add, int now)
    {
        var hardware = state?.Hardware;
        var development = hardware?.Development;
        var history = (state?.MarketDeviceSales ?? []).Where(h => h.Month <= now).ToLookup(h => (h.CompanyId, h.ModelQuarter));
        var issued = new HashSet<string>(StringComparer.Ordinal);
        foreach (var model in hardware?.Products ?? []) {
            if (model.LaunchMonth > now) continue;
            double? active = state?.Kernel?.Devices?.GetValueOrDefault(model.Id) is { } cohorts
                ? WorldFinite(cohorts.SurvivingAt(now, KernelRules)) : null;
            add(player, HardwareRow("hardware:player:" + WorldFormat(model.Id), model, null, null, null, now, null) with { ActiveCount = active });
        }
        foreach (var firm in firms) {
            var owner = resolve(firm.Name);
            var models = (firm.Manufacturing?.Models ?? []).ToLookup(m => m.Id - 1);
            var quarters = models.Select(g => g.Key).Concat(firm.ShippedModels?.Keys.AsEnumerable() ?? []).Distinct();
            foreach (int quarter in quarters) {
                var model = models[quarter].FirstOrDefault();
                var shipped = firm.ShippedModels?.GetValueOrDefault(quarter);
                var sales = owner.CompanyId is int company ? history[(company, quarter)].ToArray() : [];
                if (shipped == null && sales.Length == 0 && model?.FirstSale == null && model?.ShippedUnits is not > 0) continue;
                string id = "hardware:" + owner.StableId + ":" + WorldFormat(quarter);
                issued.Add(id);
                add(owner, HardwareRow(id, model, shipped, sales, firm.ModelBlueprints?.GetValueOrDefault(quarter), now, owner.Name));
            }
        }
        foreach (var group in history) {
            var owner = resolve(WorldFormat(group.Key.CompanyId));
            if (owner.StableId == null) owner = resolve(group.First().Maker);
            if (owner.CompanyId == 0) continue;
            string id = "hardware:" + (owner.StableId ?? group.First().Maker) + ":" + WorldFormat(group.Key.ModelQuarter);
            if (issued.Add(id)) add(owner, HardwareRow(id, null, null, group.ToArray(), null, now, group.First().Maker));
        }
        var chipSales = (development?.ChipSales ?? []).Where(s => s.Month <= now).ToLookup(s => s.ChipId, StringComparer.Ordinal);
        foreach (var chip in development?.Chips ?? []) {
            if (chip?.Spec is not { } spec || chip.PublishedMonth is not int published || published > now) continue;
            var sales = chipSales[spec.Id].ToArray();
            var owner = resolve(spec.OwnerId);
            add(owner, new() {
                StableId = "chip:" + spec.Id, Category = WorldProductCategory.Hardware, SubcategoryKey = "chip", Name = spec.Name,
                ReleaseMonth = published, CoverageCount = WorldSum(sales.Select(s => (long?)s.Units)), MetricUnitKey = "shipments", RankFamily = "shipments",
                Revenue = sales.Length == 0 ? null : WorldMoney(sales.Sum(s => s.Revenue)), StatusKey = "released", PlatformOrTarget = spec.Architecture?.Id,
                DetailFacts = WorldFacts(("device_type", WorldKey(spec.Kind)), ("process", spec.Process), ("mask_revision", chip.MaskRevision),
                    ("inventory", chip.Stock?.Inventory), ("production_start_month", chip.ProductionStartMonth), ("revenue_scope", "external_supply"))
            });
        }
    }

    private static WorldProductRow HardwareRow(string id, IndustryHardwareProduct model, IndustryRivalModel shipped,
        IndustryMarketDeviceSale[] history, IndustryHardwareBlueprint archivedBlueprint, int now, string maker)
    {
        var spec = model?.Blueprint ?? archivedBlueprint;
        bool hasHistory = history is { Length: > 0 };
        long? units = shipped?.Players ?? model?.PlayerUnits ?? (hasHistory ? WorldSum(history.Select(h => (long?)h.Units)) : null);
        int? launch = model?.LaunchMonth ?? shipped?.FirstShipment ?? (hasHistory ? (int?)history.Min(h => h.Month) : null);
        return new() {
            StableId = id, Category = WorldProductCategory.Hardware, SubcategoryKey = spec == null ? "device" : WorldKey(spec.Form),
            Name = WorldText(model?.Name) ?? (maker == null || launch == null ? null : maker + " · " + WorldFormat(launch)),
            ReleaseMonth = launch, CoverageCount = units, MetricUnitKey = "devices", PlatformOrTarget = spec == null ? null : WorldKey(spec.Form),
            ActiveCount = hasHistory && spec != null ? WorldFinite(history.Sum(h => h.Units * MarketDeviceLife.Retention(MarketForm(spec.Form), 0, now - h.Month))) : null,
            StatusKey = model?.Retired == true ? "retired" : model?.Runout == true ? "runout" : model != null ? "on_sale" : "historical",
            DetailFacts = WorldFacts(("shipped_units", shipped?.TotalShipped ?? model?.ShippedUnits), ("inventory", model?.Inventory),
                ("first_sale_month", model?.FirstSale?.Month ?? shipped?.FirstShipment), ("last_period_gross", model?.LastSale?.HardwareGross),
                ("sales_history_from_month", hasHistory ? history.Min(h => h.Month) : null), ("mask_revision", spec?.MaskRevision),
                ("retail_count_scope", shipped == null && model == null && hasHistory ? "observed_history" : null))
        };
    }

    private void WorldDirectorySystems(IndustryCampaignData state, Func<string, WorldOwner> resolve, Action<WorldOwner, WorldProductRow> add, int now, string[] techCompanies)
    {
        var availability = TechAvailability;
        var systemRows = state?.OsProjects?.Products ?? [];
        var deviceSales = (state?.Hardware?.Development?.HardwareSystemSales ?? []).Where(s => s.Month <= now).ToLookup(s => s.InstallAt(now).SystemId, StringComparer.OrdinalIgnoreCase);
        var knownSystems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var product in systemRows) {
            if (product?.Versions is not { Count: > 0 }) continue;
            knownSystems.Add(product.Id);
            var owner = resolve(product.CompanyId);
            var latest = product.LatestVersion;
            var quality = latest.Quality;
            var sales = deviceSales[product.Id].ToArray();
            add(owner, new() {
                StableId = "os:" + product.Id, Category = WorldProductCategory.SystemLanguage, SubcategoryKey = "operating_system", Name = product.Name,
                ReleaseMonth = availability?.GetSystemReleaseMonth(product.Id) ?? product.Versions.Min(v => v.ReleasedMonth), CoverageCount = WorldSum(product.InstallsByHardware?.Values.Select(n => (long?)n) ?? []), MetricUnitKey = "installs",
                ActiveCount = sales.Length == 0 ? null : WorldFinite(sales.Sum(s => s.Units * MarketDeviceLife.Retention(MarketForm(s.Form), 0, now - s.Month))),
                Rating = quality == null ? null : WorldFinite((quality.Stability + quality.Performance + quality.Usability + quality.Compatibility + quality.Security) / 5),
                StatusKey = product.Versions.Any(v => v.OnSale) ? "on_sale" : latest.SupportEndedMonth.HasValue ? "support_ended" : "released",
                PlatformOrTarget = WorldKey(product.Architecture),
                DetailFacts = WorldFacts(("version", latest.Number), ("license_policy", WorldKey(product.License?.Policy)), ("reputation", product.Reputation),
                    ("stability", quality?.Stability), ("performance", quality?.Performance), ("usability", quality?.Usability),
                    ("compatibility", quality?.Compatibility), ("security", quality?.Security), ("drivers", latest.Drivers?.Count),
                    ("hardware_targets", latest.Hardware == null ? null : string.Join(", ", latest.Hardware.Select(h => h.Id))),
                    ("support_end_month", latest.SupportEndedMonth), ("store_opened_month", product.SoftwareStoreOpenedMonth))
            });
        }
        if (availability == null) return;
        foreach (var model in FixF04MarketRules.HistoricalMicrocomputers) {
            int launch = HistoricalCalendarMonth(model.First);
            if (!HistoricalMicrocomputerInOpening(model) || launch > now) continue;
            string system = availability.IsOpeningSystemAvailable(model.System) && TechHistoryCatalog.Current.FindSystem(model.System) is { } entry
                ? Loc.Tr(entry.NameKey) : null;
            add(resolve(model.Maker), new() {
                StableId = "hardware:historical:" + model.Id, Category = WorldProductCategory.Hardware, SubcategoryKey = "desktop",
                Name = model.Name, ReleaseMonth = launch, MetricUnitKey = "devices", PlatformOrTarget = "computer",
                StatusKey = HistoricalMicrocomputerOnSale(model, now) ? "on_sale" : "archived",
                DetailFacts = WorldFacts(("hardware_targets", system))
            });
        }
        foreach (string id in availability.AvailableSystemIds) {
            if (knownSystems.Contains(id) || !availability.IsOpeningSystemAvailable(id) || TechHistoryCatalog.Current.FindSystem(id) is not { } system) continue;
            int? release = system.RecordedFirstMonth is int firstMonth
                ? ((system.HistoricalYear ?? system.FirstYear) - _calendar.StartYear) * 12 + firstMonth - 1 : null;
            var owner = resolve(availability.GetSystemPublisher(id));
            var sales = deviceSales[id].ToArray();
            if (HistoricalConsoleInOpening(id) && FixF01SdkBalance.Settings.HistoricalModels.TryGetValue(id, out var console)) {
                double installed = RegionalMarket.Regions.Sum(region => HistoricalStudioDevices(id, region, now));
                bool shipping = RegionalMarket.Regions.Any(region => HistoricalConsoleRetailAtOpening(id, region, now));
                string name = Loc.Tr(system.NameKey);
                owner = resolve(console.Maker);
                add(owner, new() {
                    StableId = "hardware:historical:" + id, Category = WorldProductCategory.Hardware, SubcategoryKey = "home",
                    Name = HistoricalConsoleHardwareName(system), ReleaseMonth = release, MetricUnitKey = "active_devices", ActiveCount = WorldFinite(installed),
                    StatusKey = shipping ? "on_sale" : "archived", PlatformOrTarget = "console",
                    DetailFacts = WorldFacts(("performance", console.Compute))
                });
                // Bare-metal cartridge targets have no system installation row. Unverified early ROMs are hardware only.
                if (system.Architecture == "cartridge" || id is "SV8" or "ECV") continue;
                // The resident system is installed with its hardware; it is not another retail product or shipment.
                add(owner, new() {
                    StableId = "os:" + id, Category = WorldProductCategory.SystemLanguage, SubcategoryKey = "console_system",
                    Name = name, ReleaseMonth = release, MetricUnitKey = "active_devices", ActiveCount = WorldFinite(installed),
                    StatusKey = shipping ? "on_sale" : "archived", PlatformOrTarget = HistoricalConsoleHardwareName(system),
                    DetailFacts = WorldFacts(("license_policy", "first_party_preinstall"), ("hardware_targets", HistoricalConsoleHardwareName(system)))
                });
                continue;
            }
            if (system.Kind == "bare_metal") continue;
            var hosts = FixF04MarketRules.HistoricalMicrocomputers.Where(model => model.System == id && HistoricalMicrocomputerInOpening(model) && HistoricalCalendarMonth(model.First) <= now).ToArray();
            if (owner.StableId == null && hosts.Length > 0) owner = resolve(hosts[0].Maker);
            add(owner, new() {
                StableId = "os:" + id, Category = WorldProductCategory.SystemLanguage,
                SubcategoryKey = system.Kind is "runtime" or "rom" ? "runtime" : "operating_system",
                Name = Loc.Tr(system.NameKey), ReleaseMonth = release, MetricUnitKey = "active_devices",
                StatusKey = hosts.Any(model => HistoricalMicrocomputerOnSale(model, now)) ? "on_sale" : "archived",
                PlatformOrTarget = system.Architecture,
                ActiveCount = sales.Length == 0 ? null : WorldFinite(sales.Sum(s => s.Units * MarketDeviceLife.Retention(MarketForm(s.Form), 0, now - s.Month))),
                DetailFacts = WorldFacts(("known_by_year", system.HistoricalYear ?? system.FirstYear),
                    ("hardware_targets", hosts.Length == 0 ? null : string.Join(", ", hosts.Select(model => model.Name))))
            });
        }
        var published = (_languageResearch?.Supplement.PublishedLanguages ?? []).Where(p => WorldText(p.LanguageId) != null)
            .ToLookup(p => p.LanguageId, StringComparer.OrdinalIgnoreCase);
        foreach (string id in availability.AvailableLanguageIds.Union(published.Select(g => g.Key), StringComparer.OrdinalIgnoreCase)) {
            var actual = published[id].FirstOrDefault();
            var historical = TechHistoryCatalog.Current.FindLanguage(id);
            var owner = resolve(availability.GetLanguagePublisher(id) ?? actual?.CompanyId);
            var quality = actual?.Plan?.Quality;
            // ASM is implicit for every operating studio and has no training ledger entry.
            int deployed = techCompanies.Count(company => availability.IsLanguageDeployedBy(company, id));
            int? release = availability.GetLanguageReleaseMonth(id);
            if (release == null && actual is { CompletedYear: > 0, CompletedMonth: >= 1 and <= 12 })
                release = (actual.CompletedYear - _calendar.StartYear) * 12 + actual.CompletedMonth - 1;
            add(owner, new() {
                StableId = "language:" + id, Category = WorldProductCategory.SystemLanguage, SubcategoryKey = "language",
                Name = WorldText(actual?.Plan?.Name) ?? (historical == null ? id : Loc.Tr(historical.NameKey)), ReleaseMonth = release,
                MetricUnitKey = "deployed_companies", RankFamily = "deployed_companies", CoverageCount = deployed,
                StatusKey = availability.IsLanguageAvailable(id) ? "on_sale" : "archived",
                PlatformOrTarget = actual?.Plan?.InitialSystemId,
                Rating = quality == null ? null : (double)((quality.Performance + quality.EaseOfUse + quality.Reliability + quality.Tooling) / 4),
                DetailFacts = WorldFacts(("orientation", actual?.Plan == null ? historical?.Orientation : WorldKey(actual.Plan.Primary)),
                    ("performance", LanguageRuntimeBenchmark(id) ?? quality?.Performance), ("ease_of_use", quality?.EaseOfUse), ("reliability", quality?.Reliability),
                    ("tooling", quality?.Tooling), ("deployed_companies", deployed))
            });
        }
    }
}
