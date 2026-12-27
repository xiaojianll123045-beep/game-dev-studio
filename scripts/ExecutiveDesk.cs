using Godot;
using System;

public partial class GameManager
{
    private DragPanel _executiveWindow;
    private Action<int> _renderExecutivePage;
    private Button _executiveBrief;
    private ulong _executiveBriefDue;

    private string ExecutiveSummary()
    {
        int active = 0, managed = 0, issues = 0;
        foreach (var project in _devMgr.Projects)
        {
            if (project.IsReleased || project.Phase == DevPhase.Released) continue;
            active++;
            if (!IsManaged(project)) continue;
            managed++;
            if (!string.IsNullOrWhiteSpace(project.Producer?.Issue)) issues++;
        }
        var labels = StoreexecText.Current;
        return $"{labels.Active} {active} · {labels.Managed} {managed} · {labels.Issues} {issues}";
    }

    private void BuildExecutiveBrief()
    {
        _executiveBrief = null;
        if (!ProducerAvailable) return;
        _executiveBriefDue = 0;
        var button = WorkspaceUi.ActionButton(StoreexecText.Current.Desk, () =>
        {
            if (!CanUseDeskWindows || Alive(spatialOverlay)) return;
            SetCompanyPane(0);
            ShowExecutiveDesk();
        }, true);
        _executiveBrief = button;
        button.Name = "ExecutiveBrief";
        button.ClipText = true;
        button.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _desktopBar.AddChild(button);
        var shelf = _normalShelf;
        button.Visible = shelf.Visible;
        shelf.VisibilityChanged += () => { if (Alive(button)) button.Visible = shelf.Visible; };
    }

    private void UpdateExecutiveBrief()
    {
        if (!Alive(_executiveBrief) || !_executiveBrief.Visible || !ProducerAvailable) return;
        ulong now = Time.GetTicksMsec();
        if (now < _executiveBriefDue) return;
        _executiveBriefDue = now + 750;
        string text = StoreexecText.Current.Desk + "   ·   " + ExecutiveSummary();
        if (_executiveBrief.Text != text) _executiveBrief.Text = _executiveBrief.TooltipText = text;
    }

    internal void ShowExecutiveDesk(int tab = 0)
    {
        if (!ProducerAvailable) return;
        if (Alive(_executiveWindow) && _openPanels.Contains(_executiveWindow))
        {
            RaiseManagementPanel(_executiveWindow);
            _renderExecutivePage(tab);
            return;
        }

        var labels = StoreexecText.Current;
        var window = MakeWorkspaceWindow(labels.Desk, new(936, 680), new(420, 320));
        window.Name = "ExecutiveDesk";
        var layout = WorkspaceUi.Body(window);
        var tabs = ExecRow(layout);
        var summary = ExecText(layout, "");
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, FollowFocus = true
        };
        layout.AddChild(scroll);
        // Keep existing producer routes 0..4 stable.
        string[] titles = { labels.Portfolio, labels.CashFlow, labels.Market, Loc.Tr("industry.tab.rivals"), labels.Empire,
            Loc.Tr("eco.nav.divisions"), Loc.Tr("eco.nav.chain"), Loc.Tr("eco.nav.policy"),
            Loc.Tr("eco.nav.talent"), Loc.Tr("eco.nav.compare") };
        var buttons = new Button[titles.Length];
        int current = -1;
        for (int i = 0; i < titles.Length; i++)
        {
            int index = i;
            buttons[i] = ExecAction(tabs, titles[i], () => Render(index));
            buttons[i].Name = $"ExecutiveTab{i}";
        }
        ExecAction(tabs, Loc.Tr("industry_model.history.refresh"), () => Render(current));
        var skip = ExecAction(tabs, labels.Skip, () =>
        {
            CloseManagementPanel(window);
            StartExecutiveSkip();
        });
        BusinessButtonColors(skip, DeskTeal, Colors.White);
        void Render(int requested)
        {
            int page = Math.Clamp(requested, 0, titles.Length - 1);
            if (current != page) scroll.ScrollVertical = 0;
            current = page;
            for (int i = 0; i < buttons.Length; i++)
                BusinessButtonColors(buttons[i], i == page ? DeskTeal : WorkspaceUi.Soft,
                    i == page ? Colors.White : WorkspaceUi.Ink);
            long floor = ExecutiveCashFloor();
            summary.Text = ExecutiveSummary() + $"    |    {labels.ProjectedLow} ¥{floor:N0}";
            summary.AddThemeColorOverride("font_color", floor < 0 ? new Color("a43a24") : DeskTeal);
            foreach (var child in scroll.GetChildren())
            {
                scroll.RemoveChild(child);
                child.QueueFree();
            }
            var body = WorkspaceUi.Stack(10);
            body.Name = $"ExecutivePage{page}";
            scroll.AddChild(body);
            switch (page)
            {
                case 0: FillExecutivePortfolio(body); break;
                case 1: FillExecutiveCash(body); break;
                case 2: FillEcoMarket(body); FillExecutiveMarket(body); break;
                case 3: FillExecutiveRivals(body); break;
                case 4: FillExecutiveEmpire(body); break;
                case 5: FillEcoGroup(body); break;
                case 6: FillEcoChain(body); break;
                case 7: FillEcoPolicy(body); break;
                case 8: FillEcoTalent(body); break;
                case 9: BuildEcoCompareDesk(body); break;
            }
            window.QueueWorkspaceFit();
            _executiveBriefDue = 0;
        }
        _executiveWindow = window;
        _renderExecutivePage = Render;
        window.TreeExited += () =>
        {
            if (_executiveWindow != window) return;
            _executiveWindow = null;
            _renderExecutivePage = null;
        };
        Render(tab);
    }
}
