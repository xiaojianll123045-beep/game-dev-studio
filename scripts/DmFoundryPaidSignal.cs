using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed record DmFoundryPaidSpotSample(string Site, decimal SupplierInvoice, int DistinctBuyers,
        int PaidBatches, int EffectiveSiteUnits);

    private sealed class DmFoundryPaidSpotTotal
    {
        internal decimal SupplierInvoice;
        internal int PaidBatches;
        internal int EffectiveSiteUnits;
        internal readonly HashSet<int> Buyers = new();
    }

    // Transaction-local input to the anonymous month close. Buyer IDs never enter the published sample.
    private int _dmFoundryPaidSpotMonth = -1;
    private readonly Dictionary<string, DmFoundryPaidSpotTotal> _dmFoundryPaidSpot = new(StringComparer.Ordinal);

    private void RecordDmFoundryPaidSpot(int month, RegionalFoundry supplier, decimal invoice, AIStudio payer)
    {
        if (month <= 0 || month != GameMonth || Kernel.InFlight != month || invoice <= 0 || supplier.MonthlyUnits <= 0) return;
        // A null payer here means the player payment branch succeeded. Resolve competitors without registering them.
        int buyer = payer == null ? 0 : Industry.CompanyRegister.Find(IndustryReplay.StudioKey(payer.Name));
        if (buyer < 0) return;

        if (_dmFoundryPaidSpotMonth != month) {
            _dmFoundryPaidSpot.Clear();
            _dmFoundryPaidSpotMonth = month;
        }
        if (!_dmFoundryPaidSpot.TryGetValue(supplier.Id, out var total)) {
            total = new() { EffectiveSiteUnits = supplier.MonthlyUnits };
            _dmFoundryPaidSpot.Add(supplier.Id, total);
        }
        // A single monthly rate cannot use conflicting capacity denominators.
        if (total.EffectiveSiteUnits != supplier.MonthlyUnits) total.EffectiveSiteUnits = 0;
        total.SupplierInvoice += invoice;
        total.PaidBatches++;
        total.Buyers.Add(buyer);
    }

    private DmFoundryPaidSpotSample[] ReadDmFoundryPaidSpot(int observedMonth) =>
        observedMonth != _dmFoundryPaidSpotMonth || observedMonth != GameMonth || Kernel.InFlight != observedMonth ? [] :
        _dmFoundryPaidSpot.OrderBy(row => row.Key, StringComparer.Ordinal).Select(row =>
            new DmFoundryPaidSpotSample(row.Key, row.Value.SupplierInvoice, row.Value.Buyers.Count,
                row.Value.PaidBatches, row.Value.EffectiveSiteUnits)).ToArray();
}
