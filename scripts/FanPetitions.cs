using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private const string FanPetitionEventKey = "fan-petition";

    private void TryFanPetition()
    {
        if (GameMonth < 6 || _fanMgr.DiehardFans < 30 || ActiveFanPetition != null ||
            !_devMgr.CompletedProjects.Any(p => StoryEventPaidAudience(p) && p.OriginalReleaseMonth < GameMonth)) return;
        var rng = IndustryReplay.For("fan-petitions");
        if (rng.Next(100) > 8) return;
        double ResearchMonths(string id, bool unlocked)
        {
            if (unlocked) return 0;
            if (id == null || !TechTreeData.AllTech.TryGetValue(id, out var tech) ||
                (WorldTechCatalog.PrerequisitesFor(id) ?? Array.Empty<string>()).Any(required => !WorldTechnology.IsAvailable(required)))
                return double.PositiveInfinity;
            int staff = _teamMgr.Teams.Where(team => team.Members.Any(e => e.GetSkillLevel(tech.PrimarySkill) >= tech.PrimarySkillLevel) &&
                (tech.SecondarySkill is not SkillType skill || team.Members.Any(e => e.GetSkillLevel(skill) >= tech.SecondarySkillLevel)))
                .Select(team => team.Members.Count).DefaultIfEmpty().Max();
            return staff == 0 ? double.PositiveInfinity : Math.Max(0, tech.RequiredManMonths - _techMgr.ResearchProgress.GetValueOrDefault(id)) / staff;
        }
        var pairs = (from genre in Enum.GetValues<GameGenre>()
                     where genre is not (GameGenre.MMO or GameGenre.MOBA) ||
                         EraOnline && WorldTechnology.CanUse(PlayerTechCompany, "net_v2")
                     let genreMonths = ResearchMonths(GameInitialUnlocks.GenreResearchId(genre), GameInitialUnlocks.IsGenreUnlocked(genre, WorldTechnology))
                     from theme in Enum.GetValues<GameTheme>()
                     where genre != GameGenre.HOR || theme != GameTheme.Horror
                     let themeMonths = ResearchMonths(GameInitialUnlocks.ThemeResearchId(theme), GameInitialUnlocks.IsThemeUnlocked(theme, WorldTechnology))
                     where genreMonths + themeMonths <= 12
                     select (genre, theme)).ToArray();
        if (pairs.Length == 0) return;
        var pick = pairs[rng.Next(pairs.Length)];
        QueueFanPetition(pick.genre, pick.theme);
    }

    private void QueueFanPetition(GameGenre genre, GameTheme theme)
    {
        if (ActiveFanPetition is { } previous) previous.Petition = PetitionState.Declined;
        var post = PublishSocialPost(SocialPostKind.Petition, null, genre: genre, theme: theme);
        GetNode<StoryEvents>("StoryEvents").TryMarkCampaignEvent($"petition-baseline/{post.Id}");
        foreach (var project in _devMgr.Projects) MarkPetitionProjectPresent(project);
        QueueFanPetitionNotice(post);
    }

    private void QueueFanPetitionNotice(StudioSocialPost post)
    {
        RemoveStudioEvent(FanPetitionEventKey);
        QueueStudioEvent(FanPetitionEventKey, () => post.Petition == PetitionState.Open && post.AcceptsProject(GameMonth),
            Loc.Tr("popup.fan_petition"), Loc.TrF("social.petition", post.Genre.Name(), post.Theme.Name()), DeskTeal,
            new StudioEventOption(Loc.Tr("social.open_post"), () => {
                CloseStudioEventDetail();
                DeferSocialThread(post);
                return false; // Reading the thread leaves the decision open.
            }),
            StudioOption(Loc.Tr("popup.fan_ignore"), () => RespondToPetition(post, PetitionState.Declined)));
    }

    private void BuildFanPetitionRequirements(VBoxContainer content, StudioSocialPost post)
    {
        if (post == null) return;
        var genre = post.Genre;
        var theme = post.Theme;
        var card = WorkspaceUi.Card(content, WorkspaceUi.Soft);
        card.AddChild(WorkspaceUi.Text(Loc.TrF("social.petition_deadline", CalendarYearAt(post.Deadline), post.Deadline % 12 + 1), 14));
        card.AddChild(WorkspaceUi.Text(Loc.Tr("social.petition_terms"), 14));
        var genreStatus = WorkspaceUi.Text("", 15);
        var themeStatus = WorkspaceUi.Text("", 15);
        var summary = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        card.AddChild(genreStatus);
        card.AddChild(themeStatus);
        card.AddChild(summary);
        var open = WorkspaceUi.ActionButton(Loc.Tr("ui.research_btn"), ShowTeamResearchDesk, primary: true);
        open.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        card.AddChild(open);

        string Describe(string label, bool unlocked, string techId)
        {
            if (unlocked) return Loc.TrF("popup.fan_unlocked", label);
            if (techId == null || !TechTreeData.AllTech.TryGetValue(techId, out var tech))
                return Loc.TrF("social.petition_unavailable", label);
            string description = Loc.TrF("popup.fan_locked", label, tech.Name);
            string[] missing = (WorldTechCatalog.PrerequisitesFor(techId) ?? Array.Empty<string>())
                .Where(id => !WorldTechnology.IsAvailable(id))
                .Select(id => TechTreeData.AllTech.TryGetValue(id, out var prerequisite) ? prerequisite.Name : id).ToArray();
            return missing.Length > 0 ? description + "\n" + Loc.TrF("popup.fan_prerequisites", string.Join(" / ", missing)) : description;
        }
        void Refresh()
        {
            bool genreUnlocked = GameInitialUnlocks.IsGenreUnlocked(genre, WorldTechnology);
            bool themeUnlocked = GameInitialUnlocks.IsThemeUnlocked(theme, WorldTechnology);
            genreStatus.Text = Describe(Loc.TrF("popup.fan_genre", genre.Name()), genreUnlocked, GameInitialUnlocks.GenreResearchId(genre));
            themeStatus.Text = Describe(Loc.TrF("popup.fan_theme", theme.Name()), themeUnlocked, GameInitialUnlocks.ThemeResearchId(theme));
            bool ready = genreUnlocked && themeUnlocked;
            summary.Text = ready ? Loc.Tr("popup.fan_all_unlocked") : Loc.Tr("research_portfolio.heading");
            open.Visible = !ready;
        }
        Refresh();
        var timer = new Timer { WaitTime = .3, Autostart = true };
        card.AddChild(timer);
        timer.Timeout += Refresh;
    }

    internal void MarkPetitionProjectPresent(GameProject project)
    {
        if (ActiveFanPetition is { } post && !string.IsNullOrEmpty(project.DesktopId))
            GetNode<StoryEvents>("StoryEvents").TryMarkCampaignEvent($"petition-project/{post.Id}/{project.DesktopId}");
    }

    private bool HasCampaignProjectAfterPetition(GameProject project, StudioSocialPost post)
    {
        var story = GetNode<StoryEvents>("StoryEvents");
        string baseline = $"petition-baseline/{post.Id}";
        return story.HasCampaignEvent(baseline)
            ? !story.HasCampaignEvent($"petition-project/{post.Id}/{project.DesktopId}")
            : GameMonth > post.Month && GameMonth - project.MonthsSpent >= post.Month;
    }

    public void CheckFanPetitionReward(GameProject project)
    {
        if (ActiveFanPetition is not { } post || project.Sales <= 0 ||
            project.PostRelease is not (PostReleaseType.None or PostReleaseType.Sequel) ||
            !HasCampaignProjectAfterPetition(project, post) || project.Genre != post.Genre || project.Theme != post.Theme) return;
        project.Sales = (int)(project.Sales * 1.4f);
        _fanMgr.ChangeFans(diehard: (int)(_fanMgr.DiehardFans * 0.2f));
        post.Petition = PetitionState.Fulfilled;
        post.Replies.Add(new(SocialReplyKind.FulfillPetition, GameMonth, SocialDay, project.Name));
        _socialRevision++;
        RemoveStudioEvent(FanPetitionEventKey);
        ShowToast(Loc.Tr("popup.fan_done"), Loc.Tr("popup.fan_done_msg"), new Color(0.3f, 0.7f, 1f));
    }

    private bool RespondToPetition(StudioSocialPost post, PetitionState choice)
    {
        if (_gameOver || post != ActiveFanPetition || post.Petition != PetitionState.Open ||
            choice is not (PetitionState.Backed or PetitionState.Declined)) return false;
        post.Petition = choice;
        post.Replies.Add(new(choice == PetitionState.Backed ? SocialReplyKind.BackPetition : SocialReplyKind.DeclinePetition,
            GameMonth, SocialDay));
        _socialRevision++;
        RemoveStudioEvent(FanPetitionEventKey);
        return true;
    }
}
