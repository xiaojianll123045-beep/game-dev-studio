using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameProject
{
    // Presence is the receipt for the startup effects. Older projects have no blueprint.
    public DesignBlueprint Blueprint { get; set; }
}

public sealed record DesignBudget(bool Fits, int ComputeUsed, int ComputeLimit, int StorageUsed, int StorageLimit,
    int ExtraMonths, int Bugs, int Gameplay, int Story, int Graphics, int Stability)
{
    public int RamKB { get; init; }
    public double RamLimitKB { get; init; }
    public int Complexity { get; init; }
    public int ComplexityLimit { get; init; }
}

public sealed partial class DesignBlueprint
{
    // Saved module IDs are independent bits. Never renumber or reuse one.
    public const int LargeMaps = 1, LocalCoop = 2, Permadeath = 4, EnvironmentalNarrative = 8, PhysicsShortcuts = 16;
    public const int GarageScrolling = 32;
    public const int Exploration3D = 128, OnlineCoop = 256;
    private const int KnownModules = LargeMaps | LocalCoop | Permadeath | EnvironmentalNarrative | PhysicsShortcuts | GarageScrolling | PrecisionTrials;

    public int ModuleMask { get; set; }
    public int Compression { get; set; }
    public bool UseGaragePublisher { get; set; }

    // Frozen at acceptance. The playtest describes the target hardware the team actually built for.
    public int AcceptedComputeUsed { get; set; }
    public int AcceptedComputeLimit { get; set; }
    public int AcceptedStorageUsed { get; set; }
    public int AcceptedStorageLimit { get; set; }

    public bool Has(int module) => (ModuleMask & module) == module && module != 0;

    public DesignBudget Quote(Platform platform, IEnumerable<string> componentIds = null) =>
        Quote(platform, componentIds, Services.GameManager is { HasIndustryCampaign: true } gm ? gm.IndustryTech : null);

