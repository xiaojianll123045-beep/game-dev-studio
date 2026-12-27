using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private string MarketTechOwner(string companyId)
    {
        if (companyId == TechAvailabilityState.PlayerCompanyId) return "0";
        var studio = companyId == null ? null : _competitor.Studios.Find(s => CompetitorAI.IndustryStudioId(s) == companyId);
        return studio == null ? null : MarketOwner(studio.Name);
    }

    private static MarketDeviceForm MarketSystemForm(string systemId, MarketDeviceForm fallback)
    {
        // lang-os §6.2 distinguishes runtime, desktop, and phone targets. Switch uses its home-console mode here.
        var entry = TechHistoryCatalog.Current.FindSystem(systemId);
        if (systemId is "IOS" or "AND") return MarketDeviceForm.Mobile;
        if (entry == null) return fallback;
        return entry.Architecture is "cartridge" or "console_runtime" or "console_system" ? MarketDeviceForm.Console : MarketDeviceForm.Computer;
    }

    private void CollectPlayerMarketLanguageProjects(List<MarketLanguageUse> projects)
    {
        foreach (var game in _devMgr.Projects.Where(p => !p.IsReleased && p.WizardPlan != null)) {
            var plan = game.WizardPlan;
            var fallback = game.PlatformTarget is { Specification: { } board } ? MarketForm(board.Form) : game.Platform switch {
                Platform.Console => MarketDeviceForm.Console, Platform.Mobile => MarketDeviceForm.Mobile, _ => MarketDeviceForm.Computer
            };
            AddProject("player-game/" + game.DesktopId, plan.LanguageId,
                plan.SystemIds.Select(id => MarketSystemForm(id, fallback)).DefaultIfEmpty(fallback));
        }
        if (_software.Current is { ProductLine: { } line } software)
            AddProject("player-software/" + software.DesktopId, line.LanguageId,
                line.Targets.Select(t => MarketSystemForm(t.SystemId, MarketDeviceForm.Computer)).DefaultIfEmpty(MarketDeviceForm.Computer));

        void AddProject(string id, string languageId, IEnumerable<MarketDeviceForm> forms)
        {
            if (!TechAvailability.IsLanguageAvailable(languageId)) return;
            var publisher = MarketTechOwner(TechAvailability.GetLanguagePublisher(languageId));
            foreach (var form in forms.Distinct()) projects.Add(new(id, languageId, publisher, HomeRegion, form));
        }
    }

    private IEnumerable<MarketCatalogProduct> MarketTechCatalog()
    {
        foreach (var game in _devMgr.ReleasedGameSources())
            if (game.WizardPlan?.SystemIds is { Length: > 0 } ids)
                yield return new("player-game/" + game.DesktopId, game.ReleaseReviewScore / (double)GameProject.MaxScore, ids);
        foreach (var software in _software.Library)
            if (software.ProductLine is { Retired: false } line)
                yield return new("player-software/" + software.Plan.DesktopId, software.Rating / 100d,
                    line.SupportedSystems.Select(s => s.SystemId).ToArray());
        foreach (var software in RivalSoftwareReleases())
            if (software.Release.ProductLine is { Retired: false } line)
                yield return new("rival-software/" + software.CompanyId + "/" + software.Release.Plan.DesktopId,
                    software.Release.Rating / 100d, line.SupportedSystems.Select(s => s.SystemId).ToArray());
    }
}
