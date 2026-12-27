using System;
using System.Linq;

public partial class GameManager
{
    private sealed record DmDesktopOpportunity(CompetitorGenerationQuote Generation, int Lead,
        double Upfront, double BatchContribution, double CashNeeded, string Region, int Units);

    private DmDesktopOpportunity ReadDmDesktopOpportunity(IndustryRivalFirm firm, double wallet)
    {
        if (OpenDmFirmCapacity == null || KernelPhase != IndustryKernelPhase.Rivals || firm == null ||
            firm.Manufacturing?.Models.Find(model => model.Id == firm.ModelQuarter + 1) is not { Blueprint.Workstation: true }) return null;
        DmDesktopOpportunity Reject(string stage, object evidence = null)
        {
            ObserveDmFirmDesktop(firm, stage, evidence);
            return null;
        }

        int company = CompetitorCompanyId(firm.Name);
        if (!PopulationDeviceMaker(firm) || !IndustryDecisionRosterIncludes(firm.Name) || company <= 0 ||
            !PopulationProjectAllowed(firm, "generation", DmFirmHouseholdDesktopTarget) ||
            !ReadPopulationProjectPermissions(firm, company).Allows("generation", DmFirmHouseholdDesktopTarget) ||
            RivalStudio(firm.Name) is not { IsOperating: true } studio) return Reject("organization");
        if (firm.Manufacturing.Mask != null || HeatBook.PendingRivalResearch.ContainsKey(company)) return Reject("research-busy");
        if (!WorldTechnology.IsAvailable(DmFirmHouseholdDesktopTarget)) return Reject("business-technology");
        var prototype = RivalReferenceBlueprint(firm, WorldTechnology.IsAvailable, businessDesktop: true) with { Price = firm.Price };
        if (!OfficeComputerCatalog.Data.Valid(prototype.OfficeBuild, WorldTechnology.IsAvailable)) return Reject("business-parts");
        if (!GeneralPurposeBoard(prototype)) return Reject("bus-kernel-profile", new { prototype.BusTier, prototype.Kernel, prototype.Plugins });
        bool first = !WorldTechnology.IsAvailable(DmFirmDesktopFormTech);
        if (first) prototype = prototype with { Asic = true };
        string missing = MissingDmDesktopTechnology(prototype);
        if (missing != null) return Reject("missing-technology", new { Technology = missing, First = first });
        var design = QualifyGeneralPurposeRivalModel(firm, prototype);
        if (design == null) return Reject("mask-or-wafer");
        var generation = QuoteCompetitorMask(firm, design);
        if (generation.Design == null || generation.Nre <= 0 || first && generation.Reused ||
            !RivalCatalogMaskReady(firm, generation.Design, desktopDesignTrial: first)) return Reject("catalog-mask");

        var board = generation.Design;
        var quote = RivalBoardQuote(firm, board);
        double checkout = quote.Retail;
        if (quote.ThermalBlocked || quote.VolumeBlocked || !double.IsFinite(checkout + quote.FoundryInvoice) ||
            checkout < .01 || checkout > int.MaxValue || quote.FoundryInvoice <= 0 || quote.Envelope.Price <= 0) return Reject("manufacturing-quote");
        long ticket = EcoGameSales.Cents(1, checkout);
        if (ticket <= 0) return Reject("checkout-price");
        int capacity = ReadCompetitorProductionCapacity(firm, studio);
        int maskLead = generation.LeadMonths + 1;
        string hub = F21RivalFactoryRegion(firm);
        var product = new IndustryHardwareProduct { Blueprint = board };
        double load = B08FoundryLoad(quote.Foundry);
        bool own = OwnRivalFab(firm);
        var supplier = own ? null : SpotFoundry(board, GameMonth, b08Load: load);
        int available = own ? B08LimitOwnedSilicon(RivalTechCompany(firm.Name), board, capacity, quote.Wafer) :
            supplier == null ? 0 : B08RemainingSpotUnits(supplier, GameMonth, FoundryProcess(board), load);
        if (available <= 0 || capacity <= 0) return Reject("supply-capacity", new { available, capacity, own });

        const string trialSku = "enterprise/desktop/trial";
        var listing = HardwareConsumerOffer(trialSku, board, quote, RivalBoardLimits(firm, board), 0, 0);
        if (UsesMarketGrowth) listing = listing with { Following = studio.Fans + firm.ShippedModels.Values.Sum(row => (double)row.Players) };
        var shelf = ReadRivalRetailShelf().Where(item => DmFirmHouseholdDesktop(item.Product.Blueprint) && item.ListFlagship).ToArray();
        var form = DistributionForm(IndustryDevice.Desktop);
        string reason = null;
        object evidence = null;
        void Block(string stage, object detail) { if (reason == null) { reason = stage; evidence = detail; } }
        DmDesktopOpportunity best = null;
        foreach (var (region, market) in Empire.Markets.OrderBy(row => row.Key, StringComparer.Ordinal)) {
            var safety = QuoteHardwareSafety(firm.Name, product, region, firm.Manufacturing.Models);
            if (!safety.Available && !safety.Approved) { Block("safety", new { region, safety.Reason, safety.Fee }); continue; }
            double access = EconomyHardware.MarketFactor(region, EconomyData.Default(hub), IndustryYear, checkout / quote.Envelope.Price);
            if (!(access > 0)) { Block("trade-access", new { region }); continue; }
            var offers = shelf.Where(item => QuoteHardwareSafety(item.Firm.Name, item.Product, region, item.Firm.Manufacturing.Models).Approved)
                .Select(item => item.Flagship).Append(listing with { Value = listing.Value + Math.Log(access) }).ToArray();
            var allocation = IndustryHardwareMarkets.Allocate(offers, IndustryYear, GameMonth, MarketPeriodAt(GameMonth),
                IsRegionalConsoleCrash(region, form), region);
            var share = allocation.Shares[trialSku];
            int perf = (int)(allocation.PerformancePool * IndustryCrisisDemandFactor);
            int experience = (int)(allocation.ExperiencePool * IndustryCrisisDemandFactor);
            double reach = RegionalHardwareNewBuyerReach(perf, experience);
            double opportunity = Math.Min(market.Available(form), (market.NewDemand(form) * reach * OnsiteDemandMultiplier(region, GameMonth - 1) +
                market.ReturningBuyers(form)));
            double mix = perf / Math.Max(1d, (double)perf + experience);
            int reachable = HardwareEntryEconomics.StressDemand(opportunity * (mix * share.Performance + (1 - mix) * share.Experience));
            long budget = HouseholdAvailableCents(region, GameMonth, HouseholdUse.Hardware);
            long affordable = 0;
            foreach (var group in DynamicMarket.Cohorts.Groups.Where(group => group.PurposeId == "household" && DmCohortGroupRegion(group) == region))
                foreach (var layer in group.Layers)
                    if (DmUnitCash.TryQuote(DmUnitCash.Available(layer, DmUnitCashUse.Hardware), layer.HardwareSavingsMinor, ticket, out _))
                        affordable = Math.Min(int.MaxValue, affordable + Math.Min(layer.Count, int.MaxValue));
            int units = (int)Math.Min(Math.Min(capacity, available), Math.Min(reachable, Math.Min(affordable, budget / ticket)));
            if (units <= 0) { Block("funded-reach", new { region, reachable, budget, ticket, affordable }); continue; }
            var landed = supplier == null ? default : QuoteHardwareEntryBatch(product, supplier, quote, hub, RivalOpeningSupply(firm), units);
            double production = RivalProductionInvoice(firm, board);
            if (production <= 0 || !double.IsFinite(production)) continue;
            double batchCost = Math.Max((double)(landed.Invoice + landed.Duty + landed.Freight), units * production);
            double net = checkout * units - (double)F21RetailTax(region, GameMonth, checkout * units);
            if (hub != region) batchCost += (double)F21FinishedDuty(region, hub, (decimal)net);
            double contribution = net - batchCost * (1 + WarrantyFailureRate(quote));
            int lead = Math.Max(maskLead + 1 + (own ? IndustryHardwareFactory.OwnLead : landed.ArrivalLead), safety.ReadyMonth - GameMonth);
            double startup = generation.Nre + (double)(safety.Fee + landed.PortFee);
            double working = batchCost + (double)landed.Vat;
            double runway = Math.Min(wallet, Math.Min(CompetitorInvestmentCash(studio), CompetitorCashAfterOperations(firm, studio, lead + 1)));
            var estimate = new { region, reachable, budget, ticket, affordable, units, contribution, startup, working, runway, lead, first };
            if (!double.IsFinite(contribution + runway + startup + working) || contribution <= 0 ||
                contribution < net * CompetitorConfig.Value.SafeMargin ||
                contribution * CompetitorConfig.Value.RecoveryMonths < startup) { Block("contribution", estimate); continue; }
            if (runway < startup + working) { Block("cash-runway", estimate); continue; }
            var option = new DmDesktopOpportunity(generation, lead, startup, contribution, startup + working, region, units);
            if (best == null || (option.BatchContribution * CompetitorConfig.Value.RecoveryMonths - option.Upfront) / option.Lead >
                (best.BatchContribution * CompetitorConfig.Value.RecoveryMonths - best.Upfront) / best.Lead) best = option;
        }
        return best ?? Reject(reason ?? "no-eligible-market", evidence);
    }

    private void ObserveDmFirmDesktop(IndustryRivalFirm firm, string stage, object evidence = null)
    {
#if DEBUG
        if (ObservingDmHardwareSupply && OpenDmFirmCapacity != null)
            ObserveDmFirmDesktopStage(firm, stage, evidence);
#endif
    }
}
