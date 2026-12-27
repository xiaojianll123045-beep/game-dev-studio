using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameDevPopup
{
    private OptionButton AddEngineChoice(Container parent, out GameEngine[] engines)
    {
        engines = _gm.Engines.Where(e => e.AvailableForNewProjects).ToArray();
        parent.AddChild(WorkspaceUi.Text(Loc.Tr("devmenu.select_engine"), 13));
        var picker = new OptionButton { Name = "ProjectEngine" };
        GameManager.StyleBusinessPicker(picker);
        for (int i = 0; i < engines.Length; i++) picker.AddItem(engines[i].Name, i);
        if (engines.Length > 0) picker.Select(0);
        else { picker.AddItem(Loc.Tr("devmenu.no_engine")); picker.Disabled = true; }
        parent.AddChild(picker);
        return picker;
    }

    private void AddComponentChoices(Container parent, List<string> selection, Action changed)
    {
        var choices = WorkspaceUi.Stack();
        choices.Hide();
        var toggle = WorkspaceUi.ActionButton(Loc.TrF("devmenu.components_title", 0, 0), () => choices.Visible = !choices.Visible);
        parent.AddChild(toggle);
        parent.AddChild(choices);
        choices.AddChild(WorkspaceUi.Text(Loc.Tr("devmenu.components_hint"), 13));
        foreach (var component in GameComponentDB.GetUnlocked(_techMgr).Where(_gm.EraComponent))
        {
            var check = new CheckBox { Text = component.Name, TooltipText = component.Description };
            Theme.StyleToggle(check);
            choices.AddChild(check);
            check.Toggled += enabled =>
            {
                if (enabled) selection.Add(component.Id);
                else selection.Remove(component.Id);
                toggle.Text = Loc.TrF("devmenu.components_title", selection.Count,
                    Mathf.RoundToInt(GameDevManager.ComponentTimePenalty(selection.Count) * 100));
                changed();
            };
        }
    }

    private static OptionButton AddPhilosophyChoice(Container parent)
    {
        var picker = new OptionButton { Name = "ProjectDesignPhilosophy", AccessibilityName = Loc.Tr("devmenu.design_philosophy") };
        GameManager.StyleBusinessPicker(picker);
        foreach (var philosophy in Enum.GetValues<DesignPhilosophy>())
        {
            string key = $"design.philosophy.{philosophy.ToString().ToLowerInvariant()}";
            picker.AddItem(Loc.Tr(key + ".name"), (int)philosophy);
            picker.SetItemTooltip(picker.ItemCount - 1, Loc.Tr(key + ".desc"));
        }
        picker.Select(0);
        picker.TooltipText = picker.GetItemTooltip(0);
        picker.ItemSelected += index => picker.TooltipText = picker.GetItemTooltip((int)index);
        parent.AddChild(picker);
        return picker;
    }

    private static OptionButton AddSequelStrategyChoice(Container parent)
    {
        var picker = new OptionButton { Name = "ProjectSequelStrategy", AccessibilityName = Loc.Tr("devmenu.sequel") };
        GameManager.StyleBusinessPicker(picker);
        picker.AddItem(Loc.Tr("ui.aggressive_title"), (int)SequelStrategy.Revolutionary);
        picker.AddItem(Loc.Tr("ui.balanced_title"), (int)SequelStrategy.Steady);
        picker.AddItem(Loc.Tr("ui.conservative_title"), (int)SequelStrategy.Conservative);
        picker.Select(2);
        parent.AddChild(picker);
        return picker;
    }
}
