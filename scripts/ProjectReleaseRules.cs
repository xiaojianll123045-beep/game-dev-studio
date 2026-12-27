using System;
using System.Text.Json;

internal sealed record ProjectReleaseRules(int SequelExpectationBonus, int SequelStrategyExpectationDelta, float SequelInnovationBonus, float ConservativeReviewVariance,
    float AiGameplayWeight, float AiFirstTierScore, float EngineMatchBest, float EngineMissingFeaturePenalty, float EngineMatchFloor,
    double DefectsAtMinimumScale, double DefectsPerScale, double DefectsPerExtraDeveloper, double MaxExtraDeveloperDefectFactor,
    double DefectProgressSlope, double DefectNewWorkFactor,
    float ProductionFunBaselineCap, float ProductionFunPerRemainingMonth, float ProductionFunBaseYield,
    float ProductionFunExpertYield, float ProductionExpertCapacity,
    double PiracyPriceElasticity, double PiracyRateCeiling,
    float SequelBaseWorkMonths, float SequelPredecessorScopeFactor,
    float DelayBaseTrustLoss, float DelayRepeatTrustLoss, float DelayBaseHypeLoss, float DelayRepeatHypeLoss, float DelayMonthlyLossFactor,
    double ConsoleSuccessorShipmentShare, double ConsoleMonthlyCatalogueRetention, double ConsoleCatalogueFloor,
    int ConsoleKitBaseCost, double ConsoleKitMarketScale, double ConsoleKitVolumeDiscount,
    double DistributorCounterofferSpread, double DistributorMaximumFee, int ExclusiveReferenceMonths, double ExclusiveFixedCostWeight,
    double ExpansionOwnerTakeRate, double UpdateOwnerTakeRate, double SkinOwnerTakeRate, double AddonMonthlySalesRetention)
{
    internal static ProjectReleaseRules Settings { get; } =
        JsonSerializer.Deserialize<ProjectReleaseRules>(FileAccess.GetFileAsString("res://assets/project_release_rules.json"))
        ?? throw new JsonException("Invalid project release rules");

    internal float SequelWorkMultiplier(GameProject source) => source == null ? 1 :
        1 + Math.Clamp(source.Scale, 0, 1) * SequelPredecessorScopeFactor;

    internal (float Trust, float Hype) DelayLoss(int priorDelays, int months)
    {
        float duration = 1 + Math.Max(0, months - 1) * DelayMonthlyLossFactor;
        return ((DelayBaseTrustLoss + priorDelays * DelayRepeatTrustLoss) * duration,
            (DelayBaseHypeLoss + priorDelays * DelayRepeatHypeLoss) * duration);
    }

    internal float SequelExpectation(float predecessorScore, SequelStrategy strategy = SequelStrategy.Cautious) =>
        Math.Clamp(predecessorScore + SequelExpectationBonus + (strategy switch
        {
            SequelStrategy.Revolutionary => -SequelStrategyExpectationDelta,
            SequelStrategy.Steady => SequelStrategyExpectationDelta,
            _ => 0
        }), 0, 100);
}
