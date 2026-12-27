using System;
using System.Text.Json.Serialization;

// Physical RAM is stored in KB in the signed specification. The public project meters and
// the persisted card offset stay in GB, including when a pre-snapshot project is restored.
public sealed record ProjectPerformanceSpec(double UsableMemoryKB, int FpsTarget, int ComputeUsed,
    int ComputeLimit, int StorageUsed, int StorageLimit, double BandwidthMultiplier, double FrameSpeed,
    int SignedMonth, bool SpecificTarget);

public partial class GameProject
{
    private const double KBPerGB = 1024d * 1024;
    private ProjectPerformanceSpec _performanceSpec;
    [JsonInclude] public ProjectPerformanceSpec PerformanceSpec
    {
        get => _performanceSpec;
        private set
        {
            if (value != null && (!double.IsFinite(value.UsableMemoryKB) || value.UsableMemoryKB <= 0 ||
                value.ComputeLimit <= 0 || value.StorageLimit <= 0 || value.ComputeUsed < 0 || value.StorageUsed < 0 ||
                value.FpsTarget <= 0 || !double.IsFinite(value.BandwidthMultiplier) || value.BandwidthMultiplier <= 0 ||
                !double.IsFinite(value.FrameSpeed) || value.FrameSpeed <= 0 || value.SignedMonth < 0))
                throw new System.Text.Json.JsonException("Invalid project performance specification");
            _performanceSpec = value;
        }
    }
    public bool PerformanceSprintCompleted { get; set; }

    internal void SignProductionPerformance(GameManager game, bool signEdition = false)
    {
        if (!game.HasIndustryCampaign || PerformanceSpec != null) return;
        if (PlatformTarget != null)
        {
            SignMachineMeters();
            return;
        }
        if (!signEdition && !GameDevManager.UsesFullProduction(this)) return;
        var tech = game.IndustryTech;
        var budget = Blueprint is { AcceptedComputeLimit: > 0, AcceptedStorageLimit: > 0 } accepted
            ? new DesignBudget(true, accepted.AcceptedComputeUsed, accepted.AcceptedComputeLimit,
                accepted.AcceptedStorageUsed, accepted.AcceptedStorageLimit, 0, 0, 0, 0, 0, 0)
            : (Blueprint ?? new DesignBlueprint()).Quote(Platform, EquippedComponents, tech);
        bool sharedMemory = game.IndustryWallBroken("memory");
        int fps = tech.Generation == 1 ? 24 : tech.Generation <= 3 || Platform is Platform.Mobile or Platform.All ? 30 : 60;
        SetPerformanceSpec(tech.UsableMemoryKB * (sharedMemory ? 2 : 1), fps, budget,
            tech.StorageBandwidthMultiplier, sharedMemory ? 1.3 : 1, game.GameMonth, false);
    }

    // Called once by the platform signing path with the accepted machine and final design quote.
    public bool SignTargetPerformance(double usableMemoryKB, int fpsTarget, DesignBudget budget, double bandwidthMultiplier)
    {
        var game = Services.GameManager;
        if (game is not { HasIndustryCampaign: true } || PerformanceSpec?.SpecificTarget == true ||
            (PerformanceSpec == null ? PlatformTarget == null : PerformanceSpec.SignedMonth != game.GameMonth) ||
            Phase != DevPhase.Planning || IsReleased || MonthsSpent != 0 || DevProgress != 0 || budget?.Fits != true ||
            budget.ComputeLimit <= 0 || budget.StorageLimit <= 0 || budget.ComputeUsed < 0 || budget.StorageUsed < 0 ||
            !double.IsFinite(usableMemoryKB) || usableMemoryKB <= 0 || !double.IsFinite(bandwidthMultiplier) || bandwidthMultiplier <= 0 || fpsTarget <= 0) return false;
        SetPerformanceSpec(usableMemoryKB, fpsTarget, budget, bandwidthMultiplier, 1, game.GameMonth, true);
        return true;
    }

