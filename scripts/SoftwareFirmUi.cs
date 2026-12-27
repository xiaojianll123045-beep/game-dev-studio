using Godot;
using System.Linq;

public partial class GameManager
{
    private bool IsSoftwareSpecialist(AIStudio studio) => studio != null && HasIndustryCampaign &&
        PopulationCompany(studio.Name) is { Asset: "software" } company &&
        CompetitorOperatesDepartment(company.Id, EmpireKind.Software) &&
        !CompetitorOperatesDepartment(company.Id, EmpireKind.Games);

    private void DrawCompanySoftware(VBoxContainer body, AIStudio studio, bool specialist)
    {
        // Use the original developer, including archived titles. Market channels can change hands.
        string owner = studio == null ? null : WorldStudioId(studio.Name, studio.FoundedMonth);
        var portfolio = studio == null ? _software.Library.AsEnumerable() : _rivalProductResearch.SoftwareLibrary
            .Where(entry => entry.CompanyId == owner).Select(entry => entry.Release);
        var titles = portfolio.OrderByDescending(r => r.Plan.LaunchDay).ToArray();
        int developing = studio == null ? (_software.Current == null ? 0 : 1) + _side.Jobs.Count(j => j.ProductPlan != null)
            : ActiveRivalProductResearch().Count(p => p.CompanyId == owner && p.Kind == RivalProductKind.Software && p.Software != null);
        if (!specialist && titles.Length == 0 && developing == 0) return;

        var card = WorkspaceUi.Card(body);
        card.Name = "CompanySoftwarePortfolio";
        string heading = BusinessText("已发行软件", "Published software");
        if (specialist) heading = DirectoryKind("specialist") + " · " + heading;
        card.AddChild(WorkspaceUi.Text($"{heading} · {titles.Length:N0}", 16));
        if (developing > 0)
            card.AddChild(WorkspaceUi.Text($"{Loc.Tr("dev.dev_in_progress")} {DirectoryKind("software")} × {developing:N0}", 13, DeskTeal));
        foreach (var release in titles.Take(8))
        {
            var plan = release.Plan;
            string platform = release.ProductLine?.SupportedSystems is { Count: > 0 } systems
                ? string.Join(", ", systems.Select(U04SystemName)) : SoftwarePlatformName(plan.Platform);
            string metric = plan.Mode == SoftwareMode.Buyout
                ? $"{Loc.Tr("ui.sales")} {release.Orders - release.Refunds:N0}"
                : $"{DirectoryUnit("active_users")} {release.Active:N0}";
            bool archived = studio?.IsOperating == false || release.ProductLine?.Retired == true || release.F09ServiceEnded ||
                IndustryServiceLifeSoftwareEnded(WorldDirectorySoftwareDesktopId(plan));
            card.AddChild(WorkspaceUi.Text($"{plan.Name} · {SoftwareCategoryName(plan)}", 14));
            card.AddChild(WorkspaceUi.Text($"{platform} · {metric} · {DirectoryStatus(archived ? "archived" : "on_sale")}",
                13, archived ? WorkspaceUi.Muted : DeskTeal));
        }
    }
}
