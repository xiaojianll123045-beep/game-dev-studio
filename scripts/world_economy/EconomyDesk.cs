using System;
using System.Collections.Immutable;
using System.Linq;
using WorldEconomy;

public partial class GameManager
{
    private void PublishEconomicNews(MonthClose close, ImmutableArray<RegisteredShock> scenarioEvents)
    {
        if (_competitor == null) return;
        string service = FinanceDate(close.Next.OriginYear, close.Next.Closed);
        foreach (var region in close.Regions) {
            foreach (var episode in region.Crises) {
                if (episode.Transition is not ("enter" or "leave")) continue;
                bool entering = episode.Transition == "enter";
                string topic = EconomicEpisodeName(episode.Next.Kind);
                string area = Loc.Tr("opening.area." + region.Next.Area);
                string headline = Loc.TrF(entering ? "world_economy.news.episode_begin" : "world_economy.news.episode_end", area, topic);
                string period = service;
                string detail = Loc.Tr(entering ? "world_economy.news.episode_begin_detail" : "world_economy.news.episode_end_detail");
                if (!entering && episode.EpisodeStart is int start) {
                    string began = FinanceDate(close.Next.OriginYear, start);
                    period = $"{began} – {period}";
                }
                _competitor.PushNews("📊", headline, $"{period} · {detail}", entering ? WorkspaceUi.Warn : WorkspaceUi.Accent);
            }
        }
        foreach (var fact in close.Facts) {
            string source = scenarioEvents.First(row => row.Fact.Id == fact.Id).Source;
            string detail = $"{fact.Effective:yyyy-MM-dd} · {Loc.Tr("opening.area." + fact.Origin)} · {source}";
            _competitor.PushNews("📰", EconomicFactName(fact.Id), detail, WorkspaceUi.Accent);
        }
    }

    private void PublishEconomicIncident(EconomyIncident incident)
    {
        if (_competitor == null) return;
        string key = incident.Kind == EconomyIncidentKind.Tariff ? "world_economy.tax.customs" : "world_economy.incident.fire";
        _competitor.PushNews("📰", Loc.TrF("world_economy.news.episode_begin",Loc.Tr("opening.area." + incident.Area),Loc.Tr(key)),
            $"{incident.Impact:P0} · {incident.Until - incident.Start} {Loc.Tr("loan.months_left")}", WorkspaceUi.Warn);
    }

    private void PublishEconomicWarning(RegisteredShock warning)
    {
        if (_competitor == null) return;
        decimal exposure = warning.Exposure[EconomyHome];
        string severity = Loc.Tr(exposure <= 1m / 3 ? "mod_risk.low" : exposure <= 2m / 3 ? "mod_risk.medium" : "mod_risk.high");
        string area = Loc.Tr("opening.area." + EconomyHome);
        _competitor.PushNews("📰", Loc.Tr("world_economy.news.warning"),
            $"{EconomicFactName(warning.Fact.Id)} · {area} · {severity} · {warning.WarningSource}", WorkspaceUi.Warn);
    }

    private static string EconomicFactName(string id)
    {
        string key = "world_economy.history." + id;
        return Loc.HasKey(key) ? Loc.Tr(key) : id.Replace('_', ' ');
    }

    private static string EconomicEpisodeName(Imbalance kind) => kind switch {
        Imbalance.ExcessCapacity => Loc.Tr("world_economy.episode.excess_capacity"),
        Imbalance.CreditDefaults => Loc.Tr("world_economy.episode.credit_defaults"),
        Imbalance.OfficeVacancy => Loc.Tr("world_economy.episode.office_vacancy"),
        Imbalance.Recession => Loc.Tr("world_economy.episode.recession"),
        Imbalance.Shakeout => Loc.Tr("world_economy.episode.shakeout"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
