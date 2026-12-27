using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal sealed record InsuranceProduct(string Id, string Zh, string En, string[] Perils, string[] LossKinds,
    decimal[] Limits, decimal[] Deductibles, decimal AnnualRate, decimal UnprotectedFireShare, decimal UnprotectedTheftShare);

internal sealed record InsuranceRules(string InsurerId, int Revision, int TermMonths, int LookbackMonths,
    decimal ClaimLoading, decimal CleanYearDiscount, decimal MinimumExperience, decimal MaximumExperience,
    decimal MissingFireLoading, decimal MissingSecurityLoading, decimal OpenNoticeLoading, decimal DeductibleCredit,
    decimal MinimumDeductibleFactor, decimal MinimumPremium, int BlacklistMonths, int ReputationPenalty, InsuranceProduct[] Products)
{
    internal const string File = "company_insurance.json";
    private static readonly Lazy<InsuranceRules> BuiltIn = new(() => Read(Godot.FileAccess.GetFileAsString("res://scripts/" + File)));
    internal static InsuranceRules Override { private get; set; }
    internal static InsuranceRules Current => Override ?? BuiltIn.Value;

    internal static bool UsesBuiltInProductName(InsuranceProduct product) => BuiltIn.Value.Products.Any(p =>
        p.Id == product.Id && p.Zh == product.Zh && p.En == product.En);
    internal static InsuranceRules Read(string json)
    {
        var rule = JsonSerializer.Deserialize<InsuranceRules>(json) ?? throw new JsonException("Missing insurance rules");
        if (rule.TermMonths < 1 || rule.MinimumExperience > 1 || rule.MaximumExperience < 1 ||
            rule.Products == null || rule.Products.Any(p => p.Limits.Min() <= p.Deductibles.Max() ||
            p.Limits.Distinct().Count() != p.Limits.Length || p.Deductibles.Distinct().Count() != p.Deductibles.Length))
            throw new JsonException("Insurance limits must exceed deductibles and choices must be distinct");
        return rule;
    }
}

// References and actual company-borne costs come from the system that settled the loss.
internal sealed record InsuranceLossLine(string Id, string ObjectId, string Kind, decimal Amount, decimal AvoidableIncrease, string EvidenceId, string AggravationEvidenceId = null);
internal sealed record InsuranceOccurrence(string Id, string SiteId, string RoomId, int Month, int Day, string Peril,
    bool FireProtection, bool Security, bool DeliberatelyCaused, InsuranceLossLine[] Lines);
internal sealed record InsuranceSite(string Id, string Name, bool Fire, bool Security, bool Notice,
    string Safeguards = null, string ExpiredFireRules = null, string Region = null, decimal PropertyValue = 0, decimal ComputerValue = 0, decimal TheftRate = 0);
internal sealed record InsuranceDeclaration(bool Fire, bool Security, bool Notice);
internal sealed record InsuranceQuote(InsuranceProduct Product, InsuranceSite Site, InsuranceDeclaration Declared,
    int Month, int Day, decimal Limit, decimal Deductible, int LossCount, int CleanMonths,
    decimal Risk, decimal Experience, decimal DeductibleFactor, decimal Premium)
{
    public bool AutomaticDeclaration { get; init; }
    public decimal? BlanketExposure { get; init; }
    public decimal CompanyRiskLoading { get; init; } = 1m;
    public decimal AddedEquipmentBasis { get; init; }
}
internal sealed record InsurancePolicy(string Id, string Insurer, string Insured, InsuranceRules Terms, InsuranceQuote Signed,
    int EndMonth, int EndDay) // exclusive
{
    public string VoidReason { get; set; }
    public int? VoidDay { get; set; }
    public bool Cancelled { get; set; }
    public bool AutoRenew { get; set; }
    public Dictionary<string,InsuranceSite> DeclaredLocations { get; init; } = new();
    public List<InsuranceQuote> Endorsements { get; set; } = [];
    internal InsuranceQuote At(int day) => Endorsements.LastOrDefault(q => q.Day <= day) ?? Signed;
    internal bool Effective(int month, int day) => (VoidDay == null || day < VoidDay) && day >= Signed.Day && day < EndDay && month >= Signed.Month;
}
internal sealed record InsuranceLock(string SiteId, int Day, string[] Policies)
{
    public Dictionary<string,InsuranceQuote> Coverage { get; init; } = new();
}
internal sealed record InsuranceIncident(InsuranceOccurrence Facts, string[] Policies, string ParentId = null)
{
    public string[] LapsedPolicies { get; init; } = [];
    public Dictionary<string,InsuranceQuote> Coverage { get; init; } = new();
    public int? RecordedDay { get; init; }
    internal string AccidentId => ParentId ?? Facts.Id;
}
internal sealed record InsuranceAssessment(string LineId, decimal Gross, decimal Enlarged, decimal Eligible,
    decimal OtherInsurance, decimal Deductible, decimal LimitReduction, decimal Award);
