using System;
using System.Collections.Generic;
using System.Linq;

public sealed record IndustryHardwarePreload(string SystemId, int MajorVersion, string HardwareTargetId, OsDistributionChannel Channel);

public partial class GameManager
{
    internal IndustryHardwareDevelopmentState HardwareDevelopment => Hardware.Development;

    internal IndustryChipProject StartHardwareChip(IndustryChipSpec spec)
    {
        if (AcquisitionBusinessBlockReason(EmpireKind.Hardware) != null || spec?.OwnerId != PlayerTechCompany || PreviewHardwareChipProject(spec).Reason != null) return null;
        var project = StartCompanyHardwareChip(spec);
        if (project != null) RegisterPlayerFundingProject(project.Id, SubsidizedProjectKind.Chip, (decimal)project.DesignPersonYears * 12m);
        return project;
    }

    // A combined project links an unpublished in-house chip. The two workstreams can advance independently.
    internal F15SystemStartPreview PreviewHardwareSystem(string id, string name, IndustryHardwareBlueprint board, int firstBatch)
    {
        if (!HasIndustryCampaign || !HardwareWorkshopReady || ModDecisionReadOnly || _gameOver || board == null || !Enum.IsDefined(board.Form) ||
            string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || name.Trim().Length > 60 || firstBatch < 0 ||
            HardwareDevelopment.Systems.Any(p => p.Id == id)) return new(F15ChipIssue.Invalid, null, null, 0, 0);
        var source = board.ChipId == null ? null : PreviewChipSource(PlayerTechCompany, board, board.ChipId, firstBatch);
        return new(source?.Issue ?? F15ChipIssue.None, source?.Board ?? board with { }, source,
            IndustryHardwareDevelopmentState.SystemDesignPersonYears(board.Form), (source?.UnitPrice ?? 0) * firstBatch);
    }

    internal IndustrySystemDesignProject StartHardwareSystem(string id, string name, IndustryHardwareBlueprint board, int firstBatch)
    {
        if (AcquisitionBusinessBlockReason(EmpireKind.Hardware) != null) return null;
        var preview = PreviewHardwareSystem(id, name, board, firstBatch);
        if (preview.Issue != F15ChipIssue.None) return null;
        var project = new IndustrySystemDesignProject { Id = id, OwnerId = PlayerTechCompany, Name = name.Trim(), Blueprint = preview.Board, FirstBatch = firstBatch };
        HardwareDevelopment.Systems.Add(project);
        return project;
    }

    internal bool TryPublishHardwareSystem(IndustrySystemDesignProject project)
    {
        if (!HardwareDevelopment.Systems.Contains(project) || project.OwnerId != PlayerTechCompany || project.ProductId.HasValue ||
            project.RemainingPersonYears > 0 || !CommissionHardware(project.Blueprint, project.Name)) return false;
        var product = Hardware.Products[^1];
        project.ProductId = product.Id;
        F19CompleteResearch(BoardCrewId(project), project.Name, industryAchievement: true);
        product.StockTarget = project.FirstBatch;
        return true;
    }

    internal bool TryPlayerHardwareTapeout(IndustryChipProject project)
    {
        var bench = DefaultChipBench();
        return TryRunPlayerChipTapeout(project, bench.Rounds > 0 ? bench.Campus : null, bench.Rounds, bench.Staff);
    }

    internal void AdvanceHardwareTapeouts()
    {
        if (!HasIndustryCampaign) return;
        foreach (var project in HardwareDevelopment.Chips)
        {
            var studio = project.Spec.OwnerId == PlayerTechCompany ? null : HardwareCompanyStudio(project.Spec.OwnerId);
            F21AdvanceChipTapeout(project, studio);
        }
    }

    private void F21AdvanceChipTapeout(IndustryChipProject project, AIStudio studio)
    {
        if (project.TapeoutDueMonth is not int due || due > GameMonth) return;
        project.AdvanceTapeout(GameMonth);
        if (project.Spec.OwnerId != TechParty(studio)) return;
        if (!project.PublishedMonth.HasValue) F21DevelopmentBook(studio)?.MarkAbandoned("chip/" + project.Id);
        else if (studio == null) F19CompleteResearch(ChipCrewId(project), project.Spec.Name, industryAchievement: true);
    }

    private static string PlayerAssemblyOrder(IndustryHardwareProduct model) => "assembly/player/" + model.Id + "/" + model.Blueprint.ChipId + (model.Blueprint.B08CutChip ? "/cut" : "");
    private static string RivalAssemblyOrder(IndustryRivalFirm firm, IndustryHardwareProduct model) =>
        "assembly/" + RivalTechCompany(firm.Name) + "/" + model.Id + "/" + model.Blueprint.ChipId + (model.Blueprint.B08CutChip ? "/cut" : "");

    private bool HardwareComponentsAvailable(IndustryHardwareBlueprint board, string owner)
    {
        if (board.ChipId != null && (PublishedChip(board.ChipId) is not { } chip ||
            NormalizeChipBoard(board) != board || board.B08CutChip && !chip.Spec.Binning ||
            !CanSupplyChip(chip, owner, HomeRegion, !board.B08CutChip && HasChipAgreement(chip, owner)) || !ChipFitsForm(chip.Spec.Kind, board.Form))) return false;
        var preload = board.Preload;
        return preload == null || OsBuyerChannels(MarketBuyer.Manufacturer).Contains(preload.Channel) &&
            CanDistributeOs(preload.SystemId, preload.MajorVersion, preload.HardwareTargetId, owner, preload.Channel,
                new(HomeRegion, MarketForm(board.Form).ToString(), "system"), board);
    }

