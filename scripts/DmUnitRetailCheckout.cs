using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record DmRetailCheckoutSlice(DmRetailIntent Intent, DmCohortLayer Layer, long Units, DmUnitCashPayment Payment);

internal sealed record DmRetailHardwareCheckout(string PaymentId, int Units, long UnitMinor, long SavingsMinor,
    List<DmRetailCheckoutSlice> Slices);

public partial class GameManager
{
    // Current retail catalogs quote the domestic market cent. A foreign-currency household
    // needs a frozen conversion quote before any of its balances can fund this route.
    private const string DmRetailCurrency = "legacy-market-cent";

    private static DmUnitCashUse DmRetailCashUse(DmRetailOffer offer) => offer.Kind switch
    {
        DmExposureProductKind.Content => DmUnitCashUse.Games,
        DmExposureProductKind.Hardware => DmUnitCashUse.Hardware,
        DmExposureProductKind.Renewal or DmExposureProductKind.Service => DmUnitCashUse.Services,
        DmExposureProductKind.Software when offer.TermMonths > 0 => DmUnitCashUse.Services,
        _ => DmUnitCashUse.Software
    };

    private static bool TryDmRetailPayment(DmCohortLayer layer, DmRetailOffer offer, out DmUnitCashPayment payment) =>
        DmCohortService.TryQuoteActionPayment(layer, new(offer.UnitMinor, 0,
            UseHardwareSavings: offer.Kind == DmExposureProductKind.Hardware, CashUse: DmRetailCashUse(offer)), out payment);

    private IEnumerable<DmRetailCheckoutSlice> DmRetailCheckoutSlices(DmCoreMonth active, string region, string product,
        long ticket, string platform = null, string system = null, int major = 0, string hardware = null, string offerKey = null)
    {
        if (!active.Retail.Intents.TryGetValue((region, product), out var intents)) yield break;
        var live = intents.Where(intent => intent.Remaining > 0 && intent.Buyer.Layer != null &&
                (offerKey == null || offerKey == intent.Offer.Key) &&
                DmRetailRoute(intent.Offer, ticket, platform, system, major, hardware))
            .Select(intent => (Intent: intent, Slot: DmCountryUnits.Households(intent.Buyer.Layer)[0]))
            .OrderBy(row => row.Slot.SourceId, DmRetailOrdinal).ThenBy(row => row.Slot.Start);
        var seen = new HashSet<DmCohortLayer>();
        foreach (var (intent, _) in live)
        {
            var layer = intent.Buyer.Layer;
            if (intent.Buyer.Group.CurrencyId != DmRetailCurrency ||
                !intent.Buyer.Group.Layers.Contains(layer) ||
                !DmRetailEligibility(layer, intent.Offer, active.Month).Eligible ||
                !TryDmRetailPayment(layer, intent.Offer, out var payment)) continue;
            if (!seen.Add(layer)) throw new InvalidOperationException("Retail intents overlap the same payer slots");
            yield return new(intent, layer, Math.Min(intent.Remaining, layer.Count), payment);
        }
    }
}
