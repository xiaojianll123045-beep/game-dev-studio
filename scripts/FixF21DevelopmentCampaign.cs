using System;
using System.Linq;

public partial class GameManager
{
    private FixF21DevelopmentLedger F21DevelopmentBook(AIStudio studio) =>
        studio == null ? Kernel.Finance.Development : studio.FinanceBook?.Development;

    private void F21AttributeDevelopment(AIStudio studio, string id, int month, double cost)
    {
        if (!HasIndustryCampaign || cost <= 0 || string.IsNullOrEmpty(id)) return;
        string region = studio == null ? HomeRegion : BankArea(studio.Name).ToString();
        if (F21TaxPolicy(region, month).CapitalizeDevelopment) F21DevelopmentBook(studio)?.Attribute(id, cost);
    }

    private void F21AttributeSoftware(SoftwareProject plan, int stage, int month, double labor, AIStudio studio = null)
    {
        if (plan?.ProductLine != null && stage >= 1) F21AttributeDevelopment(studio, plan.DesktopId, month, labor);
    }

    internal void F21AttributeGame(GameProject game, double labor)
    {
        if (GameDevManager.UsesFullProduction(game)) F21AttributeDevelopment(null, "game/" + game.DesktopId, KernelNextBookMonth, labor);
    }

    internal void F21AttributeRivalGame(AIStudio studio, AIStudio.AIGameRelease game, double labor) =>
        F21AttributeDevelopment(studio, "game/" + CompetitorAI.GetRivalWorkId(studio, game), StudioPostingMonth, labor);

    private bool F21PayPlayerMask(IndustryChipProject project, double cost)
    {
        if (!HardwareSpend(cost, "engineering", project.Spec.Name)) return false;
        F21RecordResearch(null, project.Id, (decimal)cost);
        F21AttributeDevelopment(null, "chip/" + project.Id, KernelNextBookMonth, cost);
        return true;
    }

    private bool F21PayRivalMask(AIStudio studio, IndustryChipProject project, double cost)
    {
        if (!TrySpendRivalResearch(studio, (decimal)cost, project.Id)) return false;
        F21RecordResearch(studio, project.Id, (decimal)cost);
        F21AttributeDevelopment(studio, "chip/" + project.Id, StudioPostingMonth, cost);
        return true;
    }

    private static string F21OsDevelopmentId(OsWorkRequest request) => request.Kind switch {
        OsWorkKind.InitialRelease => "os/" + request.ProductId,
        OsWorkKind.MajorVersion => "os-upgrade/" + request.WorkId,
        _ => null
    };

    private FixF21DevelopmentPeriod F21CloseDevelopment(int month, AIStudio studio = null)
    {
        var book = F21DevelopmentBook(studio);
        if (book.Assets.Count == 0 && book.Abandoned.Count == 0) return new();
        string owner = studio == null ? null : CompetitorAI.IndustryStudioId(studio);
        var released = studio == null ? _software.Library : _rivalProductResearch.SoftwareLibrary.Where(r => r.CompanyId == owner).Select(r => r.Release);
        var byProduct = released.ToLookup(r => r.Plan.DesktopId, StringComparer.Ordinal);
        return book.Close(month, FixF21TaxPolicy.DevelopmentLife, id => {
            if (id.StartsWith("chip/", StringComparison.Ordinal)) {
                var chip = HardwareDevelopment.Chips.Find(p => p.Id == id[5..] && p.Spec.OwnerId == TechParty(studio));
                return (chip != null, chip?.PublishedMonth);
            }
            if (id.StartsWith("board/", StringComparison.Ordinal)) {
                var system = HardwareDevelopment.Systems.Find(p => p.Id == id[6..] && p.OwnerId == PlayerTechCompany);
                var model = Hardware.Products.Find(p => p.Id == system?.ProductId);
                return (system != null && (model == null || !model.Retired), model is { Retired: false } ? model.LaunchMonth : null);
            }
            if (id.StartsWith("os-upgrade/", StringComparison.Ordinal)) {
                string workId = id[11..];
                string companyId = owner ?? ProductResearchCompany;
                var version = OsProjects.Products.Where(p => p.CompanyId == companyId).SelectMany(p => p.Versions)
                    .FirstOrDefault(v => v.DevelopmentWorkId == workId);
                return (OsProjects.FollowUps.Any(w => w.CompanyId == companyId && w.Id == workId), version?.ReleasedMonth);
            }
            if (id.StartsWith("os/", StringComparison.Ordinal)) {
                var project = OsProjects.Projects.Find(p => p.Id == id[3..] && p.CompanyId == (owner ?? ProductResearchCompany));
                var product = OsProjects.FindProduct(id[3..]);
                return (project is { Status: OsProjectStatus.InDevelopment }, product?.Versions.FirstOrDefault()?.ReleasedMonth);
            }
            if (id.StartsWith("language/", StringComparison.Ordinal)) {
                var project = LanguageResearch.Projects.FirstOrDefault(p => p.Id == id[9..] && p.CompanyId == (owner ?? ProductResearchCompany));
                int? ready = project?.State == LanguageResearchState.Completed
                    ? Math.Max(1, (project.CompletedYear - CampaignStartYear) * 12 + project.CompletedMonth - 1) : null;
                return (project?.IsActive == true, ready);
            }
            if (id.StartsWith("game/", StringComparison.Ordinal)) {
                string key = id[5..];
                if (studio == null) {
                    var game = _devMgr.ReleasedGameSources().FirstOrDefault(p => p.DesktopId == key);
                    return (_devMgr.Projects.Any(p => !p.IsReleased && p.DesktopId == key), game?.OriginalReleaseMonth);
                }
                var gameRelease = studio.Releases.FindIndex(g => CompetitorAI.GetRivalWorkId(studio, g) == key);
                return (_competitor.UpcomingReleases.Any(r => r.studio == studio && CompetitorAI.GetRivalWorkId(studio, r.game) == key),
                    gameRelease < 0 ? null : studio.Releases[gameRelease].ReleaseMonth);
            }
            var work = byProduct[id].FirstOrDefault();
            if (work is { ProductLine.Retired: false }) return (true, Math.Max(1, PostingMonth(work.Plan.LaunchDay) + 1));
            bool active = studio == null ? _software.Current?.DesktopId == id || _side.Shelf.Any(p => p.DesktopId == id) :
                _rivalProductResearch.Active.Any(p => p.CompanyId == owner && p.Software?.DesktopId == id);
            return (active, null);
        });
    }
}