    private (int Tier, int Month) CurrentFoundryProcess()
    {
        for (int tier = 8; tier > 1; tier--) {
            string id = ProcessTechId((int)HardwareEngineeringBalance.NodeValue("nodeNm", tier));
            if (WorldTechnology.IsAvailable(id)) return (tier, WorldTechnology.FirstEvidence(id)?.Month ?? 0);
        }
        return (1, 0);
    }

    private IndustryHardwareQuote ApplyNodeCostCatchUp(IndustryHardwareQuote quote, IndustryHardwareBlueprint board)
    {
        var (frontier, introduced) = CurrentFoundryProcess();
        if (board.Process != frontier - 1 || board.ChipId != null) return quote;
        var newer = board with { Process = frontier, IntermediateMaskIndex = null };
        var reference = HardwareEngineeringPhysics.Evaluate(newer, 0, false, false, 1, 1, 0);
        var prior = HardwareEngineeringPhysics.Evaluate(board, 0, false, false, 1, 1, 0);
        if (reference.GoodPerWafer <= 0 || prior.GoodPerWafer <= 0 || prior.Packaged <= reference.Packaged) return quote;
        double factor = IndustryHardwareDevelopmentState.PreviousNodeCost(prior.Packaged, reference.Packaged, GameMonth - introduced) / prior.Packaged;
        double Adjust(double cost) => quote.Extras + (cost - quote.Extras) * factor;
        return quote with { UnitBom = Adjust(quote.UnitBom), OutsourcedBom = Adjust(quote.OutsourcedBom),
            FabInvoice = Adjust(quote.FabInvoice), FoundryInvoice = Adjust(quote.FoundryInvoice) };
    }

    private IndustryHardwareQuote ApplyPurchasedChipQuote(IndustryHardwareQuote quote, IndustryHardwareBlueprint board, string buyer)
    {
        if (board.ChipId == null) return quote;
        var chip = HardwareDevelopment.Chips.Find(c => c.Id == board.ChipId);
        double component = chip == null ? Math.Max(0, quote.UnitBom - quote.Extras) :
            board.B08CutChip ? B08CutChipPrice(chip, buyer, true) : ChipExpectedUnitCost(chip, buyer);
        double performance = board.B08CutChip ? HardwareEngineeringBalance.Get("cutPerformanceFactor") : 1;
        // The supplier was paid when the chip entered the assembly buffer. Assembly only pays the other materials.
        return quote with { FabInvoice = quote.Extras, FoundryInvoice = quote.Extras, Nre = 0,
            RawPerformance = quote.RawPerformance * performance, Performance = quote.Performance * performance,
            UnitBom = quote.Extras + component, OutsourcedBom = quote.Extras + component };
    }

    private void QueueAssemblyComponents(IndustryHardwareProduct model, string id, string owner, int demand)
    {
        if (PublishedChip(model.Blueprint.ChipId) is not { } chip || model.Retired || model.Runout) return;
        var board = model.Blueprint;
        int allocated = HardwareDevelopment.AllocatedChips.GetValueOrDefault(id);
        long pipeline = model.InTransit.Sum(lot => (long)lot.Units);
        int request = (int)Math.Clamp((long)demand + model.StockTarget - model.Inventory - pipeline - allocated, 0, int.MaxValue);
        if (request == 0) return;
        var priority = board.Slim ? IndustryChipAllocationPriority.Slim : IndustryChipAllocationPriority.Flagship;
        int delivery = GameMonth + 1;
        if (board.B08CutChip) {
            var cut = B08PreviewCutChipTrade(chip, owner, request, delivery);
            if (cut.Available) HardwareDevelopment.PlaceOrder(new(id, owner, chip.Id, cut.Units, priority, 0, 0, cut.UnitPrice, delivery)
                { B08CutChip = true });
            return;
        }
        var offer = PreviewChipTrade(chip, owner, request, delivery);
        if (!offer.Available) return;
        if (offer.ContractUnits == 0 && owner != PlayerTechCompany && owner != chip.Spec.OwnerId &&
            chip.OperatingPolicy.SellExternally && request > 0 && HardwareDevelopment.ChipSales.Any(s => s.ChipId == chip.Id && s.BuyerId == owner)) {
            int size = Math.Min(request, ChipProductionAvailability(chip, delivery));
            var deal = PreviewChipSupplyAgreement(chip, owner, size, FoundryMarketRules.Config.Value.MinMonths);
            if (AcceptChipSupplyAgreement(deal)) offer = PreviewChipTrade(chip, owner, request, delivery);
        }
        if (offer.ContractUnits > 0) {
            HardwareDevelopment.PlaceOrder(new(id + "/contract", owner, chip.Id, offer.Units, IndustryChipAllocationPriority.Contract,
                offer.ContractUnits, 0, offer.UnitPrice, delivery) { AllocationId = id });
            request -= offer.Units;
            if (request <= 0) return;
            offer = PreviewChipTrade(chip, owner, request, delivery);
        }
        if (offer.Available) HardwareDevelopment.PlaceOrder(new(id, owner, chip.Id, offer.Units, priority, 0, 0, offer.UnitPrice, delivery));
    }
    private double TakeAssemblyChips(IndustryHardwareProduct model, string order, int units)
    {
        if (model.Blueprint.ChipId == null || units == 0) return 0;
        return HardwareDevelopment.ConsumeAllocation(order, units, LegacyAssemblyChipCost(model));
    }

