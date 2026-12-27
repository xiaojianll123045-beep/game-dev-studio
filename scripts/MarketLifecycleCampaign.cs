using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public partial class IndustryCampaignData
{
    public MarketLifecycleState MarketLifecycle { get; set; } = new();
}

public partial class GameManager
{
    internal MarketLifecycleState MarketLifecycle => Industry.MarketLifecycle;
#if DEBUG
    internal readonly EcoChannelObservation EcoChannels = new();

    private EcoChannelObservation.Account EcoChannelAccount(MarketChannelCharge charge) =>
        EcoChannelObservation.Snapshot(MarketLifecycle.Channels.Accounts.Find(account =>
            account.OwnerId == charge.OwnerId && account.Kind == charge.Kind && account.RegionId == charge.RegionId));

    private decimal? EcoChannelCash(AIStudio studio, string owner) =>
        studio != null ? studio.Wallet.Available : owner == "0" ? (decimal)_res.Money : null;
#endif
    internal event Action<MarketCompetitionExitEvent> MarketCompetitionExited;

    internal static MarketDeviceForm MarketForm(IndustryDevice form) => form switch {
        IndustryDevice.Home => MarketDeviceForm.Console,
        IndustryDevice.Handheld => MarketDeviceForm.Handheld,
        IndustryDevice.Desktop => MarketDeviceForm.Computer,
        IndustryDevice.Touch => MarketDeviceForm.Mobile,
        IndustryDevice.Arcade => MarketDeviceForm.Arcade,
        IndustryDevice.BaseStation => MarketDeviceForm.BaseStation,
        _ => MarketDeviceForm.Peripheral
    };

    private string MarketOwner(string issuer)
    {
        int company = CompetitorCompanyId(issuer);
        return company < 0 ? null : company.ToString(CultureInfo.InvariantCulture);
    }

    // The local route exists at founding. Further regions use the paid channel ledger.
    internal bool MarketChannelOpen(string ownerId, MarketChannelKind kind, string regionId, int month, string homeRegion) =>
        regionId == homeRegion || MarketLifecycle.Channels.IsOpen(ownerId, kind, regionId, month);

    internal void SetMarketChannelStrategy(string ownerId, MarketChannelKind kind, string regionId, bool enabled)
    {
        if (!ModDecisionReadOnly && HasIndustryCampaign) MarketLifecycle.Channels.SetEnabled(ownerId, kind, regionId, enabled);
    }

    internal void CloseMarketChannels()
    {
        if (!HasIndustryCampaign) return;
        B04PlanSoftwareChannels();
        var companies = _competitor.Studios.Where(s => s.IsOperating).Select(s => (Key: B04SoftwareChannelOwner(s), Studio: s))
            .Where(s => s.Key != null).ToDictionary(s => s.Key, s => s.Studio, StringComparer.Ordinal);
#if DEBUG
        var payments = EcoChannelObservation.Enabled
            ? new List<(MarketChannelCharge Charge, EcoChannelObservation.Account Before, bool Accepted, decimal? CashBefore, decimal? CashAfter, decimal Requested)>() : null;
        EcoChannels.Accounts(GameMonth, "before-close", MarketLifecycle.Channels.Accounts);
#endif
        MarketLifecycle.Channels.CloseMonth(GameMonth,
            region => (decimal)OpeningRegionalRules.Regions.First(r => r.Id == region).Power, charge => {
                decimal amount = charge.Entry + charge.Monthly;
                var buyer = charge.OwnerId == "0" ? null : charge.Kind == MarketChannelKind.Game
                    ? F02ChannelStudio(charge.OwnerId) : companies.GetValueOrDefault(charge.OwnerId);
#if DEBUG
                bool observe = payments != null && charge.Kind == MarketChannelKind.Game;
                var before = observe ? EcoChannelAccount(charge) : null;
                decimal? cashBefore = observe ? EcoChannelCash(buyer, charge.OwnerId) : null;
#endif
                bool accepted;
                if (charge.OwnerId == "0")
                    accepted = _res.SpendMoney((float)amount, charge.Kind == MarketChannelKind.Game ? "publishing" : "software_production");
                else
                {
                    accepted = buyer != null && buyer.IsOperating && buyer.Wallet.Available >= amount;
                    if (accepted) buyer.PostCash(-(double)amount, StudioCashKind.Expense, charge.RegionId, exact: -amount);
                }
#if DEBUG
                if (observe) payments.Add((charge, before, accepted, cashBefore, EcoChannelCash(buyer, charge.OwnerId), amount));
#endif
                return accepted;
            });
#if DEBUG
        if (payments != null)
            foreach (var payment in payments)
                EcoChannels.Payment("monthly-close", payment.Charge, payment.Before, EcoChannelAccount(payment.Charge),
                    payment.Accepted, payment.CashBefore, payment.CashAfter, payment.Requested);
        EcoChannels.Accounts(GameMonth, "after-close", MarketLifecycle.Channels.Accounts);
#endif
    }

#if DEBUG
    private int _marketExitTraceRuns;
#endif

