using System;
using System.Collections.Generic;
using System.Linq;

public sealed record DmSurveyDepartmentView(DmSurveyDepartmentPlan Plan, bool Suspended,
    DmSurveyWork Hold, DmSurveyWork InternalCompleted, int SuccessfulPeriods, int FailedPeriods);

public partial class GameManager
{
    private DmSurveyDepartment DmSurveyDepartmentFor(string company) => company == null ? null : DmSurveyBook?.Departments.GetValueOrDefault(company);
    private int DmSurveyEmployees(string company) => company == PlayerTechCompany ? _empMgr?.Employees.Count ?? 0 : DmSurveyStudio(company)?.EmployeeCount ?? 0;
    private HashSet<string> DmSurveyStaffIds(string company) => ReadCommandCompanyEmployees(DmSurveyStudio(company)).People
        .Select(p => p.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToHashSet(StringComparer.Ordinal);
    private bool DmSurveyCanSupply(string supplier, DmSurveyTerms terms) => DmSurveyOperating(supplier) &&
        DmSurveyDepartmentFor(supplier) is { Suspended: false, Plan: { SellsServices: true } plan } &&
        plan.Methods.Contains(terms.Method) && terms.Scope.Economies.All(e => plan.Economies.Contains(e, StringComparer.Ordinal));

    public bool ConfigureDmSurveyDepartment(string companyId, DmSurveyDepartmentPlan plan)
    {
        if (!CanRunDmSurveyCommandFor(companyId) || !DmSurveyOperating(companyId) || plan == null || !plan.MonthlyHours.Valid ||
            !plan.InternalHours.Valid || !plan.MonthlyHours.Covers(plan.InternalHours) || plan.Economies is not { Length: > 0 and <= 200 } ||
            !plan.Economies.All(DmSurveySampling.Text) || plan.Methods is not { Length: > 0 and <= 3 } || !plan.Methods.All(m => Enum.IsDefined(m)) ||
            plan.MonthlyCost < 0 || plan.MonthlyCost > DmSurveyMaxPrice || plan.CostPerSample < 0 || plan.CostPerSample > DmSurveyMaxPrice / 100_000 ||
            !DmSurveySampling.Fraction(plan.SurveySkill) || !DmSurveySampling.Fraction(plan.AnalysisSkill) || !DmSurveySampling.Fraction(plan.ReviewSkill) ||
            !DmSurveySampling.Fraction(plan.Attendance) || !DmSurveySampling.Fraction(plan.Buffer) ||
            plan.StaffIds != null && (!plan.StaffIds.All(DmSurveySampling.Text) || plan.StaffIds.Distinct(StringComparer.Ordinal).Count() != plan.StaffIds.Length) ||
            plan.MonthlyBrief != null && (!DmSurveyValidTerms(plan.MonthlyBrief, GameMonth) || !plan.Methods.Contains(plan.MonthlyBrief.Method) ||
                !plan.MonthlyBrief.Scope.Economies.All(e => plan.Economies.Contains(e, StringComparer.Ordinal)))) return false;
        int staff = DmSurveyEmployees(companyId);
        if (plan.StaffIds != null && (plan.StaffIds.Length > staff || !plan.StaffIds.All(DmSurveyStaffIds(companyId).Contains))) return false;
        int assigned = plan.StaffIds?.Length ?? staff;
        if ((long)plan.MonthlyHours.Sampling + plan.MonthlyHours.Analysis + plan.MonthlyHours.Review > assigned * 160L) return false;
        var department = DmSurveyDepartmentFor(companyId);
        if (plan.Specialist && department?.Plan.Specialist != true && (assigned < 1 || plan.MonthlyCost <= 0 ||
            DmSurveySpendable(companyId, plan.MonthlyCost) < plan.MonthlyCost)) return false;
        var newPlan = plan with { Economies = DmSurveySampling.Distinct(plan.Economies), Methods = plan.Methods.Distinct().Order().ToArray(),
            StaffIds = plan.StaffIds?.ToArray(), MonthlyBrief = plan.MonthlyBrief == null ? null : DmSurveyCopy(plan.MonthlyBrief) };
        if (DmSurveyBook.Contracts.Values.Where(c => c.Supplier == companyId && c.Status == DmSurveyContractStatus.Signed)
            .SelectMany(c => c.Periods.Where(p => !p.Terminal)).SelectMany(p => p.Reservations)
            .Where(x => x.Key >= GameMonth).GroupBy(x => x.Key)
            .Any(g => !DmSurveyCapacity(companyId, newPlan, true).Covers(g.Aggregate(default(DmSurveyWork), (total, x) => total + x.Value)))) return false;
        department ??= new() { OpenedMonth = GameMonth };
        department.Plan = newPlan;
        department.Suspended = false;
        department.ClosedMonth = null;
        department.InternalCycle = null;
        department.InternalCompleted = default;
        department.InternalSamples.Clear();
        DmSurveyBook.Departments[companyId] = department;
        return true;
    }

    private DmSurveyWork DmSurveyCapacity(string company, DmSurveyDepartmentPlan plan, bool external, bool buffer = true)
    {
        long summed = (long)plan.MonthlyHours.Sampling + plan.MonthlyHours.Analysis + plan.MonthlyHours.Review;
        int staff = DmSurveyEmployees(company);
        if (staff > 0 && plan.StaffIds != null) staff = Math.Min(staff, plan.StaffIds.Count(DmSurveyStaffIds(company).Contains));
        double attendance = summed > 0 ? Math.Min(1, staff * 160d / summed) * plan.Attendance : 0;
        var total = DmSurveyScale(plan.MonthlyHours, attendance);
        var hours = external ? DmSurveyScale(total.Remaining(plan.InternalHours), buffer ? 1 - plan.Buffer : 1) : DmSurveyWork.Min(total, plan.InternalHours);
        return new(hours.Sampling, (int)Math.Floor(hours.Analysis * plan.AnalysisSkill), (int)Math.Floor(hours.Review * plan.ReviewSkill));
    }
    private static DmSurveyWork DmSurveyScale(DmSurveyWork h, double factor) =>
        new((int)Math.Floor(h.Sampling * factor), (int)Math.Floor(h.Analysis * factor), (int)Math.Floor(h.Review * factor));

    private DmSurveyWork DmSurveyReserved(string supplier, int month, DmSurveyPeriod excluded = null) => DmSurveyBook.Contracts.Values
        .Where(c => c.Supplier == supplier && c.Status == DmSurveyContractStatus.Signed).SelectMany(c => c.Periods)
        .Where(p => p != excluded && !p.Terminal).Aggregate(default(DmSurveyWork), (sum, p) => sum + p.Reservations.GetValueOrDefault(month));

    private bool DmSurveyPlan(string company, IEnumerable<DmSurveyPeriod> candidates, int month, DmSurveyPeriod excluded,
        out Dictionary<int, Dictionary<int, DmSurveyWork>> plans)
    {
        plans = [];
        if (DmSurveyDepartmentFor(company) is not { Plan: { } plan }) return false;
        var load = new Dictionary<int, DmSurveyWork>();
        var capacity = DmSurveyCapacity(company, plan, true, excluded == null);
        foreach (var p in candidates)
        {
            var slots = new Dictionary<int, DmSurveyWork>();
            var left = DmSurveyRequired(p.Terms).Remaining(p.Completed);
            int start = Math.Max(Math.Max(month, p.Terms.StartMonth), DmSurveyBook.LastClosedMonth + 1);
            if (IsDmSurveyDeviceQuestion(p.Terms) && p.Terms.ObserveFrom == p.Terms.ObserveThrough && p.FrameAudit == null)
                start = Math.Max(start, p.Terms.ObserveThrough);
            for (int m = start; m <= p.Terms.DeliveryMonth && left != default; m++)
            {
                var free = capacity.Remaining(DmSurveyReserved(company, m, excluded) + load.GetValueOrDefault(m));
                var slot = DmSurveySerialHours(left, free);
                // Analysis and review can share the last sampling month when both stages fit.
                if (slot == default) continue;
                slots[m] = slot;
                load[m] = load.GetValueOrDefault(m) + slot;
                left = left.Remaining(slot);
            }
            if (left != default) return false;
            plans.Add(p.Index, slots);
        }
        return true;
    }

    private static DmSurveyWork DmSurveySerialHours(DmSurveyWork left, DmSurveyWork free)
    {
        int sampling = Math.Min(left.Sampling, free.Sampling);
        int analysis = sampling == left.Sampling ? Math.Min(left.Analysis, free.Analysis) : 0;
        int review = analysis == left.Analysis && sampling == left.Sampling ? Math.Min(left.Review, free.Review) : 0;
        return new(sampling, analysis, review);
    }

    public DmSurveyDepartmentView GetDmSurveyDepartment(string companyId) => DmSurveyPlayer(companyId) ? GetDmSurveyDepartmentFor(companyId) : null;
    internal DmSurveyDepartmentView GetDmSurveyDepartmentFor(string companyId) => DmSurveyDepartmentFor(companyId) is not { } d ? null :
        new(d.Plan with { Economies = d.Plan.Economies.ToArray(), Methods = d.Plan.Methods.ToArray(), StaffIds = d.Plan.StaffIds?.ToArray(),
                MonthlyBrief = d.Plan.MonthlyBrief == null ? null : DmSurveyCopy(d.Plan.MonthlyBrief) }, d.Suspended,
            DmSurveyReserved(companyId, GameMonth), d.InternalCompleted, d.SuccessfulPeriods, d.FailedPeriods);

    public IReadOnlyList<DmSurveyServiceView> GetDmSurveyServices(int month) => DmSurveyBook == null || month < GameMonth || month > GameMonth + 120L
        ? [] : DmSurveyBook.Departments.OrderBy(x => x.Key, StringComparer.Ordinal)
            .Where(x => !x.Value.Suspended && x.Value.Plan.SellsServices && DmSurveyOperating(x.Key))
            .Select(x => new DmSurveyServiceView(x.Key, x.Value.Plan.Specialist, x.Value.Plan.Economies.ToArray(), x.Value.Plan.Methods.ToArray(),
                DmSurveyCapacity(x.Key, x.Value.Plan, true).Remaining(DmSurveyReserved(x.Key, month)), x.Value.SuccessfulPeriods, x.Value.FailedPeriods)).ToArray();

    public bool CloseDmSurveyDepartment(string companyId)
    {
        if (!CanRunDmSurveyCommandFor(companyId) || DmSurveyDepartmentFor(companyId) is not { } department) return false;
        ExecuteDmSurveyCommand(() => DmSurveyExit(companyId, department, GameMonth));
        return true;
    }

    private CourtSurveyIndex _courtSurveys;
    private sealed class CourtSurveyIndex
    {
        private readonly ILookup<string, DmSurveyContract> buyers, suppliers;
        internal CourtSurveyIndex(IEnumerable<DmSurveyContract> contracts)
        {
            var active = contracts.Where(x => x.Status == DmSurveyContractStatus.Signed).ToArray();
            buyers = active.ToLookup(x => x.Buyer, StringComparer.Ordinal);
            suppliers = active.ToLookup(x => x.Supplier, StringComparer.Ordinal);
        }
        internal IEnumerable<DmSurveyContract> Find(string company, bool supplier) =>
            (supplier ? suppliers : buyers)[company].Where(x => x.Status == DmSurveyContractStatus.Signed)
                .OrderBy(x => x.Id, StringComparer.Ordinal);
    }
#if DEBUG
    internal static void CheckCourtSurveys()
    {
        var rows = Enumerable.Range(0, 4096).Reverse().Select(i => new DmSurveyContract {
            Id = $"contract{i}", Buyer = $"b{i%91}", Supplier = $"s{i%73}",
            Status = i%5 == 0 ? DmSurveyContractStatus.Closed : DmSurveyContractStatus.Signed }).ToArray();
        var index = new CourtSurveyIndex(rows);
        int count = 0;
        foreach (bool supplier in new[] { true, false })
        for (int i = 0; i < 100; i++) {
            string party = supplier ? $"s{i}" : $"b{i}";
            var expected = rows.Where(x => (supplier ? x.Supplier : x.Buyer) == party && x.Status == DmSurveyContractStatus.Signed)
                .OrderBy(x => x.Id, StringComparer.Ordinal);
            var actual = index.Find(party, supplier).ToArray();
            if (!actual.SequenceEqual(expected)) throw new InvalidOperationException("Survey order mismatch");
            if (!supplier || i%2 == 0) {
                foreach (var row in actual) { row.Status = DmSurveyContractStatus.Closed; count++; }
                if (index.Find(party, supplier).Any()) throw new InvalidOperationException("Repeated survey closure");
            }
        }
        if (count != 3276) throw new InvalidOperationException("Survey coverage");
        Godot.GD.Print($"COURT SURVEY PASS rows={rows.Length} closed={count}");
    }
#endif
    private void DmSurveyExit(string company, DmSurveyDepartment department, int month)
    {
        department.Suspended = true;
        department.ClosedMonth ??= month;
        department.InternalSamples.Clear();
        department.InternalCompleted = default;
        foreach (var c in _courtSurveys?.Find(company, true) ?? DmSurveyBook.Contracts.Values.Where(x => x.Supplier == company && x.Status == DmSurveyContractStatus.Signed)
            .OrderBy(x => x.Id, StringComparer.Ordinal))
        {
            c.AutoRenew = false;
            if (c.Periods.FirstOrDefault(p => !p.Terminal) is { } p)
                DmSurveySettle(c, p, month, DmSurveyMeets(c, p) ? p.Escrow : 0, DmSurveyMeets(c, p) ? 0 : p.Guarantee, "supplier-exit");
        }
    }

    // Called while the legal company and its audited wallet still exist.
    internal bool CloseDmSurveyCompanyBeforeArchive(AIStudio studio)
    {
        if (studio == null || DmSurveyBook == null) return false;
        var wallet = studio.Wallet;
        string company = TechParty(studio);
        if (DmSurveyDepartmentFor(company) is { } department) DmSurveyExit(company, department, GameMonth);
        foreach (var c in _courtSurveys?.Find(company, false) ?? DmSurveyBook.Contracts.Values.Where(x => x.Buyer == company && x.Status == DmSurveyContractStatus.Signed)
            .OrderBy(x => x.Id, StringComparer.Ordinal))
        {
            var p = c.Periods.FirstOrDefault(x => !x.Terminal);
            if (p == null) continue;
            DmSurveySettle(c, p, GameMonth, Math.Min(p.DirectCost, p.Terms.CancellationLimit), 0, "buyer-cancelled");
        }
        return studio.Wallet.ChangeFrom(wallet) > 0;
    }
}
