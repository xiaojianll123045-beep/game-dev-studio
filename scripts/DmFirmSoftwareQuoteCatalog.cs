using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private bool ReuseSoftwareQuoteSetup()
    {
#if DEBUG
        if (SoftwareCandidateReference || MonthTiming.UseBaseline) return false;
#endif
        return !TechReferencePath;
    }

    // Permission inputs here live for one read-only company quote.
    private sealed class SoftwareQuoteLookups(GameManager game, SoftwareQuoteCatalog catalog)
    {
        private PressureMarketKey _historicalSystemMarket;

        internal PressureMarketKey HistoricalSystemMarket(string company) => _historicalSystemMarket ??=
            new(game.StudioOfficeRegion(game.PressureStudio(company)) ?? game.HomeRegion, MarketDeviceForm.Computer.ToString(), "system");
        private readonly Dictionary<string, string> _pressureBuyers = new(StringComparer.Ordinal);

        internal string PressureBuyer(string company)
        {
            if (company == null) return null;
            if (!_pressureBuyers.TryGetValue(company, out string buyer))
                _pressureBuyers.Add(company, buyer = game.PressureRecipient(company, PressureProductKind.System));
            return buyer;
        }

        internal IEnumerable<PressureRestriction> Rules(PressureProduct product, string buyer) =>
            catalog.Rules(product, buyer);

        internal F24LicenseAccount SignedAccount(PressureProduct product, string buyer, PressureMarketKey market, int month)
        {
            var accounts = catalog.Accounts(product, buyer, market);
            F24LicenseAccount best = null;
            foreach (var account in accounts)
                if (account.SignedMonth <= month && (best == null || account.SignedMonth > best.SignedMonth ||
                    account.SignedMonth == best.SignedMonth && account.RuleId > best.RuleId))
                    best = account;
            return best;
        }

        internal OsProduct Product(string id) => id == null ? null : catalog.PublishedOs.GetValueOrDefault(id);
        internal bool HistoricalNeedsSdk(string id) => catalog.HistoricalNeedsSdk(id);
        internal bool NeedsSdk(string id) => catalog.NeedsSdk(id);

        internal AIStudio SdkStudio(string company)
        {
            if (company == null || company == PlayerTechCompany) return null;
            return catalog.SdkStudio(company);
        }
    }

    private bool SoftwareQuoteHasShelfAwards(string owner, string region) => HasIndustryCampaign &&
        _software.RegionalMarket.ShelfAwards.Any(award => award.Bid.Owner == owner && award.Bid.Region == region &&
            GameMonth >= award.Bid.Quarter && GameMonth < award.Bid.Quarter + 3);

    // One company and one region, within a read-only option/quote pass.
    private sealed class DmFirmChannelQuotes(GameManager game, string owner, string region)
    {
        private readonly bool _hasAwards = game.SoftwareQuoteHasShelfAwards(owner, region);
        private readonly Dictionary<(SoftwareSystemSupport System, string Language, int Platform, SoftwareMode Mode,
            SoftwareChannelChoice Choice), B03RivalSoftwareChannel> _quotes = new();

        internal B03RivalSoftwareChannel Quote(AIStudio studio, SoftwareProject plan, SoftwareSystemSupport system,
            int year, SoftwareChannelChoice choice)
        {
            if (_hasAwards) return game.B03QuoteRivalSoftwareChannel(studio, plan, system, year, choice, owner, region);
            var key = (system, plan.ProductLine.LanguageId, plan.Platform, plan.Mode, choice);
            if (!_quotes.TryGetValue(key, out var quote))
                _quotes.Add(key, quote = game.B03QuoteRivalSoftwareChannel(studio, plan, system, year, choice, owner, region));
            else if (game.HasIndustryCampaign && quote.ReadsWorkId) _ = plan.DesktopId;
            return quote;
        }
    }

    private sealed class SoftwareQuoteCatalog(GameManager game, int month)
    {
        private readonly Lazy<(string OwnerId, SoftwareRelease Release)[]> _catalog = new(() => game.SoftwareMarketCatalog().ToArray());
        private readonly Dictionary<(SoftwareSystemSupport Route, SoftwareCategory Category), int> _competitors = new();
        private readonly Dictionary<(string Region, SoftwareSystemSupport Route, SoftwareCategory Category), DmFirmShelf[]> _comparables = new();
        private SoftwareRelease[] _releases;
        private DmFirmShelf[] _shelves;
        private ILookup<int, SoftwareRelease> _releasesByGenre;
        private Dictionary<int, DmFirmShelf[]> _shelvesByGenre;
        private SoftwareSystemSupport[] _routes;
        private Dictionary<string, OsProduct> _publishedOs;
        private HashSet<string> _historicalSdk;
        private List<PressureRestriction> _ruleSource;
        private int _ruleVersion;
        private ILookup<(string Owner, PressureProductKind Kind, string Product, string Buyer), PressureRestriction> _rules;
        private List<F24LicenseAccount> _accountSource;
        private int _accountVersion;
        private ILookup<(string Owner, PressureProductKind Kind, string Product, string Buyer, PressureMarketKey Market), F24LicenseAccount> _accounts;
        private readonly MonthLookup<AIStudio, string> _sdkStudios = new(CompetitorAI.IndustryStudioId, StringComparer.Ordinal,
            studio => studio.ObserveLookupIdentity(), studio => [RivalTechCompany(studio.Name)]);

        internal IEnumerable<PressureRestriction> Rules(PressureProduct product, string buyer)
        {
            var source = game.Pressure.Restrictions;
            int version = MonthLookupList<PressureRestriction>.Version(source);
            if (!ReferenceEquals(_ruleSource, source) || _ruleVersion != version)
            {
                _ruleSource = source;
                _ruleVersion = version;
                _rules = source.ToLookup(row => (row.Product.OwnerId, row.Product.Kind, row.Product.ProductId, row.TargetId));
            }
            return _rules[(product.OwnerId, product.Kind, product.ProductId, buyer)];
        }

        internal IEnumerable<F24LicenseAccount> Accounts(PressureProduct product, string buyer, PressureMarketKey market)
        {
            var source = game.Industry.F24LicenseAccounts;
            int version = MonthLookupList<F24LicenseAccount>.Version(source);
            if (!ReferenceEquals(_accountSource, source) || _accountVersion != version)
            {
                _accountSource = source;
                _accountVersion = version;
                _accounts = source.ToLookup(row => (row.Product.OwnerId, row.Product.Kind, row.Product.ProductId, row.Buyer, row.Market));
            }
            return _accounts[(product.OwnerId, product.Kind, product.ProductId, buyer, market)];
        }

        internal AIStudio SdkStudio(string company) => game._competitor == null ? null :
            _sdkStudios.Find(game._competitor.Studios, company, AIStudio.LookupIdentityVersion, studio => studio.IsOperating);

        internal Dictionary<string, OsProduct> PublishedOs => _publishedOs ??= game.OsProjects.Products
            .GroupBy(os => os.Id, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        internal bool NeedsSdk(string id) => PublishedOs.ContainsKey(id) || HistoricalNeedsSdk(id);
        internal bool HistoricalNeedsSdk(string id) => (_historicalSdk ??= HistoricalSdkSystems()).Contains(id);
        internal SoftwareRelease[] Releases => _releases ??= _catalog.Value.Select(item => item.Release)
            .Where(release => !release.ProductLine.Retired).ToArray();
        internal SoftwareSystemSupport[] Routes => _routes ??= ReadRoutes();

        internal DmFirmShelf[] Shelves() => _shelves ??= ReadShelves();

        internal int Competitors(SoftwareSystemSupport route, SoftwareCategory category)
        {
            var key = (route, category);
            if (!_competitors.TryGetValue(key, out int count))
            {
                _releasesByGenre ??= Releases.ToLookup(release => release.Plan.Genre);
                _competitors.Add(key, count = _releasesByGenre[(int)category].Count(release => game.SoftwareCanRunOn(release, route)));
            }
            return count;
        }

        internal DmFirmShelf[] Comparables(string region, SoftwareSystemSupport route, SoftwareCategory category)
        {
            var key = (region, route, category);
            if (!_comparables.TryGetValue(key, out var shelves))
            {
                // Only index the fixed genre. Channel eligibility stays in the comparable-shelf query.
                _shelvesByGenre ??= Shelves().GroupBy(shelf => shelf.Release.Plan.Genre)
                    .ToDictionary(group => group.Key, group => group.ToArray());
                shelves = _shelvesByGenre.TryGetValue((int)category, out var candidates)
                    ? game.DmFirmComparableShelves(candidates, region, month - 1, route, category) : [];
                _comparables.Add(key, shelves);
            }
            return shelves;
        }

        private SoftwareSystemSupport[] ReadRoutes()
        {
            var opening = game.AnnualHistory?.Snapshot;
            var routes = new List<SoftwareSystemSupport>();
            foreach (string id in game.TechAvailability.AvailableSystemIds.OrderBy(id => id, StringComparer.Ordinal))
                if (PublishedOs.TryGetValue(id, out var product))
                {
                    foreach (var version in product.Versions)
                        if (version.ReleasedMonth <= month && !(version.SupportEndedMonth <= month))
                            routes.Add(new(id, version.Major));
                }
                else routes.Add(new(id, opening != null && DmAnnualOpeningSystemIndex.Contains(opening, id) ? AnnualOpeningSystemMajor : 0));
            return routes.ToArray();
        }

        private static HashSet<string> HistoricalSdkSystems()
        {
            var history = TechHistoryCatalog.Current;
            return history.Systems.Where(HistoricalConsoleSdk).Select(system => system.Id)
                .Concat(history.LanguageSystemEdges.Where(edge => edge.Requirement == "licensed_sdk").Select(edge => edge.SystemId))
                .Concat(history.EngineSystemEdges.Where(edge => edge.Requirement == "licensed_sdk").Select(edge => edge.SystemId))
                .Concat(history.Combinations.Where(edge => edge.Requirement == "licensed_sdk").Select(edge => edge.SystemId))
                .ToHashSet(StringComparer.Ordinal);
        }

        private DmFirmShelf[] ReadShelves()
        {
            var owners = new Dictionary<SoftwareRelease, string>(ReferenceEqualityComparer.Instance);
            foreach (var row in game._rivalProductResearch.SoftwareLibrary) owners.TryAdd(row.Release, row.CompanyId);
            var studios = new Dictionary<string, AIStudio>(StringComparer.Ordinal);
            if (game._competitor != null)
                foreach (var studio in game._competitor.Studios)
                    if (studio.IsOperating) studios.TryAdd(CompetitorAI.IndustryStudioId(studio), studio);
            var homes = new Dictionary<string, string>(StringComparer.Ordinal);
            int cutoff = game._calendar.Start(month - 1);
            return _catalog.Value.Where(row => row.Release.Plan.LaunchDay <= cutoff &&
                    !row.Release.ProductLine.Retired && !row.Release.F09ServiceEnded)
                .Select(row => new DmFirmShelf(row.Release, row.OwnerId, Home(row.OwnerId, row.Release))).ToArray();

            string Home(string owner, SoftwareRelease release)
            {
                if (owner == SoftwarePlayerOwner || !owners.TryGetValue(release, out var company)) return game.HomeRegion;
                if (!homes.TryGetValue(company, out string home))
                    homes.Add(company, home = game.StudioOfficeRegion(studios.GetValueOrDefault(company)) ?? game.HomeRegion);
                return home;
            }
        }
    }

    private sealed class SoftwareQuoteDevices
    {
        private readonly B04SoftwareDevice[] _rows;
        private readonly int[] _published;
        private readonly ILookup<SoftwareSystemSupport, int> _exact;

        internal SoftwareQuoteDevices(B04SoftwareDevice[] rows, Dictionary<string, OsProduct> publishedOs)
        {
            _rows = rows;
            if (publishedOs == null) return;
            var published = new List<int>();
            var exact = new List<int>();
            for (int i = 0; i < rows.Length; i++)
            {
                if (publishedOs.ContainsKey(rows[i].B04System.SystemId)) published.Add(i);
                else exact.Add(i);
            }
            _published = published.ToArray();
            _exact = exact.ToLookup(i => rows[i].B04System);
        }

        internal IEnumerable<B04SoftwareDevice> PossibleMatches(SoftwareSystemSupport route)
        {
            if (_exact == null) {
                foreach (var row in _rows) yield return row;
                yield break;
            }
            // A catalog-only OS can run only its exact target. Merge with published runtimes
            // in the original summation order to preserve rounding and replay decisions.
            int next = 0;
            foreach (int exact in _exact[route]) {
                while (next < _published.Length && _published[next] < exact) yield return _rows[_published[next++]];
                yield return _rows[exact];
            }
            while (next < _published.Length) yield return _rows[_published[next++]];
        }
    }

#if DEBUG
    private sealed class SoftwareQuoteBoundary(string stage, int month) : IDisposable
    {
        private Action<int, string, bool> _notify = Enter(stage, month);
        private static Action<int, string, bool> Enter(string stage, int month)
        {
            var callback = RivalCloseBoundary;
            callback?.Invoke(month, stage, true);
            return callback;
        }

        public void Dispose()
        {
            var callback = _notify;
            _notify = null;
            callback?.Invoke(month, stage, false);
        }
    }
#endif
}
