using System;
using System.Linq;
using System.Collections.Generic;

internal enum SoftwareCustomStatus { InProgress, Delivered, Breached }
internal sealed record SoftwareCustomTender(string Id, string Region, SoftwareCategory Category, SoftwareSystemSupport System,
    int OfferMonth, int DueMonth, int MinimumScope, int RequiredFeatures, string ExtensionLanguage,
    bool RequiresCompliance, long Fee, long Bond, int MinimumQuality, int MaximumBugs);
internal sealed class SoftwareCustomOrder
{
    public SoftwareCustomTender Tender { get; set; }
    public int AcceptedStages { get; set; }
    public SoftwareCustomStatus Status { get; set; }
}
internal sealed record SoftwareCustomMilestone(double Progress, long AcceptancePayment, long DeliveryCost, bool Accepted);
internal sealed record SoftwareCustomQuote(SoftwareCustomTender Tender, IReadOnlyList<SoftwareCustomMilestone> Milestones, string BlockKey)
{
    internal bool CanApply => BlockKey == null;
    internal string DisabledReason => BlockKey == null ? "" : Loc.Tr(BlockKey);
    internal long UpfrontCost => Tender?.Bond ?? 0;
}

internal static partial class FixF09SoftwareBusiness
{
    internal static SoftwareCustomTender CustomTender(string region, SoftwareCategory category, SoftwareSystemSupport system, int year, int month)
    {
        var rules = Rules;
        int index = Array.IndexOf(RegionalMarket.Regions.ToArray(), region);
        int rotation = (int)((month * 17L + (int)category * 11L + index * 23L + system.MajorVersion) % 100);
        int scope = rotation % rules.CustomBaseFees.Length;
        int features = 1 << (rotation % 3);
        if (scope == 2) features |= 1 << ((rotation + 1) % 3);
        var segment = new SoftwareMarketSegment(region, category, MarketBuyer.LargeBusiness, system, features, scope);
        var request = Request(segment, year, month, null);
        long fee = (long)decimal.Floor(rules.CustomBaseFees[scope] * RegionBudgetFactor(region));
        string id = FormattableString.Invariant($"custom/{month}/{region}/{category}/{system.SystemId}/{system.MajorVersion}");
        return new(id, region, category, system, month, month + rules.CustomMonths, scope, features,
            request.ExtensionLanguage, request.RequiresCompliance, fee, (long)decimal.Floor(fee * rules.CustomPenalty),
            rules.CustomMinimumQuality, rules.CustomMaximumBugs);
    }

    internal static bool MeetsCustomSpecification(SoftwareProject plan, SoftwareCustomTender tender, IEnumerable<SoftwareSystemSupport> targets) =>
        plan?.ProductLine is { } line && plan.Genre == (int)tender.Category && plan.Scope >= tender.MinimumScope &&
        (plan.Features & tender.RequiredFeatures) == tender.RequiredFeatures && targets.Contains(tender.System) &&
        (tender.ExtensionLanguage == null || line.ExtensionLanguages.Contains(tender.ExtensionLanguage)) &&
        (!tender.RequiresCompliance || line.ComplianceRegions.Contains(tender.Region));

    internal static SoftwareCustomMilestone[] CustomMilestones(SoftwareCustomTender tender, int accepted = 0)
    {
        var milestones = new SoftwareCustomMilestone[Rules.CustomStageShares.Length];
        long remaining = tender.Fee;
        for (int i = 0; i < milestones.Length; i++)
        {
            long payment = i == milestones.Length - 1 ? remaining : (long)decimal.Floor(tender.Fee * Rules.CustomStageShares[i]);
            remaining -= payment;
            milestones[i] = new(100d * (i + 1) / milestones.Length, payment,
                (long)decimal.Ceiling(tender.Fee * Rules.CustomDeliveryCosts[i]), i < accepted);
        }
        return milestones;
    }

    internal static void AdvanceCustomOrder(SoftwareProject plan, int month, Func<long, bool> pay, Action<long> receive) =>
        AdvanceCustomOrder(plan, month, pay, (_, amount) => receive(amount));

