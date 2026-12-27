using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class IndustryCampaignData
{
    public IndustryOperatingSystemState OperatingSystem { get; set; } = new();
}

public partial class GameManager
{
    private static Lazy<IndustryOsRules> OsBalance = new(() => IndustryOsRules.Read(
        Godot.FileAccess.GetFileAsString("res://scripts/HardwareEngineering/hw_os_balance.json")));
    private IndustryOperatingSystemState OsProduct => Industry.OperatingSystem;
    private double OsToolGrade(string hook) => HasIndustryCampaign ? Empire.SoftwareHookGrade(EmpireRules.Value, hook) : 0;

    internal static void ValidateIndustryOperatingSystem(IndustryCampaignData state, int month)
    {
        if (state.OperatingSystem == null) throw new JsonException("Null operating system product");
        state.OperatingSystem.Validate(month);
    }

    private void ReconcileLegacyOsDivestiture()
    {
        if (OsProduct.LastTransferredRevision > 0 || OsProduct.Release is not { } release || Empire.Has(EmpireKind.OS)) return;
        var candidates = MarketRivals.Firms.SelectMany(firm => firm.EmpireHoldings.Select((holding, index) => (firm, holding, index)))
            .Where(candidate => candidate.holding.Kind == EmpireKind.OS && candidate.holding.Month > release.Month &&
                candidate.holding.OperatingSystemRights == null)
            .Take(2).ToArray();
        if (candidates.Length != 1) return;
        var (buyer, holding, index) = candidates[0];
        buyer.EmpireHoldings[index] = holding with { OperatingSystemRights = OsProduct.TransferRights(out double collectedFees) };
        if (collectedFees > 0) _res.EarnMoney((float)collectedFees, "engine_license", null, "industry.os.cash.oem");
    }

    internal static (double Cpu, double Ram) IndustryOsKernelOverhead(IndustryHardwareBlueprint board, HardwareEngineeringPlugin enabled, double physicalMb) =>
        OsBalance.Value.Overhead(board, enabled, physicalMb);

    internal (double Cpu, double Ram)? HardwarePreloadOverhead(IndustryHardwareBlueprint board)
    {
        if (board?.Preload is not { } preload || preload.Channel == OsDistributionChannel.Retail ||
            string.IsNullOrWhiteSpace(preload.HardwareTargetId)) return null;
        var product = OsProjects?.FindProduct(preload.SystemId);
        var version = product?.FindVersion(preload.MajorVersion);
        var quality = version != null && version.ReleasedMonth <= GameMonth
            ? product.QualityOnHardware(preload.HardwareTargetId, preload.MajorVersion) : null;
        if (quality == null || !OsQuality.IsScore(quality.Performance)) return null;

        var baseline = IndustryOsKernelOverhead(board, HardwareEngineeringStack.Supported(board, board.Plugins),
            HardwareEngineeringStack.MemoryMb(board));
        // A higher performance score improves efficiency while retaining the costs of the hardware's configured OS features.
        double resourceFactor = 1 - quality.Performance / 200;
        return (baseline.Cpu * resourceFactor, baseline.Ram * resourceFactor);
    }

    private bool _osPaymentInProgress;
    private bool OsPay(double amount)
    {
        if (_osPaymentInProgress || amount > _res.Money) return false;
        _osPaymentInProgress = true;
        try { return _res.SpendMoney((float)amount, "software_production"); }
        finally { _osPaymentInProgress = false; }
    }
    private bool OsHardwareReady(IndustryHardwareBlueprint b) =>
        b.Architecture <= QualifiedHardwareGeneration && b.Memory <= HardwareEngineeringStack.MemoryTiers(b.Architecture) &&
        b.Process <= HardwareLimits.Process && (!b.Asic || WorldTechnology.IsAvailable("asic")) &&
        (!b.Risc || WorldTechnology.IsAvailable("risc")) &&
        (AcceleratorTechnology(b.Accelerator) is not string accelerator || WorldTechnology.IsAvailable(accelerator));
    internal static HardwareEngineeringPlugin PlayerKernelPlugins(WorldTechState world)
    {
        var plugins = HardwareEngineeringPlugin.None;
        foreach (var node in HardwareEngineeringBalance.Nodes.Value)
            if (world.IsAvailable(node.TechnologyId) && world.CanUse(PlayerTechCompany, node.TechnologyId)) plugins |= node.Flag;
        return plugins;
    }

