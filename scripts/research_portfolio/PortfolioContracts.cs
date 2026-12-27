using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ResearchPortfolio;

internal sealed record DomainShare(string DomainId, Ratio Share);
internal sealed record LeadId(string Kind, string Id);
internal sealed record LeadAssignment(LeadId Lead, string DomainId, Ratio TimeShare);
[JsonConverter(typeof(JsonStringEnumConverter<BudgetMode>))]
internal enum BudgetMode { Fixed, ProfitShare }
internal sealed record ResearchPolicy(int CompanyId, int EffectiveCloseMonth, BudgetMode Mode, long FixedBudget,
    Ratio ProfitShare, ImmutableArray<DomainShare> Domains, ImmutableArray<LeadAssignment> Assignments);

// A worker ID can occur in several leads but its net hours appear only once in the actor snapshot.
internal sealed record Worker(string Id, Ratio NetHours);
internal sealed record Ability(Ratio Skill, Ratio Lab, Ratio Computer, Ratio Trait, Ratio Region)
{
    internal bool Complete => Skill != null && Lab != null && Computer != null && Trait != null && Region != null;
}
internal sealed record LeadView(int ManagingCompanyId, LeadId Lead, ImmutableArray<string> Workers, Ability Factors);
internal sealed record CompanyMonth(int CompanyId, int CloseMonth, long? PreviousClosedProfit, long SpendableCash,
    ImmutableArray<Worker> Workers, ImmutableArray<LeadView> Leads);
internal sealed record ReleasedGrant(string ReceiptId, int CompanyId, int CloseMonth, string DomainId, Ratio Amount);
internal sealed record BudgetQuote(long Target, long Payable, bool MissingPreviousProfit);
internal sealed record DomainClose(string DomainId, long PortfolioPaid, Ratio GrantPaid, Ratio ResearchHours, Ratio Capacity,
    Ratio EffectiveInvestment, bool HasActiveLead);
internal sealed record LeadUse(LeadId Lead, string DomainId, Ratio Hours, Ability Factors, bool Available);
internal sealed record WorkerUse(string WorkerId, Ratio NetHours, Ratio ResearchHours, Ratio DevelopmentHours);
internal sealed record ResearchClose(int CompanyId, int CloseMonth, BudgetQuote Quote, long PortfolioPaid,
    ImmutableArray<DomainClose> Domains, ImmutableArray<LeadUse> Leads, ImmutableArray<WorkerUse> Workers,
    ImmutableArray<ReleasedGrant> Grants, bool CashShortfall = false,
    bool NoPreviousProfit = false, bool UnstaffedShares = false,
    int NoticeDay = 0, float NoticeBalance = 0, string NoticeExactBalance = null);

internal sealed record CurvePoint(Ratio Input, Ratio Output);
internal sealed record CapabilityCurves(ImmutableArray<CurvePoint> Skill, ImmutableArray<CurvePoint> Lab,
    ImmutableArray<CurvePoint> Computer, ImmutableArray<CurvePoint> Trait, ImmutableArray<CurvePoint> Region)
{
    internal void Validate()
    {
        foreach (var curve in new[] { Skill, Lab, Computer, Trait, Region })
        {
            if (curve.IsDefault || curve.Length < 2 || curve.Any(p => p?.Input == null || p.Output == null) || !curve[0].Input.Numerator.IsZero)
                throw new InvalidDataException("Missing capability curve or zero-input knot.");
            for (int i = 1; i < curve.Length; i++)
                if (curve[i].Input.CompareTo(curve[i-1].Input) <= 0 || curve[i].Output.CompareTo(curve[i-1].Output) < 0)
                    throw new InvalidDataException("Capability knots must have increasing inputs and nondecreasing outputs.");
        }
    }
    private static Ratio Map(ImmutableArray<CurvePoint> curve, Ratio x)
    {
        int end = 1;
        while (end < curve.Length - 1 && curve[end].Input.CompareTo(x) < 0) end++;
        var a = curve[end-1];
        var b = curve[end];
        return a.Output + (x - a.Input) * (b.Output - a.Output) / (b.Input - a.Input);
    }
    internal Ratio Weighted(Ability a, Ability w) => Map(Skill,a.Skill) * w.Skill + Map(Lab,a.Lab) * w.Lab +
        Map(Computer,a.Computer) * w.Computer + Map(Trait,a.Trait) * w.Trait + Map(Region,a.Region) * w.Region;
}