internal sealed class InsuranceClaim
{
    public string PolicyId { get; set; }
    public string IncidentId { get; set; }
    public int FiledDay { get; set; }
    public decimal DeclaredLoss { get; set; }
    public string Status { get; set; } = "submitted";
    public List<InsuranceAssessment> Lines { get; set; } = [];
    public decimal Award { get; set; }
    public decimal Paid { get; set; }
    public int? DecisionDay { get; set; }
    public string[] Reasons { get; set; } = [];
    internal string Reference => PolicyId + " / " + IncidentId;
}
internal sealed class CompanyInsuranceBook
{
    public Dictionary<string, InsuranceSite> Sites { get; set; } = new();
    public HashSet<string> RetiredSites { get; set; } = [];
    public Dictionary<string, InsurancePolicy> Policies { get; set; } = new();
    public Dictionary<string, InsuranceLock> Locks { get; set; } = new();
    public Dictionary<string, InsuranceIncident> Incidents { get; set; } = new();
    public List<InsuranceClaim> Claims { get; set; } = [];
    public HashSet<string> SanctionedIncidents { get; set; } = [];
    public List<InsuranceMemoEntry> Memos { get; set; } = [];
    public int BlacklistedUntilMonth { get; set; }
    public bool ManualClaims { get; set; }
    public List<InsuranceSafeguardNotice> SafeguardNotices { get; set; } = [];

    internal InsuranceQuote Quote(InsuranceProduct product, InsuranceSite site, InsuranceDeclaration declared,
        decimal limit, decimal deductible, int month, int day, InsuranceRules rules = null, decimal? blanketExposure = null)
    {
        rules ??= InsuranceRules.Current;
        int window = Math.Max(0, month - rules.LookbackMonths);
        var history = Policies.Values.Where(p => p.Signed.Site.Id == site.Id && p.Signed.Product.Id == product.Id).ToArray();
        var ids = history.Select(p => p.Id).ToHashSet();
        var losses = Incidents.Values.Where(i => i.Facts.Month >= window && i.Facts.Month <= month && i.Policies.Any(ids.Contains) &&
            history.Any(p => i.Policies.Contains(p.Id) && p.Signed.Product.Perils.Contains(i.Facts.Peril) &&
                i.Facts.Lines.Any(l => p.Signed.Product.LossKinds.Contains(l.Kind)))).DistinctBy(i => i.AccidentId).ToArray();
        int cleanStart = losses.Length == 0 ? window : losses.Max(i => i.Facts.Month) + 1;
        int clean = Enumerable.Range(cleanStart, Math.Max(0, month - cleanStart)).Count(m => history.Any(p =>
            p.VoidDay == null && p.Signed.Month <= m && m < p.Signed.Month + p.Terms.TermMonths));
        decimal risk = 1 + (!declared.Fire && product.Perils.Contains("fire") ? rules.MissingFireLoading : 0) +
            (!declared.Security && product.Perils.Contains("theft") ? rules.MissingSecurityLoading : 0) +
            (declared.Notice ? rules.OpenNoticeLoading : 0);
        decimal experience = Math.Clamp(1 + losses.Length * rules.ClaimLoading - clean / 12 * rules.CleanYearDiscount,
            rules.MinimumExperience, rules.MaximumExperience);
        decimal retention = Math.Max(rules.MinimumDeductibleFactor, 1 - deductible / limit * rules.DeductibleCredit);
        if (blanketExposure.HasValue) risk = 1; // Location loadings are already included in the weighted exposure.
        decimal premium = RatedPremium(limit, product, rules, risk, experience, retention, blanketExposure);
        return new(product, site, declared, month, day, limit, deductible, losses.Length, clean, risk, experience, retention, premium)
            { BlanketExposure = blanketExposure };
    }