    private double LegacyAssemblyChipCost(IndustryHardwareProduct model) => PublishedChip(model.Blueprint.ChipId) is { } chip
        ? B08AssemblyChipCost(chip, model, Hardware.Products.Contains(model) ? PlayerTechCompany : B08AssemblyOwner(model)) : 0;

    private IndustryChipProject PublishedChip(string id) => HardwareDevelopment.Chips.Find(p => p.Id == id && p.PublishedMonth <= GameMonth);
    private AIStudio HardwareCompanyStudio(string owner) => _competitor?.OperatingStudios.FirstOrDefault(s => RivalTechCompany(s.Name) == owner);

    private static PressureProduct ChipPressureProduct(IndustryChipProject chip) => new(chip.Spec.OwnerId, PressureProductKind.Hardware, chip.Id);
    private PressureEffects ChipPressureRights(IndustryChipProject chip, string buyer, string region) => B09LicenseEffects(
        ChipPressureProduct(chip), buyer, GameMonth, new(region, chip.Spec.Kind.ToString(), "chip"));
    private bool CanSupplyChip(IndustryChipProject chip, string buyer, string region, bool contract = false)
    {
        var rights = ChipPressureRights(chip, buyer, region);
        return (chip.MaySupply(buyer, rights.CanLicense, contract) || rights.MandatoryAccess) &&
            (rights.MandatoryAccess || !F24ExclusiveAlternative(ChipPressureProduct(chip), buyer, new(region, chip.Spec.Kind.ToString(), "chip"), GameMonth, buyer));
    }

    private bool PayChipBuyer(string owner, double cost, string title)
    {
        if (cost == 0) return true;
        if (owner == PlayerTechCompany) return HardwareSpend(cost, "production", title);
        return HardwareCompanyStudio(owner) is { } studio && PayFactory(studio, cost);
    }

    private double? SettleChipSale(IndustryChipProject chip, IndustryChipOrder order, double cost)
    {
        var owner = chip.Spec.OwnerId;
        if (order.BuyerId == owner) return 0;
        string region = ChipBuyerRegion(order.BuyerId);
        var market = new PressureMarketKey(region, chip.Spec.Kind.ToString(), "chip");
        var effects = ChipPressureRights(chip, order.BuyerId, region);
        cost *= 1 + effects.ExtraRoyaltyPoints / 100d;
        if (!double.IsFinite(cost) || cost < 0 || cost >= (double)decimal.MaxValue) return null;
        decimal royalty = (decimal)cost;
        var account = F24Account(effects, market, GameMonth, royalty);
        cost = (double)F24ContractInvoice(account, GameMonth, royalty);
        var vendor = HardwareCompanyStudio(owner);
        if (cost > 0 && (owner != PlayerTechCompany && vendor == null || !PayChipBuyer(order.BuyerId, cost, chip.Spec.Name))) return null;
        F24RecordLicenseInvoice(account, GameMonth, royalty);
        BookPressureRevenue(owner, market, cost);
        if (cost > 0) {
            if (owner == PlayerTechCompany) HardwareEarn(cost, "hardware", chip.Spec.Name);
            else ReceiveStudioRevenue(vendor, (float)cost, StudioCashKind.Hardware, "chip/" + chip.Id);
            RecordF22ProductReceipt(vendor == null ? 0 : CompetitorCompanyId(vendor.Name), chip.Id, cost, license: false);
        }
        return cost;
    }

    // Uses the same paid lots, transport leads and physical wafer model as the hardware factory.
    private void BuildChipSupply(IndustryChipProject chip, int requested, IndustryChipAllocationPriority phase, int[] bids, bool onlyReservation = false)
    {
        var spec = chip.Spec;
        var stock = chip.Stock;
        var board = stock.Blueprint;
        var quote = ChipProductionQuote(chip, stock);
        var policy = chip.OperatingPolicy;
        if (phase == IndustryChipAllocationPriority.Contract && policy.Manufacturing != IndustryChipManufacturing.OwnOnly) {
            double startsBefore = stock.InTransit.Sum(lot => lot.LearningWafers);
            int booked = FillFoundryCommitments(stock, GameMonth, requested, quote.Foundry, chip).Units;
            if (booked > 0) RecordChipWaferStarts(chip, stock.InTransit.Sum(lot => lot.LearningWafers) - startsBefore, false);
            requested -= booked;
        }
        if (requested <= 0 || onlyReservation) return;
        if (phase != IndustryChipAllocationPriority.Spot) {
            if (!ChipManufacturingRoute(spec, true, policy.Manufacturing) || quote.Wafer.GoodPerWafer <= 0) return;
            int capacity = (int)Math.Clamp(Math.Floor(ChipFabWafersAvailable(spec) * quote.Wafer.GoodPerWafer), 0, int.MaxValue);
            double unit = quote.FabInvoice - quote.Extras;
            int units = B08FundChipLot(chip, Math.Min(requested, capacity), unit, quote.Wafer, out double paid, out double perDieRoyalty);
            if (units == 0) return;
            RecordChipFabWafers(spec, units, quote.Wafer);
            RecordChipWaferStarts(chip, IndustryHardwareFactory.WaferStarts(units, quote.Wafer), true);
            var firm = MarketRivals.Firms.Find(f => RivalTechCompany(f.Name) == spec.OwnerId);
            string origin = firm == null ? EngineeringFabRegion : F21RivalFactoryRegion(firm);
            IndustryHardwareFactory.QueuePaidLot(stock, GameMonth, IndustryHardwareFactory.OwnLead, units, paid / units, true, quote.Wafer, origin: origin,
                b08PerDieRoyalty: perDieRoyalty);
            return;
        }
        if (policy.Manufacturing == IndustryChipManufacturing.OwnOnly) return;
        var studio = spec.OwnerId == PlayerTechCompany ? null : HardwareCompanyStudio(spec.OwnerId);
        if (spec.OwnerId != PlayerTechCompany && studio == null) return;
        int bid = (int)board.Bid;
        int delay = FoundryPdkDelay(studio);
        string destination = studio == null ? HomeRegion : BankArea(studio.Name).ToString();
        QueueFoundrySpot(spec.OwnerId, CapacityKey(chip), stock, delay, CapacityRank(CapacityKey(chip)),
            f => requested > 0 && ChipFoundryEligible(spec, f) && bids[bid] > 0 && quote.Foundry.GoodPerWafer > 0, foundry => {
                if (foundry == null) return;
                int starts = BuyFoundrySpot(stock, foundry, Math.Min(requested, bids[bid]),
                    (decimal)((quote.FoundryInvoice - quote.Extras) * foundry.PriceFactor),
                    delay, quote.Foundry, studio, destination, $"chip/spot/{chip.Id}", false, chip: chip).Units;
                if (starts <= 0) return;
                RecordChipWaferStarts(chip, IndustryHardwareFactory.WaferStarts(starts, quote.Foundry), false);
                bids[bid] -= starts;
                requested -= starts;
            }, B08FoundryLoad(quote.Foundry), 1 + SiliconCutRatio(stock, quote.Foundry));
    }

