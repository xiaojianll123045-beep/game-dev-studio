using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

// The signed toolchain and fee belong to the project. Audience size is measured again at sale.
public sealed record IndustryStudioPlatform(int ProductId, string Maker, int Quarter, string Name, double Sdk,
    double PortCost, int Compute, double Fee, double Score, long Installed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string SystemId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string LanguageId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int SystemMajor = 0);
public sealed record IndustryStudioDistribution(IndustryStudioPlatform Model, bool Exclusive, double Alternative,
    int Until = -1, int ModelCopies = 0, int GenericCopies = 0, int Deferred = 0, int PortMonth = -1, float FeePaid = 0, string AlternativeName = null)
{
    public F05LaunchContract F05Launch { get; init; }
    public int F05SupportThrough { get; init; } = -1;
    public bool F05Withdrawn { get; init; }
}

public partial class GameManager
{
    private IEnumerable<(AIStudio Owner, AIStudio.AIGameRelease Game)> SignedStudioLibrary() => _competitor.OperatingStudios
        .Where(s => !ControlsCorporateStudio(s)).SelectMany(s => s.Releases.Where(r => r.Distribution is { Model: not null, F05Withdrawn: false }).Select(r => (s, r)));

    private double StudioCatalogValue(AIStudio.AIGameRelease g) => (.25 + Math.Clamp(g.Score / 100d, 0, 1)) /
        (1 + Math.Max(0, GameMonth - g.ReleaseMonth) / 60d);

    private bool StudioRunsOn(IndustryStudioPlatform model, IndustryHardwareProduct p) => model is { ProductId: > 0 } &&
        Hardware.Products.Find(x => x.Id == model.ProductId) is { } source && RunsOnProduct(source.Id, source.Blueprint, p);

    internal readonly record struct StudioPlatformOffer(int ProductId, string Maker, int Quarter, string Name, double Sdk,
        double PortCost, int Compute, double Fee, long Installed, double InstallValue, double ComputeValue, bool Store, bool AllowsExclusive, long SdkDue = 0, string SystemId = null, string LanguageId = null, int SystemMajor = 0, IndustryPlatformTarget Target = null, F05RegionAudience[] Audience = null)
    {
        internal long LaunchAudience { get; init; }
        internal double LaunchLineup { get; init; }
        internal double LaunchScore { get; init; }

        internal IndustryStudioPlatform Sign(double score) => new(ProductId, Maker, Quarter, Name, Sdk, PortCost, Compute, Fee, score, Installed, SystemId, LanguageId, SystemMajor);
    }

    internal StudioPlatformOffer[] FreezeStudioPlatformOffers(int month, bool funded = false)
    {
        if (!HasIndustryCampaign) return Array.Empty<StudioPlatformOffer>();
        var offers = new List<StudioPlatformOffer>();
        var own = DesignTargets.Where(p => !p.Retired && IndustryHardwareDesign.IsPlatform(p.Blueprint.Form) && !IndustryCommercialEdition(p.Blueprint)).Select(SignOwnTarget);
        double benchmark = RivalBenchmark(month / 3);
        bool openStore = CommerceOperating("store"), accessOrder = IndustryRivalAccessOrder;
        var rivals = funded ? RivalTargets().Concat(F05PrelaunchRivalTargets()) : RivalTargets();
        foreach (var target in own.Concat(rivals)) {
            int? shipment = ActualTargetLaunch(target);
            bool prelaunch = shipment == null || month < shipment;
            // Own-model SDKs can be bought before launch. Rival-model SDKs still require a published model.
            if (prelaunch && !target.Own && !funded) continue;
            var model = F05PlatformProduct(target);
            long forecast = model != null && (shipment is not int launched || month - launched < PlatformEcologyRules.LaunchGraceMonths) &&
                F05LaunchReady(model) ? F05LaunchForecast(model, month) : 0;
            long users = prelaunch ? 0 : InstalledPlayers(target, month);
            if (users <= 0 && forecast <= 0) continue;
            bool store = target.Own && openStore && IndustryCommerceModel.Compatible(Distribution.Platform, target.Platform);
            double fee = PublishedGameRoyalty(target);
            double port = IndustryTech.PortingCostFor(target.Sdk);
            int compute = target.Own && Hardware.Products.Find(p => p.Id == target.ProductId) is { } product
                ? (int)Math.Floor(HardwareQuote(product.Blueprint, HardwareEfficiency(product.Blueprint), product.CrossArchitecture).RawPerformance) : target.ComputeLimit;
            offers.Add(new(target.ProductId, target.Maker, target.ModelQuarter, target.Name, target.Sdk, port, compute, fee, users,
                0, Math.Log2(1 + compute / benchmark), store, target.Own ? !accessOrder : !DipOpenAccess(target.Maker), Target: target, Audience: F05ReadPlatformAudience(target, month)) {
                LaunchAudience = forecast,
                LaunchLineup = forecast > 0 ? F05VerifiedGameLineup(target, model, month) : 0
            });
        }
        offers.AddRange(HistoricalStudioOffers(month));
        return offers.ToArray();
    }

