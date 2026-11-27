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
    private MarketingPopup _marketingPopup;

    // Present only a currently actionable month, even after loading or waiting behind another panel.
    // The general event queue never holds marketing callbacks.
    public override void _Process(double delta)
    {
        if (GodotObject.IsInstanceValid(_marketingPopup) || Services.TeamManager == null) return;
        int month = _gm.GameMonth;
        foreach (var team in Services.TeamManager.Teams)
        {
            var p = team.CurrentProject;
            if (team.Task != TeamTask.DevelopGame || p?.Phase != DevPhase.Marketing || p.MarketingOfferedMonth == month) continue;
            if (p.MarketingStartMonth < 0) UpdateMarketingTurn(p); // In-flight legacy save.
            if (!MarketingDue(p, month) || !_gm.CanPresentMarketingPopup) continue;
            p.MarketingOfferedMonth = month;
            ModAPI.FireHooks(ModAPI.GameHook.BeforeMarketing);
            if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeMarketing) || !IsCurrentMarketingChoice(p, month)) return;
            _marketingPopup = new MarketingPopup();
            _marketingPopup.Open(_gm, this, p, month, _res);
            return;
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
