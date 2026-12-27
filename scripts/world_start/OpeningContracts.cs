using System.Linq;

public partial class GameManager
{
    private void OfferOpeningWork()
    {
        if (OpeningSnapshot is not { } start || OutsourceTaskPool.Any(t => t.OpeningService != null) ||
            !ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem)) return;
        OutsourceTaskPool.Add(new OutsourceTask {
            OpeningService = start.ServiceKey, Name = Loc.Tr("opening.job." + start.ServiceKey),
            Description = Loc.Tr("opening.job.terms"), RequiredSkill = SkillType.Program, RequiredLevel = 0,
            Reward = start.ServiceRewardFor(_opening.Region), Duration = start.ServiceMonths, Remaining = start.ServiceMonths
        });
        TrimOutsourceOffers();
    }
    private static bool ValidOpeningWork(OutsourceTask task, WorldOpening start, string foundingRegion) => start != null &&
        task.OpeningService == start.ServiceKey && task.Reward == start.ServiceRewardFor(foundingRegion) &&
        task.RequiredSkill == SkillType.Program && task.RequiredLevel == 0 && task.Duration == start.ServiceMonths &&
        task.Remaining == task.Duration && task.MonthsSpent >= 0 && task.MonthsSpent < task.Duration &&
        !task.GarageScrolling && !task.PhysicsBrief && !task.IsHighRisk && !task.GivesTechBoost;
}
