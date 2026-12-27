using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

internal static partial class WorldAnnualEngine
{
    private sealed partial class Simulation
    {
        private static readonly string[] NameStarts = ["Aster", "Birch", "Cobalt", "Dawn", "Ember", "Flint", "Grove", "Helix",
            "Iris", "Juniper", "Kite", "Lumen", "Meridian", "Nimbus", "Opal", "Pine"];
        private static readonly string[] NameEnds = ["Works", "Systems", "Instruments", "Laboratory", "Computing", "Digital"];
        private readonly IndustryReplayState random;
        private readonly string rulesVersion;
        private readonly WorldAnnualRegistration registration;
        private readonly Dictionary<(int, string), WorldAnnualEnvironment> environments;
        private readonly Dictionary<(int, string, string, WorldAnnualProductKind), WorldAnnualRoute> routes;
        private readonly WorldAnnualTechRule[] technologyRules;
        private readonly ILookup<string, WorldAnnualTechRule> technologyRulesById;
        private readonly WorldAnnualTechRule[] licensableRules;
        private readonly WorldAnnualShock[] shocks;
        private readonly Dictionary<string, WorldAnnualFirm> firms = new(StringComparer.Ordinal);
        private readonly HashSet<int> brandCombinations = new();
        private readonly Dictionary<string, WorldAnnualProduct> products = new(StringComparer.Ordinal);
        private readonly List<WorldAnnualTechnology> technologies = [];
        private readonly Dictionary<string, WorldAnnualProject> projects = new(StringComparer.Ordinal);
        private readonly Dictionary<string, WorldAnnualContract> contracts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, WorldAnnualLoan> loans = new(StringComparer.Ordinal);
        private readonly Dictionary<string, WorldAnnualExternalAccount> accounts = new(StringComparer.Ordinal);
        private readonly PriorityQueue<WorldAnnualEvent, WorldAnnualEvent> events = new(EventOrder);
        private readonly Dictionary<string, WorldAnnualRegion> regionalState = new(StringComparer.Ordinal);
        private readonly Dictionary<string, RegionBudget> budgets = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> seats = new(StringComparer.Ordinal);
        private readonly HashSet<string> publicKnowledge = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Company, string Tech), DateOnly> knowledgeDates = new();
        private readonly Dictionary<string, int> releaseSerials = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> researchSerials = new(StringComparer.Ordinal);
        private readonly Dictionary<string, long> operatingStaffByRegion = new(StringComparer.Ordinal);
        private readonly Dictionary<string, long> operatingStaffByEconomy = new(StringComparer.Ordinal);
        private DateOnly staffingDay;

        private sealed class RegionBudget(WorldAnnualEnvironment environment)
        {
            internal readonly WorldAnnualEnvironment Environment = environment;
            internal decimal Household = Round(environment.Population * environment.IncomePerConsumer * 2m);
            internal decimal Institution = Round(environment.Population * environment.InstitutionalCapacity * .025m);
            internal long HouseholdHardwareRemaining = Whole(environment.Population * .10m);
            internal long HardwareSales;
            internal long GameSales;
            internal int GameReleases;
            internal readonly long[] HardwareByQuarter = new long[4];
            internal readonly long[] GamesByQuarter = new long[4];
            internal readonly int[] GameReleasesByQuarter = new int[4];
            internal decimal HouseholdSpent;
            internal decimal InstitutionSpent;
            internal decimal WagesPaid;
            internal long StaffPaid;
        }

