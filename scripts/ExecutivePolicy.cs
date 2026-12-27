using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

public sealed class ProducerOrder
{
    public int Mode { get; set; }
    public int TargetMonth { get; set; }
    public int MaxBugs { get; set; }
    public int MinQuality { get; set; }
    public int LastMonth { get; set; } = -1;
    public long Budget { get; set; }
    public long Spent { get; set; }
    public bool AllowOutsource { get; set; }
    public string Issue { get; set; } = "";
    public string Report { get; set; } = "";
}

public partial class GameProject
{
    public ProducerOrder Producer { get; set; }
}

public partial class GameManager
{
    internal bool ProducerAvailable => HasIndustryCampaign && !GlobalSettings.MultiplayerCareerSaves;
    internal bool IsManaged(GameProject p) => ProducerAvailable && p?.Producer?.Mode is >= 1 and <= 3;
    internal static string ProducerName(int mode)
    {
        var labels = StoreexecText.Current;
        return mode switch { 1 => labels.Cautious, 2 => labels.Standard, 3 => labels.Flagship, _ => labels.Manual };
    }
    internal static ProducerOrder ProducerPreset(int mode) => mode switch
    {
        1 => new() { Mode = 1, MaxBugs = 6, Budget = 50000, AllowOutsource = true },
        2 => new() { Mode = 2, MinQuality = 25, MaxBugs = 3, Budget = 200000, AllowOutsource = true },
        3 => new() { Mode = 3, MinQuality = 45, MaxBugs = 0, Budget = 500000, AllowOutsource = true },
        _ => new()
    };

    internal void SetProducer(GameProject p, int mode)
    {
        if (!ProducerAvailable || p == null || p.IsReleased || mode is < 0 or > 3) return;
        if (p.Producer?.Mode == mode) return;
        var next = ProducerPreset(mode);
        next.Spent = p.Producer?.Spent ?? 0;
        next.LastMonth = p.Producer?.LastMonth ?? -1;
        next.TargetMonth = p.Producer?.TargetMonth ?? 0;
        p.Producer = next;
        if (mode != 0) RetireSprintPlanning(p);
        MarkHUDDirty();
    }

    internal GameProject ProducerExecuting { get; private set; }
    private void ProcessProducers()
    {
        if (!ProducerAvailable || _gameOver || IndustryProjectWorkBlocked || !ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem)) return;
        foreach (var p in _devMgr.Projects.Where(IsManaged).ToArray())
        {
            if (p.IsReleased) continue;
            var order = p.Producer;
            string previousIssue = order.Issue;
            ProducerExecuting = p;
            try { RunProducer(p); }
            finally { ProducerExecuting = null; }
            if (p.IsReleased || string.IsNullOrEmpty(order.Issue) || previousIssue == order.Issue) continue;
            ShowToast(p.Name + " · 需要决策", order.Issue, Colors.Orange);
            if (!IndustryHeadless) PauseIndustryClock();
        }
    }

    internal static Label ExecText(VBoxContainer body, string text, bool heading = false)
    {
        var label = WorkspaceUi.Text(text, heading ? 17 : 14, heading ? DeskSlate : null);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        if (heading) label.CustomMinimumSize = new(0, 30);
        body.AddChild(label);
        return label;
    }

    internal static Button ExecAction(Container row, string text, Action action)
    {
        var button = WorkspaceUi.ActionButton(text, action);
        row.AddChild(button);
        return button;
    }

    internal static HFlowContainer ExecRow(VBoxContainer body)
    {
        var row = new HFlowContainer();
        row.AddThemeConstantOverride("h_separation", 8);
        body.AddChild(row);
        return row;
    }
}
