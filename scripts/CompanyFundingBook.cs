using System;
using System.Collections.Generic;
using System.Linq;

public sealed record CompanyFundingMonthlyNotice(int Month, int CompanyId, string ReasonKey);

public enum CompanyFundingKind { IndustrySubsidy, GovernmentFund }
public enum CompanyFundingStatus { Active, RepaymentDue, Corrective, ExitDue }
public enum SubsidizedProjectKind { Language, OperatingSystem, Chip }

public sealed record CompanyFundingApplication(int CompanyId, CompanyFundingKind Kind, string ProjectId,
    decimal EquityFraction, decimal MetricTarget)
{
    public string RegionId { get; init; }
}

public sealed record CompanySubsidyProjectTerms(string Id, int OwnerId, SubsidizedProjectKind Kind, int StartMonth,
    int EstimatedMonths, decimal LaborBudget);

internal sealed record CompanyFundingProject(string Id, int OwnerId, SubsidizedProjectKind Kind, int StartMonth,
    int EstimatedMonths, decimal LaborBudget, decimal Progress, bool Published, bool Abandoned, int? PublishedMonth = null);
internal sealed record CompanyFundingFacts(int CompanyId, int RosterCount, bool Listed, decimal Valuation,
    decimal MarketScale, CompanyFundingProject Project, decimal ActualMetric, decimal ApprovalPriority, bool PolicyEligible)
{
    internal decimal AnnualPayPerJob { get; init; }
}

public sealed class CompanyFundingAward
{
    public CompanyFundingApplication Application { get; set; }
    public CompanyFundingStatus Status { get; set; }
    public int ApprovedMonth { get; set; }
    public int EndMonth { get; set; }
    public int NextReviewMonth { get; set; }
    public int MissedReviews { get; set; }
    public int PaidMilestones { get; set; }
    public decimal Amount { get; set; }
    public decimal Paid { get; set; }
    public int Shares { get; set; }
    public bool TerminationRequested { get; set; }
    public decimal? EmploymentBaseline { get; set; }
    public decimal? NetJobsTarget { get; set; }
}

internal interface ICompanyFundingHost
{
    CompanyFundingFacts FundingFacts(CompanyFundingApplication application);
    bool PostSubsidy(int companyId, decimal amount);
    bool IssueFundEquity(int companyId, decimal fraction, decimal proceeds, out int shares);
    bool ExitFundEquity(int companyId, int shares);
    void FundingNotice(int companyId, CompanyFundingKind kind, string reasonKey);
}

