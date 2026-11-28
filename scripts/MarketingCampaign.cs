using System;
using System.Linq;
using Godot;

public partial class GameProject
{
    internal int MarketingStartMonth { get; set; } = -1;
    internal int MarketingOfferedMonth { get; set; } = -1;
}

internal sealed record MarketingAction(string LabelKey, int Cost, int BaseHype, int HypeVariation)
{
    internal static readonly MarketingAction[] Choices =
    {
        new("dev.marketing_ad_cost", 80000, 10, 15),
        new("dev.marketing_con_cost", 120000, 15, 20),
        new("dev.marketing_demo_cost", 0, 8, 12),
        new("dev.marketing_devlog", 0, 14, 0),
    };

    internal string Label => Cost == 0 ? Loc.TrF(LabelKey, BaseHype) : Loc.TrF(LabelKey, Cost);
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
                project.MarketingSprintMonths, project.MarketingHype);
            var choices = MarketingAction.Choices.Select(action => new GameManager.StudioEventOption(action.Label, () => {
                if (TryApplyMarketing(project, month, action)) return true;
                if (!action.Affordable(_res.Money)) _gm.ShowToast(Loc.Tr("ui.insufficient_funds"), action.Label, Theme.Warning);
                return false;
            }, () => action.Affordable(_res.Money))).ToArray();
            _gm.QueueStudioEvent($"marketing:{team.GetHashCode()}:{month}",
                () => month == _gm.GameMonth && MarketingDue(project, month) && Projects.Contains(project),
                title, text, Theme.Accent, choices);
        }
    }

    private static bool MarketingDue(GameProject p, int month) => !p.IsReleased && p.Phase == DevPhase.Marketing &&
        p.MarketingSprintSpent < p.MarketingSprintMonths && month - p.MarketingStartMonth == p.MarketingSprintSpent;

    internal bool IsCurrentMarketingChoice(GameProject p, int month) => month == _gm.GameMonth &&
        p.MarketingOfferedMonth == month && MarketingDue(p, month) && Projects.Contains(p) &&
        Services.TeamManager.Teams.Any(t => t.Task == TeamTask.DevelopGame && t.CurrentProject == p);

    internal bool TryApplyMarketing(GameProject p, int month, MarketingAction action)
    {
        if (!IsCurrentMarketingChoice(p, month) || !action.Affordable(_res.Money)) return false;
        // Claim first: SpendMoney and mod hooks can synchronously call back into the game.
        p.MarketingSprintSpent++;
        if (action.Cost > 0 && !_res.SpendMoney(action.Cost, "marketing"))
        {
            p.MarketingSprintSpent--;
            return false;
        }
        p.RecordMarketingSpend(action.Cost);
        p.MonthsSpent++;
        float hype = action.BaseHype;
        if (action.HypeVariation > 0)
        {
            hype += Random.Shared.Next(action.HypeVariation);
            hype *= 1 + Mathf.Min(action.Cost / 200000f, 0.5f);
            if (Random.Shared.NextDouble() < 0.1)
            {
                hype *= 2;
                p.DevLog.Add(Loc.Tr("dev.marketing_viral"));
            }
        }
        p.MarketingHype += hype;
        UpdateMarketingTurn(p);
        ModAPI.FireHooks(ModAPI.GameHook.AfterMarketing);
        return true;
    }
}
