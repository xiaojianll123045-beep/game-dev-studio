using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private AIStudio CompanyFundingRival(int id) => _competitor?.Studios.FirstOrDefault(studio =>
        studio.IsOperating && CompetitorCompanyId(studio.Name) == id);

    internal bool SetCompanyFundingApplication(CompanyFundingApplication application)
    {
        if (!HasIndustryCampaign || _gameOver || ModDecisionReadOnly || application == null) return false;
        var studio = application.CompanyId == 0 ? null : CompanyFundingRival(application.CompanyId);
        if (application.CompanyId != 0 && !IndependentFundingRival(studio)) return false;
        if (application.Kind == CompanyFundingKind.IndustrySubsidy)
        {
            if (application.CompanyId == 0) RestoreUnquotedLanguageFundingProjects();
            if (ReadCompanySubsidyProject(application) is not { Abandoned: false, Published: false }) return false;
        }
        if (application.Kind == CompanyFundingKind.GovernmentFund) {
            application = application with { RegionId = FundingHomeRegion(studio) };
            if (!PreviewGovernmentFund(application).Available) return false;
        }
        return OperatingCompany.Funding.SetApplication(application);
    }

    private bool IndependentFundingRival(AIStudio studio) => studio is { IsOperating: true, IsAcquired: false } &&
        !ControlsCorporateStudio(studio) && FindRivalFirm(studio.Name) is not { Parent.Length: > 0 };

    internal bool EndPlayerSubsidy()
    {
        if (!HasIndustryCampaign || _closingMonth || _gameOver || ModDecisionReadOnly ||
            OperatingCompany.Funding.Awards.GetValueOrDefault(0) is not { Status: CompanyFundingStatus.Active } award ||
            award.Application.Kind != CompanyFundingKind.IndustrySubsidy || award.TerminationRequested) return false;
        award.TerminationRequested = true;
        return true;
    }

    internal bool WithdrawCompanyFundingApplication(int companyId) => HasIndustryCampaign && !ModDecisionReadOnly &&
        OperatingCompany.Funding.Applications.Remove(companyId);

    internal IReadOnlyList<CompanyFundingMonthlyNotice> CompanyFundingNotices => HasIndustryCampaign
        ? OperatingCompany.Funding.MonthlyNotices : Array.Empty<CompanyFundingMonthlyNotice>();

    internal bool RegisterCompanySubsidyProject(CompanySubsidyProjectTerms terms)
    {
        if (!HasIndustryCampaign || terms == null || string.IsNullOrWhiteSpace(terms.Id) || terms.OwnerId < 0 ||
            terms.EstimatedMonths is <= 0 or > 1_000_000 || terms.LaborBudget <= 0 || terms.StartMonth < 0 || terms.StartMonth > GameMonth ||
            !Enum.IsDefined(terms.Kind)) return false;
        return OperatingCompany.Funding.ProjectTerms.TryAdd(terms.Id, terms);
    }

    internal CompanyFundingProject SubsidyProjectFromProgress(string projectId, int ownerId, decimal progress,
        int? publishedMonth, bool abandoned = false)
    {
        if (!OperatingCompany.Funding.ProjectTerms.TryGetValue(projectId, out var terms)) return null;
        return new(projectId, ownerId, terms.Kind, terms.StartMonth, terms.EstimatedMonths, terms.LaborBudget,
            progress, publishedMonth.HasValue, abandoned, publishedMonth);
    }

    private CompanyFundingProject ReadCompanySubsidyProject(CompanyFundingApplication application)
    {
        if (application.Kind != CompanyFundingKind.IndustrySubsidy || string.IsNullOrWhiteSpace(application.ProjectId) ||
            !OperatingCompany.Funding.ProjectTerms.TryGetValue(application.ProjectId, out var terms) ||
            terms.OwnerId != application.CompanyId) return null;
        if (CompanyFundingProjectSnapshot?.Invoke(application) is { } supplied) return supplied;
        var studio = terms.OwnerId == 0 ? null : CompanyFundingRival(terms.OwnerId);
        string identity = terms.OwnerId == 0 ? TechAvailabilityState.PlayerCompanyId :
            studio == null ? null : CompetitorAI.IndustryStudioId(studio);
        if (identity == null || (studio == null ? CapitalControlled || PlayerFinanceControlLost : !IndependentFundingRival(studio))) return null;
        if (terms.Kind == SubsidizedProjectKind.Language)
        {
            var language = LanguageResearch.Projects.FirstOrDefault(p => p.Id == terms.Id && p.CompanyId == identity && p.Plan != null);
            if (language != null)
                return SubsidyProjectFromProgress(terms.Id, terms.OwnerId, language.CompletedPersonMonths / language.RequiredPersonMonths,
                    language.State == LanguageResearchState.Completed
                        ? Math.Max(0, (language.CompletedYear - CampaignStartYear) * 12 + language.CompletedMonth - 1) : null,
                    language.State == LanguageResearchState.Aborted);
            var historical = _rivalProductResearch.Active.FirstOrDefault(p => p.Kind == RivalProductKind.HistoricalLanguage &&
                p.Id == terms.Id && p.CompanyId == identity);
            int? published = TechAvailability.GetLanguagePublisher(terms.Id) == identity
                ? TechAvailability.GetLanguageReadyMonth(identity, terms.Id) : null;
            return SubsidyProjectFromProgress(terms.Id, terms.OwnerId,
                historical == null ? 0m : historical.CompletedPersonMonths / historical.RequiredPersonMonths,
                published, historical == null && !published.HasValue);
        }
        if (terms.Kind == SubsidizedProjectKind.OperatingSystem &&
            OsProjects.Projects.LastOrDefault(p => p.Id == terms.Id && p.CompanyId == identity) is { } os)
            return SubsidyProjectFromProgress(terms.Id, terms.OwnerId, (decimal)os.Progress,
                OsProjects.FindProduct(os.Id)?.Versions.FirstOrDefault()?.ReleasedMonth, os.Status == OsProjectStatus.Cancelled);
        string chipOwner = TechParty(studio);
        if (terms.Kind == SubsidizedProjectKind.Chip &&
            HardwareDevelopment.Chips.FirstOrDefault(p => p.Id == terms.Id && p.Spec.OwnerId == chipOwner) is { } chip)
            return SubsidyProjectFromProgress(terms.Id, terms.OwnerId, (decimal)(1 - chip.RemainingPersonYears / chip.DesignPersonYears), chip.PublishedMonth);
        return null;
    }

    // Optional overrides allow controlled scenarios to supply their own budget and evidence.
    internal Func<int, decimal> CompanyFundingBudget { get; set; }
    internal Func<CompanyFundingApplication, CompanyFundingProject> CompanyFundingProjectSnapshot { get; set; }
    internal Func<CompanyFundingApplication, decimal> GovernmentFundMetric { get; set; }
    internal Func<CompanyFundingApplication, decimal?> CompanyFundingPolicyPriority { get; set; }

    internal (bool Available, decimal Amount, decimal MinimumJobs, decimal Baseline, string Reason) PreviewGovernmentFund(CompanyFundingApplication application)
    {
        if (!HasIndustryCampaign || application == null || application.Kind != CompanyFundingKind.GovernmentFund)
            return (false, 0, 0, 0, Loc.Tr("fix.f22.unavailable"));
        var facts = CompanyFundingSnapshot(application);
        var quote = CompanyFundingBook.CreateAward(GameMonth, application with { MetricTarget = 0 }, facts, previewRequiredTarget: true);
        if (quote == null) return (false, 0, 0, 0, Loc.Tr("fix.f22.unavailable"));
        decimal minimum = quote.NetJobsTarget.GetValueOrDefault();
        bool available = application.MetricTarget >= minimum && application.MetricTarget == decimal.Truncate(application.MetricTarget);
        return (available, quote.Amount, minimum, quote.EmploymentBaseline.GetValueOrDefault(),
            available ? null : Loc.TrF("fix.f22.fund_jobs_minimum", minimum));
    }

    private CompanyFundingFacts CompanyFundingSnapshot(CompanyFundingApplication application)
    {
        int id = application.CompanyId;
        var studio = id == 0 ? null : CompanyFundingRival(id);
        if (id != 0 && !IndependentFundingRival(studio)) return null;
        int count = studio?.EmployeeCount ?? CompanyRosterCount;
        bool listed = studio?.IsListed ?? _devMgr.IsListed;
        var project = ReadCompanySubsidyProject(application);
        string region = FundingHomeRegion(studio);
        decimal? priority = CompanyFundingPolicyPriority == null ? FundingPolicyPriority(studio, region, project) :
            CompanyFundingPolicyPriority(application);
        double companyValue = application.Kind == CompanyFundingKind.GovernmentFund ? CompanyEquityValue(id, studio) : 0;
        decimal valuation = double.IsFinite(companyValue) ? (decimal)Math.Clamp(companyValue, 0, 1e15) : 0;
        int jobs = application.Kind == CompanyFundingKind.GovernmentFund ? RegionalFundingJobs(studio, application.RegionId ?? region) : 0;
        double monthlyPayroll = application.Kind != CompanyFundingKind.GovernmentFund ? 0 :
            studio == null ? _empMgr.Employees.Where(e => !e.IsFounder).Sum(e => (double)IndustryPayrollCost(e)) : studio.ContractWages();
        return new CompanyFundingFacts(id, count, listed, valuation, FundingMarketScale(Math.Max(0, GameMonth - 1)), project,
            GovernmentFundMetric?.Invoke(application) ?? jobs, priority ?? 0, priority.HasValue) {
            AnnualPayPerJob = (decimal)(12 * Math.Max(0, monthlyPayroll) / Math.Max(1, studio?.EmployeeCount ?? _empMgr.Employees.Count(e => !e.IsFounder)))
        };
    }
    internal Func<int, IEnumerable<CompanyFundingApplication>> RivalFundingApplications { get; set; }
    // A third-party transfer can be supplied by the share register. Otherwise the issuer buys back at current equity value.
    internal Func<int, int, bool> TransferGovernmentFundShares { get; set; }

    private bool RetireGovernmentFundShares(int id, int shares)
    {
        if (TransferGovernmentFundShares?.Invoke(id, shares) == true) return true;
        var studio = id == 0 ? null : CompanyFundingRival(id);
        if (id != 0 && studio == null) return false;
        int totalShares = studio?.SharesOutstanding ?? IssuerShares;
        double value = CompanyEquityValue(id, studio);
        if (totalShares < shares || shares <= 0 || !double.IsFinite(value) || value is < 0 or > 1e15) return false;
        decimal price = decimal.Round((decimal)value * shares / totalShares, 2);
        decimal cash = studio?.Wallet.Available ?? _res.AvailableForBank(price);
        if (cash < price || !TryRetireCompanyFundEquity(id, shares)) return false;
        if (studio != null) studio.PostCash(-(double)price, StudioCashKind.EquityTrade, "government-fund-exit", exact: -price);
        else if (!_res.PostExactCorporateCash(-price, "buy_stock", "company.operations.fund_buyback"))
            throw new InvalidOperationException("Identical quoted government fund exit no longer affordable");
        else _res.MonthlyCapitalOutflow += (float)price;
        return true;
    }

    internal void CloseCompanyPublicFunding()
    {
        if (!HasIndustryCampaign) return;
        // GameMonth advances before close. A January settlement closes at the February boundary.
        int month = GameMonth - 1;
        if (month < 0 || month <= OperatingCompany.Funding.LastClosedMonth) return;
        bool january = month % 12 == 0;
        if (january) RestoreUnquotedLanguageFundingProjects();
        if (january && ModAPI.IsFeatureEnabled(ModAPI.Features.CompetitorSystem))
        {
            foreach (int id in OperatingCompany.Funding.Applications.Keys.Where(id => id > 0 &&
                !OperatingCompany.Funding.Awards.ContainsKey(id)).ToArray())
                OperatingCompany.Funding.Applications.Remove(id);
            var candidates = RivalFundingApplications?.Invoke(month) ?? PlanRivalFundingApplications(month);
            foreach (var application in candidates.Where(a => a is { CompanyId: > 0 }))
                SetCompanyFundingApplication(application);
        }
        SettleTalentShareRegister();
        decimal budget = january ? CompanyFundingBudget?.Invoke(month) ?? CompanyFundingBook.BaseFundCap * FundingMarketScale(month) : 0m;
        OperatingCompany.Funding.Close(month, january, decimal.Round(budget, 2), new CompanyFundingHost(this, month));
        OperatingCompany.Funding.ValidateCapital(month);
    }

    private sealed class CompanyFundingHost(GameManager gm, int month) : ICompanyFundingHost
    {
        private CompanyFundingBook Book => gm.OperatingCompany.Funding;
        public CompanyFundingFacts FundingFacts(CompanyFundingApplication application) => gm.CompanyFundingSnapshot(application);

        public bool PostSubsidy(int companyId, decimal amount)
        {
            string project = (Book.Awards.GetValueOrDefault(companyId)?.Application ?? Book.Applications.GetValueOrDefault(companyId))?.ProjectId;
            AIStudio studio = null;
            if (companyId == 0) {
                if (!gm._res.PostExactCorporateCash(amount, "industry_subsidy", amount < 0
                    ? "company.operations.subsidy_repayment" : "company.operations.subsidy")) return false;
            } else {
                studio = gm.CompanyFundingRival(companyId);
                if (studio == null || amount < 0 && studio.Wallet.Available < -amount) return false;
                studio.PostCash((double)amount, amount < 0 ? StudioCashKind.Expense : StudioCashKind.Grant, "industry_subsidy", exact: amount);
            }
            gm.F21RecordResearch(studio, project, subsidy: amount);
            return true;
        }

        public bool IssueFundEquity(int companyId, decimal fraction, decimal proceeds, out int shares) =>
            gm.TryIssueCompanyFundEquity(companyId, (double)fraction, proceeds, out shares);

        public bool ExitFundEquity(int companyId, int shares) => gm.RetireGovernmentFundShares(companyId, shares);
        public void FundingNotice(int companyId, CompanyFundingKind kind, string reasonKey)
        {
            Book.MonthlyNotices.Add(new(month, companyId, reasonKey));
            if (companyId != 0) return;
            var assessment = kind == CompanyFundingKind.IndustrySubsidy
                ? InboxEventKind.CompanySubsidyAssessment : InboxEventKind.CompanyFundAssessment;
            gm.RecordInboxItem(assessment, "public-funding/" + kind, gm.Founder.CompanyName,
                FormattableString.Invariant($"{month}/{reasonKey}"), requiresDecision: false, detail: reasonKey);
        }
    }
}
