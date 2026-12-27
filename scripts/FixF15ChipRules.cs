using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record F15PublicIsa(string Id, string Name, string Version, int FirstYear)
{
    public Dictionary<string, int> B08NativeBackends { get; init; } = new(StringComparer.Ordinal);
}
public enum F15ChipIpKind { InstructionSet, CpuCore }
public sealed record F15ChipIp(string Id, string SellerId, string Name, F15ChipIpKind Kind);
public sealed record F15ChipLicense(F15ChipIp Asset, string BuyerId, int Month, double Upfront, double PerChip);
public enum F15ChipIssue { None, Invalid, Rights, Manufacturing, WorkRemaining, Busy, Capacity, Funds, Supply }

public sealed record F15ChipBalance(F15PublicIsa[] PublicInstructionSets, double FailureBase, double FailurePerComplexity,
    double LogicShare, double MaximumEdaReduction, double MaximumFormalReduction, double SecondMaskMultiplier,
    double LaterMaskMultiplier, double LicensedEdaMaturity, double LicensedEdaCoverage, double IsaUpfrontShare,
    double CoreUpfrontShare, double CoreWorkShare, double IsaRoyalty, double CoreRoyalty, double UpfrontOnlyPremium,
    double PersonYearPrice, double ServiceRoundPrice, int ServiceRoundsPerMonth, int MaxUsefulValidationRounds,
    int[] FabMaxProcess, int[] FabWafersPerMonth, double SupplierRiskWeight, double SupplierIsaMismatchWeight,
    double SupplierLeadWeight, double SupplierCostWeight, double SupplierThermalWeight)
{
    internal static readonly Lazy<F15ChipBalance> Data = new(() => JsonSerializer.Deserialize<F15ChipBalance>(
        Godot.FileAccess.GetFileAsString("res://scripts/HardwareEngineering/fix_f15.json")));
}

internal static class F15ChipRules
{
    internal static F15ChipBalance Balance => F15ChipBalance.Data.Value;
    internal static F15PublicIsa PublicIsa(string id) => Balance.PublicInstructionSets.FirstOrDefault(row => row.Id == id);
    internal static PressureProduct PublicIsaPressure(F15PublicIsa isa) =>
        new("standards/" + isa.Id, PressureProductKind.InstructionSet, isa.Id, PublicInstructionSet: true);
    internal static PressureProduct IpPressure(F15ChipIp asset) =>
        new(asset.SellerId, asset.Kind == F15ChipIpKind.InstructionSet ? PressureProductKind.InstructionSet : PressureProductKind.CpuCore, asset.Id);

    internal static string Reason(F15ChipIssue issue) => issue == F15ChipIssue.None ? "" : Loc.Tr("fix.f15." + issue.ToString().ToLowerInvariant());

    internal static double MaskFailure(int complexity, double eda, double formal, int revision)
    {
        var rules = Balance;
        double baseline = rules.FailureBase + rules.FailurePerComplexity * Math.Clamp(complexity, 0, 3);
        double logic = baseline * rules.LogicShare * (1 - rules.MaximumFormalReduction * Math.Clamp(formal / 100, 0, 1));
        double physical = baseline * (1 - rules.LogicShare);
        return (logic + physical) * (1 - rules.MaximumEdaReduction * Math.Clamp(eda / 3, 0, 1)) *
            (revision <= 1 ? 1 : revision == 2 ? rules.SecondMaskMultiplier : rules.LaterMaskMultiplier);
    }

    internal static HardwareMaskVerification WithEdaLicense(HardwareMaskVerification tools, bool licensed) => !licensed ? tools :
        new(Math.Max(tools.EdaMaturity, Balance.LicensedEdaMaturity), Math.Max(tools.FormalCoverage, Balance.LicensedEdaCoverage));

    internal static int WaferCapacity(int tier, int process) => tier >= 1 && tier < Balance.FabMaxProcess.Length &&
        process >= 1 && process <= Balance.FabMaxProcess[tier] ? Balance.FabWafersPerMonth[tier] : 0;

    internal static IndustryAccelerator ChipAccelerator(IndustryChipSpec spec) => spec.Accelerator ??
        (spec.Kind == IndustryChipKind.Graphics ? IndustryAccelerator.Graphics : IndustryAccelerator.None);

    internal static IndustryHardwareBlueprint ApplyChip(IndustryHardwareBlueprint board, IndustryChipProject chip)
    {
        var spec = chip.Spec;
        return board with { ChipId = chip.Id, Asic = true, Process = spec.Process, Architecture = spec.Architecture.Complexity + 1,
            Risc = spec.Architecture.Risc, IntermediateMaskIndex = spec.MaskIndex, Vf = spec.Frequency,
            SpareGroups = spec.Redundancy, Chiplet = spec.Chiplet, FabTier = spec.FabTier,
            Accelerator = ChipAccelerator(spec),
            MaskRevision = Math.Max(1, chip.MaskRevision), RiskProduction = false, Binning = false };
    }

    internal static double SupplierScore(double performance, double price, double thermal, int lead, double shortage,
        bool isaMismatch)
    {
        var rules = Balance;
        return Math.Log(1 + Math.Max(0, performance)) - rules.SupplierCostWeight * Math.Log(1 + Math.Max(0, price)) -
            rules.SupplierThermalWeight * thermal - rules.SupplierLeadWeight * lead - rules.SupplierRiskWeight * shortage -
            (isaMismatch ? rules.SupplierIsaMismatchWeight : 0);
    }
}