    private void RecordFoundryReduction(IndustryHardwareProduct product, string supplier, int lost, string chipId = null)
    {
        if (lost > 0) HardwareDevelopment.FoundryReductions.Add(new(GameMonth, product.Id, supplier, lost) { ChipId = chipId });
    }

    private void ReceiveChipSupply()
    {
        if (HardwareDevelopment.LastSupplyMonth >= GameMonth) return;
        foreach (var chip in HardwareDevelopment.Chips.Where(p => p.PublishedMonth <= GameMonth)) {
            chip.Stock ??= NewChipStock(chip.Spec);
            chip.Stock.Blueprint.Bid = chip.OperatingPolicy.FoundryBid;
            chip.SupplyTerms ??= ReadChipSupplyTerms(chip);
            IndustryHardwareFactory.Receive(chip.Stock, GameMonth);
        }
        var due = HardwareDevelopment.PrioritizedOrders(GameMonth);
        int firstSale = HardwareDevelopment.ChipSales.Count;
        HardwareDevelopment.CloseSupply(GameMonth, (chip, order) => CanSupplyChip(chip, order.BuyerId, ChipBuyerRegion(order.BuyerId), order.ContractUnits > 0),
            SettleChipSale, ObserveF24ChipDelivery, (chip, order) => ChipPressureRights(chip, order.BuyerId, ChipBuyerRegion(order.BuyerId)).MandatoryAccess &&
                CanSupplyChip(chip, order.BuyerId, ChipBuyerRegion(order.BuyerId)));
        B08CloseChipDeliveryClaims(due, firstSale);
        HardwareDevelopment.ChipAgreements.RemoveAll(a => a.EndMonth <= GameMonth);
    }

    private static IndustryHardwareProduct NewChipStock(IndustryChipSpec spec) => new() { Name = spec.Name,
        Blueprint = new IndustryHardwareBlueprint { Process = spec.Process, Architecture = spec.Architecture.Complexity + 1,
            Risc = spec.Architecture.Risc, Asic = true, Form = spec.Kind == IndustryChipKind.Graphics ? IndustryDevice.GraphicsCard : IndustryDevice.Coprocessor,
            Bid = spec.FoundryBid, Binning = spec.Binning, FabTier = spec.FabTier, IntermediateMaskIndex = spec.MaskIndex,
            SpareGroups = spec.Redundancy, Vf = spec.Frequency, Chiplet = spec.Chiplet,
            Accelerator = F15ChipRules.ChipAccelerator(spec) } };

    private ChipCapacityRequest[] ProductionChipCapacityRequests()
    {
        if (HardwareDevelopment.LastSupplyMonth >= GameMonth) return [];
        var orders = HardwareDevelopment.PrioritizedOrders(GameMonth);
        AutoReserveRivalChipFoundry(orders);
        ReceiveChipSupply();
        var eligible = HardwareDevelopment.LastSupply.Where(r => r.Status is IndustryChipSupplyStatus.Filled or IndustryChipSupplyStatus.CapacityCut)
            .Select(r => r.OrderId).ToHashSet(StringComparer.Ordinal);
        return ChipCapacityRequests(GameMonth, orders.Where(o => eligible.Contains(o.Id)).ToArray()).ToArray();
    }

    private static int ChipStockShortfall(IndustryChipProject chip, int desired) => (int)Math.Max(0,
        (long)desired - chip.Stock.Inventory - chip.Stock.InTransit.Sum(lot => (long)lot.Units));

    private readonly record struct ChipCapacityRequest(IndustryChipProject Chip, IndustryChipAllocationPriority Priority,
        int Target, double FirstBatchWafers = 0, int ContractUnits = 0, double Relationship = 0, bool OnlyReservation = false);

