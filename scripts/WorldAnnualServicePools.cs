using System;
using System.Collections.Generic;

internal static partial class WorldAnnualEngine
{
    private sealed partial class Simulation
    {
        private readonly Dictionary<string, WorldAnnualServicePool> servicePools = new(StringComparer.Ordinal);

        // Service contracts close within the planning year. Only aggregate paid work is carried forward.
        private void AdmitPooledServices(WorldAnnualRegistration.Market market, string region, DateOnly on, bool baseline)
        {
            string id = market.Office.EconomyId;
            var budget = budgets[region];
            var env = budget.Environment;
            var previous = servicePools.GetValueOrDefault(id);
            long count = previous?.Count ?? 0;
            decimal cash = previous?.Cash ?? 0m;
            long labor = entrantWorkforce[id];
            decimal seed = env.SeedCapital;
            decimal wage = Round(365m * Math.Max(.35m, env.LaborCost) * (1 + env.IncomePerConsumer / 4));
            decimal demand = Round(entrantDemand[(id, "services")] * (1m - Stress(region, on, "OnsiteDemand") * .65m));
            decimal capacity = Round(seed * .135m);
            long keep = Math.Min(count, labor / 2);
            if (keep < count)
            {
                decimal payout = keep == 0 ? cash : Round(cash * (count - keep) / count);
                PostExternal(External("team-savings", region), payout);
                cash -= payout;
                count = keep;
            }
            int first = count > 0 ? previous.FirstYear : on.Year;
            decimal gap = Math.Max(0m, demand - capacity * count);
            decimal savings = TeamFoundingSavings(region);
            long investorSlots = seed > 0 ? Whole(entrantCapital[id] / seed) : 0;
            long slots = EntryCohorts(gap, seed * investorSlots + savings, labor - 2 * count, seed);
            if (slots > 0 && market.Startup > 0)
            {
                decimal appetite = Math.Clamp(market.Startup * gap / (gap + seed), 0m, 1m);
                long entrants = Whole(slots * appetite + Draw(on.Year, region, "service-batch", id, baseline ? "baseline" : "entry"));
                decimal capital = Math.Min(investorSlots, entrants) * seed;
                decimal teams = entrants * seed - capital;
                if (capital > 0)
                {
                    entrantCapital[id] -= capital;
                    committedEntryCapital[id] = committedEntryCapital.GetValueOrDefault(id) + capital;
                    PostExternal(External("investors", region), -capital);
                }
                if (teams > 0) PostExternal(External("team-savings", region), -teams);
                cash += capital + teams;
                count += entrants;
            }
            decimal paid = 0;
            if (!baseline && count > 0)
            {
                paid = Math.Min(budget.Institution, Math.Min(demand, capacity * count));
                decimal inputs = Round(paid * .22m);
                budget.Institution -= paid;
                budget.InstitutionSpent += paid;
                PostExternal(External("institutions", region), -paid);
                PostExternal(External("service-inputs", region), inputs);
                RecordIndustrySale(region, "services", paid);
                cash += paid - inputs;
                count = Math.Min(count, Whole(cash / (2m * wage)));
                decimal payroll = count * 2m * wage;
                cash -= payroll;
                budget.WagesPaid += payroll;
                budget.StaffPaid += count * 2;
                PostExternal(External("labor", region), payroll);
            }
            if (count == 0)
            {
                if (cash > 0) PostExternal(External("team-savings", region), cash);
                servicePools.Remove(id);
                return;
            }
            entrantWorkforce[id] -= count * 2;
            servicePools[id] = new(region, id, count, count * 2, cash, first, paid);
        }
    }
}