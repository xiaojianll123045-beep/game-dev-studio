using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private ScrollContainer _studioProjectCards;
    private VBoxContainer _studioCardList;
    private Control _studioCardRail;
    private ulong _studioCardRefreshAt;
    private readonly Dictionary<string, StudioCard> _studioCards = new();
    private readonly HashSet<string> _foldedStudioCards = new();

    private sealed class StudioCard
    {
        internal GameProject Project;
        internal PanelContainer Panel;
        internal Label Title, Phase, Percent, Context, Status;
        internal ProgressBar Progress;
        internal Button Action;
    }

    private void BuildStudioProjectCards(Control rail)
    {
        _studioCards.Clear();
        _studioCardRefreshAt = 0;
        _studioCardRail = rail;
        _studioProjectCards = new ScrollContainer
        {
            Name = "StudioProjectCards", Visible = false, FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _desktopShell.AddChild(_studioProjectCards);
        _studioCardList = WorkspaceUi.Stack(9);
        _studioCardList.Name = "Cards";
        _studioCardList.MouseFilter = Control.MouseFilterEnum.Ignore;
        _studioCardList.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _studioProjectCards.AddChild(_studioCardList);
    }

    private void RefreshStudioProjectCards()
    {
        var scroll = _studioProjectCards;
        if (!Alive(scroll) || !Alive(_studioCardRail)) return;
        if (!_companyStatus.Visible || Alive(spatialOverlay))
        {
            scroll.Hide();
            return;
        }

        ulong now = Time.GetTicksMsec();
        if (now >= _studioCardRefreshAt)
        {
            _studioCardRefreshAt = now + 150;
            var active = new HashSet<string>();
            foreach (var p in _devMgr.Projects)
            {
                if (p.IsReleased || p.Phase == DevPhase.Released) continue;
                // Reading DesktopId can allocate a replay ID in legacy projects.
                string id = p.ExistingDesktopId ?? "legacy_" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(p);
                active.Add(id);
                if (!_studioCards.TryGetValue(id, out var card))
                {
                    // A legacy project may acquire a persistent ID while its card is folded.
                    var previous = _studioCards.FirstOrDefault(pair => pair.Value.Project == p).Key;
                    if (previous != null && _foldedStudioCards.Contains(previous)) _foldedStudioCards.Add(id);
                    _studioCards[id] = card = CreateStudioCard(id);
                }
                card.Project = p;
                UpdateStudioCard(card, p);
                if (card.Panel.GetParent() == null) _studioCardList.AddChild(card.Panel);
            }
            foreach (var (id, card) in _studioCards.ToArray())
            {
                if (active.Contains(id)) continue;
                card.Panel.Hide();
                card.Panel.QueueFree();
                _studioCards.Remove(id);
                _foldedStudioCards.Remove(id);
            }
        }

        float top = _companyStatus.GetRect().End.Y + 28;
        float bottom = _desktopBar.Position.Y + _studioCardRail.Position.Y - 12;
        if (_commandPanel.Visible) bottom = Math.Min(bottom, _desktopBar.Position.Y + _commandPanel.Position.Y - 10);
        float width = Math.Min(_desktopShell.Size.X - 20, Math.Clamp(_desktopShell.Size.X * .23f, 260, 392));
        float height = bottom - top;
        scroll.Visible = _studioCards.Count > 0 && height >= 64 && width >= 180;
        if (!scroll.Visible) return;
        scroll.Position = new(10, top);
        scroll.Size = new(width, height);
        // Only a scrollable list needs wheel input over its content.
        scroll.MouseFilter = scroll.GetVScrollBar().Visible ? Control.MouseFilterEnum.Pass : Control.MouseFilterEnum.Ignore;
    }

    private StudioCard CreateStudioCard(string id)
    {
        const Control.MouseFilterEnum ignore = Control.MouseFilterEnum.Ignore;
        var card = new StudioCard();
        card.Panel = new PanelContainer { Name = "ProjectCard_" + id, MouseFilter = ignore };
        var paper = Theme.Panel(WorkspaceUi.Paper, WorkspaceUi.Accent, 8, 1);
        paper.SetContentMarginAll(11);
        paper.BorderWidthLeft = 4;
        card.Panel.AddThemeStyleboxOverride("panel", paper);
        var stack = WorkspaceUi.Stack(5);
        stack.MouseFilter = ignore;
        card.Panel.AddChild(stack);

        Label Line(Container parent, string name, int size, Color ink, int lines = 1)
        {
            var label = WorkspaceUi.Text("", size, ink);
            label.Name = name;
            label.MouseFilter = ignore;
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.CustomMinimumSize = new(0, size + 8);
            if (lines == 1) label.AutowrapMode = TextServer.AutowrapMode.Off;
            label.MaxLinesVisible = lines;
            parent.AddChild(label);
            return label;
        }

        var header = new HBoxContainer { MouseFilter = ignore };
        stack.AddChild(header);
        card.Title = Line(header, "Title", 18, WorkspaceUi.Ink, 2);
        var details = WorkspaceUi.Stack(5);
        details.Name = "Details";
        details.MouseFilter = ignore;
        details.Visible = !_foldedStudioCards.Contains(id);
        var fold = new Button { Name = "Fold", CustomMinimumSize = new(32, 30) };
        WorkspaceUi.ButtonStyle(fold, false, false);
        void SetArrow() => fold.Text = details.Visible ? "▾" : Loc.IsRTL ? "◂" : "▸";
        SetArrow();
        fold.Pressed += () =>
        {
            details.Visible = !details.Visible;
            if (details.Visible) _foldedStudioCards.Remove(id); else _foldedStudioCards.Add(id);
            SetArrow();
        };
        header.AddChild(fold);
        var summary = new HBoxContainer { MouseFilter = ignore };
        stack.AddChild(summary);
        card.Phase = Line(summary, "Phase", 15, DeskTeal, 2);
        card.Percent = Line(summary, "Percent", 15, DeskTeal);
        card.Percent.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        card.Percent.ClipText = false;
        card.Progress = WorkspaceUi.Progress(0);
        card.Progress.Name = "Progress";
        stack.AddChild(card.Progress);
        stack.AddChild(details);
        card.Context = Line(details, "Context", 13, WorkspaceUi.Muted, 2);
        card.Status = Line(details, "Status", 14, WorkspaceUi.Ink, 3);
        card.Action = WorkspaceUi.ActionButton("", () =>
        {
            var project = card.Project;
            if (!CanUseDeskWindows || Alive(spatialOverlay) || project.IsReleased ||
                project.Phase == DevPhase.Released || !_devMgr.Projects.Contains(project)) return;
            OpenProjectWorkspace(project);
        }, primary: true);
        card.Action.Name = "Action";
        card.Action.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        details.AddChild(card.Action);
        return card;
    }

    private void UpdateStudioCard(StudioCard card, GameProject p)
    {
        card.Title.Text = GameTitles.DisplayName(p);
        var team = GameDevManager.ProductionTeam(p);
        card.Context.Text = ProjectContext(p) + (team == null ? "" : $" · {team.Name} ({team.Members.Count})");
        var plan = p.StagePlan;
        double ratio = p.DevProgress;
        string phase = p.Phase.Name();
        string status, action;
        if (plan != null)
        {
            phase = plan.Title;
            int total = GameDevManager.PlanningWork(p);
            ratio = (plan.WorkDone + plan.WorkCredit) / total;
            action = plan.PlannerId == 0 ? Loc.Tr("stage_plan.open") : DeskText("inspect");
            status = Loc.Tr("stage_plan.choose");
            if (plan.WorkDone >= total) status = Loc.Tr("stage_plan.wait_build");
            else if (plan.PlannerId != 0)
            {
                var owner = _empMgr.Employees.Find(e => e.Id == plan.PlannerId);
                string name = plan.PlannerId < 0 ? Loc.Tr("stage_plan.contractor") : owner?.DisplayName;
                int days = GameDevManager.PlanningDays(p, owner);
                status = owner != null && GameDevManager.AwayFromPlanning(owner) ? Loc.TrF("stage_plan.on_leave", name) :
                    days < 0 || string.IsNullOrEmpty(name) ? Loc.Tr("stage_plan.no_staff") : Loc.TrF("stage_plan.eta", name, days);
            }
        }
        else
        {
            bool review = GameDevManager.NeedsPlaytestReview(p);
            action = DeskText(IsManaged(p) ? "inspect" : p.Phase == DevPhase.Planning ? "assign" :
                review ? "review" : GameDevManager.IsReleaseCandidate(p) ? "release" : "inspect");
            status = review ? DeskText("review_note") : p.Phase switch
            {
                DevPhase.Planning => DeskText("assign_note"),
                DevPhase.Marketing => Loc.TrF("desk.marketing", p.MarketingSprintSpent, p.MarketingSprintMonths, p.MarketingHype),
                DevPhase.Developing => Loc.TrF("desk.progress", p.DevProgress * 100, p.BugCount, p.BaseQualityScore),
                _ => Loc.TrF("desk.release_note", p.BugCount, p.BaseQualityScore)
            };
            if (p.Blueprint?.Prototype is { Phase: PrototypePhase.Review or PrototypePhase.Redesign } prototype)
            {
                phase = EngineeringText.Get("prototype");
                action = DeskText("inspect");
                status = prototype.Phase == PrototypePhase.Review
                    ? EngineeringText.Get("review", prototype.Confidence, prototype.Gate, prototype.Crew)
                    : EngineeringText.Get("wait", Math.Max(0, prototype.ResumeMonth - GameMonth), prototype.SunkBudget);
            }
        }
        double percent = Math.Clamp(ratio, 0, 1) * 100;
        card.Phase.Text = phase;
        card.Percent.Text = plan != null ? $"{percent:F0}%" : Loc.TrF("dev.ro_progress", percent);
        card.Progress.Value = percent;
        card.Status.Text = status;
        card.Action.Text = action;
        card.Action.TooltipText = card.Title.Text + " · " + action;
    }
}
