using System.Linq;
using Godot;

public partial class GameManager
{
    internal void FillExecutivePortfolio(VBoxContainer body)
    {
        var teams = _teamMgr.Teams;
        var active = _devMgr.Projects.Where(p => !p.IsReleased)
            .OrderByDescending(p => !string.IsNullOrWhiteSpace(p.Producer?.Issue))
            .ThenByDescending(GameDevManager.NeedsPlaytestReview).ToArray();
        ExecText(body, BusinessText("在研项目", "In development") + $" · {active.Length}", true);
        foreach (var project in active)
        {
            var card = WorkspaceUi.Card(body);
            var team = teams.FirstOrDefault(t => t.CurrentProject == project);
            var order = project.Producer;
            string phase = project.StagePlan?.Title ?? project.Phase.Name();
            ExecText(card, $"{GameTitles.DisplayName(project)} · {phase} · {team?.Name ?? BusinessText("未分队", "Unassigned")}", true);
            ExecText(card, $"{project.DevProgress:P0} · Bug {project.BugCount} · {ProducerName(order?.Mode ?? 0)}");
            if (IsManaged(project) && order != null)
                ExecText(card, BusinessText("追加支出", "Extra spending") + $" ¥{order.Spent:N0} / ¥{order.Budget:N0}");
            if (!string.IsNullOrWhiteSpace(order?.Report)) ExecText(card, order.Report);
            if (!string.IsNullOrWhiteSpace(order?.Issue)) ExecText(card, BusinessText("待处理 · ", "Needs attention · ") + order.Issue);
            string action = project.Phase == DevPhase.Planning ? DeskText("assign") :
                GameDevManager.NeedsPlaytestReview(project) ? DeskText("review") :
                GameDevManager.IsReleaseCandidate(project) ? DeskText("release") : DeskText("inspect");
            ExecAction(ExecRow(card), action, () => OpenProjectWorkspace(project));
        }

        int idle = _teamMgr.GetIdleEmployees().Count;
        int available = teams.Count(_devMgr.CanTakeProject);
        ExecText(body, Loc.TrF("loc.dynamic.14", available, idle), true);
        if (teams.Count(t => t.Members.Count > 0) < 2)
            ExecText(body, BusinessText("第二队可独立接单或开发。招募员工后用未分队员工组队，已有空队可直接分配成员。",
                "Recruit staff and form a second team or fill an empty one to run contracts or development in parallel."));
        var staff = ExecRow(body);
        ExecAction(staff, BusinessText("招聘", "Recruit"), ShowRecruitPanel);
        ExecAction(staff, BusinessText("未分队员工组队", "Form team with unassigned staff"),
            () => ShowTeamNameDialog(includeUnassigned: true)).Disabled = idle == 0;
        ExecAction(staff, BusinessText("团队管理", "Teams"), ShowTeamPanel);
        ExecAction(staff, BusinessText("新游戏立项", "New game"), OpenDeskProjectWizard);

        var lines = ExecRow(body);
        ExecAction(lines, BusinessText("承接外包", "Take contracts"), ShowContractsPanel);
        ExecAction(lines, BusinessText("发行中心", "Publishing"), () =>
        {
            _openPopup?.Close();
            _openPopup = new DevMenu(this);
            _openPopup.RenderPublishingCenter();
        });
        if (HasIndustryCampaign) ExecAction(lines, DistributionTitle, ShowIndustryDistribution);
        ExecAction(lines, BusinessText("科研", "Research"), ShowTeamResearchDesk);
        ExecAction(lines, BusinessText("软件工作台", "Software studio"), ShowSoftwareDesk);
        FillExecutiveContract(body);

        ExecText(body, BusinessText("IP 经营 · 累计到账", "IP portfolio · Lifetime receipts"), true);
        // A released title may appear in both lists. Use the rights catalogue for identity and lineage.
        var releases = CatalogueWorks().Where(p => p.IsReleased && p.PostRelease != PostReleaseType.ConsoleHardware).ToArray();
        if (releases.Length == 0)
            ExecText(body, BusinessText("发售后可在这里调价、移植或开发 DLC。", "After launch, manage prices, ports and DLC here."));
        foreach (var family in releases.GroupBy(CatalogueFamily).OrderByDescending(group => group.Sum(p => (double)p.Revenue)))
        {
            var origin = CatalogueOrigin(family.First());
            string name = family.Select(p => p.IPName).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? GameTitles.DisplayName(origin);
            var card = WorkspaceUi.Card(body);
            ExecText(card, $"{name} · ¥{family.Sum(p => (double)p.Revenue):N0}", true);
            foreach (var game in family.OrderByDescending(p => p.OriginalReleaseMonth))
            {
                ExecText(card, $"{GameTitles.DisplayName(game)} · {ProjectKind(game.PostRelease)} · ¥{game.Revenue:N0}");
                bool market = GameDevManager.IsMarketEdition(game);
                bool pricing = _devMgr.GetReleasePricing(game) != null;
                if (!market && !pricing) continue;
                var row = ExecRow(card);
                if (pricing) ExecAction(row, BusinessText("调价", "Pricing"), () => OpenReleasePricing(game));
                if (market) ExecAction(row, BusinessText("运营 · 移植 / DLC / 更新", "Manage · Ports / DLC / Updates"),
                    () => OpenProduct("game:" + game.DesktopId));
            }
        }
    }
}
