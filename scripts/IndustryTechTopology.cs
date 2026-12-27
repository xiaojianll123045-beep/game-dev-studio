using System;
using System.Linq;
using System.Collections.Generic;
using Godot;

public partial class GameManager
{
    private static string BlueprintText(string zh, string en) => Loc.UiText(zh, en);

    private void BuildTechnologyTopology(Container parent, Node desk)
    {
        BuildWorldTechnologyView(WorkspaceUi.Card(parent),desk);
    }

    private void BuildWorldTechnologyView(VBoxContainer box, Node desk)
    {
        WorkspaceUi.Heading(box, TopologyText("comparison"));
        var groups = WorkspaceUi.Actions(); box.AddChild(groups);
        var group = new ButtonGroup();
        string branch = desk.GetMeta("tech_branch", "all").AsString();
        string company = desk.GetMeta("tech_company", "").AsString();
        var picker = new OptionButton { Name = "TopologyCompany", FitToLongestItem = false,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AccessibilityName = TopologyText("company_positions") };
        Theme.StyleOptionButton(picker);
        box.AddChild(picker);
        var nodes = WorkspaceUi.Stack(6); box.AddChild(nodes);
        void Branch(string id, string title)
        {
            var button = WorkspaceUi.ActionButton(title, () => {
                branch = id; desk.SetMeta("tech_branch", id); Draw();
            });
            button.Name = "TechBranch_" + id; button.ToggleMode = true; button.ButtonGroup = group;
            button.ButtonPressed = branch == id; groups.AddChild(button);
        }
        Branch("all", TopologyText("catalog"));
        Branch("engineering", BlueprintText("工程路线", "Engineering"));
        Branch("kernel", BlueprintText("操作系统", "Operating system"));
        Branch("walls", BlueprintText("四堵终局墙", "Endgame walls"));
        picker.ItemSelected += index => {
            company = picker.GetItemMetadata((int)index).AsString(); desk.SetMeta("tech_company", company); Draw();
        };
        IReadOnlyList<WorldTechEvidence> rendered = null;
        void Draw()
        {
            var state = WorldTechnology;
            rendered = state.ToSave().Evidence;
            var definitions = TopologyDefinitions();
            var names = TopologyCompanyNames(out var current);
            picker.Clear();
            picker.AddItem(TopologyText("world")); picker.SetItemMetadata(0, "");
            if (!current.Contains(company)) company = "";
            foreach (var id in current.OrderBy(id => id != PlayerTechCompany).ThenBy(id => names[id], StringComparer.CurrentCulture)) {
                int count = state.UsableTechIds(id).Count(tech => definitions.ContainsKey(tech) && state.IsAvailable(tech));
                picker.AddItem(TopologyText("position", names[id], count));
                int index = picker.ItemCount - 1; picker.SetItemMetadata(index, id);
                if (company == id) picker.Select(index);
            }
            var focus = nodes.GetViewport()?.GuiGetFocusOwner();
            string focusedRow = focus != null && focus.GetParent() == nodes ? focus.Name.ToString() : null;
            WorkspaceUi.Clear(nodes);
            DrawTopologySelection(nodes, branch, company, state, definitions, names, rendered);
            if (focusedRow != null) nodes.GetNodeOrNull<Control>(focusedRow)?.GrabFocus();
        }
        Draw();
        // Receipts can settle within a month, before the chronicle's next monthly redraw.
        var refresh = new Timer { WaitTime = .35, Autostart = true };
        box.AddChild(refresh);
        refresh.Timeout += () => {
            if (box.IsVisibleInTree() && !picker.GetPopup().Visible && !WorkspaceUi.HasPendingButtonPress(box) &&
                !ReferenceEquals(rendered, WorldTechnology.ToSave().Evidence)) Draw();
        };
    }

