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
    internal bool BuysAdSlots => TitleKey == "dev.marketing_ad";
    internal string Label => PriceLabel(Cost);
    internal string PriceLabel(int price) => price == 0 ? Loc.Tr(LabelKey) : Loc.TrF(LabelKey, price);
    private float HypeAt(int variation) => (BaseHype + variation) * (1 + Mathf.Min(Cost / 200000f, 0.5f));

    internal string Preview(float currentHype, float efficiency = 1f)
    {
        float low = HypeAt(0) * efficiency, high = HypeAt(Math.Max(0, HypeVariation - 1)) * efficiency;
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
    internal int Price(double costFactor) => (int)Math.Round(Cost * costFactor, MidpointRounding.AwayFromZero);
}

public partial class GameDevManager
{
    // Restore only offers actually present in the checkpoint. In particular, an absent
    // key cannot distinguish a pre-offer legacy save from a mod veto in this month.
    internal void RestoreMarketingOffers()
    {
        if (Services.TeamManager == null) return;
        int month = _gm.GameMonth;
        var teams = Services.TeamManager.Teams;
        foreach (var project in Projects)
        {
            if (project.ExistingDesktopId is not { Length: > 0 } id || project.MarketingOfferedMonth == month ||
                !MarketingDue(project, month) || !_gm.WasStudioEventPending(MarketingEventKey(project, month))) continue;
            if (Projects.Count(p => p.ExistingDesktopId == id) != 1) continue;
            var linked = teams.Where(team => team.CurrentProject?.ExistingDesktopId == id).Take(2).ToArray();
            if (linked.Length != 1 || linked[0].Task != TeamTask.DevelopGame) continue;
            // A legacy team can still hold a separately deserialized copy at this point.
            var copy = linked[0].CurrentProject;
            if (copy != project)
            {
                if (Projects.Contains(copy) || !MarketingDue(copy, month) ||
                    copy.MarketingStartMonth != project.MarketingStartMonth ||
                    copy.MarketingSprintSpent != project.MarketingSprintSpent ||
                    copy.MarketingSprintMonths != project.MarketingSprintMonths) continue;
                linked[0].CurrentProject = project;
            }
            if (_gm.IsManaged(project)) continue;
            project.MarketingOfferedMonth = month;
            QueueMarketingOffer(project, month);
        }
    }

