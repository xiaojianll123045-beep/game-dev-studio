using Godot;
using System;
using System.Linq;
using Chapter = TutorialManager.Chapter;

public partial class GameManager
{
    private TutorialResourceTile _inspirationTile;
    private TutorialResourceTile[] _resourceTiles;
    private Button _deskTaskGuide;
    private bool _browseTutorial;
    private static readonly string[] WindowGuideTopics = { "planning", "production", "release", "ledger", "teams", "recruit",
        "contracts", "research", "engine", "business", "software", "server", "companies", "competition", "exchange", "listing", "lottery", "office", "records" };
    private static readonly string[] FollowupGuideTopics = { "contracts", "research", "software" };

    internal void AddWindowGuide(VBoxContainer host, string topic)
    {
        if (!GlobalSettings.WindowGuidesEnabled || !GlobalSettings.SeenWindowGuides.Add(topic)) return;
        GlobalSettings.Save();

        var body = WorkspaceUi.Card(host, WorkspaceUi.Soft, rail: DeskTeal);
        var card = (Control)body.GetParent();
        card.Name = "WindowGuide";
        card.SetMeta("guide_topic", topic);
        host.MoveChild(card, 0);

        var heading = new HBoxContainer();
        body.AddChild(heading);
        var title = WorkspaceUi.Text(Loc.Tr($"tut.window.{topic}.title"), 16, DeskTeal);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        title.VerticalAlignment = VerticalAlignment.Center;
        heading.AddChild(title);
        var dismiss = WorkspaceUi.ActionButton("×", () => { card.Hide(); card.QueueFree(); });
        dismiss.Name = "DismissWindowGuide";
        dismiss.TooltipText = Loc.Tr("tut.window.dismiss");
        heading.AddChild(dismiss);
        body.AddChild(WorkspaceUi.Text(Loc.Tr($"tut.window.{topic}.body"), 14));

        card.Modulate = new Color(1, 1, 1, 0);
        card.CreateTween().TweenProperty(card, "modulate:a", 1f, .16);
    }

    private string NextWindowGuide() => GlobalSettings.WindowGuidesEnabled &&
        _devMgr.CompletedProjects.Any(IsTutorialGameRelease)
        ? FollowupGuideTopics.FirstOrDefault(topic => !GlobalSettings.SeenWindowGuides.Contains(topic)) : null;

    private void RenderFollowupGuide(VBoxContainer parent, string topic)
    {
        if (topic == null) return;
        var card = WorkspaceUi.Card(parent, WorkspaceUi.Soft, rail: DeskTeal);
        WorkspaceUi.Heading(card, Loc.Tr("tut.window.next"), Loc.Tr($"tut.window.{topic}.title"));
        string hint = topic == "software" && !HasStudioPack("software") ? "tut.window.software.locked" : $"tut.window.{topic}.next";
        card.AddChild(WorkspaceUi.Text(Loc.Tr(hint), 14));
        var open = WorkspaceUi.ActionButton(Loc.Tr("tut.window.open"), () => {
            CloseManagementPanel(_studioTaskWindow);
            switch (topic)
            {
                case "contracts": ShowContractsPanel(); break;
                case "research": ShowAiResearchDesk(); break;
                case "software": ShowSoftwareDesk(); break;
            }
        });
        open.Name = "OpenFollowupGuide";
        open.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        card.AddChild(open);
    }

    internal Chapter ReadTutorialBusinessChapter()
    {
        if (_devMgr.CompletedProjects.Any(IsTutorialGameRelease)) return Chapter.Finance;
        var project = FindTutorialProject();
        if (project == null) return Chapter.Plan;
        if (project.Phase == DevPhase.Planning) return Chapter.Team;
        if (GameDevManager.NeedsPlaytestReview(project) || GameDevManager.IsReleaseCandidate(project) ||
            project.Phase is DevPhase.Polishing or DevPhase.Marketing) return Chapter.Release;
        return Chapter.Develop;
    }

    // Expansions and software launches do not replace the first in-house game in the walkthrough.
    private static bool IsTutorialGameRelease(GameProject project) => project.IsReleased && project.PostRelease == PostReleaseType.None;

    private GameProject FindTutorialProject() => _devMgr.Projects.Where(project => !project.IsReleased && project.PostRelease == PostReleaseType.None)
        .OrderBy(PhaseOrder).FirstOrDefault();

