using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public partial class GameManager
{
    private const int DmTrustDemoMinutes = 15;
    private const int DmTrustDemoSeats = 48;
    private const int DmTrustDemoSeatsPerClass = 16;
    private static string DmTrustNumber(int value) => value.ToString(CultureInfo.InvariantCulture);

    internal void RegisterDmTrustPublicDemo(GameProject project, int month)
    {
        if (!HasIndustryCampaign || project == null || project.IsReleased || month < 0 || month == int.MaxValue ||
            !GameDevManager.IsMarketEdition(project)) return;
        var state = DynamicMarket.Trust;
        if (state.LastFrozenMonth == int.MaxValue) return;
        int opens = Math.Max(month, state.LastFrozenMonth + 1);
        string id = DmTrust.Join("public-demo", project.DesktopId, DmTrustNumber(month));
        string economy = EconomicRegionCatalog.CanonicalEconomy(HomeEconomy);
        if (economy == null || !state.PublishedDemoIds.Add(id)) return;
        if (!state.PublicDemos.TryGetValue(opens, out var pending)) state.PublicDemos.Add(opens, pending = new());
        pending.Add(new(id, project.DesktopId, economy, project.Genre.ToString(), opens,
            DmTrust.Unit(project.EffectiveGameplayScore / 100d), DmTrust.Unit(project.StabilityScore / 100d),
            Math.Max(0, project.BugCount)));
    }

    internal void ProcessDmTrustPublicDemos(int month)
    {
        if (DynamicMarketMonth is not { } active || active.Month != month) return;
        var state = DynamicMarket.Trust;
        foreach (int opens in state.PublicDemos.Keys.TakeWhile(x => x <= month).ToArray())
        {
            foreach (var demo in state.PublicDemos[opens].OrderBy(d => d.Id, StringComparer.Ordinal))
            {
                if (demo.OpensMonth != month || _devMgr.Projects.All(p => p.ExistingDesktopId != demo.WorkId || p.IsReleased)) continue;
                RunDmTrustPublicDemo(demo, active);
            }
            state.PublicDemos.Remove(opens);
        }
    }

    private void RunDmTrustPublicDemo(DmTrustPublicDemo demo, DmCoreMonth active)
    {
        // A public demo booth provides its own device. Attendance still consumes
        // participant time, and the pre-release build is the only sampled build.
        var available = DynamicMarket.Cohorts.Groups.Where(g => g.EconomyId == demo.EconomyId &&
                DmTrust.HasId(g.ClassId)).SelectMany(g => g.Layers.Select(l => (Group: g, Layer: l)))
            .Where(p => p.Layer.Count > 0 && p.Layer.TimeMinutes >= DmTrustDemoMinutes)
            .Select(p => (p.Group, p.Layer, Rank: DmTrustDemoWord(active, demo.Id, p.Layer.Id, "attendance")))
            .OrderBy(p => p.Rank).ThenBy(p => p.Layer.Id, StringComparer.Ordinal).ToArray();
        long seats = DmTrustDemoSeats;
        var samples = new Dictionary<string, (long Attended, double Total)>(StringComparer.Ordinal);
        foreach (var (group, layer, _) in available)
        {
            if (seats == 0) break;
            // Cap one stratum per booth batch so a single large layer cannot take all seats.
            var sample = samples.GetValueOrDefault(group.ClassId);
            long count = Math.Min(Math.Min(seats, layer.Count), DmTrustDemoSeatsPerClass - sample.Attended);
            if (count <= 0) continue;
            var (played, rest) = DmCohortService.Split(layer, count, unchecked((uint)active.Seed), active.Month,
                "public-demo", 0, demo.Id);
            played.TimeMinutes -= DmTrustDemoMinutes;
            int index = group.Layers.IndexOf(layer);
            group.Layers[index] = played;
            if (rest != null) group.Layers.Add(rest);
            double observed = 0;
            double incidentRisk = DmTrust.Unit((1 - demo.Stability) * .4 + Math.Min(.35, demo.Bugs * .015));
            for (int i = 0; i < count; i++)
            {
                ulong word = DmTrustDemoWord(active, demo.Id, layer.Id, DmTrustNumber(i));
                double draw = (word >> 11) * (1d / 9007199254740992d);
                observed += draw < incidentRisk ? 0.1 : DmTrust.Unit(.75 * demo.Handling + .25 * demo.Stability);
            }
            DmCohortService.RecordUse(played, demo.CategoryId, demo.WorkId, null, active.Month,
                DmTrustDemoMinutes, observed / count);
            seats -= count;
            samples[group.ClassId] = (sample.Attended + count, sample.Total + observed);
        }
        foreach (var (audience, sample) in samples.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            var context = new DmTrustContext(audience, demo.EconomyId, demo.CategoryId);
            PublishDmTrustSignal(new(demo.Id, context, demo.WorkId, DmTrustSignalKind.Preview, active.Month,
                sample.Total / sample.Attended, sample.Attended / (double)DmTrustDemoSeats, demo.Id,
                Math.Min(active.Month, int.MaxValue - 2) + 2, sample.Attended));
        }
    }

    private static ulong DmTrustDemoWord(DmCoreMonth active, string id, string layer, string stage)
    {
        ulong value = unchecked((uint)active.Seed);
        foreach (char c in DmTrust.Join(DmTrustNumber(active.Month), id, layer, stage))
            value = IndustryReplayState.Mix(value ^ c);
        return value;
    }

    internal void RecordDmTrustReleaseAnnouncement(GameProject project, int dueMonth)
    {
        if (!HasIndustryCampaign || project == null || dueMonth <= GameMonth ||
            !GameDevManager.IsMarketEdition(project)) return;
        string economy = EconomicRegionCatalog.CanonicalEconomy(HomeEconomy);
        if (economy == null) return;
        var state = DynamicMarket.Trust;
        if (state.LastFrozenMonth == int.MaxValue) return;
        int visible = Math.Max(GameMonth, state.LastFrozenMonth + 1);
        if (visible > dueMonth) return;
        // An announcement is local to its evidenced publisher channel. Successive
        // published deadlines remain independently verifiable.
        string work = project.DesktopId;
        string id = DmTrust.Join("official-release-date", work, DmTrustNumber(dueMonth));
        var routes = DynamicMarket.Cohorts.Groups.Where(g => g.EconomyId == economy && g.Count > 0 && DmTrust.HasId(g.ClassId))
            .Select(g => g.ClassId).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal)
            .Select(x => new DmTrustRoute(new(x, economy, project.Genre.ToString()), "release-news", id, Reach: .25))
            .ToList();
        if (routes.Count > 0) state.ReleaseDates.TryAdd(id, new(id, work, ConsumerCompany(null), dueMonth, visible, routes));
    }

    internal void RecordDmTrustReleased(GameProject project)
    {
        if (HasIndustryCampaign && project != null)
            DmTrust.ResolveReleaseDates(DynamicMarket.Trust, GameMonth, project.DesktopId);
    }

    internal bool RecordDmTrustRefund(string settlementId, string workId, string categoryId, string companyId,
        string economyId, string audienceId, long creditedMinor, long originalPaidMinor)
    {
        string economy = EconomicRegionCatalog.CanonicalEconomy(economyId);
        if (!DmTrust.HasId(settlementId) || !DmTrust.HasId(audienceId) || economy == null ||
            creditedMinor <= 0 || originalPaidMinor < creditedMinor) return false;
        return RecordDmTrustService(DmTrust.Join("refund", settlementId, economy, audienceId),
            workId, categoryId, companyId, economy, audienceId, "refund",
            0.5 + 0.5 * (double)creditedMinor / originalPaidMinor, 0.1);
    }

    private void RecordDmTrustHardwareService(IndustryHardwareProduct model, FixF13RepairBatch batch,
        long units, bool recall, int incidentMonth)
    {
        if (!HasIndustryCampaign || units <= 0 || units > batch.Affected || !DmTrust.HasId(batch.Region)) return;
        bool player = Hardware.Products.Contains(model);
        var firm = player ? null : MarketRivals.Firms.Find(f => f.Manufacturing?.Models.Contains(model) == true);
        if (!player && firm == null) return;
        string work = player ? RivalHardwareId(model) : RivalRegionalModel(firm, model);
        string company = player ? PlayerTechCompany : RivalTechCompany(firm.Name);
        string id = DmTrust.Join(recall ? "hardware-recall" : "hardware-patch", work, batch.Region,
            DmTrustNumber(incidentMonth), DmTrustNumber(batch.Month), DmTrustNumber(GameMonth), DmTrustNumber(batch.RetailIndex));
        DynamicMarket.Trust.RegionalService.TryAdd(id,
            new(id, work, company, batch.Region, batch.Month, GameMonth, units, batch.Affected, recall));
    }

    private bool RecordDmTrustService(string eventId, string workId, string categoryId, string companyId,
        string economyId, string audienceId, string channel, double score, double reach)
    {
        if (!HasIndustryCampaign || EconomicRegionCatalog.CanonicalEconomy(economyId) is not { } economy ||
            !DmTrust.HasId(companyId)) return false;
        return DmTrust.Enqueue(DynamicMarket.Trust, new()
        {
            Id = eventId, WorkId = workId, SourceEconomyId = economy, ObservedMonth = GameMonth, Service = score,
            Attributions = new DmTrustAttribution[]
            {
                new(DmTrustSubjectKind.Company, companyId, DmTrustAxis.S, .7),
                new(DmTrustSubjectKind.Work, workId, DmTrustAxis.S, .3),
            },
        }, new DmTrustRoute[] { new(new(audienceId, economy, categoryId), channel, eventId, Reach: reach) });
    }
}