public sealed partial class IndustryHardwareDevelopmentState
{
    public HashSet<F15ChipIp> PlayerChipIpListings { get; set; } = new();
    public List<F15ChipLicense> ChipLicenses { get; set; } = new();
    public Dictionary<int, int> BenchRoundsUsed { get; set; } = new();
    public int BenchUseMonth { get; set; } = -1;
    public Dictionary<string, double> ChipFabWafersUsed { get; set; } = new(StringComparer.Ordinal);
    public int ChipFabUseMonth { get; set; } = -1;

    internal IndustryChipProject IsaFounder(string id) => Chips.Find(row => row.Spec.InstructionSet.Id == id &&
        row.Spec.InstructionSet.Mode == IndustryInstructionSetMode.New);

    internal IEnumerable<F15ChipIp> ChipIpCatalog(int month)
    {
        foreach (var chip in Chips.Where(row => row.PublishedMonth <= month)) {
            var spec = chip.Spec;
            if (spec.InstructionSet.Mode == IndustryInstructionSetMode.New)
                yield return new(spec.InstructionSet.Id, spec.OwnerId, spec.Name, F15ChipIpKind.InstructionSet);
            if (spec.Kind != IndustryChipKind.Graphics && !RemainsSubjectToChipLicense(spec))
                yield return new(chip.Id, spec.OwnerId, spec.Name, F15ChipIpKind.CpuCore);
        }
    }

    internal F15ChipLicense ChipLicense(string buyer, string id, F15ChipIpKind kind, int month) =>
        ChipLicenses.Find(row => row.BuyerId == buyer && row.Asset.Id == id && row.Asset.Kind == kind && row.Month <= month);

    internal F15ChipLicense DesignLicense(IndustryChipSpec spec, int month) => spec.InstructionSet.Mode switch {
        IndustryInstructionSetMode.LicensedImplementation => ChipLicense(spec.OwnerId, spec.InstructionSet.Id, F15ChipIpKind.InstructionSet, month),
        IndustryInstructionSetMode.LicensedCore => ChipLicense(spec.OwnerId, spec.InstructionSet.CoreId, F15ChipIpKind.CpuCore, month),
        _ => null
    };

    internal bool RemainsSubjectToChipLicense(IndustryChipSpec spec) => spec.InstructionSet.Mode is
        IndustryInstructionSetMode.LicensedImplementation or IndustryInstructionSetMode.LicensedCore;

    internal bool PublicIsaAvailable(F15PublicIsa standard, int startYear, int month) =>
        standard != null && (HistoricalOpening.Contains(startYear, standard.FirstYear) ||
            IsaFounder(standard.Id) is { PublishedMonth: int released } founder && released <= month && founder.Spec.Architecture.Risc &&
            ChipSales.Any(sale => sale.ChipId == founder.Id && sale.Month <= month && sale.Units > 0));

    internal bool ValidInstructionSet(IndustryChipSpec spec, int year, int month)
    {
        var isa = spec.InstructionSet;
        var founder = IsaFounder(isa.Id);
        var standard = F15ChipRules.PublicIsa(isa.Id);
        switch (isa.Mode) {
            case IndustryInstructionSetMode.New:
                return (standard == null || !HistoricalOpening.Contains(year, standard.FirstYear)) && !Chips.Any(row => row.Spec.InstructionSet.Id == isa.Id);
            case IndustryInstructionSetMode.PreviousGeneration:
                return Chips.Any(row => row.PublishedMonth <= month && row.Spec.OwnerId == spec.OwnerId &&
                    row.Spec.InstructionSet.Id == isa.Id && row.Spec.Architecture.Risc == spec.Architecture.Risc && !RemainsSubjectToChipLicense(row.Spec));
            case IndustryInstructionSetMode.PublicCompatible:
                return PublicIsaAvailable(standard, year, month) && spec.Architecture.Risc;
            case IndustryInstructionSetMode.LicensedImplementation:
                return founder?.PublishedMonth <= month && founder.Spec.Architecture.Risc == spec.Architecture.Risc &&
                    DesignLicense(spec, month)?.Asset.SellerId == founder.Spec.OwnerId;
            case IndustryInstructionSetMode.LicensedCore:
                var source = Chips.Find(row => row.Id == isa.CoreId && row.PublishedMonth <= month);
                return source != null && DesignLicense(spec, month)?.Asset.SellerId == source.Spec.OwnerId &&
                    source.Spec.InstructionSet.Id == isa.Id && source.Spec.InstructionSet.Extensions == isa.Extensions &&
                    source.Spec.Architecture == spec.Architecture && source.Spec.Kind == spec.Kind;
            default:
                return false;
        }
    }

    internal void RestoreChipBoards(IEnumerable<IndustryHardwareBlueprint> boards)
    {
        if (Chips == null) return;
        foreach (var board in boards.Where(board => board?.ChipId != null)) {
            var chip = Chips.Find(row => row?.Spec?.Id == board.ChipId);
            if (chip == null) continue;
            var silicon = F15ChipRules.ApplyChip(board, chip);
            board.Asic = silicon.Asic;
            board.Process = silicon.Process;
            board.Architecture = silicon.Architecture;
            board.Risc = silicon.Risc;
            board.IntermediateMaskIndex = silicon.IntermediateMaskIndex;
            board.Vf = silicon.Vf;
            board.SpareGroups = silicon.SpareGroups;
            board.Chiplet = silicon.Chiplet;
            board.FabTier = silicon.FabTier;
            board.Accelerator = silicon.Accelerator;
            board.MaskRevision = silicon.MaskRevision;
            board.RiskProduction = silicon.RiskProduction;
            board.Binning = silicon.Binning;
        }
    }
}
