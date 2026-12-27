using System;
using System.Linq;

public sealed record IndustryRecoveryWork(int SignedDay, int DueDay);

public partial class GameProject
{
    public IndustryRecoveryWork RecoveryWork { get; set; }
}

public partial class GameDevManager
{
    internal bool IsRecoveryExclusive(GameProject game, IndustryHardwareProduct device) =>
        game.PlatformTarget?.ProductId == device.Id && game.PostRelease != PostReleaseType.Port &&
        !ReleasedGameSources().Any(p => p.BaseProject == game && p.PostRelease == PostReleaseType.Port);

    internal bool CommissionRecovery(GameProject source, PostReleaseType kind, long quotedFee, IndustryPlatformTarget rival = null)
    {
        if (GetPostReleaseCost(kind, source) != quotedFee) return false;
        if (kind == PostReleaseType.Port) {
            if (rival != null) {
                rival = RivalPortTargets(source).FirstOrDefault(t => t.SameModel(rival));
                if (rival == null) return false;
            } else if (NextPortPlatform(source) != Platform.PC) return false;
        }
        return CreateFollowup(source, kind, PostReleaseStrategy.Balanced, false, portMachine: rival,
            editionPlatform: kind == PostReleaseType.Port && rival == null ? Platform.PC : null, recovery: true) != null;
    }
}

public partial class GameManager
{
    internal void ScheduleRecoveryWork(GameProject p, int months)
    {
        int month = _calendar.MonthOf(BusinessDay), dueMonth = month + months;
        int due = _calendar.Start(dueMonth) + Math.Min(BusinessDay - _calendar.Start(month), _calendar.MonthLength(dueMonth));
        p.RecoveryWork = new(BusinessDay, due);
        p.Phase = DevPhase.Idle;
        p.EstimatedMonths = months;
        p.RecordExternalDevelopment();
    }

    internal string RecoveryWorkStatus(GameProject p, IndustryRecoveryWork work)
    {
        int month = _calendar.MonthOf(work.DueDay);
        string due = FormatStudioDate(month, work.DueDay - _calendar.Start(month) - 1);
        return Loc.TrF("industry.outsourcing.pending", ProjectKind(p.PostRelease), p.DevelopmentCost, due, due);
    }

    private void AdvanceRecoveryWork()
    {
        if (!HasIndustryCampaign) return;
        foreach (var p in _devMgr.Projects.Where(g => g.RecoveryWork != null && !g.IsReleased).ToArray()) {
            if (p.RecoveryWork is not {} work || p.IsReleased) continue;
            p.DevProgress = Math.Clamp((BusinessDay - work.SignedDay) / (float)(work.DueDay - work.SignedDay), 0, 1);
            p.MonthsSpent = p.EstimatedMonths * p.DevProgress;
            if (BusinessDay < work.DueDay) continue;
            p.RecoveryWork = null;
            p.Phase = DevPhase.ReadyToRelease;
            if (p.PostRelease == PostReleaseType.BugFixPatch) _devMgr.ReleaseGameDirect(p);
            MarkHUDDirty();
        }
    }
}
