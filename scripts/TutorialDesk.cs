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
        "contracts", "research", "engine", "business", "software", "server", "companies", "competition", "social", "exchange", "listing", "lottery", "office", "records", "legacy", "career", "clock" };
    private static readonly string[] FollowupGuideTopics = { "contracts", "legacy", "research", "software" };

    internal void AddWindowGuide(VBoxContainer host, string topic)
    {
        RegisterPageTutorial(host, topic, Loc.Tr($"tut.window.{topic}.title"), Loc.Tr($"tut.window.{topic}.body"));
    }

    private string NextWindowGuide() => GlobalSettings.WindowGuidesEnabled && _tutorialMgr.PageGuidesEnabled &&
        _devMgr.CompletedProjects.Any(IsTutorialGameRelease)
        ? FollowupGuideTopics.FirstOrDefault(topic => !_tutorialMgr.SeenPages.Contains(topic)) : null;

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
                case "legacy": ShowTalentTree(); break;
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
    private static bool IsTutorialGameRelease(GameProject project) => project.IsReleased && GameDevManager.UsesFullProduction(project);

    private GameProject FindTutorialProject() => _devMgr.Projects.Where(project => !project.IsReleased && GameDevManager.UsesFullProduction(project))
        .OrderBy(PhaseOrder).FirstOrDefault();

    private void RenderTutorialChapter(VBoxContainer rows)
    {
        var chapter = _tutorialMgr.Current;
        var key = TutorialManager.KeyFor(chapter);
        rows.AddChild(StudioInboxText(_tutorialMgr.ChapterHeading, 18, DeskTeal));
        rows.AddChild(StudioInboxText(Loc.Tr($"tut.{key}.nudge"), 15, DeskInk));
        if (chapter is Chapter.Develop or Chapter.Release && FindTutorialProject() is { } project)
            rows.AddChild(StudioInboxText(project.Name, 13, DeskSlate));

        if (chapter == Chapter.Team) AddPayBadge(rows, Loc.Tr("recruit.pay_example"), false);
        var actions = new HFlowContainer();
        actions.AddThemeConstantOverride("h_separation", 8);
        actions.AddThemeConstantOverride("v_separation", 6);
        rows.AddChild(actions);
        AddGuideButton(actions, "TutorialPrimary", $"tut.{key}.action", () => PerformTutorialAction(chapter), primary: true);
        if (chapter == Chapter.Resources)
            AddGuideButton(actions, "ContinueTutorialResources", "tut.understood", () => _tutorialMgr.FinishIntroStep(chapter));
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
            case Chapter.Resources:
            case Chapter.Speed:
            case Chapter.Pause:
                break; // Closing the guide returns to the highlighted desk control.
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
            Disabled = !GlobalSettings.WindowGuidesEnabled,
            ButtonPressed = GlobalSettings.WindowGuidesEnabled && _tutorialMgr.PageGuidesEnabled, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new(0, 34) };
        if (tips.Disabled) tips.TooltipText = Loc.Tr("set.page_guides_disabled_hint");
        Theme.StyleToggle(tips);
        tips.Toggled += enabled => { _tutorialMgr.PageGuidesEnabled = enabled; };
        rows.AddChild(tips);
        var topics = TutorialManager.Walkthrough.Select(TutorialManager.KeyFor).Append("staff").Append("skills").Append("trust").Append("more")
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
                Alignment = HorizontalAlignment.Left, AutowrapMode = TextServer.AutowrapMode.WordSmart, ToggleMode = true };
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
        if (parent is VBoxContainer) button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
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

internal partial class TaskGuideButton : Button
{
    public override Control _MakeCustomTooltip(string text)
    {
        var tip = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        float width = Mathf.Min(280, GetViewportRect().Size.X - 32);
        tip.CustomMinimumSize = new(Mathf.Clamp(Mathf.Ceil(GetThemeDefaultFont().GetStringSize(text).X), 1, width), 0);
        return tip;
    }
}
