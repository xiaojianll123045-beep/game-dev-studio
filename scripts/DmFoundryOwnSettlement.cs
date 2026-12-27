using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed class FoundryOwnSiteSettlement(int effectiveSiteUnits)
    {
        internal readonly int EffectiveSiteUnits = effectiveSiteUnits;
        internal bool CapacityChanged;
        internal readonly Dictionary<int, FoundryOwnOperatorSettlement> Operators = new();
    }

    private sealed class FoundryOwnOperatorSettlement(int ownEffectiveUnits)
    {
        internal readonly int OwnEffectiveUnits = ownEffectiveUnits;
        internal bool CapacityChanged;
        internal decimal ReceivedOperatorShare;
    }

    // Only the current month transaction can read this input to the private company close.
    private int _dmFoundryOwnSettlementMonth = -1;
    private readonly Dictionary<string, FoundryOwnSiteSettlement> _dmFoundryOwnSettlements = new(StringComparer.Ordinal);

    private void ObserveDmFoundryOwnCapacity(RegionalFoundry supplier)
    {
        int month = GameMonth;
        if (month <= 0 || Kernel.InFlight != month) return;
        if (_dmFoundryOwnSettlementMonth != month) {
            _dmFoundryOwnSettlements.Clear();
            _dmFoundryOwnSettlementMonth = month;
        }

        bool firstBatch = !_dmFoundryOwnSettlements.TryGetValue(supplier.Id, out var site);
        if (firstBatch) {
            site = new(supplier.MonthlyUnits);
            _dmFoundryOwnSettlements.Add(supplier.Id, site);
        }
        if (site.EffectiveSiteUnits != supplier.MonthlyUnits) site.CapacityChanged = true;

        var capacity = new Dictionary<int, int>();
        if (!supplier.EcoCapacity.IsDefaultOrEmpty)
            foreach (var (line, units) in supplier.EcoCapacity)
                capacity[line.Owner] = capacity.GetValueOrDefault(line.Owner) + units;

        // Paid lines at this site establish whose zero capacity can be observed, including funded lines not yet ready.
        foreach (var line in HardwareDevelopment.EcoFoundries)
            if (line is { Owner: > 0, Paid: > 0, Units: > 0, Ready: >= 0 } && line.Expires > month &&
                line.Expires > line.Ready && line.Site == supplier.Id)
                capacity.TryAdd(line.Owner, 0);

        foreach (var (owner, observed) in site.Operators)
            if (observed.OwnEffectiveUnits != capacity.GetValueOrDefault(owner)) observed.CapacityChanged = true;
        foreach (var (owner, units) in capacity)
            if (!site.Operators.ContainsKey(owner))
                site.Operators.Add(owner, new(firstBatch ? units : 0) { CapacityChanged = !firstBatch && units != 0 });
    }

    private void RecordDmFoundryOwnPayout(string site, int owner, decimal exactFee)
    {
        if (_dmFoundryOwnSettlementMonth != GameMonth || Kernel.InFlight != GameMonth ||
            !_dmFoundryOwnSettlements.TryGetValue(site, out var settlement) ||
            !settlement.Operators.TryGetValue(owner, out var observed)) return;
        observed.ReceivedOperatorShare += exactFee;
    }

    private FoundryOperatorEvidenceRow[] ReadDmFoundryOwnSettlements(int observedMonth)
    {
        if (observedMonth != _dmFoundryOwnSettlementMonth || observedMonth != GameMonth || Kernel.InFlight != observedMonth)
            return [];
        return _dmFoundryOwnSettlements.Where(site => !site.Value.CapacityChanged && site.Value.EffectiveSiteUnits > 0)
            .SelectMany(site => site.Value.Operators.Where(owner => !owner.Value.CapacityChanged)
                .Select(owner => new FoundryOperatorEvidenceRow(owner.Key, site.Key, owner.Value.OwnEffectiveUnits,
                    site.Value.EffectiveSiteUnits, owner.Value.ReceivedOperatorShare)))
            .OrderBy(row => row.OperatorCompanyId).ThenBy(row => row.Site, StringComparer.Ordinal).ToArray();
    }

    private void ClearDmFoundryOwnSettlements(int observedMonth)
    {
        if (_dmFoundryOwnSettlementMonth != observedMonth) return;
        _dmFoundryOwnSettlements.Clear();
        _dmFoundryOwnSettlementMonth = -1;
    }
}
