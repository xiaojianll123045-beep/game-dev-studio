using Godot;
using System;
using System.Linq;
using System.Text.Json;

internal static class StoryEventBalance
{
    internal sealed record Milestone(string Id, int Year, long? Sales, double? MarketCap, int? Employees,
        int Cash, int CasualFans, int DiehardFans)
    {
        internal bool Earned(int year, long sales, double marketCap, int employees) =>
            Year > 0 && year >= Year &&
            (Sales is > 0 && sales >= Sales.Value || MarketCap is > 0 && marketCap >= MarketCap.Value) &&
            (!Employees.HasValue || employees >= Employees.Value) &&
            (Cash > 0 || CasualFans > 0 || DiehardFans > 0) && Cash >= 0 && CasualFans >= 0 && DiehardFans >= 0;
    }

    internal sealed record FanMeeting(string Size, int? Cost, float? Conversion, int? Cooldown)
    {
        internal bool Configured => Cost is >= 0 && Conversion is > 0 and <= 1 && Cooldown is > 0;
    }

    internal sealed record TrustRules(int InactiveMonths, float MonthlyDecay, int RecoveryCooldown, float RecoveryGain, float PresaleMultiplier, int ProtectionMonths, float ProtectedLossMultiplier, int RecoveryDays);
    internal sealed record ReleaseResponseRules(int PoliticianPublicFans, int FormerEmployeePublicFans, int CloneLetterCost,
        float CloneLetterSales, int StoryWorkdays, float StoryEventFatigue, int PrankFans, int FanArtCasual, int FanArtDiehard, int BurnoutLeaveDays, int BurnoutBonus, int RemixLicenseFee, int DeclinedCasualFans);
    internal sealed record SuccessionRules(float ReviewCeiling, float ExperimentalCeiling, float ResearchSpeed, float StaffEfficiency);
    internal sealed record EternalRules(int MinMonths, int ProfitMonths);
    internal sealed record Rules(Milestone[] Milestones, FanMeeting[] FanMeetings,
        System.Collections.Generic.Dictionary<string, double> CrisisCostShares, double CrisisReferenceBudget, TrustRules Trust, ReleaseResponseRules ReleaseResponse, EternalRules Eternal, SuccessionRules Succession);

    private static readonly Lazy<Rules> Data = new(() => JsonSerializer.Deserialize<Rules>(
        FileAccess.GetFileAsString("res://scripts/story_events/performance.json")));
    internal static Rules Config => Data.Value;
}

public partial class GameManager
{
    private void CheckPerformanceMilestones()
    {
        var story = GetNode<StoryEvents>("StoryEvents");
        long sales = CompletedProjects().Sum(p => (long)p.Sales);
        double marketCap = (double)_devMgr.SharePrice * _devMgr.SharesOutstanding;
        int employees = _empMgr.Employees.Count;
        foreach (var tier in StoryEventBalance.Config.Milestones)
        {
            if (string.IsNullOrWhiteSpace(tier.Id) || !tier.Earned(GameYear, sales, marketCap, employees) ||
                !story.TryMarkCampaignEvent("performance-milestone/" + tier.Id)) continue;
            // Old saves retained the payout in the cashbook but did not serialize the era flag.
            if (tier.Cash > 0 && !_res.Cashbook.Any(entry => entry.Category == "era_milestone" && entry.Amount == tier.Cash))
                _res.EarnMoney(tier.Cash, "era_milestone");
            if (tier.CasualFans > 0 || tier.DiehardFans > 0) _fanMgr.ChangeFans(tier.CasualFans, tier.DiehardFans);
            string title = Loc.Tr("ach.cat_milestone");
            string audience = Loc.TrF("interface.era.fans", tier.DiehardFans, tier.CasualFans);
            string message = tier.Cash > 0 ? Loc.TrF("interface.era.bonus", tier.Cash) : "";
            if (tier.CasualFans > 0 || tier.DiehardFans > 0)
                message = message.Length > 0 ? message + "\n" + audience : audience;
            QueueStudioReport("performance", "milestone", GameMonth, tier.Id, title, message, Colors.Gold);
        }
    }
}

public partial class GameManager
{
    private Action AddFanMeetingChoices(VBoxContainer card, Action refresh)
    {
        card.AddChild(WorkspaceUi.Text(Loc.Tr("fin.fan_event_btn"), 15));
        var choices = new System.Collections.Generic.List<(Button Button, StoryEventBalance.FanMeeting Tier)>();
        foreach (var tier in StoryEventBalance.Config.FanMeetings)
        {
            string label = Loc.Tr("multiplayer.budget." + tier.Size);
            if (tier.Configured)
                label += $" · {Loc.TrF("misc.total_cost", tier.Cost.Value)} · {tier.Conversion.Value:P0} · {Loc.TrF("ui.cd_months", tier.Cooldown.Value)}";
            var button = MkPButton(label, 200, 32);
            WorkspaceUi.ButtonStyle(button, primary: true);
            button.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            card.AddChild(button);
            button.Pressed += () => { if (_fanMgr.HoldFanEvent(tier)) refresh(); };
            choices.Add((button, tier));
        }
        var hint = BusinessLabel(card, "", "");
        return () =>
        {
            foreach (var choice in choices) choice.Button.Disabled = !_fanMgr.CanHoldFanEvent(choice.Tier);
            hint.Visible = _fanMgr.FanEventCooldown > 0;
            if (hint.Visible) hint.Text = Loc.TrF("ui.cd_months", _fanMgr.FanEventCooldown);
        };
    }
}
