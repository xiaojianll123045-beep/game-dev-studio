using System;
using System.Linq;
using System.Text.Json.Serialization;

public sealed record EntrantRecruitmentPlan(
    [property: JsonRequired] int EntryMonth,
    [property: JsonRequired] int Target,
    [property: JsonRequired] int Months,
    [property: JsonRequired] int ProcessedMonths,
    [property: JsonRequired] int Hired)
{
    internal int PlannedThrough(int period) => (int)((long)Target * period / Months);
    internal bool ValidAt(int month) => EntryMonth >= 0 && EntryMonth <= month && Target > 0 && Months > 0 &&
        ProcessedMonths >= 0 && ProcessedMonths <= Months && ProcessedMonths <= month - EntryMonth &&
        Hired >= 0 && Hired <= PlannedThrough(ProcessedMonths);
}

public sealed partial class IndustryRivalFirm
{
    // Legacy firms have no order. Their opening roster and historical expenses are already closed.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EntrantRecruitmentPlan EntrantRecruitment { get; set; }
}

public partial class GameManager
{
    private void BeginEntrantRecruitment(IndustryRivalFirm firm)
    {
        firm.EntrantRecruitment ??= new(GameMonth, EmployeeStaffingCosts.EntrantHiringTarget,
            EmployeeStaffingCosts.EntrantHiringMonths, 0, 0);
    }

    internal void SettleEntrantRecruitment()
    {
        foreach (var firm in MarketRivals.Firms) {
            if (firm.EntrantRecruitment is not {} plan || plan.ProcessedMonths >= plan.Months) continue;
            int period = GameMonth - plan.EntryMonth;
            if (period <= plan.ProcessedMonths) continue;
            int processed = Math.Min(period, plan.Months);
            int hired = Recruitment.Roster(firm.Name).Count(p => p.Contract?.StartsWith("market/", StringComparison.Ordinal) == true);
            // A missed or unfunded tranche expires. A later month never hires or bills it again.
            if (period <= plan.Months && PopulationCompany(firm.Name) is {} company &&
                RivalStudio(firm.Name) is {} studio && !CourtFrozen(company.Id)) {
                int seats = plan.PlannedThrough(period) - plan.PlannedThrough(period - 1);
                QueueEntrantMarketRecruitment(firm, studio, seats);
            }
            firm.EntrantRecruitment = plan with { ProcessedMonths = processed, Hired = Math.Min(plan.PlannedThrough(processed), Math.Max(plan.Hired, hired)) };
        }
    }

    private void QueueEntrantMarketRecruitment(IndustryRivalFirm firm, AIStudio studio, int count)
    {
        if (count <= 0 || count > int.MaxValue - studio.EmployeeCount) return;
        var domain = RivalHiringDomain(firm);
        int cap = (int)(MarketWage(new(0, null, domain, 3, 20, 0, 0, 0, TalentSource.Opening), StudioOfficeRegion(studio)) * 1.2);
        QueueRivalRecruitment(studio.Name, domain, 0, 8, count, cap);
    }
}
