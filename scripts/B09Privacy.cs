using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class FixF18Rules
{
    internal static string[] B09GameRegions(GameProject game, string home)
    {
        var observed = game.Market?.Receipts.SelectMany(receipt => receipt.RegionalTrades ?? [])
            .Where(trade => trade.Units > 0 && !string.IsNullOrEmpty(trade.Region))
            .Select(trade => trade.Region).Distinct(StringComparer.Ordinal).ToArray();
        return observed is { Length: > 0 } ? observed : [home];
    }

    internal static void B09DistributeAccounts(Dictionary<string, double> accounts, double count, string[] regions)
    {
        if (count <= 0) return;
        foreach (string region in regions) accounts[region] = accounts.GetValueOrDefault(region) + count / regions.Length;
    }

    internal static Exposure B09StoreExposure(string home, bool closed, double count, IEnumerable<string> regions)
    {
        var accounts = new Dictionary<string, double>();
        if (count > 0)
        {
            var markets = closed ? [home] : regions.Distinct(StringComparer.Ordinal).ToArray();
            B09DistributeAccounts(accounts, count, markets.Length == 0 ? [home] : markets);
        }
        return new(FixF18DataService.Store, home, accounts);
    }

    internal static Exposure B09CloudExposure(string home, string cloudRegion, double cloud, double streaming)
    {
        string host = cloud > 0 && !string.IsNullOrEmpty(cloudRegion) ? cloudRegion : home;
        var accounts = new Dictionary<string, double>();
        if (cloud > 0) accounts[host] = cloud;
        if (streaming > 0) accounts[home] = accounts.GetValueOrDefault(home) + streaming;
        return new(FixF18DataService.Cloud, host, accounts);
    }
}

public partial class GameManager
{
    private IEnumerable<string> B09OpenStoreRegions(AIStudio operatorStudio, IndustryCommerceState store, string home,
        IEnumerable<GameProject> ownCatalogue)
    {
        if (store.Platform == "closed") yield break;
        string owner = F02Owner(operatorStudio);
        foreach (var game in ownCatalogue.Where(game => CommerceListed(store, game)))
            foreach (string region in FixF18Rules.B09GameRegions(game, home)) yield return region;
        // Third-party titles use the publisher's observed trade regions and their approval on this storefront.
        foreach (var studio in _competitor.OperatingStudios.Where(studio => studio != operatorStudio))
        {
            string publisherHome = StudioOfficeRegion(studio) ?? home;
            foreach (var (_, game) in F18EntrantProducts(studio, GameMonth - 1).Where(row => F02StoreListed(row.Game, studio, owner)))
                foreach (string region in FixF18Rules.B09GameRegions(game, publisherHome)) yield return region;
        }
        if (operatorStudio != null)
            foreach (var game in _devMgr.CompletedProjects.Where(game => F02StoreListed(game, null, owner)))
                foreach (string region in FixF18Rules.B09GameRegions(game, HomeRegion)) yield return region;
    }

    private FixF18Rules.Exposure B09OsExposure(string company, string home, double legacyBase = 0)
    {
        var regions = new Dictionary<string, double>();
        double nativeBase = 0;
        foreach (var product in OsProjects.Products.Where(product => product.CompanyId == company &&
            product.LatestVersion?.ReleasedMonth <= GameMonth))
        {
            double installed = product.InstallsByHardware.Values.Sum(n => (double)n);
            nativeBase += installed;
            foreach (var row in OsProjects.DriverMarketInstalls.Where(row => row.SystemId == product.Id && row.Month <= GameMonth)
                .GroupBy(row => row.Region, StringComparer.Ordinal))
            {
                double count = Math.Min(installed, row.Sum(entry => (double)entry.Units));
                regions[row.Key] = regions.GetValueOrDefault(row.Key) + count;
                installed -= count;
            }
            regions[home] = regions.GetValueOrDefault(home) + installed;
        }
        // The legacy player figures can include the same installs already booked by the native product.
        regions[home] = regions.GetValueOrDefault(home) + Math.Max(0, legacyBase - nativeBase);
        return new(FixF18DataService.OperatingSystem, home, regions);
    }
}