        internal Simulation(WorldAnnualRequest request, bool initializeBaseline = true)
        {
            random = new() { Seed = request.WorldSeed };
            rulesVersion = request.RulesVersion;
            registration = rulesVersion == LegacyRulesVersion ? null : request.Registration;
            environments = request.Inputs.Environments.ToDictionary(row => (row.Year, row.RegionId));
            routes = request.Inputs.Routes.ToDictionary(row => (row.Year, row.Origin, row.Destination, row.Kind));
            technologyRules = request.Inputs.Technology.ToArray();
            technologyRulesById = technologyRules.ToLookup(rule => rule.Id, StringComparer.Ordinal);
            licensableRules = technologyRules.Where(rule => rule.Id is "hardware_design" or "console_os" or "sdk")
                .OrderBy(rule => rule.Complexity).ToArray();
            shocks = request.Inputs.Shocks.ToArray();
            if (!initializeBaseline) return;
            foreach (var entry in request.Inputs.BaselineTechnology)
            {
                var rule = technologyRulesById[entry.Id].Single();
                technologies.Add(new(entry.Id, null, entry.Date, "annual/baseline/" + entry.Id,
                    rule.Requirements.ToArray(), entry.Source, entry.Precision));
                publicKnowledge.Add(entry.Id);
            }
            foreach (string region in Regions)
            {
                var source = Environment(FirstYear, region);
                regionalState.Add(region, new(region, source.Population, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                    source.Population / 2, 0, source.IncomePerConsumer, 0, 0, MacroMethod, AdoptionMethod));
                if (rulesVersion != LegacyRulesVersion) continue;
                int foundingCount = (int)Math.Clamp(1 + Whole(source.InstitutionalCapacity / 18), 1L, 3L);
                for (int i = 0; i < foundingCount; i++) Found(source, new(FirstYear, 1, 1), "services");
            }
            if (rulesVersion != LegacyRulesVersion)
            {
                PrepareIndustryMarkets(FirstYear);
                AdmitIndustry(new(FirstYear, 1, 1), baseline: true, CancellationToken.None);
            }
        }

        internal void StartYear(int year)
        {
            checkpointClosedYear = 0;
            stressByDate.Clear();
            salesDraws.Clear();
            if (UsesIndependentOs(rulesVersion)) RefreshOsOffers(new DateOnly(year, 1, 1));
            foreach (string region in Regions) budgets[region] = new(Environment(year, region));
            // Previously pledged orders consume their buyer funding once, when accepted. Payable balances carry separately.
            foreach (var product in products.Values.ToArray())
            {
                if (product.Kind == WorldAnnualProductKind.Computer)
                {
                    // Prior snapshots retain the old array. Copy at most once, only for actual retirements.
                    WorldAnnualStock[] updated = null;
                    for (int i = 0; i < product.Stocks.Length; i++)
                    {
                        var stock = product.Stocks[i];
                        long householdRetired = Whole(stock.ActiveUnits * .135m);
                        long institutionRetired = Whole(stock.InstitutionalUnits * .10m);
                        if (householdRetired == 0 && institutionRetired == 0) continue;
                        if (UsesIndependentOs(rulesVersion))
                        {
                            RetireDevices(product.Id, stock, product.InstructionSetId, householdRetired, false);
                            RetireDevices(product.Id, stock, product.InstructionSetId, institutionRetired, true);
                        }
                        updated ??= (WorldAnnualStock[])product.Stocks.Clone();
                        updated[i] = stock with { ActiveUnits = stock.ActiveUnits - householdRetired,
                            RetiredUnits = stock.RetiredUnits + householdRetired, InstitutionalUnits = stock.InstitutionalUnits - institutionRetired,
                            InstitutionalRetired = stock.InstitutionalRetired + institutionRetired };
                    }
                    if (updated != null) products[product.Id] = product with { Stocks = updated };
                }
                var owner = firms[product.CompanyId];
                if (owner.Active && product.SupportEndsOn.Year >= year) continue;
                var warehouse = Stock(product.Id, owner.RegionId);
                long scrap = warehouse.OnHand - warehouse.Locked;
                if (scrap == 0) continue;
                decimal cost = scrap * product.UnitCost;
                firms[owner.Id] = ChangeEarnings(owner with { InventoryCost = owner.InventoryCost - cost }, -cost);
                products[product.Id] = products[product.Id] with { Scrapped = product.Scrapped + scrap };
                SetStock(product.Id, owner.RegionId, warehouse with { OnHand = warehouse.OnHand - scrap });
            }
        }