    private bool KernelPrerequisitesAvailable(HardwareEngineeringNode node) =>
        WorldTechCatalog.PrerequisitesFor(node.TechnologyId) is {} required && required.All(WorldTechnology.IsAvailable);

    private bool OsResearchQualified(HardwareEngineeringNode node, IndustryHardwareBlueprint board) =>
        Engineering.ResearchDue < 0 && !WorldTechnology.CanUse(PlayerTechCompany, node.TechnologyId) && KernelPrerequisitesAvailable(node) &&
        (node.Flag is not (HardwareEngineeringPlugin.Preempt or HardwareEngineeringPlugin.Hal) || QualifiedHardwareGeneration >= 2) &&
        HardwareEngineeringStack.HasCap(board, node.Cap);

    private bool OsCanResearch(HardwareEngineeringNode node, IndustryHardwareBlueprint board) =>
        !HasIndustryCampaign && OsResearchQualified(node,board) && _res.Money >= HardwareEngineeringBalance.Get("osResearchCost");

    private bool OsResearch(HardwareEngineeringNode node, IndustryHardwareBlueprint board)
    {
        if (ModDecisionReadOnly || !OsCanResearch(node, board) || !OsPay(HardwareEngineeringBalance.Get("osResearchCost"))) return false;
        return BeginPortfolioOsResearch(node,board);
    }

    private bool BeginPortfolioOsResearch(HardwareEngineeringNode node, IndustryHardwareBlueprint board)
    {
        if (AcquisitionBusinessBlockReason(EmpireKind.OS) != null || !OsResearchQualified(node,board)) return false;
        var e = Engineering;
        e.ResearchId = node.Id;
        var rules = OsBalance.Value;
        bool validationCase = _devMgr.Projects.Any(p => !p.IsReleased && (node.Flag switch {
            HardwareEngineeringPlugin.Paging or HardwareEngineeringPlugin.Wide => p.MemoryOverLimit,
            HardwareEngineeringPlugin.Preempt or HardwareEngineeringPlugin.Smp => p.FpsBelowTarget,
            HardwareEngineeringPlugin.Graphics or HardwareEngineeringPlugin.Hal or HardwareEngineeringPlugin.Sandbox => p.PostRelease == PostReleaseType.Port,
            _ => false }));
        int months = rules.Features[node.Id].Months + e.AbiDepth / rules.LayersPerDelay;
        e.ResearchDue = GameMonth + Math.Max(1, months - (validationCase ? rules.ProjectValidationCredit : 0));
        return true;
    }

    partial void RecordIndustryKernelCompletion(HardwareEngineeringPlugin plugin, int month);