    private void DrawTopologySelection(VBoxContainer nodes, string branch, string company, WorldTechState state,
        Dictionary<string, WorldTechDefinition> definitions, Dictionary<string, string> names, IReadOnlyList<WorldTechEvidence> rendered)
    {
        var visible = definitions.Values.Where(d => branch switch {
            "engineering" => d.Id.StartsWith("industry.wall.", StringComparison.Ordinal) || TechRoadmap.ByRoute.ContainsKey(d.Id),
            "kernel" => d.Domain != "mod" && (d.Id.StartsWith("os.", StringComparison.Ordinal) || d.Id is "industry.wall.graphics_api" or "industry.wall.address64"),
            "walls" => d.Id.StartsWith("frontier.wall.", StringComparison.Ordinal),
            _ => true
        });
        var records = rendered.Where(r => r.CompanyId == company).ToLookup(r => r.TechId, StringComparer.Ordinal);
        if (company.Length > 0) visible = visible.Where(d => records.Contains(d.Id));
        var transfers = (Industry.PoachingResearchCredits ?? Enumerable.Empty<WorldTechPoachingCredit>())
            .Where(c => c.Buyer == company).ToDictionary(c => PoachingReceiptId(c.Seller, c.Buyer, c.EmployeeId, c.Month), StringComparer.Ordinal);
        var rows = visible.ToArray();
        if (branch == "walls") nodes.AddChild(WorkspaceUi.Text(BlueprintText("研究团队", "Research staff") + $"  {FrontierAvailableResearchers:0.##} / {FrontierConfig.MinResearchers}  ↓", 14));
        if (rows.Length == 0) { nodes.AddChild(WorkspaceUi.Text(TopologyText("empty"), 14, WorkspaceUi.Muted)); return; }
        if (branch == "kernel") DrawKernelConnections(nodes, rows, state, definitions);
        foreach (var domain in rows.GroupBy(d => d.Domain)) {
            if (branch == "all") WorkspaceUi.Heading(nodes, TopologyText("domain." + domain.Key));
            foreach (var def in domain) DrawWorldTechRow(nodes, branch, company, def, state, definitions, names, records[def.Id], transfers);
        }
    }

    private void DrawWorldTechRow(VBoxContainer nodes, string branch, string company, WorldTechDefinition def, WorldTechState state,
        Dictionary<string, WorldTechDefinition> definitions, Dictionary<string, string> names, IEnumerable<WorldTechEvidence> records,
        Dictionary<string, WorldTechPoachingCredit> transfers)
    {
        bool available = state.IsAvailable(def.Id);
        var origin = available ? state.FirstEvidence(def.Id) : null;
        string detail = TopologyPrerequisites(def, definitions, state);
        if (available)
            detail += "\n" + TopologyText("origin", TopologyEvidence(def, origin, names));
        if (company.Length > 0) {
            foreach (var row in records.Where(r => r != origin)
                         .OrderBy(r => r.Month).ThenBy(r => r.EvidenceId, StringComparer.Ordinal)
                         .DistinctBy(r => (r.Kind, r.Source, r.SourceCompanyId, TransferId: r.Source == PoachingEvidenceSource ? r.EvidenceId : null))) {
                if (!available && row.Kind != WorldTechEvidenceKind.PartialProgress) continue;
                detail += "\n" + (row.Source == PoachingEvidenceSource && transfers.TryGetValue(row.EvidenceId, out var credit)
                    ? PoachingReceiptText(credit, names) : TopologyEvidence(def, row, names, available));
            }
        }
        bool working = (company.Length == 0 || company == PlayerTechCompany) && TopologyResearchActive(def.Id);
        string status = TopologyText(available ? "available" : "locked");
        if (company.Length > 0) status += " · " + TopologyText(state.CanUse(company, def.Id) ? "held" : "partial");
        if (working) status += " · " + BlueprintText("推进中", "In progress");
        if (company.Length == 0 || company == PlayerTechCompany) {
            string research = TopologyProjectDetail(branch, def.Id);
            if (research.Length > 0) detail += "\n" + research;
        }
        AddTopologyNode(nodes, TopologyNodeName(def.Id), TopologyTitle(def), status, detail, available, working);
    }