    private void RenderTutorialChapter(VBoxContainer rows)
    {
        var chapter = _tutorialMgr.Current;
        var key = TutorialManager.ChapterKeys[(int)chapter];
        rows.AddChild(StudioInboxText(Loc.TrF("tut.chapter", (int)chapter + 1, TutorialManager.ChapterKeys.Length,
            Loc.Tr($"tut.{key}.title")), 18, DeskTeal));
        rows.AddChild(StudioInboxText(Loc.Tr($"tut.{key}.nudge"), 15, DeskInk));
        if (chapter is Chapter.Develop or Chapter.Release && FindTutorialProject() is { } project)
            rows.AddChild(StudioInboxText(project.Name, 13, DeskSlate));

        var actions = new HFlowContainer();
        actions.AddThemeConstantOverride("h_separation", 8);
        actions.AddThemeConstantOverride("v_separation", 6);
        rows.AddChild(actions);
        AddGuideButton(actions, "TutorialPrimary", $"tut.{key}.action", () => PerformTutorialAction(chapter), primary: true);
        if (chapter == Chapter.Resources)
            AddGuideButton(actions, "ContinueTutorialResources", "tut.understood", _tutorialMgr.FinishResources);
        if (chapter == Chapter.Finance)
            AddGuideButton(actions, "FinishTutorial", "tut.finish", _tutorialMgr.CompleteTutorial);
        AddGuideButton(actions, "TutorialReference", "tut.reference", () => SwitchTutorialView(true));
        AddGuideButton(actions, "SkipTutorial", "tut.skip", _tutorialMgr.SkipAll);
    }

    private void PerformTutorialAction(Chapter chapter)
    {
        var project = FindTutorialProject();
        if (IsInstanceValid(_studioTaskWindow)) CloseManagementPanel(_studioTaskWindow);
        switch (chapter)
        {
            case Chapter.Plan:
                OpenDeskProjectWizard();
                break;
            case Chapter.Finance:
                ShowFinancePanel();
                break;
            default:
                if (project == null) return;
                _openDevPopup?.Close();
                _openDevPopup = new GameDevPopup(this);
                if (project.Phase == DevPhase.Planning) _openDevPopup.ShowAssignTeam(project);
                else _openDevPopup.ShowProjectStatus(project);
                break;
        }
    }

    private void RenderTutorialReference(VBoxContainer rows)
    {
        var links = new HFlowContainer();
        rows.AddChild(links);
        AddGuideButton(links, "BackToTaskGuide", "tut.back", () => SwitchTutorialView(false));
        if (!_tutorialMgr.Active)
            AddGuideButton(links, "RestartTutorial", "tut.restart", () => {
                CloseManagementPanel(_studioTaskWindow);
                StartSpotlight(reset: true);
            });
        else AddGuideButton(links, "SkipTutorial", "tut.skip", _tutorialMgr.SkipAll);
        var tips = new CheckBox { Name = "EnableWindowGuides", Text = Loc.Tr("tut.window.enable"),
            ButtonPressed = GlobalSettings.WindowGuidesEnabled, CustomMinimumSize = new(0, 34) };
        Theme.StyleToggle(tips);
        tips.Toggled += enabled => { GlobalSettings.WindowGuidesEnabled = enabled; GlobalSettings.Save(); };
        rows.AddChild(tips);
        var topics = TutorialManager.ChapterKeys.Append("staff").Append("more")
            .Concat(WindowGuideTopics.Select(topic => "window." + topic));
        foreach (string key in topics)
        {
            var card = new PanelContainer();
            card.AddThemeStyleboxOverride("panel", BusinessSurface(new Color("eeeae0"), 8, 8, 6));
            var details = new VBoxContainer();
            details.AddThemeConstantOverride("separation", 4);
            card.AddChild(details);
            string title = Loc.Tr($"tut.{key}.title");
            var body = StudioInboxText(Loc.Tr($"tut.{key}.body"), 14, DeskInk);
            body.Hide();
            var topic = new Button { Name = $"GuideTopic_{key}", Text = "▸  " + title,
                Alignment = HorizontalAlignment.Left, ToggleMode = true };
            BusinessButtonColors(topic, new Color("e3eae0"), DeskInk);
            topic.Toggled += expanded => {
                topic.Text = (expanded ? "▾  " : "▸  ") + title;
                body.Visible = expanded;
            };
            details.AddChild(topic);
            details.AddChild(body);
            rows.AddChild(card);
        }
    }

    private void SwitchTutorialView(bool reference)
    {
        _browseTutorial = reference;
        RenderStudioTasks();
    }

    private static void AddGuideButton(Container parent, string name, string key, Action action, bool primary = false)
    {
        var button = Theme.CreateButton(Loc.Tr(key), action);
        button.Name = name;
        BusinessButtonColors(button, primary ? DeskTeal : new Color("e3eae0"), primary ? DeskPaper : DeskInk);
        parent.AddChild(button);
    }
}

internal partial class TutorialResourceTile : Panel
{
    internal string Explanation { get; set; }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;
        MouseDefaultCursorShape = CursorShape.Help;
        MouseEntered += () => Restyle(true);
        MouseExited += () => Restyle(false);
        Restyle(false);
    }

    private void Restyle(bool hovered)
    {
        var outline = new StyleBoxFlat { BgColor = hovered ? new Color("29464f") : Colors.Transparent };
        outline.SetCornerRadiusAll(5);
        AddThemeStyleboxOverride("panel", outline);
    }
}