    internal static void AdvanceCustomOrder(SoftwareProject plan, int month, Func<long, bool> pay, Action<int, long> receive)
    {
        if (plan.F09CustomOrder is not { Status: SoftwareCustomStatus.InProgress } order) return;
        if (month > order.Tender.DueMonth)
        {
            order.Status = SoftwareCustomStatus.Breached;
            return;
        }
        if (!MeetsCustomSpecification(plan, order.Tender, plan.ProductLine.Targets)) return;
        var milestones = CustomMilestones(order.Tender, order.AcceptedStages);
        while (order.AcceptedStages < milestones.Length)
        {
            int index = order.AcceptedStages;
            var stage = milestones[index];
            bool final = index == milestones.Length - 1;
            if (plan.Progress + 1e-8 < stage.Progress || final &&
                (SoftwareMarket.Rating(plan) < order.Tender.MinimumQuality || plan.Bugs > order.Tender.MaximumBugs) ||
                !pay(stage.DeliveryCost)) return;
            order.AcceptedStages++;
            if (final) order.Status = SoftwareCustomStatus.Delivered;
            receive(index, stage.AcceptancePayment + (final ? order.Tender.Bond : 0));
        }
    }

    internal static bool ValidCustomOrder(SoftwareCustomOrder order) => order == null ||
        order.Tender is { Fee: > 0, Bond: >= 0, System: not null, RequiredFeatures: > 0, OfferMonth: >= 0 } tender &&
        tender.DueMonth > tender.OfferMonth && tender.Bond <= tender.Fee && Enum.IsDefined(order.Status) &&
        order.AcceptedStages >= 0 && order.AcceptedStages <= 3 && (order.AcceptedStages == 3) == (order.Status == SoftwareCustomStatus.Delivered);
}

public partial class GameManager
{
    internal SoftwareCustomTender ReadF09CustomTender(string region, SoftwareCategory category, SoftwareSystemSupport system)
    {
        if (!HasIndustryCampaign || !RegionalMarket.Regions.Contains(region) || !Enum.IsDefined(category) ||
            system == null || string.IsNullOrWhiteSpace(system.SystemId) || system.MajorVersion < 0 ||
            !SoftwareCategoryReady(category)) return null;
        var installed = ReadHardwareSystemMarket(system.SystemId, system.MajorVersion, region, GameMonth);
        return installed.ActiveUnits > 0 ? FixF09SoftwareBusiness.CustomTender(region, category, system, SoftwareYear, GameMonth) : null;
    }

    internal IReadOnlyList<SoftwareCustomTender> ReadF09CustomTenders(string region, SoftwareCategory category)
    {
        if (!HasIndustryCampaign || !RegionalMarket.Regions.Contains(region) || !Enum.IsDefined(category))
            return Array.Empty<SoftwareCustomTender>();
        return HardwareDevelopment.HardwareSystemSales.Where(sale => sale.Region == region && sale.Month <= GameMonth &&
                !string.IsNullOrWhiteSpace(sale.SystemId) && sale.MajorVersion >= 0)
            .Select(sale => new SoftwareSystemSupport(sale.SystemId, sale.MajorVersion)).Distinct()
            .OrderBy(system => system.SystemId, StringComparer.Ordinal).ThenBy(system => system.MajorVersion)
            .Select(system => ReadF09CustomTender(region, category, system)).Where(tender => tender != null && F09TenderUnclaimed(tender)).ToArray();
    }

    private bool F09TenderUnclaimed(SoftwareCustomTender tender) =>
        !_software.RegionalMarket.F09AwardedCustomTenders.ContainsKey(tender.Id);

    internal SoftwareCustomQuote PreviewF09CustomOrder(SoftwareProject plan, SoftwareCustomTender tender, IAdaptationMatrix matrix,
        IReadOnlyList<SoftwareAdaptationTarget> routes, AdaptationProjectSize size)
    {
        string block = tender == null || ReadF09CustomTender(tender.Region, tender.Category, tender.System) != tender ||
            !F09TenderUnclaimed(tender) || plan == null || _software.Draft != plan || plan.F09CustomOrder != null ||
            plan.Progress != 0 || matrix == null || routes == null ? "fix.f09.unavailable" : null;
        if (block == null)
        {
            if (plan.ProductLine == null)
                return new(tender, FixF09SoftwareBusiness.CustomMilestones(tender), "fix.f09.unavailable");
            var line = plan.ProductLine;
            var quote = QuoteF10SoftwareRoutes(plan, routes, size);
            if (quote.BlockReason != null || !FixF09SoftwareBusiness.MeetsCustomSpecification(plan, tender, quote.Systems))
                block = "fix.f09.custom_specification";
            else
            {
                var purchase = B05QuoteSoftwareTechnology(line, SoftwareDeliveryStaff().Count(), quote.Systems.Concat(quote.Ports.Select(port => port.System)));
                if (purchase.BlockReason != null) block = "fix.f09.unavailable";
                else if (!F11CanPay(ProductResearchCompany, tender.Bond + purchase.Cost)) block = "fix.f09.insufficient_cash";
            }
        }
        return new(tender, tender == null ? Array.Empty<SoftwareCustomMilestone>() : FixF09SoftwareBusiness.CustomMilestones(tender), block);
    }