    private IEnumerable<ChipCapacityRequest> ChipCapacityRequests(int month, IndustryChipOrder[] orders)
    {
        foreach (var chip in HardwareDevelopment.Chips.Where(c => c.PublishedMonth <= month)) {
            var eligible = orders.Where(o => !o.B08CutChip && o.ChipId == chip.Id).ToArray();
            int target = (int)Math.Min(int.MaxValue, eligible.Sum(o => (long)o.Units));
            int contract = eligible.Select(o => o.ContractUnits).DefaultIfEmpty(0).Max();
            double relationship = eligible.Select(o => o.Relationship).DefaultIfEmpty(0).Max();
            double first = chip.InitialWafersRemaining;
            if (target == 0 && first <= 0) continue;
            bool hasReservation = Engineering.FoundryCommitments.Any(c => c.ChipId == chip.Id && c.Start <= month && month < c.End);
            int contractDemand = (int)Math.Min(int.MaxValue, eligible.Where(o => o.Priority == IndustryChipAllocationPriority.Contract).Sum(o => (long)o.Units));
            if (hasReservation || contractDemand > 0)
                yield return new(chip, IndustryChipAllocationPriority.Contract, hasReservation ? target : contractDemand,
                    hasReservation ? first : 0, contract, relationship, OnlyReservation: hasReservation && contractDemand == 0);
            int flagship = (int)Math.Min(int.MaxValue, eligible.Where(o => o.Priority <= IndustryChipAllocationPriority.Flagship).Sum(o => (long)o.Units));
            if (flagship > 0 || first > 0)
                yield return new(chip, IndustryChipAllocationPriority.Flagship, flagship, first, contract, relationship);
            int slim = (int)Math.Min(int.MaxValue, eligible.Where(o => o.Priority <= IndustryChipAllocationPriority.Slim).Sum(o => (long)o.Units));
            if (slim > flagship)
                yield return new(chip, IndustryChipAllocationPriority.Slim, slim, 0, contract, relationship);
            yield return new(chip, IndustryChipAllocationPriority.Spot, target, first, contract, relationship);
        }
    }

    private int ChipCapacityTarget(ChipCapacityRequest request, IndustryHardwareProduct stock, bool ownLine)
    {
        if (request.FirstBatchWafers <= 0) return request.Target;
        var quote = ChipProductionQuote(request.Chip, stock);
        double good = ownLine ? quote.Wafer.GoodPerWafer : quote.Foundry.GoodPerWafer;
        return Math.Max(request.Target, (int)Math.Clamp(Math.Floor(request.FirstBatchWafers * good), 0, int.MaxValue));
    }

    private void BuildChipSupply(ChipCapacityRequest request, int[] bids)
    {
        var chip = request.Chip;
        bool own = request.Priority is IndustryChipAllocationPriority.Flagship or IndustryChipAllocationPriority.Slim;
        int units = ChipStockShortfall(chip, request.Target);
        var batch = request with { FirstBatchWafers = Math.Min(request.FirstBatchWafers, chip.InitialWafersRemaining), Target = 0 };
        int initial = ChipCapacityTarget(batch, chip.Stock, own);
        if (request.Priority == IndustryChipAllocationPriority.Spot && batch.FirstBatchWafers > 0 && initial == 0 && chip.ProductionStartMonth.HasValue)
            chip.InitialWaferStarts = chip.Spec.FirstBatchWafers;
        units = Math.Max(units, initial);
        if (units > 0) BuildChipSupply(chip, units, request.Priority, bids, request.OnlyReservation);
    }

    private static IndustryHardwareQuote RampProductionQuote(IndustryHardwareQuote quote, double verifiedWafers)
    {
        double factor = IndustryHardwareDevelopmentState.YieldMultiplier(verifiedWafers);
        var wafer = HardwareEngineeringPhysics.ApplyRestorationYield(quote.Wafer, factor);
        var foundry = HardwareEngineeringPhysics.ApplyRestorationYield(quote.Foundry, factor);
        double Ramp(double amount) => quote.Extras + (amount - quote.Extras) / factor;
        return quote with { Wafer = wafer, Foundry = foundry, Yield = wafer.Yield, UnitBom = Ramp(quote.UnitBom),
            OutsourcedBom = Ramp(quote.OutsourcedBom), FabInvoice = Ramp(quote.FabInvoice), FoundryInvoice = Ramp(quote.FoundryInvoice) };
    }

    private IndustryHardwareQuote ApplyProductionRamp(IndustryHardwareQuote quote, IndustryHardwareProduct product)
    {
        if (product == null || !product.Blueprint.Asic || product.Blueprint.ChipId != null) return quote;
        return RampProductionQuote(quote, product.VerifiedProductionWafers);
    }

    private (string System, int Major)? HardwareFallbackSystem(IndustryHardwareProduct product, string owner)
    {
        var board = product.Blueprint;
        bool generalPurpose = IndustryHardwareDesign.IsGeneralPurpose(board.Form);
        bool playerModel = owner == PlayerTechCompany || MarketRivals.Firms.Any(firm => firm.AcquiredPlayerHardware &&
            RivalTechCompany(firm.Name) == owner && firm.Manufacturing?.Models.Contains(product) == true);
        if (playerModel) {
            var source = product;
            while (source != null) {
                if (OsProduct.EmbeddedRevisions.TryGetValue(source.Id, out int revision) &&
                    (!generalPurpose || HasGeneralPurposeShipmentImage(source) && GeneralPurposeBoard(board)))
                    return ("industry-embedded", revision);
                var original = Hardware.Products.Find(p => p.Id == source.PredecessorId && p.Id < source.Id);
                source = original != null && IsHardwareClearance(source.Blueprint, original) ? original : null;
            }
        } else if (generalPurpose && GeneralPurposeBoard(board)) {
            // RivalSoftwareStack supplies the native stack of a qualified rival design.
            return ("industry-embedded", 0);
        }
        if (board.Form == IndustryDevice.Touch || board.Workstation || generalPurpose &&
            (board.Kernel != HardwareEngineeringKernel.Monitor || board.Plugins != HardwareEngineeringPlugin.None)) return null;
        return (null, 0);
    }

