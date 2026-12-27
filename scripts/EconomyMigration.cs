using System;
using System.Linq;

public partial class GameManager
{
    private static void MigrateLegacyEconomyIncidents(IndustryCampaignData state, int month)
    {
        if (state.Crisis == null) return;
        var incidents = state.Crisis.ScheduledIncidents().Where(incident => MacroKinds.Contains(incident.Kind)).ToArray();
        if (incidents.Length == 0) return;
        var book = state.Economy ??= new() { FirstObserved = Math.Max(1, month + 1) };
        foreach (var incident in incidents)
            if (!book.LegacyIncidents.Contains(incident)) book.LegacyIncidents.Add(incident);
        if (incidents.Contains(state.Crisis.Incident)) state.Crisis.Incident = null;
        if (incidents.Contains(state.Crisis.ConcurrentIncident)) state.Crisis.ConcurrentIncident = null;
        if (state.Crisis.Incident == null && state.Crisis.ConcurrentIncident != null)
        {
            state.Crisis.Incident = state.Crisis.ConcurrentIncident;
            state.Crisis.ConcurrentIncident = null;
        }
    }

    private bool LegacyEconomyIncidentActive(string kind) => HasIndustryCampaign &&
        Industry.Economy?.LegacyIncidents.Any(incident => incident.Kind == kind && IsActiveShock(incident)) == true;
}