        internal void Decide(int year, CancellationToken cancel)
        {
            if (rulesVersion != LegacyRulesVersion)
            {
                DecideIndustry(year, cancel);
                return;
            }
            var planningDay = new DateOnly(year, 3, 1);
            Settle(planningDay, cancel);
            bool softwareMarket = GlobalKnown("console_os", planningDay);
            bool gameMarket = GlobalKnown("sdk", planningDay);
            var startingFirms = firms.Values.Where(firm => firm.Active).OrderBy(firm => firm.Id, StringComparer.Ordinal).ToArray();
            var activeByRegion = startingFirms.ToLookup(firm => firm.RegionId);
            foreach (string region in Regions)
            {
                cancel.ThrowIfCancellationRequested();
                var environment = Environment(year, region);
                int existing = activeByRegion[region].Count();
                decimal stress = Stress(region, planningDay, "Credit");
                decimal entry = Math.Clamp(environment.StartupAccess * (.8m - stress * .55m) + (4m - existing) * .07m, .05m, .85m);
                int sustainable = 2 + Math.Min(5, (int)(environment.InstitutionalCapacity / 12));
                if (existing == 0 || existing < sustainable && Draw(year, region, "entry", region, "launch") < entry)
                {
                    decimal mix = Draw(year, region, "entry", region, "industry");
                    string industry = gameMarket && mix > .72m ? "games" :
                        softwareMarket && mix > .43m ? "software" : mix > .25m ? "hardware" : "services";
                    Found(environment, planningDay, industry);
                }
            }

            // Decision order is keyed by independent draws. The ordinal ID breaks a tie without using enumeration order.
            var agenda = firms.Values.Where(firm => firm.Active).OrderBy(firm => Draw(year, firm.RegionId, "agenda", firm.Id, "priority"))
                .ThenBy(firm => firm.Id, StringComparer.Ordinal).Select(firm => firm.Id).ToArray();
            var tradeDay = new DateOnly(year, 9, 1);
            foreach (string id in agenda)
            {
                cancel.ThrowIfCancellationRequested();
                Operate(id, planningDay);
                if (!firms[id].Active) continue;
                LicenseTechnology(id, planningDay);
                Research(id, planningDay);
                if (firms[id].Industry is "services" or "software" || !HasKnowledge(id, "hardware_design", planningDay))
                    BidService(id, planningDay);
            }
            Settle(tradeDay, cancel);
            foreach (string id in agenda)
            {
                cancel.ThrowIfCancellationRequested();
                if (!firms[id].Active) continue;
                var product = SelectProduct(id, tradeDay);
                if (product != null) ProduceAndSell(product.Id, tradeDay);
            }
        }

        private WorldAnnualEnvironment Environment(int year, string region) => environments[(year, region)];
        private decimal Draw(int year, string region, string phase, string entity, string slot)
        {
            // Format the identical invariant UTF-8 domain without allocating a string and a byte[] per draw.
            Span<byte> domain = stackalloc byte[256];
            ulong origin = System.Text.Unicode.Utf8.TryWrite(domain, System.Globalization.CultureInfo.InvariantCulture,
                $"{rulesVersion}/{year}/{region}/{phase}/{entity}/{slot}", out int length)
                ? random.DomainSeedBytes(domain[..length])
                : random.DomainSeed(FormattableString.Invariant($"{rulesVersion}/{year}/{region}/{phase}/{entity}/{slot}"));
            ulong word = IndustryReplayState.Mix(unchecked(origin + 0x9e3779b97f4a7c15UL));
            return (word >> 11) / 9007199254740992m;
        }

