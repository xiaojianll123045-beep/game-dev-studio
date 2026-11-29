using Godot;
using System.Linq;

public partial class GameManager
{
    private void ShowDevCenterPanel()
    {
        var window = MakeWorkspaceWindow(Loc.Tr("workui.dev.title"), new(890, 570), new(440, 300));
        var scroll = AddScroll(window);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var content = WorkspaceUi.Stack(12);
        scroll.AddChild(content);

        var overview = WorkspaceUi.Card(content, DeskInk);
        var counts = WorkspaceUi.Text("", 13, DeskMint);
        var headline = WorkspaceUi.Text(Loc.Tr("workui.dev.headline"), 23, DeskPaper);
        overview.AddChild(counts);
        overview.AddChild(headline);
        var toolbar = WorkspaceUi.Actions();
        var newProject = WorkspaceUi.ActionButton(Loc.Tr("proj.new_project"), OpenDeskProjectWizard);
        BusinessButtonColors(newProject, DeskMint, DeskInk);
        toolbar.AddChild(newProject);
        var projects = WorkspaceUi.ActionButton(Loc.Tr("ui.project"), ShowProjectPanel);
        BusinessButtonColors(projects, DeskSlate, DeskPaper);
        toolbar.AddChild(projects);
        overview.AddChild(toolbar);

        var columns = new BoxContainer { Name = "DevelopmentColumns" };
        columns.AddThemeConstantOverride("separation", 12);
        content.AddChild(columns);
        var production = WorkspaceUi.Stack();
        production.SizeFlagsStretchRatio = 2;
        columns.AddChild(production);
        var tools = WorkspaceUi.Stack();
        columns.AddChild(tools);
        void Reflow() => columns.Vertical = scroll.Size.X < 710;
        scroll.Resized += Reflow;
        Reflow();

        WorkspaceUi.Heading(production, Loc.Tr("workui.dev.active"));
        var pipeline = WorkspaceUi.Stack();
        production.AddChild(pipeline);
        WorkspaceUi.Heading(tools, Loc.Tr("workui.dev.tools"));
        AddDevelopmentTool(tools, Loc.Tr("dev.engine_manage"), Loc.Tr("workui.dev.engine_hint"), () =>
        {
            _openPopup?.Close();
            _openPopup = new DevMenu(this);
            _openPopup.ShowEnginePage();
        });
        AddDevelopmentTool(tools, AiResearchLabel, Loc.Tr("workui.dev.ai_hint"), ShowAiResearchDesk);
        AddDevelopmentTool(tools, Loc.Tr("workui.dev.software"), Loc.Tr("workui.dev.software_hint"), ShowSoftwareDesk);

        string lastSnapshot = null;
        void RefreshPipeline()
        {
            var active = _devMgr.Projects.Where(project => !project.IsReleased).OrderBy(PhaseOrder).ToArray();
            var published = _devMgr.CompletedProjects;
            var recent = published.TakeLast(3).Reverse().ToArray();
            string snapshot = string.Join("\n", active.Select(project =>
                $"{project.Name}|{project.Phase}|{project.DevProgress:F4}|{project.BugCount}|{GameDevManager.NeedsPlaytestReview(project)}")) +
                "\n" + published.Count + "\n" + string.Join("\n", recent.Select(project => $"{project.Name}|{project.Sales}|{project.FinalScore}"));
            if (snapshot == lastSnapshot || (lastSnapshot != null && WorkspaceUi.HasPendingButtonPress(pipeline))) return;
            lastSnapshot = snapshot;
            int offset = scroll.ScrollVertical;
            counts.Text = Loc.TrF("workui.dev.counts", active.Length, published.Count);
            WorkspaceUi.Clear(pipeline);
            if (active.Length == 0)
            {
                var empty = WorkspaceUi.Card(pipeline);
                empty.AddChild(WorkspaceUi.Text(Loc.Tr("dev.no_active"), 16));
                empty.AddChild(WorkspaceUi.Text(Loc.Tr("workui.dev.empty"), 13, WorkspaceUi.Muted));
            }
            foreach (var project in active)
            {
                var card = WorkspaceUi.Card(pipeline, rail: DeskTeal);
                card.AddChild(WorkspaceUi.Text(project.Phase.Name(), 13, DeskTeal));
                card.AddChild(WorkspaceUi.Text(project.Name, 18));
                card.AddChild(WorkspaceUi.Text($"{project.Genre.Name()} × {project.Theme.Name()}   ·   {project.Platform.Name()}", 13, DeskSlate));
                if (project.Phase == DevPhase.Developing)
                {
                    card.AddChild(WorkspaceUi.Text(Loc.TrF("workui.project.progress", project.DevProgress * 100), 13));
                    card.AddChild(WorkspaceUi.Progress(project.DevProgress));
                }
                string actionLabel = project.Phase == DevPhase.Planning ? "assign" :
                    GameDevManager.NeedsPlaytestReview(project) ? "review" : GameDevManager.IsReleaseCandidate(project) ? "release" : "inspect";
                var open = WorkspaceUi.ActionButton(DeskText(actionLabel), () => OpenProjectWorkspace(project), primary: true);
                open.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
                card.AddChild(open);
            }
            if (recent.Length > 0) WorkspaceUi.Heading(pipeline, Loc.Tr("workui.dev.recent"));
            foreach (var project in recent)
            {
                var card = WorkspaceUi.Card(pipeline);
                card.AddChild(WorkspaceUi.Text(project.Name, 16));
                card.AddChild(WorkspaceUi.Text($"{Loc.Tr("ui.score")} {project.FinalScore:F0}   ·   {Loc.Tr("ui.sales")} {project.Sales:N0}", 13, DeskSlate));
            }
            scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, offset);
        }
        RefreshPipeline();
        var timer = new Timer { WaitTime = .35, Autostart = true };
        timer.Timeout += RefreshPipeline;
        window.AddChild(timer);
    }

    private static void AddDevelopmentTool(Container tools, string name, string description, System.Action open)
    {
        var card = WorkspaceUi.Card(tools);
        var link = WorkspaceUi.ActionButton(name, open);
        link.Alignment = HorizontalAlignment.Left;
        link.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        link.TooltipText = name;
        card.AddChild(link);
        card.AddChild(WorkspaceUi.Text(description, 13, DeskSlate));
    }

    private void OpenProjectWorkspace(GameProject project)
    {
        _openDevPopup?.Close();
        _openDevPopup = new GameDevPopup(this);
        if (project.Phase == DevPhase.Planning) _openDevPopup.ShowAssignTeam(project);
        else _openDevPopup.ShowProjectStatus(project);
    }
}