    internal static decimal RatedPremium(decimal limit, InsuranceProduct product, InsuranceRules rules,
        decimal risk, decimal experience, decimal retention, decimal? exposure)
    {
        // One shared limit. More exposure raises the price, with diminishing marginal exposure as it approaches the limit.
        decimal basis = exposure is decimal value ? limit * (value / (limit + value)) : limit;
        decimal rated = basis * product.AnnualRate * rules.TermMonths / 12 * risk * experience * retention;
        return exposure.HasValue ? rules.MinimumPremium + decimal.Round(rated, 2) : Math.Ceiling(Math.Max(rules.MinimumPremium, rated));
    }

    internal decimal Committed(string policyId) => Claims.Where(c => c.PolicyId == policyId).Sum(c => c.Award);
    internal bool Filed(string incidentId, string policyId) => Claims.Any(c => c.IncidentId == incidentId && c.PolicyId == policyId);

    internal void Review(InsuranceClaim claim, InsuranceIncident incident, InsurancePolicy policy, int day)
    {
        var facts = incident.Facts;
        var quote = incident.Coverage.GetValueOrDefault(policy.Id) ?? policy.At(facts.Day);
        var terms = quote.Product;
        var reasons = new List<string>();
        claim.DecisionDay = day;
        if (facts.DeliberatelyCaused || claim.DeclaredLoss > facts.Lines.Sum(l => l.Amount)) reasons.Add("fraud");
        else if (policy.VoidReason != null) reasons.Add("void");
        else if (incident.LapsedPolicies.Contains(policy.Id)) reasons.Add("safeguard_lapse");
        else if (!quote.AutomaticDeclaration && (quote.Declared.Fire && !quote.Site.Fire && terms.Perils.Contains("fire") ||
            quote.Declared.Security && !quote.Site.Security && terms.Perils.Contains("theft") || !quote.Declared.Notice && quote.Site.Notice))
            reasons.Add("disclosure");
        else if (!terms.Perils.Contains(facts.Peril)) reasons.Add("peril");
        else
        {
            decimal share = facts.Peril switch { "fire" when !facts.FireProtection => terms.UnprotectedFireShare,
                "theft" when !facts.Security => terms.UnprotectedTheftShare, _ => 1 };
            decimal remainingLimit = Math.Max(0, quote.Limit - Committed(policy.Id));
            decimal priorRetention = Claims.Where(c => c != claim && c.PolicyId == policy.Id &&
                Incidents[c.IncidentId].AccidentId == incident.AccidentId).SelectMany(c => c.Lines).Sum(a => a.Deductible);
            decimal remainingDeductible = Math.Max(0, quote.Deductible - priorRetention);
            foreach (var line in facts.Lines.OrderBy(l => l.Id, StringComparer.Ordinal))
            {
                bool covered = terms.LossKinds.Contains(line.Kind);
                if (!covered) reasons.Add("kind");
                if (covered && line.AvoidableIncrease > 0) reasons.Add("enlarged");
                if (covered && share < 1) reasons.Add(facts.Peril == "fire" ? "fire_guard" : "security_guard");
                decimal eligible = covered ? decimal.Floor((line.Amount - line.AvoidableIncrease) * share * 100) / 100 : 0;
                decimal reserved = Claims.Where(c => c != claim && c.IncidentId == facts.Id).SelectMany(c => c.Lines)
                    .Where(a => a.LineId == line.Id).Sum(a => a.Award);
                // Apply prior awards to this indemnifiable layer. Two policies cannot restore an excluded share.
                decimal net = Math.Max(0, eligible - reserved);
                decimal retained = Math.Min(net, remainingDeductible);
                decimal award = Math.Min(net - retained, remainingLimit);
                if (net < eligible) reasons.Add("other");
                if (retained > 0) reasons.Add("deductible");
                if (net > retained + award) reasons.Add("limit");
                remainingDeductible -= retained;
                remainingLimit -= award;
                claim.Lines.Add(new(line.Id, line.Amount, line.AvoidableIncrease, eligible, eligible - net,
                    retained, net - retained - award, award));
            }
            claim.Award = claim.Lines.Sum(l => l.Award);
        }
        claim.Reasons = reasons.Distinct().ToArray();
        claim.Status = claim.Award > 0 ? "payable" : "denied";
    }
}
