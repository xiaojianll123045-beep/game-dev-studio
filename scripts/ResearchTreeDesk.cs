using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Godot;

public partial class GameManager
{
    internal void OpenResearchTree(string focusId = "")
    {
        if (!EraShowsApp("research")) return;
        static string T(string key) => Loc.Tr("research_tree." + key);
        string priority = Loc.Tr("research_portfolio.priority_target");
        string LabelFor(string key) => key switch {
            "priority" => priority, "locked" => TopologyText("locked"), _ => T(key) };
        var panel = MakeWorkspaceWindow(StoretechText.Title, new(1180, 740), new(440, 350));
        panel.Name = "TeamResearchDesk";
        RegisterLesson(panel, "research", "tut.window.research");
        var body = WorkspaceUi.Body(panel);
        body.OffsetTop = UIScale * (ManagementHeaderHeight + 7);
        var filters = new HBoxContainer(); body.AddChild(filters);
        var search = new LineEdit { Name = "ResearchTreeSearch", PlaceholderText = T("search"),
            AccessibilityName = T("search"), ClearButtonEnabled = true, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        filters.AddChild(search);
        OptionButton Picker(Container parent, string name, string title)
        {
            var picker = new OptionButton { Name = name, FitToLongestItem = false, ClipText = true,
                AccessibilityName = title, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            Theme.StyleOptionButton(picker);
            parent.AddChild(picker);
            picker.ItemSelected += i => picker.TooltipText = picker.GetItemText((int)i);
            return picker;
        }
        var branch = Picker(filters, "ResearchTreeBranch", T("branches"));
        var state = Picker(filters, "ResearchTreeState", T("states"));
        string[] states = ["states", "ready", "active", "priority", "missing", "world", "usable", "owned", "locked"];
        foreach (string key in states) state.AddItem(LabelFor(key));
        var toolbar = new HBoxContainer(); body.AddChild(toolbar);
        var split = new BoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        body.AddChild(split);
        var canvas = new ResearchTreeCanvas { Name = "ResearchTreeCanvas", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio = 2.1f };
        split.AddChild(canvas);
        var scroll = new ScrollContainer { Name = "ResearchTreeDetails", FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, FocusMode = Control.FocusModeEnum.All };
        split.AddChild(scroll);
        var details = WorkspaceUi.Stack(7); scroll.AddChild(details);
        Button ActionIn(Container parent, string name, string title, Action action, bool primary = false)
        {
            Button button = null;
            button = WorkspaceUi.ActionButton(title, () => {
                if (button.IsInsideTree() && !button.IsQueuedForDeletion() && IsTopManagementPanel(panel)) action();
            }, primary);
            button.Name = name;
            button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            parent.AddChild(button);
            return button;
        }
        void Portfolio() => ShowResearchOrders();
        ActionIn(toolbar, "ResearchTreeFit", T("fit"), canvas.Fit);
        ActionIn(toolbar, "ResearchTreeLocate", T("locate"), () => canvas.Locate(canvas.SelectedId));
        ActionIn(toolbar, "ResearchTreeOrders", Loc.Tr("research_portfolio.heading"), Portfolio);
        ActionIn(toolbar, "ResearchTreeInternet", Loc.Tr("net_desk_title"), () => OpenInternetDesk());
        ActionIn(toolbar, "ResearchTreeOperations", OperationsTitle, OpenTechOperationsDesk);
        var help = WorkspaceUi.Text(T("help"), 13, WorkspaceUi.Muted); body.AddChild(help);
        void Reflow()
        {
            split.Vertical = body.Size.X < 740;
            canvas.SizeFlagsStretchRatio = split.Vertical ? 1.1f : 2.1f;
            help.Visible = body.Size.Y > 420;
        }
        body.Resized += Reflow; Reflow();
        canvas.Inspect += () => scroll.GrabFocus();
        var catalog = TopologyDefinitions();
        var targets = new Dictionary<string, string>();
        var rows = new Dictionary<string, TreeTechnology>();
        var branches = catalog.Values.Select(n => n.Domain).Distinct().OrderBy(domain => TopologyText("domain." + domain)).ToArray();
        branch.AddItem(T("branches"));
        foreach (var domain in branches) branch.AddItem(TopologyText("domain." + domain));
        int month = GameMonth;
        var debounce = new Timer { OneShot = true, WaitTime = .14 }; panel.AddChild(debounce);
        void Filter(string preferred, bool preserve = false)
        {
            debounce.Stop();
            string query = search.Text.Trim();
            string domain = branch.Selected > 0 ? branches[branch.Selected - 1] : null;
            var result = rows.Values.Where(n => (domain == null || catalog[n.Id].Domain == domain) &&
                (state.Selected <= 0 || n.Filters.Contains(states[state.Selected])) &&
                (query.Length == 0 || n.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                n.Id.Contains(query, StringComparison.OrdinalIgnoreCase) || n.Branch.Contains(query, StringComparison.CurrentCultureIgnoreCase))).ToArray();
            branch.TooltipText = branch.GetItemText(Math.Max(0, branch.Selected));
            state.TooltipText = state.GetItemText(Math.Max(0, state.Selected));
            canvas.Display(result, preferred, preserve);
            help.Text = $"{result.Length} / {rows.Count}    ·    {T("help")}";
        }
        var trail = new Stack<(string Id, string Query, int Branch, int State)>();
        void Jump(string id)
        {
            if (canvas.NodeBounds(id).Size == Vector2.Zero)
            {
                search.Text = ""; state.Select(0); branch.Select(0); Filter(id);
            }
            canvas.Locate(id); canvas.GrabFocus();
        }
        void Refresh(string selected, bool preserve)
        {
            month = GameMonth;
            var applied = GetAppliedResearch().ToDictionary(v => v.Definition.Id);
            var independent = WorldTechnology.Snapshot().Where(e => e.CompanyId == PlayerTechCompany &&
                e.Kind == WorldTechEvidenceKind.Actual && e.Source == "player_research").Select(e => e.TechId).ToHashSet();
            var active = _techMgr.TeamResearchOrders.Select(o => o.TechId).ToHashSet();
            targets.Clear(); rows.Clear();
            if (HasIndustryCampaign)
                foreach (var share in ReadCurrentPortfolio().Policy.Domains)
                    foreach (var option in ResearchTargetCandidates(share.DomainId)) targets.TryAdd(option.Id, share.DomainId);
            foreach (var def in catalog.Values.OrderByDescending(d => applied.ContainsKey(d.Id)))
            {
                string id = def.Id;
                var v = applied.GetValueOrDefault(id);
                var flags = new List<string>();
                if (active.Contains(id)) flags.Add("active");
                if (v?.IndependentlyDeveloped ?? independent.Contains(id)) flags.Add("owned");
                if (_techMgr.IsResearched(id)) flags.Add("usable");
                bool missing = v != null ? v.MissingPrerequisites.Any() : def.Prerequisites.Any(p => !WorldTechnology.IsAvailable(p));
                if (HasIndustryCampaign && (v?.Prioritized ?? (targets.TryGetValue(id, out string domain) && ResearchPriority(domain) == id))) flags.Add("priority");
                if (!missing && !flags.Contains("priority") && (HasIndustryCampaign ? (v?.CanPrioritize ?? targets.ContainsKey(id)) :
                    TechTreeData.AllTech.TryGetValue(id, out var info) && info.RequiredManMonths > 0 && _teamMgr.Teams.Any(t => _techMgr.CanResearch(id, t)))) flags.Add("ready");
                if (missing) flags.Add("missing");
                if (WorldTechnology.IsAvailable(id)) flags.Add("world");
                if (flags.Count == 0) flags.Add("locked");
                rows[id] = new(id, StoretechText.NodeTitle(id, TopologyTitle(def)), TopologyText("domain." + def.Domain), def.Prerequisites.ToArray(),
                    flags[0], LabelFor(flags[0]), flags.ToArray());
            }
            if (!rows.ContainsKey(selected)) selected = rows.Values.FirstOrDefault(n => n.State is "active" or "priority" or "ready")?.Id ?? "";
            Filter(selected, preserve);
        }
        void ShowDetails(string id)
        {
            WorkspaceUi.Clear(details); scroll.ScrollVertical = 0;
            if (!rows.TryGetValue(id, out var n))
            {
                details.AddChild(WorkspaceUi.Text(T("empty")));
                ActionIn(details, "ResearchTreeReset", T("states") + " · " + T("branches"), () => Jump(rows.Keys.FirstOrDefault() ?? ""));
                return;
            }
            if (trail.TryPeek(out var previous))
                ActionIn(details, "ResearchTreeBack", Loc.Tr("ui.back") + " · " + rows[previous.Id].Title, () => {
                    trail.Pop();
                    search.Text = previous.Query; branch.Select(previous.Branch); state.Select(previous.State);
                    Filter(previous.Id); Jump(previous.Id);
                });
            int quoted = month;
            var card = WorkspaceUi.Card(details);
            WorkspaceUi.Heading(card, n.Title, n.Branch);
            card.AddChild(WorkspaceUi.Text(string.Join(" · ", n.Filters.Select(LabelFor)), 15, ResearchTreeCanvas.Tint(n.State)));
            var applied = GetAppliedResearch(id);
            bool hasInfo = TechTreeData.AllTech.TryGetValue(id, out var info);
            if (hasInfo)
            {
                if (info.RequiredManMonths > 0)
                {
                    double work = applied != null ? applied.PersonMonths : _techMgr.ResearchProgress.GetValueOrDefault(id);
                    double ratio = work / info.RequiredManMonths;
                    if (!n.Filters.Contains("usable")) {
                        card.AddChild(WorkspaceUi.Text($"{work:N1} / {info.RequiredManMonths:N0}   ·   {ratio:P1}"));
                        card.AddChild(WorkspaceUi.Progress(ratio));
                    }
                    if (!HasIndustryCampaign)
                    {
                        string skills = $"{info.PrimarySkill.Name()} {info.PrimarySkillLevel}";
                        if (info.SecondarySkill is SkillType secondary) skills += $" / {secondary.Name()} {info.SecondarySkillLevel}";
                        card.AddChild(WorkspaceUi.Text(skills));
                    }
                }
            }
            var feedback = WorkspaceUi.Text("", 13, WorkspaceUi.Warn);
            void Result(bool success)
            {
                if (success) Refresh(id, true);
                else feedback.Text = Loc.Tr("research_portfolio.invalid_plan");
            }
            if (HasIndustryCampaign && (n.Filters.Contains("ready") || n.Filters.Contains("priority")))
            {
                var stamp = IndustryTech;
                if (!n.Filters.Contains("priority")) ActionIn(card, "ResearchTreeStart", priority, () => {
                    if (applied != null) { Result(TryPrioritizeAppliedResearch(id, quoted)); return; }
                    if (!targets.TryGetValue(id, out string domain)) { Result(false); return; }
                    var excluded = ReadCurrentPortfolio().Targets?.GetValueOrDefault(domain)?.Excluded ?? ImmutableSortedSet.Create<string>(StringComparer.Ordinal);
                    SetResearchTargets(domain, id, excluded.Remove(id), quoted, stamp);
                    Result(ResearchPriority(domain) == id);
                }, true);
                else ActionIn(card, "ResearchTreeCancel", Loc.Tr("ui.cancel") + " · " + priority, () => {
                    if (applied != null) { Result(TryCancelAppliedResearch(id, quoted)); return; }
                    if (!targets.TryGetValue(id, out string domain) || ResearchPriority(domain) != id) { Result(false); return; }
                    var choice = ReadCurrentPortfolio().Targets?.GetValueOrDefault(domain);
                    if (choice == null) { Result(false); return; }
                    SetResearchTargets(domain, null, choice.Excluded, quoted, stamp);
                    Result(ResearchPriority(domain) == null);
                });
                card.AddChild(WorkspaceUi.Text(Loc.Tr("research_portfolio.allocation_help")));
                ActionIn(card, "ResearchTreeAllocate", Loc.Tr("research_portfolio.heading"), Portfolio);
            }
            else if (!HasIndustryCampaign && _techMgr.TeamResearchOrders.FirstOrDefault(o => o.TechId == id) is { } order)
            {
                card.AddChild(WorkspaceUi.Text($"{FindResearchTeam(order.TeamId)?.Name} · ¥{order.Budget:N0}"));
                ActionIn(card, "ResearchTreeCancel", Loc.Tr("ui.cancel"), () => {
                    if (!CanOrderTeamResearch || quoted != GameMonth || !_techMgr.TeamResearchOrders.Contains(order)) { Result(false); return; }
                    if (applied != null) { Result(TryCancelAppliedResearch(id, quoted)); return; }
                    _techMgr.CancelResearch(id); Result(true);
                }).Disabled = !CanOrderTeamResearch;
            }
            else if (!HasIndustryCampaign && info.RequiredManMonths > 0 && !n.Filters.Contains("usable") && !n.Filters.Contains("missing"))
            {
                var teams = _teamMgr.Teams.Where(t => _techMgr.CanResearch(id, t)).ToArray();
                if (teams.Length == 0) card.AddChild(WorkspaceUi.Text(Loc.Tr("research_portfolio.no_active_lead")));
                else
                {
                    card.AddChild(WorkspaceUi.Text(Loc.Tr("dev.assign_team")));
                    var team = Picker(card, "ResearchTreeTeam", Loc.Tr("dev.assign_team"));
                    foreach (var option in teams) team.AddItem(option.Name);
                    var budget = new LineEdit { Name = "ResearchTreeBudget", SelectAllOnFocus = true,
                        AccessibilityName = Loc.Tr("research_portfolio.monthly_amount") };
                    card.AddChild(WorkspaceUi.Text(budget.AccessibilityName)); card.AddChild(budget);
                    void DefaultBudget(int index) => budget.Text = TechManager.DefaultTeamResearchBudget(teams[index]).ToString(CultureInfo.InvariantCulture);
                    team.ItemSelected += index => DefaultBudget((int)index); DefaultBudget(0);
                    ActionIn(card, "ResearchTreeStart", TeamResearchLabel, () => Result(quoted == GameMonth && team.Selected >= 0 &&
                        long.TryParse(budget.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long amount) &&
                        (applied != null ? TryStartAppliedResearch(id, teams[team.Selected].DesktopId, amount, quoted) :
                            _techMgr.StartResearch(id, teams[team.Selected], amount))), true);
                }
            }
            if (HasIndustryCampaign && applied != null && PreviewTechnologyDiffusion(id) is {} forecast)
            {
                static string Stage(TechnologyDiffusionStage value) => Loc.Tr("industry.diffusion.stage." +
                    (value == TechnologyDiffusionStage.CommercialDeployment ? "commercial_deployment" : value.ToString().ToLowerInvariant()));
                var stamp = IndustryTech;
                var engineering = WorkspaceUi.Stack(4);
                engineering.Name = "ResearchTreeDiffusion";
                card.AddChild(engineering);
                WorkspaceUi.Heading(engineering, $"{Stage(forecast.Stage)} · {forecast.Progress:P1}",
                    forecast.CommercialStage is {} market ? CapacityLabel("market_stage") + " · " + Stage(market) : null);
                engineering.AddChild(WorkspaceUi.Progress(forecast.Progress));
                engineering.AddChild(WorkspaceUi.Text($"{CapacityLabel("additional")} ¥{forecast.MonthlyCost:N0} · {CapacityLabel("monthly")} {forecast.MonthlyProgress:P2}\n{CapacityLabel("reach")} {forecast.ReachableDemand:N0}"));
                if (forecast.Blocker is { Length: > 0 } and not "none")
                    engineering.AddChild(WorkspaceUi.Text(Loc.Tr("industry.diffusion.block." + forecast.Blocker), color: WorkspaceUi.Warn));
                string caption = CapacityLabel("engineer");
                ActionIn(engineering, "ResearchTreeEngineering", forecast.Ordered ? Loc.Tr("ui.cancel") + " · " + Stage(TechnologyDiffusionStage.Engineering) : caption, () => {
                    if (quoted != GameMonth || !ReferenceEquals(stamp, IndustryTech) || PreviewTechnologyDiffusion(id) != forecast ||
                        !TrySetTechnologyEngineering(id, !forecast.Ordered, quoted)) {
                        feedback.Text = Loc.Tr("research_portfolio.period_or_save_changed"); return;
                    }
                    Refresh(id, true);
                }, !forecast.Ordered && forecast.CanOrder).Disabled = !forecast.Ordered && !forecast.CanOrder;
                if (forecast.Blocker is "capability" or "research" && !n.Filters.Contains("ready") && !n.Filters.Contains("priority"))
                    ActionIn(engineering, "ResearchTreeStaff", Loc.Tr("research_portfolio.heading"), Portfolio);
            }
            card.AddChild(feedback);
            void Links(string heading, IEnumerable<string> keys)
            {
                var links = keys.Where(rows.ContainsKey).Distinct().ToArray();
                if (links.Length == 0) return;
                WorkspaceUi.Heading(details, heading);
                foreach (var key in links) ActionIn(details, ("ResearchTreeLink_" + key).ValidateNodeName(),
                    rows[key].Title + " · " + rows[key].Caption, () => {
                        trail.Push((id, search.Text, branch.Selected, state.Selected));
                        Jump(key);
                    });
            }
            bool Missing(string key) => applied?.MissingPrerequisites.Contains(key) ?? !WorldTechnology.IsAvailable(key);
            Links(T("missing"), n.Parents.Where(Missing));
            if (hasInfo)
                foreach (string text in new[] { info.Description, info.TagDescription }.Distinct())
                    if (!string.IsNullOrWhiteSpace(text)) details.AddChild(WorkspaceUi.Text(text));
            Links(Loc.Tr("encyclopedia.prereq"), n.Parents.Where(key => !Missing(key)));
            Links(T("next"), rows.Values.Where(other => other.Parents.Contains(id)).Select(other => other.Id));
        }
        canvas.Chosen += ShowDetails;
        debounce.Timeout += () => Filter(canvas.SelectedId);
        search.TextChanged += _ => debounce.Start();
        search.TextSubmitted += _ => { Filter(canvas.SelectedId); canvas.GrabFocus(); };
        branch.ItemSelected += _ => Filter(canvas.SelectedId);
        state.ItemSelected += _ => Filter(canvas.SelectedId);
        Refresh(focusId ?? "", false);
        var refresh = new Timer { WaitTime = .45, Autostart = true }; panel.AddChild(refresh);
        bool wasTop = true;
        refresh.Timeout += () => {
            if (!IsTopManagementPanel(panel)) { wasTop = false; return; }
            if ((month != GameMonth || !wasTop) && !WorkspaceUi.HasPendingButtonPress(body) &&
                panel.GetViewport().GuiGetFocusOwner() is not LineEdit) {
                string selected = canvas.SelectedId;
                int y = scroll.ScrollVertical;
                Refresh(selected, true);
                if (selected == canvas.SelectedId) scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, y);
                wasTop = true;
            }
        };
    }
}
