using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private const string FanPetitionEventKey = "fan-petition";
    private GameGenre? _petitionGenre;
    private GameTheme? _petitionTheme;
    private int _petitionExpireMonth;

    private void TryFanPetition()
    {
        if (_fanMgr.DiehardFans < 30 || (_petitionGenre.HasValue && GameMonth <= _petitionExpireMonth)) return;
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
        RemoveStudioEvent(FanPetitionEventKey);
        _petitionGenre = genre;
        _petitionTheme = theme;
        _petitionExpireMonth = GameMonth + 12;
        QueueStudioEvent(FanPetitionEventKey, () => _petitionGenre.HasValue && GameMonth <= _petitionExpireMonth,
            Loc.Tr("popup.fan_petition"), Loc.Tr("popup.fan_petition_msg"), DeskTeal,
            StudioOption(Loc.Tr("popup.fan_try"), null), StudioOption(Loc.Tr("popup.fan_ignore"), ClearFanPetition));
    }

    private void BuildFanPetitionRequirements(VBoxContainer content)
    {
        if (_petitionGenre is not { } genre || _petitionTheme is not { } theme) return;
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
            var tech = TechTreeData.AllTech[techId];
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
        if (project.Genre != _petitionGenre || project.Theme != _petitionTheme || GameMonth > _petitionExpireMonth) return;
        project.Sales = (int)(project.Sales * 1.4f);
        _fanMgr.ChangeFans(diehard: (int)(_fanMgr.DiehardFans * 0.2f));
        ClearFanPetition();
        ShowPopup(Loc.Tr("popup.fan_done"), Loc.Tr("popup.fan_done_msg"), new Color(0.3f, 0.7f, 1f));
    }

    private void ClearFanPetition()
    {
        _petitionGenre = null;
        _petitionTheme = null;
        RemoveStudioEvent(FanPetitionEventKey);
    }
}