    private decimal? RivalShipmentPreloadInvoice(OsHardwareTarget target, OsProduct os,
        OsChannelQuote quote, OsDistributionChannel channel, PressureMarketKey market, decimal cash, double marginPerUnit)
    {
        if (quote == null || target == null || !TechAvailability.IsSystemAvailable(os.Id) ||
            channel is not (OsDistributionChannel.FirstPartyPreinstall or OsDistributionChannel.Oem) ||
            channel == OsDistributionChannel.Oem && quote.UnitFee <= 0 ||
            !double.IsFinite(marginPerUnit) || quote.UnitFee > marginPerUnit || quote.UnitFee >= (double)decimal.MaxValue / 4 ||
            !os.CanMeetHardwareRequirements(target, quote.MajorVersion)) return null;
        decimal invoice = QuoteOsBatch(quote, market, GameMonth, 1, quote.UnitFee, out _, out _);
        // A valid native image with no invoice can still ship on existing stock when all working cash is reserved.
        if (channel == OsDistributionChannel.FirstPartyPreinstall && quote.UnitFee == 0 && invoice == 0) return 0;
        if (cash <= 0) return null;
        decimal budget = marginPerUnit >= (double)decimal.MaxValue ? cash : Math.Min(cash, (decimal)marginPerUnit);
        return invoice <= budget &&
            (invoice == 0 || quote.Supplier == ProductResearchCompany || PressureStudio(quote.Supplier) is { IsOperating: true })
            ? invoice : null;
    }

    // Select a released, driver-ready image at a real shipment price. This does not book an install.
    private IndustryHardwarePreload ChooseRivalShipmentPreload(IndustryHardwareProduct product, string hardware, string owner,
        PressureMarketKey market, decimal cash, double marginPerUnit)
    {
        var board = product.Blueprint;
        var target = OsTargetFromBlueprint(hardware, board);
        if (target == null || marginPerUnit < 0) return null;
        var offers = from os in OsProjects.Products
                     from version in os.Versions
                     where version.SupportEndedMonth is null || version.SupportEndedMonth > GameMonth
                     from channel in new[] { OsDistributionChannel.FirstPartyPreinstall, OsDistributionChannel.Oem }
                     where channel != OsDistributionChannel.Oem || cash > 0
                     let quote = channel == OsDistributionChannel.Oem
                         ? QuoteOsOemAgreement(os.Id, version.Major, hardware, owner, market, GameMonth, board)
                         : QuoteOsChannel(os, version.Major, hardware, owner, channel, market, GameMonth, board)
                     let invoice = RivalShipmentPreloadInvoice(target, os, quote, channel, market, cash, marginPerUnit)
                     where invoice.HasValue
                     orderby invoice, os.Id, version.Major descending, channel
                     select new IndustryHardwarePreload(os.Id, version.Major, hardware, channel);
        var selected = offers.FirstOrDefault();
        if (selected?.Channel == OsDistributionChannel.Oem && !SignOsOemAgreement(selected.SystemId,
            selected.MajorVersion, hardware, owner, market, board)) return null;
        return selected;
    }

