using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private readonly record struct CatalogEntry(string Id, int Category, double Quality, bool Game = true);

    // Created once for a market close or a read. It never survives a change of month or a load.
    private sealed class EcosystemCatalog(GameManager game, int month, bool weightByUsers = true)
    {
        private readonly Lazy<(GameProject Game, string Owner, int First, int Lifetime)[]> _games = new(() =>
            game.B02OsGameCatalog().Where(row => row.First <= month && month - row.First < row.Lifetime).ToArray());
        private readonly Lazy<(string OwnerId, SoftwareRelease Release)[]> _software = new(() => game.SoftwareMarketCatalog().ToArray());
        private readonly Dictionary<(string System, int Major, string Hardware, MarketDeviceForm Form, string Region), CatalogEntry[]> _entries = new();
        private readonly Dictionary<(string System, int Major, string Hardware, MarketDeviceForm Form, string Region), double> _values = new();

        internal double Value(string system, int major, string hardware, MarketDeviceForm form, string region)
        {
            var key = (system, major, hardware, form, region);
            if (!_values.TryGetValue(key, out double value))
                _values.Add(key, value = ScoreRegionalCatalog(Read(system, major, hardware, form, region)));
            return value;
        }

        internal CatalogEntry[] Read(string system, int major, string hardware, MarketDeviceForm form, string region)
        {
            var key = (system, major, hardware, form, region);
            if (_entries.TryGetValue(key, out var entries)) return entries;
            var platform = form == MarketDeviceForm.Computer ? Platform.PC : form == MarketDeviceForm.Mobile ? Platform.Mobile : Platform.Console;
            var runtime = new GameDeviceCohort(hardware, system, major, 1, month);
            var games = form is MarketDeviceForm.BaseStation or MarketDeviceForm.Peripheral
                ? Enumerable.Empty<CatalogEntry>() : game.RegionalOsGames(_games.Value, runtime, platform, region, month, weightByUsers);
            var software = game.RegionalOsSoftware(_software.Value, runtime, form, region, month,
                requireRetailRoute: false, weightByUsers: weightByUsers);
            entries = UniqueEcosystemCatalog(games.Concat(software)).ToArray();
            _entries.Add(key, entries);
            return entries;
        }

        internal double MigrationCost(OsMarketListing listing, OsProduct target, OsVersion version, string region, bool organization)
        {
            if (listing.IncumbentSystem == null) return 0;
            bool same = target.Id == listing.IncumbentSystem;
            if (same && version.Major == listing.IncumbentMajor) return 0;
            string oldHardware = listing.HardwareId;
            if (game.OsProjects.FindProduct(listing.IncumbentSystem) is { } incumbent)
                oldHardware = game.OsHardwareTargetId(incumbent, listing.IncumbentMajor, listing.MarketHardwareId ?? oldHardware);
            var previous = Read(listing.IncumbentSystem, listing.IncumbentMajor, oldHardware, listing.DeviceForm, region);
            var next = Read(target.Id, version.Major, listing.HardwareId, listing.DeviceForm, region);
            var retained = next.Select(entry => (entry.Game, entry.Id)).ToHashSet();
            double lost = ScoreRegionalCatalog(previous.Where(entry => !retained.Contains((entry.Game, entry.Id))));
            bool compatible = same && game.OsProjects.B06CanRunApplication(target.Id, version.Major,
                listing.IncumbentSystem, listing.IncumbentMajor, listing.HardwareId);
            return PlatformEcosystem.MigrationCost(compatible, lost, organization);
        }
    }

    private double RegionalOsCatalog(string system, OsVersion version, string hardware, MarketDeviceForm form, string region, int month) =>
        version.SupportEndedMonth <= month ? 0 : new EcosystemCatalog(this, month).Value(system, version.Major, hardware, form, region);

    private static IEnumerable<CatalogEntry> UniqueEcosystemCatalog(IEnumerable<CatalogEntry> entries) => entries
        .GroupBy(entry => (entry.Game, entry.Id)).Select(group => group.MaxBy(entry => entry.Quality));

    private static double ScoreRegionalCatalog(IEnumerable<CatalogEntry> entries) => UniqueEcosystemCatalog(entries)
        .GroupBy(entry => (entry.Game, entry.Category)).Sum(category => FixF04MarketRules.CatalogValue(category.Select(entry => entry.Quality)));

    private IEnumerable<CatalogEntry> RegionalOsGames(IEnumerable<(GameProject Game, string Owner, int First, int Lifetime)> games,
        GameDeviceCohort runtime, Platform platform, string region, int month, bool weightByUsers = false)
    {
        foreach (var (game, owner, first, lifetime) in games)
        {
            var signed = game.F02SignedTarget;
            // An explicit OS route can transfer across models. Native model routes are scored separately.
            if (first > month || month - first >= lifetime || string.IsNullOrEmpty(game.DesktopId)) continue;
            var compatibility = GameOsRuntime(game, signed, platform, runtime, month);
            if (!compatibility.CanRun) continue;
            var target = GameOrderTarget(game, signed, platform, runtime.Hardware ?? runtime.System);
            if (B02GameCohortReach(game, owner, region, platform, month, target) <= 0) continue;
            double quality = game.ReleaseReviewScore / (double)GameProject.MaxScore * compatibility.MarketWeight;
            double users = weightByUsers ? game.Market?.Receipts.Where(receipt => receipt.Month <= month && month - receipt.Month < 12)
                .Sum(receipt => receipt.RegionalTrades?.Where(trade => trade.Region == region && trade.Platform == platform)
                    .Sum(trade => (double)trade.Units) ?? 0) ?? 0 : 0;
            yield return new(game.DesktopId, (int)game.Genre, weightByUsers ? PlatformEcosystem.ApplicationQuality(quality, users) : quality);
        }
    }

    private IEnumerable<CatalogEntry> RegionalOsSoftware(IEnumerable<(string OwnerId, SoftwareRelease Release)> software,
        GameDeviceCohort runtime, MarketDeviceForm form, string region, int month,
        double performance = double.PositiveInfinity, double memoryMb = double.PositiveInfinity,
        bool requireRetailRoute = true, bool weightByUsers = false)
    {
        var system = new SoftwareSystemSupport(runtime.System, runtime.Major);
        int marketDay = _calendar.Start(month);
        foreach (var (owner, release) in software)
        {
            if (release.ProductLine is not { Retired: false } line || release.F09ServiceEnded || line.LaunchMonth > month ||
                release.Plan.LaunchDay > marketDay || string.IsNullOrEmpty(release.Plan.DesktopId) ||
                owner == SoftwarePlayerOwner && !IndustryServiceLifeAcceptsOrders(release.Plan.DesktopId)) continue;
            var compatibility = B06SoftwareRuntime(release, system, runtime.Hardware, month, performance, memoryMb);
            if (!compatibility.CanRun) continue;
            var studio = owner == SoftwarePlayerOwner ? null : RivalSoftwareOwner(release);
            if (owner != SoftwarePlayerOwner && studio?.IsOperating != true) continue;
            string home = studio == null ? HomeRegion : StudioOfficeRegion(studio) ?? HomeRegion;
            if (!MarketChannelOpen(owner, MarketChannelKind.Software, region, month, home) ||
                line.DistributionContract?.Terms is { Deal: SoftwareDeal.Sponsored } sponsor && sponsor.Region != region &&
                    marketDay - release.Plan.LaunchDay + 1 <= sponsor.Days) continue;
            if (requireRetailRoute)
            {
                var channels = SettlementSoftwareChannels(release, system, region, month, owner, form);
                if (!B03FilterSoftwareStoreChannels(release, channels, owner, studio, month).Any(channel =>
                    channel.Share > 0 && (channel.Kind == SoftwareChannelKind.Boxed || FixF02SoftwareOrders(release, studio)))) continue;
            }
            double quality = release.Rating / 100d * compatibility.MarketWeight;
            var accounts = weightByUsers ? line.Regions.GetValueOrDefault(region) : null;
            double users = accounts == null ? 0 : accounts.Systems.Count == 0 ? accounts.Active : accounts.Systems
                .Where(account => !account.Form.HasValue || account.Form == form)
                .Where(account => account.System == system || release.ProductLine.SupportedSystems.Contains(account.System))
                .Sum(account => (double)account.Account.Active);
            yield return new(release.Plan.DesktopId, release.Plan.Genre,
                weightByUsers ? PlatformEcosystem.ApplicationQuality(quality, users) : quality, Game: false);
        }
    }
}
