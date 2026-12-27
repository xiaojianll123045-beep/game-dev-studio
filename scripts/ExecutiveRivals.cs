using Godot;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal void FillExecutiveRivals(VBoxContainer body)
    {
        ExecText(body, BusinessText("竞品动态 · 按公开月份排序", "Rival news · By disclosure month"), true);
        var links = ExecRow(body);
        ExecAction(links, DirectoryLabel("world_dir.products"), () => ShowWorldDirectoryDesk(true));
        ExecAction(links, Loc.Tr("industry.tab.rivals"), () => ShowIndustryDesk("rivals"));
        bool canRespond = EraShowsApp("attack");
        if (canRespond) ExecAction(links, Loc.Tr("hud.attack"), () => ShowAttackPanel());

        var news = new List<(int Month, string Source, string Detail, AIStudio Studio)>();
        var studios = _competitor.Studios.ToLookup(s => CompetitorAI.IndustryStudioId(s));
        foreach (var report in ObserveCompetitorGameReleases(GameMonth).Where(r => r.CompanyId > 0)
                     .OrderByDescending(r => r.Available).ThenBy(r => r.WorkId, System.StringComparer.Ordinal).Take(16))
        {
            var studio = studios[report.StudioId].FirstOrDefault();
            var theme = report.Theme?.Name() ?? CompetitionText("undisclosed");
            news.Add((report.Available, report.StudioName,
                $"{BusinessText("发售", "Release")} · {report.Title} · {report.Genre.Name()} / {theme} · {TargetDate(report.ReleaseMonth)}", studio));
        }

        foreach (var firm in MarketRivals.Firms)
        {
            var studio = RivalStudio(firm.Name);
            if (studio == null) continue;
            var belief = ObserveCompetitorIntelligence(RivalPlayer, firm.Name);
            if (belief?.Expo is {} demo && demo.Available <= GameMonth)
                news.Add((demo.Available, firm.Name,
                    $"{BusinessText("展会样机 · 预计上市", "Demo · Estimated launch")} {TargetDate(demo.FirstLaunchMonth)} – {TargetDate(demo.LastLaunchMonth)} · {IntelFeatureName(demo.Feature)}", studio));
            if (belief?.Research is {} patent && patent.Available <= GameMonth && patent.Direction.Length > 0)
                news.Add((patent.Available, firm.Name,
                    $"{BusinessText("专利 · 研发方向", "Patent · Research direction")} {IntelTopicName(patent.Direction, "wall")} · {BusinessText("可信度", "Confidence")} {patent.DirectionConfidence:P0}", studio));
            if (belief?.Recruitment is {} jobs && jobs.Available <= GameMonth && jobs.Direction.Length > 0)
                news.Add((jobs.Available, firm.Name,
                    $"{BusinessText("招聘方向", "Recruitment")} · {IntelTopicName(jobs.Direction, "move")}", studio));
        }

        if (news.Count == 0) ExecText(body, BusinessText("暂无公开的竞品动态。", "No public rival news yet."));
        foreach (var item in news.OrderByDescending(n => n.Month).Take(16))
        {
            var card = WorkspaceUi.Card(body);
            ExecText(card, $"{TargetDate(item.Month)} · {item.Source}", true);
            ExecText(card, item.Detail);
            if (item.Studio == null) continue;
            var row = ExecRow(card);
            ExecAction(row, BusinessText("公司详情", "Company details"), () => ShowStudioMarketDetail(item.Studio));
            if (canRespond && CorpActions.Targets.Contains(item.Studio))
                ExecAction(row, BusinessText("商战反制", "Rivalry actions"), () => ShowAttackPanel(item.Studio));
        }
    }
}