        private readonly Dictionary<(string Region, DateOnly On, string Channel), decimal> stressByDate = new();
        private decimal Stress(string region, DateOnly on, string channel)
        {
            var key = (region, on, channel);
            if (stressByDate.TryGetValue(key, out decimal stress)) return stress;
            int index = Array.IndexOf(Regions, region);
            decimal remaining = 1m;
            foreach (var shock in shocks)
                if (shock.Channel == channel && shock.Effective <= on && on < shock.Until)
                    remaining *= 1m - shock.Impulse * shock.Exposures[index] *
                        (shock.Until.DayNumber - on.DayNumber) / (shock.Until.DayNumber - shock.Effective.DayNumber);
            return stressByDate[key] = 1m - remaining;
        }

        private decimal Found(WorldAnnualEnvironment environment, DateOnly on, string industry,
            WorldAnnualRegistration.Entry office = null, decimal? availableEquity = null,
            string foundingSource = null, string foundingParentId = null)
        {
            string region = environment.RegionId;
            WorldAnnualFirm parent = null;
            if (foundingSource == "subsidiary")
            {
                if (foundingParentId == null || !firms.TryGetValue(foundingParentId, out parent) ||
                    !parent.Active || parent.FoundedOn >= on) return 0;
                availableEquity = Math.Min(availableEquity ?? decimal.MaxValue, parent.Cash - parent.RestrictedCash);
            }
            else if (foundingParentId != null || foundingSource is not (null or "capital" or "team")) return 0;
            else if (foundingSource == "capital" && availableEquity == null) return 0;
            else if (foundingSource == "team")
                availableEquity = Math.Min(availableEquity ?? decimal.MaxValue, TeamFoundingSavings(region));

            int seat = seats.GetValueOrDefault(region) + 1;
            string id = FormattableString.Invariant($"annual/{region}/firm/{seat:D3}");
            decimal scale = .7m + Draw(on.Year, region, "entry", id, "capital") * .8m;
            decimal equity = Math.Min(availableEquity ?? decimal.MaxValue, Round(environment.SeedCapital * scale));
            if (equity <= 0) return 0;
            decimal fixedAssets = Round(equity * .22m);
            int stem = (int)(Draw(on.Year, region, "entry", id, "name-stem") * NameStarts.Length);
            int suffix = (int)(Draw(on.Year, region, "entry", id, "name-suffix") * NameEnds.Length);
            string name = FormattableString.Invariant($"{NameStarts[stem]} {NameEnds[suffix]} {region} {seat}");
            int brand = CompanyBrandIdentity.Generate(id, region, random.Seed, brandCombinations.Contains);
            var registered = office ?? registration?.Choose(random, id, region, on, industry);
            firms.Add(id, new(id, name, region, on, null, industry, equity - fixedAssets, 0, fixedAssets, 0, 0, 0, equity,
                office == null ? Math.Min(8, 2 + (int)(equity / 100_000m)) : 2, .25m, 0, 0, equity, 0)
                {
                    BinaryNameId = brand == 0 ? null : brand,
                    RegisteredEconomyId = registered?.EconomyId,
                    RegistrationSource = registered?.Source,
                    FoundingSource = foundingSource,
                    FoundingParentId = foundingParentId
                });
            seats[region] = seat;
            if (brand != 0) brandCombinations.Add(BrandNameCodec.CombinationIndex(brand));
            if (parent != null)
                firms[parent.Id] = parent with { Cash = parent.Cash - equity, SubsidiaryInvestment = parent.SubsidiaryInvestment + equity };
            else
                PostExternal(External(foundingSource == "team" ? "team-savings" : "investors", region), -equity);
            PostExternal(External("facilities", region), fixedAssets);
            return equity;
        }

        private decimal TeamFoundingSavings(string region) => accounts.GetValueOrDefault(External("team-savings", region))?.NetCash ?? 0m;

        private void CountOperatingStaff(WorldAnnualFirm firm, long change)
        {
            operatingStaffByRegion[firm.RegionId] = operatingStaffByRegion.GetValueOrDefault(firm.RegionId) + change;
            if (firm.RegisteredEconomyId is { } economy)
                operatingStaffByEconomy[economy] = operatingStaffByEconomy.GetValueOrDefault(economy) + change;
        }

