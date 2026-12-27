using Godot;
using System;
using System.Linq;

internal sealed class ProjectAllocation
{
    internal static ProjectAllocation Resources() => new("ResourceAllocation", "devmenu.res_alloc",
        new[] { "review.graphics", "review.audio", "review.gameplay" }, new[] { 33, 33, 34 }, true);
    internal static ProjectAllocation Design() => new("DesignAllocation", "devmenu.design_direction",
        new[] { "design.difficulty.name", "design.freedom.name", "design.narrative.name", "design.strategy.name", "design.social.name" },
        new[] { 20, 20, 20, 20, 20 }, true);

    private readonly string _name, _heading;
    private readonly string[] _labels;
    private readonly int[] _percent;
    private bool _automatic;

    private ProjectAllocation(string name, string heading, string[] labels, int[] percent, bool automatic)
    {
        _name = name;
        _heading = heading;
        _labels = labels;
        _percent = percent;
        _automatic = automatic;
    }

    internal float this[int index] => _percent[index] / 100f;
    internal float[] Shares() => _percent.Select(p => p / 100f).ToArray();
    internal static bool ValidShares(float[] shares, int count) => shares?.Length == count &&
        shares.All(v => v is >= 0 and <= 1) && Math.Abs(shares.Sum() - 1) < .00001f;
    // Restore a successful wizard preset into a fresh, independently editable allocation.
    internal void RestoreShares(float[] shares)
    {
        if (!ValidShares(shares, _percent.Length)) return;
        var values = shares.Select(s => (int)MathF.Round(s * 100)).ToArray();
        if (values.Sum() == 100) Array.Copy(values, _percent, values.Length);
    }

    private int Total => _percent.Sum();
    internal bool IsComplete => Total == 100;
    internal string StatusText => Total switch
    {
        100 => Loc.Tr("development.allocation.ready"),
        < 100 => Loc.TrF("development.allocation.remaining", 100 - Total),
        _ => Loc.TrF("development.allocation.over", Total - 100)
    };

    private void Balance(int held = -1)
    {
        var others = Enumerable.Range(0, _percent.Length).Where(i => i != held).ToArray();
        int available = held < 0 ? 100 : 100 - _percent[held];
        int totalWeight = others.Sum(i => _percent[i]);
        int divisor = totalWeight == 0 ? others.Length : totalWeight;
        var remainders = new int[_percent.Length];
        foreach (int i in others)
        {
            int weighted = available * (totalWeight == 0 ? 1 : _percent[i]);
            _percent[i] = weighted / divisor;
            remainders[i] = weighted % divisor;
        }
        // Give leftover whole percentage points to the largest fractional shares.
        int remainder = 100 - Total;
        foreach (int i in others.OrderByDescending(i => remainders[i]).Take(remainder)) _percent[i]++;
    }

    internal static GridContainer SliderGrid()
    {
        var grid = new GridContainer { Columns = 3, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 12);
        return grid;
    }

    internal static Label AddSliderRow(GridContainer grid, string key, HSlider slider)
    {
        // Let the longest translation set the first column's minimum; only the slider expands.
        var label = WorkspaceUi.Text(Loc.Tr(key), 13);
        label.AutowrapMode = TextServer.AutowrapMode.Off;
        label.CustomMinimumSize = new(64, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        grid.AddChild(label);
        slider.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        slider.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        slider.CustomMinimumSize = new(96, 22);
        grid.AddChild(slider);
        var value = WorkspaceUi.Text("", 13);
        value.AutowrapMode = TextServer.AutowrapMode.Off;
        value.CustomMinimumSize = new(56, 0);
        value.HorizontalAlignment = HorizontalAlignment.Right;
        value.VerticalAlignment = VerticalAlignment.Center;
        grid.AddChild(value);
        return value;
    }

    internal void AddControls(Container parent, Action changed)
    {
        parent.AddChild(WorkspaceUi.HintText(Loc.Tr(_heading), Loc.Tr(_name == "DesignAllocation"
            ? "tut.tooltip.design" : "development.allocation.auto_hint"), 14));
        var automatic = new CheckBox { Name = _name + "Auto", Text = Loc.Tr("development.allocation.auto"),
            TooltipText = Loc.Tr("development.allocation.auto_hint"), ButtonPressed = _automatic };
        Theme.StyleToggle(automatic);
        automatic.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        parent.AddChild(automatic);
        var grid = SliderGrid();
        grid.Name = _name;
        parent.AddChild(grid);
        var status = WorkspaceUi.Text("", 12);
        parent.AddChild(status);
        var sliders = new HSlider[_percent.Length];
        var values = new Label[_percent.Length];
        void Refresh()
        {
            for (int i = 0; i < sliders.Length; i++)
            {
                sliders[i].SetValueNoSignal(_percent[i]);
                values[i].Text = $"{_percent[i]}%";
            }
            status.Text = StatusText;
            status.AddThemeColorOverride("font_color", IsComplete ? WorkspaceUi.Muted : WorkspaceUi.Warn);
        }
        for (int i = 0; i < _percent.Length; i++)
        {
            int index = i;
            var slider = sliders[i] = new HSlider { MinValue = 0, MaxValue = 100, Step = 1, Value = _percent[i] };
            values[i] = AddSliderRow(grid, _labels[i], slider);
            slider.ValueChanged += percent =>
            {
                _percent[index] = (int)percent;
                if (_automatic) Balance(index);
                Refresh();
                changed();
            };
        }
        automatic.Toggled += enabled =>
        {
            _automatic = enabled;
            if (enabled) Balance();
            Refresh();
            changed();
        };
        Refresh();
    }
}
