using System;
using System.Linq;
using System.Text.Json;

internal sealed record ProjectScopeRules(int MinimumPercent, int FirstReleaseLimit, int MaximumPercent, int QualifyingReviewScore,
    float WorkBase, float WorkPerScale, float ReferenceCapacity, int MarketingCashBasisPoints)
{
    internal static readonly ProjectScopeRules Settings = Load();

    private static ProjectScopeRules Load()
    {
        var value = JsonSerializer.Deserialize<ProjectScopeRules>(FileAccess.GetFileAsString("res://scripts/project_scope.json"));
        if (value == null || value.MinimumPercent is < 1 or > 100 || value.FirstReleaseLimit < value.MinimumPercent ||
            value.FirstReleaseLimit > value.MaximumPercent || value.MaximumPercent > 100 || value.QualifyingReviewScore is < 0 or > 100 ||
            !float.IsFinite(value.WorkBase) || value.WorkBase <= 0 ||
            !float.IsFinite(value.WorkPerScale) || value.WorkPerScale < 0 ||
            !float.IsFinite(value.ReferenceCapacity) || value.ReferenceCapacity <= 0 ||
            value.MarketingCashBasisPoints is < 0 or > 10000)
            throw new JsonException("Invalid project scope rules");
        return value;
    }

    internal int HistoryLimit(bool hasQualifiedRelease) => hasQualifiedRelease ? MaximumPercent : FirstReleaseLimit;
    internal bool Qualifies(int reviewScore) => reviewScore >= QualifyingReviewScore;
    internal float NominalMonths(float baseMonths, float scale) => baseMonths * (WorkBase + scale * WorkPerScale);
    internal float CalendarCapacity(float capacity, float scale) =>
        float.IsFinite(capacity) && capacity > 0 && float.IsFinite(scale) && scale > 0
            ? Math.Min(1, capacity / (ReferenceCapacity * scale)) : 0;
}

internal readonly record struct ProjectScopeQuote(int MinPercent, int MaxPercent, int HistoryMaxPercent,
    bool CashLimited, bool CanStart, float BaseMonths, float? CalendarMonths, IndustryProjectQuote Economics, long MarketingLimit, long MarketingAdvice, bool HasTeam)
{
    // Compatibility for callers compiled against the former quote member.
    internal float EstimatedMonths => CalendarMonths ?? float.PositiveInfinity;
}

internal readonly record struct WizardScopeValidation(int MinPercent, int HistoryMaxPercent,
    bool CanStart, IndustryProjectQuote Economics);

public partial class GameDevManager
{
    internal ProjectScopeQuote QuoteProjectScope(float scale, double marketing, float baseMonths,
        GameProject source = null, DesignBlueprint blueprint = null, Team team = null,
        Func<float, Team, GameProject> forecastProject = null)
    {
        var rules = ProjectScopeRules.Settings;
        int historyLimit = ProjectHistoryLimit(rules);
        var design = ProjectCostDesign(blueprint);
        var economics = QuoteProjectEconomics(scale, source, design);
        long marketingLimit = ProjectMarketingLimit;
        bool marketingAllowed = AllowsProjectMarketing(marketing, marketingLimit);
        int limit = 0;
        if (marketingAllowed)
        {
            int low = rules.MinimumPercent;
            int high = historyLimit;
            // At a fixed design the contract value is nondecreasing with the selected scope.
            while (low <= high)
            {
                int percent = low + (high - low) / 2;
                long commitment = QuoteProjectEconomics(percent / 100f, source, design).ContractValue;
                if (CanFundProject(commitment, marketing)) { limit = percent; low = percent + 1; }
                else high = percent - 1;
            }
        }

        float nominal = rules.NominalMonths(baseMonths, scale) * ProjectReleaseRules.Settings.SequelWorkMultiplier(source);
        team ??= ForecastCrew(source == null ? DefaultTeamWorkKind.NewGame : DefaultTeamWorkKind.Sequel);
        float capacity = ProjectCalendarCapacity(rules, scale, team);
        bool allowed = ProjectScopeAllowed(rules, historyLimit, economics, scale, marketing, baseMonths, capacity, marketingAllowed);
        float? forecast = allowed ? ForecastRemainingMonths(forecastProject != null ? forecastProject(scale, team) :
            ScopeForecastProject(baseMonths, scale, team, [.33f, .33f, .34f], source?.Genre ?? default,
                source?.Theme ?? default, source?.Platform ?? Platform.PC, null, null, blueprint, source), team) : null;
        return new(rules.MinimumPercent, limit, historyLimit, limit < historyLimit, allowed, nominal, forecast,
            economics, marketingLimit, _res.ProjectMarketingAdvice(_gm.StudioDue), team != null);
    }