        private void Operate(string id, DateOnly on)
        {
            if (staffingDay != on)
            {
                // Founding and loan settlement run before this day's operating agenda.
                staffingDay = on;
                operatingStaffByRegion.Clear();
                operatingStaffByEconomy.Clear();
                foreach (var pool in servicePools.Values)
                {
                    operatingStaffByRegion[pool.RegionId] = operatingStaffByRegion.GetValueOrDefault(pool.RegionId) + pool.Staff;
                    operatingStaffByEconomy[pool.EconomyId] = pool.Staff;
                }
                foreach (var active in firms.Values)
                    if (active.Active && active.Staff > 0) CountOperatingStaff(active, active.Staff);
            }
            var firm = firms[id];
            int priorStaff = firm.Active ? firm.Staff : 0;
            var environment = Environment(on.Year, firm.RegionId);
            decimal rate = .075m + Stress(firm.RegionId, on, "Credit") * .18m;
            if (firm.Cash < environment.SeedCapital * .35m && firm.Debt == 0 &&
                Draw(on.Year, firm.RegionId, "finance", id, "offer") < environment.InvestmentAccess * (1 - rate))
            {
                decimal principal = Round(environment.SeedCapital * .55m);
                string bank = External("finance", firm.RegionId);
                var loan = new WorldAnnualLoan(FormattableString.Invariant($"{id}/loan/{on.Year}"), id, bank, principal, rate,
                    new DateOnly(on.Year + 1, 2, 10));
                loans.Add(loan.Id, loan);
                Enqueue(loan.Id, loan.DueOn, WorldAnnualEventKind.LoanPayment, id);
                PostExternal(bank, -principal);
                firm = firm with { Cash = firm.Cash + principal, Debt = firm.Debt + principal };
            }
            long capacity = environment.Population / 2;
            long others = operatingStaffByRegion.GetValueOrDefault(firm.RegionId) - priorStaff;
            long availableStaff = capacity - others;
            if (rulesVersion != LegacyRulesVersion && firm.RegisteredEconomyId is { } country && countryWorkforce.TryGetValue(country, out long workers))
                availableStaff = Math.Min(availableStaff, workers - (operatingStaffByEconomy.GetValueOrDefault(country) - priorStaff));
            decimal wage = Round(365m * Math.Max(.35m, environment.LaborCost) * (1 + environment.IncomePerConsumer / 4));
            decimal spendable = firm.Cash - firm.RestrictedCash;
            decimal desiredStaff = 2 + decimal.Floor(firm.FixedAssets / 4_000m);
            long target = rulesVersion == LegacyRulesVersion ? (long)Math.Min(1_000m, desiredStaff) :
                (long)Math.Min(int.MaxValue, desiredStaff);
            int staff = (int)Math.Max(0, Math.Min(Math.Min(target, availableStaff), Whole(spendable / (3 * wage))));
            decimal cost = staff * wage;
            decimal depreciation = Round(firm.FixedAssets * .06m);
            bool desktop = HasKnowledge(id, "device.Desktop", on);
            decimal investment = staff > 0 && spendable > environment.SeedCapital * .95m &&
                (firm.Industry == "hardware" || HasKnowledge(id, "hardware_design", on))
                ? Round(Math.Min(desktop ? environment.SeedCapital * .30m + firm.FixedAssets * .16m : environment.SeedCapital * .18m,
                    (spendable - cost) * .12m)) : 0;
            firm = ChangeEarnings(firm with { Cash = firm.Cash - cost - investment, Staff = staff, FixedAssets = firm.FixedAssets - depreciation + investment,
                AccumulatedDepreciation = firm.AccumulatedDepreciation + depreciation }, -cost - depreciation);
            PostExternal(External("labor", firm.RegionId), cost);
            if (rulesVersion != LegacyRulesVersion)
            {
                var labor = budgets[firm.RegionId];
                labor.WagesPaid += cost;
                labor.StaffPaid += staff;
            }
            if (investment > 0) PostExternal(External("facilities", firm.RegionId), investment);
            if (staff == 0 && firm.Debt == 0 && firm.Receivables == 0 && !pendingBySeller.ContainsKey(id))
            {
                firm = firm with { ExitedOn = on };
                projects.Remove(id);
            }
            CountOperatingStaff(firm, (firm.Active ? firm.Staff : 0) - (long)priorStaff);
            firms[id] = firm;
        }

