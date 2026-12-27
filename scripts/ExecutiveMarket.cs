using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    internal string ReleaseWindowText(int month, GameGenre genre)
    {
        var quote = _calSys.PreviewGameReleaseWindow(month, genre);
        var slot = quote.Slot;
        return $"{CommissionDate(month)} · {Loc.Tr(slot.SeasonKey)} · " +
            Loc.TrF("loc.dynamic.13", slot.SalesMultiplier, slot.MarketingCostMultiplier, slot.CompetitorCount, quote.Announced.Length) +
            string.Concat(quote.Announced.Select(x => $"\n    {x.Studio} · {x.Title}"));
    }

    internal void FillExecutiveMarket(VBoxContainer body)
    {
        ExecText(body, BusinessText("区域需求与发行准入", "Regional demand and publishing access"), true);
        foreach (string region in RegionalMarket.Regions.OrderByDescending(GameRegionEconomy))
        {
            string access = GameRegionAccess(F02Player, region, GameMonth)
                ? BusinessText("渠道开放", "Open") : BusinessText("渠道受限", "Restricted");
            ExecText(body, $"{U01RegionName(region)} · ×{GameRegionEconomy(region):0.00} · {access}");
        }
        ExecAction(ExecRow(body), BusinessText("市场顾问", "Market advisor"), ShowDesktopMarketAdvisor);

        ExecText(body, BusinessText("当前市场趋势", "Current market trends"), true);
        if (_trendMgr.ActiveTrends.Count == 0 && _trendMgr.HypeCycles.Count == 0)
            ExecText(body, Loc.Tr("development.forecast.calm"));
        foreach (var trend in _trendMgr.ActiveTrends)
            ExecText(body, $"{trend.Name} · {trend.Description}");
        foreach (var cycle in _trendMgr.HypeCycles.OrderByDescending(x => x.Popularity))
        {
            string topic = cycle.Genre?.Name() ?? cycle.Theme?.Name();
            if (topic != null) ExecText(body, $"{topic} · {cycle.PopularityLabel}");
        }

        ExecText(body, BusinessText("发售档期 · 从本月起 12 个月", "Release calendar · 12 months from now"), true);
        ExecText(body, BusinessText("选择类型查看已公布的同类竞品。撞档数量仅供参考，未公布的作品仍可能加入。",
            "Select a genre to see announced rivals. Further releases may be announced."));
        var picker = new OptionButton { Name = "ExecutiveMarketGenre" };
        StyleBusinessPicker(picker);
        var genres = Enum.GetValues<GameGenre>();
        foreach (var genre in genres) picker.AddItem(genre.Name());
        picker.Select(0);
        var row = ExecRow(body);
        row.AddChild(picker);
        var months = Enumerable.Range(0, 12).Select(_ => ExecText(body, "")).ToArray();
        void Refresh()
        {
            for (int i = 0; i < months.Length; i++)
                months[i].Text = ReleaseWindowText(GameMonth + i, genres[picker.Selected]);
        }
        picker.ItemSelected += _ => Refresh();
        Refresh();
        foreach (var game in _devMgr.Projects.Where(_devMgr.CanDelayRelease))
        {
            ExecAction(row, $"{Loc.Tr("proj.delay_title")} · {game.Name}", () => OpenReleaseDelayDialog(game, () =>
            {
                if (GodotObject.IsInstanceValid(row) && row.IsInsideTree()) Refresh();
            }));
        }
    }
}
