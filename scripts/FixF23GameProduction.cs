using System;
using System.Linq;

public sealed record RivalGameProduction(double RequiredWork, double FinishedWork = 0, double Quality = 0,
    double Defects = 0, int LastMonth = -1)
{
    internal bool Valid(int month) => double.IsFinite(RequiredWork) && RequiredWork > 0 &&
        double.IsFinite(FinishedWork) && FinishedWork >= 0 && FinishedWork <= RequiredWork &&
        double.IsFinite(Quality) && Quality >= 0 && double.IsFinite(Defects) && Defects >= 0 && LastMonth >= -1 && LastMonth <= month;

    internal RivalGameProduction Advance(int month, double workers, double capacity, double defectMultiplier)
    {
        if (month <= LastMonth || workers <= 0 || capacity <= 0) return this;
        var rules = FixF23DecisionRules.Current;
        double production = Math.Min(RequiredWork - FinishedWork, capacity * (1 - rules.QualityWorkShare));
        double total = FinishedWork + production;
        float before = (float)(FinishedWork / RequiredWork), after = (float)(total / RequiredWork);
        double defects = GameDevManager.ProductionDefects(.5f, (int)Math.Ceiling(workers), before, after, 1f) * defectMultiplier;
        double testing = (capacity - production) * rules.QualityBugFixesPerPersonMonth;
        return this with { FinishedWork = total, LastMonth = month,
            Quality = Quality + (GameDevManager.ProductionModuleQuality(after) - GameDevManager.ProductionModuleQuality(before)) * capacity / workers,
            Defects = Math.Max(0, Defects + defects - testing) };
    }

    internal int B07DefectCount => (int)Math.Min(int.MaxValue, Math.Floor(Defects));

    internal float Review(AIStudio.AIGameRelease game)
    {
        float quality = (float)Quality;
        var review = new GameProject
        {
            Genre = game.Genre, Theme = game.Theme,
            GraphicsScore = BalanceModDB.Get("project.init.graphics", 30f) + quality,
            GameplayScore = BalanceModDB.Get("project.init.gameplay", 35f) + quality,
            AudioScore = BalanceModDB.Get("project.init.audio", 25f) + quality,
            StoryScore = BalanceModDB.Get("project.init.story", 20f) + quality,
            NetworkScore = BalanceModDB.Get("project.init.network", 0f) + quality,
            StabilityScore = BalanceModDB.Get("project.init.stability", 30f) + quality,
            BugCount = B07DefectCount
        };
        return Math.Clamp(GameDevManager.PreviewReviewScore(review) + game.Score, 0, 100);
    }
}

public partial class GameManager
{
    internal (double Workers, double Capacity, double Defects) RivalGameLabor(AIStudio studio, int concurrentTitles)
    {
        int staff = CompetitorGameStaff(studio);
        if (staff <= 0 || CourtFrozen(studio.Name)) return default;
        var roster = RivalResearchRoster(studio, TalentMarketDomain.Games).Take(staff).ToArray();
        double workers = Math.Min(FixF23DecisionRules.Current.GameTeamSize, (double)staff / concurrentTitles);
        // Pooled payroll covers staff without individual talent records. Give each pooled seat one baseline worker-month.
        double capacity = (staff - roster.Length + roster.Sum(person =>
            TalentProgression.EffectivePersonMonths(person.Rank, person.Ability, 1, 1))) / staff;
        double defectFactor = (staff - roster.Length + roster.Sum(person => TalentProgression.DefectMultiplier(person.Rank))) / staff;
        return (workers, capacity * workers, defectFactor);
    }
}
