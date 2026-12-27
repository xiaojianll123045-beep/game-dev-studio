using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

internal static partial class WorldAnnualEngine
{
    internal static long EntryCohorts(decimal demand, decimal capital, long workforce, decimal seed)
    {
        if (seed <= 0 || workforce < 2 || Math.Min(demand, capital) < seed) return 0;
        return Whole(Math.Min(workforce / 2, Math.Min(demand, capital) / seed));
    }

    internal static decimal HouseholdGap(decimal wallet, decimal wanted, decimal supplied) =>
        Math.Max(0, Math.Min(wallet, wanted - supplied));

    internal static decimal HouseholdInterest(long audience, decimal income, decimal price)
    {
        if (audience <= 0 || income <= 0 || price <= 0) return 0;
        return audience * (income / (income + price));
    }

    private sealed partial class Simulation
    {
        private readonly Dictionary<string, decimal> productionWork = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> researchWork = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Region, string Industry), decimal> salesByIndustry = new();
        private readonly Dictionary<(string Region, string Industry), decimal> previousSales = new();
        private readonly Dictionary<(string Economy, string Industry), decimal> entrantDemand = new();
        private readonly Dictionary<string, decimal> entrantCapital = new(StringComparer.Ordinal);
        private readonly Dictionary<string, long> entrantWorkforce = new(StringComparer.Ordinal);
        private readonly Dictionary<string, long> countryWorkforce = new(StringComparer.Ordinal);
        private readonly Dictionary<string, decimal> committedEntryCapital = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Economy, string Industry), decimal> committedEntryDemand = new();
        private readonly Dictionary<string, DateOnly> serviceDelivery = new(StringComparer.Ordinal);
        private readonly Dictionary<string, long> committedInstitutionHardware = new(StringComparer.Ordinal);
        private int admissionYear;
        private readonly Dictionary<string, List<WorldAnnualRegistration.Market>> countryMarkets = new(StringComparer.Ordinal);

        private void PrepareIndustryMarkets(int year)
        {
            if (admissionYear != year)
            {
                admissionYear = year;
                committedEntryCapital.Clear();
                committedEntryDemand.Clear();
            }
            productionWork.Clear();
            serviceDelivery.Clear();
            committedInstitutionHardware.Clear();
            researchWork.Clear();
            usedProductionWork.Clear();
            committedIndustryOrders.Clear();
            previousSales.Clear();
            foreach (var sale in salesByIndustry) previousSales.Add(sale.Key, sale.Value);
            salesByIndustry.Clear();
            entrantDemand.Clear();
            entrantCapital.Clear();
            entrantWorkforce.Clear();
            countryWorkforce.Clear();
            countryMarkets.Clear();
            countryAccess.Clear();
            foreach (string region in Regions) budgets[region] = new(Environment(year, region));
        }

        private readonly Dictionary<(string, WorldAnnualProductKind), long> householdOrders = new();
        private readonly Dictionary<(string Region, string Industry), decimal> consumerGaps = new();

        private void DecideIndustry(int year, CancellationToken cancel)
        {
            PrepareIndustryMarkets(year);
            var planningDay = new DateOnly(year, 3, 1);
            Settle(planningDay, cancel);
            AdmitIndustry(planningDay, baseline: false, cancel);
            consumerGaps.Clear();
            householdOrders.Clear();
            finalOffers.Clear();
#if DEBUG
            Godot.GD.Print($"HISTORY {year} activeAI={firms.Values.Count(f => f.Active)}");
#endif
            var agenda = firms.Values.Where(firm => firm.Active).OrderBy(firm => Draw(year, firm.RegionId, "agenda", firm.Id, "priority"))
                .ThenBy(firm => firm.Id, StringComparer.Ordinal).Select(firm => firm.Id).ToArray();
            foreach (string id in agenda)
            {
                cancel.ThrowIfCancellationRequested();
                Operate(id, planningDay);
                var firm = firms[id];
                if (!firm.Active) continue;
                LicenseTechnology(id, planningDay);
                Research(id, planningDay);
                bool services = firm.Industry == "services" || !HasKnowledge(id, "hardware_design", planningDay);
                if (services) BidService(id, planningDay);
                decimal team = Math.Max(0, firms[id].Staff - researchWork.GetValueOrDefault(id));
                productionWork[id] = team;
            }

            foreach (int month in new[] { 5, 7, 9, 11 })
            {
                var tradeDay = new DateOnly(year, month, 1);
                Settle(tradeDay, cancel);
                if (UsesFictionalLanguages(rulesVersion) && month == 9) AdvanceLanguages(tradeDay);
                if (UsesIndependentOs(rulesVersion)) AdvanceOperatingSystems(tradeDay);
                foreach (string id in agenda)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (!firms[id].Active) continue;
                    var product = SelectProduct(id, tradeDay);
                    if (product != null) ProduceIndustryBatch(product, tradeDay);
                }
            }
            // The last quote already subtracts booked orders. Do not sum repeated visits.
            foreach (var offer in finalOffers)
            {
                var product = offer.Product;
                decimal price;
                var unmet = QuotedUnits(product, offer.Region, new DateOnly(year, 11, 1), false, out price);
                var key = (offer.Region, product.Kind == WorldAnnualProductKind.Computer ? "hardware" :
                    product.Kind == WorldAnnualProductKind.Game ? "games" : "software");
                consumerGaps[key] = Math.Max(consumerGaps.GetValueOrDefault(key), unmet * price);
            }
            // A first title has no market quote yet. Use the installed base of a supported
            // household platform and the same unit cost as production, never a guaranteed sale.
            var homePlatforms = products.Values.Where(p => p.Kind == WorldAnnualProductKind.Computer &&
                p.SupportEndsOn > new DateOnly(year,11,1)).SelectMany(p => p.Stocks)
                .GroupBy(s => s.RegionId).ToDictionary(g => g.Key,g => g.Max(s => s.ActiveUnits));
            foreach (string region in Regions)
            {
                var market = budgets[region];
                long audience = homePlatforms.GetValueOrDefault(region);
                foreach (var (sector, kind, cost) in new[] { ("games", WorldAnnualProductKind.Game, GameUnitCost),
                    ("software", WorldAnnualProductKind.Software, SoftwareUnitCost) })
                {
                    if (audience <= 0 || consumerGaps.ContainsKey((region, sector)) || !EntryTechnology(sector,new DateOnly(year,11,1))) continue;
                    decimal interested = Whole(HouseholdInterest(audience, market.Environment.IncomePerConsumer, cost));
                    consumerGaps[(region,sector)] = HouseholdGap(market.Household, interested * cost,
                        householdOrders.GetValueOrDefault((region,kind)) * cost);
                }
                decimal requested = EntryIndustries.Sum(k => consumerGaps.GetValueOrDefault((region, k)));
                if (requested <= 0) continue;
                decimal payable = Math.Min(requested, market.Household);
                foreach (string kind in EntryIndustries)
                    consumerGaps[(region, kind)] = consumerGaps.GetValueOrDefault((region, kind)) / requested * payable;
            }
        }

        private void AdmitIndustry(DateOnly on, bool baseline, CancellationToken cancel)
        {
            if (registration == null) return;
            foreach (string region in Regions)
                countryMarkets[region] = registration.IndustryMarkets(region, on).ToList();
            var firmsByCountry = firms.Values.Where(firm => firm.Active && firm.RegisteredEconomyId != null)
                .ToLookup(firm => firm.RegisteredEconomyId, StringComparer.Ordinal);
            foreach (string region in Regions)
            {
                var environment = Environment(on.Year, region);
                var markets = countryMarkets[region];
                decimal household = markets.Sum(market => market.Household);
                decimal institution = markets.Sum(market => market.Institutional);
                foreach (var market in markets)
                {
                    string economy = market.Office.EconomyId;
                    decimal householdShare = household > 0 ? market.Household / household : 0;
                    decimal institutionShare = institution > 0 ? market.Institutional / institution : 0;
                    decimal householdBudget = Math.Min(market.Household, budgets[region].Household * householdShare);
                    decimal institutionBudget = Math.Min(market.Institutional, budgets[region].Institution * institutionShare);
                    decimal gap(string kind) => consumerGaps.GetValueOrDefault((region, kind)) * householdShare;
                    decimal total = gap("hardware") + gap("software") + gap("games");
                    decimal gapScale = total > 0 ? HouseholdGap(householdBudget, total, 0) / total : 0;
                    decimal institutionalGap(string kind) {
                        decimal prior = previousSales.GetValueOrDefault((region, kind)) * institutionShare;
                        long staff = firmsByCountry[economy].Where(f => f.Industry == kind && f.FoundedOn.Year < on.Year).Sum(f => (long)f.Staff);
                        return Math.Max(0, institutionBudget * .025m - Math.Max(prior, staff * environment.SeedCapital * .12m));
                    }
                    entrantDemand[(economy, "services")] = Math.Max(0m, Round(institutionBudget * .025m));
                    entrantDemand[(economy, "hardware")] = institutionalGap("hardware") + gap("hardware") * gapScale;
                    entrantDemand[(economy, "software")] = gap("software") * gapScale;
                    entrantDemand[(economy, "games")] = gap("games") * gapScale;
                    decimal addressable = 0;
                    foreach (string industry in EntryIndustries)
                    {
                        var key = (economy, industry);
                        addressable += entrantDemand[key];
                        entrantDemand[key] = Math.Max(0, entrantDemand[key] - committedEntryDemand.GetValueOrDefault(key));
                    }
                    decimal credit = Math.Clamp(1 - Stress(region, on, "Credit"), 0, 1);
                    entrantCapital[economy] = Math.Max(0, Round(addressable * market.Investment * credit * .65m) -
                        committedEntryCapital.GetValueOrDefault(economy));
                    entrantWorkforce[economy] = Math.Max(0, market.Workforce - firmsByCountry[economy].Sum(firm => (long)firm.Staff));
                    countryWorkforce[economy] = market.Workforce;
                }
            }

            if (UsesPooledOpening(rulesVersion))
            {
                AdmitRepresentativeIndustry(on, baseline, firmsByCountry, cancel);
                return;
            }

            foreach (string region in Regions)
            foreach (var market in countryMarkets[region])
            {
                var environment = Environment(on.Year, region);
                string economy = market.Office.EconomyId;
                AdmitPooledServices(market, region, on, baseline);
                if (market.Startup <= 0 || entrantWorkforce[economy] < 2) continue;
                decimal minimum = environment.SeedCapital;
                if (minimum <= 0) continue;
                var parents = new Queue<string>(firmsByCountry[economy].Where(f => f.FoundedOn < on &&
                    f.Cash - f.RestrictedCash - f.Debt >= minimum + environment.SeedCapital)
                    .OrderByDescending(f => f.Cash - f.RestrictedCash - f.Debt).ThenBy(f => f.Id, StringComparer.Ordinal).Select(f => f.Id));
                decimal savings = TeamFoundingSavings(region);
                var attempts = new Dictionary<string, long>();
                // No other origin runs during this admission loop. Only successful admissions change demand,
                // and only in their own sector. Keep each ordered quote until then.
                var quotes = new Dictionary<string, (List<(string Economy, decimal Available, decimal Access)> Rows, decimal Total)>();
                foreach (string kind in EntryIndustries)
                {
                    if (baseline || kind == "services" || !EntryTechnology(kind, on)) continue;
                    var rows = EntryDemand(market, region, kind, on).ToList();
                    decimal accessible = rows.Sum(row => row.Available);
                    quotes[kind] = (rows, accessible);
                    long count = EntryCohorts(accessible, entrantCapital[economy] + savings + parents.Count * minimum, entrantWorkforce[economy], minimum);
                    if (count > 0) attempts[kind] = count;
                }
                for (long slot = 0; attempts.Count > 0 && entrantWorkforce[economy] >= 2; slot++)
                foreach (string industry in attempts.Keys.OrderBy(kind => Draw(on.Year, region, "entry-order",
                    FormattableString.Invariant($"{economy}/{kind}/{slot}"), baseline ? "baseline" : "admit")).ToArray())
                {
                    cancel.ThrowIfCancellationRequested();
                    if (--attempts[industry] == 0) attempts.Remove(industry);
                    if (entrantWorkforce[economy] < 2) break;
                    var (destinations, opportunity) = quotes[industry];
                    if (opportunity < minimum) { attempts.Remove(industry); continue; }
                    string decision = FormattableString.Invariant($"{economy}/{industry}/{slot}");
                    decimal appetite = market.Startup * (opportunity / (opportunity + minimum));
                    if (Draw(on.Year, region, "industry-entry", decision, baseline ? "baseline" : "admit") >= appetite) continue;
                    var funding = new List<string>(3);
                    if (parents.Count > 0) funding.Add("subsidiary");
                    if (savings >= minimum) funding.Add("team");
                    if (entrantCapital[economy] >= minimum) funding.Add("capital");
                    if (funding.Count == 0) { attempts.Clear(); break; }
                    string source = funding[(int)(Draw(on.Year, region, "funding", decision, "source") * funding.Count)];
                    string parent = source == "subsidiary" ? parents.Dequeue() : null;
                    decimal equity = Found(environment, on, industry, market.Office, minimum, source, parent);
                    if (equity <= 0) continue;
                    if (source == "team") savings -= equity;
                    if (source == "capital")
                    {
                        entrantCapital[economy] -= equity;
                        committedEntryCapital[economy] = committedEntryCapital.GetValueOrDefault(economy) + equity;
                    }
                    entrantWorkforce[economy] -= 2;
                    // This is a capacity forecast for admission only, not a signed purchase or a cash posting.
                    decimal remaining = equity;
                    foreach (var destination in destinations)
                    {
                        decimal used = Math.Min(remaining, destination.Available);
                        var key = (destination.Economy, industry);
                        entrantDemand[key] -= used;
                        committedEntryDemand[key] = committedEntryDemand.GetValueOrDefault(key) + used;
                        remaining -= used;
                        if (remaining == 0) break;
                    }
                    if (attempts.ContainsKey(industry))
                    {
                        // Demand only decreases. Reprice touched markets, then sum in the original order.
                        decimal totalAvailable = 0;
                        for (int i = 0; i < destinations.Count; i++)
                        {
                            var destination = destinations[i];
                            decimal available = entrantDemand[(destination.Economy, industry)] * destination.Access;
                            destinations[i] = (destination.Economy, available, destination.Access);
                            if (available > 0) totalAvailable += available;
                        }
                        destinations.RemoveAll(static row => row.Available <= 0);
                        quotes[industry] = (destinations, totalAvailable);
                    }
                }
            }
        }

        private static readonly string[] EntryIndustries = ["services", "hardware", "software", "games"];
        private readonly Dictionary<(string Origin, string Destination, WorldAnnualProductKind Kind), decimal> countryAccess = new();

        private decimal CountryAccess(string origin, string destination, DateOnly on, WorldAnnualProductKind kind)
        {
            var key = (origin, destination, kind);
            if (!countryAccess.TryGetValue(key, out decimal access))
            {
                var route = EconomyTrade.Route(origin, destination, on.Year, RouteScope(kind));
                countryAccess.Add(key, access = route.Blocked ? 0 : (decimal)route.Access);
            }
            return access;
        }

        private bool EntryTechnology(string industry, DateOnly on) => industry switch
        {
            "software" => GlobalKnown("console_os", on),
            "games" => GlobalKnown("sdk", on),
            _ => true // An entrant can independently learn the first hardware designs from a funded research budget.
        };

        private IEnumerable<(string Economy, decimal Available, decimal Access)> EntryDemand(WorldAnnualRegistration.Market origin,
            string region, string industry, DateOnly on)
        {
            var kind = industry == "hardware" ? WorldAnnualProductKind.Computer : industry == "games" ? WorldAnnualProductKind.Game : WorldAnnualProductKind.Software;
            foreach (string destination in Regions.Prepend(region).Distinct(StringComparer.Ordinal))
            {
                if (industry == "services" && destination != region) continue;
                if (industry != "services" && routes[(on.Year, region, destination, kind)].Access <= 0) continue;
                foreach (var market in countryMarkets[destination])
                {
                    string economy = market.Office.EconomyId;
                    decimal access = economy == origin.Office.EconomyId ? 1m : industry == "services" ? 0m :
                        CountryAccess(origin.Office.EconomyId, economy, on, kind);
                    decimal available = entrantDemand.GetValueOrDefault((economy, industry)) * access;
                    if (available > 0) yield return (economy, available, access);
                }
            }
        }
    }
}
