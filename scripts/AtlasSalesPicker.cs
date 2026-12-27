using Godot;
using System.Collections.Generic;
using System.Linq;

public partial class GameDevPopup
{
    private void AddAtlasMarkets(GameProject project)
    {
        var parent = WorkspaceUi.Card(_content);
        string home = WorldAtlas.MarketOf(_gm.HomeEconomy);
        string required = project.Preorder?.Outstanding > 0 ? home : null;
        var status = WorkspaceUi.Text("", 14);
        parent.AddChild(status);
        var commands = new HFlowContainer();
        parent.AddChild(commands);
        var grid = new HFlowContainer { Name = "AtlasMarketPicker" };
        parent.AddChild(grid);
        var buttons = new Dictionary<string, CheckBox>();
        void SelectMarkets(string[] requested)
        {
            if (project.IsReleased) return;
            project.AtlasMarkets = AtlasSales.Selection(requested, required);
            if (project.AtlasMarkets is { Length: 0 }) project.AtlasMarkets = [home];
            var count = project.AtlasMarkets?.Length ?? buttons.Count;
            status.Text = Loc.UiText("发行市场", "Release markets") + $"  {count}/{buttons.Count}";
            foreach (var (id, box) in buttons)
            {
                bool selected = project.AtlasMarkets == null || project.AtlasMarkets.Contains(id);
                box.SetPressedNoSignal(selected);
                box.Disabled = id == required || (selected && count == 1);
            }
        }
        foreach (string market in WorldAtlas.Markets)
        {
            var box = new CheckBox { Name = "AtlasMarket_" + market, Text = WorldAtlas.Label(market) };
            box.Toggled += _ => SelectMarkets(buttons.Where(p => p.Value.ButtonPressed).Select(p => p.Key).ToArray());
            buttons.Add(market, box);
            grid.AddChild(box);
        }
        commands.AddChild(WorkspaceUi.ActionButton(Loc.UiText("全部市场", "All markets"), () => SelectMarkets(null)));
        commands.AddChild(WorkspaceUi.ActionButton(Loc.UiText("仅总部市场", "Home market only") + " · " + WorldAtlas.Label(home), () => SelectMarkets([home])));
        parent.AddChild(WorkspaceUi.Text(Loc.UiText("发售后锁定发行范围。销量仍受渠道、语言和贸易限制。",
            "Markets lock at release. Distribution, language and trade rules still apply."), 12, WorkspaceUi.Muted));
        if (required != null) parent.AddChild(WorkspaceUi.Text(Loc.UiText("已有预购，必须保留总部市场。",
            "Outstanding preorders require the home market."), 12, WorkspaceUi.Warn));
        SelectMarkets(project.AtlasMarkets);
    }
}