        private bool HasKnowledge(string company, string tech, DateOnly on) => publicKnowledge.Contains(tech) ||
            knowledgeDates.TryGetValue((company, tech), out var date) && date <= on;

        private bool CanResearch(string id, WorldAnnualTechRule rule, DateOnly on)
        {
            if (on.Year < rule.EarliestResearchYear || HasKnowledge(id, rule.Id, on)) return false;
            foreach (string tech in rule.Requirements)
                if (!HasKnowledge(id, tech, on)) return false;
            return true;
        }

        private DateOnly licenseIndexDay;
        private ILookup<string, string> licenseHolders;
        private readonly Dictionary<(string Tech, string Region), Queue<string>> licenseIndex = new();
        private void LicenseTechnology(string id, DateOnly on)
        {
            var buyer = firms[id];
            if (buyer.Industry == "hardware" || buyer.Staff < 2 ||
                Draw(on.Year, buyer.RegionId, "license", id, "offer") >= Environment(on.Year, buyer.RegionId).InvestmentAccess * .65m)
                return;
            var target = licensableRules.FirstOrDefault(rule => CanResearch(id, rule, on));
            if (target == null) return;
            if (licenseIndexDay != on)
            {
                licenseIndexDay = on;
                licenseIndex.Clear();
                // Today's acquisitions cannot be sold today. Share the prior holders across buyer regions.
                licenseHolders = technologies.Where(row => (row.TechId is "hardware_design" or "console_os" or "sdk") &&
                    row.CompanyId != null && row.AcquiredOn < on && row.Source != "annual-world/license")
                    .ToLookup(row => row.TechId, row => row.CompanyId, StringComparer.Ordinal);
            }
            var key = (target.Id, buyer.RegionId);
            if (!licenseIndex.TryGetValue(key, out var candidates))
            {
                candidates = new Queue<string>(licenseHolders[target.Id].Select(company => firms[company])
                    .Where(seller => seller.Active).Select(seller => (Seller: seller, Route:
                        routes[(on.Year, seller.RegionId, buyer.RegionId, WorldAnnualProductKind.Software)]))
                    .Where(offer => offer.Route.Access > 0).OrderByDescending(offer => offer.Route.Access)
                    .ThenBy(offer => offer.Seller.Id, StringComparer.Ordinal).Select(offer => offer.Seller.Id));
                licenseIndex.Add(key, candidates);
            }
            while (candidates.Count > 0 && !firms[candidates.Peek()].Active) candidates.Dequeue();
            if (candidates.Count == 0) return;
            var vendor = firms[candidates.Peek()];
            var origin = (Seller: vendor, Route: routes[(on.Year, vendor.RegionId, buyer.RegionId, WorldAnnualProductKind.Software)]);
            if (origin.Seller == null) return;
            decimal fee = Round(Environment(on.Year, buyer.RegionId).SeedCapital * .08m * origin.Route.LandedCost);
            if (fee > (buyer.Cash - buyer.RestrictedCash) * .35m) return;
            firms[buyer.Id] = ChangeEarnings(buyer with { Cash = buyer.Cash - fee }, -fee);
            firms[origin.Seller.Id] = ChangeEarnings(origin.Seller with { Cash = origin.Seller.Cash + fee }, fee);
            knowledgeDates.Add((id, target.Id), on);
            if (researchDay == on && researchBits.TryGetValue(target.Id, out var bit))
                knownByFirm[id] = knownByFirm.GetValueOrDefault(id) | bit;
            technologies.Add(new(target.Id, id, on, $"{id}/license/{target.Id}", target.Requirements.ToArray(),
                "annual-world/license", "Day") { SourceCompanyId = origin.Seller.Id });
            if (projects.GetValueOrDefault(id)?.TechId == target.Id) projects.Remove(id);
        }

