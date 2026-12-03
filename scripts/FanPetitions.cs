using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private const string FanPetitionEventKey = "fan-petition";

    private void TryFanPetition()
    {
        if (_fanMgr.DiehardFans < 30 || ActiveFanPetition != null) return;
        var rng = Random.Shared;
        if (rng.Next(100) > 8) return;

        var genres = Enum.GetValues<GameGenre>().Where(genre => GameInitialUnlocks.IsGenreUnlocked(genre, _techMgr) ||
            GameInitialUnlocks.GenreResearchId(genre) != null).ToArray();
        var genre = genres[rng.Next(genres.Length)];
        var themes = Enum.GetValues<GameTheme>().Where(theme => (genre != GameGenre.HOR || theme != GameTheme.Horror) &&
            (GameInitialUnlocks.IsThemeUnlocked(theme, _techMgr) || GameInitialUnlocks.ThemeResearchId(theme) != null)).ToArray();
        QueueFanPetition(genre, themes[rng.Next(themes.Length)]);
    }

    private void QueueFanPetition(GameGenre genre, GameTheme theme)
    {
        if (ActiveFanPetition is { } previous) previous.Petition = PetitionState.Declined;
        var post = PublishSocialPost(SocialPostKind.Petition, null, genre: genre, theme: theme);
        QueueFanPetitionNotice(post);
    }

    private void QueueFanPetitionNotice(StudioSocialPost post)
    {
        RemoveStudioEvent(FanPetitionEventKey);
        QueueStudioEvent(FanPetitionEventKey, () => post.Petition == PetitionState.Open && post.AcceptsProject(GameMonth),
            Loc.Tr("popup.fan_petition"), Loc.Tr("popup.fan_petition_msg"), DeskTeal,
            StudioOption(Loc.Tr("social.open_post"), () => DeferSocialThread(post)),
            StudioOption(Loc.Tr("popup.fan_ignore"), () => RespondToPetition(post, PetitionState.Declined)));
    }

    private void BuildFanPetitionRequirements(VBoxContainer content, StudioSocialPost post)
    {
        if (post == null) return;
        var genre = post.Genre;
        var theme = post.Theme;
        var card = WorkspaceUi.Card(content, WorkspaceUi.Soft);
        var genreStatus = WorkspaceUi.Text("", 15);
        var themeStatus = WorkspaceUi.Text("", 15);
        var summary = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        card.AddChild(genreStatus);
        card.AddChild(themeStatus);
        card.AddChild(summary);
        var open = WorkspaceUi.ActionButton(Loc.Tr("popup.fan_open_research"), () => OpenAiResearchDesk(true), primary: true);
        open.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        card.AddChild(open);

        string Describe(string label, bool unlocked, string techId)
        {
            if (unlocked) return Loc.TrF("popup.fan_unlocked", label);
            if (techId == null || !TechTreeData.AllTech.TryGetValue(techId, out var tech))
                return Loc.TrF("social.petition_unavailable", label);
            string description = Loc.TrF("popup.fan_locked", label, tech.Name);
            string[] missing = (tech.Prerequisite ?? "").Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Where(id => !_techMgr.IsResearched(id))
                .Select(id => TechTreeData.AllTech.TryGetValue(id, out var prerequisite) ? prerequisite.Name : id).ToArray();
            return missing.Length > 0 ? description + "\n" + Loc.TrF("popup.fan_prerequisites", string.Join(" / ", missing)) : description;
        }
        void Refresh()
        {
            bool genreUnlocked = GameInitialUnlocks.IsGenreUnlocked(genre, _techMgr);
            bool themeUnlocked = GameInitialUnlocks.IsThemeUnlocked(theme, _techMgr);
            genreStatus.Text = Describe(Loc.TrF("popup.fan_genre", genre.Name()), genreUnlocked, GameInitialUnlocks.GenreResearchId(genre));
            themeStatus.Text = Describe(Loc.TrF("popup.fan_theme", theme.Name()), themeUnlocked, GameInitialUnlocks.ThemeResearchId(theme));
            bool ready = genreUnlocked && themeUnlocked;
            summary.Text = Loc.Tr(ready ? "popup.fan_all_unlocked" : "popup.fan_research_path");
            open.Visible = !ready;
        }
        Refresh();
        var timer = new Timer { WaitTime = .3, Autostart = true };
        card.AddChild(timer);
        timer.Timeout += Refresh;
    }

    public void CheckFanPetitionReward(GameProject project)
    {
        if (ActiveFanPetition is not { } post || project.Genre != post.Genre || project.Theme != post.Theme) return;
        project.Sales = (int)(project.Sales * 1.4f);
        _fanMgr.ChangeFans(diehard: (int)(_fanMgr.DiehardFans * 0.2f));
        post.Petition = PetitionState.Fulfilled;
        post.Replies.Add(new(SocialReplyKind.FulfillPetition, GameMonth, SocialDay, project.Name));
        _socialRevision++;
        RemoveStudioEvent(FanPetitionEventKey);
        ShowPopup(Loc.Tr("popup.fan_done"), Loc.Tr("popup.fan_done_msg"), new Color(0.3f, 0.7f, 1f));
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
