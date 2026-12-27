using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record CompetitorScientistOrder(int SignedMonth, int CompanyId, int Seat, int Generation, int DueQuarter);

public partial class IndustryCampaignData
{
    public CompetitorScientistOrder ScientistOrder { get; set; }
}

public partial class GameManager
{
    private readonly record struct ScientistRecruiterSnapshot(string Name, double MarketShare);

    private static bool AvailableForCompetitorAppointment(IndustryRivalScientist scientist) =>
        scientist.Employer.Length == 0 && scientist.VacancyUntil == 0 && !scientist.Mentor && scientist.AppointmentDue < 0;

    private void PlanCompetitorScientistOrder()
    {
        var state = MarketRivals;
        if (GameMonth % 12 != 0 || state.PriorityHires != 0 || Industry.ScientistOrder != null) return;
        int seat = state.Scientists.FindIndex(AvailableForCompetitorAppointment);
        if (seat < 0 || state.Scientists.FindIndex(seat + 1, AvailableForCompetitorAppointment) < 0) return;
        var recruiter = CaptureScientistRecruiters(state).DefaultIfEmpty().MaxBy(static firm => firm.MarketShare);
        if (recruiter.Name == null) return;
        int generation = state.Scientists[seat].Generation;
        int quarter = RivalQuarter;
        int due = quarter + 2 + RivalDraw(state.Seed, quarter, "scientist/" + seat + "/" + generation, 3);
        Industry.ScientistOrder = new(GameMonth, CompetitorCompanyId(recruiter.Name), seat, generation, due);
    }

    private IEnumerable<ScientistRecruiterSnapshot> CaptureScientistRecruiters(IndustryRivalsData state)
    {
        foreach (var firm in state.Firms)
            if (IndependentRival(firm) && IndustryDecisionRosterIncludes(firm.Name) && RivalStudio(firm.Name).Money > 250000 &&
                !state.Scientists.Any(s => s.Employer == firm.Name && !s.Mentor))
                yield return new(firm.Name, firm.MarketShare);
    }

    private void ApplyCompetitorScientistOrder()
    {
        if (Industry.ScientistOrder is not {} order || order.SignedMonth >= GameMonth) return;
        Industry.ScientistOrder = null;
        var state = MarketRivals;
        if (order.SignedMonth != GameMonth - 1 || state.PriorityHires != 0 || order.Seat >= state.Scientists.Count ||
            PopulationById(order.CompanyId) is not {} company || state.Firms.Find(f => f.Name == company.Name) is not {} firm ||
            !IndependentRival(firm) || RivalStudio(company.Name).Money <= 250000 ||
            state.Scientists.Any(s => s.Employer == company.Name && !s.Mentor)) return;
        var candidate = state.Scientists[order.Seat];
        if (candidate.Generation != order.Generation || !AvailableForCompetitorAppointment(candidate)) return;
        candidate.Recruiter = company.Name;
        candidate.AppointmentDue = order.DueQuarter;
        // This order reserves a single public scientist seat. Other hiring reports carry no headcount.
        RivalReport(RivalQuarter, company.Name, "jobs", "recruit", order.DueQuarter, jobOpenings: 1);
    }

    private static void ValidateCompetitorScientistOrder(IndustryCampaignData state)
    {
        if (state.ScientistOrder is not {} order) return;
        if (order.SignedMonth != state.LastMonth || order.SignedMonth % 12 != 0 || order.CompanyId <= 0 ||
            order.Seat < 0 || order.Seat >= state.Rivals.Scientists.Count || order.Generation < 0 ||
            order.DueQuarter - order.SignedMonth / 3 is < 2 or > 4)
            throw new JsonException("Invalid queued scientist appointment");
    }
}
