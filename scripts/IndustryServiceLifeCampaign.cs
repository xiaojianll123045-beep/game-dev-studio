using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class IndustryCampaignData
{
    public IndustryServiceLifeBook ServiceLife { get; set; } = new();
}

public partial class GameManager
{
    private IndustryServiceLifeBook ServiceBook => Industry.ServiceLife;
    internal static void ValidateIndustryServiceLife(IndustryCampaignData state, int month)
    {
        if (state.ServiceLife == null) throw new JsonException("Null service contract book");
        state.ServiceLife.Validate(month, KernelRules);
    }

    private IndustryServiceLifeContract ServiceContract(string kind, string id) => HasIndustryCampaign && !string.IsNullOrEmpty(id)
        ? ServiceBook.Contracts.GetValueOrDefault(kind + "/" + id) : null;
    internal bool IndustryServiceLifeGameEnded(string id) => IndustryServiceLifeGameEndMonth(id).HasValue;
    internal int? IndustryServiceLifeGameEndMonth(string id) => ServiceContract("game", id) is { Ended: >= 0 } service ? service.Ended : null;
    internal int IndustryServiceLifeMonthsSinceEnd(string id) => IndustryServiceLifeGameEndMonth(id) is int end ? Math.Max(0, GameMonth - end) : -1;
    internal bool IndustryServiceLifeSoftwareEnded(string id) => ServiceContract("software", id) is { Ended: >= 0 };
    internal bool IndustryServiceLifeAcceptsOrders(string id) => ServiceContract("software", id) is not ({ Notice: >= 0 } or { Ended: >= 0 });

    // Keep serving the signed installed base after the retail listing expires. A paused server
    // delivers no connections. Accounts exported for self-hosting no longer use our capacity.
    internal int IndustryServiceLifeDemand(GameProject game, int month, int retailDemand)
    {
        var c = ServiceContract("game", game?.DesktopId);
        if (c == null || month < c.Signed) return retailDemand;
        if (c.Ended >= 0 && (month >= c.Ended || game.F18HostingPaused)) return 0;
        if (!ServerData.OnSale(game, month)) return (int)Math.Min(int.MaxValue, c.Remaining);
        return c.Notice < 0 ? retailDemand : (int)Math.Min(c.Remaining, Math.Max(0, retailDemand - c.Migrated));
    }

    internal void ObserveServiceLifeSoftware(SoftwareRelease release)
    {
        if (!HasIndustryCampaign || release.Active < 1) return;
        var p = release.Plan;
        if (string.IsNullOrEmpty(p.DesktopId)) return;
        string key = "software/" + p.DesktopId;
        if (ServiceBook.Contracts.ContainsKey(key)) return;
        int platforms = p.Platform == 4 ? 4 : 1;
        ServiceBook.Observe(new(key, p.Name, (long)Math.Floor(release.Active), p.Genre is 0 or 1 ? 2 + p.Scope : 0,
            CodeHeads: .09 * (1 + p.Scope) * (1 + SoftwareMarket.Count(p.Features) / 4d),
            Debt: Math.Clamp(release.Bugs / 25d, 0, 4), Architectures: platforms, Apis: platforms,
            Regions: p.Overseas ? 2 : 1, Bandwidth: FixF09SoftwareBusiness.LifecycleBandwidth(p)), GameMonth);
        ServiceBook.Contracts[key].ObservedServiceCosts = release.ServiceCosts;
    }