        // A technology is acquired at most once by a company. Build the planning-day view once,
        // adding same-day licenses immediately. Future breakthroughs enter next year’s view.
        private readonly Dictionary<string, UInt128> researchBits = new(StringComparer.Ordinal);
        private readonly Dictionary<string, UInt128> knownByFirm = new(StringComparer.Ordinal);
        private (UInt128 Self, UInt128 Required)[] researchMasks;
        private DateOnly researchDay;
        private UInt128 publicBits;

        private void PrepareResearchMasks(DateOnly on)
        {
            researchDay = on;
            if (technologyRules.Length > 128) return;
            if (researchMasks == null)
            {
                for (int i = 0; i < technologyRules.Length; i++) researchBits[technologyRules[i].Id] = (UInt128)1 << i;
                if (technologyRules.Any(rule => rule.Requirements.Any(tech => !researchBits.ContainsKey(tech)))) return;
                researchMasks = technologyRules.Select(rule => (researchBits[rule.Id],
                    rule.Requirements.Aggregate((UInt128)0, (mask, tech) => mask | researchBits[tech]))).ToArray();
            }
            publicBits = 0;
            foreach (string tech in publicKnowledge) publicBits |= researchBits.GetValueOrDefault(tech);
            knownByFirm.Clear();
            foreach (var (key, date) in knowledgeDates)
                if (date <= on && researchBits.TryGetValue(key.Tech, out var bit))
                    knownByFirm[key.Company] = knownByFirm.GetValueOrDefault(key.Company) | bit;
        }

        private void Research(string id, DateOnly on)
        {
            var firm = firms[id];
            var environment = Environment(on.Year, firm.RegionId);
            if (!projects.TryGetValue(id, out var project))
            {
                if (firm.Staff < 2) return;
                WorldAnnualTechRule choice = null;
                decimal bestValue = 0m;
                if (researchDay != on) PrepareResearchMasks(on);
                UInt128 known = publicBits | knownByFirm.GetValueOrDefault(id);
                for (int i = 0; i < technologyRules.Length; i++)
                {
                    var rule = technologyRules[i];
                    if (researchMasks != null)
                    {
                        var mask = researchMasks[i];
                        if (on.Year < rule.EarliestResearchYear || (known & mask.Self) != 0 ||
                            (known & mask.Required) != mask.Required) continue;
                    }
                    else if (!CanResearch(id, rule, on)) continue;
                    decimal value = ResearchValue(firm, rule, on);
                    if (choice == null || value > bestValue ||
                        value == bestValue && StringComparer.Ordinal.Compare(rule.Id, choice.Id) < 0)
                    {
                        choice = rule;
                        bestValue = value;
                    }
                }
                if (choice == null || UsesGeneratedTechnology(rulesVersion) && bestValue <= 0) return;
                int serial = researchSerials.GetValueOrDefault(id) + 1;
                researchSerials[id] = serial;
                project = new(FormattableString.Invariant($"{id}/research/{serial}"), id, choice.Id, 0, 0, 1, on.AddYears(1));
            }

            int team = Math.Min(firm.Staff / 2, Math.Max(1, (int)(firm.Staff * .35m)));
            decimal capacity = Math.Min(firm.Cash - firm.RestrictedCash, environment.SeedCapital * .32m);
            decimal spend = Round(capacity * (.18m + Draw(on.Year, firm.RegionId, "research", id, "investment") * .40m));
            if (rulesVersion != LegacyRulesVersion) researchWork[id] = spend > 0 ? team : 0;
            if (team == 0 || spend <= 0)
            {
                projects[id] = project with { Staff = 0, NextMilestoneOn = on.AddYears(1) };
                return;
            }
            var target = technologyRulesById[project.TechId].Single();
            decimal depth = target.Complexity - 1;
            decimal efficiency = Math.Clamp(environment.GridCapacity / 1000, .35m, 1.35m);
            decimal gain = spend * (1 + team * .35m) * efficiency / (800m + depth * 5_800m);
            gain *= .65m + Draw(on.Year, firm.RegionId, "research", id, target.Id) * .65m;
            firms[id] = ChangeEarnings(firm with { Cash = firm.Cash - spend }, -spend);
            PostExternal(External("research-inputs", firm.RegionId), spend);
            project = project with { Staff = team, Invested = project.Invested + spend, Progress = Math.Min(1m,
                decimal.Round(project.Progress + gain, 6)), NextMilestoneOn = on.AddYears(1) };
            if (project.Progress < 1)
            {
                projects[id] = project;
                return;
            }
            var date = on.AddDays(75 + (int)(Draw(on.Year, firm.RegionId, "research", id, "breakthrough-day") * 95));
            knowledgeDates.Add((id, target.Id), date);
            technologies.Add(new(target.Id, id, date, project.Id + "/completed", target.Requirements.ToArray(), rulesVersion, "Day"));
            projects.Remove(id);
        }

