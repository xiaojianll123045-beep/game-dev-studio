using System;
using System.Collections.Generic;

internal interface IStudioMonthHost
{
    bool MultiplayerCareerSaves { get; }
    bool MultiplayerCloseBlocked { get; }
    bool GameOver { get; }
    bool TerminalDefault { get; }
    bool HasIndustryCampaign { get; }
    int GameMonth { get; set; }
    float MonthProgress { set; }
    StudioCalendar Calendar { get; }
    int SettledBusinessDays { get; }
    void SaveInterruptedMonth();
    bool BeforeStudioMonth();
    void AdvanceBusinessThrough(int elapsedDays);
    IndustryKernelMonthUndo CaptureMonth();
    void CloseStudioMonth();
    void FinishResearchLabor();
    void RestoreAfterFailure();
    void RequireMultiplayerSave();
    bool CanPublishCampusMonth { get; }
    void PublishCampusMonth();
    void SaveAfterMonth();
}

internal static class StudioMonthTransaction
{
    internal static void Close<THost>(THost host, ref bool closingMonth, ref List<Action> monthPublications, ref bool saveAfterMonth,
        Action<int, List<Action>> checkpoint = null)
        where THost : IStudioMonthHost
    {
        if (host.MultiplayerCareerSaves && host.MultiplayerCloseBlocked) return;
        if (host.GameOver || host.TerminalDefault || closingMonth) return;
        int previousMonth = host.GameMonth;
        var before = host.HasIndustryCampaign ? host.CaptureMonth() : null;
        closingMonth = true;
        try
        {
            host.CloseStudioMonth();
            if (host.HasIndustryCampaign && host.GameMonth != previousMonth) host.FinishResearchLabor();
        }
        catch
        {
            monthPublications = null;
            saveAfterMonth = false;
            before?.Restore();
            if (before != null) host.RestoreAfterFailure();
            throw;
        }
        finally { before?.Release(); closingMonth = false; }
        if (host.MultiplayerCareerSaves && host.GameMonth != previousMonth) host.RequireMultiplayerSave();
        var publications = monthPublications;
        monthPublications = null;
        if (checkpoint != null) checkpoint(previousMonth, publications);
        else if (publications != null) foreach (var publish in publications) publish();
        if (host.GameMonth != previousMonth && host.CanPublishCampusMonth) host.PublishCampusMonth();
        if (saveAfterMonth) {
            saveAfterMonth = false;
            host.SaveAfterMonth();
        }
    }

    internal static bool TryAdvanceClock<THost>(THost host) where THost : IStudioMonthHost
    {
        if (!host.BeforeStudioMonth()) return false;
        host.MonthProgress = 0;
        host.AdvanceBusinessThrough(host.Calendar.Start(host.GameMonth + 1));
        if (host.GameOver)
        {
            host.MonthProgress = (host.SettledBusinessDays - host.Calendar.Start(host.GameMonth)) / (float)host.Calendar.MonthLength(host.GameMonth);
            host.SaveInterruptedMonth();
            return false;
        }
        host.GameMonth++;
        return true;
    }
}
