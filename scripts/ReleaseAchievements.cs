using System;
using System.Collections.Generic;
using System.Linq;

// Serialized in the project, including the copies inside team and completed-project saves.
public sealed class ReleaseAchievementEvidence
{
    public bool? FounderOnly { get; set; }
    public bool? PaidMarketing { get; set; }
    public bool RandomTitle { get; set; }
    public bool? SkippedQA { get; set; }
    public int? LaunchBugs { get; set; }
    public bool LegalWarningIssued { get; set; }
    public int MarketMonths { get; set; }
    public bool FromPlanning { get; set; }
    public Dictionary<int, string> TechnicalLeads { get; set; }
}

public partial class GameProject
{
    internal ReleaseAchievementEvidence ReleaseEvidence { get; set; }

    internal void BeginReleaseTracking(bool paidMarketing = false)
    {
        ReleaseEvidence = new() { FromPlanning = true, PaidMarketing = paidMarketing };
    }

    internal void RecordDevelopmentTeam(Team team)
    {
        foreach (var leader in team.Members.Where(e => GameManager.IsTalentTechnicalLeader(e) &&
                     e.Talent.HasDomain(TalentDomain.Game) && team.ProductionAttendance(e, Services.GameManager.WorkMonthDays) > 0))
            ((ReleaseEvidence ??= new()).TechnicalLeads ??= new())[leader.Id] = leader.DisplayName;
        if (ReleaseEvidence?.FromPlanning != true || ReleaseEvidence.FounderOnly == false) return;
        if (team.Members.Count > 0)
            ReleaseEvidence.FounderOnly = team.Members.All(e => e.Id == 1);
    }

    internal void RecordExternalDevelopment()
    {
        if (ReleaseEvidence != null) ReleaseEvidence.FounderOnly = false;
    }

    internal void RecordMarketingSpend(float amount)
    {
        if (amount <= 0) return;
        (ReleaseEvidence ??= new()).PaidMarketing = true;
        if (TrackedMarketingSpend.HasValue) TrackedMarketingSpend += amount;
    }

    internal void CaptureReleaseFacts()
    {
        var evidence = ReleaseEvidence ??= new();
        evidence.LaunchBugs = BugCount;
        evidence.MarketMonths = 1;
        // ReadyToRelease is also proof of QA on saves that predate the worksheet.
        if (Phase == DevPhase.ReadyToRelease || QAWorksheet != null || !string.IsNullOrEmpty(QATestReport))
            evidence.SkippedQA = false;
        else if (evidence.FromPlanning && evidence.SkippedQA != false) evidence.SkippedQA = true;
    }
}

public partial class AchievementManager
{
    // These general release predicates also serve victory/replay code; they do not award achievements.
    internal static bool IsTitle(GameProject p) => p != null && p.PostRelease is PostReleaseType.None or PostReleaseType.Sequel;
    internal static bool IsReleasedTitle(GameProject p) => IsTitle(p) && p.IsReleased;
    internal static bool IsBreakoutHit(GameProject p) => IsReleasedTitle(p) && p.ReleaseReviewScore >= 85;

    public void OnGameReleased(GameProject released = null)
    {
        NewUnlocks.Clear();
        // Release day has already booked its receipt and captured launch defects.
        OnReleaseSalesChanged(released);
    }

    internal void OnReleaseSalesChanged(GameProject p)
    {
        const string id = "ach_buy_bug_get_game";
        const int million = 1_000_000;
        if (p is not { IsReleased: true, Sales: >= million, Market: { } market } || !GameDevManager.IsMarketEdition(p)) return;
        int launchBugs = p.ReleaseEvidence?.LaunchBugs ?? p.BugCount;
        if (launchBugs < 40 || p.StabilityScore >= 40 || AchievementV231Progress.IsUnlocked(id)) return;

        // Market receipts contain net units. Event demand and unreceipted legacy totals cannot certify sales.
        long bookedUnits = market.Receipts.Sum(receipt => (long)receipt.Units)
            + market.RegionalReceipts.Sum(receipt => (long)receipt.Units);
        if (bookedUnits < million) return;

        var evidence = new CampusAwardEvidence(_gm.GameMonth,
            p.ExistingAwardProjectId is { Length: > 0 } projectId ? ["game/" + projectId] : [],
            [new("blueprint.bugs", launchBugs, "template"), new("ui.sales", bookedUnits)]) { Subject = p.Name };
        _gm.RecognizeSettledAward(() => TryUnlockV231(id, evidence));
    }
    internal void OnRemasterReleased(GameDevManager dev) { }
    internal void ReconcileReleasedHistory() { NewUnlocks.Clear(); }
}

