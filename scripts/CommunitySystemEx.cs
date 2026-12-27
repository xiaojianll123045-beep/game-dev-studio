using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class CommunitySystemEx : Node
{
    private GameManager _gm => Services.GameManager;
    private FanManager _fanMgr => Services.FanManager;
    private LiveOpsSystem _liveOps => Services.GameManager?.GetNodeOrNull<LiveOpsSystem>("LiveOpsSystem");

    public List<CommunityPost> Feed { get; private set; } = new();
    public List<MediaReview> PendingReviews { get; private set; } = new();
    public List<SeasonDefinition> Seasons { get; private set; } = new();
    public float CommunityToxicity { get; set; }

    public void MonthlyTick()
    {
        GeneratePosts();
        ProcessSeasons();
        ProcessCommunityToxicity();
    }

    // ── 社区帖子 ──
    private void GeneratePosts()
    {
        if (IndustryReplay.For("community").Next(100) > 40) return;

        var recentProj = CommunityTitle();
        if (recentProj == null) return;

        var templates = (recentProj.FinalScore switch
        {
            >= 85 => new[] {
                Loc.TrF("sim.community.best", recentProj.Name),
                Loc.TrF("sim.community.genre_theme", recentProj.Name, recentProj.Genre.Name(), recentProj.Theme.Name()) },
            >= 60 => new[] {
                Loc.TrF("sim.community.decent", recentProj.Name),
                Loc.TrF("sim.community.worth_it", recentProj.Name),
                Loc.TrF("sim.community.underrated", recentProj.Name) },
            _ => new[] {
                Loc.TrF("sim.community.letdown", recentProj.Name) }
        }).ToList();
        if (recentProj.FinalScore >= 85 && recentProj.Genre is GameGenre.ACT or GameGenre.RPG or GameGenre.AVG)
            templates.Add(Loc.TrF("sim.community.second_run", recentProj.Name));
        if (recentProj.FinalScore < 60 && recentProj.BugCount > 0) templates.Add(Loc.TrF("sim.community.buggy", recentProj.Name));
        if (recentProj.FinalScore < 60 && recentProj.PriceModel == PriceModel.BuyToPlay && recentProj.Market != null)
            templates.Add(Loc.TrF("sim.community.refund", recentProj.Name));

        Feed.Add(new CommunityPost
        {
            AuthorName = GetRandomName(),
            Platform = _gm.StoryEventChannelMature("store") && _gm.StoryEventStoreTrade(recentProj)
                ? Loc.Tr("sim.community.steam_reviews") : Loc.Tr("popup.fan_title"),
            Content = templates[IndustryReplay.For("community").Next(templates.Count)],
            Upvotes = IndustryReplay.For("community").Next(10, 5000),
            PostType = recentProj.FinalScore >= 70 ? "praise" : "complaint",
            RelatedGame = recentProj.Name
        });

        if (Feed.Count > 100) Feed.RemoveRange(0, Feed.Count - 100);
    }

    private GameProject CommunityTitle() => _gm.StoryEventSocialReady
        ? Services.GameDevManager.CompletedProjects.LastOrDefault(project => GameManager.StoryEventPaidAudience(project) &&
            _gm.GameMonth - project.OriginalReleaseMonth >= 1 && project.MonthsOnMarket <= project.SalesLifetimeMonths)
        : null;

    private string GetRandomName()
    {
        string[] names = { Loc.Tr("sim.community.user_enthusiast"), Loc.Tr("sim.community.user_night_shift"), Loc.Tr("sim.community.user_indie"), Loc.Tr("sim.community.user_graphics"), Loc.Tr("sim.community.user_story"), Loc.Tr("sim.community.user_collector"), Loc.Tr("sim.community.user_veteran") };
        return names[IndustryReplay.For("community").Next(names.Length)];
    }

    // ── 赛季系统 ──
    public void StartSeason(string gameName, SeasonDefinition def)
    {
        def.GameName = gameName;
        def.IsActive = true;
        RegisterSeason(def);
        _gm.ShowToast("🎮", Loc.TrF("sim.community.season_start", gameName, def.SeasonNumber), Colors.Cyan);
    }

    internal void RegisterSeason(SeasonDefinition season)
    {
        if (!Seasons.Contains(season)) Seasons.Add(season);
    }

    internal void ResetManagedSeasons() => Seasons.RemoveAll(s => s.F18Managed);

    private void ProcessSeasons()
    {
        for (int i = Seasons.Count - 1; i >= 0; i--)
        {
            var s = Seasons[i];
            if (!s.IsActive || s.F18Managed) continue;
            s.ActiveMonths++;
            if (s.ActiveMonths >= s.DurationMonths)
            {
                s.IsActive = false;
                _gm.ShowToast("🏁", Loc.TrF("sim.community.season_end", s.GameName), Colors.Gray);
            }
        }
    }

    // ── 社区毒性 ──
    private void ProcessCommunityToxicity()
    {
        CommunityToxicity = Mathf.Max(0, CommunityToxicity - 1f);
        var recentProj = CommunityTitle();
        if (recentProj is { FinalScore: < 50, BugCount: > 0 })
            CommunityToxicity = Mathf.Min(100, CommunityToxicity + 3f);
    }

    // ── 媒体评测 ──
    public void GenerateMediaReview()
    {
        var proj = Services.GameDevManager.CompletedProjects.LastOrDefault();
        if (proj == null) return;

        var outlets = Enumerable.Range(1, 5).Select(index => Loc.Tr($"review.outlet_{index}"));
        foreach (var outlet in outlets)
        {
            float score = Mathf.Clamp(proj.FinalScore + IndustryReplay.For("community").Next(-10, 10), 20, 100);
            PendingReviews.Add(new MediaReview
            {
                OutletName = outlet,
                Score = score,
                Excerpt = score switch { >= 85 => Loc.Tr("sim.community.review_best"), >= 70 => Loc.Tr("sim.community.review_good"), >= 50 => Loc.Tr("sim.community.review_average"), _ => Loc.Tr("sim.community.review_poor") },
                Verdict = score >= 70 ? Loc.Tr("sim.community.recommend") : Loc.Tr("sim.community.avoid")
            });
        }
    }
}