    private int SettleHardwareShipmentPreload(IndustryHardwareProduct product, string hardwareId, string owner, string region,
        string route, int requested, Func<int, decimal> reserveCash = null, int prepaidUnits = 0)
    {
        if (requested <= 0)
        {
#if DEBUG
            ObserveDmHardwareShipment(hardwareId, owner, region, route, requested, null, null, "no_allocated_units");
#endif
            return 0;
        }
        var board = product.Blueprint;
        var market = new PressureMarketKey(region, MarketForm(board.Form).ToString(), "system");
        var preload = F24ShipmentPreload(owner, hardwareId, market, board.Preload);
        var buyer = owner == ProductResearchCompany ? null : HardwareCompanyStudio(owner) ?? RivalResearchStudios().GetValueOrDefault(owner);
        bool CashCovers(decimal amount) => amount <= 0 || (owner == ProductResearchCompany
            ? _res.AvailableForBank(amount) >= amount : buyer is { IsOperating: true } && buyer.Wallet.Available >= amount);
        if (preload == null)
        {
            bool fallback = HardwareFallbackSystem(product, owner).HasValue;
            int cleared = fallback ? AffordableHardwareUnits(requested, count => CashCovers(reserveCash?.Invoke(count) ?? 0)) : 0;
#if DEBUG
            ObserveDmHardwareShipment(hardwareId, owner, region, route, requested, fallback ? cleared : null, cleared,
                !fallback ? "no_fallback_system" : cleared < requested ? "shipment_budget" : null);
#endif
            return cleared;
        }
        var os = OsProjects.FindProduct(preload.SystemId);
        int major = preload.MajorVersion;
        string target = preload.HardwareTargetId;
        if (target != hardwareId || os == null || !OsBuyerChannels(MarketBuyer.Manufacturer).Contains(preload.Channel) ||
            !CanShipWithOs(os.Id, major, target, owner, preload.Channel, market, board) ||
            QuoteOsChannel(os, major, target, owner, preload.Channel, market, GameMonth, board) is not { } quote)
        {
#if DEBUG
            ObserveDmHardwareShipment(hardwareId, owner, region, route, requested, null, 0, "preload_eligibility_or_quote");
#endif
            return 0;
        }

        double fee = quote.UnitFee;
        string payee = quote.Supplier;
        var vendor = payee == null || payee == ProductResearchCompany ? null : PressureStudio(payee) ?? RivalResearchStudios().GetValueOrDefault(payee);
#if DEBUG
        bool observe = ActiveDmHardwareChannels != null;
        string limitingReason = null;
        int firstRejected = int.MaxValue;
        bool Reject(int count, string reason)
        {
            if (observe && count <= firstRejected) { firstRejected = count; limitingReason = reason; }
            return false;
        }
#endif
        int units = AffordableHardwareUnits(requested, count => {
            decimal reserve = reserveCash?.Invoke(count) ?? 0;
            int unpaid = Math.Max(0, count - prepaidUnits);
            if (unpaid == 0)
#if DEBUG
                return CashCovers(reserve) || Reject(count, "shipment_budget");
#else
                return CashCovers(reserve);
#endif
            if (unpaid * fee >= (double)decimal.MaxValue / 4)
#if DEBUG
                return Reject(count, "preload_invoice_overflow");
#else
                return false;
#endif
            decimal invoice = QuoteOsBatch(quote, market, GameMonth, unpaid, fee, out var account, out _);
            decimal charge = (decimal)(double)invoice;
#if DEBUG
            return ((charge == 0 || payee == ProductResearchCompany || vendor is { IsOperating: true }) || Reject(count, "preload_payee")) &&
                ((account == null || F24AvailableCash(owner, invoice) >= invoice) || Reject(count, "preload_budget")) &&
                (CashCovers(reserve + charge) || Reject(count, "shipment_budget"));
#else
            return (charge == 0 || payee == ProductResearchCompany || vendor is { IsOperating: true }) &&
                (account == null || F24AvailableCash(owner, invoice) >= invoice) && CashCovers(reserve + charge);
#endif
        });
        int installs = Math.Max(0, units - prepaidUnits);
        if (installs == 0)
        {
#if DEBUG
            ObserveDmHardwareShipment(hardwareId, owner, region, route, requested, units, units, limitingReason);
#endif
            return units;
        }

        string batch = hardwareId + "/" + region + "/" + route;
        if (!RecordOsInstallBatch(os.Id, major, target, GameMonth, batch, owner, preload.Channel, market, installs,
            out double royalties, amount => amount == 0 || PayF12FactoryOsLicense(owner, amount, batch), agreedUnitFee: null, actualBoard: board))
        {
            int cleared = Math.Min(units, prepaidUnits);
#if DEBUG
            ObserveDmHardwareShipment(hardwareId, owner, region, route, requested, units, cleared, limitingReason, "preload_batch");
#endif
            return cleared;
        }
#if DEBUG
        ObserveDmHardwareShipment(hardwareId, owner, region, route, requested, units, units, limitingReason);
#endif
        if (royalties > 0) {
            BookPressureRevenue(payee, market, royalties);
            if (payee == ProductResearchCompany) HardwareEarn(royalties, "hardware", os.Name);
            else ReceiveStudioRevenue(vendor, (float)royalties, StudioCashKind.Royalty, batch);
            B06RecordOsLicenseReceipt(os, os.FindVersion(major), vendor, royalties);
        }
        return units;
    }

    private static int AffordableHardwareUnits(int requested, Func<int, bool> affordable)
    {
        if (affordable(requested)) return requested;
        int low = 0, high = requested;
        while (high - low > 1) {
            int middle = low + (high - low) / 2;
            if (affordable(middle)) low = middle;
            else high = middle;
        }
        return low;
    }

    private void RecordHardwareSystemRetail(IndustryHardwareProduct product, string hardwareId, string owner, string region,
        string route, int units, double performance, double unitPrice, string receiptHardwareId = null)
    {
        if (units <= 0) return;
        var board = product.Blueprint;
        var market = new PressureMarketKey(region, MarketForm(board.Form).ToString(), "system");
        var preload = F24ShipmentPreload(owner, hardwareId, market, board.Preload);
        (string System, int Major)? system = preload == null ? HardwareFallbackSystem(product, owner) : (preload.SystemId, preload.MajorVersion);
        if (system is not { } installed) return;
        HardwareDevelopment.HardwareSystemSales.Add(new(GameMonth, installed.System, installed.Major, receiptHardwareId ?? hardwareId, board.Form, region, units, performance)
        { HardwareOwner = owner, MemoryMb = HardwareEngineeringStack.MemoryMb(board), B06Workstation = board.Workstation });
        BookPressureRevenue(owner, new(region, MarketForm(board.Form).ToString(), "hardware"), units * unitPrice);
    }

    private void SettleHardwarePreloadRoyalties()
    {
        var due = HardwareDevelopment.PreloadRoyaltiesDue;
        due.RemoveAll(invoice => {
            var vendor = PressureStudio(invoice.SupplierId);
            if (invoice.SupplierId != PlayerTechCompany && vendor == null) return false;
            if (!PayChipBuyer(invoice.BuyerId, invoice.Amount, invoice.ProductName)) return false;
            if (invoice.SupplierId == PlayerTechCompany) HardwareEarn(invoice.Amount, "hardware", invoice.ProductName);
            else ReceiveStudioRevenue(vendor, (float)invoice.Amount, StudioCashKind.Royalty, invoice.BatchId);
            string productId = invoice.ProductId ?? (OsProjects.Products.Where(p => p.CompanyId == invoice.SupplierId && p.Name == invoice.ProductName)
                .Select(p => p.Id).Take(2).ToArray() is [var unique] ? unique : null);
            if (productId != null) RecordF22ProductReceipt(vendor == null ? 0 : CompetitorCompanyId(vendor.Name), productId, invoice.Amount, license: true);
            return true;
        });
    }

