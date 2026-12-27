using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;

namespace ResearchPortfolio;

// All functions operate on detached inputs. The caller owns policy selection, the ledger and month undo.
internal static class PortfolioMath
{
    internal static BudgetQuote Quote(PortfolioRules rules, ResearchPolicy policy, CompanyMonth month)
    {
        rules.CheckPolicy(policy);
        if (month.CompanyId != policy.CompanyId || month.CloseMonth < policy.EffectiveCloseMonth || month.SpendableCash < 0 ||
            (month.CloseMonth == 1 && month.PreviousClosedProfit.HasValue)) throw new InvalidDataException("Mismatched company, period or treasury.");
        bool auto = policy.Mode == BudgetMode.ProfitShare;
        var requested = auto ? (policy.ProfitShare * Math.Max(0, month.PreviousClosedProfit ?? 0)).Floor : policy.FixedBudget;
        if (requested > long.MaxValue) throw new InvalidDataException("Research target exceeds the ledger range.");
        long target = (long)requested;
        return new(target, Math.Min(target, month.SpendableCash), auto && !month.PreviousClosedProfit.HasValue);
    }

    // A frozen view for the target close. Safe during Rivals; it has no company, wallet or queue handles.
    internal static ResearchClose Preview(PortfolioRules rules, ResearchPolicy policy, CompanyMonth month, ImmutableArray<ReleasedGrant> released)
    {
        var quote = Quote(rules, policy, month);
        return Project(rules, policy, month, quote, quote.Payable, released);
    }

    // Reweight the original policy over fields that can actually use this period's appropriation.
    internal static ResearchClose PreviewStaffed(PortfolioRules rules, ResearchPolicy policy, CompanyMonth month,
        ImmutableArray<ReleasedGrant> released)
    {
        var quote = Quote(rules, policy, month);
        var leads = AllocateHours(policy.Assignments, month, out var workers);
        leads = [.. leads.Select(lead => lead with { Available = lead.Available && lead.Hours.Numerator.Sign > 0 })];
        var active = leads.Where(l => l.Available).Select(l => l.DomainId).ToHashSet(StringComparer.Ordinal);
        var weight = policy.Domains.Where(row => active.Contains(row.DomainId)).Aggregate(Ratio.Zero, (sum, row) => sum + row.Share);
        bool fundable = weight.Numerator.Sign > 0;
        long payment = fundable ? quote.Payable : 0;
        var payableShares = policy.Domains.Select(share => share with { Share = fundable && active.Contains(share.DomainId)
            ? share.Share / weight : Ratio.Zero }).ToImmutableArray();
        return Project(rules, policy, month, quote with { Payable = payment }, payment, released,
            Apportion(payableShares, payment), leads, workers) with
        {
            CashShortfall = fundable && payment < quote.Target,
            UnstaffedShares = !fundable && quote.Target > 0
        };
    }

    // postedAmount is the actual portfolio debit (or Quote.Payable when previewing). Grants are already paid.
    internal static ResearchClose Evaluate(PortfolioRules rules, ResearchPolicy policy, CompanyMonth month,
        long postedAmount, ImmutableArray<ReleasedGrant> released)
    {
        var quote = Quote(rules, policy, month);
        return Project(rules, policy, month, quote, postedAmount, released);
    }

    private static ResearchClose Project(PortfolioRules rules, ResearchPolicy policy, CompanyMonth month, BudgetQuote quote,
        long postedAmount, ImmutableArray<ReleasedGrant> released, Dictionary<string, long> allocated = null,
        ImmutableArray<LeadUse> frozenLeads = default, ImmutableArray<WorkerUse> workers = default)
    {
        if (postedAmount < 0 || postedAmount > quote.Payable) throw new InvalidDataException("Portfolio debit exceeds payable amount.");
        var paid = allocated ?? Apportion(policy.Domains, postedAmount);
        var grants = UniqueGrants(rules, month, released);
        var grantsByDomain = grants.GroupBy(g => g.DomainId).ToDictionary(g => g.Key, g => g.Aggregate(Ratio.Zero, (sum, row) => sum + row.Amount));
        var leads = frozenLeads.IsDefault ? AllocateHours(policy.Assignments, month, out workers) : frozenLeads;
        var work = leads.Where(l => l.Available && !l.Hours.Numerator.IsZero).ToLookup(l => l.DomainId);
        var active = leads.Where(l => l.Available).Select(l => l.DomainId).ToHashSet(StringComparer.Ordinal);
        var domains = ImmutableArray.CreateBuilder<DomainClose>();
        foreach (string id in rules.DomainIds.Order(StringComparer.Ordinal))
        {
            Ratio hours = Ratio.Zero, factorHours = Ratio.Zero;
            foreach (var l in work[id])
            {
                hours += l.Hours;
                factorHours += l.Hours * rules.Curves.Weighted(l.Factors, rules.AbilityWeights);
            }
            Ratio x = factorHours / rules.ReferenceHours;
            Ratio k = rules.DiminishingCoefficient;
            Ratio factor = x * (Ratio.One + k) / (Ratio.One + k * x);
            Ratio grant = grantsByDomain.GetValueOrDefault(id, Ratio.Zero);
            Ratio effective = ((Ratio)paid[id] + grant) * factor;
            domains.Add(new(id, paid[id], grant, hours, x, effective, active.Contains(id)));
        }
        return new(month.CompanyId, month.CloseMonth, quote, postedAmount, domains.ToImmutable(), leads, workers, grants,
            CashShortfall: quote.Payable < quote.Target,
            NoPreviousProfit: policy.Mode == BudgetMode.ProfitShare && month.PreviousClosedProfit is <= 0);
    }

