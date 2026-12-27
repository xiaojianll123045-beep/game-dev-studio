using System;
using System.Linq;

public partial class GameManager
{
#if DEBUG
    private long _retainStaff, _retainPreview, _retainPublication, _retainCost;
#endif
    private int RetainFirstGameTeam(IndustryRivalFirm firm, IndustryCompetitorDesk desk, AIStudio studio,
        int layoffStaff, long severancePerSeat, System.Collections.Generic.Dictionary<string, GameDeviceCohort[]> devices, SoftwareQuoteCatalog catalog)
    {
        if (PopulationCompany(studio.Name) is not { } company || !PopulationPublishesGames(studio.Name)) return layoffStaff;
        int before = studio.EmployeeCount;
        var unit = company.Divisions.Find(division => division.Kind == EmpireKind.Games);
        int Delivery(int headcount) => PopulationDeliveryStaff(studio, unit,
            PopulationStaffTotals(company, headcount, firm).TryGetValue(EmpireKind.Games, out int seats) ? seats : 0);
#if DEBUG
            long startStaff = GC.GetAllocatedBytesForCurrentThread();
#endif
        int layoffDelivery = Delivery(layoffStaff);
        int currentDelivery = Delivery(before);
#if DEBUG
            _retainStaff += GC.GetAllocatedBytesForCurrentThread()-startStaff;
#endif
        if (layoffDelivery > 0 || currentDelivery <= 0) return layoffStaff;

        decimal cash = studio.Wallet.Available;
        decimal layoffSeverance = (decimal)(before - layoffStaff) * severancePerSeat;
        int retained = layoffStaff;
        int delivery = layoffDelivery;
        int months = 0;
        decimal commitments = 0, layoffOperating = 0, retainedOperating = 0, project = 0;
        RetentionPublicationQuote? publication = null;
        string system = null, region = null;
        var reason = Compare();
#if DEBUG
        if (CompetitorAI.RivalGameDecisionTraceEnabled)
            CompetitorAI.TraceRivalGameDecision(GameMonth, company.Id, studio.Name,
                reason == null ? "first_game_team_retained" : "first_game_team_layoff",
                new { reason, before, layoffStaff, layoffDelivery, retained, delivery, currentDelivery, cash, months,
                    layoffSeverance, retainedSeverance = (decimal)(before - retained) * severancePerSeat,
                    layoffOperating, retainedOperating, commitments, project, system, region, publication });
#endif
        return reason == null ? retained : layoffStaff;

        string Compare()
        {
            if (!ModAPI.IsFeatureEnabled(ModAPI.Features.CompetitorSystem) || !WorkforceEmployer(studio) ||
                studio.FoundedMonth >= GameMonth || EcoGameStartupProtected(studio) || studio.Releases.Count != 0 ||
                _competitor.UpcomingReleases.Any(row => row.studio == studio)) return "not_ordinary_first_title";
            if (!EraGenre(GameGenre.ACT) || !GameInitialUnlocks.IsThemeUnlocked(GameTheme.Modern, WorldTechnology))
                return "starter_concept_unavailable";
            int booked = (int)ReservedOriginalProductStaff(studio.Name) + F17VendorBookings(studio.Name) +
                (desk.Project?.Move == "flagship" ? 1 : 0);
            if (currentDelivery <= booked) return "staff_committed";
            int low = layoffStaff + 1, high = before;
            while (low < high) {
                int middle = low + (high - low) / 2;
                if (Delivery(middle) > booked) high = middle;
                else low = middle + 1;
            }
            retained = low;
            delivery = Delivery(retained);
#if DEBUG
            long startPreview = GC.GetAllocatedBytesForCurrentThread();
#endif
            var retainedPayroll = PreviewGameRetentionPayroll(studio, retained, out var retainedTrainees);
#if DEBUG
            _retainPreview += GC.GetAllocatedBytesForCurrentThread()-startPreview;
#endif
            int minimum = FixF23DecisionRules.For(GlobalSettings.AiDecisionDifficulty).MinProductionMonths;
            var concept = CompetitorAI.EcoStarterConcept("", minimum);
            double capacity = GameRetentionCapacity(retainedPayroll, delivery);
            if (!(capacity > 0) || !double.IsFinite(capacity)) return "no_effective_labor";
            // The quote assumes all retained trainees return before opening production.
            int teamReady = Math.Max(GameMonth, retainedTrainees.Select(person => person.F19Work.ReturnMonth).DefaultIfEmpty(GameMonth).Max()) + 1;
            string studioId = CompetitorAI.IndustryStudioId(studio);
            var payroll = studio.Payroll;
            commitments = (payroll?.WageBalance ?? 0) + (payroll?.RentBalance ?? 0) +
                (payroll?.F19SocialInsuranceDue ?? 0) + (payroll?.AdministrationDue ?? 0) + RivalResearchDebtDue(studio) +
                (decimal)Math.Max(0, Outstanding(desk.Project)) +
                _rivalProductResearch.Active.Where(p => p.CompanyId == studioId)
                    .Sum(p => Math.Max(0m, RemainingRivalResearchBudget(studio, p))) +
                Industry.CompetitorChannelOrders.Where(o => o.Company == studio.Name && o.Signed >= GameMonth - 1)
                    .Sum(o => (decimal)o.Budget);
            if (firm.Manufacturing != null && PopulationDeviceMaker(firm))
                commitments += (decimal)ReadCompetitorOperatingClose(firm, studio).Reserve(0);
            var rules = DesignBlueprint.Rules;
            decimal content = (decimal)rules.ArtCost(rules.Starter);
            decimal available = cash - (decimal)(before - retained) * severancePerSeat - commitments;
            project = content;
            if (available < content) return "project_cash_shortfall";
            var wageQuotes = new System.Collections.Generic.Dictionary<(int Start, int Finish, int Sale), decimal>();
            decimal Operating(RetentionPublicationQuote candidate)
            {
                var key = (candidate.StartMonth, candidate.FinishMonth, candidate.SaleMonth);
                if (!wageQuotes.TryGetValue(key, out decimal operating)) {
#if DEBUG
            long startCost = GC.GetAllocatedBytesForCurrentThread();
#endif
                    operating = GameRetentionOperatingCost(studio, retainedPayroll, retainedTrainees,
                        candidate.SaleMonth, candidate.StartMonth, candidate.FinishMonth);
#if DEBUG
            _retainCost += GC.GetAllocatedBytesForCurrentThread()-startCost;
#endif
                    wageQuotes.Add(key, operating);
                }
                return operating;
            }
#if DEBUG
            long startPublication = GC.GetAllocatedBytesForCurrentThread();
#endif
            publication = QuoteGameRetentionPublication(studio, concept, capacity, teamReady, devices, catalog,
                candidate => candidate.Cost + Operating(candidate));
#if DEBUG
            _retainPublication += GC.GetAllocatedBytesForCurrentThread()-startPublication;
#endif
            if (publication is not { } quote) return "no_reachable_publication_route";
            project += quote.Cost;
            system = quote.System;
            region = quote.Region;
            months = quote.SaleMonth - GameMonth;
            retainedOperating = Operating(quote);
            var layoffPayroll = PreviewGameRetentionPayroll(studio, layoffStaff, out var layoffTrainees);
            layoffOperating = GameRetentionOperatingCost(studio, layoffPayroll, layoffTrainees, quote.SaleMonth);
            return available < project + retainedOperating ? "project_cash_shortfall" : null;
        }
    }
}