    // The hardware factory normally advances this same saved research/ABI clock. The
    // standalone lab also runs during the opening years, before the factory is available.
    private void AdvanceOperatingSystemKernel()
    {
        if (OsProduct.KernelMonth >= GameMonth) return;
        OsProduct.KernelMonth = GameMonth;
        var e = Engineering;
        var r = OsBalance.Value;
        if (e.ResearchDue >= 0 && GameMonth >= e.ResearchDue) {
            var plugin = Enum.Parse<HardwareEngineeringPlugin>(e.ResearchId);
            RecordIndustryKernelCompletion(plugin, GameMonth);
            e.ResearchId = "";
            e.ResearchDue = -1;
        }
        int generation = QualifiedHardwareGeneration;
        if (e.LastAbiMonth < 0) { e.LastAbiMonth = GameMonth; e.LastOsGeneration = generation; }
        bool hasPlayerKernel = PlayerKernelPlugins(WorldTechnology) != HardwareEngineeringPlugin.None;
        if (e.Abi == HardwareEngineeringAbi.Preserve && hasPlayerKernel)
            e.AbiDepth = Math.Clamp(e.AbiDepth + Math.Max(0, generation - e.LastOsGeneration), 0, r.AbiDepthLimit);
        // A legacy save may already have paid for more generations than the current world has qualified.
        e.LastOsGeneration = Math.Max(e.LastOsGeneration, generation);
        if (e.Abi == HardwareEngineeringAbi.Sunset && hasPlayerKernel && GameMonth - e.LastAbiMonth >= HardwareEngineeringBalance.Int("abiInterval")) {
            e.AbiDepth = 0;
            e.LastAbiMonth = GameMonth;
            e.EcosystemFactor *= r.BreakRetention;
            Distribution.Accounts *= r.BreakRetention;
            _devMgr.PublisherReputation = Math.Max(0, _devMgr.PublisherReputation - (float)r.BreakBrandLoss);
        }
        e.EcosystemFactor = Math.Min(1, e.EcosystemFactor + r.ShimRecovery);
    }

    private void SettleIndustryOperatingSystem(int? lastObservedBeforeGap = null)
    {
        var os = OsProduct;
        if (!HasIndustryCampaign || GameMonth <= os.LastMonth) return;
        // Book incoming shipments at the ABI and bundle in force before this close.
        ObserveOperatingSystemContracts();
        SettleTransferredOemContracts();
        AdvanceOperatingSystemKernel();
        if (Engineering.Abi == HardwareEngineeringAbi.Sunset && Engineering.LastAbiMonth == GameMonth && os.Release is {} previous && previous.Month < GameMonth) {
            os.DriverGeneration++;
            os.LicensedBase *= OsBalance.Value.BreakRetention;
            os.ServiceBase *= OsBalance.Value.BreakRetention;
            Empire.LockIn *= OsBalance.Value.BreakRetention;
        }
        // Rival shipments are committed by the quarter closer after Finance. The next
        // market close sees the increase once, even across saves and model replacements.
        var r = OsBalance.Value;
        bool services = Empire.Has(EmpireKind.Store) || Empire.CloudStage > 0 || OsToolGrade("workflow") > 0;
        var t = os.Close(GameMonth, r, services, Empire.Antitrust, out double pressure, lastObservedBeforeGap, legacyReview: !UsesUnifiedPressureAntitrust);
        if (t == null) return;
        if (t.Royalties > 0) _res.EarnMoney((float)t.Royalties, "engine_license", null, "industry.os.cash.oem");
        if (t.Services > 0) _res.EarnMoney((float)t.Services, "software", null, "industry.os.cash.services", enjoinableShare: 1);
        Empire.Antitrust = Math.Min(1, Empire.Antitrust + pressure);
        if (t.Installs > 0) {
            double delta = (t.Installs - 2 * t.Forked) / (KernelRules.ReferenceUsers + os.LicensedBase + os.ForkBase + os.ServiceBase);
            Empire.LockIn = Math.Clamp(Empire.LockIn + delta, 0, 1);
        }
    }

