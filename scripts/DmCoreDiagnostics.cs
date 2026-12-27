#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private bool DmRetailDiagnosticsEnabled => SteamManager.QaIsolationActive &&
        System.Environment.GetEnvironmentVariable("DM_RETAIL_DIAGNOSTICS") == "1";

    private void RecordDmRetailDiagnostics(DmCoreMonth active, string phase)
    {
        if (!DmRetailDiagnosticsEnabled || Industry.HouseholdBook is not { } book || book.Month != active.Month) return;
        var retail = active.Retail;
        bool frozen = phase == "frozen";
        bool closing = phase == "close";
        var kinds = frozen && retail != null ? Enum.GetValues<DmExposureProductKind>() : Array.Empty<DmExposureProductKind>();
        var totals = new Dictionary<DmExposureProductKind, RetailFreezeTotals>(kinds.Length);
        // Only aggregate counts and amounts leave the in-memory ledgers, after the month commits.
        string message = FormattableString.Invariant($"DM_RETAIL_DIAGNOSTICS month={active.Month} phase={phase}");
        if (retail != null)
        {
            int onSale = 0, household = 0;
            decimal outstanding = 0;
            foreach (var quote in retail.Offers.Values)
            {
                if (quote.OnSale) onSale++;
                if (quote.HouseholdRetail) household++;
                if (!frozen) continue;
                var total = totals.GetValueOrDefault(quote.Kind);
                total.Quotes++;
                if (!quote.OnSale) total.NotOnSale++;
                if (!quote.HouseholdRetail) total.NonHousehold++;
                if (quote.OnSale && quote.HouseholdRetail)
                {
                    total.MinSalePrice = total.SaleQuotes == 0 ? quote.UnitMinor : Math.Min(total.MinSalePrice, quote.UnitMinor);
                    total.SaleQuotes++;
                }
                totals[quote.Kind] = total;
            }
            foreach (var offers in retail.Intents.Values)
            foreach (var intent in offers)
            {
                outstanding += intent.Remaining;
                if (!frozen) continue;
                var total = totals.GetValueOrDefault(intent.Offer.Kind);
                total.Selected += intent.Remaining;
                totals[intent.Offer.Kind] = total;
            }
            message += FormattableString.Invariant($" quotes={retail.Offers.Count} onSale={onSale} householdQuotes={household} managed={retail.Managed.Count} outstandingIntents={outstanding}");
        }
        else message += " quotes=unknown onSale=unknown householdQuotes=unknown managed=unknown outstandingIntents=unknown";
        if (closing)
        {
            int receipts = 0;
            decimal delivered = 0;
            foreach (var receipt in DynamicMarket.Retail.Receipts.Values)
            {
                if (receipt.Month != active.Month || receipt.Source == "legacy-paid") continue;
                receipts++;
                delivered += receipt.Units;
            }
            message += FormattableString.Invariant($" receipts={receipts} delivered={delivered}");
        }
        foreach (HouseholdUse use in Enum.GetValues<HouseholdUse>())
        {
            decimal available = book.Regions.Values.Sum(wallet => (decimal)wallet.Available(use));
            message += FormattableString.Invariant($" {use}AvailableMinor={available}");
        }
        PublishAfterMonth(() => GD.Print(message));
        foreach (var kind in kinds)
        {
            var total = totals.GetValueOrDefault(kind);
            string minPrice = total.SaleQuotes == 0 ? "unknown" : FormattableString.Invariant($"{total.MinSalePrice}");
            // These flags describe frozen offers. The live checkout has separate gates.
            var line = FormattableString.Invariant($"DM_RETAIL_DIAGNOSTICS month={active.Month} phase=frozen kind={kind} quotes={total.Quotes} saleQuotes={total.SaleQuotes} notOnSale={total.NotOnSale} nonHousehold={total.NonHousehold} minSaleUnitMinor={minPrice} selectedIntents={total.Selected} selectionBlocks=unknown checkoutBlocks=unknown");
            PublishAfterMonth(() => GD.Print(line));
        }
    }

    private struct RetailFreezeTotals
    {
        internal int Quotes, SaleQuotes, NotOnSale, NonHousehold;
        internal long MinSalePrice;
        internal decimal Selected;
    }
}
#endif
