using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

internal static partial class WorldAnnualEngine
{
    private sealed partial class Simulation
    {
        private static int RepresentativeLimit(string industry, int year) => industry switch
        {
            "hardware" => year < 1980 ? 6 : year < 1995 ? 8 : 10,
            "software" => year < 1990 ? 3 : 5,
            "games" => year < 1990 ? 3 : 6,
            _ => 0
        };

        // Services already use one pooled ledger per economy. For the other sectors keep
        // a bounded panel of companies per region, with real dated registration and funding.
        private void AdmitRepresentativeIndustry(DateOnly on, bool baseline,
            ILookup<string, WorldAnnualFirm> firmsByCountry, CancellationToken cancel)
        {
            var activeBySector = firms.Values.Where(firm => firm.Active)
                .ToLookup(firm => (firm.RegionId, firm.Industry));
            foreach (string region in Regions)
            {
                cancel.ThrowIfCancellationRequested();
                var environment = Environment(on.Year, region);
                var markets = countryMarkets[region];
                foreach (var market in markets) AdmitPooledServices(market, region, on, baseline);
                if (baseline) continue;

                decimal minimum = environment.SeedCapital;
                if (minimum <= 0) continue;
                foreach (string industry in EntryIndustries)
                {
                    if (industry == "services" || !EntryTechnology(industry, on)) continue;
                    var incumbents = activeBySector[(region, industry)];
                    int openings = Math.Min(2, RepresentativeLimit(industry, on.Year) - incumbents.Count());
                    if (openings <= 0) continue;

                    // Seed each region from its own markets, favouring an eligible economy that
                    // offers demand and does not already supply many of the regional samples.
                    var incumbentsByEconomy = incumbents.ToLookup(firm => firm.RegisteredEconomyId, StringComparer.Ordinal);
                    var candidates = markets.Where(market =>
                            market.Startup > 0 && entrantWorkforce[market.Office.EconomyId] >= 2 &&
                            entrantDemand[(market.Office.EconomyId, industry)] >= minimum)
                        .OrderByDescending(market =>
                        {
                            string economy = market.Office.EconomyId;
                            decimal opportunity = entrantDemand[(economy, industry)];
                            decimal competition = 1m + incumbentsByEconomy[economy].Count();
                            return market.Startup * (opportunity / (opportunity + minimum)) / competition *
                                (.5m + Draw(on.Year, region, "representative-entry", economy, industry));
                        })
                        .ThenBy(market => market.Office.EconomyId, StringComparer.Ordinal);

                    foreach (var market in candidates)
                    {
                        cancel.ThrowIfCancellationRequested();
                        string economy = market.Office.EconomyId;
                        string funding = null;
                        string parentId = null;
                        if (entrantCapital[economy] >= minimum) funding = "capital";
                        else if (TeamFoundingSavings(region) >= minimum) funding = "team";
                        else
                        {
                            parentId = firmsByCountry[economy].Where(firm => firm.FoundedOn < on)
                                .Select(firm => firms[firm.Id])
                                .Where(firm => firm.Cash - firm.RestrictedCash - firm.Debt >= minimum * 2m)
                                .OrderByDescending(firm => firm.Cash - firm.RestrictedCash - firm.Debt)
                                .ThenBy(firm => firm.Id, StringComparer.Ordinal).Select(firm => firm.Id).FirstOrDefault();
                            if (parentId != null) funding = "subsidiary";
                        }
                        if (funding == null) continue;

                        decimal equity = Found(environment, on, industry, market.Office, minimum, funding, parentId);
                        if (equity <= 0) continue;
                        if (funding == "capital")
                        {
                            entrantCapital[economy] -= equity;
                            committedEntryCapital[economy] = committedEntryCapital.GetValueOrDefault(economy) + equity;
                        }
                        entrantWorkforce[economy] -= 2;
                        var demandKey = (economy, industry);
                        entrantDemand[demandKey] -= equity;
                        committedEntryDemand[demandKey] = committedEntryDemand.GetValueOrDefault(demandKey) + equity;
                        if (--openings == 0) break;
                    }
                }
            }
        }

        private string RepresentativeHardwareIsa(WorldAnnualFirm firm, DateOnly on)
        {
            // A stable phase and an evenly spaced progression cover the preference curve
            // across a small regional sample. The curve still favours established ISAs.
            int separator = firm.Id.LastIndexOf('/');
            decimal preference = Draw(0, firm.RegionId, "representative-isa", firm.Id, "fallback");
            if (int.TryParse(firm.Id.AsSpan(separator + 1), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out int serial))
            {
                const decimal spacing = .6180339887498948m;
                decimal phase = Draw(0, firm.RegionId, "representative-isa", firm.RegionId, "phase");
                preference = (phase + serial * spacing) % 1m;
            }

            int branch = preference >= .95m && IndependentIsas[4].AvailableOn <= on ? 4 :
                preference >= .84m && IndependentIsas[3].AvailableOn <= on ? 3 :
                preference >= .70m && IndependentIsas[2].AvailableOn <= on ? 2 :
                preference >= .53m && IndependentIsas[1].AvailableOn <= on ? 1 : 0;
            return IndependentIsas[branch].IsaId;
        }

        private decimal RepresentativeOutputWeight(WorldAnnualProduct product, int year)
        {
            // A representative can deliver a larger batch as the market matures. The scale
            // is applied to output per worker once, and every unit still needs materials,
            // buyer funding and an actual stock movement. Installations use those same units.
            var owner = firms[product.CompanyId];
            var environment = Environment(year, owner.RegionId);
            decimal maturity = year < 1970 ? 2m : year < 1985 ? 4m : year < 2000 ? 8m : 12m;
            decimal marketScale = Math.Clamp(environment.Population / 80_000_000m, .55m, 1.5m);
            decimal variation = .85m + Draw(product.ReleasedOn.Year, owner.RegionId, "representative-batch", product.Id,
                product.InstructionSetId ?? product.Kind.ToString()) * .30m;
            return Math.Clamp(maturity * marketScale * variation, 1m, 16m);
        }
    }
}