    private double OsAdoptionBonus()
    {
        if (OsProduct.Drivers.Count == 0) return 0;
        var r = OsBalance.Value;
        double grade = Math.Max(OsToolGrade("workflow"), Math.Max(OsToolGrade("transactions"), OsToolGrade("format")));
        double bonus = r.EnterpriseAdoption * grade;
        return OsProduct.Release != null && _devMgr.ReleasedGameSources().Any(p => IsIndustryToolchainFlagship(p) && OsSignedTarget(p.PlatformTarget)) ? bonus + r.ProjectAdoption : bonus;
    }
    private void ObserveOperatingSystemContracts()
    {
        ReconcileLegacyOsDivestiture();
        double bonus = OsAdoptionBonus();
        var rules = OsBalance.Value;
        if (OsProduct.Release?.Distribution == IndustryOsDistribution.Oem && MarketRivals.Firms.Any(f => f.EntrantKey == 4 && IndependentRival(f)))
            rules = rules with { LicensedAdoption = rules.LicensedAdoption / (1 + rules.OpenAdoption) };
        if (OsProduct.Drivers.Count == 0) return;
        foreach (var firm in MarketRivals.Firms.Where(IndependentRival).OrderBy(f => CompetitorCompanyId(f.Name))) {
            var buyer = RivalStudio(firm.Name);
            bool replaced = DipReplaced(firm.Name, RivalPlayer);
            foreach (var model in firm.ShippedModels.OrderBy(m => m.Key)) {
                string key = OsRivalId(firm.Name, model.Key);
                if (!OsProduct.Drivers.TryGetValue(key, out var driver)) continue;
                if (replaced) {
                    driver.Observed = Math.Max(driver.Observed, model.Value.Players);
                    driver.InstallCarry = 0;
                    continue;
                }
                long before = OsProduct.PendingLicensed;
                long openBefore = OsProduct.PendingOpen;
                var market = new PressureMarketKey(StudioOfficeRegion(buyer) ?? HomeRegion,
                    HasRivalSample(firm, model.Key, GameMonth, out _, out var board) ? MarketForm(board.Form).ToString() : MarketDeviceForm.Computer.ToString(), "system");
                string product = $"legacy-oem/{OsProduct.Release?.Revision}";
                int coverage = Pressure.HasBundleRemedy(PlayerTechCompany, market, GameMonth, product) ? 0 : OsProduct.BundlePercent;
                OsProduct.Observe(key, model.Value.Players, rules, IndustryTech.SdkEase, bonus, coverage);
                long openUnits = OsProduct.PendingOpen - openBefore;
                if (openUnits > 0) {
                    string hardware = RivalMarketModelId(firm.Name, model.Key);
                    var shipments = HardwareDevelopment.HardwareSystemSales.Where(s => s.Month <= GameMonth && s.Month >= GameMonth - 2 &&
                        s.HardwareId == hardware && s.Units > 0 && s.SystemId == null).ToArray();
                    int shipmentMonth = shipments.Select(s => s.Month).DefaultIfEmpty(GameMonth).Max();
                    var routes = shipments.Where(s => s.Month == shipmentMonth).GroupBy(s => s.Region)
                        .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => (g.Key, Units: g.Sum(s => s.Units))).ToArray();
                    long total = routes.Sum(r => r.Units), cumulative = 0, recorded = 0;
                    foreach (var route in routes) {
                        cumulative += route.Units;
                        long allocation = (long)((decimal)openUnits * cumulative / total) - recorded;
                        recorded += allocation;
                        var scope = market with { RegionId = route.Key };
                        int rate = Pressure.HasBundleRemedy(PlayerTechCompany, scope, GameMonth, product) ? 0 : OsProduct.BundlePercent;
                        RecordF24OsExposure(product, PlayerTechCompany, scope, firm.Name, allocation, rate, hardware);
                        OsProduct.PendingBundleExposure += allocation * ((rate - coverage) / 100d);
                        OsProduct.PendingForked -= allocation * ((rate - coverage) / 100d);
                    }
                    if (recorded < openUnits) RecordF24OsExposure(product, PlayerTechCompany, market, firm.Name, openUnits - recorded, coverage, hardware);
                }
                if (OsProduct.PendingOpen > openBefore) AdoptOpenCoreTechnology(OsProduct.Release, RivalTechCompany(firm.Name));
                long orders = OsProduct.PendingLicensed - before;
                if (orders == 0 || buyer == null) continue;
                double price = rules.OemFee * DipRate(firm.Name);
                long units = price > 0 ? (long)Math.Min(orders, Math.Floor(Math.Max(0, buyer.Money) / price)) : orders;
                float paid = FrontierPatentPayment(buyer.Money, _res.Money + (float)OsProduct.CollectedOemFees, units * price);
                if (price > 0 && paid == 0) units = 0;
                buyer.PostCash(-(paid), StudioCashKind.Royalty, "player-os");
                OsProduct.PendingLicensed -= orders - units;
                OsProduct.BilledLicensedUnits += units;
                OsProduct.CollectedOemFees += paid;
                BookPressureRevenue(PlayerTechCompany, market, paid);
                DipSupply(firm.Name, RivalPlayer, orders * price, paid, 0, price < rules.OemFee);
            }
        }
    }

    private void SettleTransferredOemContracts()
    {
        var rules = OsBalance.Value;
        foreach (var owner in MarketRivals.Firms) {
            if (owner.EmpireHoldings.Count == 0 || RivalStudio(owner.Name) is not {} payee || CourtFrozen(owner.Name)) continue;
            foreach (var holding in owner.EmpireHoldings) {
                if (holding.OperatingSystemRights is not { Release.Distribution: IndustryOsDistribution.Oem } rights || rights.Drivers.Count == 0) continue;
                foreach (var firm in MarketRivals.Firms) {
                    if (!IndependentRival(firm) || RivalStudio(firm.Name) is not {} payer) continue;
                    bool useLicense = payer != payee && !DipReplaced(firm.Name, owner.Name);
                    foreach (var (quarter, model) in firm.ShippedModels.OrderBy(pair => pair.Key)) {
                        if (!rights.Drivers.TryGetValue(OsRivalId(firm.Name, quarter), out var driver)) continue;
                        long installs = IndustryOperatingSystemState.ObserveDriver(driver, model.Players,
                            useLicense ? rights.Release : null, rules, owner.Sdk);
                        if (installs <= 0 || rules.OemFee <= 0) continue;
                        double bill = installs * rules.OemFee;
                        double affordableUnits = Math.Min(installs, Math.Floor(Math.Max(0, payer.Money) / rules.OemFee));
                        float payment = FrontierPatentPayment(payer.Money, payee.Money, affordableUnits * rules.OemFee);
                        if (payment > 0) {
                            payer.PostCash(-payment, StudioCashKind.Royalty, payee.Name);
                            ReceiveStudioRevenue(payee, payment, StudioCashKind.Royalty, payer.Name);
                        }
                        DipSupply(payer.Name, payee.Name, bill, payment, 0);
                    }
                }
            }
        }
    }

    private static string OsRivalId(string firm, int model) => FormattableString.Invariant($"rival/{firm}/{model}");
    private bool OsSignedTarget(IndustryPlatformTarget target) => target != null && (target.Own
        ? OsProduct.EmbeddedRevisions.ContainsKey(target.ProductId)
        : CurrentOsImage is { Distribution: not IndustryOsDistribution.Embedded } && OsProduct.Drivers.TryGetValue(OsRivalId(target.Maker,target.ModelQuarter), out var d) && d.Generation == OsProduct.DriverGeneration);

    internal void RecordIndustryOsHardware(IndustryHardwareProduct product)
    {
        if (HasIndustryCampaign && OsProduct.DraftImage is {} image && product.Blueprint.Kernel == image.Kernel && product.Blueprint.Plugins == image.Plugins)
            OsProduct.EmbeddedRevisions.TryAdd(product.Id, image.Revision);
    }
    internal IndustryHardwareBlueprint IndustryOsDeviceProfile(string deviceId, IndustryHardwareBlueprint board)
    {
        if (HardwarePreloadOverhead(board).HasValue) return board;
        if (CurrentOsImage is { Distribution: not IndustryOsDistribution.Embedded } image &&
            OsProduct.Drivers.TryGetValue(deviceId, out var driver) && driver.Generation == image.DriverGeneration &&
            IndustryOperatingSystemState.ProfileFits(image.Kernel, image.Plugins, image.Plugins, board))
            return board with { Kernel = image.Kernel, Plugins = image.Plugins, AbiDepth = Engineering.AbiDepth };
        return board;
    }

    private static bool GeneralPurposeOs(IndustryOsRelease image) => image is { Gui: true, Distribution: not IndustryOsDistribution.Embedded, Kernel: not HardwareEngineeringKernel.Monitor }
        && image.Plugins.HasFlag(HardwareEngineeringPlugin.Hal | HardwareEngineeringPlugin.Preempt);

    private bool IndustryHardwareOpen => HardwareWorkshopReady;

    internal bool IndustryHardwareFormAvailable(IndustryDevice form) => HardwareFormReady(form);

    private static bool GeneralPurposeBoard(IndustryHardwareBlueprint board) => HardwareEngineeringStack.HasCap(board, "Bus")
        && board.Kernel != HardwareEngineeringKernel.Monitor && board.Plugins.HasFlag(HardwareEngineeringPlugin.Hal | HardwareEngineeringPlugin.Preempt)
        && IndustryOperatingSystemState.ProfileFits(board.Kernel, board.Plugins, board.Plugins, board);

    private bool IndustryGeneralPurposeDeviceReady(IndustryHardwareBlueprint board) => !IndustryHardwareDesign.IsGeneralPurpose(board.Form)
        || GeneralPurposeBoard(board) && GeneralPurposeOs(CurrentOsImage) && OsProduct.DraftImage is { } image && GeneralPurposeOs(image)
        && image.DriverGeneration == OsProduct.DriverGeneration && board.Kernel == image.Kernel && board.Plugins == image.Plugins;

    private IndustryOsRelease CurrentOsImage => HasIndustryCampaign && OsProduct.Release is {} r && r.DriverGeneration == OsProduct.DriverGeneration ? r : null;
    private bool PublishedCompilerAvailable => WorldTechnology.IsAvailable("industry.wall.assembly") || WorldTechnology.IsAvailable("compiler");
    internal bool IndustryOsOemReady => CurrentOsImage is { Gui: true, Distribution: not IndustryOsDistribution.Embedded } && PublishedCompilerAvailable && IndustryTech.CompilerMaturity >= OsBalance.Value.CompilerMaturity;
    internal bool IndustryOsIsolation => CurrentOsImage?.Plugins.HasFlag(HardwareEngineeringPlugin.Paging) == true;
    internal bool IndustryOsVirtualization => CurrentOsImage?.Plugins.HasFlag(HardwareEngineeringPlugin.Virtual) == true;
    internal bool IndustryOsSecurity => CurrentOsImage?.Plugins.HasFlag(HardwareEngineeringPlugin.Ring) == true;
    internal double IndustryOsArtCostFactor => OsToolFactor("assets", () => OsBalance.Value.ArtCostFactor) *
        OsToolFactor("inference", () => OsBalance.Value.ModelArtFactor);
    internal double IndustryOsDesignCostFactor => OsToolFactor("design", () => OsBalance.Value.CadDesignFactor);
    internal double IndustryOsPromotionCostFactor => OsToolFactor(Math.Max(OsToolGrade("audience"), OsToolGrade("network")),
        () => OsBalance.Value.MediaPromotionFactor);
    internal double IndustryOsEnterpriseReach => HasIndustryCampaign ? SoftwareEnterpriseReach(Empire) : 1;

    private static double SoftwareEnterpriseReach(EmpireState business) => OsToolFactor(
        Math.Max(business.SoftwareHookGrade(EmpireRules.Value, "web"), business.SoftwareHookGrade(EmpireRules.Value, "network")),
        () => 1 + OsBalance.Value.EnterpriseAdoption);

    private double OsToolFactor(string hook, Func<double> fullFactor) => OsToolFactor(OsToolGrade(hook), fullFactor);
    private static double OsToolFactor(double grade, Func<double> fullFactor) => grade > 0 ? EmpireState.SoftwareEffect(1, fullFactor(), grade) : 1;
}
