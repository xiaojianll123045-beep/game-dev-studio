using System;

public partial class GameManager
{
    internal bool IndustryHeadless { get; private set; }

    internal void EnableIndustryHeadless()
    {
        if (IsInsideTree()) throw new InvalidOperationException("Select presentation before adding the career scene");
        IndustryHeadless = true;
    }

    private void RefreshIndustryHeadlessInbox()
    {
        if (_files != null) SyncDivisionDesktopApps();
        if (_tutorialOfferPending && !IsUIPanelOpen && HasStudioClock) ShowTutorialOffer();
        RefreshStudioInboxBadge();
    }

    // The player clock and the synchronous driver both settle all outstanding business days in OnMonthEnd.
    internal void CloseIndustryHeadlessMonth()
    {
        int previous = GameMonth;
        if (!StepIndustryMonth())
            throw new InvalidOperationException($"Incomplete career month {previous + 1} (clock {GameMonth}, kernel {Kernel.Month})");
        if (_ironmanMonthWaiting)
        {
            _ironmanWriter?.WaitForIdleAsync().GetAwaiter().GetResult();
            DrainIronmanResults();
            if (_ironmanMonthWaiting) throw new InvalidOperationException($"Could not checkpoint career month {GameMonth}");
        }
    }
}