public partial class GameDevManager
{
    internal static void ValidateReleaseLinks(System.Text.Json.JsonElement root)
    {
        if (!root.TryGetProperty("projectLinks", out var links) || links.ValueKind != System.Text.Json.JsonValueKind.Object) return;
        foreach (string key in new[] { "completed", "parents", "parentProjects" })
            if (links.TryGetProperty(key, out var indices))
                foreach (var index in indices.EnumerateArray()) index.TryGetInt32(out _);
    }

    // Same-snapshot indices preserve identity and distinguish two identically named releases.
    internal void RestoreReleaseLinks(System.Text.Json.JsonElement links)
    {
        if (links.ValueKind != System.Text.Json.JsonValueKind.Object) return;
        if (links.TryGetProperty("completed", out var completed) && completed.GetArrayLength() == CompletedProjects.Count)
        {
            for (int i = 0; i < CompletedProjects.Count; i++)
            {
                if (!completed[i].TryGetInt32(out int index) || (uint)index >= Projects.Count) continue;
                var live = Projects[index];
                var row = CompletedProjects[i];
                if (live.IsReleased && live.PostRelease == row.PostRelease && live.Name == row.Name && live.OriginalReleaseMonth == row.OriginalReleaseMonth)
                    CompletedProjects[i] = live;
            }
        }
        if (links.TryGetProperty("parents", out var parents) && parents.GetArrayLength() == Projects.Count)
            for (int i = 0; i < Projects.Count; i++)
                if (parents[i].TryGetInt32(out int index) && (uint)index < CompletedProjects.Count && Projects[i].PostRelease != PostReleaseType.None)
                    Projects[i].BaseProject = CompletedProjects[index];
        // Older slots can contain a released source in Projects without a completed catalogue entry.
        if (links.TryGetProperty("parentProjects", out var parentProjects) && parentProjects.GetArrayLength() == Projects.Count)
            for (int i = 0; i < Projects.Count; i++)
            {
                var child = Projects[i];
                if (child.BaseProject != null || child.PostRelease is PostReleaseType.None or PostReleaseType.ConsoleHardware ||
                    !parentProjects[i].TryGetInt32(out int index) || (uint)index >= Projects.Count || index == i) continue;
                var source = Projects[index];
                if (source.IsReleased && IsMarketEdition(source)) child.BaseProject = source;
            }
    }

    internal void RecoverInterruptedReleases()
    {
        var recorded = CompletedProjects.ToHashSet();
        foreach (var project in Projects)
        {
            if (!project.IsReleased || project.Phase != DevPhase.Released || project.MonthsOnMarket <= 0 ||
                project.ReleaseEvidence?.LaunchBugs == null || project.PublishedReviewScore.HasValue || recorded.Contains(project))
                continue;
            if (project.PostRelease is not (PostReleaseType.None or PostReleaseType.Sequel or PostReleaseType.Port))
                continue;

            // Older builds could stop at the release-day event after booking the revenue.
            // Restore the catalogue entry without replaying launch revenue or fan rewards.
            int after = CompletedProjects.FindLastIndex(p => p.OriginalReleaseMonth <= project.OriginalReleaseMonth);
            project.PublishedReviewScore = project.ReleaseReviewScore;
            CompletedProjects.Insert(after + 1, project);
        }
    }
}