    private IEnumerable<IndustryServiceLifeOffer> HostedServiceLifeOffers()
    {
        if (_serverMgr == null || _serverMgr.HasNoServer || !ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem)) yield break;
        foreach (var g in _devMgr.CompletedProjects) {
            if (string.IsNullOrEmpty(g.DesktopId) || !_serverMgr.CanHost(g) || !ServerData.OnSale(g, GameMonth)) continue;
            int seats = Math.Min(_serverMgr.TotalCapacity, ServerData.TitleDemand(g, GameMonth));
            if (seats < 1) continue;
            var board = g.PlatformTarget?.Specification;
            int architectures = g.Platform == Platform.All ? 3 : 1;
            if (board?.Compatibility is IndustryCompatibility.LegacyChip or IndustryCompatibility.Translation) architectures++;
            yield return new("game/" + g.DesktopId, g.Name, seats, 0, .12 + .28 * g.Scale,
                Math.Clamp(g.TechDebt / 100d, 0, 4), architectures, 1 + (board?.AbiDepth ?? 0), 1, 280);
        }
    }

    // Reserve fractional studio engineers through the entire notice period.
    internal double IndustryServiceLifeResearchShare => !HasIndustryCampaign || ServiceBook.Contracts.Count == 0 ? 1 :
        IndustryServiceLifeBook.ResearchShare(_empMgr.Employees.Count, ServiceBook.Locked(KernelRules));
    internal double IndustryServiceLifeBandwidth => !HasIndustryCampaign ? 0 : ServiceBook.Contracts
        .Where(p => p.Key.StartsWith("software/", StringComparison.Ordinal)).Sum(p => p.Value.Load(KernelRules).Bandwidth);

    private long ServicePremiumSeats(string key)
    {
        var release = _software.Library.FirstOrDefault(r => "software/" + r.Plan.DesktopId == key);
        if (release == null || !ServiceBook.Contracts.TryGetValue(key, out var c)) return 0;
        return (long)Math.Floor(Math.Min(c.Remaining, release.Active) * (release.Plan.Genre == 1 ? .25 : .10));
    }

    // Subscriptions use a 30-day renewal ring. An exported/cancelled account cannot renew
    // on its next anniversary. Lifetime sales, accrued receivables and the cash history remain intact.
    internal static long ExportServiceLifeAccounts(SoftwareRelease release, long request, int day)
    {
        if (release.ProductLine != null) return FixF09SoftwareBusiness.ExportRegionalAccounts(release, request);
        long count = (long)Math.Min(Math.Max(0, request), Math.Floor(release.Active));
        if (release.RenewalBuckets is {} ring) {
            long left = count;
            for (int i = 0; i < ring.Length && left > 0; i++) {
                int slot = (int)(((long)day + i) % ring.Length);
                long n = Math.Min(left, ring[slot]);
                ring[slot] -= n;
                left -= n;
            }
            count -= left;
        }
        release.Active -= count;
        release.Period.Lost += count;
        return count;
    }

    internal void ObserveServiceLifeReleases()
    {
        if (!HasIndustryCampaign) return;
        foreach (var release in _software.Library) ObserveServiceLifeSoftware(release);
        foreach (var offer in HostedServiceLifeOffers()) ServiceBook.Observe(offer, GameMonth);
    }

    private void TickIndustryServiceLife()
    {
        if (!HasIndustryCampaign) return;
        ObserveServiceLifeReleases();
        if (ServiceBook.Contracts.Count == 0) return;
        var software = _software.Library.ToLookup(r => "software/" + r.Plan.DesktopId, StringComparer.Ordinal);
        var games = _devMgr.CompletedProjects.ToLookup(g => "game/" + g.DesktopId, StringComparer.Ordinal);
        // Complete the period that has just closed.
        foreach (var (key, c) in ServiceBook.Contracts) {
            if (c.LastMonth >= GameMonth) continue;
            var release = software[key].FirstOrDefault();
            var game = games[key].FirstOrDefault();
            bool hosting = key.StartsWith("game/", StringComparison.Ordinal);
            long customers = hosting ? Math.Max(c.Remaining, _serverMgr.ClosedConnections(game)) : (long)Math.Floor(release?.Active ?? 0);
            bool delivered = !hosting || game != null && FixF18Rules.B09HostingDelivered(_serverMgr.HostingAvailability(game, closing: true));
            if (hosting && c.Ended < 0 && c.Remaining > 0 && c.F18ObserveOutage(delivered)) EndServiceLife(key);
            long before = c.Migrated;
            // Use the lifetime expense watermark so a store remittance or save cannot shift the credit into another month.
            long includedExpense = hosting ? _liveOpsSys?.F18PaidSupport(game, GameMonth) ?? 0 :
                release == null ? 0 : Math.Max(0, release.ServiceCosts - c.ObservedServiceCosts);
            if (release != null) c.ObservedServiceCosts = release.ServiceCosts;
            c.Close(GameMonth, customers, includedExpense, KernelRules,
                amount => _res.EarnMoney(amount, "subscription", c.Title), amount => PayServiceLife(amount, c.Title), delivered);
            if (release != null && c.Migrated > before)
            {
                ExportServiceLifeAccounts(release, c.Migrated - before, BusinessDay);
                if (release.ProductLine != null) release.F09AppliedLifecycleMigrations = c.Migrated;
            }
            if (c.Deadline == GameMonth && c.Ended < 0) RecordServiceLifeEvent(key, c, "due");
        }
    }

    private long PayServiceLife(long due, string title)
    {
        long payment = (long)Math.Min(due, Math.Max(0d, Math.Floor(_res.Money)));
        return payment > 0 && _res.SpendMoney(payment, "software_service", title) ? payment : 0;
    }

    private bool AnnounceServiceLife(string key, IndustryServiceLifeContract c, int months)
    {
        if (!c.Announce(GameMonth, months, KernelRules)) return false;
        RecordServiceLifeEvent(key, c, "notice");
        return true;
    }

    private bool OpenServiceLifeMigration(string key, IndustryServiceLifeContract c)
    {
        if (!c.OpenMigration(GameMonth, n => _res.SpendMoney(n, "software_service", c.Title))) return false;
        RecordServiceLifeEvent(key, c, "migration");
        return true;
    }

    private void RecordServiceLifeEvent(string key, IndustryServiceLifeContract c, string action)
    {
        EnsureServiceLifeCopy();
        RecordIndustryMilestone("service-life/" + key + "/" + action, "industry.service_life.history." + action, c.Title);
    }

    private bool EndServiceLife(string key)
    {
        if (!ServiceBook.Contracts.TryGetValue(key, out var c)) return false;
        bool hosting = key.StartsWith("game/", StringComparison.Ordinal);
        return c.End(GameMonth, KernelRules, hosting, penalty => {
            if (hosting) {
                foreach (var game in _devMgr.CompletedProjects.Concat(_devMgr.Projects).Where(g => "game/" + g.DesktopId == key)) game.F18HostingPaused = true;
                _liveOpsSys?.EndIndustryServiceLifeHosting(key[5..]);
            } else if (_software.Library.FirstOrDefault(r => "software/" + r.Plan.DesktopId == key) is {} release) {
                FinishSoftwareService(release);
                release.Maintenance = SoftwareUpdate.None;
                release.MaintenanceDue = 0;
                release.F06MaintenancePersonDays = null;
                _side.Jobs.RemoveAll(j => j.Kind == SideKind.Update && SameTitle(j.Origin, release.Plan.Name));
            }
            Gov.EmployerStanding = Math.Max(0, Gov.EmployerStanding - penalty);
            _devMgr.PlayerTrust = Math.Max(0, _devMgr.PlayerTrust - (float)penalty);
            Empire.LockIn = Math.Max(0, Empire.LockIn - penalty / 100);
            RecordServiceLifeEvent(key, c, "ended");
        });
    }
}

public partial class LiveOpsSystem
{
    internal void EndIndustryServiceLifeHosting(string id)
    {
        foreach (var (key, game) in Catalogue()) {
            if (game.DesktopId != id) continue;
            var metrics = MetricsFor(key, game);
            metrics.Paused = true;
            metrics.RestoreHosting = false;
            CloseF18Passes(game, metrics, false, 0, cancel: true);
            ClearPending(key);
        }
    }
}
