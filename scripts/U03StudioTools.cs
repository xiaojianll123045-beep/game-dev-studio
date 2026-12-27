using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private void U03CompanyPartnership(Container card, int id, string company)
    {
        if (id != 0 && !ModAPI.IsFeatureEnabled(ModAPI.Features.PublishingSystem)) return;
        card.AddChild(WorkspaceUi.ActionButton(Loc.Tr(id == 0 ? "r2.u03.seed" : "r2.u03.framework"), () => {
            _openPopup?.Close();
            _openPopup = new DevMenu(this);
            _openPopup.U03OpenCompany(id == 0 ? null : company);
        }));
    }

    internal F07MiddlewareProduct[] U03PlayerComponents() => Industry.F07Middleware.Where(p => p.Company == PlayerTechCompany).ToArray();
}

public partial class DevMenu
{
    internal void U03OpenCompany(string name)
    {
        InitPanel("devmenu.dev_center");
        if (name == null) U03Seed(); else U03Framework(name);
    }

    private static string U03Component(string kind) => Loc.Tr(kind switch {
        "physics" => "synergy.physics", "audio" => "career.axis.audio_design", "network" => "panel.tech_network", _ => "tech.2d_v1"
    });

    private void U03Middleware() => U03Page("u03_middleware", U03Text("middleware"), RenderEngineBiz, body => {
        var kinds = FixF07Economy.Rules.Middleware;
        var languages = _gm.TechAvailability.AvailableLanguageIds
            .Where(id => _gm.TechAvailability.IsLanguageDeployedBy(GameManager.PlayerTechCompany, id))
            .Select(id => (Id: id, Label: _gm.LanguageResearch.Supplement.FindPublishedLanguage(id)?.Plan?.Name ??
                (TechHistoryCatalog.Current.FindLanguage(id) is { } entry ? Loc.Tr(entry.NameKey) : id)))
            .OrderBy(l => l.Label).ToArray();
        var systems = _gm.TechAvailability.AvailableSystemIds.OrderBy(U03System).ToArray();
        Action update = null;
        var kind = U03Pick(body, kinds.Select(k => U03Component(k.Id)), () => update?.Invoke());
        var language = U03Pick(body, languages.Select(l => l.Label), () => update?.Invoke());
        var system = U03Pick(body, systems.Select(U03System), () => update?.Invoke());
        update = U03Offer(body, () => {
            var category = kinds.ElementAtOrDefault(kind.Selected)?.Id;
            var lang = languages.ElementAtOrDefault(language.Selected).Id;
            var target = systems.ElementAtOrDefault(system.Selected);
            var q = _gm.PreviewMiddlewareDevelopmentForTarget(category, lang, target);
            return new(Loc.TrF("development.project.followup_quote", q.Cost, q.Months), q.Reason, () =>
                _gm.PreviewMiddlewareDevelopmentForTarget(category, lang, target) == q && _gm.TryStartMiddlewareDevelopmentForTarget(category, lang, target));
        }, U03Middleware);
        foreach (var component in _gm.U03PlayerComponents())
            body.AddChild(WorkspaceUi.Text(U03Component(component.Kind) + " · " + (component.RemainingWork > 0 ? $"{U03Text("work")} {component.RemainingWork}" : Loc.Tr("devmenu.status_ready"))));
    });
}
