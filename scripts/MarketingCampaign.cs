using System;
using System.Linq;
using Godot;

public partial class GameProject
{
    internal int MarketingStartMonth { get; set; } = -1;
    internal int MarketingOfferedMonth { get; set; } = -1;
    internal double? TrackedMarketingSpend { get; set; }
    internal static float LaunchHypeBonus(float hype) => Mathf.Clamp(hype / 100f, 0f, .6f);
}

internal sealed record MarketingAction(string TitleKey, string LabelKey, int Cost, int BaseHype, int HypeVariation)
{
    internal static readonly MarketingAction[] Choices =
    {
        new("dev.marketing_ad", "dev.marketing_ad_cost", 80000, 10, 15),
        new("dev.marketing_con", "dev.marketing_con_cost", 120000, 15, 20),
        new("dev.marketing_demo", "dev.marketing_demo_cost", 0, 8, 12),
        new("development.campaign.devlog", "dev.marketing_devlog", 0, 14, 0),
    };

    internal const double ViralChance = .1;
    internal string Label => Cost == 0 ? Loc.Tr(LabelKey) : Loc.TrF(LabelKey, Cost);
    private float HypeAt(int variation) => (BaseHype + variation) * (1 + Mathf.Min(Cost / 200000f, 0.5f));

    internal string Preview(float currentHype)
    {
        float low = HypeAt(0), high = HypeAt(Math.Max(0, HypeVariation - 1));
        float before = GameProject.LaunchHypeBonus(currentHype);
        float afterLow = GameProject.LaunchHypeBonus(currentHype + low);
        float afterHigh = GameProject.LaunchHypeBonus(currentHype + high);
        string hype = HypeVariation > 0 ? Loc.TrF("development.campaign.hype_range", low, high)
            : Loc.TrF("development.campaign.hype_fixed", low);
        string reach = before >= .6f ? Loc.Tr("development.campaign.reach_cap")
            : afterLow == afterHigh ? Loc.TrF("development.campaign.reach_fixed", before, afterLow)
            : Loc.TrF("development.campaign.reach_range", before, afterLow, afterHigh);
        string viral = HypeVariation > 0 ? "\n" + Loc.TrF("development.campaign.viral_chance", ViralChance) : "";
        return $"{hype} · {reach}{viral}";
    }

    internal float RollHype(Random random, out bool viral)
    {
        viral = false;
        if (HypeVariation == 0) return HypeAt(0);
        float hype = HypeAt(random.Next(HypeVariation));
        viral = random.NextDouble() < ViralChance;
        return viral ? hype * 2 : hype;
    }
    internal bool Affordable(float money) => Cost == 0 || money >= Cost;
}

public partial class GameDevManager
{
    public override void _Process(double delta)
    {
        if (Services.TeamManager == null) return;
        int month = _gm.GameMonth;
        foreach (var team in Services.TeamManager.Teams)
        {
            var project = team.CurrentProject;
            if (team.Task != TeamTask.DevelopGame || project?.Phase != DevPhase.Marketing || project.MarketingOfferedMonth == month) continue;
            if (project.MarketingStartMonth < 0) UpdateMarketingTurn(project);
            if (!MarketingDue(project, month)) continue;
            project.MarketingOfferedMonth = month;
            ModAPI.FireHooks(ModAPI.GameHook.BeforeMarketing);
            if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeMarketing) || !IsCurrentMarketingChoice(project, month)) continue;

            string title = Loc.TrF("dev.marketing_title", project.MarketingSprintMonths - project.MarketingSprintSpent);
            string text = Loc.TrF("dev.marketing_status", project.Name, project.MarketingSprintSpent + 1,
                project.MarketingSprintMonths, project.MarketingHype) + "\n" +
                Loc.TrF("development.campaign.reach_current", GameProject.LaunchHypeBonus(project.MarketingHype));
            var choices = MarketingAction.Choices.Select(action => {
                float earned = 0;
                return new GameManager.StudioEventOption(action.Label, () =>
                    TryApplyMarketing(project, month, action, out earned),
                    () => action.Affordable(_res.Money), action.Preview(project.MarketingHype),
                    () => Loc.TrF("development.campaign.result", Loc.Tr(action.TitleKey), earned));
            }).ToArray();
            _gm.QueueStudioEvent($"marketing:{team.GetHashCode()}:{month}",
                () => month == _gm.GameMonth && MarketingDue(project, month) && Projects.Contains(project),
                title, text, Theme.Accent, choices);
        }
    }

    private static bool MarketingDue(GameProject p, int month) => !p.IsReleased && p.Phase == DevPhase.Marketing &&
        p.MarketingSprintSpent < p.MarketingSprintMonths && month - p.MarketingStartMonth == p.MarketingSprintSpent;

    internal GameProject CorporateMarketingProject(int month) => Services.TeamManager.Teams
        .Where(team => team.Task == TeamTask.DevelopGame)
        .Select(team => team.CurrentProject)
        .Where(project => project != null && Projects.Contains(project) && MarketingDue(project, month))
        .OrderBy(project => project.MarketingSprintMonths - project.MarketingSprintSpent)
        .FirstOrDefault();

    internal bool IsCurrentMarketingChoice(GameProject p, int month) => month == _gm.GameMonth &&
        p.MarketingOfferedMonth == month && MarketingDue(p, month) && Projects.Contains(p) &&
        Services.TeamManager.Teams.Any(t => t.Task == TeamTask.DevelopGame && t.CurrentProject == p);

    internal bool TryApplyMarketing(GameProject p, int month, MarketingAction action) => TryApplyMarketing(p, month, action, out _);

    private bool TryApplyMarketing(GameProject p, int month, MarketingAction action, out float hype)
    {
        hype = 0;
        if (!IsCurrentMarketingChoice(p, month) || !action.Affordable(_res.Money)) return false;
        // Claim first: SpendMoney and mod hooks can synchronously call back into the game.
        p.MarketingSprintSpent++;
        if (action.Cost > 0 && !_res.SpendMoney(action.Cost, "marketing", p.Name))
        {
            p.MarketingSprintSpent--;
            return false;
        }
        p.RecordMarketingSpend(action.Cost);
        p.MonthsSpent++;
        hype = action.RollHype(Random.Shared, out bool viral);
        if (viral) p.DevLog.Add(Loc.Tr("dev.marketing_viral"));
        p.MarketingHype += hype;
        UpdateMarketingTurn(p);
        if (GameplayInterceptors.Listening("game.marketing_applied"))
        {
            var args = ModBridge.MarketProject(p);
            args["action"] = action.TitleKey;
            args["hype"] = hype;
            args["month"] = month;
            GameplayInterceptors.Notify("game.marketing_applied", args);
        }
        ModAPI.FireHooks(ModAPI.GameHook.AfterMarketing);
        return true;
    }
}