        private decimal ResearchValue(WorldAnnualFirm firm, WorldAnnualTechRule rule, DateOnly on)
        {
            decimal preference = (firm.Industry, rule.Domain) switch
            {
                ("hardware", "processor_architecture" or "wired_networking" or "memory_and_storage") => .35m,
                ("software", "operating_systems" or "compilers_and_development_tools") => .40m,
                ("games", "display_and_graphics" or "audio" or "artificial_intelligence") => .40m,
                _ => 0m
            };
            decimal enabling = rule.Id switch
            {
                "hardware_design" => .65m, "console_os" => .50m, "sdk" => .35m, "net_v1" => .14m,
                "device.Desktop" => .52m, "os.Hal" => .39m, "os.Preempt" => .25m, "os.Timer" => .20m, _ => 0m
            };
            if (rulesVersion != LegacyRulesVersion && (firm.Industry is "hardware" or "services") &&
                (rule.Id is "device.Desktop" or "os.Hal" or "os.Preempt" or "os.Timer")) enabling += .65m;
            if (UsesGeneratedTechnology(rulesVersion))
            {
                decimal demand = Math.Clamp(regionalState[firm.RegionId].InstalledComputers / 20_000m, 0m, 1m);
                bool implementsSoftware = firm.Industry is "hardware" or "services" or "software" or "games";
                bool priority = rule.Id is "industry.wall.address" or "compiler" or "console_os" ||
                    rulesVersion == NativeCatalogRulesVersion && rule.Id == "language.C";
                if (implementsSoftware && priority)
                    enabling += demand * .80m;
                if (UsesFictionalLanguages(rulesVersion) && firm.Industry is "hardware" or "software" or "services" &&
                    rule.Id is "industry.wall.address" or "compiler") enabling += .55m;
                if (implementsSoftware && rule.Id.StartsWith("language.", StringComparison.Ordinal))
                    enabling += demand * .45m * Environment(on.Year, firm.RegionId).InvestmentAccess;
            }
            return preference + enabling + Draw(on.Year, firm.RegionId, "research-order", firm.Id, rule.Id) * .65m
                - rule.Complexity * .065m;
        }

        private void PostExternal(string id, decimal net, decimal payable = 0)
        {
            var account = accounts.GetValueOrDefault(id) ?? new(id, 0, 0);
            accounts[id] = account with { NetCash = account.NetCash + net, Payables = account.Payables + payable };
        }

        private static string External(string actor, string region) => $"external/{actor}/{region}";
        private static WorldAnnualFirm ChangeEarnings(WorldAnnualFirm firm, decimal delta) =>
            firm with { Equity = firm.Equity + delta, RetainedEarnings = firm.RetainedEarnings + delta };
    }
}
