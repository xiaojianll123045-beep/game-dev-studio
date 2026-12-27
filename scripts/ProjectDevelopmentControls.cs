using Godot;
using System;
using System.Linq;

internal sealed record ProjectAllocationChange(int Month, float[] Resources, float[] Design)
{
    internal bool Valid => ProjectAllocation.ValidShares(Resources, 3) && ProjectAllocation.ValidShares(Design, 5);

    internal static float[] Redistribute(float[] values, int selected, float share)
    {
        var updated = (float[])values.Clone();
        float others = values.Where((_, index) => index != selected).Sum();
        for (int index = 0; index < values.Length; index++)
            updated[index] = index == selected ? share : (1 - share) * (others > 0 ? values[index] / others : 1f / (values.Length - 1));
        return updated;
    }
}

public partial class GameProject
{
    internal ProjectAllocationChange PendingAllocation { get; set; }

    internal void ApplyAllocation(int month)
    {
        if (PendingAllocation is not { Valid: true } next || month < next.Month) return;
        BudgetGraphics = next.Resources[0];
        BudgetAudio = next.Resources[1];
        BudgetGameplay = next.Resources[2];
        CreditDesignDirection(DevProgress);
        DesignProfile = next.Design;
        PendingAllocation = null;
    }
}

public partial class GameDevPopup
{
    private void AddDevelopmentAllocation(GameProject project)
    {
        if (project.IsReleased || project.Phase != DevPhase.Developing) return;
        var current = project.PendingAllocation;
        float[] resources = current?.Resources ?? [project.BudgetGraphics, project.BudgetAudio, project.BudgetGameplay];
        if (!ProjectAllocation.ValidShares(resources, 3)) resources = ProjectAllocation.Resources().Shares();
        float[] design = current?.Design ?? project.DesignProfile;
        if (!ProjectAllocation.ValidShares(design, 5)) design = ProjectAllocation.Design().Shares();

        var card = WorkspaceUi.Card(_content);
        var apply = WorkspaceUi.ActionButton(Loc.Tr("ui.confirm"), () =>
        {
            if (project.IsReleased || project.Phase != DevPhase.Developing) return;
            project.PendingAllocation = new(_gm.GameMonth + 1, resources, design);
            RenderStep3_Status();
        });
        apply.Disabled = true;
        AddGroup("DevelopmentResourceAllocation", "devmenu.res_alloc",
            ["review.graphics", "review.audio", "review.gameplay"], () => resources, changed => resources = changed);
        AddGroup("DevelopmentDesignAllocation", "devmenu.design_direction",
            ["design.difficulty.name", "design.freedom.name", "design.narrative.name", "design.strategy.name", "design.social.name"],
            () => design, changed => design = changed);
        card.AddChild(apply);

        void AddGroup(string name, string title, string[] labels, Func<float[]> read, Action<float[]> write)
        {
            card.AddChild(WorkspaceUi.Text(Loc.Tr(title), 14));
            var grid = ProjectAllocation.SliderGrid();
            card.AddChild(grid);
            var sliders = new HSlider[labels.Length];
            var percentages = new Label[labels.Length];
            for (int index = 0; index < labels.Length; index++)
            {
                int held = index;
                var slider = sliders[index] = new HSlider { Name = name + index, MaxValue = 100, Step = 1 };
                percentages[index] = ProjectAllocation.AddSliderRow(grid, labels[index], slider);
                slider.ValueChanged += percent =>
                {
                    write(ProjectAllocationChange.Redistribute(read(), held, (float)percent / 100));
                    Refresh();
                    apply.Disabled = false;
                };
            }
            Refresh();

            void Refresh()
            {
                var values = read();
                for (int index = 0; index < values.Length; index++)
                {
                    sliders[index].SetValueNoSignal(values[index] * 100);
                    percentages[index].Text = values[index].ToString("P0");
                }
            }
        }
    }
}

public partial class Team
{
    internal void AddProductionSlider(Container parent)
    {
        var label = WorkspaceUi.Text(StoreTeamText.Production((1 - ProdSlider) * 100, ProdSlider * 100), 13);
        var slider = new HSlider { Name = "TeamProductionSlider", MaxValue = 100, Step = 1, Value = ProdSlider * 100,
            TooltipText = Loc.Tr("dev.prod_hint") };
        slider.ValueChanged += value =>
        {
            ProdSlider = (float)value / 100;
            label.Text = StoreTeamText.Production(100 - value, value);
        };
        parent.AddChild(label);
        parent.AddChild(slider);
    }
}