    private string TopologyProjectDetail(string branch, string id)
    {
        if (branch == "engineering" && id.StartsWith("industry.wall.", StringComparison.Ordinal)) {
            string wall = id[14..];
            if (IndustryTech.ActiveRouteId is { Length: > 0 } route && TechRoadmap.ByRoute.TryGetValue(route, out var proposal) && proposal.Id == wall)
                return IndustryTech.RoutePortfolioWork == null ? TechFormat("underway",TechText("route."+route),IndustryTech.RemainingRouteMonths)
                    : DescribeResearchForecast(PreviewResearchPortfolio().Close.Domains.First(d=>d.DomainId==PortfolioRouteDomain(TechRoadmap.Route(route))));
            if (wall == IndustryTech.NextWallId) return TechFormat("headroom", TechText("proposal." + wall), IndustryTech.WallProgress, TechRoadmap.ProposalThreshold);
        }
        if (branch == "walls" && id.StartsWith("frontier.wall.", StringComparison.Ordinal)) {
            string wall = id[14..];
            string readiness = FrontierText("readiness", IndustryWallReadiness(wall), FrontierConfig.FrontierThreshold, FrontierText("depends." + wall));
            if (FrontierProject(wall) is { } project && project.Stage != IndustryFrontierStage.Shipped)
                readiness += " · " + FrontierText("route." + project.Route) + " · " + FrontierText("stage." + project.Stage.ToString().ToLowerInvariant());
            return readiness;
        }
        if (branch == "kernel" && HardwareEngineeringBalance.Nodes.Value.FirstOrDefault(n => id == "os." + n.Id) is { } node)
            return TopologyText("hardware", OsText("cap." + node.Cap));
        return "";
    }

    private bool TopologyResearchActive(string id) =>
        id == "os." + Engineering.ResearchId && Engineering.ResearchDue >= 0 ||
        IndustryTech.ActiveRouteId is { Length: > 0 } route && TechRoadmap.ByRoute.TryGetValue(route, out var proposal) &&
            (id == "industry.wall." + proposal.Id || id == TechRoadmap.DisplayRoute(route)) ||
        Frontiers.Active is { Length: > 0 } wall && id == "frontier.wall." + wall &&
            FrontierProject(wall) is { } project && project.LastFundedMonth == GameMonth &&
            project.Stage is not (IndustryFrontierStage.Shipped or IndustryFrontierStage.Proven);

    private static string TopologyNodeName(string id)
    {
        if (id.StartsWith("industry.wall.", StringComparison.Ordinal)) return "Engineering_" + id[14..];
        if (id.StartsWith("frontier.wall.", StringComparison.Ordinal)) return "Frontier_" + id[14..];
        if (id.StartsWith("os.", StringComparison.Ordinal)) return "Kernel_" + id[3..];
        return "Technology_" + id.ValidateNodeName();
    }

