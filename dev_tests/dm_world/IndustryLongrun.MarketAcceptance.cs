#if DEBUG
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

public partial class IndustryLongrun
{
    private void EmitMarketAcceptance(int month, List<CompetitorPopulationEvent> populationEvents, HashSet<int> priorCompanies)
    {
        var companies = World.Population.Active;
        Emit(new { kind = "profile_market_acceptance", month,
            registeredAiCompanies = companies.Count(company => company.Id != 0),
            operatingAiStudios = Rivals.Studios.Count(studio => studio.IsOperating),
            newRegistryEntries = companies.Where(company => company.Id != 0 && !priorCompanies.Contains(company.Id))
                .Select(company => new { company.Id, company.Name, company.Founded }).ToArray(),
            populationEvents = populationEvents.Select(row => new { row.CompanyId, row.Name,
                eventMonth = row.Month, change = row.Change.ToString() }).ToArray() });

        // Capture one bounded witness set per month. Interval identities survive cohort splits.
        int remainingWitnessSlices = 128;
        foreach (var receipt in game.DynamicMarket.Retail.Receipts.Values)
        {
            if (receipt.Month != month || receipt.Units <= 0 || receipt.UnitMinor <= 0) continue;
            var positivePayers = receipt.Payers.Where(payer => payer.Household.Count > 0 &&
                (payer.OrdinaryMinorPerUnit > 0 || payer.SavingsMinorPerUnit > 0));
            var witnesses = positivePayers.Take(remainingWitnessSlices).Select(payer => new { payer.EconomyId,
                payer.CurrencyId, payer.Household.SourceId, payer.Household.Start, payer.Household.Count,
                payer.OrdinaryMinorPerUnit, payer.SavingsMinorPerUnit }).ToArray();
            remainingWitnessSlices -= witnesses.Length;
            Emit(new { kind = "profile_paid_receipt", month, receipt.Id, receipt.ProductId, receipt.CategoryId,
                receipt.HardwareId, receipt.Region, receipt.Source, receipt.RegionalPaymentId, receipt.QuoteFingerprint,
                receipt.Content, requiredDeviceId = receipt.UseProfile?.RequiredDeviceId,
                receipt.Units, receipt.UnitMinor, receipt.RefundedMinor, receipt.RevokedUnits,
                paidHouseholdUnits = positivePayers.Sum(payer => payer.Household.Count),
                payerWitnesses = witnesses, payerWitnessesComplete = positivePayers.Count() == witnesses.Length });
        }
        var hardware = game.HardwareDevelopment;
        var skuId = typeof(GameManager).GetMethod("RivalSkuId", BindingFlags.NonPublic | BindingFlags.Static);
        foreach (var firm in World.Rivals.Firms)
        {
            if (firm.Manufacturing is not { } factory) continue;
            var retail = factory.RecentRetail.LastOrDefault(row => row.Month == month);
            foreach (var sku in factory.Models.Where(product => product.Blueprint.Workstation))
            {
                var sale = retail?.Products.FirstOrDefault(row => row.Model == sku.Id);
                string offer = (string)skuId?.Invoke(null, [firm, sku]);
                bool paymentObserved = offer != null && hardware.InstitutionMonth == month;
                string paymentKey = offer == null ? null : "rival/" + offer;
                long? ordinary = paymentObserved ? hardware.InstitutionReceipts.GetValueOrDefault(paymentKey) : null;
                long? cut = paymentObserved ? hardware.InstitutionReceipts.GetValueOrDefault(paymentKey + "/cut") : null;
                Emit(new { kind = "profile_workstation_payment", month, firmKey = IndustryReplay.StudioKey(firm.Name),
                    sku = sku.Id, paymentKey, flagshipPaidMinor = ordinary, cutPaidMinor = cut,
                    orderedUnits = sale?.Orders, deliveredUnits = sale?.Units, cutDeliveredUnits = sale?.CutUnits,
                    paidDeliveredUnits = sale == null || !paymentObserved ? (int?)null :
                        (ordinary > 0 ? sale.Units - sale.CutUnits : 0) + (cut > 0 ? sale.CutUnits : 0) });
            }
        }
        Emit(new { kind = "profile_market_acceptance_end", month });
    }
}
#endif
