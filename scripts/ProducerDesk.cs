using Godot;
using System;

public partial class GameManager
{
    internal bool ProducerChoiceAvailable => ProducerAvailable && GetNodeOrNull<TutorialManager>("TutorialManager")?.Active != true;

    internal bool CanEditProducer(GameProject p) => ProducerChoiceAvailable && p is { IsReleased: false } &&
        GameDevManager.UsesFullProduction(p) && !Gov.DelegatedProjects.Contains(p.DesktopId);

    private static string PermitMoney(long amount) => string.Format(U01Numbers.Culture, Loc.Tr("ui.money"), amount);

    internal string ProducerCashForecast(long upfront, long monthly = 0)
    {
        long floor = ExecutiveCashFloor(upfront, monthly);
        var text = StoreprodText.Current;
        return $"{text.Forecast} {PermitMoney(floor)}" + (floor < 0 ? " · " + text.Shortfall : "");
    }

    private static string PermitSummary(ProducerOrder order) =>
        $"{StoreprodText.Current.Quality} ≥ {order.MinQuality} · {StoreprodText.Current.Bugs} ≤ {order.MaxBugs} · {StoreprodText.Current.ExtraCap} {PermitMoney(order.Budget)} · " +
        (order.AllowOutsource ? StoreprodText.Current.AllowOutsource : StoreprodText.Current.InHouse);

    internal static void AddProducerChoice(VBoxContainer body, int current, Action<int> select)
    {
        var picker = new OptionButton { AccessibilityName = StoreprodText.Current.Permit };
        for (int i = 0; i <= 3; i++) picker.AddItem(StoreexecText.Current.Producer + " · " + ProducerName(i), i);
        picker.Select(current);
        body.AddChild(picker);
        var hint = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        body.AddChild(hint);
        void Preview(int mode) => hint.Text = mode == 0 ? StoreprodText.Current.SelfManage : PermitSummary(ProducerPreset(mode));
        Preview(current);
        picker.ItemSelected += index => { Preview((int)index); select((int)index); };
    }

    internal void AddProducerPermit(VBoxContainer body, GameProject project, Action refresh)
    {
        if (!CanEditProducer(project)) return;
        var card = WorkspaceUi.Card(body, WorkspaceUi.Soft);
        int mode = project.Producer?.Mode ?? 0;
        var text = StoreprodText.Current;
        ExecText(card, text.Permit, true);
        var row = ExecRow(card);
        for (int i = 0; i <= 3; i++)
        {
            int choice = i;
            ExecAction(row, ProducerName(i), () =>
            {
                if (!CanEditProducer(project)) return;
                SetProducer(project, choice);
                refresh();
            }).Disabled = choice == mode;
        }
        if (mode == 0 || project.Producer is not { } order) return;
        if (!string.IsNullOrWhiteSpace(order.Issue)) card.AddChild(WorkspaceUi.Text(order.Issue, 14, WorkspaceUi.Warn));
        if (!string.IsNullOrWhiteSpace(order.Report)) ExecText(card, order.Report);
        if (project.Phase == DevPhase.Planning) ExecText(card, text.Waiting);
        var limits = ExecRow(card);
        void Number(string title, double value, double min, double max, Action<double> change)
        {
            var group = new VBoxContainer();
            limits.AddChild(group);
            group.AddChild(WorkspaceUi.Text(title, 13));
            var input = new SpinBox { MinValue = min, MaxValue = Math.Max(max, value), Value = value,
                Step = 1, AccessibilityName = title, CustomMinimumSize = new Vector2(130, 0) };
            StyleBusinessNumber(input);
            group.AddChild(input);
            input.ValueChanged += v =>
            {
                if (CanEditProducer(project) && project.Producer == order) change(v);
            };
        }
        Number(text.Schedule, Math.Max(0, order.TargetMonth - GameMonth), 0, 120,
            v => order.TargetMonth = v == 0 ? 0 : GameMonth + (int)v);
        Number(text.ExtraCap, Math.Max(order.Spent, order.Budget), order.Spent, 999999999999, v => order.Budget = Math.Max(order.Spent, (long)v));
        Number(text.Quality + " ≥", order.MinQuality, 0, 100, v => order.MinQuality = (int)v);
        Number(text.Bugs + " ≤", order.MaxBugs, 0, 9999, v => order.MaxBugs = (int)v);
        var actions = ExecRow(card);
        var outsource = new CheckBox { Text = text.AllowOutsource, ButtonPressed = order.AllowOutsource };
        actions.AddChild(outsource);
        outsource.Toggled += enabled =>
        {
            if (CanEditProducer(project) && project.Producer == order) order.AllowOutsource = enabled;
        };
        ExecText(card, string.Format(text.Spent, PermitMoney(order.Spent)));
    }
}
