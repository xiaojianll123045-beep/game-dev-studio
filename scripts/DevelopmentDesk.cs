using Godot;
using System.Linq;

public partial class GameManager
{
    private void AddDevelopmentActions(Container parent, bool darkBackground = false)
    {
        var labelColor = darkBackground ? DeskMint : WorkspaceUi.Muted;
        var originalLabel = WorkspaceUi.Text(Loc.Tr("development.project.originals"), 13, labelColor);
        var derivativeLabel = WorkspaceUi.Text(Loc.Tr("development.project.derivatives"), 13, labelColor);
        originalLabel.AutowrapMode = derivativeLabel.AutowrapMode = TextServer.AutowrapMode.Off;
        float labelWidth = Mathf.Max(originalLabel.GetMinimumSize().X, derivativeLabel.GetMinimumSize().X);

        HFlowContainer AddRow(Label label)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 12);
            label.CustomMinimumSize = new(labelWidth, 0);
            label.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(label);
            var buttons = WorkspaceUi.Actions();
            buttons.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(buttons);
            parent.AddChild(row);
            return buttons;
        }

        void Add(HFlowContainer row, string key, System.Action open)
        {
            var button = WorkspaceUi.ActionButton(Loc.Tr(key), open, primary: true);
            if (darkBackground) BusinessButtonColors(button, DeskMint, DeskInk);
            row.AddChild(button);
        }

        var originals = AddRow(originalLabel);
        Add(originals, "proj.new_project", OpenDeskProjectWizard);
        Add(originals, "proj.develop_software", OpenSoftwareDevelopment);

        var derivatives = AddRow(derivativeLabel);
        Add(derivatives, "development.project.new_sequel", () => OpenSequelWizard());
        Add(derivatives, "development.project.new_dlc", () => OpenFollowupProjects(PostReleaseType.Expansion));
        Add(derivatives, "development.project.new_mod", () => OpenFollowupProjects(PostReleaseType.ModKit));
        Add(derivatives, "development.project.new_followup", () => OpenFollowupProjects());
    }

    internal void OpenSequelWizard(GameProject source = null)
    {
        _openPopup?.Close();
        _openDevPopup?.Close();
        _openDevPopup = new GameDevPopup(this);
        _openDevPopup.ShowSequelPlanning(source);
    }

    private void OpenFollowupProjects(PostReleaseType? entry = null)
    {
        _openPopup?.Close();
        _openPopup = new DevMenu(this);
        _openPopup.RenderFollowupProjects(entry);
    }

    internal static string ProjectKind(PostReleaseType type) => Loc.Tr(type switch
    {
        PostReleaseType.Sequel => "devmenu.sequel",
        PostReleaseType.BugFixPatch => "development.post.bug_patch",
        PostReleaseType.ContentUpdate => "development.post.update",
        PostReleaseType.SkinDLC => "development.post.skin_dlc",
        PostReleaseType.Expansion => "development.post.large_expansion",
        PostReleaseType.ModKit => "development.post.modkit",
        PostReleaseType.Port => "dev.port_label",
        PostReleaseType.Remaster => "development.post.remaster",
        PostReleaseType.ConsoleHardware => "devmenu.console_btn",
        _ => "development.project.kind_game"
    });

    internal static string FollowupEffect(PostReleaseType type) => Loc.Tr(type switch
    {
        PostReleaseType.BugFixPatch => "development.post.patch_stats",
        PostReleaseType.ContentUpdate => "development.post.update_stats",
        PostReleaseType.SkinDLC => "development.post.skin_stats",
        PostReleaseType.Expansion => "development.post.expansion_stats",
        PostReleaseType.ModKit => "development.post.modkit_stats",
        PostReleaseType.Port => "dev.port_effect",
        PostReleaseType.Remaster => "development.post.remaster_stats",
        _ => "development.project.followup_flow"
    });

    internal static string ProjectContext(GameProject project)
    {
        string kind = ProjectKind(GameDevManager.IsSequelProject(project) ? PostReleaseType.Sequel : project.PostRelease);
        string details = GameDevManager.IsLightweightFollowup(project) ? project.Platform.Name() :
            $"{project.Genre.Name()} × {project.Theme.Name()} · {project.Platform.Name()}";
        string source = project.BaseProject == null ? "" : " · " + Loc.TrF("development.project.source", GameTitles.DisplayName(project.BaseProject));
        return $"{kind} · {details}{source}";
    }

    private SoftwareProject[] SoftwareWorkbenchProjects() => _software.Current == null
        ? _side.Shelf.ToArray() : _side.Shelf.Prepend(_software.Current).ToArray();

    private string SoftwareWorkbenchSnapshot() => string.Join("\n", SoftwareWorkbenchProjects().Select(p => $"{p.Name}|{p.Progress:F2}|{p.LaunchDay}|{p == _software.Current}"));

    private void AddSoftwareProjectCards(Container parent, SoftwareProject[] projects)
    {
        foreach (var project in projects)
        {
            bool inProduction = project == _software.Current;
            var card = WorkspaceUi.Card(parent, rail: DeskTeal);
            WorkspaceUi.Heading(card, project.Name, Loc.Tr("development.project.kind_software"));
            card.AddChild(WorkspaceUi.Text(inProduction ? SoftwareProgressText(project) : Loc.Tr("development.project.software_shelf"), 13, DeskSlate));
            if (inProduction) card.AddChild(WorkspaceUi.Progress((float)project.Progress / 100));
            var open = WorkspaceUi.ActionButton(inProduction ? Loc.Tr("proj.btn_detail") : Loc.Tr("proj.btn_release"), () =>
            {
                if (project == _software.Current) ShowSoftwareProduction(project);
                else if (_side.Shelf.Contains(project)) ShowSoftwareLaunch(project);
            }, primary: true);
            open.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            var actions = WorkspaceUi.Actions();
            card.AddChild(actions);
            actions.AddChild(open);
            actions.AddChild(WorkspaceUi.ActionButton(BusinessText("发送到桌面", "Send to desktop"), () => PinFile("soft:" + project.DesktopId)));
        }
    }

    private void ShowDevCenterPanel()
    {
        var window = MakeWorkspaceWindow(Loc.Tr("workui.dev.title"), new(890, 570), new(440, 300));
        RegisterLesson(window, "dev_center", "manual.first_game");
        var scroll = AddScroll(window);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var content = WorkspaceUi.Stack(12);
        scroll.AddChild(content);

        var overview = WorkspaceUi.Card(content, DeskInk);
        var counts = WorkspaceUi.Text("", 13, DeskMint);
        overview.AddChild(counts);
        var heading = new HBoxContainer();
        var headline = WorkspaceUi.Text(Loc.Tr("workui.dev.headline"), 23, DeskPaper);
        headline.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        heading.AddChild(headline);
        var projects = WorkspaceUi.ActionButton(Loc.Tr("ui.project"), ShowProjectPanel);
        projects.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        BusinessButtonColors(projects, DeskSlate, DeskPaper);
        heading.AddChild(projects);
        overview.AddChild(heading);
        AddDevelopmentActions(overview, darkBackground: true);
        RenderExtensionPanels("calendar", overview);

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
        AddDevelopmentTool(tools, Loc.Tr("debt.desk_title"), Loc.Tr("debt.desk_hint"), ShowDebtDesk);
        AddDevelopmentTool(tools, AiResearchLabel, Loc.Tr("workui.dev.ai_hint"), ShowAiResearchDesk);

        string lastSnapshot = null;
        void RefreshPipeline()
        {
            var active = _devMgr.Projects.Where(project => !project.IsReleased).OrderBy(PhaseOrder).ToArray();
            var software = SoftwareWorkbenchProjects();
            var published = _devMgr.CompletedProjects;
            int completed = published.Count + _software.Library.Count + _devMgr.Projects.Count(p => p.IsReleased && GameDevManager.IsLightweightFollowup(p));
            var recent = published.TakeLast(3).Reverse().ToArray();
            string snapshot = string.Join("\n", active.Select(project =>
                $"{project.Name}|{project.Phase}|{project.StagePlan?.Target}|{project.DevProgress:F4}|{project.BugCount}|{GameDevManager.NeedsPlaytestReview(project)}")) +
                "\n" + SoftwareWorkbenchSnapshot() + "\n" + completed + "\n" + string.Join("\n", recent.Select(project => $"{project.Name}|{project.Sales}|{project.FinalScore}"));
            if (snapshot == lastSnapshot || (lastSnapshot != null && WorkspaceUi.HasPendingButtonPress(pipeline))) return;
            lastSnapshot = snapshot;
            int offset = scroll.ScrollVertical;
            counts.Text = Loc.TrF("workui.dev.counts", active.Length + software.Length, completed);
            WorkspaceUi.Clear(pipeline);
            if (active.Length == 0 && software.Length == 0)
            {
                var empty = WorkspaceUi.Card(pipeline);
                empty.AddChild(WorkspaceUi.Text(Loc.Tr("dev.no_active"), 16));
                empty.AddChild(WorkspaceUi.Text(Loc.Tr("workui.dev.empty"), 13, WorkspaceUi.Muted));
            }
            foreach (var project in active)
            {
                var card = WorkspaceUi.Card(pipeline, rail: DeskTeal);
                card.AddChild(WorkspaceUi.Text(project.StagePlan?.Title ?? project.Phase.Name(), 13, DeskTeal));
                card.AddChild(ReleaseCatalogue.Title(project, 18));
                card.AddChild(WorkspaceUi.Text(ProjectContext(project), 13, DeskSlate));
                if (project.Phase == DevPhase.Developing)
                {
                    card.AddChild(WorkspaceUi.Text(Loc.TrF("workui.project.progress", project.DevProgress * 100), 13));
                    card.AddChild(WorkspaceUi.Progress(project.DevProgress));
                }
                string actionLabel = project.Phase == DevPhase.Planning ? "assign" :
                    GameDevManager.NeedsPlaytestReview(project) ? "review" : GameDevManager.IsReleaseCandidate(project) ? "release" : "inspect";
                var open = WorkspaceUi.ActionButton(project.StagePlan != null ? Loc.Tr("stage_plan.open") : DeskText(actionLabel), () => OpenProjectWorkspace(project), primary: true);
                open.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
                var actions = WorkspaceUi.Actions();
                card.AddChild(actions);
                actions.AddChild(open);
                actions.AddChild(WorkspaceUi.ActionButton(BusinessText("发送到桌面", "Send to desktop"), () => PinFile("game:" + project.DesktopId)));
            }
            AddSoftwareProjectCards(pipeline, software);
            if (recent.Length > 0) WorkspaceUi.Heading(pipeline, Loc.Tr("workui.dev.recent"));
            foreach (var project in recent)
            {
                var card = WorkspaceUi.Card(pipeline);
                card.AddChild(ReleaseCatalogue.Title(project, 16));
                card.AddChild(WorkspaceUi.Text($"{Loc.Tr("ui.score")} {project.FinalScore:F0}   ·   {Loc.Tr("ui.sales")} {project.Sales:N0}", 13, DeskSlate));
            }
            scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, offset);
        }
        RefreshPipeline();
        var timer = new Timer { WaitTime = .35, Autostart = true };
        timer.Timeout += RefreshPipeline;
        window.AddChild(timer);
    }

    private void ShowDebtDesk()
    {
        var window = MakeWorkspaceWindow(Loc.Tr("debt.desk_title"), new(560, 485), new(340, 260));
        RegisterLesson(window, "debt", "manual.debt");
        var scroll = AddScroll(window);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var body = WorkspaceUi.Stack();
        scroll.AddChild(body);

        var summary = WorkspaceUi.Card(body, DeskInk);
        var risk = WorkspaceUi.Text("", 21, DeskPaper);
        var sources = WorkspaceUi.Text("", 14, DeskMint);
        summary.AddChild(risk);
        summary.AddChild(sources);

        var commission = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(commission, Loc.Tr("debt.commission"), Loc.TrF("debt.fee_hint", TechDebtManager.CleanupRate));
        var funds = WorkspaceUi.Text("", 14);
        commission.AddChild(funds);
        double quotedFee = 0;
        var feedback = WorkspaceUi.Text("", 13, DeskTeal);
        Button order = null;
        order = WorkspaceUi.ActionButton("", () =>
        {
            var paid = _debtMgr.TryCommissionCleanup(quotedFee);
            feedback.Text = Loc.Tr(paid ? "debt.refactor_done_msg" : "debt.check_quote");
            feedback.Show();
            UpdateHUDFull();
            Refresh();
        }, primary: true);
        order.Name = "CommissionDebtCleanup";
        commission.AddChild(order);
        commission.AddChild(feedback);
        feedback.Hide();
        var guide = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(guide, Loc.Tr("debt.project_help"), Loc.Tr("debt.project_steps"));

        void Refresh()
        {
            var debt = _debtMgr.GetBreakdown();
            quotedFee = debt.Fee;
            risk.Text = Loc.TrF("debt.risk_total", debt.Risk);
            sources.Text = Loc.TrF("debt.sources", debt.Active, debt.Released, debt.Engines, debt.Total);
            funds.Text = Loc.TrF("debt.available", _res.Money);
            bool clean = debt.Total <= 0 && !_debtMgr.HasCrashed;
            bool shortOnCash = quotedFee > 0 && _res.Money < quotedFee;
            order.Disabled = clean || shortOnCash;
            order.Text = clean ? Loc.Tr("debt.no_balance") : Loc.TrF(shortOnCash ? "debt.short_funds" : "debt.order", quotedFee);
        }
        Refresh();
        var timer = new Timer { WaitTime = .5, Autostart = true };
        timer.Timeout += Refresh;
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

    internal void OpenProjectWorkspace(GameProject project)
    {
        if (!_devMgr.Projects.Contains(project) && !_devMgr.CompletedProjects.Contains(project)) return;
        _openDevPopup?.Close();
        _openDevPopup = new GameDevPopup(this);
        if (!project.IsReleased && project.Phase == DevPhase.Planning) _openDevPopup.ShowAssignTeam(project);
        else _openDevPopup.ShowProjectStatus(project);
    }
}
