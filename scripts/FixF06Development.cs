using System;
using System.Linq;
using System.Text.Json;
using Godot;

internal sealed record F06DevelopmentRules(float QaCoverage, float QaFixesPerPolishWork,
    float MaxFollowupEffect, float AudioFeeAtFullScale, int AudioDeliveryMonths, float AudioQuality,
    float BrandSalesScale, float BrandDiscoveryBonus, float ContractCancellationTrustLoss,
    double SoftwareMaintenancePersonDaysPerDay, int RivalSoftwareAutoRepairThreshold);

internal static class F06Development
{
    internal static F06DevelopmentRules Rules { get; } = JsonSerializer.Deserialize<F06DevelopmentRules>(
        FileAccess.GetFileAsString("res://data/fix_f06_development.json"));
}

public partial class GameProject
{
    public float? F06PromisedScore { get; set; }
    public float[] F06DeliveredDesign { get; set; }
    public float F06DesignProgress { get; set; }
    public bool F06QAFixesScheduled { get; set; }
    public float F06QAFixCredit { get; set; }
    public float? F06FollowupEffect { get; set; }

    internal void CreditDesignDirection(float progress)
    {
        if (progress <= F06DesignProgress || !ProjectAllocation.ValidShares(DesignProfile, 5)) return;
        if (F06DeliveredDesign == null) F06DeliveredDesign = (float[])DesignProfile.Clone();
        else
        {
            float share = (progress - F06DesignProgress) / progress;
            for (int i = 0; i < F06DeliveredDesign.Length; i++)
                F06DeliveredDesign[i] += (DesignProfile[i] - F06DeliveredDesign[i]) * share;
        }
        F06DesignProgress = progress;
    }
}

public partial class GameDevManager
{
    internal sealed record ReleaseDelayPreview(int ReleaseMonth, float TrustLoss, float MarketingHype,
        float MarketExpectation, float PromisedScore, string BlockedReason);

    internal ReleaseDelayPreview PreviewReleaseDelay(GameProject project, int months, int reasonIndex)
    {
        if (!CanDelayRelease(project) || months is < 1 or > 6 || months > int.MaxValue - _gm.GameMonth ||
            (uint)reasonIndex >= (uint)DelayReasons.Length)
            return new(0, 0, 0, 0, 0, PlaytestText.Get("release.unavailable"));
        var loss = ProjectReleaseRules.Settings.DelayLoss(project.DelayCount, months);
        float trustLoss = Math.Min(PlayerTrust, -_gm.ProtectedStoryTrustChange(-loss.Trust));
        return new(_gm.GameMonth + months, trustLoss, Math.Max(0, project.MarketingHype - loss.Hype),
            Math.Max(0, ReleaseExpectation(project) - loss.Hype), ReleasePromise(project), null);
    }

    private static float DefaultReleaseExpectation(GameProject project) => IsSequelProject(project) && project.PredecessorScore > 0
        ? ProjectReleaseRules.Settings.SequelExpectation(project.PredecessorScore, project.SequelStrat) : 50f;

    internal static float ReleasePromise(GameProject project) => project.F06PromisedScore ?? (project.DelayCount > 0
        ? Math.Max(DefaultReleaseExpectation(project), project.ExpectedScore) : ReleaseExpectation(project));

    internal sealed record QATestPreview(int Found, string BlockedReason);

    internal QATestPreview PreviewQATest(GameProject project) => !IsReleaseCandidate(project) || !Projects.Contains(project)
        ? new(0, PlaytestText.Get("release.unavailable"))
        : new(project.QAWorksheet?.Found ?? (int)Math.Ceiling(project.BugCount * F06Development.Rules.QaCoverage), null);

    internal sealed record QAFixPreview(int Remaining, float EstimatedMonthlyFixes, string BlockedReason);

    internal QAFixPreview PreviewQAFixes(GameProject project, Team team)
    {
        if (!IsReleaseCandidate(project) || !Projects.Contains(project) || project.QAWorksheet is not { } qa)
            return new(0, 0, PlaytestText.Get("release.unavailable"));
        int remaining = Math.Min(project.BugCount, qa.Found - qa.Fixed);
        if (remaining <= 0) return new(0, 0, Loc.Tr("fix.f06.qa_no_open_defects"));
        var current = ProductionTeam(project);
        if (team == null || (current != null ? team != current || team.Task != TeamTask.DevelopGame : !CanTakeProject(team)))
            return new(remaining, 0, Loc.Tr("devmenu.no_team"));
        float estimate = CalculateDevSpeed(team, project) * .3f * F06Development.Rules.QaFixesPerPolishWork;
        return new(remaining, estimate, null);
    }

    internal bool ScheduleQAFixes(GameProject project, Team team)
    {
        if (PreviewQAFixes(project, team).BlockedReason != null) return false;
        team.Task = TeamTask.DevelopGame;
        team.CurrentProject = project;
        project.F06QAFixesScheduled = true;
        project.Phase = DevPhase.Polishing;
        return true;
    }