    private void SetPerformanceSpec(double kb, int fps, DesignBudget budget, double bandwidth, double frameSpeed, int month, bool specific)
    {
        if (Services.GameManager is { HasIndustryCampaign: true } game)
        {
            if (specific) ApplySignedInstructionBuild();
            (bandwidth, frameSpeed) = game.AppliedRuntimeBenefits(this, bandwidth, frameSpeed);
            // The quote already includes those integer loads; only attest their use here.
            if (!specific || Blueprint != null)
                game.AppliedBlueprintLoad(budget.ComputeUsed, budget.StorageUsed, Blueprint?.Compression == 1, EquippedComponents, this);
        }
        PerformanceSpec = new(kb, fps, budget.ComputeUsed, budget.ComputeLimit, budget.StorageUsed, budget.StorageLimit,
            bandwidth, frameSpeed * (Services.GameManager?.F11GameBenefits(this).Performance ?? 1), month, specific);
        ComponentCount = EquippedComponents.Count;
    }

    private double StorageLoad => (double)PerformanceSpec.StorageUsed / PerformanceSpec.StorageLimit;
    private double ComputeLoad => (double)PerformanceSpec.ComputeUsed / PerformanceSpec.ComputeLimit;
    private double Optimization => (PerformanceSprintCompleted ? .9 : 1) * (Playtest?.WorkingLoad is > 0 and <= 1 ? Playtest.WorkingLoad.Value : 1);
    private double ResidentLoad => Blueprint is { SignedRamKB: > 0 } design ? (design.SignedRamKB + (design.Prototype?.DateProbeKB ?? 0)) / PerformanceSpec.UsableMemoryKB : StorageLoad;
    private float WorkingSetGB => (float)(PlatformMemoryLimit * (ResidentLoad + TechDebt * .002) * Optimization);
    // Per-frame time includes the core loop, gameplay work and streamed assets. A full compute
    // budget leaves little headroom for asset transfers, especially on a narrow bus.
    private float EstimatedHardwareFps => (float)(PerformanceSpec.FpsTarget * PerformanceSpec.FrameSpeed *
        (InstructionBuild?.PerformanceMultiplier ?? 1) /
        (.48 + Optimization * (.58 * ComputeLoad + .22 * StorageLoad / PerformanceSpec.BandwidthMultiplier) + TechDebt * .004));

    internal void RefreshMonthlyPerformance()
    {
        RefreshMemoryUsage();
        CrashRate = Math.Clamp(BugCount * .01f + TechDebt * .005f, 0, .9f);
        if (PerformanceSpec != null) return;
        FpsEstimate = (float)(Math.Max(5, 60 - ComponentCount * 4f - TechDebt * .3f) *
            (Services.GameManager?.F11GameBenefits(this).Performance ?? 1));
        (PlatformMemoryLimit, PlatformFpsTarget) = Platform switch
        {
            Platform.Console => (3.5f, 30f),
            Platform.Mobile => (1.5f, 30f),
            _ => (7f, 60f)
        };
    }

    internal void ApplyMemoryAdjustment(float percent, float legacyGB)
    {
        MemoryCardAdjustment += PerformanceSpec == null ? legacyGB : MemoryUsage * percent / 100f;
        RefreshMemoryUsage();
    }

    internal bool FpsNearTarget => PerformanceSpec == null ? FpsEstimate < 45 : FpsEstimate < PlatformFpsTarget * 1.1f;
    internal bool PerformanceAttention => MemoryUsage > PlatformMemoryLimit * .8f || PerformanceSpec != null && FpsNearTarget;
    private (float Factor, string Unit) MemoryDisplay => PlatformMemoryLimit >= 1 ? (1, "GB") :
        PlatformMemoryLimit >= 1f / 1024 ? (1024, "MB") : ((float)KBPerGB, "KB");

    internal string MemoryGaugeText()
    {
        if (PerformanceSpec == null) return Loc.TrF("dev.mem_gauge", MemoryUsage, PlatformMemoryLimit);
        var (factor, unit) = MemoryDisplay;
        return $"RAM {MemoryUsage * factor:0.##} / {PlatformMemoryLimit * factor:0.##} {unit}";
    }

    internal string PlatformLimitsText()
    {
        if (PerformanceSpec == null) return Loc.TrF("dev.ro_plat_params", PlatformMemoryLimit, PlatformFpsTarget);
        var (factor, unit) = MemoryDisplay;
        return $"RAM ≤ {PlatformMemoryLimit * factor:0.##} {unit}  ·  FPS ≥ {PlatformFpsTarget:0}";
    }
}
