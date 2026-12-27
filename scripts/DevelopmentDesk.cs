using Godot;
using System.Linq;

public partial class GameManager
{
    private void AddDevelopmentActions(Container parent, bool darkBackground = false)
    {
        var labelColor = darkBackground ? DeskMint : WorkspaceUi.Muted;
        var originalLabel = WorkspaceUi.Text(Loc.Tr("development.project.originals"), 13, labelColor);
        var derivativeLabel = !HasIndustryCampaign || _devMgr.ReleasedGameSources().Any()
            ? WorkspaceUi.Text(Loc.Tr("development.project.derivatives"), 13, labelColor) : null;
        originalLabel.AutowrapMode = TextServer.AutowrapMode.Off;
        if (derivativeLabel != null) derivativeLabel.AutowrapMode = TextServer.AutowrapMode.Off;
        float labelWidth = Mathf.Max(originalLabel.GetMinimumSize().X, derivativeLabel?.GetMinimumSize().X ?? 0);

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
            bool primary = key == "proj.new_project";
            var button = WorkspaceUi.ActionButton(Loc.Tr(key), open, primary);
            if (primary) button.Name = "DevelopmentNewProject";
            if (darkBackground) BusinessButtonColors(button, primary ? DeskMint : DeskSlate, primary ? DeskInk : DeskPaper);
            row.AddChild(button);
        }

        var originals = AddRow(originalLabel);
        Add(originals, "proj.new_project", OpenDeskProjectWizard);
        if (EraShowsApp("software")) Add(originals, "proj.develop_software", OpenSoftwareDevelopment);
        if (HasIndustryCampaign) Add(originals, "industry.tab.os", () => ShowIndustryDesk("os"));
        if (derivativeLabel == null)
        {
            if (!EraShowsApp("files")) parent.AddChild(WorkspaceUi.Text(Loc.Tr("industry.era.garage"), 14, labelColor));
            return;
        }

        var derivatives = AddRow(derivativeLabel);
        Add(derivatives, "development.project.new_sequel", () => OpenSequelWizard());
        if (EraFollowup(PostReleaseType.Expansion)) Add(derivatives, "development.project.new_dlc", () => OpenFollowupProjects(PostReleaseType.Expansion));
        if (EraFollowup(PostReleaseType.ModKit)) Add(derivatives, "development.project.new_mod", () => OpenFollowupProjects(PostReleaseType.ModKit));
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