    private static Dictionary<string, long> Apportion(ImmutableArray<DomainShare> domains, long amount)
    {
        var paid = new Dictionary<string, long>(StringComparer.Ordinal);
        var remaining = new List<(string Domain, Ratio Remainder)>();
        long unassigned = amount;
        foreach (var d in domains)
        {
            Ratio exact = d.Share * amount;
            long floor = (long)exact.Floor;
            paid.Add(d.DomainId, floor);
            unassigned -= floor;
            remaining.Add((d.DomainId, exact - floor));
        }
        foreach (var row in remaining.OrderByDescending(r => r.Remainder).ThenBy(r => r.Domain, StringComparer.Ordinal).Take(checked((int)unassigned)))
            paid[row.Domain]++;
        return paid;
    }

    private static ImmutableArray<ReleasedGrant> UniqueGrants(PortfolioRules r, CompanyMonth m, ImmutableArray<ReleasedGrant> released)
    {
        if (released.IsDefault) throw new InvalidDataException("Missing grant snapshot.");
        var seen = new SortedDictionary<string, ReleasedGrant>(StringComparer.Ordinal);
        foreach (var g in released)
        {
            if (g == null || string.IsNullOrWhiteSpace(g.ReceiptId) || g.CompanyId != m.CompanyId || g.CloseMonth != m.CloseMonth ||
                g.Amount == null || !r.DomainIds.Contains(g.DomainId)) throw new InvalidDataException("Invalid released grant.");
            if (seen.TryGetValue(g.ReceiptId, out var existing) && (existing.DomainId != g.DomainId || existing.Amount.CompareTo(g.Amount) != 0)) throw new InvalidDataException("Conflicting grant receipts.");
            // Canonicalize equal claims (e.g. 2/6 and 1/3) even when the input order differs.
            seen[g.ReceiptId] = g with { Amount = g.Amount + Ratio.Zero };
        }
        return [.. seen.Values];
    }

    private static ImmutableArray<LeadUse> AllocateHours(ImmutableArray<LeadAssignment> assignments, CompanyMonth month,
        out ImmutableArray<WorkerUse> workers)
    {
        if (month.Workers.IsDefault || month.Leads.IsDefault) throw new InvalidDataException("Missing frozen workforce.");
        var people = new Dictionary<string, Worker>(StringComparer.Ordinal);
        foreach (var w in month.Workers)
            if (w?.NetHours == null || string.IsNullOrWhiteSpace(w.Id) || !people.TryAdd(w.Id, w)) throw new InvalidDataException("Invalid worker or duplicate capacity pool.");
        var roster = new Dictionary<LeadId, LeadView>();
        foreach (var l in month.Leads)
        {
            if (l == null || l.ManagingCompanyId != month.CompanyId || !PortfolioRules.ValidId(l.Lead) || l.Factors?.Complete != true ||
                l.Workers.IsDefault || l.Workers.Any(id => string.IsNullOrWhiteSpace(id) || !people.ContainsKey(id)) ||
                l.Workers.Distinct(StringComparer.Ordinal).Count() != l.Workers.Length || !roster.TryAdd(l.Lead, l))
                throw new InvalidDataException("Invalid lead ownership or workforce membership.");
        }
        var uses = ImmutableArray.CreateBuilder<LeadUse>();
        var shares = new Dictionary<string, Ratio>(StringComparer.Ordinal);
        foreach (var a in assignments.OrderBy(a => a.DomainId, StringComparer.Ordinal).ThenBy(a => a.Lead.Kind, StringComparer.Ordinal).ThenBy(a => a.Lead.Id, StringComparer.Ordinal))
        {
            if (!roster.TryGetValue(a.Lead, out var l))
            {
                uses.Add(new(a.Lead, a.DomainId, Ratio.Zero, null, false));
                continue;
            }
            Ratio hours = Ratio.Zero;
            foreach (string id in l.Workers)
            {
                var share = shares.GetValueOrDefault(id, Ratio.Zero) + a.TimeShare;
                if (share.CompareTo(Ratio.One) > 0) throw new InvalidDataException($"Research time overbooked for '{id}'.");
                shares[id] = share;
                hours += people[id].NetHours * a.TimeShare;
            }
            uses.Add(new(l.Lead, a.DomainId, hours, l.Factors, true));
        }
        workers = [.. people.Values.OrderBy(w => w.Id, StringComparer.Ordinal).Select(w => {
            Ratio reserved = w.NetHours * shares.GetValueOrDefault(w.Id, Ratio.Zero);
            return new WorkerUse(w.Id, w.NetHours, reserved, w.NetHours - reserved);
        })];
        return uses.ToImmutable();
    }
}
