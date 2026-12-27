using System;
using System.Globalization;
using System.Linq;

public partial class GameManager
{
    // Handle every modern signed target here. The old runtime supplies the fallback only for legacy plans.
    internal OsRuntimeResult SignedGameRuntime(GameProject game, IndustryPlatformTarget target, Platform platform,
        GameDeviceCohort cohort, int month)
    {
        var plan = game.WizardPlan;
        if (plan?.TargetIsasBySystem is not { } selections) return default;
        if (cohort.System == BallySystemId || target?.SystemId == BallySystemId)
            return cohort.System == BallySystemId && platform == Platform.Console && cohort.BallyBasicReady &&
                BallyTitle(game) && (target == null || target.SystemId == BallySystemId) &&
                selections.TryGetValue(BallySystemId, out var ballyIsas) &&
                ballyIsas.Contains(WizardHistoricalInstructionSet(BallySystemId), StringComparer.Ordinal)
                    ? OsRuntimeResult.Native : default;

        OsRuntimeResult best = default;
        const string modelPrefix = "isa-model/";
        foreach (string id in game.F06MarketSystemIds)
        {
            if (!selections.TryGetValue(id, out var choices) || choices is not { Length: > 0 }) continue;
            bool directAsm = plan.LanguageForSystem(id) == "ASM";
            if (id.StartsWith(modelPrefix, StringComparison.Ordinal))
            {
                if (!HasIndustryCampaign || !int.TryParse(id.AsSpan(modelPrefix.Length), NumberStyles.None,
                    CultureInfo.InvariantCulture, out int modelId)) continue;
                var model = target?.ProductId == modelId ? target : ResolveOwnTarget(modelId);
                if (model == null || model.Platform != platform || !GameRunsOnModel(model, cohort.Hardware) ||
                    IsConsoleKitModel(model) && !ConsoleModelRunsOn(model, cohort)) continue;
                string isa = WizardModelInstructionSet(id, OsHardwareBlueprint(cohort.Hardware) ?? model.Specification);
                if (isa == null || !choices.Contains(isa, StringComparer.Ordinal)) continue;
                if (SignedBuildForTarget(game, id, isa) is not { } build) return OsRuntimeResult.Native;
                double performance = IsaRuntimeMultiplier(build, OsHardwareBlueprint(cohort.Hardware) ?? model.Specification);
                if (performance > 0)
                {
                    double optimization = Math.Min(1, performance / Math.Max(1, build.PerformanceMultiplier));
                    if (optimization >= 1) return OsRuntimeResult.Native;
                    var modeled = new OsRuntimeResult(OsRuntimeMode.NativeUnoptimized, optimization, 1);
                    if (modeled.MarketWeight > best.MarketWeight) best = modeled;
                }
                continue;
            }
            if (cohort.System == null) continue;
            int major = GameSystemMajor(game, id, month);
            foreach (string isa in choices)
            {
                var result = GetSignedOsRuntimeCompatibility(cohort.System, cohort.Major, id, major, cohort.Hardware,
                    isa, SignedBuildForTarget(game, id, isa), month, directAsm);
                if (result.Mode == OsRuntimeMode.Native) return result;
                if (result.MarketWeight > best.MarketWeight) best = result;
            }
        }
        return best;
    }

    private static IsaBuildProfile? SignedBuildForTarget(GameProject game, string system, string isa) =>
        game.WizardPlan?.SystemIds.FirstOrDefault() == system &&
        (game.InstructionBuild ?? game.WizardPlan.SignedInstructionBuild) is { } build && build.IsaId == isa
            ? build : null;
}