    private void OfferMarketingTurn(GameProject project)
    {
        if (_gm.IsManaged(project)) return;
        int month = _gm.GameMonth;
        if (project.MarketingOfferedMonth == month || !MarketingDue(project, month) || !Projects.Contains(project) ||
            Services.TeamManager?.Teams.Any(team => team.Task == TeamTask.DevelopGame && team.CurrentProject == project) != true) return;
        // Claim the turn before invoking a mod: a veto also consumes this month's offer attempt.
        project.MarketingOfferedMonth = month;
        ModAPI.FireHooks(ModAPI.GameHook.BeforeMarketing);
        if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeMarketing) || !IsCurrentMarketingChoice(project, month)) return;
        QueueMarketingOffer(project, month);
    }

    private void QueueMarketingOffer(GameProject project, int month)
    {
        bool superseded = false;
        string title = Loc.TrF("dev.marketing_title", project.MarketingSprintMonths - project.MarketingSprintSpent);
        string text = Loc.TrF("dev.marketing_status", project.Name, project.MarketingSprintSpent + 1,
            project.MarketingSprintMonths, project.MarketingHype) + "\n" +
            Loc.TrF("development.campaign.reach_current", GameProject.LaunchHypeBonus(project.MarketingHype));
        var choices = MarketingAction.Choices.Select(action => {
            float earned = 0;
            var quote = _gm.QuoteMarketingAction(project, month, action);
            int price = quote.Price;
            return new GameManager.StudioEventOption(action.PriceLabel(price), () =>
            {
                if (superseded) return false;
                if (_gm.QuoteMarketingAction(project, month, action) == quote)
                    return TryApplyMarketing(project, month, action, price, out earned);
                superseded = true;
                QueueMarketingOffer(project, month);
                return false;
            }, () => price == 0 || _res.Money >= price, action.Preview(project.MarketingHype, quote.Efficiency),
                () => Loc.TrF("development.campaign.result", Loc.Tr(action.TitleKey), earned));
        }).ToArray();
        _gm.QueueStudioEvent(MarketingEventKey(project, month),
            () => !superseded && month == _gm.GameMonth && !_gm.IsManaged(project) && MarketingDue(project, month) && Projects.Contains(project),
            title, text, Theme.Accent, choices);
    }

    private static string MarketingEventKey(GameProject project, int month) => FormattableString.Invariant($"marketing:{project.DesktopId}:{month}");

    private static bool MarketingDue(GameProject p, int month) => !p.IsReleased && p.Phase == DevPhase.Marketing &&
        p.MarketingSprintSpent < p.MarketingSprintMonths && month - p.MarketingStartMonth == p.MarketingSprintSpent;

    internal GameProject CorporateMarketingProject(int month) => Services.TeamManager.Teams
        .Where(team => team.Task == TeamTask.DevelopGame)
        .Select(team => team.CurrentProject)
        .Where(project => project != null && !_gm.IsManaged(project) && Projects.Contains(project) && MarketingDue(project, month))
        .OrderBy(project => project.MarketingSprintMonths - project.MarketingSprintSpent)
        .FirstOrDefault();

    internal bool IsCurrentMarketingChoice(GameProject p, int month) => month == _gm.GameMonth &&
        p.MarketingOfferedMonth == month && MarketingDue(p, month) && Projects.Contains(p) &&
        Services.TeamManager.Teams.Any(t => t.Task == TeamTask.DevelopGame && t.CurrentProject == p);

    internal bool TryApplyMarketing(GameProject p, int month, MarketingAction action) =>
        TryApplyMarketing(p, month, action, _gm.QuoteMarketingAction(p, month, action).Price, out _);

    internal bool ProducerMarketingDue(GameProject p, int month) => _gm.IsManaged(p) && !p.IsReleased &&
        p.MarketingSprintStarted && p.MarketingSprintSpent < p.MarketingSprintMonths &&
        (p.Phase == DevPhase.Marketing || (p.Phase == DevPhase.Developing && IsSequelProject(p))) &&
        month - p.MarketingStartMonth == p.MarketingSprintSpent && ProductionTeam(p)?.Task == TeamTask.DevelopGame;

    internal bool ApplyProducerMarketing(GameProject p, MarketingAction action, int price)
    {
        int month = _gm.GameMonth;
        if (!ProducerMarketingDue(p, month) || p.MarketingOfferedMonth == month) return false;
        p.MarketingOfferedMonth = month;
        ModAPI.FireHooks(ModAPI.GameHook.BeforeMarketing);
        return !ModAPI.IsCancelled(ModAPI.GameHook.BeforeMarketing) && ProducerMarketingDue(p, month) &&
            Projects.Contains(p) && month == _gm.GameMonth &&
            TryApplyMarketing(p, month, action, price, out _, producer: true);
    }

    private bool TryApplyMarketing(GameProject p, int month, MarketingAction action, int price, out float hype, bool producer = false)
    {
        hype = 0;
        if (!producer && (_gm.IsManaged(p) || !IsCurrentMarketingChoice(p, month))) return false;
        var quote = _gm.QuoteMarketingAction(p, month, action);
        if (price != quote.Price || price < 0 || (price > 0 && _res.Money < price)) return false;
        bool parallel = producer && p.Phase == DevPhase.Developing;
        // Claim first: SpendMoney and mod hooks can synchronously call back into the game.
        p.MarketingSprintSpent++;
        if (price > 0 && !_res.SpendMoney(price, "marketing", p.Name))
        {
            p.MarketingSprintSpent--;
            return false;
        }
        if (action.BuysAdSlots)
            _gm.RecordAdPurchase(month, month, p.Genre, p.F04AdAudience, (decimal)(double)(float)price, action.Cost);
        p.RecordMarketingSpend(price);
        if (!parallel) p.MonthsSpent++;
        hype = action.RollHype(IndustryReplay.For("marketing"), out bool viral) * quote.Efficiency;
        if (viral) p.DevLog.Add(Loc.Tr("dev.marketing_viral"));
        p.MarketingHype += hype;
        if (action.TitleKey == "dev.marketing_demo") _gm.RegisterDmTrustPublicDemo(p, month);
        UpdateMarketingTurn(p, alongsideProduction: parallel);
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