    private static void DrawKernelConnections(VBoxContainer parent, WorldTechDefinition[] rows, WorldTechState state,
        Dictionary<string, WorldTechDefinition> definitions)
    {
        var graph = WorkspaceUi.Stack(18); graph.Name = "KernelConnections"; parent.AddChild(graph);
        var chips = new Dictionary<string, Label>();
        var shown = rows.ToDictionary(d => d.Id);
        var depths = new Dictionary<string, int>();
        int Depth(WorldTechDefinition d) {
            if (!depths.TryGetValue(d.Id, out int depth))
                depths[d.Id] = depth = d.Prerequisites.Where(shown.ContainsKey).Select(p => Depth(shown[p]) + 1).DefaultIfEmpty(0).Max();
            return depth;
        }
        foreach (var layer in rows.GroupBy(Depth).OrderBy(g => g.Key)) {
            var tier = WorkspaceUi.Actions(); graph.AddChild(tier);
            foreach (var def in layer) {
                bool available = state.IsAvailable(def.Id);
                string title = TopologyTitle(def);
                var chip = WorkspaceUi.Text(title.Split(" · ")[0], 13, available ? WorkspaceUi.Accent : WorkspaceUi.Muted);
                chip.Name = "Graph_" + TopologyNodeName(def.Id);
                chip.SetMeta("available", available);
                chip.SetMeta("prerequisites", string.Join(",", def.Prerequisites));
                chip.AutowrapMode = TextServer.AutowrapMode.Off;
                chip.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                var fill = Theme.Panel(available ? WorkspaceUi.Soft : WorkspaceUi.Paper, WorkspaceUi.Muted, 5, 1);
                fill.ContentMarginLeft = fill.ContentMarginRight = 6; fill.ContentMarginTop = fill.ContentMarginBottom = 3;
                chip.AddThemeStyleboxOverride("normal", fill); tier.AddChild(chip);
                chip.CustomMinimumSize = new(Mathf.Min(185, 14 + chip.GetThemeFont("font").GetStringSize(chip.Text, fontSize: 13).X), 24);
                chip.TooltipText = chip.AccessibilityName = title + " · " + TopologyPrerequisites(def, definitions, state);
                chip.MouseFilter = Control.MouseFilterEnum.Pass; chip.ItemRectChanged += graph.QueueRedraw; chips.Add(def.Id, chip);
            }
        }
        graph.Draw += () => {
            foreach (var def in rows) foreach (var id in def.Prerequisites) {
                if (!chips.TryGetValue(id, out var from)) continue;
                var to = chips[def.Id];
                var a = from.GlobalPosition - graph.GlobalPosition + new Vector2(from.Size.X / 2, from.Size.Y);
                var b = to.GlobalPosition - graph.GlobalPosition + new Vector2(to.Size.X / 2, 0);
                graph.DrawPolyline([a, new(a.X, b.Y - 7), new(b.X, b.Y - 7), b], WorkspaceUi.Muted, 1.5f, true);
            }
        };
    }

    private static void AddTopologyNode(Container parent, string id, string title, string status, string dependency, bool known, bool active)
    {
        var row = new HBoxContainer { Name = id, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            FocusMode = Control.FocusModeEnum.All, MouseFilter = Control.MouseFilterEnum.Pass,
            AccessibilityName = title + " · " + status, AccessibilityDescription = dependency, TooltipText = dependency };
        parent.AddChild(row);
        var glyph = new Control { CustomMinimumSize = new(24, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddChild(glyph);
        var ink = known ? WorkspaceUi.Accent : WorkspaceUi.Muted;
        glyph.Draw += () => {
            var junction = new Vector2(5, 12); var dot = new Vector2(16, 12);
            glyph.DrawLine(new(5, 0), new(5, glyph.Size.Y), new Color("d7dfd8"), 2);
            glyph.DrawLine(junction, dot, ink, 1.5f); glyph.DrawCircle(dot, 4, ink, known, known ? -1 : 1.5f, true);
            if (active) glyph.DrawArc(dot, 7, 0, Mathf.Tau, 20, ink, 1.5f, true);
        };
        if (active) {
            var tween = glyph.CreateTween().SetLoops();
            tween.TweenProperty(glyph, "modulate:a", .48f, .9);
            tween.TweenProperty(glyph, "modulate:a", 1f, .9);
        }
        var copy = WorkspaceUi.Stack(1); row.AddChild(copy);
        copy.MouseFilter = Control.MouseFilterEnum.Ignore;
        var heading = WorkspaceUi.Text(row.AccessibilityName, 14, ink); copy.AddChild(heading);
        var text = WorkspaceUi.Text(dependency, 12, WorkspaceUi.Muted); copy.AddChild(text);
        heading.MouseFilter = text.MouseFilter = Control.MouseFilterEnum.Ignore;
        row.Draw += () => { if (row.HasFocus()) row.DrawRect(new Rect2(Vector2.One, row.Size - Vector2.One * 2), WorkspaceUi.Accent, false, 1); };
        row.FocusEntered += row.QueueRedraw; row.FocusExited += row.QueueRedraw;
    }
}