    private bool TryWorkOnQAFixes(GameProject project, Team team, float work)
    {
        if (!project.F06QAFixesScheduled || project.QAWorksheet is not { } qa) return false;
        if (team?.CurrentProject != project || work <= 0) return true;
        project.F06QAFixCredit += work * F06Development.Rules.QaFixesPerPolishWork;
        int fixedNow = Math.Max(0, Math.Min((int)project.F06QAFixCredit, Math.Min(project.BugCount, qa.Found - qa.Fixed)));
        project.FixBugs(fixedNow);
        project.QAWorksheet = qa with { Fixed = qa.Fixed + fixedNow };
        project.QATestReport = FormatQAReport(project);
        project.F06QAFixCredit -= fixedNow;
        if (project.BugCount == 0 || project.QAWorksheet.Fixed >= qa.Found)
        {
            project.F06QAFixesScheduled = false;
            project.F06QAFixCredit = 0;
            if ((project.Playtest?.ReleaseFromMonth ?? 0) <= _gm.GameMonth) project.Phase = DevPhase.ReadyToRelease;
        }
        return true;
    }

    internal static bool UsesGameUpdateSlot(PostReleaseType type) => type is PostReleaseType.BugFixPatch or
        PostReleaseType.ContentUpdate or PostReleaseType.Expansion or PostReleaseType.SkinDLC or PostReleaseType.ModKit or PostReleaseType.Port;

    internal bool GameUpdateReserved(GameProject source)
    {
        if (source == null) return false;
        var lineage = new EditionLineage();
        var root = lineage.Root(source);
        return Projects.Any(project => !project.IsReleased && !project.IsCancelledAfterProto &&
            project.BaseProject != null && UsesGameUpdateSlot(project.PostRelease) && lineage.Root(project.BaseProject) == root);
    }

    internal sealed record FollowupPreview(long Fee, float Months, float Scale, float Effect, string BlockedReason)
    {
        internal float? CalendarMonths { get; init; }
    }

    internal FollowupPreview PreviewConfiguredFollowup(GameProject source, PostReleaseType type, PostReleaseStrategy strategy,
        FollowupTerms terms)
    {
        if (source == null || terms is { IsValid: false })
            return new(0, 0, 0, 0, PlaytestText.Get("release.unavailable"));
        var quote = QuoteFollowup(source, type, strategy, terms);
        var active = ActiveFollowup(source, type);
        quote = quote with { CalendarMonths = ForecastRemainingMonths(active ?? FollowupForecastProject(source, type, terms, quote)) };
        if (UsesGameUpdateSlot(type) && GameUpdateReserved(source))
            return quote with { BlockedReason = Loc.Tr("fix.f06.update_busy") };
        if (!CanCreatePostRelease(type, source)) return quote with { BlockedReason = PlaytestText.Get("release.unavailable") };
        return quote with { BlockedReason = quote.Fee > _res.Money ? Loc.Tr("ui.insufficient_funds") : null };
    }

    private static FollowupPreview QuoteFollowup(GameProject source, PostReleaseType type, PostReleaseStrategy strategy, FollowupTerms terms)
    {
        float baseline = DefaultFollowupScale(type, source);
        float scale = AdjustsFollowupScope(type) ? terms?.Scale ?? baseline : baseline;
        float ratio = baseline > 0 ? scale / baseline : 1;
        float months = QuotePostReleaseMonths(type, source, strategy) * ratio;
        if (terms != null) months = Math.Max(terms.Months, months);
        long baseFee = GetPostReleaseCost(type, source);
        long fee = (long)Math.Min(long.MaxValue, decimal.Ceiling(baseFee * (decimal)ratio));
        long qa = Services.GameManager?.QuoteTechFollowupQa(source, type, fee) ?? 0;
        fee = (long)Math.Min(long.MaxValue, (decimal)fee + qa);
        return new(fee, Math.Max(1, months), scale, Math.Min(F06Development.Rules.MaxFollowupEffect, ratio), null);
    }

    internal static bool AdjustsFollowupScope(PostReleaseType type) => type is PostReleaseType.BugFixPatch or
        PostReleaseType.ContentUpdate or PostReleaseType.SkinDLC or PostReleaseType.Expansion or PostReleaseType.Remaster;

    private static int PatchFixCount(GameProject project, float effect) =>
        Math.Min(project.BugCount, (int)Math.Round(project.BugCount * .6f * effect));

    private static void RefreshMarketAge(GameProject project, int months, float effect)
    {
        if (project.MonthsOnMarket > 1) project.MonthsOnMarket = Math.Max(1, project.MonthsOnMarket - (int)(months * effect));
    }

    internal static float FollowupEffect(GameProject project)
    {
        if (project.F06FollowupEffect is float effect) return effect;
        if (project.IsReleased || project.BaseProject == null || !AdjustsFollowupScope(project.PostRelease)) return 1;
        float baseline = DefaultFollowupScale(project.PostRelease, project.BaseProject);
        return Math.Clamp(project.Scale / baseline, 0, F06Development.Rules.MaxFollowupEffect);
    }

    internal static float CurrentTitleBrand(GameProject project) => project.FinalScore <= 0 ? 0 :
        (Math.Clamp(project.FinalScore / 100f, 0, 1) +
            (float)(1 - Math.Exp(-project.Sales / (double)F06Development.Rules.BrandSalesScale))) / 2;

    private double SeriesDiscovery(GameProject project)
    {
        string family = GameManager.CatalogueFamily(project);
        var previous = CompletedProjects.Concat(Projects).Distinct().Where(title => title != project && title.IsReleased &&
            IsMarketEdition(title) && GameManager.CatalogueFamily(title) == family);
        return 1 + previous.Select(CurrentTitleBrand).DefaultIfEmpty().Max() * F06Development.Rules.BrandDiscoveryBonus;
    }
}
