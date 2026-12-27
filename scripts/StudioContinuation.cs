using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Godot;

public partial class GameManager
{
    // The same allowlist is used for both directions. Existing base fields and project/team
    // links have their own backwards-compatible format. Never traverse BaseProject here.
    private static readonly JsonSerializerOptions ProjectDetailOptions = new() {
        IncludeFields = true, TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { SelectProjectDetails } }
    };

    private static void SelectProjectDetails(JsonTypeInfo type)
    {
        if (type.Type != typeof(GameProject)) return;
        var names = new HashSet<string>(StringComparer.Ordinal) {
            nameof(GameProject.TotalLifetimeSales), nameof(GameProject.MonthlySalesHistory), nameof(GameProject.MarketingExtensionMonths), nameof(GameProject.BaseProgramScore),
            nameof(GameProject.BaseArtScore), nameof(GameProject.BaseQualityScore), nameof(GameProject.DesignProfile),
            nameof(GameProject.Philosophy), nameof(GameProject.EquippedComponents), nameof(GameProject.SynergyBonus),
            nameof(GameProject.ComponentDevPenalty), nameof(GameProject.DevelopmentCost), nameof(GameProject.PolishMonths),
            nameof(GameProject.PolishStrat), nameof(GameProject.TechDebt), nameof(GameProject.DelayCount),
            nameof(GameProject.HasTriggeredMidDevDecision), nameof(GameProject.HasTriggeredMidDevDecision2), nameof(GameProject.PredecessorSales),
            nameof(GameProject.SequelStrat), nameof(GameProject.LabelName), nameof(GameProject.MonthlySalesBonus), nameof(GameProject.ReviewCardBonus),
            nameof(GameProject.MissingFeatures), nameof(GameProject.PerformanceSpec), nameof(GameProject.PerformanceSprintCompleted),
            nameof(GameProject.MemoryUsage), nameof(GameProject.MemoryCardAdjustment), nameof(GameProject.FpsEstimate),
            nameof(GameProject.CrashRate), nameof(GameProject.ComponentCount), nameof(GameProject.PlatformMemoryLimit),
            nameof(GameProject.PlatformFpsTarget), nameof(GameProject.ThresholdTag), nameof(GameProject.LegendaryLegacy),
            nameof(GameProject.LegacyReputationBonus), nameof(GameProject.GameDescription), nameof(GameProject.AutoTagline),
            nameof(GameProject.GameCoverStyle), nameof(GameProject.QATestReport), nameof(GameProject.SecondaryGenre),
            nameof(GameProject.FusionScore), nameof(GameProject.FusionTag), nameof(GameProject.HasPrototype),
            nameof(GameProject.PrototypeMonths), nameof(GameProject.PrototypeWishlists), nameof(GameProject.ProtoFeedbackScore),
            nameof(GameProject.IsCancelledAfterProto), nameof(GameProject.IsEarlyAccess), nameof(GameProject.EAMonths),
            nameof(GameProject.EARevenue), nameof(GameProject.EAScorePenalty), nameof(GameProject.EAFeedbackScore),
            nameof(GameProject.EACompleted), nameof(GameProject.HasAttendedShow), nameof(GameProject.AttendedShow),
            nameof(GameProject.ShowDemoScore), nameof(GameProject.Crowdfunding), nameof(GameProject.PivotInfo),
            nameof(GameProject.DesignChoices), nameof(GameProject.OnlineServices), nameof(GameProject.F18HostingPaused),
            nameof(GameProject.SprintPlanningPending), nameof(GameProject.LaunchBugEventTriggered),
            nameof(GameProject.StreamerMemeDecisionPending), nameof(GameProject.StagePlan), nameof(GameProject.ModuleLeads), nameof(GameProject.LeadSampleMonth), nameof(GameProject.LeadSampleDays), nameof(GameProject.LeadLevelDays), nameof(GameProject.ConceptFunBonus), nameof(GameProject.ConceptApprovedDay),
            nameof(GameProject.IncludedContent), nameof(GameProject.CatalogueLicenses), nameof(GameProject.ExchangeFamilyId),
            nameof(GameProject.ProductionFunEarned), nameof(GameProject.Commissions), nameof(GameProject.RecoveryWork),
            nameof(GameProject.F06PromisedScore), nameof(GameProject.F06DeliveredDesign), nameof(GameProject.F06DesignProgress),
            nameof(GameProject.F06QAFixesScheduled), nameof(GameProject.F06QAFixCredit), nameof(GameProject.F06FollowupEffect),
            nameof(GameProject.F06MinimumFollowupMonths), nameof(GameProject.F06SignedEngineVersion), nameof(GameProject.F06BaseGameTeamSize),
            nameof(GameProject.F06BaseGamePersonMonths),
            nameof(GameProject.F05Certificate),
            nameof(GameProject.Producer),
        };
        for (int i = type.Properties.Count - 1; i >= 0; i--)
            if (!names.Contains(type.Properties[i].Name)) type.Properties.RemoveAt(i);
    }

    private static JsonElement SaveProjectContinuation(GameProject project) =>
        JsonSerializer.SerializeToElement(project, ProjectDetailOptions);

    private static void RestoreProjectContinuation(JsonElement row, GameProject project)
    {
        bool hasDetails = row.TryGetProperty("continuation", out var saved);
        if (!project.IsReleased && (!hasDetails || !saved.TryGetProperty(nameof(GameProject.ReviewCardBonus), out _)))
        {
            // Older versions stored pending score-card points in the final-score field.
            project.ReviewCardBonus = project.FinalScore;
            project.FinalScore = 0;
        }
        if (hasDetails)
        {
            var shape = ProjectDetailOptions.GetTypeInfo(typeof(GameProject));
            foreach (var field in shape.Properties)
                if (saved.TryGetProperty(field.Name, out var value))
                    field.Set(project, value.Deserialize(field.PropertyType, ProjectDetailOptions));
            project.ModuleLeads ??= new();
            return;
        }
        if (!project.IsReleased || project.MonthsOnMarket < 1) return;

        // Old saves kept units, price, ad settings and cumulative net revenue only.
        // Rebuild the gross forecast with the launch formula, never replay earnings.
        float grossPerUnit = project.PriceModel == PriceModel.Free
            ? Mathf.Lerp(0.3f, 3f, Mathf.Max(0.2f, project.AdIntensity)) : project.SuggestedPrice;
        project.TotalLifetimeSales = Math.Max(0, project.Sales * grossPerUnit);
        if (project.MonthsOnMarket == 1) project.MonthlySalesHistory.Add(project.Revenue);
    }

    private sealed record SalesEntry(int Month, string Game, long Revenue);
    private sealed record ProfitEntry(int Month, long Revenue, long Expense);
    private sealed record PriceEntry(int Month, float Price);
    private sealed record StudioLedger(float TotalRevenue, float MonthlyIncome, float MonthlyExpense,
        float SalaryExpense, float RentExpense, float MarketingExpense, float OutsourceExpense,
        float MonthlyMarketingBudget, bool HasLegalInsurance, bool HasCyberInsurance, int InsuranceExpiryMonth,
        float EngineIncome, float MaxInspiration, bool MonthlyLedgerClosed, float MonthlyCapitalInflow, float MonthlyCapitalOutflow,
        int? LegalInsuranceExpiryMonth = null, int? CyberInsuranceExpiryMonth = null);
    private sealed record StockMarket(bool IsListed, float SharePrice, int SharesOutstanding, float IPOProceeds,
        float DividendRate, float ExpectedProfit, List<PriceEntry> Prices, bool HasTriggeredBankruptcyOffer);
    private sealed record Publishing(bool IsPublisher, int PublishedGameCount, float PublisherReputation, int RefreshCounter,
        List<GameDevManager.PublishedProject> Projects, List<GameDevManager.PublishedDeal> Deals,
        List<GameDevManager.PublishingLabel> Labels, List<string> AcquiredIPs, bool TracksPublishingActivity = false);
    private sealed record StudioFinance(StudioLedger Ledger, StockMarket Stock, Publishing Publishing,
        long GameRevenue, List<SalesEntry> Sales, List<ProfitEntry> Profits, float PlayerTrust,
        int ConsecutiveDelays, int BrokenPromises, List<float> TrustHistory, ResourceManager.CashEntry[] Cashbook = null, bool CountsDeliveredContent = false, IndustryCashYear[] AnnualCash = null,
        Dictionary<string, string> AnnualAwards = null, int? LastPrizeYear = null, CompanyInsuranceBook Insurance = null);

    private string SaveStudioFinance()
    {
        var dev = _devMgr;
        var ledger = new StudioLedger(_res.TotalRevenue, _res.MonthlyIncome, _res.MonthlyExpense, _res.SalaryExpense,
            _res.RentExpense, _res.MarketingExpense, _res.OutsourceExpense, _res.MonthlyMarketingBudget,
            _res.HasLegalInsurance, _res.HasCyberInsurance, _res.InsuranceExpiryMonth, _res.EngineIncome, _res.MaxInspiration, _res.MonthlyLedgerClosed,
            _res.MonthlyCapitalInflow, _res.MonthlyCapitalOutflow, _res.LegalInsuranceExpiryMonth, _res.CyberInsuranceExpiryMonth);
        var stock = new StockMarket(dev.IsListed, dev.SharePrice, dev.SharesOutstanding, dev.IPOProceeds,
            dev.DividendRate, dev.ExpectedProfit, dev.PriceHistory.Select(x => new PriceEntry(x.month, x.price)).ToList(),
            dev.HasTriggeredBankruptcyOffer);
        var publishing = new Publishing(dev.IsPublisher, dev.PublishedGameCount, dev.PublisherReputation, dev._dealRefreshCounter,
            dev.PublishedProjects, dev.AvailableDeals, dev.Labels, dev.AcquiredIPs, TracksPublishingActivity: true);
        return JsonSerializer.Serialize(new StudioFinance(ledger, stock, publishing, dev.TotalRevenue,
            dev.MonthlyRevenueLog.Select(x => new SalesEntry(x.month, x.gameName, x.revenue)).ToList(),
            dev.MonthlyProfitLog.Select(x => new ProfitEntry(x.month, x.revenue, x.expense)).ToList(),
            dev.PlayerTrust, dev.ConsecutiveDelays, dev.BrokenPromises, dev.TrustHistory, _res.Cashbook.ToArray(), CountsDeliveredContent: true, AnnualCash: _res.AnnualCashHistory(),
            AnnualAwards: _marketSys.AwardHistory, LastPrizeYear: _marketSys.LastPrizeYear, Insurance: _insurance));
    }

    private bool RestorePublisherActivity(StudioFinance saved)
    {
        var publishing = saved?.Publishing;
        if (publishing == null) return false;
        if (publishing.TracksPublishingActivity) return publishing.IsPublisher;
        if (publishing.PublishedGameCount > 0 || publishing.Projects?.Count > 0 ||
            publishing.Deals?.Any(d => d.IsPlayerOffer) == true) return true;
        if (!publishing.IsPublisher || _devMgr.CompletedProjects.Count < 2) return publishing.IsPublisher;
        if (publishing.PublisherReputation > 0 || publishing.Labels?.Count > 0 ||
            Industry?.Frontiers?.Restructurings > 0 || Industry?.Frontiers?.Races.Any(r => r.Response == "license") == true) return true;

        // Paid outreach can be declined and sponsored offers can expire. Keep an ambiguous legacy
        // flag when the ledger no longer covers the opening of the career.
        var years = saved.AnnualCash;
        if (years?.Any(y => y.Partial) == true) return true;
        if (years?.Any(y => y.Year == CampaignStartYear) == true)
            return years.Any(y => y.Lines.Any(l => l.Category == "publishing_propose" || y.Year >= 2008 && l.Category == "engine_eco"));
        var entries = saved.Cashbook;
        return entries == null || entries.Length == 0 || entries.Length >= ResourceManager.CashbookLimit || entries[0].Day > 1 ||
            entries.Any(e => e.Category == "publishing_propose" || e.Category == "engine_eco" && e.Detail != null);
    }

    private void RestoreStudioFinance(JsonElement root)
    {
        var dev = _devMgr;
        var saved = root.TryGetProperty("studioFinance", out var block) ? block.Deserialize<StudioFinance>() : null;
        dev.RestoreLegacyProjectLinks(migrateCounts: saved?.CountsDeliveredContent != true);
        // A legacy slot has only cumulative net game receipts, not an itemized cash book.
        var ledger = saved?.Ledger;
        _insurance = saved?.Insurance ?? new();
        _insuranceRevision++;
        _res.RestoreCashbook(saved?.Cashbook);
        _res.RestoreAnnualCash(saved?.AnnualCash);
        _marketSys.AwardHistory = saved?.AnnualAwards ?? new();
        // Older builds paid as December began. Loading that December must not pay again at year end.
        int currentYear = CalendarYearAt(GameMonth);
        _marketSys.LastPrizeYear = saved?.LastPrizeYear ?? (MonthInYear == 12 && _res.AnnualCashHistory().Any(y =>
            y.Year == currentYear && y.Lines.Any(l => l.Category == "award_prize" && l.Income)) ? currentYear : -1);
        RestoreFrontierReceipts();
        dev.TotalRevenue = saved?.GameRevenue ?? (long)dev.CompletedProjects.Sum(p => (double)p.Revenue);
        _res.TotalRevenue = ledger?.TotalRevenue ?? dev.TotalRevenue;
        _res.MonthlyIncome = ledger?.MonthlyIncome ?? 0;
        _res.MonthlyExpense = ledger?.MonthlyExpense ?? 0;
        _res.SalaryExpense = ledger?.SalaryExpense ?? 0;
        _res.RentExpense = ledger?.RentExpense ?? 0;
        _res.MarketingExpense = ledger?.MarketingExpense ?? 0;
        _res.OutsourceExpense = ledger?.OutsourceExpense ?? 0;
        _res.MonthlyMarketingBudget = ledger?.MonthlyMarketingBudget ?? 0;
        _res.HasLegalInsurance = ledger?.HasLegalInsurance ?? false;
        _res.HasCyberInsurance = ledger?.HasCyberInsurance ?? false;
        _res.LegalInsuranceExpiryMonth = ledger?.LegalInsuranceExpiryMonth ?? ledger?.InsuranceExpiryMonth ?? 0;
        _res.CyberInsuranceExpiryMonth = ledger?.CyberInsuranceExpiryMonth ?? ledger?.InsuranceExpiryMonth ?? 0;
        _res.EngineIncome = ledger?.EngineIncome ?? 0;
        _res.MonthlyLedgerClosed = ledger?.MonthlyLedgerClosed ?? false;
        _res.MonthlyCapitalInflow = ledger?.MonthlyCapitalInflow ?? 0;
        _res.MonthlyCapitalOutflow = ledger?.MonthlyCapitalOutflow ?? 0;
        _res.MaxInspiration = ledger?.MaxInspiration ?? Math.Max(100, _res.Inspiration);
        var stock = saved?.Stock;
        dev.IsListed = stock?.IsListed ?? false;
        dev.SharePrice = stock?.SharePrice ?? 100;
        dev.SharesOutstanding = stock?.SharesOutstanding ?? 10000;
        dev.IPOProceeds = stock?.IPOProceeds ?? 0;
        dev.DividendRate = stock?.DividendRate ?? 0;
        dev.ExpectedProfit = stock?.ExpectedProfit ?? 0;
        dev.HasTriggeredBankruptcyOffer = stock?.HasTriggeredBankruptcyOffer ?? false;
        var publishing = saved?.Publishing;
        dev.IsPublisher = RestorePublisherActivity(saved);
        dev.PublishedGameCount = publishing?.PublishedGameCount ?? 0;
        dev.PublisherReputation = publishing?.PublisherReputation ?? 0;
        dev._dealRefreshCounter = publishing?.RefreshCounter ?? 0;
        dev.PlayerTrust = saved?.PlayerTrust ?? 50;
        dev.ConsecutiveDelays = saved?.ConsecutiveDelays ?? 0;
        dev.BrokenPromises = saved?.BrokenPromises ?? 0;
        static void Restore<T>(List<T> target, IEnumerable<T> entries)
        {
            target.Clear();
            if (entries != null) target.AddRange(entries);
        }
        dev.PriceHistory.Clear();
        if (stock?.Prices != null)
            foreach (var point in stock.Prices) StudioShares.RecordClose(dev.PriceHistory, point.Month, point.Price);
        Restore(dev.AvailableDeals, publishing?.Deals);
        Restore(dev.PublishedProjects, publishing?.Projects);
        Restore(dev.Labels, publishing?.Labels);
        Restore(dev.AcquiredIPs, publishing?.AcquiredIPs);
        Restore(dev.TrustHistory, saved?.TrustHistory);
        Restore(dev.MonthlyRevenueLog, saved?.Sales?.Select(x => (x.Month, x.Game, x.Revenue)));
        Restore(dev.MonthlyProfitLog, saved?.Profits?.Select(x => (x.Month, x.Revenue, x.Expense)));
    }
}
