using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private IndustryHardwareState Hardware => Industry.Hardware ??= new();
    private const string HardwarePrefix = "industry.hardware.";
    private int FoundryEmbargoDelay => EngineeringEmbargo ? 2 : 0;
    private static string HardwareText(string key, params object[] args) => key == "campus.window.no_lines"
        ? Loc.Tr(key) + " · " + Loc.Tr("industry.hardware.IndustryTooling.Assembly")
        : args.Length == 0 ? Loc.Tr(HardwarePrefix + key) : Loc.TrF(HardwarePrefix + key, args);
    private double ExperimentalLineDepreciation => FrontierProject(Frontiers.Active)?.ConvertedLine?.Depreciation ?? 0;
    internal double IndustryHardwareMonthlyDepreciation => Hardware.Lines.Sum(l => l.Depreciation) + ExperimentalLineDepreciation + EngineeringDepreciation;
    private double IndustryPlantYield => LeadershipPlantYield *
        (1 + Math.Min(.12, .035 * Math.Log(1 + IndustryBudgetInvestment("plant") / 5000)));
    internal int QualifiedHardwareGeneration => HardwareGenerationAvailable(WorldTechnology.IsAvailable);
    private static int HardwareGenerationAvailable(Func<string, bool> available)
    {
        // The cartridge mapper resolves the address wall without qualifying a wider core.
        if (!available("wide")) return 1;
        int generation = 2;
        foreach (var wall in TechRoadmap.Walls)
            if (available("industry.wall." + wall.Id)) generation = Math.Max(generation, wall.Stage + 2);
        return generation;
    }
    private IndustryHardwareLimits HardwareLimits => ApplyIndustryFrontierHardware(new(QualifiedHardwareGeneration, Math.Clamp(1 + (int)(IndustryTech.ProcessMaturity / 16) + IndustryTech.WallsCleared / 2, 1, 8),
        IndustryTech.SdkEase, IndustryTech.CompilerMaturity / 100, IndustryTech.YieldMultiplier * IndustryPlantYield,
        (IndustryTech.BomCostMultiplier / IndustryTech.CartridgeMapperBomFactor) * IndustryDateBomFactor * IndustryCrisisMaterialFactor, IndustryTech.HeatMultiplier,
        IndustryTech.ComputeFactor(0), IndustryTech.EcosystemRetentionMultiplier));
    private IndustryHardwareQuote HardwareQuote(IndustryHardwareBlueprint b, double efficiency, bool cross) =>
        HardwareQuoteForBid(b, efficiency, cross, b.Bid);

    private IndustryHardwareQuote HardwareQuoteForBid(IndustryHardwareBlueprint b, double efficiency, bool cross, IndustryBid bid, IndustryHardwareLine line = null, bool officeDraft = false)
    {
        bool draft = officeDraft || ReferenceEquals(b, Hardware.Draft);
        var owner = draft ? null : Hardware.Products.Find(p => ReferenceEquals(p.Blueprint, b));
        if (draft) b = EngineeringDraft(b);
        b = NormalizeChipBoard(b);
        if (b.Slim) {
            // Existing saves can have a different draft compatibility choice on each Slim. The silicon
            // and translation contract belong to the full generation whose library the revision runs.
            var product = Hardware.Products.Find(p => ReferenceEquals(p.Blueprint, b));
            var generation = HardwareGeneration(product ?? PreviousHardware(b));
            if (generation != null) {
                b = b with { Compatibility = generation.Blueprint.Compatibility };
                cross = generation.CrossArchitecture;
            }
        }
        bool commercial = IndustryCommercialEdition(b);
        double subsidy = !commercial && IndustryHardwareDesign.IsPlatform(b.Form) ? IndustryCommerceSubsidy : 0;
        var limits = ApplyResearchToHardware(HardwareLimits, b.ChipId == null);
        if (b.Medium == IndustryMedium.Cartridge) limits = limits with { BomFactor = limits.BomFactor * IndustryTech.CartridgeMapperBomFactor };
        var quote = ProductionBoardQuote(b with { Bid = bid, Price = b.Price * (1 - subsidy) }, limits,
            Engineering.WaferStarts.GetValueOrDefault(b.Process), efficiency, cross, b.RiskProduction && (draft || GameMonth < owner?.RiskUntil),
            Engineering.Utilization, CourtD0(line ?? Hardware.Lines.Find(l => HardwareLineAvailable(l,b))),
            IndustryCommerceServiceStrength, IndustryCommerceDrmActive, EngineeringPhotonics ? .22 : 0, IndustryWallBroken("graphics") ? 1.4 : 1,
            Engineering.EcosystemFactor * (EngineeringRecentWall("memory", 30) ? .75 : 1), standardCostFactor: IndustryFormatBomFactor(b),
            restorationGrade: owner != null ? owner.TechRestorationGrade ?? 1 : BoardRestorationGrade(PlayerTechCompany, b));
        quote = ApplyPurchasedChipQuote(quote, b, PlayerTechCompany);
        quote = quote with { Performance = quote.Performance * EmpireShipmentPerformance };
        var supply = OpeningSnapshot?.Area(EngineeringFabRegion);
        if (supply is { ChipCostFactor: > 1 }) quote = quote with {
            FoundryInvoice = quote.FoundryInvoice * supply.ChipCostFactor,
            OutsourcedBom = quote.OutsourcedBom * supply.ChipCostFactor };
        quote = quote with { Nre = ResearchMaskPrice(quote.Nre, draft && EngineeringReusedMask(b), IndustryOsDesignCostFactor) };
        return commercial ? IndustryCommercialQuote(b, quote with { Alpha = 0 }) : quote;
    }
    private IndustryHardwareProduct PreviousHardware(IndustryHardwareBlueprint b) => Hardware.Products.LastOrDefault(p => p.Blueprint.Form == b.Form);
    private IndustryHardwareProduct HardwareGeneration(IndustryHardwareProduct p) => p?.Blueprint.Slim == true
        ? Hardware.Products.LastOrDefault(old => old.Id < p.Id && old.Blueprint.Form == p.Blueprint.Form && !old.Blueprint.Slim)
        : p;
    private double HardwareLaunchFatigue(IndustryHardwareBlueprint b, IndustryHardwareProduct previous, int month)
    {
        if (previous == null || !IndustryHardwareDesign.IsPlatform(b.Form)) return 0;
        var generation = HardwareGeneration(previous) ?? previous;
        if (b.Slim && b.SameCore(generation.Blueprint)) return 0;
        return IndustryHardwareDesign.Fatigue(month - (generation.FirstSale?.Month ?? generation.GenerationMonth));
    }
    private static bool HardwareCross(IndustryHardwareProduct old, IndustryHardwareBlueprint b) => old != null && !old.Blueprint.SameCore(b);
    // A proven wafer process or an independent hardware breakthrough can establish the equipment market.
    // The garage can prototype cartridge hardware and buy its first ordinary assembly line through normal work.
    private bool EquipmentMarketAvailable => WorldTechnology.IsAvailable("hardware_design") ||
        WorldTechnology.IsAvailable("industry.wall.address") || WorldTechnology.IsAvailable("wide") ||
        WorldTechnology.IsAvailable("fab.wafer_6in") ||
        WorldTechnology.IsAvailable("fab.wafer_8in") || WorldTechnology.IsAvailable("fab.wafer_12in") ||
        WorldTechnology.IsAvailable("fab.wafer_12in_advanced_package");
    private bool HardwareWorkshopReady => HasIndustryCampaign && (EquipmentMarketAvailable || Hardware.Products.Count > 0 ||
        Hardware.Lines.Count > 0 || _tutorialMgr?.FirstContractDelivered == true || _devMgr?.CompletedProjects.Count > 0 ||
        _software?.Library.Count > 0 || GeneralPurposeOs(CurrentOsImage));

    private bool HardwareFormReady(IndustryDevice form) => HardwareWorkshopReady && form switch {
        IndustryDevice.Desktop or IndustryDevice.Touch => GeneralPurposeOs(CurrentOsImage) && WorldTechnology.IsAvailable("os.Hal"),
        IndustryDevice.BaseStation => BaseStationTechnologyReady(QualifiedHardwareGeneration),
        IndustryDevice.Handheld => ShippedPortablePredecessor() != null,
        _ => Enum.IsDefined(form)
    };

    private static string AcceleratorTechnology(IndustryAccelerator accelerator) => accelerator switch {
        IndustryAccelerator.Graphics => "industry.wall.geometry", IndustryAccelerator.Tensor => "industry.wall.euv", _ => null
    };
    private static string MediumPrototypeTechnology(IndustryMedium medium) => medium switch {
        IndustryMedium.Disc => "disc", IndustryMedium.SolidState => "ssd",
        IndustryMedium.Disk => "industry.wall.bandwidth", _ => null
    };
    private bool HardwareMediumAvailable(IndustryMedium medium) => MediumAvailableAt(medium, WorldTechnology.IsAvailable);
    private static bool MediumAvailableAt(IndustryMedium medium, Func<string, bool> available) => Enum.IsDefined(medium) &&
        (medium == IndustryMedium.Cartridge || available("media." + medium) || available(MediumPrototypeTechnology(medium)) ||
         medium == IndustryMedium.Digital && available(FixedBroadbandTech) && available("net_v2"));

    private bool HasPlayerOpticalDemand => Hardware.Products.Any(p => !p.Retired && p.Blueprint.Medium == IndustryMedium.Disc &&
        (p.InTransit.Count > 0 || p.LastSale is { Orders: > 0 } sale && GameMonth - sale.Month is >= 0 and <= 1 ||
         p.Id == Engineering.DesignWinProduct && Engineering.DesignWinUntil > GameMonth));
    private bool OpticalLineInUse => !WorldTechnology.IsAvailable("media.Digital") || HasPlayerOpticalDemand;
    private bool HardwareToolingAvailable(IndustryTooling tooling) => tooling switch {
        IndustryTooling.Disc => HardwareMediumAvailable(IndustryMedium.Disc) && OpticalLineInUse,
        IndustryTooling.Assembly or IndustryTooling.Cartridge => true,
        _ => false
    };
    private bool HardwareLineAvailable(IndustryHardwareLine line, IndustryHardwareBlueprint b) => line.Fits(b) &&
        GameMonth >= line.RetoolUntil && (line.Tooling != IndustryTooling.Disc || OpticalLineInUse);
    private double HardwareEfficiency(IndustryHardwareBlueprint b) => Hardware.Lines.FirstOrDefault(l => HardwareLineAvailable(l, b))?.Efficiency ?? .85;
    // Each architecture has its own portable benchmark: one miniaturization cycle after its historical core.
    private static int PortableBenchmark(int architecture) => 10 + (architecture <= 1 ? NewCampaignStartYear :
        TechRoadmap.Walls[Math.Clamp(architecture - 2, 0, TechRoadmap.Walls.Length - 1)].Benchmark);
    private IndustryHardwareProduct ShippedPortablePredecessor() => Hardware.Products.LastOrDefault(p =>
        IndustryHardwareDesign.IsPlatform(p.Blueprint.Form) && p.ShippedUnits > 0);

    private IndustryHardwareProduct HardwareSource(IndustryHardwareBlueprint b)
    {
        if (b.Form == IndustryDevice.Handheld) return ShippedPortablePredecessor();
        if (b.Form != IndustryDevice.Home) return null;
        return Hardware.Products.LastOrDefault(p => p.Blueprint.Form == IndustryDevice.Arcade && p.ShippedUnits > 0 &&
            p.Blueprint.SameCore(b) && p.Blueprint.PhysicalProcessGrade <= b.PhysicalProcessGrade);
    }
    private string HardwareDesignError(IndustryHardwareBlueprint b, IndustryHardwareQuote quote, IndustryHardwareProduct previous)
    {
#if DEBUG
        if (b.Slim && !_slimCommissionProbeRan && OS.GetCmdlineUserArgs().Contains("--f01-slim-probe")) {
            _slimCommissionProbeRan = true;
            VerifySlimCommissionPrerequisite();
        }
#endif
        if (b.OfficeBuild is {} build && (!PC.Valid(build,WorldTechnology.IsAvailable) || AssemblyBoard(build).Form!=b.Form)) return "locked.tech";
        if (!HardwareFormReady(b.Form)) return "locked.form";
        if (!HardwareComponentsAvailable(b, PlayerTechCompany)) return "locked.tech";
        if (b.ChipId != null && !Hardware.Lines.Any(line => line.Fits(b))) return "campus.window.no_lines";
        var limits = HardwareLimits;
        string engineeringError = EngineeringDesignError(ReferenceEquals(b, Hardware.Draft) ? EngineeringDraft(b) : b);
        if (engineeringError.Length > 0) return engineeringError;
        if (IndustryHardwareDesign.IsGeneralPurpose(b.Form) &&
            (b.Preload is { } preload
                ? !PlayerHardwarePreloadAuthorized(b, "hw/" + Hardware.NextProductId, HomeRegion, preload)
                : !ExplicitBareHardware(b) && !IndustryGeneralPurposeDeviceReady(b))) return "locked.tech";
        if (!BaseStationInfrastructureReady(b) || b.Architecture < 1 || b.Architecture > limits.Architecture || b.Process < 1 || b.ChipId == null && b.Process > limits.Process || !b.ValidMask || b.Memory < 1 || b.Memory > HardwareEngineeringStack.MemoryTiers(b.Architecture) ||
            b.Risc && !WorldTechnology.IsAvailable("risc") || b.Asic && !WorldTechnology.IsAvailable("asic") ||
            AcceleratorTechnology(b.Accelerator) is string accelerator && !WorldTechnology.IsAvailable(accelerator) ||
            !b.Slim && b.Compatibility == IndustryCompatibility.Translation && !WorldTechnology.IsAvailable("compiler") ||
            !HardwareMediumAvailable(b.Medium)) return "locked.tech";
        if (!(b.Price >= 1 && b.Price <= HardwareRetailPriceMaximum)) return "locked.price";
        if (b.Slim && !SlimMatchesShippedOriginal(b, HardwareGeneration(previous))) return "locked.slim";
        if (b.Form == IndustryDevice.Handheld && HardwareSource(b) == null) return "locked.portable.source";
        if (!PreviewHardwareLaunchPrice(b, quote).Allowed) return "locked.price";
        return HardwareProductionError(b, quote);
    }

    private static bool SlimMatchesShippedOriginal(IndustryHardwareBlueprint b, IndustryHardwareProduct original) =>
        IndustryHardwareDesign.IsPlatform(b.Form) && original is { ShippedUnits: > 0 } && b.SameCore(original.Blueprint);