internal sealed record LegacyColumn(string Bucket, ImmutableArray<DomainShare> Domains);
internal sealed record PortfolioRules(ImmutableArray<string> DomainIds, Ability AbilityWeights, CapabilityCurves Curves, Ratio ReferenceHours,
    Ratio DiminishingCoefficient, Ratio LegacyBaseShare, ImmutableArray<LegacyColumn> LegacyColumns)
{
    internal static readonly JsonSerializerOptions ReadOptions = new() { RespectRequiredConstructorParameters = true };

    internal static PortfolioRules Read(string json)
    {
        var r = JsonSerializer.Deserialize<PortfolioRules>(json, ReadOptions) ?? throw new InvalidDataException("Missing portfolio rules.");
        if (r.DomainIds.IsDefaultOrEmpty || r.DomainIds.Any(string.IsNullOrWhiteSpace) ||
            r.DomainIds.Distinct(StringComparer.Ordinal).Count() != r.DomainIds.Length ||
            r.Curves == null || r.ReferenceHours == null || r.ReferenceHours.Numerator.IsZero || r.DiminishingCoefficient == null ||
            r.DiminishingCoefficient.Numerator.IsZero || r.AbilityWeights?.Complete != true ||
            (r.AbilityWeights.Skill + r.AbilityWeights.Lab + r.AbilityWeights.Computer + r.AbilityWeights.Trait + r.AbilityWeights.Region).CompareTo(Ratio.One) != 0 ||
            r.LegacyBaseShare == null || (r.LegacyBaseShare * 3).CompareTo(Ratio.One) > 0 || r.LegacyColumns.IsDefault ||
            r.LegacyColumns.Any(c => c == null) || !r.LegacyColumns.Select(c => c.Bucket).Order(StringComparer.Ordinal).SequenceEqual(new[] { "architecture", "compiler", "process" }))
            throw new InvalidDataException("Invalid portfolio rules or legacy bucket set.");
        r.Curves.Validate();
        foreach (var c in r.LegacyColumns) r.CheckShares(c.Domains, complete: false);
        return r;
    }

    internal void CheckShares(ImmutableArray<DomainShare> shares, bool complete)
    {
        if (shares.IsDefault || (complete && shares.Length != DomainIds.Length)) throw new InvalidDataException("Missing domain shares.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        Ratio sum = Ratio.Zero;
        foreach (var row in shares)
        {
            if (row?.Share == null || !DomainIds.Contains(row.DomainId) || !seen.Add(row.DomainId)) throw new InvalidDataException("Unknown or repeated domain share.");
            sum += row.Share;
        }
        if (sum.CompareTo(Ratio.One) != 0) throw new InvalidDataException("Domain shares must sum to one exactly.");
    }

    internal void CheckPolicy(ResearchPolicy p)
    {
        if (p.CompanyId < 0 || p.EffectiveCloseMonth < 1 || !Enum.IsDefined(p.Mode) || p.FixedBudget < 0 ||
            p.ProfitShare == null || p.Assignments.IsDefault ||
            (p.Mode == BudgetMode.Fixed ? !p.ProfitShare.Numerator.IsZero : p.FixedBudget != 0)) throw new InvalidDataException("Invalid research policy.");
        CheckShares(p.Domains, complete: true);
        var seen = new HashSet<(LeadId, string)>();
        var used = new Dictionary<LeadId, Ratio>();
        foreach (var a in p.Assignments)
        {
            if (a == null || !ValidId(a.Lead) || !DomainIds.Contains(a.DomainId) || a.TimeShare == null || a.TimeShare.CompareTo(Ratio.One) > 0 ||
                !seen.Add((a.Lead, a.DomainId))) throw new InvalidDataException("Invalid or duplicate lead assignment.");
            var total = used.GetValueOrDefault(a.Lead, Ratio.Zero) + a.TimeShare;
            if (total.CompareTo(Ratio.One) > 0) throw new InvalidDataException("Lead assignments exceed available time.");
            used[a.Lead] = total;
        }
    }
    internal static bool ValidId(LeadId lead) => lead != null && !string.IsNullOrWhiteSpace(lead.Kind) && !string.IsNullOrWhiteSpace(lead.Id);
}
