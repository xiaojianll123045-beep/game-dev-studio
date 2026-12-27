using Godot;
using System;
using System.Linq;

public partial class StoryEvents
{
    private const string TrustCollapsePending = "trust-collapse/pending";
    private const string TrustRepairs = "trust-repair/";
    private const string TrustRepairPending = "trust-repair-pending/";

    internal bool HasPublicStatementPending => _triggeredEvents.Any(key => key.StartsWith(TrustRepairPending, StringComparison.Ordinal));

    internal bool SchedulePublicStatement(int day) => !HasPublicStatementPending &&
        TryMarkCampaignEvent(FormattableString.Invariant($"{TrustRepairPending}{day}"));

    internal void CompleteTrustRepair(int settledDay)
    {
        var pending = _triggeredEvents.FirstOrDefault(key => key.StartsWith(TrustRepairPending, StringComparison.Ordinal));
        if (pending == null || !int.TryParse(pending.AsSpan(TrustRepairPending.Length), out int due) || settledDay < due) return;
        _triggeredEvents.Remove(pending);
        var dev = _gm.GetNode<GameDevManager>("GameDevManager");
        dev.PlayerTrust = Mathf.Min(100, dev.PlayerTrust + StoryEventBalance.Config.Trust.RecoveryGain);
        dev.TrustHistory.Add(dev.PlayerTrust);
        MarkTrustRepair(_gm.GameMonth);
        _gm.MarkHUDDirty();
    }

    public override void _Process(double delta)
    {
        if (_gm is { HasStudioClock: true } && HasPublicStatementPending) CompleteTrustRepair(_gm.SettledBusinessDays);
    }

    private bool ReviewBombAvailable => _gm.StoryEventSocialReady && _gm.StoryEventChannelMature("store");

    private void ClearUnavailableTrustCollapse()
    {
        if (!ReviewBombAvailable) _triggeredEvents.Remove(TrustCollapsePending);
    }

    internal void AssignTrustCollapseToRelease(GameProject project, bool paidAddon = false)
    {
        ClearUnavailableTrustCollapse();
        if (!ReviewBombAvailable || project.PriceModel != PriceModel.BuyToPlay || (!paidAddon && !GameDevManager.IsMarketEdition(project))) return;
        var pending = _triggeredEvents.FirstOrDefault(key => key.StartsWith(TrustCollapsePending + "/", StringComparison.Ordinal) &&
            !key.EndsWith("/" + project.DesktopId, StringComparison.Ordinal));
        if (pending == null ? !_triggeredEvents.Remove(TrustCollapsePending) : !_triggeredEvents.Remove(pending)) return;
        TryMarkCampaignEvent("trust-collapse/" + project.DesktopId);
    }

    internal float TrustCollapseLaunchFactor(GameProject project) =>
        project.PriceModel == PriceModel.BuyToPlay && _triggeredEvents.Contains("trust-collapse/" + project.DesktopId) ? StoryEventBalance.Config.Trust.PresaleMultiplier : 1f;

    internal bool TrustRepairReady(int month, int cooldown) => !_triggeredEvents.Any(key =>
        key.StartsWith(TrustRepairs, StringComparison.Ordinal) && int.TryParse(key.AsSpan(TrustRepairs.Length), out int previous) &&
        month - previous < cooldown);

    internal void MarkTrustRepair(int month)
    {
        _triggeredEvents.RemoveWhere(key => key.StartsWith(TrustRepairs, StringComparison.Ordinal));
        TryMarkCampaignEvent(FormattableString.Invariant($"{TrustRepairs}{month}"));
    }
}

public partial class GameManager
{
    private const int ReleaseTrustGraceMonths = 6;

    internal static bool StudioTrustCanDecay(int month, int lastRelease, int inactiveMonths) =>
        lastRelease >= 0 && month - lastRelease >= Math.Max(ReleaseTrustGraceMonths, inactiveMonths);

    internal static float ProtectedStoryTrustChange(float change, int month, int lastRelease, int window, float multiplier) =>
        change < 0 && lastRelease >= 0 && month >= lastRelease && month - lastRelease < window ? change * multiplier : change;

    internal float ProtectedStoryTrustChange(float change) => AdjustStudioTrustDelta(_devMgr, change);

    private int LastStudioReleaseMonth(GameDevManager dev) => dev.ReleasedGameSources()
        .Where(p => p.OriginalReleaseMonth <= GameMonth)
        .Select(p => p.OriginalReleaseMonth).DefaultIfEmpty(-1).Max();

    internal float AdjustStudioTrustDelta(GameDevManager dev, float delta, bool attributableLoss = false)
    {
        if (delta >= 0 || attributableLoss || dev == null) return delta;
        var rules = StoryEventBalance.Config.Trust;
        return ProtectedStoryTrustChange(delta, GameMonth, LastStudioReleaseMonth(dev),
            Math.Max(ReleaseTrustGraceMonths, rules.ProtectionMonths), rules.ProtectedLossMultiplier);
    }

    private void ApplyInactiveStudioTrustChange()
    {
        var rules = StoryEventBalance.Config.Trust;
        if (!StudioTrustCanDecay(GameMonth, LastStudioReleaseMonth(_devMgr), rules.InactiveMonths) || _devMgr.PlayerTrust <= 0) return;
        _devMgr.PlayerTrust = Mathf.Max(0, _devMgr.PlayerTrust + AdjustStudioTrustDelta(_devMgr, -rules.MonthlyDecay));
        _devMgr.TrustHistory.Add(_devMgr.PlayerTrust);
    }

    private float MarketTreatmentMorale(Employee employee, float marketPay)
    {
        float wageGap = marketPay > 0 ? Math.Clamp((employee.Salary - marketPay) / marketPay, -1f, 1f) : 0;
        int office = _roomMgr?.FurniturePoints(OfficeEffect.Satisfaction) ?? 0;
        return wageGap * (1 + employee.GetTraitSatisfactionDecay()) + office * Employee.MonthlySatisfactionPerOfficePoint;
    }

    private Action AddTrustRecoveryAction(VBoxContainer card)
    {
        var story = GetNode<StoryEvents>("StoryEvents");
        var rules = StoryEventBalance.Config.Trust;
        bool Available() => _devMgr.PlayerTrust < 100 && _devMgr.CompletedProjects.Any(StoryEventPaidAudience) &&
            story.TrustRepairReady(GameMonth, rules.RecoveryCooldown) && !story.HasPublicStatementPending;
        var button = MkPButton(Loc.Tr("story.trust.public_statement_button"), 200, 32);
        button.TooltipText = Loc.TrF("story.trust.public_statement", rules.RecoveryGain, rules.RecoveryDays, rules.RecoveryCooldown);
        WorkspaceUi.ButtonStyle(button, primary: true);
        button.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        card.AddChild(button);
        button.Pressed += () =>
        {
            if (!Available()) return;
            if (!story.SchedulePublicStatement(SettledBusinessDays + rules.RecoveryDays)) return;
            button.Disabled = true;
        };
        return () => button.Disabled = !Available();
    }
}