#if DEBUG
    private bool _slimCommissionProbeRan;

    private void VerifySlimCommissionPrerequisite()
    {
        var board = new IndustryHardwareBlueprint { Form = IndustryDevice.Home, Price = 799 };
        int originalId = Hardware.Products.Select(p => p.Id).DefaultIfEmpty().Max() + 1;
        var original = new IndustryHardwareProduct { Id = originalId, Blueprint = board, LaunchMonth = GameMonth, ShippedUnits = 1 };
        var latestSlim = new IndustryHardwareProduct { Id = originalId + 1, Blueprint = board with { Slim = true } };
        Hardware.Products.Add(original);
        Hardware.Products.Add(latestSlim);
        try {
            var slim = latestSlim.Blueprint;
            var quote = HardwareQuote(slim, HardwareEfficiency(slim), false);
            var originalQuote = HardwareQuote(board, HardwareEfficiency(board), false);
            if (HardwareDesignError(slim, quote, latestSlim) is { Length: > 0 })
                throw new InvalidOperationException("F01: same-core Slim rejected at the original's launch without age, process, or BOM gates.");
            var otherCore = slim with { Architecture = 2 };
            if (SlimMatchesShippedOriginal(otherCore, HardwareGeneration(latestSlim)))
                throw new InvalidOperationException("F01: a different-core Slim passed the commissioning prerequisite.");
            original.ShippedUnits = 0;
            if (SlimMatchesShippedOriginal(slim, HardwareGeneration(latestSlim)))
                throw new InvalidOperationException("F01: an unshipped original passed the commissioning prerequisite.");
            GD.Print($"F01_PASS same-core eligible: age=0 process={board.Process}->{slim.Process} BOM={originalQuote.UnitBom:F2}->{quote.UnitBom:F2}; different core and unshipped original rejected");
        } finally {
            Hardware.Products.Remove(latestSlim);
            Hardware.Products.Remove(original);
        }
    }
