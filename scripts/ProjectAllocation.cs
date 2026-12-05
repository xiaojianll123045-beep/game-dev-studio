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

    internal void AddControls(Container parent, Action changed)
    {
        parent.AddChild(WorkspaceUi.Text(Loc.Tr(_heading), 14));
        var automatic = new CheckBox { Name = _name + "Auto", Text = Loc.Tr("development.allocation.auto"),
            TooltipText = Loc.Tr("development.allocation.auto_hint"), ButtonPressed = _automatic };
        Theme.StyleToggle(automatic);
        automatic.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        parent.AddChild(automatic);
        var grid = new GridContainer { Name = _name, Columns = 3, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 8);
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
            var label = WorkspaceUi.Text(Loc.Tr(_labels[i]), 13);
            label.AutowrapMode = TextServer.AutowrapMode.Off;
            grid.AddChild(label);
            var slider = sliders[i] = new HSlider { MinValue = 0, MaxValue = 100, Step = 1, Value = _percent[i],
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new(80, 22) };
            grid.AddChild(slider);
            var value = values[i] = WorkspaceUi.Text("", 13);
            value.AutowrapMode = TextServer.AutowrapMode.Off;
            value.CustomMinimumSize = new(48, 0);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            grid.AddChild(value);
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
