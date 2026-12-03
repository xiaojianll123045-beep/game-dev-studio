using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class UISystemEx
{
    private DragPanel _achievementWindow;
    private static readonly Color AchievementGold = new("9b5b19"), AchievementPurple = new("69548a");

    public void ShowAchievementGallery()
    {
        if (IsInstanceValid(_achievementWindow) && !_achievementWindow.IsQueuedForDeletion())
        {
            _gm.RaiseManagementPanel(_achievementWindow);
            return;
        }
        var manager = Services.AchievementManager;
        var window = _gm.MakeWorkspaceWindow(Loc.Tr("workui.ach.title"), new(880, 570), new(460, 355));
        _gm.RegisterLesson(window, "achievements", "page.achievements");
        _achievementWindow = window;
        window.TreeExiting += () => { if (_achievementWindow == window) _achievementWindow = null; };
        var body = WorkspaceUi.Body(window);
        var overview = WorkspaceUi.Card(body, WorkspaceUi.Soft);
        var completion = WorkspaceUi.Text("", 22);
        overview.AddChild(completion);
        var progress = WorkspaceUi.Progress(0);
        overview.AddChild(progress);

        var filters = new HBoxContainer();
        filters.AddThemeConstantOverride("separation", 8);
        body.AddChild(filters);
        var search = new LineEdit { Name = "AchievementSearch", PlaceholderText = Loc.Tr("workui.ach.search"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClearButtonEnabled = true };
        GameManager.StyleBusinessInput(search);
        filters.AddChild(search);
        var categories = manager.AllAchievements.Select(achievement => achievement.Category).Distinct().ToArray();
        var category = new OptionButton { Name = "AchievementCategory", FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        GameManager.StyleBusinessPicker(category);
        category.CustomMinimumSize = new(145, category.CustomMinimumSize.Y);
        category.AddItem(Loc.Tr("workui.ach.categories"));
        foreach (string item in categories) category.AddItem(item);
        filters.AddChild(category);

        var states = WorkspaceUi.Actions();
        body.AddChild(states);
        var labels = new[] { "workui.ach.all", "workui.ach.earned", "workui.ach.locked" };
        int state = 0;
        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        body.AddChild(scroll);
        var results = WorkspaceUi.Stack(8);
        scroll.AddChild(results);
        var caption = WorkspaceUi.Text("", 12, WorkspaceUi.Muted);
        results.AddChild(caption);
        var grid = new GridContainer { Name = "AchievementCards" };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 10);
        results.AddChild(grid);
        void Reflow() => grid.Columns = scroll.Size.X >= 660 ? 2 : 1;
        scroll.Resized += Reflow;
        Reflow();

        var unlocked = new HashSet<string>();
        void Render(bool keepScroll = false)
        {
            int offset = keepScroll ? scroll.ScrollVertical : 0;
            unlocked.Clear();
            unlocked.UnionWith(manager.Unlocked);
            int total = manager.AllAchievements.Count;
            int earned = manager.AllAchievements.Count(achievement => unlocked.Contains(achievement.Id));
            completion.Text = Loc.TrF("workui.ach.progress", earned, total);
            progress.Value = total == 0 ? 0 : 100.0 * earned / total;
            for (int i = 0; i < labels.Length; i++) WorkspaceUi.ButtonStyle(states.GetChild<Button>(i), primary: i == state);
            WorkspaceUi.Clear(grid);
            string query = search.Text.Trim();
            int matching = 0;
            foreach (var achievement in manager.AllAchievements.OrderByDescending(achievement => unlocked.Contains(achievement.Id)))
            {
                bool isEarned = unlocked.Contains(achievement.Id);
                if (state == 1 && !isEarned || state == 2 && isEarned) continue;
                if (category.Selected > 0 && achievement.Category != categories[category.Selected - 1]) continue;
                bool secret = !isEarned && achievement.Rarity >= 2 && achievement.Id != "talent_zero";
                string title = secret ? Loc.Tr("workui.ach.secret") : achievement.Name;
                string description = secret ? Loc.Tr("workui.ach.secret_hint") : achievement.Desc ?? "";
                if (query.Length > 0 && !title.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !description.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                AddAchievementCard(grid, achievement, title, description, isEarned);
                matching++;
            }
            caption.Text = matching == 0 ? Loc.Tr("workui.ach.empty") : Loc.TrF("workui.ach.results", matching);
            scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, offset);
        }

        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            states.AddChild(WorkspaceUi.ActionButton(Loc.Tr(labels[i]), () => { state = index; Render(); }));
        }
        search.TextChanged += _ => Render();
        category.ItemSelected += _ => Render();
        Render();
        var timer = new Timer { WaitTime = .4, Autostart = true };
        timer.Timeout += () => { if (!unlocked.SetEquals(manager.Unlocked)) Render(keepScroll: true); };
        window.AddChild(timer);
    }

    private static void AddAchievementCard(Container grid, Achievement achievement, string title, string description, bool earned)
    {
        Color accent = !earned ? WorkspaceUi.Muted : achievement.Rarity switch
        {
            3 => AchievementGold,
            1 => AchievementPurple,
            _ => WorkspaceUi.Accent
        };
        var card = WorkspaceUi.Card(grid, fill: earned ? WorkspaceUi.Paper : new Color("eeeee6"), rail: accent);
        card.AddChild(WorkspaceUi.Text($"{achievement.Category}   ·   {Loc.Tr(earned ? "workui.ach.earned" : "workui.ach.locked")}", 12, accent));
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        card.AddChild(row);
        string directory = VictoryManager.IsFranchiseEnding(achievement.Id) ? GameManager.FranchiseSlot :
            Array.IndexOf(AchievementManager.FoundryAchievementIds, achievement.Id) >= 0 ? GameManager.FoundrySlot : null;
        if (directory != null)
        {
            string resource = $"res://assets/icons/{directory}/{achievement.Id}{(earned ? "" : "_locked")}.png";
            if (ResourceLoader.Exists(resource))
            {
                row.AddChild(new TextureRect { Texture = GD.Load<Texture2D>(resource), CustomMinimumSize = new(46, 46),
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered });
            }
        }
        var copy = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddChild(copy);
        copy.AddChild(WorkspaceUi.Text(title, 17));
        copy.AddChild(WorkspaceUi.Text(description, 13, WorkspaceUi.Muted));
    }
}
