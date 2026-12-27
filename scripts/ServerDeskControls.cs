using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class ServerManager
{
    private static Button DeskButton(Container parent, string name, string caption, Action onPress, Func<bool> active, bool primary = false)
    {
        var button = WorkspaceUi.ActionButton(caption, () => { if (active()) onPress(); }, primary);
        button.Name = name;
        button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        parent.AddChild(button);
        return button;
    }

    private static void AddFeeBreakdown(Container section, string name, int baseFee, int usageFee)
    {
        var label = WorkspaceUi.Text($"{ServerText("base")}  ¥{baseFee:N0}   +   {ServerText("usage")}  ¥{usageFee:N0}");
        label.Name = name;
        section.AddChild(label);
    }

    private void AddReductionControls(Container section, Func<bool> active, Action refresh)
    {
        if (HasNoServer) return;
        var preview = WorkspaceUi.Stack();
        void Choose(ServerTier target, string name, string caption)
        {
            DeskButton(section, name, caption, () =>
            {
                if (QuoteTierReduction(target) is not { } quote) { refresh(); return; }
                WorkspaceUi.Clear(preview);
                preview.AddChild(WorkspaceUi.Title(caption, size: "section"));
                var detail = WorkspaceUi.Text($"{ServerText("refund")}  ¥{quote.Recovery:N0} · {Loc.Tr("server.capacity")}  {quote.Capacity:N0}");
                detail.Name = "ReductionQuote";
                preview.AddChild(detail);
                if (target == ServerTier.None) preview.AddChild(WorkspaceUi.Text(ServerText("retire_hint")));
                if (CurrentDemand > quote.Capacity) preview.AddChild(WorkspaceUi.Text(ServerText("overload")));
                var confirm = DeskButton(preview, "ConfirmReduction", Loc.Tr("ui.confirm"), () =>
                {
                    if (Equals(QuoteTierReduction(target), quote))
                    {
                        if (target == ServerTier.None) RetireServer();
                        else DowngradeServer();
                    }
                    refresh();
                }, active, primary: true);
                DeskButton(preview, "CancelReduction", Loc.Tr("ui.cancel"), () =>
                {
                    WorkspaceUi.Clear(preview);
                    section.GetNode<Button>(name).GrabFocus();
                }, active);
                confirm.GrabFocus();
            }, active);
        }
        var previous = ServerData.PreviousTier(CurrentTier);
        if (previous > ServerTier.None)
            Choose(previous, "PreviewDowngrade", ServerText("downgrade", ServerData.GetTierName(previous)));
        Choose(ServerTier.None, "PreviewRetirement", ServerText("retire"));
        section.AddChild(preview);
    }

    private void AddBatchControls(Container section, ServerDeskGame[] games, HashSet<GameProject> selected,
        OnlineBatchResult? batchResult, Action<OnlineBatchResult> report, Func<bool> active, Action refresh)
    {
        var all = new CheckBox { Name = "SelectAllTitles", Text = ServerText("select_all"), AutowrapMode = TextServer.AutowrapMode.WordSmart };
        section.AddChild(all);
        var choices = new List<CheckBox>();
        for (int i = 0; i < games.Length; i++)
        {
            var game = games[i].Game;
            var choice = new CheckBox { Name = "SelectTitle" + i, Text = GameTitles.DisplayName(game),
                ButtonPressed = selected.Contains(game), AutowrapMode = TextServer.AutowrapMode.WordSmart };
            section.AddChild(choice);
            choices.Add(choice);
        }
        var count = WorkspaceUi.Text("");
        section.AddChild(count);
        void Apply(bool enabled)
        {
            var result = SetOnlineBatch(selected.ToArray(), enabled);
            report(result);
            refresh();
        }
        var start = DeskButton(section, "BatchEnable", ServerText("batch_on"), () => Apply(true), active);
        var stop = DeskButton(section, "BatchDisable", ServerText("batch_off"), () => Apply(false), active);
        if (batchResult is { } last)
        {
            var feedback = WorkspaceUi.Text(ServerText("changed", last.Changed) + " · " + ServerText("skipped", last.Unchanged, last.Ineligible));
            feedback.Name = "BatchResult";
            section.AddChild(feedback);
        }
        void UpdateSelection()
        {
            all.SetPressedNoSignal(selected.Count == games.Length);
            count.Text = ServerText("selected", selected.Count);
            start.Disabled = !games.Any(row => selected.Contains(row.Game) && !row.Hosted && row.CanEnable);
            stop.Disabled = !games.Any(row => selected.Contains(row.Game) && row.Hosted);
        }
        for (int i = 0; i < games.Length; i++)
        {
            var game = games[i].Game;
            choices[i].Toggled += on =>
            {
                if (on) selected.Add(game); else selected.Remove(game);
                UpdateSelection();
            };
        }
        all.Toggled += on =>
        {
            selected.Clear();
            if (on) selected.UnionWith(games.Select(row => row.Game));
            foreach (var choice in choices) choice.SetPressedNoSignal(on);
            UpdateSelection();
        };
        UpdateSelection();
    }

    private static void AddOperationsControls(Container section, int index, GameProject game, LiveOpsSystem.OperationsQuote current,
        LiveOpsSystem ops, Func<bool> active, Action refresh)
    {
        WorkspaceUi.Heading(section, ServerText("ops"), $"{ServerText("scale")}  {current.ScalePercent}%");
        var levels = WorkspaceUi.Actions();
        section.AddChild(levels);
        var group = new ButtonGroup();
        int selectedScale = current.ScalePercent;
        var detail = WorkspaceUi.Text("");
        detail.Name = "OperatingQuote" + index;
        section.AddChild(detail);
        var apply = DeskButton(section, "ApplyOperatingScale" + index, ServerText("apply"), () =>
        {
            ops.SetOperatingScale(game, selectedScale);
            refresh();
        }, active);
        void Preview()
        {
            var quote = ops.GetOperationsQuote(game, selectedScale);
            apply.Disabled = quote == null || selectedScale == current.ScalePercent;
            detail.Text = quote is { } q ? $"{ServerText("recurring")}  ¥{q.RecurringCost:N0} · {ServerText("committed")}  ¥{q.ActionCost:N0}\n{ServerText("planned")}  ¥{q.Cost:N0} · {Loc.Tr("news.revenue")}  ¥{q.Income:N0}" : "";
        }
        foreach (int percent in LiveOpsSystem.OperatingScales)
        {
            var level = new CheckBox { Name = $"OperatingScale{index}_{percent}", Text = $"{percent}%",
                ButtonGroup = group, ButtonPressed = percent == selectedScale };
            level.Toggled += pressed =>
            {
                if (!pressed) return;
                selectedScale = percent;
                Preview();
            };
            levels.AddChild(level);
        }
        Preview();
    }
}
