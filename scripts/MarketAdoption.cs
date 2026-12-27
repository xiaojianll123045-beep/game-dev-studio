using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record MarketRelatedShare(string OwnerId, string RegionId, MarketDeviceForm Form, double Share);
public sealed record MarketLanguageUse(string ProjectId, string LanguageId, string OwnerId, string RegionId, MarketDeviceForm Form);
public sealed record MarketLanguageShare(string LanguageId, string RegionId, MarketDeviceForm Form, int Projects, int TotalProjects)
{
    public double Share => Projects / (double)TotalProjects;
}

public sealed class MarketLanguageSnapshot
{
    public int Month { get; set; } = -1;
    public List<MarketLanguageShare> Languages { get; set; } = new();
    public List<MarketRelatedShare> OwnerShares { get; set; } = new();

    public static MarketLanguageSnapshot Measure(int month, IEnumerable<MarketLanguageUse> activeProjects)
    {
        var snapshot = new MarketLanguageSnapshot { Month = month };
        var unique = activeProjects.Distinct().ToArray();
        if (month < 0 || unique.Any(p => p == null || string.IsNullOrWhiteSpace(p.ProjectId) || string.IsNullOrWhiteSpace(p.LanguageId) ||
            !MarketChannelState.ValidRegion(p.RegionId) || !Enum.IsDefined(p.Form)) ||
            unique.GroupBy(p => (p.RegionId, p.Form, p.ProjectId)).Any(g => g.Count() > 1) ||
            unique.GroupBy(p => p.LanguageId, StringComparer.Ordinal).Any(g => g.Select(p => p.OwnerId ?? "").Distinct().Count() > 1))
            throw new ArgumentException("Invalid primary language market usage", nameof(activeProjects));
        foreach (var market in unique.GroupBy(p => (p.RegionId, p.Form)).OrderBy(g => g.Key.RegionId, StringComparer.Ordinal).ThenBy(g => g.Key.Form)) {
            int total = market.Count();
            foreach (var language in market.GroupBy(p => p.LanguageId, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
                snapshot.Languages.Add(new(language.Key, market.Key.RegionId, market.Key.Form, language.Count(), total));
            // Ownerless usage (such as assembly) stays in the market denominator.
            foreach (var owner in market.Where(p => !string.IsNullOrWhiteSpace(p.OwnerId)).GroupBy(p => p.OwnerId, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
                snapshot.OwnerShares.Add(new(owner.Key, market.Key.RegionId, market.Key.Form, owner.Count() / (double)total));
        }
        return snapshot;
    }
}

// Each row is a disjoint subset of one model's surviving devices. The remainder can run
// native device software and stays in the denominator for competing operating systems.
public sealed record MarketInstalledDevices(string RegionId, string DeviceId, MarketDeviceForm Form, double Units,
    string SystemId = null, string SystemOwnerId = null, int? EndOfSupportMonth = null);
public sealed record MarketPlatformTarget(string SystemId = null, string DeviceId = null, double Compatibility = 1);
public sealed record MarketCatalogProduct(string ProductId, double Quality, IReadOnlyList<string> SystemIds);
public sealed record MarketSystemCatalog(string SystemId, int Products, double QualityTotal);

public sealed class MarketPlatformSnapshot
{
    public IReadOnlyList<MarketInstalledDevices> Devices { get; }
    public IReadOnlyList<MarketRelatedShare> SystemShares { get; }
    public IReadOnlyList<MarketSystemCatalog> Ecosystems { get; }
    public int Month { get; }

    public MarketPlatformSnapshot(int month, IEnumerable<MarketInstalledDevices> devices, IEnumerable<MarketCatalogProduct> products)
    {
        Month = month;
        Devices = devices.ToArray();
        var shares = new List<MarketRelatedShare>();
        foreach (var market in Devices.GroupBy(d => (d.RegionId, d.Form))) {
            double installed = market.Sum(d => d.Units);
            if (installed <= 0) continue;
            foreach (var owner in market.Where(d => !string.IsNullOrEmpty(d.SystemId) && !string.IsNullOrEmpty(d.SystemOwnerId)).GroupBy(d => d.SystemOwnerId))
                shares.Add(new(owner.Key, market.Key.RegionId, market.Key.Form, owner.Sum(d => d.Units) / installed));
        }
        SystemShares = shares;
        Ecosystems = products.SelectMany(p => p.SystemIds.Distinct().Select(id => (Id: id, Product: p)))
            .GroupBy(p => p.Id, StringComparer.Ordinal).Select(g => {
                var byProduct = g.GroupBy(p => p.Product.ProductId, StringComparer.Ordinal).ToArray();
                return new MarketSystemCatalog(g.Key, byProduct.Length, byProduct.Sum(p => Math.Clamp(p.Max(x => x.Product.Quality), 0, 1)));
            }).ToArray();
    }

    public double Installed(string regionId, string systemId) =>
        Devices.Where(d => d.RegionId == regionId && d.SystemId == systemId).Sum(d => d.Units);

    public double Reach(string regionId, IEnumerable<MarketPlatformTarget> supportedTargets, bool isSoftware)
    {
        var targets = supportedTargets.ToArray();
        if (targets.Any(t => (string.IsNullOrWhiteSpace(t.SystemId) == string.IsNullOrWhiteSpace(t.DeviceId)) ||
            !double.IsFinite(t.Compatibility) || t.Compatibility is < 0 or > 1))
            throw new ArgumentException("Each platform target needs one valid ID and compatibility", nameof(supportedTargets));
        double reachable = 0;
        foreach (var device in Devices.Where(d => d.RegionId == regionId)) {
            double best = 0;
            foreach (var target in targets) {
                if (target.DeviceId is string model && model == device.DeviceId)
                    best = Math.Max(best, target.Compatibility);
                if (target.SystemId is string system && system == device.SystemId)
                    best = Math.Max(best, target.Compatibility * (isSoftware ? MarketDeviceLife.UnsupportedSoftware(Month, device.EndOfSupportMonth) : 1));
            }
            reachable += device.Units * best;
        }
        return reachable;
    }
}

public enum MarketCompetitionExitKind { Bankruptcy, Acquisition }
public sealed record MarketCompetitionFirm(string CompanyId, bool IsAi, bool IsOperating, bool Insolvent, string AcquirerCompanyId = null);
public sealed record MarketCompetitionExitEvent(int Month, string CompanyId, MarketCompetitionExitKind Kind, string AcquirerCompanyId);

public sealed class MarketCompetitionExitState : IJsonOnDeserialized
{
    public List<MarketCompetitionExitEvent> Delivered { get; set; } = new();
    private List<MarketCompetitionExitEvent> _pending = new();
    private int _accepted;
    public List<MarketCompetitionExitEvent> Pending
    {
        get { CommitAccepted(); return _pending; }
        set { CommitAccepted(); _pending = value; }
    }

    // Flush before a callback observes the queue, including via save serialization.
    private void CommitAccepted()
    {
        if (_accepted == 0) return;
        _pending.RemoveRange(0, _accepted);
        _accepted = 0;
    }

    public void Resolve(int month, IEnumerable<MarketCompetitionFirm> firms, Func<MarketCompetitionExitEvent, bool> receive)
#if DEBUG
        => ResolveObserved(month, firms, receive, null);

    internal void ResolveObserved(int month, IEnumerable<MarketCompetitionFirm> firms, Func<MarketCompetitionExitEvent, bool> receive,
        MarketCompetitionExitDiagnostics diagnostics)
#endif
    {
        // A bankrupt company has one terminal transition. A change of control can recur after divestiture.
        Dictionary<string, MarketCompetitionExitEvent> lastByCompany = null;
        foreach (var firm in firms.Where(f => f.IsAi).OrderBy(f => f.CompanyId, StringComparer.Ordinal)) {
            if (string.IsNullOrWhiteSpace(firm.CompanyId)) continue;
            lastByCompany ??= IndexLatestExits();
            lastByCompany.TryGetValue(firm.CompanyId, out var last);
            MarketCompetitionExitEvent next = null;
            if (firm.Insolvent && !firm.IsOperating && last?.Kind != MarketCompetitionExitKind.Bankruptcy)
                next = new(month, firm.CompanyId, MarketCompetitionExitKind.Bankruptcy, null);
            else if (!firm.Insolvent && !string.IsNullOrWhiteSpace(firm.AcquirerCompanyId) && firm.CompanyId != firm.AcquirerCompanyId &&
                last?.Kind != MarketCompetitionExitKind.Bankruptcy && last?.AcquirerCompanyId != firm.AcquirerCompanyId)
                next = new(month, firm.CompanyId, MarketCompetitionExitKind.Acquisition, firm.AcquirerCompanyId);
            if (next != null) {
                Pending.Add(next);
                lastByCompany[firm.CompanyId] = next;
            }
        }
#if DEBUG
        diagnostics?.ReadyToDeliver(this);
        if (diagnostics != null) {
            var handler = receive;
            receive = item => {
                diagnostics.CallbackStarted();
                return handler(item);
            };
        }
#endif
        try {
            while (_accepted < _pending.Count) {
                var item = _pending[_accepted];
                if (!receive(item)) break;
                if (_accepted >= _pending.Count || !ReferenceEquals(_pending[_accepted], item))
                    throw new InvalidOperationException("Exit queue head changed during delivery");
                Delivered.Add(item);
                _accepted++;
            }
        } finally { CommitAccepted(); }
    }

#if DEBUG
    internal static void CheckExitBatch()
    {
        var expected = Enumerable.Range(0, 3714).Select(i => new MarketCompetitionExitEvent(10, $"firm{i}", MarketCompetitionExitKind.Bankruptcy, null)).ToArray();
        var state = new MarketCompetitionExitState { Pending = expected.ToList() };
        void Verify(int n) {
            if (!state.Delivered.SequenceEqual(expected.Take(n)) || !state.Pending.SequenceEqual(expected.Skip(n)))
                throw new InvalidOperationException("Exit retry order");
        }
        state.Resolve(10, [], item => item != expected[321]);
        Verify(321);
        try { state.Resolve(10, [], item => item == expected[1300] ? throw new OperationCanceledException() : true); }
        catch (OperationCanceledException) { }
        Verify(1300);
        state.Resolve(10, [], item => true);
        Verify(expected.Length);
        state = new MarketCompetitionExitState { Pending = expected.Take(3).ToList() };
        state.Resolve(10, [], item => {
            if (item == expected[1]) {
                var copy = JsonSerializer.Deserialize<MarketCompetitionExitState>(JsonSerializer.Serialize(state));
                if (!copy.Delivered.SequenceEqual(expected.Take(1)) || !copy.Pending.SequenceEqual(expected.Skip(1).Take(2)))
                    throw new InvalidOperationException("Exit save during callback");
                state.Pending.Add(expected[3]);
            }
            return true;
        });
        if (state.Pending.Count != 0 || !state.Delivered.SequenceEqual(expected.Take(4))) throw new InvalidOperationException("Exit append order");
        Godot.GD.Print("EXIT CALLBACK PASS snapshot=1 appended=1");
        Godot.GD.Print("EXIT BATCH PASS rows=3714 rejected=321 interrupted=1300");
    }
#endif
    private Dictionary<string, MarketCompetitionExitEvent> IndexLatestExits()
    {
        var latest = new Dictionary<string, MarketCompetitionExitEvent>(StringComparer.Ordinal);
        // List position determines the latest exit, with Pending taking precedence over Delivered.
        foreach (var item in Delivered)
            if (item.CompanyId != null) latest[item.CompanyId] = item;
        foreach (var item in Pending)
            if (item.CompanyId != null) latest[item.CompanyId] = item;
        return latest;
    }

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Delivered == null || Pending == null || Delivered.Concat(Pending).Any(e => e == null || e.Month < 0 ||
            !Enum.IsDefined(e.Kind) || string.IsNullOrWhiteSpace(e.CompanyId) ||
            (e.Kind == MarketCompetitionExitKind.Acquisition ? string.IsNullOrWhiteSpace(e.AcquirerCompanyId) || e.CompanyId == e.AcquirerCompanyId : e.AcquirerCompanyId != null)))
            throw new JsonException("Invalid competition exit ledger");
    }
}

public sealed class MarketLifecycleState
{
    public MarketChannelState Channels { get; set; } = new();
    public MarketLanguageSnapshot Languages { get; set; } = new();
    public MarketCompetitionExitState Exits { get; set; } = new();

    public void PublishLanguageMonth(int month, IEnumerable<MarketLanguageUse> projects)
    {
        if (month > Languages.Month) Languages = MarketLanguageSnapshot.Measure(month, projects);
    }
}
