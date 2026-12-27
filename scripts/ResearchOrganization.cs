using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ResearchPortfolio;

// Optional fields in the existing portfolio book. A missing lock (old mid-month save) remains neutral until the next lock.
internal sealed record ResearchOrganizationSeat(string DomainId, string WorkerId, Ratio Share, int Fit,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Ratio ObservedHours = null);
internal sealed record ResearchOrganizationHistory(int CloseMonth, ImmutableArray<ResearchOrganizationSeat> Seats,
    ImmutableSortedDictionary<string, int> Debt);
internal sealed record ResearchOrganizationView(string DomainId, int ModuleCount, long PortfolioPaid,
    double ReservedHours, double ProductiveHours, double RoleMismatchHours, double CoordinationHours,
    double TrainingHours, double ReworkHours, double DebtHours, double Debt, double BaseCapacity, double Capacity,
    double EffectiveInvestment, ResearchSpecialistForecast Specialist = null);
internal sealed record ResearchSpecialistForecast(string Name, decimal MonthlyWork, decimal RemainingWork, long EstimatedPayment)
{
    internal double Months => RemainingWork <= 0 ? 0 : MonthlyWork <= 0 ? double.PositiveInfinity : (double)RemainingWork / (double)MonthlyWork;
}

internal static class ResearchOrganization
{
    // Fit and debt are saved in permille. Work allocation retains the exact original worker bookings.
    internal const int Scale = 1000;
    private const double RoleLossCeiling = .26, TrainingCeiling = .20, CoordinationCeiling = .24,
        DefectFloor = .012, DefectFromMismatch = .10, DefectFromCoordination = .25,
        DebtMaintenanceCeiling = .30, ReworkCarry = 1.25, MaintenanceRecovery = 1.3;
    internal sealed record Loss(int Modules, Ratio Reserved, Ratio Mismatch, Ratio Coordination, Ratio Training,
        Ratio Rework, Ratio Maintenance, int Debt)
    {
        internal Ratio Productive => Reserved - Mismatch - Coordination - Training - Rework - Maintenance;
        internal Ratio Factor => Reserved.Numerator.IsZero ? Ratio.One : Productive / Reserved;
        // F19 prices role skill independently. Do not discount role mismatch a second time.
        internal Ratio ProductFactor => Reserved.Numerator.IsZero ? Ratio.One :
            (Reserved - Coordination - Training - Rework - Maintenance) / Reserved;
    }

    internal static double Number(Ratio ratio) => (double)ratio.Numerator / (double)ratio.Denominator;
    private static Ratio Fraction(double fraction) => new((int)Math.Clamp(Math.Round(fraction * 1_000_000), 0, 1_000_000), 1_000_000);
    internal static IEnumerable<(string Domain, string Worker, Ratio Share)> Bookings(ImmutableArray<LeadAssignment> assignments,
        ImmutableArray<LeadView> leads)
    {
        var byLead = leads.ToDictionary(l => l.Lead);
        return assignments.Where(a => a.TimeShare.Numerator.Sign > 0 && byLead.ContainsKey(a.Lead))
            .SelectMany(a => byLead[a.Lead].Workers.Select(w => (a.DomainId, Worker: w, a.TimeShare)))
            .GroupBy(row => (row.DomainId, row.Worker))
            .OrderBy(g => g.Key.DomainId, StringComparer.Ordinal).ThenBy(g => g.Key.Worker, StringComparer.Ordinal)
            .Select(g => (g.Key.DomainId, g.Key.Worker, g.Aggregate(Ratio.Zero, (sum, row) => sum + row.TimeShare)));
    }

    internal static void ValidateSeats(ImmutableArray<ResearchOrganizationSeat> seats, ImmutableArray<string> domains,
        bool observed = false)
    {
        if (seats.IsDefault || seats.Any(r => r == null || !domains.Contains(r.DomainId) || string.IsNullOrWhiteSpace(r.WorkerId) ||
            r.Share == null || r.Share.Numerator.Sign <= 0 || r.Share.CompareTo(Ratio.One) > 0 || r.Fit is < 0 or > Scale ||
            (observed ? r.ObservedHours == null || r.ObservedHours.Numerator.Sign <= 0 : r.ObservedHours != null)) ||
            seats.Select(r => (r.DomainId, r.WorkerId)).Distinct().Count() != seats.Length ||
            seats.GroupBy(r => r.WorkerId, StringComparer.Ordinal).Any(g => g.Aggregate(Ratio.Zero, (sum, row) => sum + row.Share).CompareTo(Ratio.One) > 0))
            throw new JsonException("Invalid research organization seats.");
    }