    public DesignBudget Quote(Platform platform, IEnumerable<string> componentIds, IndustryTechnologyState technology)
    {
        // A single all-platform build must also run on the mobile target.
        var (computeLimit, storageLimit) = platform switch
        {
            Platform.PC => (12, 16),
            Platform.Console => (17, 15),
            Platform.Mobile or Platform.All => (10, 10),
            _ => (0, 0)
        };
        if (Target != null)
            (computeLimit, storageLimit) = (Target.ComputeLimit, Target.StorageLimit);
        else if (technology != null)
        {
            computeLimit = Capacity(computeLimit, technology.ComputeBudgetMultiplier);
            storageLimit = Capacity(storageLimit, technology.StorageBudgetMultiplier);
        }
        int compute = 3, storage = 3; // Core loop, renderer and base assets.
        int months = 0, bugs = 0, gameplay = 0, story = 0, graphics = 0, stability = 0;
        var ids = componentIds?.ToHashSet(StringComparer.Ordinal);
        if (ids is { Count: > 0 })
        {
            foreach (var component in GameComponentDB.GetAllWithMods())
            {
                if (!ids.Contains(component.Id)) continue;
                var (cpu, assets) = component.Id switch
                {
                    "ray_trace" => (4, 1),
                    "open_world" => (3, 3),
                    "voice_acting" => (0, 3),
                    "procedural_audio" => (2, 0),
                    "unit_test" => (0, 0), // Build tooling does not ship with the game.
                    _ => component.Category switch
                    {
                        ComponentCategory.Visual or ComponentCategory.Online => (2, 1),
                        ComponentCategory.Audio or ComponentCategory.Story => (1, 2),
                        _ => (1, 1)
                    }
                };
                compute += cpu;
                storage += assets;
            }
        }

        if (Engineering != null)
        {
            var a = Engineering;
            var r = Rules;
            var load = r.Resources(a, ids?.Count ?? 0);
            compute += load.Cpu;
            storage += load.Storage;
            if (Has(GarageScrolling)) { compute++; storage++; graphics += 3; gameplay += 2; }
            int ram = load.Ram;
            if (Compression == 1)
            {
                compute += r.PackingCpu;
                ram = EngineeringBalance.Units(ram * r.PackedShare);
                storage = EngineeringBalance.Units(storage * r.PackedShare);
            }
            (compute, storage) = ApplyResearchLoad(compute, storage, ids, technology);
            double ramLimit = Target?.UsableMemoryKB ?? technology?.UsableMemoryKB ?? r.BaseRamLimitKB;
            int complexityLimit = Capacity(r.BaseComplexityLimit, technology?.ComplexityBudgetMultiplier ?? 1);
            bool fitsHardware = a.Valid && CreativeRulesVersion == 0 && (ModuleMask & ~(KnownModules | Exploration3D | OnlineCoop)) == 0 && Compression is 0 or 1 && (Target == null || Target.Platform == platform) && compute <= computeLimit &&
                storage <= storageLimit && ram <= ramLimit && load.Complexity <= complexityLimit;
            return new DesignBudget(fitsHardware, compute, computeLimit, storage, storageLimit,
                EngineeringBalance.Units(r.ArtMonths * a.Assets / 100d), EngineeringBalance.Units(r.ResidualBugs * a.Coverage),
                gameplay + r.QualityGain * a.Simulation / 100, 0, graphics + r.QualityGain * a.Assets / 100, 0)
                { RamKB = ram, RamLimitKB = ramLimit, Complexity = load.Complexity, ComplexityLimit = complexityLimit };
        }

        if (Has(LargeMaps))
        {
            bool reuseStreaming = ids?.Contains("open_world") == true;
            compute += reuseStreaming ? 2 : 4;
            storage += reuseStreaming ? 4 : 6;
            months += reuseStreaming ? 0 : 1;
            gameplay += 3;
            story += 2;
        }
        if (Has(LocalCoop))
        {
            bool reuseControllers = ids?.Contains("coop") == true;
            compute += reuseControllers ? 3 : 4;
            storage += 2;
            months += reuseControllers ? 0 : 1;
            bugs++;
            gameplay += 5;
        }
        if (Has(PrecisionTrials))
        {
            compute++;
            storage++;
            gameplay += 2;
        }
        if (Has(Permadeath))
        {
            compute++;
            storage++;
            gameplay += 2;
        }
        if (Has(EnvironmentalNarrative))
        {
            compute++;
            storage += ids?.Contains("lore_system") == true ? 3 : 5;
            story += 6;
            graphics++;
        }
        if (Has(GarageScrolling))
        {
            compute++;
            storage++;
            gameplay += 2;
            graphics += 3;
        }
        if (Has(PhysicsShortcuts))
        {
            compute = Math.Max(1, compute - 3);
            stability -= 4;
            bugs += 2;
        }
        if (Compression == 1)
        {
            storage = (storage * 2 + 2) / 3; // Round the packed size up to whole units.
            compute += 2;
            months++;
            graphics -= 3;
        }
        (compute, storage) = ApplyResearchLoad(compute, storage, ids, technology);
        if (Tight(compute, computeLimit)) { bugs += 2; stability -= 2; }
        if (Tight(storage, storageLimit)) months++;
        if (ids?.Contains("unit_test") == true) bugs = Math.Max(0, bugs - 1);

        bool fits = (Target == null || Target.Platform == platform) && (!Creative || ValidFeatureCount) && (ModuleMask & ~KnownModules) == 0 && Compression is 0 or 1 &&
            compute <= computeLimit && storage <= storageLimit;
        return new(fits, compute, computeLimit, storage, storageLimit, months, bugs, gameplay, story, graphics, stability);
    }

    private (int Compute, int Storage) ApplyResearchLoad(int compute, int storage, IEnumerable<string> ids, IndustryTechnologyState technology) =>
        technology != null && Services.GameManager is { HasIndustryCampaign: true } game
            ? game.AppliedBlueprintLoad(compute, storage, Compression == 1, ids) : (compute, storage);

    private static int Capacity(int baseline, double multiplier) => baseline == 0 || !double.IsFinite(multiplier)
        ? baseline : (int)Math.Clamp(Math.Floor(baseline * multiplier), 1, int.MaxValue);

    private static bool Tight(int used, int limit) => limit > 0 && limit - used <= 1;

    internal sealed record Diagnosis(string Key, PlaytestFocus Focus, int Used = 0, int Limit = 0);