    private ILookup<string, AIStudio> _exitStudios;
    internal void SettleMarketCompetitionExits()
    {
        if (!HasIndustryCampaign || _competitor == null) return;
        var exits = MarketLifecycle.Exits;
        var prior = _exitStudios;
        _exitStudios = null;
        try {
#if DEBUG
        var diagnostics = MarketCompetitionExitDiagnostics.Begin(ref _marketExitTraceRuns, GameMonth, _competitor.Studios.Count, exits);
        bool completed = false;
        try
        {
#endif
        var firms = _competitor.Studios.Select(s => new MarketCompetitionFirm(MarketOwner(s.Name), true, s.IsOperating,
            s.MarketRecord.Bankrupt, MarketOwnerOfAcquirer(s))).ToArray();
#if DEBUG
        diagnostics?.CandidatesReady(exits);
        exits.ResolveObserved(GameMonth, firms, Receive, diagnostics);
        completed = true;
        }
        finally { diagnostics?.Finish(exits, completed); }
#else
        exits.Resolve(GameMonth, firms, Receive);
#endif
        } finally { _exitStudios = prior; }

        bool Receive(MarketCompetitionExitEvent item)
        {
            _exitStudios ??= _competitor.Studios.ToLookup(s => MarketOwner(s.Name), StringComparer.Ordinal);
            var name = _exitStudios[item.CompanyId].FirstOrDefault()?.Name ?? item.CompanyId;
            RecordInboxItem(InboxEventKind.MarketCompetitionExit, item.CompanyId, name,
                FormattableString.Invariant($"{item.Month}/{item.Kind}/{item.AcquirerCompanyId}"));
            MarketCompetitionExited?.Invoke(item);
            return true;
        }
    }

    private string MarketOwnerOfAcquirer(AIStudio studio)
    {
        string issuer = FindLiveRivalFirm(studio.Name)?.Parent;
        return string.IsNullOrEmpty(issuer) ? null : MarketOwner(issuer);
    }

    private static double MarketModelAt(EmpireRegionalModel model, int closed, int month) => month < closed ? 0 :
        month == closed ? model.Owned : model.Vintages.Sum(v => v.Value * MarketDeviceLife.Retention(model.DeviceForm, closed - v.Key, month - closed));

    private static string RivalMarketModelId(string maker, int quarter) =>
        "rival/" + IndustryReplay.StudioKey(maker) + "/" + quarter.ToString(CultureInfo.InvariantCulture);

    private double MarketModelDevices(string id, string region, int month)
    {
        if (!Empire.Markets.TryGetValue(region, out var area) || area.Books.LastOrDefault() is not { } last) return 0;
        double Active(string key) => area.Models.TryGetValue(key, out var row) ? MarketModelAt(row, last.Month, month) : 0;
        return Active(id) + Active(EngineeringCutId(id));
    }

    internal double MarketSignedTargetDevices(IndustryPlatformTarget target, string region, int month)
    {
        if (target == null || !HasIndustryCampaign) return 0;
        return target.Own
            ? SignedTargetModels(target).Sum(p => MarketModelDevices(RivalHardwareId(p), region, month))
            : MarketModelDevices(RivalMarketModelId(target.Maker, target.ModelQuarter), region, month);
    }

