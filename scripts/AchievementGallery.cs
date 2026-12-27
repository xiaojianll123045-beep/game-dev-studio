using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class UISystemEx
{
    private DragPanel _achievementWindow;
    private static readonly Color AchievementGold = new("9b5b19");

    // Integration contract: AchievementManager supplies only the account-level
    // HashSet<string> Unlocked. V2.3.1 metadata comes exclusively from the new catalog.
    public void ShowAchievementGallery()
    {
        if (IsInstanceValid(_achievementWindow) && !_achievementWindow.IsQueuedForDeletion())
        {
            _gm.RaiseManagementPanel(_achievementWindow);
            return;
        }
        var manager = Services.AchievementManager;
        if (manager == null) return;
        var definitions = AchievementV231Catalog.All.Append(IronmanCareerAward.Definition).ToArray();
        var categories = AchievementV231Catalog.Categories;
        var window = _gm.MakeWorkspaceWindow(Loc.Tr("workui.ach.title"), new(880, 650), new(460, 420));
        _gm.RegisterLesson(window, "achievements", "page.achievements");
        _achievementWindow = window;
        window.TreeExiting += () => { if (_achievementWindow == window) _achievementWindow = null; };
        var body = WorkspaceUi.Body(window);
        var overview = WorkspaceUi.Card(body, WorkspaceUi.Soft);
        var completion = WorkspaceUi.Text("", 22);
        overview.AddChild(completion);
        var openingRestriction = WorkspaceUi.Text("", 14, WorkspaceUi.Muted);
        openingRestriction.Name = "OpeningAchievementRestriction";
        overview.AddChild(openingRestriction);
        var progress = WorkspaceUi.Progress(0);
        overview.AddChild(progress);

        var filters = new HBoxContainer();
        filters.AddThemeConstantOverride("separation", 8);
        body.AddChild(filters);
        var search = new LineEdit { Name = "AchievementSearch", PlaceholderText = Loc.Tr("workui.ach.search"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClearButtonEnabled = true };
        GameManager.StyleBusinessInput(search);
        filters.AddChild(search);
        var category = new OptionButton { Name = "AchievementCategory", FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        GameManager.StyleBusinessPicker(category);
        category.CustomMinimumSize = new(190, category.CustomMinimumSize.Y);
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

        int displayedLanguage = -1;
        void RefreshCategories()
        {
            int selected = category.Selected;
            category.Clear();
            category.AddItem(Loc.Tr("workui.ach.categories"));
            foreach (var item in categories)
            {
                category.AddItem(item.DisplayName);
                category.SetItemMetadata(category.ItemCount - 1, (int)item.Category);
            }
            category.Selected = selected >= 0 && selected <= categories.Count ? selected : 0;
            displayedLanguage = Loc.CurrentLang;
        }

        var unlocked = new HashSet<string>(StringComparer.Ordinal);
        void Render(bool keepScroll = false)
        {
            int offset = keepScroll ? scroll.ScrollVertical : 0;
            if (displayedLanguage != Loc.CurrentLang) RefreshCategories();
            unlocked.Clear();
            unlocked.UnionWith(manager.Unlocked);
            int total = definitions.Length;
            int earned = definitions.Count(achievement => unlocked.Contains(achievement.Id));
            completion.Text = Loc.TrF("workui.ach.progress", earned, total);
            openingRestriction.Visible = !_gm.OpeningAchievementsAllowed;
            if (openingRestriction.Visible) openingRestriction.Text = Loc.Tr("opening.achievements_disabled");
            progress.Value = total == 0 ? 0 : 100.0 * earned / total;
            for (int i = 0; i < labels.Length; i++)
                states.GetChild<Button>(i).Text = Loc.Tr(labels[i]);
            for (int i = 0; i < labels.Length; i++) WorkspaceUi.ButtonStyle(states.GetChild<Button>(i), primary: i == state);
            WorkspaceUi.Clear(grid);
            string query = search.Text.Trim();
            int matching = 0;
            foreach (var achievement in definitions.OrderByDescending(achievement => unlocked.Contains(achievement.Id))
                         .ThenBy(achievement => achievement.BitIndex))
            {
                bool isEarned = unlocked.Contains(achievement.Id);
                if (state == 1 && !isEarned || state == 2 && isEarned) continue;
                if (category.Selected > 0 && (int)achievement.Category != category.GetItemMetadata(category.Selected).AsInt32()) continue;
                bool secret = !isEarned && achievement.IsHidden;
                string title = secret ? Loc.Tr("workui.ach.secret") : achievement.Title;
                string description = secret ? Loc.Tr("workui.ach.secret_hint") : achievement.Description;
                if (query.Length > 0 && !title.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !description.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                var categoryDefinition = categories[(int)achievement.Category];
                AddAchievementCard(grid, achievement, categoryDefinition, title, description, isEarned);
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
        RefreshCategories();
        Render();
        var timer = new Timer { WaitTime = .4, Autostart = true };
        timer.Timeout += () =>
        {
            if (displayedLanguage != Loc.CurrentLang || !unlocked.SetEquals(manager.Unlocked)) Render(keepScroll: true);
        };
        window.AddChild(timer);
    }

    private static void AddAchievementCard(Container grid, AchievementV231Definition achievement,
        AchievementV231CategoryDefinition category, string title, string description, bool earned)
    {
        Color accent = earned ? AchievementGold : WorkspaceUi.Muted;
        var card = WorkspaceUi.Card(grid, fill: earned ? WorkspaceUi.Paper : new Color("eeeee6"), rail: accent);
        card.AddChild(WorkspaceUi.Text(
            $"{category.DisplayName}   ·   {Loc.Tr(earned ? "workui.ach.earned" : "workui.ach.locked")}", 12, accent));
        card.AddChild(WorkspaceUi.Text(title, 17));
        if (!string.IsNullOrEmpty(description)) card.AddChild(WorkspaceUi.Text(description, 13, WorkspaceUi.Muted));
        if ((earned || !achievement.IsHidden) && !string.IsNullOrEmpty(achievement.Lore))
            card.AddChild(WorkspaceUi.Text($"\"{achievement.Lore}\"", 12, WorkspaceUi.Muted));
        card.TooltipText = achievement.Id;
    }
}