#endif

    private string HardwareProductionError(IndustryHardwareBlueprint b, IndustryHardwareQuote quote)
    {
        if (EngineeringPhotonics && EngineeringRecentWall("silicon", 24) && b.Form is IndustryDevice.Handheld or IndustryDevice.Touch) return "engineering.photonics";
        if (b.ChipId == null && quote.Wafer.GoodPerWafer <= 0 && quote.Foundry.GoodPerWafer <= 0) return "engineering.noDies";
        if (quote.ThermalBlocked) return "locked.heat";
        if (quote.VolumeBlocked) return "locked.volume";
        if (Hardware.Lines.Any(l => HardwareLineAvailable(l, b)) ? quote.CostBlocked : quote.OutsourcedBom > 1.65 * quote.Envelope.Price) return "locked.cost";
        return "";
    }

    private bool HasGeneralPurposeShipmentImage(IndustryHardwareProduct product)
    {
        var board = product.Blueprint;
        if (!GeneralPurposeBoard(board)) return false;
        if (!OsProduct.EmbeddedRevisions.TryGetValue(product.Id, out int revision) &&
            Hardware.Products.Find(p => p.Id == product.PredecessorId) is {} original && IsHardwareClearance(board, original))
            return HasGeneralPurposeShipmentImage(original);
        return Matches(OsProduct.DraftImage) || Matches(OsProduct.Release);

        bool Matches(IndustryOsRelease image) => GeneralPurposeOs(image) && image.Revision == revision &&
            image.Kernel == board.Kernel && image.Plugins == board.Plugins;
    }

    private const string HouseholdHdTech = "display.household_hd";

    private sealed record HouseholdShipment(IndustryHardwareBlueprint Board, string Company, int Month, string Receipt, int? FirstRetail = null, bool Cut = false);

    // The market measures HD headroom above the SD ceiling. Rate the shipped model at its
    // own specification so a later compiler, a rival's headline score or market adoption
    // itself cannot turn an old SD device into the first HD shipment.
    private static void RecordHouseholdHd(WorldTechState state, HouseholdShipment shipment)
    {
        if (shipment == null) return;
        var (board, company, month, receipt, firstRetail, cut) = shipment;
        if (!ValidHardwareBlueprint(board) || !UsesHouseholdDisplay(board) ||
            state.FirstEvidence(HouseholdHdTech) is { Month: int origin } && origin < month) return;

        bool KnownAtShipment(string id) => state.IsAvailable(id) && state.FirstEvidence(id) is {} proof &&
            (proof.Kind == WorldTechEvidenceKind.Snapshot || proof.Month <= (firstRetail ?? month));
        if (board.Architecture > HardwareGenerationAvailable(KnownAtShipment) ||
            board.Memory > HardwareEngineeringStack.MemoryTiers(board.Architecture) ||
            AcceleratorTechnology(board.Accelerator) is string accelerator && !KnownAtShipment(accelerator) ||
            !IndustryOperatingSystemState.ProfileFits(board.Kernel, board.Plugins, board.Plugins, board) ||
            board.Form == IndustryDevice.Desktop && !GeneralPurposeBoard(board) ||
            !WorldTechCatalog.PrerequisitesFor("device." + board.Form).All(KnownAtShipment) ||
            !WorldTechCatalog.PrerequisitesFor(HouseholdHdTech).All(KnownAtShipment)) return;
        foreach (var node in HardwareEngineeringBalance.Nodes.Value)
            if (board.Plugins.HasFlag(node.Flag) && !KnownAtShipment("os." + node.Id)) return;
        if (board.Risc && !KnownAtShipment("risc") || board.Asic && !KnownAtShipment("asic") ||
            board.Chiplet && !KnownAtShipment("chiplets") ||
            !board.Slim && board.Compatibility == IndustryCompatibility.Translation && !KnownAtShipment("compiler") ||
            !MediumAvailableAt(board.Medium, KnownAtShipment)) return;

        var limits = new IndustryHardwareLimits(board.Architecture, board.Process, 0, 0, 1);
        double performance = IndustryHardwareDesign.Quote(board, 0, 1, limits).Performance;
        if (cut) performance *= HardwareEngineeringBalance.Get("cutPerformanceFactor");
        if (performance > TechRoadmap.Balance.StandardDisplayPerformance)
            state.Record(new(HouseholdHdTech, company, WorldTechEvidenceKind.Actual, RivalProductSource, month, receipt));
    }

    private static HouseholdShipment PlayerHouseholdShipment(IndustryHardwareProduct product, IndustryHardwareSale sale, int month)
    {
        if (sale is not { Units: > 0, Month: >= 0 } || sale.Month < product.LaunchMonth || sale.Month > month ||
            product.PlayerUnits <= 0 || product.ShippedUnits < sale.Units || !UsesHouseholdDisplay(product.Blueprint)) return null;
        // If an old receipt omitted the split, only count installs that cannot possibly
        // belong to other shipments of this model.
        long players = sale.Players == 0 ? product.PlayerUnits - (product.ShippedUnits - sale.Units) : sale.Players;
        if (players <= 0 || players > sale.Units || players > product.PlayerUnits) return null;
        int modelMonth = product.FirstSale is { Month: >= 0, Units: > 0 } first ? first.Month : sale.Month;
        if (modelMonth < product.LaunchMonth || modelMonth > sale.Month) return null;
        bool cut = false;
        if (product.Blueprint.Binning) {
            var bins = product.BinBook.Months.GetValueOrDefault(sale.Month);
            if (bins == null || (long)bins.FlagSold + bins.Sold != sale.Units) return null;
            cut = players <= bins.Sold;
        }
        return new(product.Blueprint, PlayerTechCompany, sale.Month,
            FormattableString.Invariant($"hardware.shipment/{product.Id}/{sale.Month}"), modelMonth, cut);
    }

    private static bool ExplicitBareHardware(IndustryHardwareBlueprint board) => board.Form == IndustryDevice.Desktop &&
        !board.Workstation && board.Kernel == HardwareEngineeringKernel.Monitor && board.Plugins == HardwareEngineeringPlugin.None;

    private bool PlayerHardwarePreloadAuthorized(IndustryHardwareBlueprint board, string hardwareId, string region,
        IndustryHardwarePreload preload) => preload.HardwareTargetId == hardwareId &&
        OsBuyerChannels(MarketBuyer.Manufacturer).Contains(preload.Channel) &&
        CanShipWithOs(preload.SystemId, preload.MajorVersion, hardwareId, PlayerTechCompany, preload.Channel,
            new(region, MarketForm(board.Form).ToString(), "system"), board);

    private string HardwareFirstShipmentError(IndustryHardwareProduct product)
    {
        var board = product.Blueprint;
        if (!BaseStationInfrastructureReady(board)) return "locked.tech";
        if (IndustryHardwareDesign.IsGeneralPurpose(board.Form)) {
            string hardwareId = RivalHardwareId(product);
            bool legacy = WorldTechnology.IsAvailable("os.Hal") && HasGeneralPurposeShipmentImage(product);
            if (!OpeningRegionalRules.Regions.Any(region => {
                var preload = DealerShipmentPreload(product, hardwareId, PlayerTechCompany, region.Id);
                return preload == null ? ExplicitBareHardware(board) || legacy : PlayerHardwarePreloadAuthorized(board, hardwareId, region.Id, preload);
            })) return "locked.tech";
        }
        if (board.Form == IndustryDevice.Handheld && (ShippedPortablePredecessor() == null)) return "locked.portable.source";
        return HardwareProductionError(board, HardwareQuote(board, HardwareEfficiency(board), product.CrossArchitecture));
    }

    private bool HardwareSpend(double amount, string reason, string title = null) => amount >= 0 && _res.SpendMoney((float)amount, "industry_hardware", title, HardwarePrefix + "cash." + reason);
    private void HardwareEarn(double amount, string reason, string title = null) =>
        _res.EarnMoney((float)amount, "industry_hardware", title, HardwarePrefix + "cash." + reason,
            enjoinableShare: reason is "hardware" or "rental" ? 1 : 0);
    private bool CommissionHardware() => CommissionHardware(Hardware.Draft, Hardware.DraftName.Trim(), true);

    private bool CommissionHardware(IndustryHardwareBlueprint b, string name, bool fromDraft = false)
    {
        b = NormalizeChipBoard(b);
        if (AcquisitionBusinessBlockReason(EmpireKind.Hardware) != null || !b.ValidMask) return false;
        var previous = PreviousHardware(b);
        bool cross = HardwareCross(previous, b);
        var q = HardwareQuote(b, HardwareEfficiency(b), cross);
        if (name.Length is 0 or > 60 || Hardware.Products.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ||
            HardwareDesignError(b, q, previous).Length > 0 || q.Nre > _res.Money) return false;
        if (NeedsHardwareDateChoice(b))
        {
            RequestHardwareDateChoice("hardware/" + b.Form);
            return false;
        }
        if (!HardwareSpend(q.Nre, "engineering", name)) return false;
        b = NormalizeChipBoard(EngineeringDraft(b));
        if (b.Slim) b = b with { Compatibility = HardwareGeneration(previous).Blueprint.Compatibility };
        int launch = GameMonth + (b.ChipId == null ? EngineeringLaunchLead(b) : 1 + IndustryFirmwareExtraMonths);
        var p = new IndustryHardwareProduct { Id = Hardware.NextProductId, Name = name, Blueprint = b with { }, LaunchMonth = launch,
            PredecessorId = previous?.Id ?? 0, GenerationMonth = b.Slim ? previous.GenerationMonth : launch, CrossArchitecture = cross,
            SourceProductId = HardwareSource(b)?.Id ?? 0, PortableBenchmarkYear = b.Form == IndustryDevice.Handheld ? PortableBenchmark(b.Architecture) : 0,
            LaunchFatigue = HardwareLaunchFatigue(b, previous, launch), TechRestorationGrade = q.RestorationGrade };
        if (b.ChipId == null) EngineeringTapeout(p, q);
        Hardware.Products.Add(p);
        if (Intel.Find(0) is {} issuer && issuer.Promise is {} promise && promise.Product == "draft/"+name)
            issuer.Promise = promise with { Product = RivalHardwareId(p) };
        RecordIndustryOsHardware(p);
        if (fromDraft) Hardware.DraftName = "";
        RecordIndustryInvestment("architecture", q.Nre);
        if (HasIndustryCampaign && FirmwareUsesDates(b))
        {
            int digits = WorldTechnology.DateStandard(PlayerTechCompany, "hardware/" + b.Form) ?? Crisis.DateDigits;
            TrackDateAsset(Crisis.Assets, b.Form == IndustryDevice.Arcade ? "arcade" : "bios", "hw/" + p.Id, name, GameMonth, digits);
        }
        RecordIndustryMilestone("hw.first.design", HardwarePrefix + "first.design", name);
        RecordIndustryMilestone("hw.design/" + p.Id, HardwarePrefix + "milestone.design", name);
        return true;
    }

    private bool BuyHardwareLine(int? node = null)
    {
        int process = node ?? Hardware.Draft.Process;
        var quote = QuoteNewHardwareLine(process);
        if (!quote.Allowed) return false;
        if (EarlyFirmwareDate && (WorldTechnology.DateStandard(PlayerTechCompany, "hardware/PLC") ?? Crisis.DateDigits) == 0)
        {
            RequestHardwareDateChoice("hardware/PLC");
            return false;
        }
        double cost = quote.Cost;
        var line = new IndustryHardwareLine { Process = process, RetoolUntil = quote.OnlineMonth };
        if (!InvestInLine(line, cost)) return false;
        Hardware.Lines.Add(line);
        RecordIndustryInvestment("plant", cost);
        IndustryMonthlyDepreciation = (float)IndustryHardwareMonthlyDepreciation;
        RecordIndustryDateAsset("plc", "line/" + Hardware.Lines.Count, Hardware.Lines.Count.ToString());
        RecordIndustryMilestone("hw.line/" + Hardware.Lines.Count, HardwarePrefix + "milestone.line", Hardware.Lines.Count.ToString());
        return true;
    }
    private (bool Allowed, double Cost, int OnlineMonth, string Reason) QuoteNewHardwareLine(int process)
    {
        if (AcquisitionBusinessBlockReason(EmpireKind.Fab) != null || !HardwareWorkshopReady ||
            process < 1 || process > HardwareLimits.Process) return (false, 0, 0, Loc.Tr("fix.f13.invalid"));
        double cost = HardwareLinePrice(process);
        bool funded = cost <= _res.Money;
        return (funded, cost, GameMonth + HardwareEngineeringBalance.Int("f13LineBuildMonths"), funded ? "" : Loc.Tr("fix.f13.cash"));
    }

    private double HardwareLinePrice(int process) => IndustryHardwareFactory.LinePrice(IndustryEndlessRuleEnabled("fab_cost") ? Hardware.Lines.Count : 0, process);
    private bool UpgradeHardwareLine(IndustryHardwareLine line, int? node = null)
    {
        int process = node ?? Hardware.Draft.Process;
        double price = IndustryHardwareFactory.LinePrice(0, process) * .36;
        if (!Hardware.Lines.Contains(line) || process <= line.Process || process > HardwareLimits.Process || GameMonth < line.RetoolUntil || !InvestInLine(line, price)) return false;
        line.Process = process;
        line.RetoolUntil = GameMonth + HardwareEngineeringBalance.Int("f13NodeInstallMonths");
        RecordIndustryInvestment("plant", price);
        IndustryMonthlyDepreciation = (float)IndustryHardwareMonthlyDepreciation;
        return true;
    }

    private bool RetoolHardwareLine(IndustryHardwareLine line, IndustryTooling tooling)
    {
        if (!Hardware.Lines.Contains(line) || !Enum.IsDefined(tooling) || tooling == line.Tooling || GameMonth < line.RetoolUntil ||
            !HardwareToolingAvailable(tooling)) return false;
        double fee = IndustryHardwareFactory.LinePrice(0, line.Process) * .08;
        if (!InvestInLine(line, fee, opticalTooling: tooling == IndustryTooling.Disc)) return false;
        if (line.Tooling == IndustryTooling.Disc) RetireFrontierOpticalTooling(line);
        line.Tooling = tooling;
        line.RetoolUntil = GameMonth + 2;
        RecordIndustryInvestment("plant", fee);
        return true;
    }
    private double HardwareCatalog(IndustryDevice form)
    {
        Platform target = DevicePlatform(form);
        var games = _devMgr.ReleasedGameSources().Where(p => p.PlatformTarget == null && (p.Platform == Platform.All || p.Platform == target));
        double catalog = games.Sum(CatalogContribution);
        return Math.Min(1, Math.Log(1 + catalog) / 2);
    }
    private void RecordHardwareLineage(IndustryHardwareProduct p, IndustryHardwareQuote q)
    {
        var b = p.Blueprint;
        p.FirstShipmentBom = p.InventoryUnitBom;
        var source = Hardware.Products.Find(prior => prior.Id == p.SourceProductId);
        if (source == null || source.FirstSale == null || source.FirstSale.Month >= p.LaunchMonth || !source.Blueprint.SameCore(b)) return;
        if (b.Form == IndustryDevice.Home && source.Blueprint.Form == IndustryDevice.Arcade && p.FirstShipmentBom < source.FirstShipmentBom)
            RecordIndustryMilestone("hw.first.home-transfer", HardwarePrefix + "first.transfer", source.Name, p.Name);
        if (b.Form == IndustryDevice.Handheld && source.Blueprint.Form == IndustryDevice.Home && IndustryYear < p.PortableBenchmarkYear &&
            !q.ThermalBlocked && !q.VolumeBlocked && !q.CostBlocked)
            RecordIndustryMilestone("hw.first.early-handheld", HardwarePrefix + "first.handheld", source.Name, p.Name, (p.PortableBenchmarkYear - IndustryYear).ToString());
    }
    private int HardwareSegment(IndustryHardwareBlueprint blueprint) => IndustryCommercialEdition(blueprint) ? 3 :
        IndustryHardwareDesign.IsPlatform(blueprint.Form) ? 0 : blueprint.Form == IndustryDevice.Arcade ? 1 : blueprint.Form == IndustryDevice.Peripheral ? 4 : 2;

    private static string HardwareFabTechnology(int tier) => tier switch {
        0 => "fab.wafer_6in", 1 => "fab.wafer_8in", 2 => "fab.wafer_12in",
        3 => "fab.wafer_12in_advanced_package", _ => throw new ArgumentOutOfRangeException(nameof(tier))
    };

    private void RecordHardwareTechnology(string id, string owner, string source, string receipt)
    {
        if (!WorldTechnology.CanUse(owner, id))
            WorldTechnology.Record(new(id, owner, WorldTechEvidenceKind.Actual, source, GameMonth, receipt));
    }

    private void BuildPlayerHardwareBatch(IndustryHardwareProduct model, IndustryHardwareSale sale, int[] bids, IndustryHardwareCapacityPlan capacity,
        IndustryChipAllocationPriority phase, long openingBooked, long openingVendorBooked, RegionalFoundry supplier = null)
    {
        string componentOrder = PlayerAssemblyOrder(model);
        int limit = IndustryHardwareCapacityPlan.ComponentLimit(model, HardwareDevelopment, componentOrder);
        // Factory allocation expects the limit at the start of the model's production phases.
        if (limit != int.MaxValue) limit = (int)Math.Min(int.MaxValue, (long)limit + sale.Built + sale.External);
        limit = Math.Min(limit, (int)Math.Min(int.MaxValue, (long)model.F13Components.Available + sale.Built + sale.External));
        double openingCash = _res.Money;
        double priorCost = sale.ProductionCost;
        int priorUnits = sale.Built + sale.External;
        int lead = IndustryHardwareFactory.OwnLead;
        if (phase == IndustryChipAllocationPriority.Spot && supplier != null) lead = FoundrySpotLead(model, supplier, Engineering.PdkDelay);
        else if (phase == IndustryChipAllocationPriority.Contract) {
            var load = B08FoundryLoads(model);
            lead = (SpotFoundry(model.Blueprint, sale.Month, b08Load: load.Wafer,
                packageLoad: load.Packages)?.LeadMonths ?? lead) + Engineering.PdkDelay;
        }
        IndustryHardwareFactory.Build(Hardware, model, sale, bids, eff => ApplyProductionRamp(HardwareQuote(model.Blueprint, eff, model.CrossArchitecture), model),
            () => _res.Money, cost => HardwareSpend(cost, "production", model.Name), null,
            line => ApplyProductionRamp(HardwareQuoteForBid(model.Blueprint, 1, model.CrossArchitecture, model.Blueprint.Bid, line), model),
            RecordContractFoundryStarts,
            LineProductionFactor,
            demand => FillPlayerFoundryReservations(model, sale.Month, demand),
            (demand, wafer) => FillSpotFoundry(model, demand, wafer, supplier),
            lead,
            limit, capacity, phase, openingBooked, openingVendorBooked, units => TakeAssemblyChips(model, componentOrder, units),
            line => LatestFactoryReceipt([line])?.Region ?? EngineeringFabRegion,
            FindRivalFabRegion(Diplomacy.Foundry) ?? EngineeringFabRegion,
            (units, wafer) => B08LimitOwnedSilicon(PlayerTechCompany, model.Blueprint, units, wafer),
            wafers => B08DebitOwnedWafers(PlayerTechCompany, wafers));
        model.F13Components.Use(sale.Built + sale.External - priorUnits);
        sale.ProductionCost = priorCost + openingCash - _res.Money;
    }

    private void QueuePlayerHardwareSpot(IndustryHardwareProduct product, IndustryHardwareSale sale, int[] bids,
        IndustryHardwareCapacityPlan capacity, long openingBooked, long openingVendorBooked)
    {
        string key = CapacityKey(product);
        int bid = (int)product.Blueprint.Bid;
        int delay = Engineering.PdkDelay;
        int limit = IndustryHardwareCapacityPlan.ComponentLimit(product, HardwareDevelopment, PlayerAssemblyOrder(product));
        var load = B08FoundryLoads(product);
        QueueFoundrySpot(PlayerTechCompany, key, product, delay, CapacityRank(key), supplier =>
            product.F13Components.Available > 0 && bids[bid] > 0 && IndustryHardwareFactory.ExternalDemand(product, sale.Orders, sale.Built, openingBooked,
                openingVendorBooked, FoundrySpotLead(product, supplier, delay), limit) > sale.External,
            supplier => {
                if (supplier != null) BuildPlayerHardwareBatch(product, sale, bids, capacity, IndustryChipAllocationPriority.Spot,
                    openingBooked, openingVendorBooked, supplier);
            }, load.Wafer, load.Packages);
    }

    private void ReceiveIndustryFactoryStock(IndustryHardwareProduct product)
    {
        bool ownLot = product.InTransit.Any(lot => lot.OwnLine && lot.Units > 0 && lot.DueMonth <= GameMonth);
        int stock = product.Inventory;
        var intake = IndustryHardwareFactory.Receive(product, GameMonth);
        if (intake.Units > 0) PostFoundryIntake("player", EconomyArea(EngineeringFabRegion), product.Id, intake);
        int received = product.Inventory - stock;
        if (received <= 0) return;
        var board = product.Blueprint;
        RecordIndustryTechnologyProduction(board, received);
        string receipt = FormattableString.Invariant($"hardware.production/{product.Id}");
        RecordHardwareTechnology("media." + board.Medium, PlayerTechCompany, "hardware_production", receipt);
        if (ownLot && board.ChipId == null) {
            RecordHardwareTechnology(FormattableString.Invariant($"process.{board.NodeNm}nm"), PlayerTechCompany, "hardware_production", receipt);
            RecordHardwareTechnology(HardwareFabTechnology(board.FabTier), PlayerTechCompany, "hardware_production", receipt);
        }
    }
    private sealed record PlayerDirectFill(RegionalQuota Quota, int Orders, int Units, bool Court = false);

    private PlayerDirectFill[] SettlePlayerDirectShipment(IndustryHardwareProduct product, string hardwareId, string item,
        RegionalShelf shelf, int orders, int stock, string route, double unitPrice, Func<int, decimal> reserveCash = null,
        bool canObserveStockout = true)
    {
        var quotas = shelf?.Quotas.GetValueOrDefault(item);
        if (quotas == null || quotas.Count == 0)
            quotas = [new(null, orders, HomeRegion, RegionPrice(HomeRegion))];
        var demand = AllocateCompetitorStock(quotas.Select(row => row.Units).ToArray(), orders, GameMonth);
        for (int i = 0; i < demand.Length; i++)
            if (quotas[i].Area != null && DmRetailManaged(quotas[i].Region, item))
                demand[i] = DmRetailHardwareDemand(quotas[i].Region, item, demand[i], unitPrice * quotas[i].PriceRatio);
        var requested = AllocateCompetitorStock(demand, stock, GameMonth);
        if (canObserveStockout && MarketForm(product.Blueprint.Form) == MarketDeviceForm.Computer)
            for (int i = 0; i < demand.Length; i++)
                if (quotas[i].Area != null && requested[i] < demand[i] && DmRetailManaged(quotas[i].Region, item))
                    RecordDmUnitHardwareStockout(quotas[i].Region, item,
                        EcoGameSales.Cents(1, unitPrice * quotas[i].PriceRatio), demand[i], requested[i]);
#if DEBUG
        for (int i = 0; i < demand.Length; i++)
            if (quotas[i].Area != null && DmRetailManaged(quotas[i].Region, item) && demand[i] > 0)
                ObserveDmRetailInventory(DmExposureProductKind.Hardware, demand[i], requested[i]);
#endif
        var fills = new List<PlayerDirectFill>(quotas.Count + 1);
        for (int i = 0; i < quotas.Count; i++)
            if (demand[i] > 0) fills.Add(new(quotas[i], demand[i], requested[i]));
        int extra = Math.Max(0, orders - quotas.Sum(row => row.Units));
        if (extra > 0)
            fills.Add(new(new(null, extra, HomeRegion, RegionPrice(HomeRegion)), extra, Math.Min(extra, stock - requested.Sum()), true));

        // Home can contain both a regular quota and court overflow. The OS ledger expects one batch per region and route.
        int approved = 0;
        foreach (var group in Enumerable.Range(0, fills.Count).GroupBy(i => fills[i].Quota.Region)) {
            var indices = group.ToArray();
            var split = indices.Select(i => fills[i].Units).ToArray();
            int units = SettleHardwareShipmentPreload(product, hardwareId, PlayerTechCompany, group.Key, route, split.Sum(),
                reserveCash == null ? null : count => reserveCash(approved + count));
            var accepted = AllocateCompetitorStock(split, units, GameMonth);
            for (int i = 0; i < indices.Length; i++)
                fills[indices[i]] = fills[indices[i]] with { Units = accepted[i] };
            approved += units;
        }
        return fills.ToArray();
    }

    private double BookPlayerDirectShipment(IndustryHardwareProduct product, string hardwareId, string item,
        PlayerDirectFill[] fills, string route, IndustryHardwareQuote quote, double unitPrice, bool regional)
    {
        if (product.Blueprint.Workstation) {
            string receipt = "direct/" + item + "/" + route;
            double total = fills.Sum(row => unitPrice * row.Quota.PriceRatio * row.Units);
            if (total > 0 && !ChargeInstitution(receipt, total)) return 0;
        }
        double gross = 0;
        foreach (var row in fills) {
            var quota = row.Quota;
            string region = quota.Region;
            double localPrice = row.Court || quota.Area == null ? unitPrice * quota.PriceRatio :
                DmRetailHardwareCashPrice(region, item, unitPrice * quota.PriceRatio);
            double localGross = localPrice * row.Units;
            if (regional && !row.Court && row.Units > 0) {
                if (quota.Area == null) ChargeDeviceRetail(region, "direct/" + item, localGross);
                else {
                    BookDmRetailHardwarePayment(region, item, "direct/" + item, row.Units, localPrice);
                    DmRetailHardwareDelivered(region, item, route, row.Units, localPrice);
                }
            }
            gross += localGross - (double)F21BookRetail(null, region, localGross);
            if (regional) quota.Area?.RecordStockout(DistributionForm(product.Blueprint.Form), row.Orders - row.Units);
            PostEconomicSale("player", row.Court ? item + "/court" : item, EconomyArea(region), EconomyProduct(product.Blueprint),
                row.Orders, row.Units, localGross, intermediate: row.Court);
#if DEBUG
            if (regional && !row.Court && quota.Area != null && !DmRetailManaged(region, item))
                ObserveDmRetailLegacy(DmExposureProductKind.Hardware, row.Orders, row.Units);
#endif
        }
        double performance = quote.Performance * (route == "cut" ? HardwareEngineeringBalance.Get("cutPerformanceFactor") : 1);
        foreach (var group in fills.Where(row => row.Units > 0).GroupBy(row => row.Quota.Region)) {
            int units = group.Sum(row => row.Units);
            RecordHardwareSystemRetail(product, hardwareId, PlayerTechCompany, group.Key, route, units,
                performance, unitPrice * RegionPrice(group.Key));
            RecordHardwareWarranty(product, group.Key, units, quote);
        }
        return gross;
    }

    private void QueuePlayerDirectInstalls(RegionalShelf shelf, IndustryHardwareProduct product, IndustryHardwareSale sale,
        string item, PlayerDirectFill[] fills, int flagshipSold, int cutSold, bool cut)
    {
        if (shelf == null || fills.Length == 0) return;
        int month = GameMonth;
        shelf.Settle += () => {
            // Bundles may change the player split before the regional book closes.
            int cutPlayers = Math.Clamp((int)Math.Floor(cutSold * (1 - sale.Alpha)),
                Math.Max(0, sale.Players - flagshipSold), Math.Min(sale.Players, cutSold));
            var players = AllocateCompetitorStock(fills.Select(row => row.Quota.Area == null ? 0 : row.Units).ToArray(),
                cut ? cutPlayers : sale.Players - cutPlayers, month);
            for (int i = 0; i < fills.Length; i++)
                fills[i].Quota.Area?.Sell(month, item, DistributionForm(product.Blueprint.Form), players[i], MarketForm(product.Blueprint.Form));
        };
    }

    private void TickIndustryHardware()
    {
        if (!HasIndustryCampaign) return;
        var h = Hardware;
        if (h.LastMonth >= GameMonth) return;
        h.LastMonth = GameMonth;
        OpenPlayerHardwareService();
        AdvanceHardwareTapeouts();
        HardwareDevelopment.FoundryReductions.Clear();
        foreach (var contract in Engineering.FoundryCommitments) contract.Used = 0;
        if (!HardwareWorkshopReady) {
            foreach (var model in h.Products) model.F13Components.ReceiveContracts(GameMonth);
            Engineering.PdkDelay = FoundryEmbargoDelay + (OpeningSnapshot?.Area(EngineeringFabRegion).ExtraChipMonths ?? 0);
            int[] earlyBids = Enum.GetValues<IndustryBid>().Select(IndustryHardwareDesign.BidCapacity).ToArray();
            var earlyRequests = ProductionChipCapacityRequests();
            foreach (var phase in Enum.GetValues<IndustryChipAllocationPriority>())
                foreach (var request in CapacityOrder(earlyRequests.Where(r => r.Priority == phase), r => r.ContractUnits,
                    r => r.Relationship, r => CapacityRank(CapacityKey(r.Chip))))
                    BuildChipSupply(request, earlyBids);
            ClearFoundrySpot();
            CloseHardwareMonthWithoutPlayer();
            SettleFoundryCommitments();
            SettleHardwarePreloadRoyalties();
            // Rival bids and contracted deliveries are independent of the player's hardware desk.
            TickEquipmentAuctions();
            return;
        }
        RestoreClearanceRunout();
        EngineeringMonthStart();
        double production = HardwareProductionAvailability;
        bool opticalIdle = !OpticalLineInUse;
        double staffCapacity = IndustryEngineeringFactor;
        foreach (var line in h.Lines)
            IndustryHardwareFactory.PrepareLine(line, GameMonth, staffCapacity,
                line.Tooling == IndustryTooling.Disc && opticalIdle ? 0 : production);
        int[] bids = HardwareProductionBids(production);
        Engineering.PdkDelay = FoundryEmbargoDelay + (OpeningSnapshot?.Area(EngineeringFabRegion).ExtraChipMonths ?? 0);
        EngineeringFulfillDesignWin(bids);
        var chipRequests = ProductionChipCapacityRequests();
        foreach (var p in h.Products) p.BinBook.Receive(GameMonth);
        foreach (var retired in h.Products.Where(p => (p.Retired || p.F13Service.Incident != null || p.RespinDue > 0 || p.LaunchMonth > GameMonth) && p.InTransit.Count > 0)) ReceiveIndustryFactoryStock(retired);
        var ready = h.Products.Where(p => !p.Retired && p.F13Service.Incident == null && p.LaunchMonth <= GameMonth && p.RespinDue <= 0).ToArray();
        foreach (var p in ready) {
            if (p.PredecessorId > 0 && (p.ShippedUnits == 0 || p.Blueprint.Slim)) {
                // Old Slims keep their blueprint and shipments. Recalculate fatigue from the actual first sale.
                int first = p.FirstSale?.Month ?? (p.ShippedUnits > 0 ? p.LaunchMonth : GameMonth);
                p.LaunchFatigue = HardwareLaunchFatigue(p.Blueprint, h.Products.Find(prior => prior.Id == p.PredecessorId), first);
            }
            p.ClearanceError = p.ShippedUnits > 0 ? "" : HardwareFirstShipmentError(p);
            if (p.ClearanceError.Length > 0) ReceiveIndustryFactoryStock(p);
        }
        var active = ready.Where(p => p.ClearanceError.Length == 0).ToArray();
        var limits = HardwareLimits;
        var rivals = ReadRivalRetailShelf();
        var rivalGroups = rivals.ToLookup(sku => HardwareSegment(sku.Product.Blueprint));
        var rivalOrders = new RegionalShelf();
        foreach (var firm in MarketRivals.Firms) firm.MarketShare = 0;
        var era = MarketPeriodAt(GameMonth);
        long sold = 0;
        int platformPool = 0;
        double royaltyCatalog = ThirdPartyCatalog();
        var batches = new List<(int Segment, IndustryHardwareProduct Product, IndustryHardwareQuote Quote, double Catalog,
            IndustryHardwareOffer Offer, IndustryHardwareMarket Market, RegionalShelf Regional, IndustryHardwareSale Sale, long Booked, long VendorBooked)>();
        var cutPrices = new Dictionary<int, double>();
        var groups = active.OrderBy(p => p.Blueprint.Slim).ToLookup(p => HardwareSegment(p.Blueprint));
        double playerDemand = IndustryCommerceHardwareDemand;
        double ModelDemand(IndustryHardwareProduct product) => playerDemand *
            (ScopedDiplomacyInjunction(RivalPlayer, PlayerHardwareShipmentReceiptId(product.Id)) ? 1 - DipRule("freezeSalesLoss") : 1);
        foreach (int segment in groups.Select(g => g.Key).Union(rivalGroups.Select(g => g.Key)).Append(0).Distinct()) {
            var offers = rivalGroups[segment].SelectMany(sku => sku.Offers()).ToList();
            var listings = groups[segment].Select(p => {
                var q = HardwareQuote(p.Blueprint, HardwareEfficiency(p.Blueprint), p.CrossArchitecture);
                q = q with { Performance = q.Performance * p.F13Service.PerformanceFactor };
                double catalog = segment == 3 ? 0 : ModelCatalog(p);
                var offer = PlayerHardwareOffer(RivalHardwareId(p), p.Blueprint, q, limits, IndustryHardwareDesign.RemainingFatigue(p, GameMonth), catalog);
                return (p, q, catalog, offer);
            }).ToList();
            offers.AddRange(listings.Select(x => x.offer));
            foreach (var (device, quote, _, flagship) in listings.Where(x => x.p.Blueprint.Binning && x.p.BinBook.Listed)) {
                var cut = EngineeringCutOffer(flagship, device, quote);
                cutPrices[device.Id] = cut.PriceRatio * quote.Envelope.Price;
                offers.Add(cut);
            }
            var (market, regional) = QuoteHardwareSegment(segment, offers, rivalGroups[segment], rivalOrders, era);
            if (segment == 0) platformPool = market.PerformancePool + market.ExperiencePool;
            foreach (var (p, q, catalog, offer) in listings) {
                var share = market.Shares[offer.Id];
                var s = new IndustryHardwareSale { Month = GameMonth, PerformancePool = market.PerformancePool, ExperiencePool = market.ExperiencePool,
                    PerformanceShare = share.Performance, ExperienceShare = share.Experience, PerformanceWait = market.Wait.Performance, ExperienceWait = market.Wait.Experience,
                    Orders = regional?.Orders(offer.Id) ?? market.Orders(offer.Id) };
                IndustryHardwareMarkets.Attribute(s, offers, offer, limits.Sdk * q.Retention, IndustryYear, era);
                s.Orders = (int)(CourtDemand(p.Blueprint.Form,s.Orders) * ModelDemand(p));
                if (p.Blueprint.Workstation) s.Orders = Math.Min(s.Orders, regional?.Orders(offer.Id) ?? market.Orders(offer.Id));
                if (regional == null && !HardwareSafetyMarketOpen(p, HomeRegion)) s.Orders = 0;
                if (regional != null && s.Orders > regional.Orders(offer.Id) && !HardwareSafetyMarketOpen(p, HomeRegion))
                    s.Orders = regional.Orders(offer.Id);
                if (opticalIdle && p.Blueprint.Medium == IndustryMedium.Disc && s.Orders > 0) {
                    // These lines were fully reserved at month open. The first real order restores their capacity.
                    foreach (var line in h.Lines.Where(l => l.Tooling == IndustryTooling.Disc))
                        IndustryHardwareFactory.PrepareLine(line, GameMonth, staffCapacity, production);
                    opticalIdle = false;
                }
                ReceiveIndustryFactoryStock(p);
                batches.Add((segment, p, q, catalog, offer, market, regional, s, p.InTransit.Sum(l => (long)l.Units),
                    p.InTransit.Where(l => !l.OwnLine).Sum(l => (long)l.Units)));
            }
        }

        var capacity = new IndustryHardwareCapacityPlan(h.Lines.Select(line => IndustryHardwareCapacityPlan.LineUnits(line, LineProductionFactor(line))));
        var productionBatches = batches.Where(batch => !batch.Product.Runout).ToArray();
        foreach (var batch in productionBatches)
            OpenAssemblySupply(batch.Product, batch.Sale.Orders, EngineeringFabRegion);
        foreach (var model in h.Products) model.F13Components.ReceiveContracts(GameMonth);
        foreach (var batch in productionBatches.OrderBy(b => IndustryHardwareCapacityPlan.ModelPriority(b.Product)).ThenBy(b => b.Product.Id))
            BalanceAssemblySupply(batch.Product, EngineeringFabRegion);
        foreach (var phase in Enum.GetValues<IndustryChipAllocationPriority>()) {
            var work = new List<(string Key, int ContractUnits, double Relationship, Action Produce)>();
            foreach (var request in chipRequests.Where(r => r.Priority == phase))
                work.Add((CapacityKey(request.Chip), request.ContractUnits, request.Relationship, () => BuildChipSupply(request, bids)));
            foreach (var batch in productionBatches.Where(b => phase is IndustryChipAllocationPriority.Contract or IndustryChipAllocationPriority.Spot
                ? b.Product.Overflow && b.Product.Blueprint.ChipId == null : IndustryHardwareCapacityPlan.ModelPriority(b.Product) == phase)) {
                if (phase == IndustryChipAllocationPriority.Spot) {
                    QueuePlayerHardwareSpot(batch.Product, batch.Sale, bids, capacity, batch.Booked, batch.VendorBooked);
                    continue;
                }
                work.Add((CapacityKey(batch.Product), 0, 0,
                    () => BuildPlayerHardwareBatch(batch.Product, batch.Sale, bids, capacity, phase, batch.Booked, batch.VendorBooked)));
            }
            foreach (var batch in CapacityOrder(work, b => b.ContractUnits, b => b.Relationship, b => CapacityRank(b.Key)))
                batch.Produce();
        }
        ClearFoundrySpot();

        var madeByProduct = new Dictionary<WorldEconomy.Product, long>();
        foreach (var (segment, p, q, catalog, offer, market, regional, s, _, _) in batches) {
            if (!p.Runout && p.Blueprint.ChipId != null)
                QueueAssemblyComponents(p, PlayerAssemblyOrder(p), PlayerTechCompany, s.Orders);
            var productType = EconomyProduct(p.Blueprint);
            madeByProduct[productType] = madeByProduct.GetValueOrDefault(productType) + s.Built;
            var flagship = SettlePlayerDirectShipment(p, offer.Id, offer.Id, regional, s.Orders, p.Inventory, "direct", q.Retail);
            int flagshipOrders = flagship.Sum(row => row.Orders);
            s.Orders = flagship.Sum(row => row.Units);
            IndustryHardwareMarkets.Sell(p, s, q, royaltyCatalog, limits.Sdk, 4, segment == 3);
            s.Orders = flagshipOrders;
            int flagshipSold = s.Units;
            int cutSold = 0;
            PlayerDirectFill[] cutShipment = [];
            B08RecordHardwareStockout(segment, flagshipOrders - flagshipSold, p.Blueprint);
            double flagshipGross = BookPlayerDirectShipment(p, offer.Id, offer.Id, flagship, "direct", q, q.Retail, segment == 0);
            s.HardwareGross = flagshipGross;
            if (p.Blueprint.Binning) {
                var book = p.BinBook;
                string cutId = EngineeringCutId(offer.Id);
                int cutOrders = book.Listed ? regional?.Orders(cutId) ?? market.Orders(cutId) : 0;
                cutOrders = (int)(CourtDemand(p.Blueprint.Form, cutOrders) * ModelDemand(p));
                if (p.Blueprint.Workstation && book.Listed) cutOrders = Math.Min(cutOrders, regional?.Orders(cutId) ?? market.Orders(cutId));
                if (regional == null && !HardwareSafetyMarketOpen(p, HomeRegion)) cutOrders = 0;
                if (regional != null && cutOrders > regional.Orders(cutId) && !HardwareSafetyMarketOpen(p, HomeRegion))
                    cutOrders = regional.Orders(cutId);
                double finishing = HardwareEngineeringBalance.Get("cutVariableCost");
                cutShipment = SettlePlayerDirectShipment(p, offer.Id, cutId, regional, cutOrders,
                    finishing > 0 ? book.Stock : 0, "cut", cutPrices.GetValueOrDefault(p.Id, p.Blueprint.CutPrice),
                    units => (decimal)(units * finishing), canObserveStockout: finishing > 0);
                int approvedCut = cutShipment.Sum(row => row.Units);
                // Full finishing was reserved against exact cash before licensing each regional batch.
                cutSold = IndustryHardwareMarkets.SellCut(p, s, q, approvedCut, segment == 3, () => double.MaxValue,
                    cost => _res.PostExactCorporateCash(-(decimal)cost, "industry_hardware", HardwarePrefix + "cash.production"),
                    _ => { }, cutPrices.GetValueOrDefault(p.Id, p.Blueprint.CutPrice));
                cutOrders = cutShipment.Sum(row => row.Orders);
                int unapprovedCut = cutOrders - approvedCut;
                var cut = book.At(GameMonth);
                cut.Orders += unapprovedCut;
                s.CutOrders = cutOrders;
                s.Orders += unapprovedCut;
                B08RecordHardwareStockout(segment, cutOrders - cutSold, p.Blueprint);
                if (cutOrders > 0) {
                    cut.Gross = BookPlayerDirectShipment(p, offer.Id, cutId, cutShipment, "cut", q, cut.Price, segment == 0);
                    if (cutSold > 0) {
                        cut.Price = cut.Gross / cutSold;
                        HardwareEarn(cut.Gross, "hardware", p.Name + " / CUT");
                    }
                    s.HardwareGross = flagshipGross + cut.Gross;
                }
            }
            if (segment == 0) {
                QueuePlayerDirectInstalls(regional, p, s, offer.Id, flagship, flagshipSold, cutSold, false);
                QueuePlayerDirectInstalls(regional, p, s, EngineeringCutId(offer.Id), cutShipment, flagshipSold, cutSold, true);
            }
            int gifts = BundleClaims(p, s, false);
            if (gifts > 0) {
                FulfillBundle(p, gifts);

            }
            EngineeringRoyalties(p, s);
            B08BookHardwarePatentRevenue(p, s.HardwareGross);
            IndustryHardwareFactory.AgeStock(p, s);
            if (p.Runout && !p.Retired && p.Inventory == 0 && p.InTransit.Count == 0 && p.BinBook.Stock == 0 && p.BinBook.Pending.Count == 0)
            {
                p.Retired = true;
                if (p.FirstSale is { } first && first.Month < GameMonth && p.ShippedUnits > 0 &&
                    HardwareRetailInBothMonths(b => b.Form == p.Blueprint.Form && b.Architecture > p.Blueprint.Architecture,
                        GameMonth - 2, GameMonth - 1))
                    RecordInboxItem(InboxEventKind.MarketObsolescence, FormattableString.Invariant($"baseline:hardware/{p.Id}"), p.Name);
            }
            if (s.Units == 0) continue;
            if (flagshipSold > 0) {
                double cashBefore = _res.Money;
                HardwareEarn(flagshipGross, "hardware", p.Name);
                s.HardwareGross += _res.Money - cashBefore - flagshipGross;
            }
            h.ProcessShipments[p.Blueprint.LearningKey] = h.Experience(p.Blueprint) + s.Units;
            h.PeakPerformance = Math.Max(h.PeakPerformance, q.Performance);
            if (segment == 0) sold += s.Units;
            if (p.ShippedUnits == s.Units) {
                p.FirstSale = s;
                RecordPlayerFirstHardwareShipmentEvidence(WorldTechnology, p, GameMonth);
                RecordCompetitorShipment(RivalPlayer,RivalHardwareId(p),q.Performance);
                RecordHardwareLineage(p, q);
                RecordIndustryArchiveHardware(p, q);
                if (Distribution.Platform == "closed" && p.CrossArchitecture && p.Blueprint.Form is IndustryDevice.Home or IndustryDevice.Handheld &&
                    h.Products.Find(old => old.Id == p.PredecessorId) is { PlayerUnits: > 0 } predecessor)
                {
                    double exposed = predecessor.PlayerUnits / Math.Max(1d, CommerceInstalls);
                    double retained = 1 - exposed * (1 - Math.Min(1, q.Retention));
                    Distribution.Accounts *= retained;
                    Distribution.Entitlements *= retained;
                }
                RecordIndustryRivalHardware(RivalHardwareId(p), q.Performance, q.Retail, limits.Sdk, catalog);
                RecordIndustryMilestone("hw.ship/" + p.Id, HardwarePrefix + "milestone.ship", p.Name);
                QueueIndustryInbox(new("hardware-first", s.Month, p.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
            RecordHouseholdHd(WorldTechnology, PlayerHouseholdShipment(p, s, GameMonth));
        }
        var capacityByProduct = new Dictionary<WorldEconomy.Product, long>();
        for (int i = 0; i < h.Lines.Count; i++) {
            var line = h.Lines[i];
            var compatible = productionBatches.Where(b => line.Fits(b.Product.Blueprint)).Select(b => EconomyProduct(b.Product.Blueprint)).Distinct().ToArray();
            if (compatible.Length == 1) capacityByProduct[compatible[0]] = capacityByProduct.GetValueOrDefault(compatible[0]) + capacity.Remaining[i];
        }
        CloseRivalRetailMonth(rivals, rivalOrders);
        CheckFieldDefect(h.Products, MarketRivals.Seed, true);
        SettleHardwarePreloadRoyalties();
        foreach(var productType in capacityByProduct.Keys.Union(madeByProduct.Keys).Order()) {
            long made=madeByProduct.GetValueOrDefault(productType);
            PostEconomy(GameMonth,"player","factory",productType.ToString(),EconomyHome,new WorldEconomy.Goods(productType,made + capacityByProduct.GetValueOrDefault(productType),made));
        }
        foreach (var p in h.Products.Where(p => p.FirstSale != null && p.LastSale.Month != GameMonth && IndustryHardwareDesign.IsPlatform(p.Blueprint.Form) && !IndustryCommercialEdition(p.Blueprint))) {
            var q = HardwareQuote(p.Blueprint, 1, p.CrossArchitecture);
            var receipt = new IndustryHardwareSale { Month = GameMonth, Beta = q.Beta, Tie = royaltyCatalog * (1 + 2 * limits.Sdk) * q.Retention };
            EngineeringRoyalties(p, receipt);
            p.LastSale = receipt;
        }
        double previousShare = h.LastMarketShare;
        h.LastMarketShare = sold / (double)Math.Max(1, platformPool);
        if (previousShare != h.LastMarketShare)
            RecordInboxItem(InboxEventKind.MarketShare, "baseline:hardware-share", Founder.CompanyName,
                detail: $"{previousShare:P1} → {h.LastMarketShare:P1}");
        RecordIndustryTechnologyShipments(h.ShippedUnits, h.Products.Where(p => p.ShippedUnits > 0).Select(p => p.Blueprint.Architecture).DefaultIfEmpty().Max());
        IndustryMonthlyDepreciation = (float)IndustryHardwareMonthlyDepreciation;
        IndustryHardwareFactory.CloseLines(h, () => _res.Money, cost => HardwareSpend(cost, "depreciation"),
            income => HardwareEarn(income, "rental"), capacity.Remaining);
        foreach (var line in h.Lines) PostPlayerFabActivity(line);
        EngineeringMonthEnd();
    }
}
