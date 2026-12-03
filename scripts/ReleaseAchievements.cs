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
    internal static bool IsTitle(GameProject p) => p != null && p.PostRelease is PostReleaseType.None or PostReleaseType.Sequel;
    internal static bool IsReleasedTitle(GameProject p) => IsTitle(p) && p.IsReleased;

    // In production these are the IDs offered by both project planners. Keep an unknown mod
    // tech from adding a genre which cannot actually be selected.
    internal static HashSet<GameGenre> UnlockedReleaseGenres(IEnumerable<KeyValuePair<string, bool>> research)
    {
        var genres = new HashSet<GameGenre>(GameInitialUnlocks.StartGenres);
        foreach (var (id, researched) in research)
            if (researched && id.StartsWith("genre_", StringComparison.Ordinal) &&
                Enum.TryParse<GameGenre>(id[6..], true, out var genre) &&
                genre.ToString().Equals(id[6..], StringComparison.OrdinalIgnoreCase) &&
                genre is GameGenre.RAC or GameGenre.SIM or GameGenre.SPO or GameGenre.MUS or GameGenre.FTG or
                    GameGenre.MOBA or GameGenre.MMO or GameGenre.RTS or GameGenre.HOR or GameGenre.SAN or
                    GameGenre.ROG or GameGenre.VIS or GameGenre.PZL)
                genres.Add(genre);
        return genres;
    }

    // CompletedProjects is appended in settlement order, including ties in the same month.
    private void CheckTitleHistory(List<GameProject> titles, TechManager tech)
    {
        TryUnlock("first_game", titles.Count >= 1);
        TryUnlock("ten_games", titles.Count >= 10);
        TryUnlock("fifty_games", titles.Count >= 50);
        TryUnlock("challenge_10in10", titles.Count(p => p.OriginalReleaseMonth is >= 0 and < 120) >= 10);
        if (tech != null)
            TryUnlock("challenge_all_genres", UnlockedReleaseGenres(tech.ResearchedTech).IsSubsetOf(titles.Select(p => p.Genre)));

        int lowRun = 0;
        foreach (var p in titles)
        {
            int score = p.ReleaseReviewScore;
            TryUnlock("first_hit", score >= 85);
            TryUnlock("score_80", score >= 80);
            TryUnlock("score_95", score >= 95);
            TryUnlock("easter_trash", score < 30);
            TryUnlock("challenge_solo", score >= 70 && p.ReleaseEvidence?.FounderOnly == true);
            TryUnlock("easter_bug_feature", score >= 80 && p.ReleaseEvidence?.LaunchBugs > 50);
            TryUnlock("easter_trust_code", score >= 80 && p.ReleaseEvidence?.SkippedQA == true);
            TryUnlock("easter_lucky7", score >= 70 && p.OriginalReleaseMonth == 6 * 12 + 6);
            lowRun = score < 40 ? lowRun + 1 : 0;
            TryUnlock("easter_tanking", lowRun >= 3);
            TryUnlock("easter_cease_desist", p.ReleaseEvidence?.LegalWarningIssued == true);
            CheckTitleSales(p, TryUnlock);
        }
    }

    private static void CheckTitleSales(GameProject p, Func<string, bool, bool> unlock)
    {
        int copies = p.Sales;
        unlock("million_seller", copies >= 1_000_000);
        unlock("ten_million", copies >= 10_000_000);
        unlock("challenge_no_marketing", copies >= 1_000_000 && p.ReleaseEvidence?.PaidMarketing == false);
        unlock("easter_free_game", copies >= 500_000 && p.PriceModel == PriceModel.Free);
        unlock("easter_crocodile_tears", copies > 500_000 && p.ReleaseReviewScore < 30);
        unlock("easter_regardless", copies > 1_000_000 && p.ReleaseReviewScore < 40);
        unlock("easter_god_like", Math.Max(p.MonthsOnMarket, p.ReleaseEvidence?.MarketMonths ?? 0) >= 18);
    }

    // These callbacks are outside OnGameReleased's popup batch. Publish each new award once.
    private bool UnlockReleaseEvent(string id, bool condition)
    {
        if (!condition || Unlocked.Contains(id)) return false;
        UnlockExternalAchievement(id);
        return Unlocked.Contains(id);
    }

    internal void OnReleaseSalesChanged(GameProject p)
    {
        if (IsReleasedTitle(p)) CheckTitleSales(p, UnlockReleaseEvent);
    }

    internal void OnRemasterReleased(GameDevManager dev) => UnlockReleaseEvent("easter_remaster_king", CountRemasters(dev) >= 5);
    private static int CountRemasters(GameDevManager dev) => dev.RemasteredOriginals(releasedOnly: true).Count();

    internal void ReconcileReleasedHistory()
    {
        try
        {
            var dev = _gm.GetNodeOrNull<GameDevManager>("GameDevManager");
            if (dev == null) return;
            TryUnlock("easter_man", FounderNamedKobe);
            CheckReleaseLedger(dev, _gm.GetNodeOrNull<TechManager>("TechManager"));
            // Older saves deserialize the live catalogue and the release ledger separately.
            foreach (var p in dev.Projects.Where(p => IsReleasedTitle(p) && p.MonthsOnMarket > 0))
                CheckTitleSales(p, TryUnlock);
        }
        finally { NewUnlocks.Clear(); }
    }

    private void CheckLegalWarning(GameProject p)
    {
        if (!TrackingEnabled || !IsReleasedTitle(p) || !IsKnownBigGame(p.Name)) return;
        var evidence = p.ReleaseEvidence ??= new();
        if (!evidence.LegalWarningIssued)
        {
            _gm.ShowPopup(Loc.Tr("ach.easter_cease_desist"), Loc.TrF("ach.legal_warning", p.Name), Godot.Colors.Gold);
            evidence.LegalWarningIssued = true;
        }
        TryUnlock("easter_cease_desist", evidence.LegalWarningIssued);
    }
}

public partial class GameDevManager
{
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
