using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    // The catalogue and factory can each retain the only surviving copy of a physical mask.
    private static IndustryHardwareBlueprint StoredRivalBlueprint(IndustryRivalFirm firm, int quarter) =>
        firm.ModelBlueprints.GetValueOrDefault(quarter) ?? firm.Manufacturing?.Models.Find(p => p.Id == quarter + 1)?.Blueprint;

    internal IndustryHardwareBlueprint RivalModelBlueprint(IndustryRivalFirm firm, int quarter) =>
        StoredRivalBlueprint(firm, quarter) ??
        (firm.ShippedModels.GetValueOrDefault(quarter) is { TotalShipped: > 0 } sale
            ? RivalHeritageBlueprint(firm, quarter, sale) : RivalReferenceBlueprint(firm));

    private IndustryHardwareBlueprint RivalReferenceBlueprint(IndustryRivalFirm firm) =>
        RivalReferenceBlueprint(firm, WorldTechnology.IsAvailable);

    private IndustryHardwareBlueprint RivalReferenceBlueprint(IndustryRivalFirm firm, Func<string, bool> available, bool businessDesktop = false)
    {
        int arch = Math.Clamp(HardwareGenerationAvailable(available), 1, 8);
        int process = 8;
        while (process > 1 && !available(ProcessTechId((int)HardwareEngineeringBalance.NodeValue("nodeNm", process)))) process--;
        bool performance = RivalSpecies(firm) is CompetitorSpecies.PERF_HARDWARE_JUNKIE or CompetitorSpecies.IDM_SILICON_TITAN;
        bool chiplet = performance && available("chiplets") && available(HardwareFabTechnology(3));
        int fab = chiplet ? 3 : available(HardwareFabTechnology(2)) ? 2 :
            available(HardwareFabTechnology(1)) ? 1 : 0;
        var accelerator = businessDesktop ? IndustryAccelerator.None : firm.EntrantKey == 4 ? IndustryAccelerator.Tensor :
            firm.EntrantKey is 1 or 2 || arch >= 3 ? IndustryAccelerator.Graphics : IndustryAccelerator.None;
        var board = new IndustryHardwareBlueprint {
            Architecture = arch, Memory = arch, Process = process, FabTier = fab, Chiplet = chiplet,
            Form = firm.EntrantKey switch { 3 => IndustryDevice.Touch, 4 => IndustryDevice.Desktop, _ => IndustryDevice.Home },
            FirmwareLock = firm.EntrantKey == 3, Risc = firm.EntrantKey is 3 or 4 && available("risc"),
            BusTier = Math.Min(3, arch), SpareGroups = performance ? Math.Min(3, arch - 1) : 0, Medium = businessDesktop && available("media.Disk") ? IndustryMedium.Disk : RivalReferenceMedium(firm, available),
            Accelerator = available(AcceleratorTechnology(accelerator)) ? accelerator : IndustryAccelerator.None
        };
        var office = OfficeComputerCatalog.Data;
        string model = businessDesktop ? "business" : firm.EntrantKey switch {
            3 when firm.ModelQuarter % 2 != 0 && available("computer.clamshell") => "clamshell",
            3 when firm.ModelQuarter % 2 != 0 && available("computer.luggable") => "luggable",
            4 when firm.ModelQuarter % 2 != 0 && available("computer.graphics") => "graphics",
            4 when available("computer.business") => "business",
            _ => null
        };
        if (model != null) {
            board.Form = IndustryDevice.Desktop;
            if (office.Model(model).Portable) board.FirmwareLock = false;
            board.Workstation = model == "graphics";
            board.OfficeBuild = new(model, office.Standard(model, available)) { HardwareParts = true };
        }
        foreach (var node in HardwareEngineeringBalance.Nodes.Value)
            if (available("os." + node.Id)) board.Plugins |= node.Flag;
        return RivalSoftwareStack(board);
    }

    // Live callers request the current model or an upcoming design. Retired models with pre-mask
    // sales have no contemporary benchmark apart from the original service calculation.
    private IndustryHardwareBlueprint RivalHeritageBlueprint(IndustryRivalFirm firm, int quarter, IndustryRivalModel sale)
    {
        if (quarter < firm.ModelQuarter && sale.ShippedUnits == null && sale.FirstShipment >= 3L * quarter && sale.FirstShipment <= GameMonth)
            return HistoricalReconstructionBlueprint(firm, quarter, sale);
        bool KnownAtModel(string id) => WorldTechnology.IsAvailable(id) &&
            WorldTechnology.FirstEvidence(id) is {} origin && (origin.Kind == WorldTechEvidenceKind.Snapshot || origin.Month <= quarter * 3);
        var reference = RivalReferenceBlueprint(firm, KnownAtModel);
        return sale.Medium is {} medium ? reference with { Medium = medium } : reference;
    }

    // Historical reconstruction for archived models without a recorded manufacturing blueprint.
    private IndustryHardwareBlueprint HistoricalReconstructionBlueprint(IndustryRivalFirm firm, int quarter, IndustryRivalModel sale)
    {
        int arch = Math.Clamp(1 + IndustryTechnologyState.HistoricalWallCount(_calendar.HistoryMonth(quarter * 3)), 1, 8);
        bool performance = RivalSpecies(firm) is CompetitorSpecies.PERF_HARDWARE_JUNKIE or CompetitorSpecies.IDM_SILICON_TITAN;
        bool chiplet = performance && CalendarYearAt(quarter * 3) >= 2020;
        var board = new IndustryHardwareBlueprint {
            Form = IndustryDevice.Home, Architecture = arch, Process = arch, Memory = arch,
            Medium = RivalMedium(quarter), BusTier = Math.Min(3, arch), Plugins = (HardwareEngineeringPlugin)1023,
            Accelerator = arch >= 3 ? IndustryAccelerator.Graphics : IndustryAccelerator.None,
            SpareGroups = performance ? Math.Min(3, arch - 1) : 0,
            FabTier = chiplet ? 3 : Math.Min(2, arch - 1), Chiplet = chiplet
        };
        board = firm.EntrantKey switch {
            1 => board with { Medium = IndustryMedium.Disc, Accelerator = IndustryAccelerator.Graphics },
            2 => board with { Accelerator = IndustryAccelerator.Graphics },
            3 => board with { Form = IndustryDevice.Touch, Risc = true, FirmwareLock = true, Medium = IndustryMedium.Digital },
            4 => board with { Form = IndustryDevice.Desktop, Risc = true, Medium = IndustryMedium.Digital, Accelerator = IndustryAccelerator.Tensor },
            _ => board
        };
        if (sale.Medium is {} medium) board.Medium = medium;
        return RivalSoftwareStack(board);
    }

    private static IndustryMedium RivalReferenceMedium(IndustryRivalFirm firm, Func<string, bool> available)
    {
        if (firm.EntrantKey == 1 && available("media.Disc")) return IndustryMedium.Disc;
        if (firm.EntrantKey is 3 or 4 && available("media.Digital")) return IndustryMedium.Digital;
        if (available("media.Digital")) return IndustryMedium.Digital;
        if (available("media.Disc")) return IndustryMedium.Disc;
        if (available("media.Cartridge")) return IndustryMedium.Cartridge;
        if (available("media.SolidState")) return IndustryMedium.SolidState;
        if (available("media.Disk")) return IndustryMedium.Disk;
        return IndustryMedium.Cartridge; // The initial prototype can establish the first medium at retail.
    }

    private static string ProcessTechId(int nm) => FormattableString.Invariant($"process.{nm}nm");

    private static IndustryHardwareBlueprint RivalSoftwareStack(IndustryHardwareBlueprint board)
    {
        board.Plugins = HardwareEngineeringStack.Supported(board, board.Plugins);
        board.Kernel = board.Plugins.HasFlag(HardwareEngineeringPlugin.Preempt) ? HardwareEngineeringKernel.Balanced : HardwareEngineeringKernel.Monitor;
        return board;
    }

    // Ordinary factories reproduce products. The separately funded pioneer mask establishes
    // the first form and medium at retail, through RecordShippedRivalTechnology.
    private bool RivalProductReady(IndustryHardwareBlueprint board) =>
        RivalProductTechnologies(board).All(WorldTechnology.IsAvailable);

    private bool RivalCatalogMaskReady(IndustryRivalFirm firm, IndustryHardwareBlueprint board) =>
        RivalCatalogMaskReady(firm, board, CanUseValidatedDmDesktop(firm, board));

    private bool RivalCatalogMaskReady(IndustryRivalFirm firm, IndustryHardwareBlueprint board, bool desktopDesignTrial) =>
        ValidHardwareBlueprint(board) && board.Architecture <= QualifiedHardwareGeneration &&
        (board.ChipId == null || PublishedChip(board.ChipId) is { } chip && SystemChipMatchesBoard(chip, board)) &&
        board.Memory <= HardwareEngineeringStack.MemoryTiers(board.Architecture) &&
        (board.Process == 1 || WorldTechnology.IsAvailable(ProcessTechnology(board))) &&
        (board.FabTier == 0 || WorldTechnology.IsAvailable(HardwareFabTechnology(board.FabTier))) &&
        (board.Accelerator == IndustryAccelerator.None || WorldTechnology.IsAvailable(AcceleratorTechnology(board.Accelerator))) &&
        (board.Slim || board.Compatibility != IndustryCompatibility.Translation || WorldTechnology.IsAvailable("compiler")) &&
        IndustryOperatingSystemState.ProfileFits(board.Kernel, board.Plugins, board.Plugins, board) &&
        (board.ChipId != null || MaskFits(board)) &&
        (RivalProductReady(board) || desktopDesignTrial && MissingDmDesktopTechnology(board) == null) &&
        (!IndustryHardwareDesign.IsGeneralPurpose(board.Form) || RivalGeneralPurposeDesignFits(firm, board));

    private IndustryHardwareBlueprint QualifyRivalModel(IndustryRivalFirm firm)
    {
        int quarter = firm.ModelQuarter;
        var stored = StoredRivalBlueprint(firm, quarter);
#if DEBUG
        if (Environment.GetEnvironmentVariable("GDT_QA_EQUIPMENT_TRACE") == "1")
            Console.WriteLine($"DESKTOP_TRACE month={GameMonth} quarter={quarter} stored={stored != null}");
#endif
        // Catalogue and service reads keep the exact sold mask. A new factory registration must
        // qualify even when the older slot recorded the sale before it had a factory ledger.
        bool sold = firm.ShippedModels.GetValueOrDefault(quarter)?.TotalShipped > 0;
        if (RivalCatalogMaskReady(firm, stored)) return stored;
        if (sold) return null;

        var reference = RivalReferenceBlueprint(firm);
        if (stored == null && quarter >= 0 && GameMonth > 0 && reference.Form == IndustryDevice.Home &&
            QualifyLocalDesktop(firm, reference) is { } desktop) return desktop;
        if (!RivalProductReady(reference)) return null;
        if (IndustryHardwareDesign.IsGeneralPurpose(reference.Form)) return SelectRivalSystemChip(firm, QualifyGeneralPurposeRivalModel(firm, reference));
        // Qualify the fastest core that leaves room for the observed selling margin. The node stays available
        // even if an inexpensive console needs last generation's core. Freeze the selected mask for this SKU.
        double budget = firm.Price * (1 - CompetitorConfig.Value.SafeMargin);
        IndustryHardwareBlueprint fitting = null;
        for (int arch = reference.Architecture; arch >= 1; arch--) {
            var candidate = RivalSoftwareStack(reference with { Architecture = arch, Memory = arch,
                Accelerator = firm.EntrantKey is 1 or 2 or 4 || arch >= 3 ? reference.Accelerator : IndustryAccelerator.None });
            var fit = Enumerable.Range(0, 4).Select(n => candidate with { SpareGroups = n })
                .Where(MaskFits).MinBy(b => RivalProductionInvoice(firm, b));
            if (fit == null) continue;
            fitting = fit;
            if (RivalProductionInvoice(firm, fit) <= budget) return SelectRivalSystemChip(firm, fit);
        }
        return SelectRivalSystemChip(firm, fitting);
    }

    // Compare attainable contribution on the existing local shelf; never open a market or reserve orders here.
    private IndustryHardwareBlueprint QualifyLocalDesktop(IndustryRivalFirm firm, IndustryHardwareBlueprint reference)
    {
        IndustryHardwareBlueprint Reject(string reason)
        {
#if DEBUG
            if (Environment.GetEnvironmentVariable("GDT_QA_EQUIPMENT_TRACE") == "1")
                Console.WriteLine($"DESKTOP_TRACE month={GameMonth} firm={firm.Name} rejected={reason} price={firm.Price}");
#endif
            return null;
        }
        string region = StudioOfficeRegion(RivalStudio(firm.Name));
        if (region == null) return Reject("region");
        if (!Empire.Markets.TryGetValue(region, out var area))
        {
            // First factory qualification precedes the retail opening. Preview without registering a market.
            var regions = OpeningRegionalRules.Regions;
            var r = regions.FirstOrDefault(x => x.Id == region);
            if (r == null) return Reject("region");
            area = new();
            double price = RegionPrice(region);
            double gray = Empire.RegionLock ? 0 : Math.Clamp(r.Gray * (1 - regions.Min(x => RegionPrice(x.Id)) / price), 0, .65);
            area.Open(GameMonth, EmpireState.Tam(r, IndustryYear + GameMonth % 12 / 12d), r, price * (1 - gray),
                Empire.RegionLock, EconomyDemand(region), DeviceFirstHazards(region), KernelRules.ReplaceHazard, KernelRules.CrossSubstitution,
                HistoricalHardwareCandidate ? HistoricalHardwareCensus(region, GameMonth) : null);
        }
        double computers = area.Available(DistributionForm(IndustryDevice.Desktop));
        if (!(computers > 0)) return Reject("demand");
        if (!WorldTechnology.IsAvailable("computer.business")) return Reject("technology:computer.business");
        var prototype = RivalReferenceBlueprint(firm, WorldTechnology.IsAvailable, businessDesktop: true) with { Price = firm.Price };
#if DEBUG
        if (Environment.GetEnvironmentVariable("GDT_QA_EQUIPMENT_TRACE") == "1")
            Console.WriteLine($"DESKTOP_TRACE firm={firm.Name} region={region} demand={computers} arch={prototype.Architecture} process={prototype.Process} memory={prototype.Memory} medium={prototype.Medium} kernel={prototype.Kernel} plugins={prototype.Plugins} parts={string.Join(",", prototype.OfficeBuild.Parts)}");
#endif
        if (!OfficeComputerCatalog.Data.Valid(prototype.OfficeBuild, WorldTechnology.IsAvailable)) return Reject("business-parts");
        if (!GeneralPurposeBoard(prototype)) return Reject("bus-kernel-profile");
        var missing = RivalProductTechnologies(prototype).FirstOrDefault(id => !WorldTechnology.IsAvailable(id));
        if (missing != null) return Reject("technology:" + missing);
        var desktop = SelectRivalSystemChip(firm, QualifyGeneralPurposeRivalModel(firm, prototype));
        if (desktop == null) return Reject("no-fitting-mask-or-wafer");
        if (!RivalCatalogMaskReady(firm, desktop)) return Reject("catalog-mask");
        string origin = EconomyData.Default(F21RivalFactoryRegion(firm));
        double Contribution(IndustryHardwareBlueprint design, double demand)
        {
            if (demand <= 0) return 0;
            var quote = RivalBoardQuote(firm, design);
            if (quote.ThermalBlocked || quote.VolumeBlocked || !double.IsFinite(quote.Retail) ||
                quote.Retail <= 0 || !(quote.Envelope.Price > 0)) return 0;
            double cost = RivalProductionInvoice(firm, design);
#if DEBUG
            if (Environment.GetEnvironmentVariable("GDT_QA_EQUIPMENT_TRACE") == "1")
                Console.WriteLine($"DESKTOP_TRACE firm={firm.Name} form={design.Form} retail={quote.Retail} cost={cost} safeMargin={CompetitorConfig.Value.SafeMargin}");
#endif
            if (!double.IsFinite(cost) || cost <= 0 || cost > quote.Retail * (1 - CompetitorConfig.Value.SafeMargin)) return 0;
            double access = EconomyHardware.MarketFactor(region, origin, IndustryYear, quote.Retail / quote.Envelope.Price);
            return demand * access * (quote.Retail - cost);
        }
        double potential = Contribution(desktop, computers);
        if (!(potential > 0)) return Reject("margin");
        double home = RivalProductReady(reference) ? Contribution(reference with { Price = firm.Price },
            area.Available(DistributionForm(reference.Form))) : 0;
        return potential > home ? desktop : Reject("alternative");
    }

    private void PlanRivalHardwarePreloads(IndustryRivalFirm firm, AIStudio studio)
    {
        if (firm.AcquiredPlayerHardware || !PopulationDeviceMaker(firm) || OsProjects.Products.Count == 0 ||
            firm.Manufacturing?.Models.Find(model => model.Id == firm.ModelQuarter + 1 && !model.Retired && !model.Runout) is not { } current ||
            current.Blueprint.Preload != null || !ConsoleDevice(current.Blueprint.Form) &&
            current.ShippedUnits <= 0 && current.Inventory <= 0 && current.InTransit.Count == 0) return;
        double available = CompetitorCashAfterOperations(firm, studio);
        double margin = firm.Price * (1 - CompetitorConfig.Value.SafeMargin) - RivalProductionInvoice(firm, current.Blueprint);
        decimal cash = double.IsFinite(available) && available > 0 && available < (double)decimal.MaxValue
            ? Math.Min(studio.Wallet.Available, (decimal)available) : 0;
        string owner = RivalTechCompany(firm.Name), hardware = RivalRegionalModel(firm, current);
        string form = MarketForm(current.Blueprint.Form).ToString();
        string home = BankArea(firm.Name).ToString();
        foreach (string region in RegionalMarket.Regions) {
            if (!ConsoleDevice(current.Blueprint.Form) && region != home &&
                !firm.Manufacturing.Dealers.Shelves.Any(lot => lot.Device == current.Id && lot.Region == region && lot.Units > 0)) continue;
            RefreshRivalHardwarePreload(current, hardware, owner, new(region, form, "system"), cash, margin);
        }
    }

    private void RefreshRivalHardwarePreload(IndustryHardwareProduct product, string hardware, string owner,
        PressureMarketKey market, decimal cash, double margin)
    {
        var board = product.Blueprint;
        if (F24ShipmentPreload(owner, hardware, market, null) is { } existing) {
            var os = OsProjects.FindProduct(existing.SystemId);
            var quote = QuoteOsChannel(os, existing.MajorVersion, hardware, owner, existing.Channel, market, GameMonth, board);
            if (existing.HardwareTargetId == hardware && quote != null &&
                (existing.Channel != OsDistributionChannel.Oem || owner == os.CompanyId || quote.Contract != null || quote.SpecialAccess) &&
                RivalShipmentPreloadInvoice(OsTargetFromBlueprint(hardware, board), os, quote, existing.Channel, market, cash, margin).HasValue)
                return;
            Industry.F24RegionalPreloads.Remove(new(owner, hardware, market, existing));
        }
        if (ChooseRivalShipmentPreload(product, hardware, owner, market, cash, margin) is { } preload)
            Industry.F24RegionalPreloads.Add(new(owner, hardware, market, preload));
    }

    private bool RivalGeneralPurposeDesignFits(IndustryRivalFirm firm, IndustryHardwareBlueprint board)
    {
        if (!GeneralPurposeBoard(board) || board.ChipId == null && !MaskFits(board)) return false;
        var quote = CompetitorMaskQuote(firm, board);
        return !quote.ThermalBlocked && !quote.VolumeBlocked &&
            (board.Form != IndustryDevice.Touch || quote.Watts <= CompetitorConfig.Value.MaxWatts);
    }

    private IndustryHardwareBlueprint QualifyGeneralPurposeRivalModel(IndustryRivalFirm firm, IndustryHardwareBlueprint reference)
    {
        double budget = firm.Price * (1 - CompetitorConfig.Value.SafeMargin);
        IndustryHardwareBlueprint lowestCostDesign = null;
        double lowestCost = double.PositiveInfinity;
        for (int arch = reference.Architecture; arch >= 1; arch--) {
            var candidate = RivalSoftwareStack(reference with {
                Architecture = arch, Memory = Math.Min(reference.Memory, arch), BusTier = Math.Min(reference.BusTier, arch),
                Accelerator = reference.Form == IndustryDevice.Touch && arch < reference.Architecture ? IndustryAccelerator.None : reference.Accelerator,
                SpareGroups = 0
            });
            if (!RivalGeneralPurposeDesignFits(firm, candidate)) continue;
            var design = Enumerable.Range(0, 4).Select(n => candidate with { SpareGroups = n })
                .Where(board => MaskFits(board) && RivalModelWafer(firm, board).GoodPerWafer > 0)
                .MinBy(board => RivalProductionInvoice(firm, board));
            if (design == null) continue;
            double cost = RivalProductionInvoice(firm, design);
            if (cost <= budget) return design;
            if (cost < lowestCost) {
                lowestCost = cost;
                lowestCostDesign = design;
            }
        }
        return lowestCostDesign;
    }

    private double RivalProcessDensity(IndustryRivalFirm firm, int node)
    {
        bool external = !OwnRivalFab(firm);
        double starts = external ? Engineering.FoundryStarts.GetValueOrDefault(node) : firm.Manufacturing?.WaferStarts.GetValueOrDefault(node) ?? 0;
        double learned = HardwareEngineeringPhysics.Density(node, starts, external, false, 1,
            external ? null : RivalTransferredDensity(firm, node));
        double wear = external ? 0 : CourtD0(firm.DivestedLines.Find(l => l.Process >= node && l.RetoolUntil <= GameMonth));
        return Math.Min(HardwareEngineeringBalance.Get("dMax"), learned + wear);
    }

    private HardwareEngineeringWafer RivalModelWafer(IndustryRivalFirm firm, IndustryHardwareBlueprint board)
    {
        var quote = RivalBoardQuote(firm, board);
        return OwnRivalFab(firm) ? quote.Wafer : quote.Foundry;
    }

    internal double RivalProcessYieldRatio(string buyer, int node)
    {
        var firm = MarketRivals.Firms.Find(f => f.Name == buyer);
        if (firm == null) return 1;
        var board = StoredRivalBlueprint(firm, firm.ModelQuarter);
        if (board?.Process != node) return 1;
        double shared = RivalModelWaferAt(board, HardwareEngineeringRivalProcess(node)).Yield;
        return shared > 0 ? RivalModelWafer(firm, board).Yield / shared : 1;
    }

    private static HardwareEngineeringWafer RivalModelWaferAt(IndustryHardwareBlueprint board, double density)
    {
        var die = HardwareEngineeringPhysics.Areas(board);
        return HardwareEngineeringPhysics.Slice(die.Fixed, die.Repairable, board.SpareGroups, board.FabTier,
            density, board.Binning, board.Vf, board.Chiplet);
    }

    private readonly Dictionary<IndustryRivalFirm, double> _rivalDecisionUnitCosts = new();

    private double RivalUnitCost(IndustryRivalFirm firm)
    {
        bool decision = KernelPhase == IndustryKernelPhase.Rivals;
        if (decision && _rivalDecisionUnitCosts.TryGetValue(firm, out double quote)) return quote;
        var current = firm.Manufacturing?.Models.Find(p => p.Id == firm.ModelQuarter + 1);
        var board = current?.Blueprint;
        if (board == null) {
            var catalog = firm.ModelBlueprints.GetValueOrDefault(firm.ModelQuarter);
            board = RivalCatalogMaskReady(firm, catalog) ? catalog : RivalReferenceBlueprint(firm);
        }
        double cost = RivalProductionInvoice(firm, board);
        if (decision) _rivalDecisionUnitCosts.Add(firm, cost);
        return cost;
    }

    private double RivalProductionInvoice(IndustryRivalFirm firm, IndustryHardwareBlueprint b)
    {
        var quote = RivalBoardQuote(firm, b);
        double assembly = OwnRivalFab(firm) ? quote.FabInvoice : quote.FoundryInvoice;
        if (PublishedChip(b.ChipId) is not { } chip) return assembly;
        return assembly + (chip.Spec.OwnerId == RivalTechCompany(firm.Name) ? ChipManufacturingUnitCost(chip) : ReadChipSupplyTerms(chip).WholesaleUnitPrice);
    }

    private double RivalReducedPrice(IndustryRivalFirm firm, string move) =>
        RivalReducedPrice(firm, move, RivalSustainablePrice(firm));

    private double RivalSustainablePrice(IndustryRivalFirm firm)
    {
        // A permanent catalogue cut also prices future production. Include the payroll of
        // the current line at capacity. Runout inventory has a separate clearance price.
        double payrollPerUnit = 0;
        var studio = RivalStudio(firm.Name);
        if (studio != null && MarketPeriodAt(GameMonth).HasValue) {
            int capacity = CompetitorProductionCapacity(firm, studio);
            if (capacity == 0) return firm.Price;
            payrollPerUnit = (double)studio.MonthlyStaffCost / capacity;
        }
        var model = firm.Manufacturing?.Models.Find(p => p.Id == firm.ModelQuarter + 1);
        double cost = RivalUnitCost(firm) + payrollPerUnit + (model == null ? 0 : LegacyAssemblyChipCost(model));
        var board = (model?.Blueprint ?? RivalReferenceBlueprint(firm)) with { Price = firm.Price };
        double scale = RivalBoardQuote(firm, board, model).Retail / Math.Max(1, board.Price);
        return RivalHardwarePriceFloor(firm, board, cost) / Math.Max(.01, scale);
    }

    private double RivalHardwarePriceFloor(IndustryRivalFirm firm, IndustryHardwareBlueprint board, double cost)
    {
        var studio = RivalStudio(firm.Name);
        var vouchers = studio?.CashCompany?.CashBook?.Vouchers;
        double recurring = board != null && EligibleHardwareSubsidy(board)
            ? (vouchers?.Where(v => v.Month > GameMonth - 3 && v.Month <= GameMonth && v.Kind == StudioCashKind.Royalty &&
                int.TryParse(v.Source, out int quarter) && firm.ShippedModels.ContainsKey(quarter))
                .Sum(v => Math.Max(0, v.Amount)) ?? 0) / 3 + (firm.GameMediaIncome?.B01MonthlyHardware(GameMonth) ?? 0) : 0;
        return FixF13HardwarePricing.Minimum(cost, CompetitorConfig.Value.SafeMargin, studio?.Money ?? 0,
            Math.Max(1, firm.LastOrders / 3), recurring, firm.ShippedModels.Values.Sum(p => p.Players));
    }

    private void GuardRivalLaunchPrice(IndustryRivalFirm firm, IndustryHardwareProduct model)
    {
        var board = model.Blueprint with { Price = firm.Price };
        var quote = RivalBoardQuote(firm, board, model);
        double cost = (OwnRivalFab(firm) ? quote.FabInvoice : quote.FoundryInvoice) + LegacyAssemblyChipCost(model);
        double scale = quote.Retail / Math.Max(1, board.Price);
        firm.Price = Math.Max(firm.Price, RivalHardwarePriceFloor(firm, board, cost) / Math.Max(.01, scale));
        model.Blueprint.Price = firm.Price;
    }

    private static double RivalReducedPrice(IndustryRivalFirm firm, string move, double sustainable)
    {
        return Math.Min(firm.Price, Math.Max(sustainable, Math.Max(CompetitorConfig.Value.ActionPriceFloor(move), firm.Price * .93)));
    }

    private void ExposePlayerArchitecture(IndustryHardwareProduct product)
    {
        if (product?.FirstSale is not { Units: > 0, Month: >= 0 } sale || product.ShippedUnits <= 0 ||
            sale.Month > GameMonth || !ValidHardwareBlueprint(product.Blueprint) || product.Blueprint.Architecture > QualifiedHardwareGeneration) return;
        var board = product.Blueprint;
        // A new box, price, shrink or speed bin can contain the very same architecture.
        var first = Hardware.Products.Where(p => p.ShippedUnits > 0 && p.FirstSale != null &&
            p.Blueprint.SameCore(board) && p.Blueprint.MaskRevision == board.MaskRevision)
            .OrderBy(p => p.FirstSale.Month).ThenBy(p => p.Id).FirstOrDefault();
        if (first != product) return;
        string receipt = RivalHardwareId(product);
        QueueRivalDiffusion(receipt, null, product.FirstSale.Month, double.PositiveInfinity, board);
        // Research also observes the aggregate shipment later in this close. Retail firms already own this
        // receipt and publish the best realized architecture to the chart. Keep research's shipment counter.
        var tech = IndustryTech;
        if (board.Architecture >= tech.Generation &&
            MarketRivals.Firms.Any(f => IndependentRival(f) && f.Teardowns.Contains(receipt)))
            tech.LastExposedGeneration = Math.Max(tech.LastExposedGeneration, tech.Generation);
    }

    private void QueueRivalDiffusion(string id, string supplier, int firstShipment, double shippedPerformance, IndustryHardwareBlueprint board)
    {
        int quarter = firstShipment / 3;
        string core = $"core/{(supplier == null ? RivalPlayer : IndustryReplay.StudioKey(supplier))}/{board.Architecture}/{board.Risc}/{(int)board.Accelerator}/{board.MaskRevision}";
        double raw = HardwareQuote(board, 1, false).RawPerformance / HardwareEngineeringBalance.At("frequency", board.Vf);
        double architecture = Math.Min(shippedPerformance, raw);
        double visible = RivalArchitectureVisibility(board, firstShipment);
        if (supplier != null) RecordShippedRivalTechnology(id, supplier, firstShipment, board);
        foreach (var firm in MarketRivals.Firms.Where(f => f.Name != supplier && IndependentRival(f))) {
            if (firm.Teardowns.Contains(id) || !firm.Teardowns.Add(core)) continue;
            firm.Teardowns.Add(id);
            if (architecture <= firm.Performance) continue;
            string drawId = supplier != null && id.StartsWith(supplier + "/", StringComparison.Ordinal)
                ? IndustryReplay.StudioKey(supplier) + id[supplier.Length..] : id;
            int months = RivalTeardownMonths(quarter, drawId + IndustryReplay.StudioKey(firm.Name));
            // SDK maturity measures how much of the visible instruction design this team can implement.
            double decoded = visible * (.5 + .5 * firm.Sdk);
            double target = IndustryFrontierResearch.TeardownTarget(firm.Performance, architecture, decoded);
            firm.Diffusion.Add(new((firstShipment + months) / 3, target, id, firstShipment, firstShipment + months, firm.Performance, architecture));
        }
    }

    private int RivalTeardownMonths(int quarter, string sample) => 3 * (8 + RivalDraw(MarketRivals.Seed, quarter, sample, 5));

    private double RivalArchitectureVisibility(IndustryHardwareBlueprint board, int firstShipment)
    {
        return HardwareEngineeringArchitectureVisibility(board.Chiplet ? board with { FabTier = 3 } : board);
    }

    private void SettleRivalDiffusion()
    {
        foreach (var firm in MarketRivals.Firms.Where(IndependentRival)) {
            foreach (var copy in firm.Diffusion.Where(d => d.DueMonth < 0 || d.DueMonth <= GameMonth).ToArray()) {
                firm.Diffusion.Remove(copy);
                // Pre-receipt saves have anonymous midpoint promises, with no released model to substantiate them.
                if (copy.DueMonth < 0) continue;
                // The purchased evidence covers only the original architecture gap. It cannot
                // also make good an intervening loss of engineers or a slower replacement mask.
                double gain = copy.Performance - Math.Max(copy.Opening, firm.Performance);
                if (gain <= 0) continue;
                firm.Performance += gain;
                RivalReport(RivalQuarter, firm.Name, "result", "teardown", RivalQuarter, copy.Source, gain);
            }
        }
    }

    private void ObserveRivalProcessStaff()
    {
        var state = MarketRivals;
        var starts = Engineering.WaferStarts;
        int node = starts.Where(k => k.Value > state.ObservedOwnStarts.GetValueOrDefault(k.Key))
            .OrderByDescending(k => k.Value - state.ObservedOwnStarts.GetValueOrDefault(k.Key)).ThenBy(k => k.Key)
            .Select(k => k.Key).FirstOrDefault();
        if (state.ProcessStaffObserved && node > 0) {
            var staff = _empMgr.Employees;
            foreach (var e in staff.Where(e => e.IsHardwareEngineer && e.CanMentor && (StaffDepartment(e) == IndustryDepartment.Plant ||
                state.Scientists.Any(s => s.Employer == RivalPlayer && s.EmployeeId == e.Id && s.FoundrySpecialist))))
                state.ProcessStaff[e.Id] = new(node, staff.Count);
        }
        foreach (var row in starts) state.ObservedOwnStarts[row.Key] = row.Value;
        state.ProcessStaffObserved = true;
    }

    internal bool SettleRivalProcessHire(Employee employee, AIStudio buyer) => employee != null &&
        !_empMgr.Employees.Any(e => e.Id == employee.Id) && SettleRivalProcessAppointment(employee.Id, buyer);

    private bool SettleRivalProcessAppointment(int employeeId, AIStudio buyer)
    {
        if (!HasIndustryCampaign || buyer == null || !MarketRivals.ProcessStaff.TryGetValue(employeeId, out var experience) ||
            MarketRivals.Firms.Find(f => f.Name == buyer.Name && IndependentRival(f)) is not {} firm) return false;
        if (experience.Buyer.Length > 0) return experience.Buyer == buyer.Name;
        HardwareEngineeringProcessHire(firm, experience.Node, 1d / experience.Headcount);
        MarketRivals.ProcessStaff[employeeId] = experience with { Buyer = buyer.Name };
        return true;
    }

    private void HardwareEngineeringProcessHire(IndustryRivalFirm buyer, int node, double share)
    {
        double source = HardwareEngineeringPhysics.Density(node, Engineering.WaferStarts.GetValueOrDefault(node), false, false, 1);
        RecordCompetitorPoach(buyer.Name,RivalPlayer,source,"Fab");
        buyer.ProcessDensity[node] = HardwareEngineeringPhysics.Leak(RivalProcessDensity(buyer, node), source, share, false);
    }

}