    partial void ReadGameRegionAccess(string owner, string region, int month, ref bool open)
    {
        if (!HasIndustryCampaign) return;
        open = MarketChannelOpen(owner, MarketChannelKind.Game, region, month, F02ChannelHome(owner));
    }

    internal MarketPlatformSnapshot MarketPlatforms(int month)
    {
        var ownOs = Hardware.Products.Where(p => OsProduct.EmbeddedRevisions.ContainsKey(p.Id)).ToDictionary(RivalHardwareId,
            p => "embedded/0/" + OsProduct.EmbeddedRevisions[p.Id].ToString(CultureInfo.InvariantCulture), StringComparer.Ordinal);
        foreach (var key in ownOs.Keys.ToArray()) ownOs.Add(EngineeringCutId(key), ownOs[key]);
        var rows = new List<MarketInstalledDevices>();
        foreach (var (region, area) in Empire.Markets.OrderBy(x => x.Key, StringComparer.Ordinal)) {
            if (area.Books.LastOrDefault() is not { } last) continue;
            foreach (var (key, model) in area.Models.OrderBy(x => x.Key, StringComparer.Ordinal)) {
                var system = ownOs.GetValueOrDefault(key);
                rows.Add(new(region, key, model.DeviceForm, MarketModelAt(model, last.Month, month), system, system == null ? null : "0"));
            }
        }
        var catalog = _devMgr.ReleasedGameSources().Where(p => p.PlatformTarget is { Own: true })
            .Select(p => new MarketCatalogProduct(p.DesktopId, p.ReleaseReviewScore / (double)GameProject.MaxScore,
                Hardware.Products.Where(machine => RunsOn(p.PlatformTarget, machine) && ownOs.ContainsKey(RivalHardwareId(machine)))
                    .Select(machine => ownOs[RivalHardwareId(machine)]).Distinct().ToArray()));
        var systemRows = new List<MarketInstalledDevices>();
        var products = catalog.Concat(MarketTechCatalog()).ToList();
        CollectMarketPlatformFacts(month, systemRows, products);
        // A provider supplies actual live installations. Subtract them from the same device model reserve.
        foreach (var row in systemRows) {
            int index = rows.FindIndex(d => d.RegionId == row.RegionId && d.DeviceId == row.DeviceId && d.SystemId == null);
            if (index < 0 || rows[index].Form != row.Form || !double.IsFinite(row.Units) || row.Units <= 0) continue;
            var stock = rows[index];
            double units = Math.Min(stock.Units, row.Units);
            rows[index] = stock with { Units = stock.Units - units };
            rows.Add(row with { Units = units, SystemOwnerId = MarketTechOwner(row.SystemOwnerId) ?? row.SystemOwnerId });
        }
        return new(month, rows, products);
    }

    // Cross-module facts come from actual releases and installed replicas, with stable IDs.
    partial void CollectMarketPlatformFacts(int month, List<MarketInstalledDevices> installs, List<MarketCatalogProduct> products);


    internal void PublishMarketLanguageUsage()
    {
        if (!HasIndustryCampaign) return;
        var projects = new List<MarketLanguageUse>();
        CollectPlayerMarketLanguageProjects(projects);
        CollectRivalProductLanguageProjects(GameMonth, projects);
        MarketLifecycle.PublishLanguageMonth(GameMonth, projects);
    }

    internal IEnumerable<PressureMarketSnapshot> LifecyclePressureMarkets(int month)
    {
        foreach (var row in MarketLifecycle.Languages.OwnerShares)
            yield return new(row.OwnerId, new(row.RegionId, row.Form.ToString(), "language"), row.Share, 0);
        foreach (var row in MarketPlatforms(month).SystemShares)
            yield return new(row.OwnerId, new(row.RegionId, row.Form.ToString(), "system"), row.Share, 0);
    }

    internal double LifecycleRelatedShare(string ownerId) => MarketLifecycle.Languages.OwnerShares.Concat(MarketPlatforms(GameMonth).SystemShares)
        .Where(s => s.OwnerId == ownerId).Select(s => s.Share).DefaultIfEmpty(0).Max();
}