    internal IndustryHardwareSystemMarket ReadHardwareSystemMarket(string systemId, int? majorVersion, string region, int month, MarketDeviceForm? form = null)
    {
        var devices = B04RegionalSoftwareDevices(region, month, readMemory: false).Where(row =>
            row.B04System.SystemId == systemId && (!majorVersion.HasValue || row.B04System.MajorVersion == majorVersion) &&
            (!form.HasValue || row.B04Form == form)).ToArray();
        double active = devices.Sum(row => row.B04Active);
        return new(active, devices.Sum(row => row.B04New), active > 0 ? devices.Sum(row => row.B04Active * row.B04Performance) / active : 0);
    }

    internal bool HardwareRequiresAssembly(IndustryHardwareBlueprint board, Func<string, bool> supportsInstructionSet) =>
        board?.ChipId is { } chipId && HardwareDevelopment.RequiresAssembly(chipId, supportsInstructionSet);

    internal double HardwareDriverWillingness(string systemId, IndustryDevice form, string region, IndustryHardwareAiType type)
    {
        var sales = HardwareDevelopment.HardwareSystemSales.Where(s => s.Region == region && s.Form == form && s.Month <= GameMonth);
        double system = 0, total = 0;
        foreach (var sale in sales) {
            double active = sale.Units * MarketDeviceLife.Retention(MarketForm(sale.Form), 0, GameMonth - sale.Month);
            if (sale.SystemId == systemId) system += active;
            total += active;
        }
        return IndustryHardwareDevelopmentState.DriverWillingness((long)system, total, type);
    }

    internal readonly record struct F05RegionAudience(string Region, long Units, double Regional);

    private F05RegionAudience[] F05ReadPlatformAudience(IndustryPlatformTarget target, int month)
    {
        if (target.Specification is not { } board) return [];
        var form = MarketForm(board.Form);
        string key = F05HardwareKey(target, F05PlatformProduct(target));
        var audience = new List<F05RegionAudience>(RegionalMarket.Regions.Count);
        foreach (string region in RegionalMarket.Regions) {
            if (Empire.Markets.TryGetValue(region, out var area) && area.Books.LastOrDefault() is { } last && last.Month <= month &&
                (area.Models.ContainsKey(key) || area.Models.ContainsKey(EngineeringCutId(key)))) {
                long live = (long)Math.Floor(MarketSignedTargetDevices(target, region, month));
                double market = area.Models.Values.Where(model => model.DeviceForm == form).Sum(model => MarketModelAt(model, last.Month, month));
                audience.Add(new(region, live, Math.Max(live, market)));
                continue;
            }
            double retained = 0, total = 0;
            foreach (var sale in HardwareDevelopment.HardwareSystemSales) {
                if (MarketForm(sale.Form) != form || sale.Region != region || sale.Month > month) continue;
                double live = sale.Units * MarketDeviceLife.Retention(form, 0, month - sale.Month);
                total += live;
                if (sale.HardwareId == key) retained += live;
            }
            audience.Add(new(region, (long)Math.Floor(retained), total));
        }
        return audience.ToArray();
    }

    private double StudioHardwareAdaptation(IndustryPlatformTarget target, int month, string developerId, out double surcharge,
        F05RegionAudience[] audience = null)
    {
        surcharge = 0;
        if (target.Specification is not { } spec) return 0;
        string owner = target.Own ? PlayerTechCompany : RivalTechCompany(target.Maker);
        double royalty = developerId != null && developerId == owner ? 0 : PublishedGameRoyalty(target);
        double openness = spec.FirmwareLock ? PlatformEcologyRules.ClosedAccessFloor :
            spec.Preload?.Channel == OsDistributionChannel.OpenSource ? 1 : .85;
        double compiler = target.Own ? IndustryTech.CompilerMaturity : target.Sdk * 100;
        string system = target.SystemId ?? spec.Preload?.SystemId;
        var runtime = system == null ? null : new SoftwareSystemSupport(system,
            target.SystemId != null ? target.SystemMajor : OsProjects.FindProduct(system)?.LatestVersion?.Major ?? 0);
        double commercialTools = runtime == null ? 0 : B04CommercialTools(system: runtime, month: month);
        double toolchain = B04SoftwareTools.B04Reputation((target.Sdk * 100 + compiler) / 2, commercialTools);
        int exclusives = 0;
        if (target.Own) {
            var library = _devMgr.Projects.Where(work => work.IsReleased && OwnCatalogueTitle(work)).ToArray();
            var ported = DistributedSourcePorts(library);
            exclusives = library.Count(work => work.PlatformTarget?.SameModel(target) == true &&
                FirstPartyRights(work, ported.Contains(work)) != DistributionRights.Multi);
        }
        double best = 0;
        bool firstParty = owner == developerId;
        foreach (var region in audience ?? F05ReadPlatformAudience(target, month)) {
            var effects = F05HardwareAccess(target, developerId, month, region.Region);
            if (!firstParty && (!effects.CanLicense || effects.ApprovalMonth > month)) continue;
            double extra = firstParty ? 0 : effects.ExtraRoyaltyPoints / 100d;
            double willingness = IndustryHardwareDevelopmentState.AdaptationWillingness(region.Units, region.Regional, openness,
                royalty + extra, toolchain, toolchain, exclusives,
                Pressure.AdaptationWillingness(owner, month, CalendarYearAt(month)) * (firstParty ? 1 : effects.InterfaceMultiplier));
            if (willingness < best) continue;
            best = willingness;
            surcharge = extra;
        }
        return best;
    }

}