    internal (double Performance, double Tools, double Install, bool StoreExclusive) StudioPlatformPreferences(AIStudio studio, AIStrategy strategy)
    {
        var style = MarketRivals.Firms.Find(f => f.Name == studio.Name)?.Type;
        return (style == "silicon" || strategy == AIStrategy.Aggressive ? .65 : .34,
            style == "platform" || strategy == AIStrategy.Copycat ? 2.3 : 1.85,
            style == "toys" || strategy == AIStrategy.NicheHunter ? .62 : .48,
            CommerceTrial("store")?.Adopters.GetValueOrDefault(studio.Name) == "exclusive");
    }

    private static double StudioPlatformScore(StudioPlatformOffer offer, (double Performance, double Tools, double Install, bool StoreExclusive) preference)
    {
        double score = preference.Install * offer.InstallValue + preference.Performance * offer.ComputeValue +
            preference.Tools * offer.Sdk + (1 - offer.PortCost) + offer.LaunchScore - 2 * offer.Fee -
            Math.Log2(1d + offer.SdkDue / FixF01SdkBalance.Settings.AiPlatformFeeScale);
        return offer.Store && preference.StoreExclusive ? score - 1 : score;
    }

    private IEnumerable<IndustryStudioPlatform> StudioPlatforms(AIStudio studio, int month, bool funded = false)
    {
        var preference = StudioPlatformPreferences(studio, studio.Strategy);
        foreach (var offer in StudioSdkOffers(studio, FreezeStudioPlatformOffers(month, funded), month))
            if (F05StudioOffer(studio, offer, month, funded) is { } eligible)
                yield return eligible.Sign(StudioPlatformScore(eligible, preference));
    }

    internal IndustryStudioDistribution PlanStudioDistribution(AIStudio studio, int month, AIStrategy? strategy = null,
        StudioPlatformOffer[] frozenOffers = null)
    {
        return FreezeStudioDistribution(studio, strategy ?? studio.Strategy, month, frozenOffers ?? FreezeStudioPlatformOffers(month));
    }

    internal IndustryPlatformTarget StudioSalesTarget(IndustryStudioPlatform model) => model == null ? null :
        model.SystemId is { } system ? HistoricalStudioTarget(system, GameMonth, model.SystemMajor) :
        model.ProductId > 0 ? ResolveOwnTarget(model.ProductId) :
        RivalTargets().FirstOrDefault(t => t.Maker == model.Maker && t.ModelQuarter == model.Quarter);

    internal void PostStudioPlatformFee(IndustryStudioPlatform model, string title, float fee)
    {
        if (fee <= 0 || model.SystemId != null) return;
        if (model.ProductId > 0) _res.EarnMoney(fee, "industry_hardware", title, "industry.target.ai.fee");
        else PayCourtPlatformRoyalty(model, fee);
    }

    private bool BuyStudioExclusive(int until)
    {
        var offer = DistributionSignings(DistributionRights.Timed).Where(o=>o.Launch<=until)
            .OrderBy(o=>o.Cost).ThenBy(o=>o.Key,StringComparer.Ordinal).FirstOrDefault();
        return offer!=null && SignDistributionTitle(offer.Key,offer.Platform.ProductId,DistributionRights.Timed);
    }