    internal static void ValidateHistory(ResearchOrganizationHistory history, ImmutableArray<string> domains, int latestClose)
    {
        if (history == null) return;
        if (history.CloseMonth < 1 || history.CloseMonth > latestClose || history.Debt == null ||
            history.Debt.Any(row => !domains.Contains(row.Key) || row.Value is < 1 or > Scale))
            throw new JsonException("Invalid research organization history.");
        ValidateSeats(history.Seats, domains, observed: true);
    }

    internal static Loss Measure(DomainClose row, IEnumerable<LeadUse> leadUses, IReadOnlyDictionary<string, Ratio> hours,
        IEnumerable<ResearchOrganizationSeat> seats, IEnumerable<ResearchOrganizationSeat> prior,
        bool started, bool consecutive, int debt)
    {
        var reserved = row.ResearchHours;
        var modules = leadUses.Where(l => l.Hours.Numerator.Sign > 0).ToArray();
        if (seats == null || reserved.Numerator.IsZero)
            return new(modules.Length, reserved, Ratio.Zero, Ratio.Zero, Ratio.Zero, Ratio.Zero, Ratio.Zero, debt);
        var old = prior.ToDictionary(s => s.WorkerId, StringComparer.Ordinal);
        double total = Number(reserved), weightedMismatch = 0, entering = 0, retained = 0;
        foreach (var seat in seats)
        {
            double booked = Number(hours[seat.WorkerId] * seat.Share);
            double share = Number(seat.Share);
            double carry = 0;
            if (consecutive && old.TryGetValue(seat.WorkerId, out var last))
            {
                double lastShare = Number(last.Share);
                carry = Math.Min(share, lastShare);
                if (booked > 0) retained += Number(last.ObservedHours) * carry / lastShare;
            }
            entering += booked * (1 - carry / share);
            weightedMismatch += booked * (1 - (double)seat.Fit / Scale);
        }
        double mismatch = Math.Clamp(weightedMismatch / total, 0, 1);
        // Effective module count (inverse concentration). A negligible collaborator must not penalize a full team.
        double sumSquares = modules.Sum(l => Math.Pow(Number(l.Hours) / total, 2));
        double coordinationRate = modules.Length <= 1 ? 0 : Math.Min(CoordinationCeiling, .12 * (1 / Math.Sqrt(sumSquares) - 1));
        double departed = consecutive ? Math.Max(0, old.Values.Sum(s => Number(s.ObservedHours)) - retained) : 0;
        double trainingRate = started ? TrainingCeiling * Math.Min(1, (.75 * entering + .25 * departed) / total) : 0;

        // Waterfall: a lost hour is never counted again by another cause or returned to development.
        Ratio role = reserved * Fraction(RoleLossCeiling * mismatch);
        Ratio coordination = (reserved - role) * Fraction(coordinationRate);
        Ratio training = (reserved - role - coordination) * Fraction(trainingRate);
        Ratio maintenance = (reserved - role - coordination - training) * Fraction(DebtMaintenanceCeiling * debt / Scale);
        Ratio rework = (reserved - role - coordination - training - maintenance) *
            Fraction(DefectFloor + DefectFromMismatch * mismatch + DefectFromCoordination * coordinationRate + .15 * trainingRate);
        return new(modules.Length, reserved, role, coordination, training, rework, maintenance, debt);
    }

