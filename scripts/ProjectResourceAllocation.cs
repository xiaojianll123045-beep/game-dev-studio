using Godot;
using System;

internal sealed class ProjectResourceAllocation
{
    private static readonly string[] Labels = { "review.graphics", "review.audio", "review.gameplay" };
    private readonly int[] _percent = { 33, 33, 34 };

    internal float Graphics => _percent[0] / 100f;
    internal float Audio => _percent[1] / 100f;
    internal float Gameplay => _percent[2] / 100f;
    private int Total => _percent[0] + _percent[1] + _percent[2];
    internal bool IsComplete => Total == 100;

    internal string StatusText => Total switch
    {
        100 => Loc.Tr("development.allocation.ready"),
        < 100 => Loc.TrF("development.allocation.remaining", 100 - Total),
        _ => Loc.TrF("development.allocation.over", Total - 100)
    };

    internal void AddControls(Container parent, Action changed)
    {
        parent.AddChild(WorkspaceUi.Text(Loc.Tr("devmenu.res_alloc"), 14));
        var grid = new GridContainer { Name = "ResourceAllocation", Columns = 3, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 8);
        parent.AddChild(grid);
        var status = WorkspaceUi.Text("", 12);
        parent.AddChild(status);

        void UpdateStatus()
        {
            status.Text = StatusText;
            status.AddThemeColorOverride("font_color", IsComplete ? WorkspaceUi.Muted : WorkspaceUi.Warn);
        }

        for (int i = 0; i < Labels.Length; i++)
        {
            int index = i;
            var label = WorkspaceUi.Text(Loc.Tr(Labels[i]), 13);
            label.AutowrapMode = TextServer.AutowrapMode.Off;
            grid.AddChild(label);
            var slider = new HSlider { MinValue = 0, MaxValue = 100, Step = 1, Value = _percent[i],
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new(80, 22) };
            grid.AddChild(slider);
            var value = WorkspaceUi.Text($"{_percent[i]}%", 13);
            value.AutowrapMode = TextServer.AutowrapMode.Off;
            value.CustomMinimumSize = new(48, 0);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            grid.AddChild(value);
            slider.ValueChanged += percent =>
            {
                _percent[index] = (int)percent;
                value.Text = $"{_percent[index]}%";
                UpdateStatus();
                changed();
            };
        }
        UpdateStatus();
    }
}
