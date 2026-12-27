using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed class DmFirmExpansionMarket(GameManager game, int month, DmFirmShelf[] shelves = null)
    {
        private readonly DmFirmUnitsState _frozen = game.DynamicMarket.Enterprise?.Units;
        private readonly RivalResearchInstalledMarket _installed = new(game, month);
        private readonly DmFirmShelf[] _shelves = shelves ?? game.DmFirmPublicShelves(month - 1);
        private Dictionary<int, DmFirmUnit> _batchesByCompany;
        private readonly Dictionary<string, Dictionary<(DmFirmUnit Group, SoftwareSystemSupport System, SoftwareCategory Category),
            DmFirmShelf[]>> _comparables = new(StringComparer.Ordinal);

        internal Func<SoftwareRelease, string, double> Estimator(AIStudio studio, string owner)
        {
            if (!game.DmFirmClosedObservation()) return (_, _) => 0;
            var reports = game.DmFirmDemandReports(RivalTechCompany(studio.Name), month - 1, month).ToArray();
            return (release, region) => game.DmFirmExpansionMargin(studio, release, owner, region, _installed, _shelves, reports,
                PublicComparables(studio, region));
        }

        internal Func<SoftwareSystemSupport, SoftwareCategory, DmFirmShelf[]> PublicComparables(AIStudio studio, string region)
        {
            var group = _frozen?.Month == month ? Group(game.PopulationCompany(studio.Name)?.Id ?? -1) : null;
            return group == null ? null : (system, category) => Comparables(group, region, system, category);
        }

        internal void InvalidateShelves(string region) => _comparables.Remove(region);

        private DmFirmUnit Group(int company)
        {
            _batchesByCompany ??= _frozen.Units.Where(unit => unit.Members.Length > 1)
                .SelectMany(unit => unit.Members.Select(id => (Id: id, Unit: unit))).ToDictionary(row => row.Id, row => row.Unit);
            return _batchesByCompany.GetValueOrDefault(company);
        }

        private DmFirmShelf[] Comparables(DmFirmUnit group, string region, SoftwareSystemSupport system, SoftwareCategory category)
        {
            // This instance covers one decision pass and one visibility window. Only published
            // shelves enter this key. Existing-title removal and private reports stay per owner.
            if (!_comparables.TryGetValue(region, out var local))
                _comparables.Add(region, local = new());
            var key = (group, system, category);
            if (!local.TryGetValue(key, out var result))
                local[key] = result = game.DmFirmComparableShelves(_shelves, region, month - 1, system, category);
            return result;
        }
    }

    private InternetReachQuote DmFirmSoftwareChannelNetwork(string region, int month, InternetUse use)
    {
        var snapshot = InternetMarketForSales(month);
        // A stage may replace the Internet snapshot during this month. The identity is part of the key;
        // across rollback the restored snapshot is a different object. No private/company data is cached.
        if (!ReferenceEquals(_dmFirmNetworkSnapshot, snapshot))
        {
            _dmFirmNetworkSnapshot = snapshot;
            _dmFirmChannelNetwork.Clear();
        }
        var key = (region, use);
        if (!_dmFirmChannelNetwork.TryGetValue(key, out var reach))
            _dmFirmChannelNetwork[key] = reach = InternetReach.Quote(snapshot, region, use);
        return reach;
    }

    private InternetEconomyMonth _dmFirmNetworkSnapshot;
    private readonly Dictionary<(string Region, InternetUse Use), InternetReachQuote> _dmFirmChannelNetwork = new();
}