    internal static (ResearchClose Close, ImmutableArray<ResearchOrganizationView> Views) Apply(PortfolioRules rules,
        ResearchClose baseline, ImmutableArray<Worker> hours, ImmutableArray<ResearchOrganizationSeat> seats,
        ResearchOrganizationHistory history)
    {
        var current = seats.IsDefault ? null : seats.ToLookup(s => s.DomainId, StringComparer.Ordinal);
        var prior = (history?.Seats ?? []).ToLookup(s => s.DomainId, StringComparer.Ordinal);
        var workers = hours.ToDictionary(w => w.Id, w => w.NetHours, StringComparer.Ordinal);
        var leads = baseline.Leads.ToLookup(l => l.DomainId, StringComparer.Ordinal);
        var rows = ImmutableArray.CreateBuilder<DomainClose>(baseline.Domains.Length);
        var views = ImmutableArray.CreateBuilder<ResearchOrganizationView>(baseline.Domains.Length);
        foreach (var row in baseline.Domains)
        {
            int debt = history?.Debt.GetValueOrDefault(row.DomainId) ?? 0;
            var loss = Measure(row, leads[row.DomainId], workers, current?[row.DomainId], prior[row.DomainId],
                history != null, history?.CloseMonth == baseline.CloseMonth - 1, debt);
            var capacity = row.Capacity * loss.Factor;
            Ratio k = rules.DiminishingCoefficient;
            var effective = ((Ratio)row.PortfolioPaid + row.GrantPaid) * capacity * (Ratio.One + k) / (Ratio.One + k * capacity);
            rows.Add(row with { Capacity = capacity, EffectiveInvestment = effective });
            views.Add(new(row.DomainId, loss.Modules, row.PortfolioPaid, Number(loss.Reserved), Number(loss.Productive),
                Number(loss.Mismatch), Number(loss.Coordination), Number(loss.Training), Number(loss.Rework), Number(loss.Maintenance),
                (double)debt / Scale, Number(row.Capacity), Number(capacity), Number(effective)));
        }
        return (baseline with { Domains = rows.MoveToImmutable() }, views.MoveToImmutable());
    }

    internal static ResearchOrganizationHistory Settle(ResearchOrganizationHistory history, ResearchClose receipt,
        ImmutableArray<ResearchOrganizationSeat> seats, ImmutableArray<Worker> hours, Ratio referenceHours,
        IReadOnlyDictionary<string, bool> specialistWork = null)
    {
        if (seats.IsDefault || (history?.CloseMonth ?? 0) >= receipt.CloseMonth) return history;
        var debt = (history?.Debt ?? ImmutableSortedDictionary.Create<string, int>(StringComparer.Ordinal)).ToBuilder();
        var current = seats.ToLookup(s => s.DomainId, StringComparer.Ordinal);
        var prior = (history?.Seats ?? []).ToLookup(s => s.DomainId, StringComparer.Ordinal);
        var workers = hours.ToDictionary(w => w.Id, w => w.NetHours, StringComparer.Ordinal);
        var leads = receipt.Leads.ToLookup(l => l.DomainId, StringComparer.Ordinal);
        foreach (var row in receipt.Domains.Where(r => r.ResearchHours.Numerator.Sign > 0))
        {
            var loss = Measure(row, leads[row.DomainId], workers, current[row.DomainId], prior[row.DomainId],
                history != null, history?.CloseMonth == receipt.CloseMonth - 1, debt.GetValueOrDefault(row.DomainId));
            // Reserved labor can service existing debt. Only funded implementation generates new debt.
            bool funded = specialistWork != null && specialistWork.TryGetValue(row.DomainId, out bool worked)
                ? worked : row.EffectiveInvestment.Numerator.Sign > 0;
            double denominator = Math.Max(Number(referenceHours), Number(loss.Reserved));
            double change = ((funded ? ReworkCarry * Number(loss.Rework) : 0) - MaintenanceRecovery * Number(loss.Maintenance)) / denominator;
            int next = (int)Math.Clamp(Math.Round(loss.Debt + Scale * change), 0, Scale);
            if (next > 0) debt[row.DomainId] = next;
            else debt.Remove(row.DomainId);
        }
        var active = seats.Where(s => workers[s.WorkerId].Numerator.Sign > 0)
            .Select(s => s with { ObservedHours = workers[s.WorkerId] * s.Share });
        return new(receipt.CloseMonth, [..active], debt.ToImmutable());
    }
}
