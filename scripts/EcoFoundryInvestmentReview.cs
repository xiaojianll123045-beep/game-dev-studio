using System;
using System.Linq;

public partial class GameManager
{
    private bool EcoFoundryInvestmentPaysBack(EcoFoundryProposal proposal, int addedEffectiveUnits,
        decimal lineCost, decimal movingCost, decimal constructionOperatingCost,
        decimal monthlyIncrementalOperatingCost)
    {
        if (proposal.ObservedMonth != GameMonth - 1 || addedEffectiveUnits <= 0) {
            NoteEcoFoundryRejection("invalid_estimate_period_or_capacity");
            return false;
        }
        var revenue = ReadPriorDmFoundryPaidRevenue(GameMonth, proposal.Site);
        int operatingMonths = EcoFoundryInvestmentEstimate.MaximumOperatingMonths;
        int ownedCapacity = 0;
        if (proposal.Owner > 0) {
            var company = PopulationById(proposal.Owner);
            if (company == null) {
                NoteEcoFoundryRejection("incumbent_missing");
                return false;
            }
            var settlement = ReadPriorDmFoundryOperatorEvidence(GameMonth, proposal.Site, company);
            if (settlement is { } own) {
                if (own.OwnEffectiveUnits < 0 || own.OwnEffectiveUnits > own.EffectiveSiteUnits) {
                    NoteEcoFoundryRejection("invalid_own_capacity");
                    return false;
                }
                if (revenue == null) {
                    if (own.OwnEffectiveUnits == 0) {
                        NoteEcoFoundryRejection("no_public_revenue_or_own_capacity");
                        return false;
                    }
                    var ownScenario = new EcoFoundryOwnSettlementScenario(own.EffectiveSiteUnits,
                        own.OwnEffectiveUnits, addedEffectiveUnits, own.ReceivedOperatorShare,
                        lineCost, movingCost, constructionOperatingCost, monthlyIncrementalOperatingCost, operatingMonths);
                    bool paysBack = EcoFoundryInvestmentEstimate.CalculateFromOwnSettlements(ownScenario).PaysBack;
                    if (!paysBack) NoteEcoFoundryRejection("own_payback_shortfall");
                    return paysBack;
                }
                if (own.EffectiveSiteUnits != revenue.EffectiveSiteUnits) {
                    NoteEcoFoundryRejection("site_capacity_mismatch");
                    return false;
                }
                ownedCapacity = own.OwnEffectiveUnits;
            } else if (!CanProveNoPriorEcoFoundryCapacity(company, proposal.ObservedMonth)) {
                NoteEcoFoundryRejection("own_observation_missing");
                return false;
            }
        }

        if (revenue == null || revenue.EffectiveSiteUnits <= 0) {
            NoteEcoFoundryRejection("public_revenue_unavailable");
            return false;
        }
        // Inquiry pressure selects a site. The public cash-flow scenario uses only settled revenue.
        var scenario = new EcoFoundryInvestmentScenario(revenue.EffectiveSiteUnits, ownedCapacity,
            addedEffectiveUnits, revenue.SupplierInvoiceLower, MonthlyIncrementalSpotInvoices: 0m,
            lineCost, movingCost, constructionOperatingCost, monthlyIncrementalOperatingCost, operatingMonths);
        bool publicPaysBack = EcoFoundryInvestmentEstimate.Calculate(scenario).PaysBack;
        if (!publicPaysBack) NoteEcoFoundryRejection("public_payback_shortfall");
        return publicPaysBack;
    }

    private bool CanProveNoPriorEcoFoundryCapacity(CompetitorLegalCompany company, int observedMonth)
    {
        if (company.Founded > observedMonth) return true;
        if (company.CashBook is not { Origin: "incorporation" or "founding-trade" } book ||
            book.Month > Math.Max(0, company.Founded)) return false;

        // An expired line can have been removed already. Require evidence from the full company ledger.
        return !HardwareDevelopment.EcoFoundries.Any(line => line?.Owner == company.Id && line.Ready <= observedMonth) &&
            !book.Vouchers.Any(voucher => voucher.Month <= observedMonth &&
                (voucher.Kind is StudioCashKind.Investment or StudioCashKind.Contract) &&
                voucher.Source.StartsWith("eco-foundry/", StringComparison.Ordinal));
    }
}