    internal string StudioPlatformSummary(IndustryStudioDistribution deal) => deal?.Model is { } m ?
        $"{m.Name} · SDK {m.Sdk:P0} · {TargetText(deal.Exclusive && (deal.Until < 0 || GameMonth <= deal.Until) ? "ai.exclusive" : "ai.multi")}{(deal.Until < 0 ? "" : " · " + TargetDate(deal.Until))}" +
        $" · {Loc.Tr("blueprint.compute")} {m.Compute} · {Loc.Tr("industry.tech.metric.port")} ×{m.PortCost:F2} · {Loc.Tr("industry.report.store")} {m.Fee:P0}" +
        $" · {m.Name} {m.Score:F2} / {deal.AlternativeName ?? Platform.All.Name()} {deal.Alternative:F2}" : "";
}

public partial class CompetitorAI
{
    private static IndustryStudioDistribution RestoreStudioDistribution(IndustryStudioDistribution d, int sales, bool monthly = false)
    {
        if (d == null) return null;
        if (d.F05Launch is { } launch && (launch.Advance <= 0 || launch.AgreedMonth < 0 ||
            launch.Deadline < launch.AgreedMonth || launch.ExclusiveMonths != 0 &&
            !IndustryDistributionTerms.ValidExclusiveMonths(launch.ExclusiveMonths) ||
            d.Model == null || d.Model.ProductId != launch.BuyerProductId || d.Model.Maker != launch.Buyer)) return null;
        if (d.Model == null) return d.Exclusive ? null : new(null, false, d.Alternative, AlternativeName: d.AlternativeName);
        var m = d.Model;
        if (m.ProductId < 0 || m.ProductId == 0 && string.IsNullOrWhiteSpace(m.Maker) || string.IsNullOrWhiteSpace(m.Name) ||
            m.SystemId != null && (m.ProductId != 0 || m.SystemMajor < 0 || !GameManager.HistoricalConsoleSdk(TechHistoryCatalog.Current.FindSystem(m.SystemId)) ||
                string.IsNullOrWhiteSpace(m.LanguageId) || d.Exclusive || d.GenericCopies != 0 || d.Deferred != 0) ||
            m.Sdk is < 0 or > 1 || m.Fee is < 0 or > 1 || m.Compute < 1 || m.Installed < 0 || d.Until < -1 || d.PortMonth < -1 ||
            d.ModelCopies < 0 || d.GenericCopies < 0 || d.Deferred < 0 || (long)d.ModelCopies + d.GenericCopies != sales ||
            (long)d.Deferred + sales > int.MaxValue || !float.IsFinite(d.FeePaid) || d.FeePaid < 0 || !monthly && d.FeePaid > d.ModelCopies * 20d) return null;
        return d;
    }

    private void OpenStudioPorts(int month)
    {
        foreach (var studio in OperatingStudios) for (int i = 0; i < studio.Releases.Count; i++) {
            var r = studio.Releases[i];
            if (r.MarketSales != null || r.Distribution is not { Deferred: > 0, PortMonth: < 0 } d || month <= d.Until ||
                _gm.OriginalRequiresPortLicense(studio, r)) continue;
            r.Sales += d.Deferred;
            float income = d.Deferred * 20f;
            _gm.ReceiveStudioRevenue(studio, income, StudioCashKind.Port, r.WorkSerial.ToString());
            if (ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem)) SettleGameRoyalty(studio,r,income);
            r.Distribution = d with { GenericCopies = d.Deferred, PortMonth = month, Deferred = 0 };
            studio.Releases[i] = r;
        }
    }

    private static double StudioGameReceipts(AIStudio.AIGameRelease r, int from, int through)
    {
        if (r.MarketSales is {} sales)
            return sales.Account.Receipts.Where(row => row.Month > from && row.Month <= through).Sum(row => (double)row.Net) +
                sales.Account.RegionalReceipts.Where(row => row.Month > from && row.Month <= through).Sum(row => (double)row.Net) - sales.F17Deductions(from, through);
        var d = r.Distribution;
        int later = d is { PortMonth: >= 0 } ? d.GenericCopies : 0;
        double launch = r.ReleaseMonth > from && r.ReleaseMonth <= through ? (r.Sales - later) * 20d - (d?.FeePaid ?? 0) : 0;
        return launch + (later > 0 && d.PortMonth > from && d.PortMonth <= through ? later * 20d : 0);
    }
}