    internal static Diagnosis Diagnose(GameProject project)
    {
        var design = project?.Blueprint;
        var machine = project?.PerformanceSpec;
        if (design == null && machine == null) return null;
        int compute = machine?.ComputeUsed ?? design.AcceptedComputeUsed, computeLimit = machine?.ComputeLimit ?? design.AcceptedComputeLimit;
        int storage = machine?.StorageUsed ?? design.AcceptedStorageUsed, storageLimit = machine?.StorageLimit ?? design.AcceptedStorageLimit;
        if (computeLimit <= 0 || storageLimit <= 0)
        {
            var baseline = (design ?? new DesignBlueprint()).Quote(project.Platform, project.EquippedComponents, null);
            (compute, computeLimit, storage, storageLimit) = (baseline.ComputeUsed, baseline.ComputeLimit, baseline.StorageUsed, baseline.StorageLimit);
        }
        bool tightStorage = Tight(storage, storageLimit);
        if (Tight(compute, computeLimit) && (!tightStorage || (long)compute * storageLimit >= (long)storage * computeLimit))
            return new("blueprint.hint.compute", PlaytestFocus.Stability, compute, computeLimit);
        if (tightStorage) return new("blueprint.hint.storage", PlaytestFocus.Graphics, storage, storageLimit);
        if (machine != null && project.PerformanceAttention)
            return project.MemoryOverLimit || !project.FpsNearTarget
                ? new("dev.mem_gauge", PlaytestFocus.Graphics) : new("dev.fps_label", PlaytestFocus.Stability);
        if (design == null) return null;
        if (design.Reactions.Any()) return new("creative.test.fun", PlaytestFocus.Gameplay, (int)MathF.Round(project.EffectiveGameplayScore));
        if (design.Has(PhysicsShortcuts)) return new("blueprint.hint.physics", PlaytestFocus.Stability);
        if (design.Compression == 1) return new("blueprint.hint.compression", PlaytestFocus.Graphics);
        if (design.Has(LocalCoop)) return new("blueprint.hint.coop", PlaytestFocus.Gameplay);
        if (design.Has(LargeMaps)) return new("blueprint.hint.maps", PlaytestFocus.Gameplay);
        if (design.Has(Permadeath)) return new("blueprint.hint.permadeath", PlaytestFocus.Gameplay);
        if (design.Has(EnvironmentalNarrative)) return new("blueprint.hint.narrative", PlaytestFocus.Graphics);
        return null;
    }

    public static string PlaytestHint(GameProject p) => Diagnose(p) switch
    {
        { Key: "dev.mem_gauge" } => p.MemoryGaugeText(),
        { Key: "dev.fps_label" } => Loc.TrF("dev.fps_label", p.FpsEstimate, p.PlatformFpsTarget),
        { } issue => Loc.TrF(issue.Key, issue.Used, issue.Limit),
        null => string.Empty
    };
}

public partial class GameDevManager
{
    // Call once after registration and initial quality setup. Assignment on load only restores the receipt.
    public bool ApplyAcceptedBlueprint(GameProject project, DesignBlueprint blueprint)
    {
        if (blueprint == null || project is not { Phase: DevPhase.Planning, IsReleased: false, Blueprint: null } ||
            !UsesFullProduction(project) || !Projects.Contains(project) ||
            blueprint.Has(DesignBlueprint.GarageScrolling) && !_gm.GarageScrollingUnlocked) return false;

        if (blueprint.Target != null && (!blueprint.Target.Own || blueprint.Target.Platform != project.Platform)) return false;
        var accepted = blueprint.ForTarget(blueprint.Target == null ? null : _gm.ResolveOwnTarget(blueprint.Target.ProductId));
        if (accepted.Engineering != null) return false; // New engineering contracts must fund the quoted prototype at signing.
        if (blueprint.Target != null && (accepted.Target == null || accepted.Target.Platform != project.Platform)) return false;
        var q = accepted.Quote(project.Platform, project.EquippedComponents);
        if (!q.Fits) return false;
        if (accepted.Target != null && !project.SignTargetPerformance(accepted.Target.UsableMemoryKB, accepted.Target.FpsTarget, q, accepted.Target.Bandwidth)) return false;
        ApplySignedBlueprint(project, accepted, q);
        return true;
    }

    private static void ApplySignedBlueprint(GameProject project, DesignBlueprint accepted, DesignBudget q, int technologyFeatures = 0)
    {
        accepted.AcceptedComputeUsed = q.ComputeUsed;
        accepted.AcceptedComputeLimit = q.ComputeLimit;
        accepted.AcceptedStorageUsed = q.StorageUsed;
        accepted.AcceptedStorageLimit = q.StorageLimit;
        if (accepted.Engineering != null)
        {
            accepted.ModuleMask = accepted.FeatureMask() | technologyFeatures;
            accepted.SignedRamKB = q.RamKB;
            accepted.SignedComplexity = q.Complexity;
            accepted.SignedComplexityCap = q.ComplexityLimit;
            project.ApplyCappedDebtChange((float)accepted.EngineeringDebt);
        }
        project.Blueprint = accepted;
        project.EstimatedMonths += q.ExtraMonths;
        project.BugCount += q.Bugs;
        project.AdjustGameplay(q.Gameplay + accepted.CombinationFun);
        project.StoryScore += q.Story;
        project.GraphicsScore += q.Graphics;
        project.StabilityScore += q.Stability;
    }
}