public sealed class CompanyFundingBook
{
    public Dictionary<int, CompanyFundingApplication> Applications { get; set; } = new();
    public Dictionary<int, CompanyFundingAward> Awards { get; set; } = new();
    public Dictionary<string, CompanySubsidyProjectTerms> ProjectTerms { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<int, int> BarsUntil { get; set; } = new();
    public int LastClosedMonth { get; set; } = -1;
    public int PoolOpeningMonth { get; set; } = -1;
    public decimal PoolBudget { get; set; }
    public decimal PoolCommitted { get; set; }
    public Dictionary<int, decimal> AnnualCommitments { get; set; }

    internal void ValidateCapital(int month)
    {
        if (LastClosedMonth < -1 || LastClosedMonth > month || PoolOpeningMonth < -1 || PoolOpeningMonth > LastClosedMonth ||
            PoolBudget < 0 || PoolCommitted < 0 || PoolCommitted > PoolBudget || Awards == null)
            throw new System.Text.Json.JsonException("Invalid public funding balance");
        decimal remaining = PoolCommitted;
        if (AnnualCommitments != null) {
            foreach (var (id, amount) in AnnualCommitments) {
                if (id < 0 || amount <= 0 || amount > remaining) throw new System.Text.Json.JsonException("Invalid public commitment");
                remaining -= amount;
            }
            if (remaining != 0) throw new System.Text.Json.JsonException("Unreconciled public commitments");
        }
        foreach (var (id, award) in Awards) {
            if (award?.Application is not {} app || app.CompanyId != id || !Enum.IsDefined(app.Kind) ||
                award.Amount <= 0 || award.Paid < 0 || award.Paid > award.Amount || award.ApprovedMonth > LastClosedMonth ||
                award.ApprovedMonth == PoolOpeningMonth && AnnualCommitments != null && AnnualCommitments.GetValueOrDefault(id) != award.Amount ||
                (app.Kind == CompanyFundingKind.GovernmentFund ? award.Paid != award.Amount :
                    award.PaidMilestones is < 1 or > 3 || award.Paid != MilestoneAmount(award.Amount, award.PaidMilestones)))
                throw new System.Text.Json.JsonException("Invalid public funding payment");
        }
    }
    internal const decimal BaseFundCap = 50_000_000m;
    public List<CompanyFundingMonthlyNotice> MonthlyNotices { get; set; } = new();

    internal bool SetApplication(CompanyFundingApplication application)
    {
        if (application == null || application.CompanyId < 0 || !Enum.IsDefined(application.Kind)) return false;
        if (application.Kind == CompanyFundingKind.IndustrySubsidy && string.IsNullOrWhiteSpace(application.ProjectId)) return false;
        if (application.Kind == CompanyFundingKind.GovernmentFund &&
            (application.EquityFraction is < 0.10m or > 0.15m || application.MetricTarget <= 0)) return false;
        Applications[application.CompanyId] = application;
        return true;
    }

    // 数值稿 §6.2、§6.9。申请在每年一月，以同一个资金池和统一口径比较玩家及 AI。
    internal void Close(int month, bool january, decimal annualBudget, ICompanyFundingHost host)
    {
        if (month <= LastClosedMonth) return;
        var alreadyHeld = Awards.Keys.ToHashSet();
        foreach (var (id, award) in Awards.OrderBy(pair => pair.Key).ToArray())
            Advance(month, id, award, host);

        if (january)
        {
            PoolOpeningMonth = month;
            PoolBudget = Math.Max(0m, annualBudget);
            PoolCommitted = 0m;
            AnnualCommitments = new();
            var candidates = Applications.Values.Where(a => !alreadyHeld.Contains(a.CompanyId) &&
                BarsUntil.GetValueOrDefault(a.CompanyId) <= month)
                .Select(a => (Application: a, Facts: host.FundingFacts(a)))
                .OrderByDescending(row => row.Facts?.ApprovalPriority ?? decimal.MinValue)
                .ThenBy(row => row.Application.CompanyId);
            foreach (var (application, facts) in candidates)
            {
                var award = CreateAward(month, application, facts);
                if (award == null || award.Amount > PoolBudget - PoolCommitted || !OpenAward(award, facts, host))
                {
                    host.FundingNotice(application.CompanyId, application.Kind, "company.operations.funding.declined");
                    continue;
                }
                PoolCommitted += award.Amount;
                AnnualCommitments.Add(application.CompanyId, award.Amount);
                Awards.Add(application.CompanyId, award);
                host.FundingNotice(application.CompanyId, application.Kind, "company.operations.funding.approved");
            }
        }
        LastClosedMonth = month;
    }

    internal static decimal MinimumNewJobs(decimal grant, decimal baseline, decimal annualPay)
    {
        var policy = F22Policy.Value;
        // Use observed compensation if available. For an empty roster, the percentage floor still applies.
        decimal amountFloor = annualPay > 0 ? grant / (annualPay * policy.FundAnnualPayrollYearsPerJob) : 0;
        return Math.Max(1, Math.Max(decimal.Ceiling(baseline * policy.FundJobsPerLocalJob), decimal.Ceiling(amountFloor)));
    }

    internal static CompanyFundingAward CreateAward(int month, CompanyFundingApplication application, CompanyFundingFacts facts,
        bool previewRequiredTarget = false)
    {
        if (facts == null || !facts.PolicyEligible || facts.CompanyId != application.CompanyId || facts.MarketScale <= 0) return null;
        var scale = CompanyOperatingRules.Scale(facts.RosterCount);
        var award = new CompanyFundingAward { Application = application, ApprovedMonth = month };
        if (application.Kind == CompanyFundingKind.GovernmentFund)
        {
            if (scale < CompanyScale.Company || facts.Valuation <= 0) return null;
            award.Amount = Money(Math.Min(facts.Valuation * application.EquityFraction, BaseFundCap * facts.MarketScale));
            // The stake is based on actual proceeds if the cap binds.
            if (award.Amount < Money(facts.Valuation * 0.10m)) return null; // §6.9 minimum government stake
            if (application.EquityFraction is < 0.10m or > 0.15m || facts.ActualMetric < 0) return null;
            award.EmploymentBaseline = facts.ActualMetric;
            decimal minimum = MinimumNewJobs(award.Amount, facts.ActualMetric, facts.AnnualPayPerJob);
            if (!previewRequiredTarget && (application.MetricTarget < minimum || application.MetricTarget != decimal.Truncate(application.MetricTarget)))
                return null;
            award.NetJobsTarget = Math.Max(minimum, application.MetricTarget);
            award.EndMonth = checked(month + 60);
            award.NextReviewMonth = checked(month + 24);
        }
        else
        {
            var project = facts.Project;
            if (facts.Listed || scale < CompanyScale.Studio || project == null || project.Id != application.ProjectId ||
                project.OwnerId != application.CompanyId || !Enum.IsDefined(project.Kind) || project.Abandoned || project.Published ||
                project.StartMonth < 0 || project.StartMonth > month || project.EstimatedMonths <= 0 || project.LaborBudget <= 0) return null;
            decimal cap = scale == CompanyScale.Studio ? 1_000_000m : scale == CompanyScale.Company ? 5_000_000m : 20_000_000m;
            award.Amount = Money(Math.Min(project.LaborBudget * 0.30m, cap * facts.MarketScale));
            award.EndMonth = checked(project.StartMonth + (int)Math.Ceiling(project.EstimatedMonths * 1.5m));
            if (month >= award.EndMonth) return null;
        }
        return award.Amount > 0 ? award : null;
    }

    private static bool OpenAward(CompanyFundingAward award, CompanyFundingFacts facts, ICompanyFundingHost host)
    {
        var application = award.Application;
        if (application.Kind == CompanyFundingKind.IndustrySubsidy)
            return PayMilestone(award, 1, host);
        if (!host.IssueFundEquity(application.CompanyId, award.Amount / facts.Valuation, award.Amount, out int shares)) return false;
        award.Shares = shares;
        award.Paid = award.Amount;
        return true;
    }

    private void Advance(int month, int id, CompanyFundingAward award, ICompanyFundingHost host)
    {
        if (award.Application.Kind == CompanyFundingKind.GovernmentFund)
        {
            if (award.Status == CompanyFundingStatus.Corrective || month >= award.EndMonth)
                award.Status = CompanyFundingStatus.ExitDue;
            if (award.Status == CompanyFundingStatus.ExitDue)
            {
                if (host.ExitFundEquity(id, award.Shares))
                {
                    Awards.Remove(id);
                    if (Applications.GetValueOrDefault(id) == award.Application) Applications.Remove(id);
                    host.FundingNotice(id, award.Application.Kind, "company.operations.funding.exit");
                }
                return;
            }
            var facts = month >= award.NextReviewMonth || !award.EmploymentBaseline.HasValue || !award.NetJobsTarget.HasValue
                ? host.FundingFacts(award.Application) : null;
            if (facts != null && (!award.EmploymentBaseline.HasValue || !award.NetJobsTarget.HasValue)) {
                // Legacy awards never stored local employment at approval. Fix the baseline on first subsequent close.
                award.EmploymentBaseline = Math.Max(0, facts.ActualMetric);
                decimal minimum = MinimumNewJobs(award.Amount, award.EmploymentBaseline.Value, facts.AnnualPayPerJob);
                award.NetJobsTarget = Math.Max(minimum, decimal.Ceiling(award.Application.MetricTarget - award.EmploymentBaseline.Value));
                award.NextReviewMonth = Math.Max(award.NextReviewMonth, month + 24);
            }
            if (month < award.NextReviewMonth) return;
            bool passed = facts != null && award.EmploymentBaseline.HasValue && award.NetJobsTarget.HasValue &&
                facts.ActualMetric - award.EmploymentBaseline.Value >= decimal.Ceiling(award.NetJobsTarget.Value * 0.80m);
            award.MissedReviews = passed ? 0 : award.MissedReviews + 1;
            award.NextReviewMonth += 24;
            if (award.MissedReviews >= 2)
            {
                award.Status = CompanyFundingStatus.Corrective;
                host.FundingNotice(id, award.Application.Kind, "company.operations.funding.corrective");
            }
            return;
        }

        var project = host.FundingFacts(award.Application)?.Project;
        bool invalidProject = award.TerminationRequested || project == null || project.Abandoned || project.OwnerId != id || project.Id != award.Application.ProjectId;
        bool deadlineMissed = !invalidProject && (project.Published
            ? (project.PublishedMonth ?? month) > award.EndMonth : month > award.EndMonth);
        if (award.Status == CompanyFundingStatus.Active && (invalidProject || deadlineMissed))
        {
            award.Status = CompanyFundingStatus.RepaymentDue;
            BarsUntil[id] = checked(month + 12);
            host.FundingNotice(id, award.Application.Kind, "company.operations.funding.clawback");
        }
        if (award.Status == CompanyFundingStatus.RepaymentDue)
        {
            if (host.PostSubsidy(id, -award.Paid))
            {
                Awards.Remove(id);
                if (Applications.GetValueOrDefault(id) == award.Application) Applications.Remove(id);
            }
            return;
        }
        if ((project.Published || project.Progress >= 0.50m) && award.PaidMilestones == 1 && !PayMilestone(award, 2, host)) return;
        if (project.Published && PayMilestone(award, 3, host))
        {
            Awards.Remove(id);
            Applications.Remove(id);
            host.FundingNotice(id, award.Application.Kind, "company.operations.funding.completed");
        }
    }

    private static bool PayMilestone(CompanyFundingAward award, int milestone, ICompanyFundingHost host)
    {
        decimal cumulative = MilestoneAmount(award.Amount, milestone);
        if (!host.PostSubsidy(award.Application.CompanyId, cumulative - award.Paid)) return false;
        award.Paid = cumulative;
        award.PaidMilestones = milestone;
        return true;
    }

    private static decimal MilestoneAmount(decimal amount, int milestone) =>
        Money(amount * (milestone == 1 ? 0.40m : milestone == 2 ? 0.70m : 1m));

    private static decimal Money(decimal amount) => decimal.Round(amount, 2);
}