    internal bool TryStartF09CustomOrder(SoftwareProject plan, SoftwareCustomTender tender, IAdaptationMatrix matrix,
        IReadOnlyList<SoftwareAdaptationTarget> routes, AdaptationProjectSize size)
    {
        if (!PreviewF09CustomOrder(plan, tender, matrix, routes, size).CanApply) return false;
        var line = plan.ProductLine;
        var (name, targets, independent, multiplier) = (plan.Name, line.Targets, line.IndependentPorts, line.MainProjectWorkMultiplier);
        if (!TryStartSoftwareProduct(plan, routes, size)) return false;
        if (!AttachF09CustomOrder(plan, tender, amount => _res.SpendMoney(amount, "software_service", plan.Name)))
        {
            (plan.Name, line.Targets, line.IndependentPorts, line.MainProjectWorkMultiplier) = (name, targets, independent, multiplier);
            _software.Current = null;
            _software.Draft = plan;
            return false;
        }
        return true;
    }

    private bool AttachF09CustomOrder(SoftwareProject plan, SoftwareCustomTender tender, Func<long, bool> pay)
    {
        if (!F09TenderUnclaimed(tender) || !FixF09SoftwareBusiness.MeetsCustomSpecification(plan, tender, plan.ProductLine.Targets) ||
            !pay(tender.Bond)) return false;
        var awards = _software.RegionalMarket.F09AwardedCustomTenders;
        foreach (var old in awards.Where(entry => entry.Value < tender.OfferMonth).Select(entry => entry.Key).ToArray()) awards.Remove(old);
        awards.Add(tender.Id, tender.OfferMonth);
        plan.F09CustomOrder = new() { Tender = tender };
        return true;
    }

    internal SoftwareCustomOrder ReadF09LastDeliveredCustomOrder() => _software.F09LastDeliveredCustomOrder;

    internal SoftwareCustomQuote ReadF09CustomOrder(SoftwareProject plan) => plan?.F09CustomOrder is { } order
        ? new(order.Tender, FixF09SoftwareBusiness.CustomMilestones(order.Tender, order.AcceptedStages), null)
        : new(null, Array.Empty<SoftwareCustomMilestone>(), "fix.f09.unavailable");

    private void AdvanceF09PlayerCustomOrder(SoftwareProject plan, int month)
    {
        if (plan.F09CustomOrder is not { Status: SoftwareCustomStatus.InProgress }) return;
        FixF09SoftwareBusiness.AdvanceCustomOrder(plan, month,
            amount => _res.SpendMoney(amount, "software_service", plan.Name), amount =>
            {
                _res.EarnMoney(amount, "software", plan.Name, "cashbook.software.remittance");
                _devMgr.TotalRevenue += amount;
                _devMgr.MonthlyRevenueLog.Add((month, plan.Name, amount));
            });
        if (plan.F09CustomOrder.Status == SoftwareCustomStatus.Delivered)
        {
            _software.F09LastDeliveredCustomOrder = plan.F09CustomOrder;
            _software.Current = null;
        }
    }

    private SoftwareCustomTender PrepareF09RivalCustomOrder(SoftwareProject plan, string home)
    {
        var tender = ReadF09CustomTender(home, (SoftwareCategory)plan.Genre, plan.ProductLine.Targets[0]);
        if (tender == null || !F09TenderUnclaimed(tender)) return null;
        if (tender.ExtensionLanguage != null && !plan.ProductLine.ExtensionLanguages.Contains(tender.ExtensionLanguage) || tender.RequiresCompliance) return null;
        plan.Scope = tender.MinimumScope;
        plan.Features = tender.RequiredFeatures;
        return tender;
    }
}
