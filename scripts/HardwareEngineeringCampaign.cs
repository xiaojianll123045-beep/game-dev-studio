using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private HardwareEngineeringState Engineering => Hardware.Engineering ??= new();
    private bool EngineeringPhotonics => IndustryWallBroken("silicon") && FrontierProject("silicon").Route == "photonics";
    private bool EngineeringRecentWall(string id, int months) => IndustryWallBroken(id) && GameMonth - FrontierProject(id).ShippedMonth < months;
    internal int HardwareEngineeringLegacyBranches => Engineering.AbiDepth;
    internal double HardwareEngineeringMaintenanceLoad => (1 + Engineering.AbiDepth) * (1 + .15 * System.Numerics.BitOperations.PopCount((uint)Engineering.Researched));
    internal double HardwareEngineeringPortLabor => EngineeringRecentWall("memory", 30) ? 1.5 : 1;
    internal double HardwareEngineeringArchitectureVisibility(IndustryHardwareBlueprint b) => Math.Clamp(.8 - .075 * (b.Process - 1) - (b.FabTier == 3 ? .14 : 0), .15, .8);
    private double EngineeringSanctionRisk => EngineeringTradeRisk(Engineering.EquipmentDue >= 0 && Engineering.EquipmentRegion.Length > 0 ? Engineering.EquipmentRegion : EngineeringFabRegion);
    private double EngineeringDepreciation => Enumerable.Range(1, Engineering.InstalledTier).Sum(t => HardwareEngineeringBalance.At("capex", t) / HardwareEngineeringBalance.At("depreciationMonths", t));
    private IndustryHardwareBlueprint EngineeringDraft(IndustryHardwareBlueprint draft) =>
        EngineeringDraft(draft, PreviousHardware(draft)?.Blueprint, Engineering.AbiDepth);

    private static IndustryHardwareBlueprint EngineeringDraft(IndustryHardwareBlueprint draft, IndustryHardwareBlueprint prev, int abiDepth)
    {
        int streak = prev == null ? 1 : prev.Risc != draft.Risc || draft.Compatibility == IndustryCompatibility.CleanBreak && prev.Architecture != draft.Architecture ? 0 :
            Math.Min(5, prev.IsaStreak + (prev.Architecture == draft.Architecture ? 0 : 1));
        bool newMask = prev != null && (prev.MaskIndex != draft.MaskIndex || prev.SpareGroups != draft.SpareGroups || prev.Risc != draft.Risc ||
            prev.IsaStreak != streak || prev.Architecture != draft.Architecture || prev.Accelerator != draft.Accelerator || prev.Asic != draft.Asic || prev.Memory != draft.Memory || prev.Chiplet != draft.Chiplet);
        return draft with { IsaStreak = streak, MaskRevision = (prev?.MaskRevision ?? 1) + (newMask ? 1 : 0), AbiDepth = abiDepth };
    }
    private bool EngineeringReusedMask(IndustryHardwareBlueprint b) => PreviousHardware(b)?.Blueprint is {} prev && b.Asic && prev.Asic && prev.MaskRevision == b.MaskRevision;
    private int EngineeringLaunchLead(IndustryHardwareBlueprint board)
        => EngineeringLaunchLead(board, IndustryFirmwareExtraMonths, EmpireTapeoutFactor, IndustryWallBroken("compiler"));

    private static int EngineeringLaunchLead(IndustryHardwareBlueprint board, int firmwareMonths, double tapeout, bool compilerWall)
    {
        int setup = 1 + firmwareMonths;
        if (!board.Asic) return setup;
        int verification = HardwareEngineeringBalance.Int("normalLeadMonths");
        if (board.RiskProduction) verification -= HardwareEngineeringBalance.Int("riskMonths");
        return setup + (int)Math.Ceiling(verification / tapeout) + (compilerWall ? 2 : 0);
    }
    private string EngineeringDesignError(IndustryHardwareBlueprint b)
    {
        if (b.ChipId == null) {
            if (b.FabTier > Engineering.InstalledTier) return "engineering.tier";
            // Over-reticle designs are auto-split, but that requires 12" advanced packaging.
            double dieArea = HardwareEngineeringPhysics.Layout(b).Total;
            if (dieArea > HardwareEngineeringBalance.Get("reticleMm2") && b.FabTier < 3) return "engineering.reticle";
            if (!MaskFits(b)) return "engineering.reticle";
            if (b.Chiplet && (!WorldTechnology.IsAvailable("chiplets") ||
                !WorldTechnology.IsAvailable("industry.wall.packaging"))) return "locked.tech";
            if (EngineeringReusedMask(b) && PreviousHardware(b) is {} original && (original.RespinDue > 0 || original.OriginalMaskNre > 0))
                return "engineering.mask_pending";
        }
        if (EngineeringPhotonics && EngineeringRecentWall("silicon", 24) && b.Form is IndustryDevice.Handheld or IndustryDevice.Touch) return "engineering.photonics";
        if (b.RiskProduction && !b.Asic) return "engineering.risk";
        if (b.BusTier > HardwareLimits.Process + 1) return "locked.tech";
        var features = HardwareEngineeringStack.Supported(b, Engineering.Researched);
        if ((b.Plugins & ~features) != 0 || HardwareEngineeringStack.Supported(b, b.Plugins) != b.Plugins ||
            b.Kernel != HardwareEngineeringKernel.Monitor && !b.Plugins.HasFlag(HardwareEngineeringPlugin.Preempt) ||
            b.Kernel == HardwareEngineeringKernel.Full && !b.Plugins.HasFlag(HardwareEngineeringPlugin.Hal)) return "engineering.os";
        return "";
    }
    private void EngineeringTapeout(IndustryHardwareProduct p, IndustryHardwareQuote q)
    {
        var b = p.Blueprint;
        if (b.RiskProduction) p.RiskUntil = p.LaunchMonth + HardwareEngineeringBalance.Int("riskMonths");
        if (!b.Asic || EngineeringReusedMask(b)) return;
        QuoteMaskRepair(p, q.Nre);
    }

    private void QuoteMaskRepair(IndustryHardwareProduct product, double maskNre) =>
        QuoteMaskStepping(product, maskNre, MarketRivals.Seed, PlayerMaskVerification());

    private static void QuoteMaskStepping(IndustryHardwareProduct product, double maskNre, int seed, HardwareMaskVerification tools)
    {
        // An unpaid quotation survives later budget, compiler and RNG changes. A paid stepping gets a new test.
        string stepping = product.PaidMaskRepairs == 0 ? "" : "/" + product.PaidMaskRepairs.ToString(System.Globalization.CultureInfo.InvariantCulture);
        int Draw(string purpose, int range) => RivalDraw(seed, product.Id, purpose + stepping, range);
        double chance = tools.FailureChance(product.Blueprint.Architecture, product.PaidMaskRepairs + 1);
        if (Draw("hw-a0", 10000) >= chance * 10000) {
            product.OriginalMaskNre = 0;
            return;
        }
        bool metal = Draw("hw-metal", 10000) < HardwareEngineeringBalance.Get("respinMetalShare") * 10000;
        product.OriginalMaskNre = maskNre;
        product.RespinDue = maskNre * (metal ? HardwareEngineeringBalance.Get("metalNreRatio") : 1);
        product.RespinMonths = (metal ? 1 : 4) + Draw("hw-respin-delay", metal ? 2 : 3);
    }

    private void SettleMaskRepair(IndustryHardwareProduct product)
    {
        if (product.RespinDue == 0) QuoteMaskRepair(product, product.OriginalMaskNre);
        if (product.RespinDue <= 0 || !HardwareSpend(product.RespinDue, "engineering", product.Name)) return;
        CommitMaskRepair(product, GameMonth);
    }

    private static void CommitMaskRepair(IndustryHardwareProduct product, int month)
    {
        // Legacy saves stored the outstanding invoice and delay. Recover the original contract price only once.
        if (product.OriginalMaskNre == 0)
            product.OriginalMaskNre = product.RespinMonths <= 2 ? product.RespinDue / HardwareEngineeringBalance.Get("metalNreRatio") : product.RespinDue;
        product.PaidMaskRepairs++;
        product.RespinDue = 0;
        product.LaunchMonth = month + product.RespinMonths;
        if (!product.Blueprint.Slim) product.GenerationMonth = product.LaunchMonth;
        if (product.Blueprint.RiskProduction) product.RiskUntil = product.LaunchMonth + HardwareEngineeringBalance.Int("riskMonths");
    }
    private bool EngineeringBid(double bid)
    {
        return SubmitEquipmentBid(bid);
    }
    private bool EngineeringExpand()
    {
        int tier = Engineering.InstalledTier + 1;
        if (!CanCommissionEquipment(tier)) return false;
        if (DeliveredPlayerEquipment(tier) is {} delivered) return CommissionPlayerEquipment(delivered);
        if (!SpendEquipment(HardwareEngineeringBalance.At("capex", tier), -tier,
            tier == 3 ? IndustryKernelAssetKind.Packaging : IndustryKernelAssetKind.Equipment)) return false;
        Engineering.InstalledTier = tier;
        if (tier == 3) Engineering.EquipmentDue = -1; // Pre-auction saves bought a bundled installation.
        IndustryMonthlyDepreciation = (float)IndustryHardwareMonthlyDepreciation;
        return true;
    }
    private void EngineeringMonthStart()
    {
        var e = Engineering;
        EngineeringIndustryOrders();
        TickEquipmentAuctions();
        AdvanceOperatingSystemKernel();
        e.ContractUsed = 0;
        foreach (var product in Hardware.Products)
            if (!product.Retired && GameMonth >= product.LaunchMonth && (product.RespinDue > 0 || product.OriginalMaskNre > 0))
                SettleMaskRepair(product);
    }
    private bool EngineeringSignContract(IndustryHardwareProduct p, double budget, string selectedSupplier = null)
    {
        var e = Engineering;
        if (p.Retired || e.ContractEnd > GameMonth || e.ContractArrears > 0) return false;
        if (selectedSupplier != null && !AvailableDiplomacyFoundry(PopulationCompany(selectedSupplier))) return false;
        string supplier = selectedSupplier ?? NewDiplomacyFoundry();
        int start = GameMonth + HardwareEngineeringBalance.Int("contractLeadMonths");
        int months = HardwareEngineeringBalance.Int("contractMonths");
        string region = supplier.Length == 0 ? null : FindRivalFabRegion(supplier);
        int process = FoundryProcess(p.Blueprint);
        var vendor = OrderFoundries(RegionalFoundries().Where(f => (region == null || f.Region == region) &&
            B08FoundryContractRoom(f, B08FoundryLane(p, process), start, start + months, B08FoundryLoads(p)) > 0), p.Blueprint.Bid).FirstOrDefault();
        if (vendor == null) return false;
        int units = Math.Min(HardwareEngineeringBalance.Int("contractUnits"), B08FoundryContractRoom(vendor, B08FoundryLane(p, process), start, start + months, B08FoundryLoads(p)));
        double unit = (double)SiliconContractPrice(vendor, B08FoundryLane(p, process), (decimal)FoundryUnitPrice(p, vendor));
        double deposit = unit * months * units * HardwareEngineeringBalance.Get("contractDeposit");
        if (_res.Money < deposit || budget < deposit) return false;
        deposit=PayableFoundryAmount(supplier,deposit);
        if (deposit<=0 || !HardwareSpend(deposit, "production", p.Name)) return false;
        e.ContractProcess = p.Blueprint.Process; e.ContractProduct = p.Id; e.ContractUnit = unit;
        e.ContractStart = start;
        e.ContractEnd = start + months;
        e.LegacyContractFoundry = vendor.Id;
        e.LegacyContractUnits = units;
        DipFoundrySigned(supplier,deposit);
        return true;
    }
    private void EngineeringRoyalties(IndustryHardwareProduct p, IndustryHardwareSale sale)
    {
        if (!IndustryHardwareDesign.HasPlayerInstallBase(p.Blueprint.Form) || IndustryCommercialEdition(p.Blueprint)) return;
        if (p.PlayerUnits == 0 && !Kernel.Devices.ContainsKey(p.Id)) return;
        if (!Kernel.Devices.ContainsKey(p.Id) && p.PlayerUnits > sale.Players) {
            var seed = new IndustryKernelCohorts(); seed.Open(GameMonth, KernelRules);
            int vintage = p.FirstSale?.Month ?? p.LaunchMonth;
            double surviving = IndustryKernelCohorts.Survival(KernelRules, GameMonth - vintage);
            if (surviving > 0) seed.Cohorts[vintage % seed.Cohorts.Length] = (p.PlayerUnits - sale.Players) * surviving;
            seed.Ship(KernelRules, sale.Players, 0); Kernel.Devices.Add(p.Id, seed);
        }
        if (!IndustryHardwareDesign.IsPlatform(p.Blueprint.Form)) {
            KernelSoftwareRoyalty(p.Id, GameMonth, sale.Players, 0, 0, 0, 0, 0);
            return;
        }
        double attach = sale.Tie / HardwareEngineeringBalance.Get("monthlyAttachDivisor");
        // Design [4]: the effective installed base nets out hardware piracy, so pass the real rate.
        double copies = KernelSoftwareRoyalty(p.Id, GameMonth, sale.Players, attach, sale.Beta, DistributionSoftwareArbitrage(p), sale.Beta, 1);
        sale.Tie = attach;
        sale.PaidCopies = (int)Math.Clamp(Math.Floor(copies), 0, int.MaxValue);
        if (sale.PaidCopies > 0) {
            double before = _res.Money; HardwareEarn(sale.PaidCopies * 4d, "packin", p.Name); sale.SoftwareNet = _res.Money - before;
        }
    }
    private void EngineeringMonthEnd()
    {
        var e = Engineering;
        if (e.ContractEnd > GameMonth && DipPair(RivalPlayer, Diplomacy.Foundry) is {} relation && relation.LowerBuys.Replaced)
            EndDiplomacyFoundryContract(relation);
        if (e.ContractActive(GameMonth, e.ContractProcess)) {
            var (minimum, refund) = FixF14Foundry.CloseMonth(LegacyPlayerBookedUnits, LegacyPlayerDeliverable(GameMonth), e.ContractUsed,
                (decimal)e.ContractUnit, (decimal)HardwareEngineeringBalance.Get("contractDeposit"), (decimal)HardwareEngineeringBalance.Get("unusedCharge"));
            e.ContractArrears += (double)minimum;
            RefundFoundryDeposit(null, refund, Diplomacy.Foundry, escrow: false);
        }
        double pay = Math.Min(e.ContractArrears, Math.Max(0, _res.Money));
        pay=PayableFoundryAmount(Diplomacy.Foundry,pay);
        if (pay > 0 && HardwareSpend(pay, "production")) {e.ContractArrears -= pay; DipFoundryReceipt(pay);}
        SettleFoundryCommitments();
        if (Hardware.Lines.Count > 0) e.Utilization = Hardware.Lines.Sum(l => l.LastBuilt + l.LastRented) / (double)Math.Max(1, Hardware.Lines.Sum(l => l.Capacity));
        if (Hardware.Lines.Count > 0) e.UtilizationLow = Math.Min(e.UtilizationLow, e.Utilization);
    }
}
