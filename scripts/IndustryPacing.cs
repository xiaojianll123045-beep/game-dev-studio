using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private IndustryPacingState OfficePacing => Industry.Pacing ??= new();
    private IndustryOfficeCycle OfficeCycle => IndustryAuditWindow || IndustryEndgameQuarterly || GovernanceQuarterly
        ? IndustryOfficeCycle.Urgent : IndustryGroupActive ? IndustryOfficeCycle.Annual : IndustryOfficeCycle.Garage;

    internal void TickIndustryPacing()
    {
        if (!HasIndustryCampaign || _devMgr == null) return;
        ScanIndustryAlerts();
        // Drain a pending report from an older save (or a skipped profit hook)
        // before Close advances LastClose. Reading the save never consumes it.
        PostIndustryOfficeReports();
        OfficePacing.Close(GameMonth, OfficeCycle, IndustryGroupActive);
    }

    private void PostIndustryOfficeReports()
    {
        var state = OfficePacing;
        if (state.Pending.Count == 0) return;
        int first = state.Reports.Count;
        state.Post(_devMgr.MonthlyProfitLog, GameMonth);
        for (int i = first; i < state.Reports.Count; i++)
        {
            var report = state.Reports[i];
            QueueIndustryInbox(new("office", report.EndMonth, Cycle: report.Cycle));
        }
    }

    internal bool StartIndustryFastForward() => StartIndustryJump(IndustryMonthJump.Event);
    private void CancelIndustryFastForward()
    {
        if (_industryClock.Jumping) _industryClock.Stop();
    }
}