    internal WizardScopeValidation ValidateWizardScope(float scale, double marketing, float baseMonths, Team team)
    {
        var rules = ProjectScopeRules.Settings;
        int historyLimit = ProjectHistoryLimit(rules);
        var economics = QuoteProjectEconomics(scale, design: ProjectCostDesign(null));
        bool marketingAllowed = AllowsProjectMarketing(marketing, ProjectMarketingLimit);
        float capacity = ProjectCalendarCapacity(rules, scale, team);
        return new(rules.MinimumPercent, historyLimit,
            ProjectScopeAllowed(rules, historyLimit, economics, scale, marketing, baseMonths, capacity, marketingAllowed), economics);
    }

    private bool ProjectScopeAllowed(ProjectScopeRules rules, int historyLimit, IndustryProjectQuote economics,
        float scale, double marketing, float baseMonths, float capacity, bool marketingAllowed) =>
        float.IsFinite(baseMonths) && baseMonths > 0 && float.IsFinite(scale) && capacity > 0 &&
        scale >= rules.MinimumPercent / 100f && scale <= historyLimit / 100f &&
        marketingAllowed && CanFundProject(economics.ContractValue, marketing);

    private float ProjectCalendarCapacity(ProjectScopeRules rules, float scale, Team team) =>
        team == null ? 0 : rules.CalendarCapacity(CalculateTeamSpeed(team), scale);

    private int ProjectHistoryLimit(ProjectScopeRules rules) => rules.HistoryLimit(ReleasedGameSources().Any(p =>
        AchievementManager.IsReleasedTitle(p) && rules.Qualifies(p.ReleaseReviewScore)));

    private DesignBlueprint ProjectCostDesign(DesignBlueprint design) => design ?? (_gm.HasIndustryCampaign
        ? new DesignBlueprint { Engineering = DesignBlueprint.Rules.Starter } : null);

    internal long ProjectMarketingLimit => _res.ProjectMarketingLimit(_gm.StudioDue);

    private static bool AllowsProjectMarketing(double marketing, long limit) =>
        double.IsFinite(marketing) && marketing >= 0 &&
        OpeningAmount.FromDouble(marketing).CompareTo(OpeningAmount.FromWhole(limit)) <= 0;

    internal bool CanFundProject(long development, double marketing) => _res.CanFundProject(development, marketing, _gm.StudioDue);
}

public partial class ResourceManager
{
    private OpeningAmount ProjectAvailableCash(float obligations) => (_wallet ?? OpeningAmount.FromFloat(Money))
        .Plus(OpeningAmount.FromFloat(Math.Max(obligations, 0)).Negated());

    internal long ProjectMarketingLimit(float obligations) => !float.IsFinite(obligations) || !float.IsFinite(Money) ? 0 :
        ProjectAvailableCash(obligations).WholeShare(10000, 10000);

    internal long ProjectMarketingAdvice(float obligations) => !float.IsFinite(obligations) || !float.IsFinite(Money) ? 0 :
        ProjectAvailableCash(obligations).WholeShare(ProjectScopeRules.Settings.MarketingCashBasisPoints, 10000);

    internal bool CanFundProject(long development, double marketing, float obligations)
    {
        if (development < 0 || !double.IsFinite(marketing) || marketing < 0 ||
            !float.IsFinite(obligations) || !float.IsFinite(Money)) return false;
        if (development == 0 && marketing == 0) return true;
        var required = OpeningAmount.FromWhole(development).Plus(OpeningAmount.FromDouble(marketing));
        return ProjectAvailableCash(obligations).CompareTo(required) >= 0;
    }

    internal bool FundProject(long development, double marketing, string category, string name, long licenses = 0)
    {
        if (licenses < 0 || licenses > long.MaxValue - Math.Max(0, development) || !CanFundProject(development + licenses, marketing, 0)) return false;
        if (development == 0 && marketing == 0 && licenses == 0) return true;
        // Use the decimal wallet even on a legacy save. Each posting keeps its own category and precise cost.
        if (!_wallet.HasValue) RestoreOpeningWallet(OpeningAmount.FromFloat(Money));
        if (development > 0)
        {
            SpendOperatingMoney(development, category, name, category == "project_development" ? "cashbook.tx.production" : null,
                OpeningAmount.FromWhole(development));
        }
        if (licenses > 0)
            SpendOperatingMoney(licenses, "engine_license", name, null, OpeningAmount.FromWhole(licenses));
        if (marketing > 0)
            SpendOperatingMoney((float)marketing, "project_marketing", name, null, OpeningAmount.FromDouble(marketing));
        return true;
    }
}