    internal static string DefaultTeamWorkKindForProject(GameProject project)
    {
        if (project == null) return null;
        if (GameDevManager.IsSequelProject(project)) return DefaultTeamWorkKind.Sequel;
        return project.PostRelease switch
        {
            PostReleaseType.BugFixPatch or PostReleaseType.ContentUpdate or PostReleaseType.SkinDLC or
                PostReleaseType.Expansion => DefaultTeamWorkKind.DlcAndUpdate,
            PostReleaseType.Port => DefaultTeamWorkKind.Port,
            _ => null
        };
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
        PostReleaseType.GameOfTheYear => "industry.catalogue.goty",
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
        PostReleaseType.GameOfTheYear => "industry.catalogue.goty_effect",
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

    internal void OpenPlanningInbox() => OpenDesktopInbox();

    private DragPanel _devCenterWindow;

    private void ShowDevCenterPanel()
    {
        if (Alive(_devCenterWindow))
        {
            RaiseManagementPanel(_devCenterWindow);
            return;
        }
        var window = _devCenterWindow = MakeWorkspaceWindow(Loc.Tr("workui.dev.title"), new(890, 570), new(440, 300));
        RegisterDevelopmentCenterPageGuide(window);
        var scroll = AddScroll(window);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var priority = new HBoxContainer { Name = "PlanningPriority", Visible = false };
        window.AddChild(priority);
        priority.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        priority.OffsetLeft = scroll.OffsetLeft;
        priority.OffsetRight = scroll.OffsetRight;
        float top = scroll.OffsetTop;
        priority.OffsetTop = top;
        void FitPriority()
        {
            priority.OffsetBottom = top + priority.GetCombinedMinimumSize().Y;
            scroll.OffsetTop = priority.Visible ? priority.OffsetBottom + UIScale * 8 : top;
        }
        priority.MinimumSizeChanged += FitPriority;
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
        AddDevelopmentTool(tools, Loc.Tr("development.console_kit.manage"), Loc.Tr("development.console_kit.hint"), ShowConsoleKitDesk);
        if (EraShowsApp("engine")) AddDevelopmentTool(tools, Loc.Tr("dev.engine_manage"), Loc.Tr("workui.dev.engine_hint"), () =>
        {
            _openPopup?.Close();
            _openPopup = new DevMenu(this);
            _openPopup.ShowEnginePage();
        });
        if (EraShowsApp("debt")) AddDevelopmentTool(tools, Loc.Tr("debt.desk_title"), Loc.Tr("debt.desk_hint"), ShowDebtDesk);
        if (EraShowsApp("research")) AddDevelopmentTool(tools, TeamResearchLabel, Loc.Tr("research_portfolio.heading"), ShowTeamResearchDesk);

        string lastSnapshot = null;
        void RefreshPipeline()
        {
            if (!window.IsVisibleInTree() || window.IsMinimized || window.IsQueuedForDeletion()) return;
            var active = _devMgr.Projects.Where(project => !project.IsReleased).OrderBy(PhaseOrder).ToArray();
            var software = SoftwareWorkbenchProjects();
            var published = _devMgr.CompletedProjects;
            int completed = published.Count + _software.Library.Count + _devMgr.Projects.Count(p => p.IsReleased && GameDevManager.IsLightweightFollowup(p));
            var recent = published.TakeLast(3).Reverse().ToArray();
            string snapshot = string.Join("\n", active.Select(project =>
                $"{project.Name}|{project.Phase}|{project.StagePlan?.Target}|{project.StagePlan?.PlannerId}|{project.Blueprint?.Prototype?.Phase}|{project.DevProgress:F4}|{project.BugCount}|{GameDevManager.NeedsPlaytestReview(project)}|{project.Producer?.Mode}|{project.Producer?.Issue}")) +
                "\n" + SoftwareWorkbenchSnapshot() + "\n" + completed + "\n" + string.Join("\n", recent.Select(project => $"{project.Name}|{project.Sales}|{project.FinalScore}"));
            if (snapshot == lastSnapshot || (lastSnapshot != null && WorkspaceUi.HasPendingButtonPress(pipeline))) return;
            lastSnapshot = snapshot;
            int offset = scroll.ScrollVertical;
            counts.Text = Loc.TrF("workui.dev.counts", active.Length + software.Length, completed);
            WorkspaceUi.Clear(pipeline);
            WorkspaceUi.Clear(priority);
            var target = active.FirstOrDefault(p => p.Blueprint?.Prototype?.Phase == PrototypePhase.Review || p.StagePlan?.PlannerId == 0)
                ?? active.FirstOrDefault(p => p.Phase == DevPhase.Planning && !IsManaged(p))
                ?? active.FirstOrDefault(p => p.StagePlan?.Target == PlanTarget.Concept);
            priority.Visible = target != null;
            if (active.Length == 0 && software.Length == 0)
            {
                var empty = WorkspaceUi.Card(pipeline);
                empty.AddChild(WorkspaceUi.Text(Loc.Tr("dev.no_active"), 16));
                empty.AddChild(WorkspaceUi.Text(Loc.Tr("workui.dev.empty"), 13, WorkspaceUi.Muted));
            }
            foreach (var project in active)
            {
                var card = WorkspaceUi.Card(pipeline, rail: DeskTeal);
                card.AddChild(WorkspaceUi.Text(project.Blueprint?.Prototype?.Phase == PrototypePhase.Review ? EngineeringText.Get("prototype") : project.StagePlan?.Title ?? project.Phase.Name(), 13, DeskTeal));
                card.AddChild(ReleaseCatalogue.Title(project, 18));
                if (IsManaged(project))
                    card.AddChild(WorkspaceUi.Text($"{StoreexecText.Current.Producer} · {ProducerName(project.Producer.Mode)}  {project.Producer.Issue}", 13, DeskTeal));
                card.AddChild(WorkspaceUi.Text(ProjectContext(project), 13, DeskSlate));
                if (project.Phase == DevPhase.Developing)
                {
                    card.AddChild(WorkspaceUi.Text(Loc.TrF("workui.project.progress", project.DevProgress * 100), 13));
                    card.AddChild(WorkspaceUi.Progress(project.DevProgress));
                }
                string actionLabel = IsManaged(project) ? "inspect" : project.Phase == DevPhase.Planning ? "assign" :
                    GameDevManager.NeedsPlaytestReview(project) ? "review" : GameDevManager.IsReleaseCandidate(project) ? "release" : "inspect";
                var open = WorkspaceUi.ActionButton(project.StagePlan != null ? Loc.Tr("stage_plan.open") : DeskText(actionLabel), () => OpenProjectWorkspace(project), primary: true);
                open.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
                var actions = WorkspaceUi.Actions();
                card.AddChild(actions);
                if (project == target)
                {
                    var title = WorkspaceUi.Text(project.Name, 15);
                    title.MaxLinesVisible = 1;
                    title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                    title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                    title.VerticalAlignment = VerticalAlignment.Center;
                    title.TooltipText = project.Name;
                    priority.AddChild(title);
                    open.Name = "OpenPlanningProject";
                    if (project.Blueprint?.Prototype?.Phase == PrototypePhase.Review) open.Text = EngineeringText.Get("prototype");
                    priority.AddChild(open);
                }
                else actions.AddChild(open);
                actions.AddChild(WorkspaceUi.ActionButton(BusinessText("发送到桌面", "Send to desktop"), () => PinFile("game:" + project.DesktopId)));
            }
            FitPriority();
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
        var timer = new Timer { WaitTime = .35 };
        timer.Timeout += RefreshPipeline;
        window.AddChild(timer);
        void UpdatePipelineVisibility()
        {
            if (!window.IsVisibleInTree() || window.IsMinimized || window.IsQueuedForDeletion())
            {
                timer.Stop();
                return;
            }
            RefreshPipeline();
            timer.Start();
        }
        window.VisibilityChanged += UpdatePipelineVisibility;
        UpdatePipelineVisibility();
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
        var risk = WorkspaceUi.HintText("", Loc.Tr("tut.tooltip.studio_risk"), 21, DeskPaper);
        var sources = WorkspaceUi.HintText("", Loc.Tr("manual.debt.purpose"), 14, DeskMint);
        summary.AddChild(risk);
        summary.AddChild(sources);

        var commission = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(commission, Loc.Tr("debt.commission"), Loc.Tr("debt.desk_hint"));
        var funds = WorkspaceUi.Text("", 14);
        commission.AddChild(funds);
        TechDebtManager.CleanupQuote quote = null;
        var feedback = WorkspaceUi.Text("", 13, DeskTeal);
        Button order = null;
        order = WorkspaceUi.ActionButton("", () =>
        {
            var paid = _debtMgr.TryCommissionCleanup(quote);
            feedback.Text = Loc.Tr(paid ? "debt.refactor_done_title" : "debt.check_quote");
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
            quote = _debtMgr.QuoteCleanup();
            risk.Text = Loc.TrF("debt.risk_total", debt.Risk);
            sources.Text = Loc.TrF("debt.sources", debt.Active, debt.Released, debt.Engines, debt.Total);
            funds.Text = Loc.TrF("debt.available", _res.Money);
            bool shortOnCash = quote.CanCommission && !_debtMgr.CanAffordCleanup(quote);
            order.Disabled = !quote.CanCommission || shortOnCash;
            order.Text = !quote.CanCommission ? Loc.Tr(debt.Total <= 0 ? "debt.no_balance" : "debt.check_quote") :
                Loc.TrF(shortOnCash ? "debt.short_funds" : "debt.order", quote.Fee);
        }
        Refresh();
        var timer = new Timer { WaitTime = .5, Autostart = true };
        timer.Timeout += Refresh;
        window.AddChild(timer);
    }

    internal void ShowConsoleKitDesk()
    {
        var window = MakeWorkspaceWindow(Loc.Tr("development.console_kit.manage"), new(620, 510), new(350, 260));
        RegisterConsoleKitPageGuide(window);
        var body = WorkspaceUi.Stack();
        AddScroll(window).AddChild(body);
        var header = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(header, Loc.Tr("industry.hardware.select.model"));
        var picker = new OptionButton { Name = "ConsoleKitModel", FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        header.AddChild(picker);
        var detail = WorkspaceUi.Card(body);
        IndustryPlatformTarget[] models = [];
        IndustryPlatformTarget selected = null;
        int observedMonth = GameMonth;
        void Draw()
        {
            WorkspaceUi.Clear(detail);
            picker.TooltipText = selected?.Name ?? "";
            if (selected == null)
            {
                var empty = WorkspaceUi.Text(Loc.Tr("development.console_kit.empty"));
                empty.Name = "ConsoleKitEmpty";
                detail.AddChild(empty);
                return;
            }
            AddConsoleKitOffer(detail, selected, "CurrentConsoleKit", Refresh);
        }
        void Refresh()
        {
            observedMonth = GameMonth;
            models = ConsoleKitModels();
            int firstSupported = System.Array.FindIndex(models, m => ConsoleModelSdkTarget(m) != null);
            header.Visible = firstSupported >= 0;
            int index = System.Array.FindIndex(models, m => m.SameModel(selected));
            picker.Clear();
            foreach (var model in models) picker.AddItem(model.Name);
            picker.Disabled = firstSupported < 0;
            if (firstSupported >= 0) picker.Select(index < 0 ? firstSupported : index);
            selected = firstSupported < 0 ? null : models[picker.Selected];
            Draw();
        }
        picker.ItemSelected += index => { selected = models[index]; Draw(); };
        Refresh();
        var refresh = new Timer { WaitTime = .3, Autostart = true };
        refresh.Timeout += () =>
        {
            if (observedMonth == GameMonth || !window.IsVisibleInTree() || picker.GetPopup().Visible ||
                WorkspaceUi.HasPendingButtonPress(body)) return;
            Refresh();
        };
        window.AddChild(refresh);
    }

    internal void AddConsoleKitOffer(Container row, IndustryPlatformTarget model, string buttonName, System.Action refresh)
    {
        var (systemName, share, quote) = ReadConsoleKit(model);
        if (systemName == null)
        {
            var notice = WorkspaceUi.Text(Loc.Tr("development.console_kit.unsupported"), -1, WorkspaceUi.Warn);
            notice.Name = "ConsoleKitUnsupported";
            row.AddChild(notice);
            return;
        }
        bool bally = model.SystemId == BallySystemId;
        var (systemLabel, buyKit) = buttonName == "CurrentConsoleKit"
            ? StorekitText.Current
            : (Loc.Tr("tech.console_os"), Loc.Tr("devmenu.buy_kit"));
        var system = WorkspaceUi.Text($"{systemLabel} · {systemName}");
        system.Name = "ConsoleKitSystem";
        row.AddChild(system);
        var market = WorkspaceUi.Text($"{Loc.Tr("ui.market_share")} · {share:P2}");
        market.Name = "ConsoleKitShare";
        row.AddChild(market);
        row.AddChild(WorkspaceUi.Text(Loc.Tr("development.console_kit.scope"), 13, WorkspaceUi.Muted));
        if (quote == null)
        {
            row.AddChild(WorkspaceUi.Text(Loc.Tr("fix.f01.unavailable")));
            return;
        }
        var tools = WorkspaceUi.Text($"{Loc.Tr(bally ? "workui.dev.tools" : "tech.sdk")} · {quote.Name}");
        tools.Name = "ConsoleKitTool";
        row.AddChild(tools);
        if (bally)
        {
            var region = FixF04MarketRules.B02BallyBasicAudience.Region;
            var audience = WorkspaceUi.Text(Loc.TrF("development.console_kit.bally_audience",
                U01RegionName(region), HistoricalBallyBasicDevices(region, GameMonth)));
            audience.Name = "ConsoleKitAudience";
            row.AddChild(audience);
        }
        row.AddChild(WorkspaceUi.Text(Loc.Tr(bally ? "development.console_kit.bally_limits" : "development.console_kit.tools_only"), 13, WorkspaceUi.Muted));
        if (!bally && quote.Terms != null && !quote.HasAccess)
            row.AddChild(WorkspaceUi.Text($"{U01SdkSeller(quote)} · {Loc.Tr("tech.sdk")} {Loc.TrF("ui.money", quote.Terms.KitPrice)} + {Loc.Tr("r2.u01.program")} {Loc.TrF("ui.money", quote.Terms.ProgramFee)}"));
        if (quote.Reason != null) row.AddChild(WorkspaceUi.Text(quote.Reason, -1, WorkspaceUi.Warn));
        var button = WorkspaceUi.ActionButton(quote.HasAccess ? Loc.Tr("development.console_kit.owned") :
            (bally ? Loc.Tr("campus.buy") : buyKit) + " · " + Loc.TrF("ui.money", quote.Due), () =>
        {
            if (!TryBuyConsoleKit(model, quote))
                ShowToast(Loc.Tr("development.console_kit.manage"), Loc.Tr("fix.f01.unavailable"), WorkspaceUi.Warn);
            refresh();
        });
        button.Name = buttonName;
        button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        button.Disabled = !quote.CanBuy || quote.Terms == null;
        row.AddChild(button);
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
        if (project.IsReleased && GameDevManager.IsLightweightFollowup(project) && _devMgr.GetReleasePricing(project) != null)
        {
            OpenProduct("game:" + project.DesktopId);
            return;
        }
        _openDevPopup?.Close();
        _openDevPopup = new GameDevPopup(this);
        if (!project.IsReleased && project.Phase == DevPhase.Planning && !IsManaged(project)) _openDevPopup.ShowAssignTeam(project);
        else _openDevPopup.ShowProjectStatus(project);
    }
}
