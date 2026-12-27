using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

internal static partial class WorldAnnualEngine
{
    private sealed partial class Simulation
    {
        private void BidService(string id, DateOnly on)
        {
            var firm = firms[id];
            int availableStaff = firm.Staff - (projects.GetValueOrDefault(id)?.Staff ?? 0);
            if (rulesVersion != LegacyRulesVersion) availableStaff = firm.Staff - researchWork.GetValueOrDefault(id);
            if (availableStaff == 0) return;
            var market = budgets[firm.RegionId];
            decimal demand = 1 - Stress(firm.RegionId, on, "OnsiteDemand") * .65m;
            decimal amount = Round(market.Environment.SeedCapital * (.11m + .12m * firm.Reputation) * demand *
                (.75m + .65m * Draw(on.Year, firm.RegionId, "service", id, "bid")));
            decimal expense = Round(amount * .22m);
            if (amount <= 0 || amount > market.Institution || expense > firm.Cash - firm.RestrictedCash) return;
            market.Institution -= amount;
            if (rulesVersion != LegacyRulesVersion) RecordIndustrySale(firm.RegionId, "services", amount);
            firms[id] = firms[id] with { RestrictedCash = firm.RestrictedCash + expense };
            // An accepted job occupies one staff slot and its supplies through fulfillment.
            var deliver = on.AddDays(48 + (int)(Draw(on.Year, firm.RegionId, "service", id, "lead") * 42));
            if (rulesVersion != LegacyRulesVersion) serviceDelivery[id] = deliver;
            string order = FormattableString.Invariant($"{id}/service/{on.Year}");
            AddContract(new(order, id, External("institutions", firm.RegionId), null, firm.RegionId, 1, 0, amount, 0,
                deliver, deliver.AddDays(30), firm.RegionId, true));
        }

        private const decimal SoftwareUnitCost = 11m, GameUnitCost = 7m;
        private DateOnly platformSelectionDay;
        private WorldAnnualProduct leadingPlatform;
        private readonly Dictionary<string,List<string>> productIdsByOwner = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Product, string Region, bool Institution), decimal> salesDraws = new();
        private WorldAnnualProduct SelectProduct(string id, DateOnly on)
        {
            var firm = firms[id];
            int researchStaff = rulesVersion == LegacyRulesVersion ? projects.GetValueOrDefault(id)?.Staff ?? 0 : researchWork.GetValueOrDefault(id);
            if (firm.Staff <= researchStaff) return null;
            if (!productIdsByOwner.TryGetValue(id, out var owned)) productIdsByOwner[id] = owned = new();
            WorldAnnualProduct prior = null;
            for (int i = owned.Count - 1; i >= 0; i--)
            {
                var candidate = products[owned[i]];
                if (on >= candidate.SupportEndsOn) { owned.RemoveAt(i); continue; }
                if (prior == null || candidate.ReleasedOn > prior.ReleasedOn ||
                    candidate.ReleasedOn == prior.ReleasedOn && StringComparer.Ordinal.Compare(candidate.Id, prior.Id) < 0)
                    prior = candidate;
            }
            bool preferDesktop = rulesVersion != LegacyRulesVersion && (firm.Industry is "hardware" or "services") &&
                HasKnowledge(id, "device.Desktop", on);
            bool upgrade = preferDesktop && prior is { TechId: not "device.Desktop" };
            if (prior != null && !upgrade) return prior;
            if (!HasKnowledge(id, "hardware_design", on)) return null;
            string tech = HasKnowledge(id, "device.Desktop", on) ? "device.Desktop" : "hardware_design";
            WorldAnnualProductKind kind = WorldAnnualProductKind.Computer;
            WorldAnnualProduct platform = null;
            AnnualPlatformTarget independentPlatform = null;
            if (!preferDesktop && (firm.Industry is "games" or "software" or "services"))
            {
                bool game = firm.Industry == "games" && HasKnowledge(id, "sdk", on);
                bool software = HasKnowledge(id, "console_os", on);
                if (UsesIndependentOs(rulesVersion))
                {
                    if (game || software) independentPlatform = SelectOsPlatform(on);
                }
                else if ((game || software) && platformSelectionDay != on)
                {
                    platformSelectionDay = on;
                    leadingPlatform = products.Values.Where(item => item.Kind == WorldAnnualProductKind.Computer && item.ReleasedOn < on &&
                        on < item.SupportEndsOn && item.Stocks.Any(stock => stock.ActiveUnits + stock.InstitutionalUnits > 0))
                        .OrderByDescending(item => item.Stocks.Sum(stock => stock.ActiveUnits + stock.InstitutionalUnits))
                        .ThenBy(item => item.Id, StringComparer.Ordinal).FirstOrDefault();
                }
                if (!UsesIndependentOs(rulesVersion) && (game || software)) platform = leadingPlatform;
                if (platform != null || independentPlatform != null)
                {
                    kind = game ? WorldAnnualProductKind.Game : WorldAnnualProductKind.Software;
                    tech = game ? "sdk" : "console_os";
                }
            }

            decimal launchCost = Round(Environment(on.Year, firm.RegionId).SeedCapital * .045m);
            if (firm.Cash - firm.RestrictedCash < launchCost * 2) return prior;
            firms[id] = ChangeEarnings(firm with { Cash = firm.Cash - launchCost }, -launchCost);
            PostExternal(External("distribution", firm.RegionId), launchCost);
            int next = releaseSerials.GetValueOrDefault(id) + 1;
            releaseSerials[id] = next;
            string productId = FormattableString.Invariant($"{id}/product/{next:D3}");
            decimal cost = kind switch
            {
                WorldAnnualProductKind.Computer => HasKnowledge(id, "os.Paging", on) ? 80m : 155m,
                WorldAnnualProductKind.Software => SoftwareUnitCost,
                _ => GameUnitCost
            };
            cost = Round(cost * (.80m + Draw(on.Year, firm.RegionId, "release", productId, "quality") * .40m));
            decimal price = Round(cost * (1.38m + Draw(on.Year, firm.RegionId, "release", productId, "price") * .48m));
            string name = FormattableString.Invariant($"{firm.Name} {kind} {next}");
            var product = new WorldAnnualProduct(productId, id, kind, on, tech, cost, price, [], name,
                on.AddYears(kind == WorldAnnualProductKind.Computer ? 7 : 4), platform?.Id, 0, 0);
            if (UsesGeneratedTechnology(rulesVersion))
            {
                var fictional = UsesFictionalLanguages(rulesVersion) ? DevelopmentLanguage(firm.Id, kind, on) : null;
                string language = UsesFictionalLanguages(rulesVersion) ? fictional?.Id : HasKnowledge(firm.Id, "compiler", on)
                    ? WorldAnnualTechnologyIndex.NativeLanguages.FirstOrDefault(candidate =>
                        HasKnowledge(firm.Id, WorldTechCatalog.LanguageTechnologyId(candidate), on)) : null;
                bool nativeEngine = UsesFictionalLanguages(rulesVersion) ? SupportsAnnualNativeEngine(fictional) : language is "C" or "CPP";
                product = product with
                {
                    InstructionSetId = kind != WorldAnnualProductKind.Computer ? null : UsesIndependentOs(rulesVersion)
                        ? IndependentHardwareIsa(firm, on) : AnnualInstructionSet(firm.Id, HasKnowledge(firm.Id, "risc", on)),
                    PlatformTarget = independentPlatform,
                    // The manufacturer needs both capabilities by release. Licensed knowledge
                    // has its own dated acquisition receipt and upstream source.
                    PreinstalledOsEvidenceTechId = !UsesIndependentOs(rulesVersion) && kind == WorldAnnualProductKind.Computer && tech == "device.Desktop" &&
                        on.Year >= 1970 && HasKnowledge(firm.Id, "console_os", on) && HasKnowledge(firm.Id, "os.Hal", on) ? "console_os" : null,
                    DevelopmentLanguageId = language ?? "ASM",
                    DevelopmentEngineVersionId = kind == WorldAnnualProductKind.Game && on.Year >= 1998 &&
                        nativeEngine && HasKnowledge(id, "3d_v2", on) ? "commercial_native_1998" : null
                };
            }
            if (kind == WorldAnnualProductKind.Game)
            {
                var (genres, themes) = GameChoices.Value;
                product = product with
                {
                    Genre = genres[ClassificationIndex(productId, "genre", genres.Length)],
                    Theme = themes[ClassificationIndex(productId, "theme", themes.Length)],
                    ClassificationVersion = ClassificationVersion
                };
                budgets[firm.RegionId].GameReleases++;
                budgets[firm.RegionId].GameReleasesByQuarter[(on.Month - 1) / 3]++;
            }
            products.Add(product.Id, product);
            owned.Add(product.Id);
            return product;
        }

        // DomainSeed is stateless. The classification draws never advance any economic lane.
        private int ClassificationIndex(string productId, string field, int count) =>
            (int)(random.DomainSeed($"{ClassificationVersion}/{productId}/{field}") % (ulong)count);

        private void ProduceAndSell(string id, DateOnly on)
        {
            var product = products[id];
            var firm = firms[product.CompanyId];
            var environment = Environment(on.Year, firm.RegionId);
            decimal energy = Stress(firm.RegionId, on, "EnergySupply");
            decimal deliveryCapacity = Stress(firm.RegionId, on, "DeliverableCapacity");
            int team = firm.Staff - (projects.GetValueOrDefault(firm.Id)?.Staff ?? 0);
            bool desktop = product.Kind == WorldAnnualProductKind.Computer && product.TechId == "device.Desktop";
            decimal facility = Math.Clamp(firm.FixedAssets / (environment.SeedCapital * .22m), .10m, desktop ? 80m : 8m);
            decimal scale = product.Kind == WorldAnnualProductKind.Computer ? (desktop ? 115m : 36m) : 125m;
            decimal cashForProduction = (firm.Cash - firm.RestrictedCash) * (desktop ? .58m : .38m);
            long capacity = Whole(team * scale * facility * (1 - Math.Max(energy, deliveryCapacity) * .75m));
            var stock = Stock(id, firm.RegionId);
            long units = Math.Max(0, Math.Min(capacity - stock.OnHand, Whole(cashForProduction / product.UnitCost)));
            if (units > 0)
            {
                decimal cost = units * product.UnitCost;
                firms[firm.Id] = firm with { Cash = firm.Cash - cost, InventoryCost = firm.InventoryCost + cost };
                PostExternal(External("materials", firm.RegionId), cost);
                products[id] = product with { Produced = product.Produced + units };
                SetStock(id, firm.RegionId, stock with { OnHand = stock.OnHand + units });
            }
            var markets = Regions.Where(region => region != firm.RegionId && Route(product, firm.RegionId, region, on).Access > 0)
                .OrderByDescending(region => Draw(on.Year, region, "channels", id, "retail") * Route(product, firm.RegionId, region, on).Access)
                .ThenBy(region => region, StringComparer.Ordinal).Take(3).Prepend(firm.RegionId);
            foreach (string region in markets)
            {
                if (product.Kind != WorldAnnualProductKind.Computer || desktop) AcceptSale(product, region, on, institutional: false);
                if (product.Kind == WorldAnnualProductKind.Computer) AcceptSale(product, region, on, institutional: true);
            }
        }

        private WorldAnnualRoute Route(WorldAnnualProduct product, string source, string destination, DateOnly on) =>
            routes[(on.Year, source, destination, product.Kind)];

        private readonly record struct SaleQuote(long Units, decimal UnitPrice);

        private SaleQuote QuoteSale(WorldAnnualProduct product, string region, DateOnly on, bool institutional)
        {
            long units = QuotedUnits(product, region, on, institutional, out decimal unitPrice);
            return new(units, unitPrice);
        }

        private void AcceptSale(WorldAnnualProduct product, string region, DateOnly on, bool institutional, SaleQuote? preparedQuote = null)
        {
            var firm = firms[product.CompanyId];
            var stock = Stock(product.Id, firm.RegionId);
            long available = stock.OnHand - stock.Locked;
            if (available <= 0) return;
            var market = budgets[region];
            var quote = preparedQuote ?? QuoteSale(product, region, on, institutional);
            long quantity = Math.Min(available, quote.Units);
            if (quantity <= 0) return;

            decimal total = quantity * quote.UnitPrice;
            if (institutional) market.Institution -= total;
            else
            {
                market.Household -= total;
                if (product.Kind == WorldAnnualProductKind.Computer) market.HouseholdHardwareRemaining -= quantity;
            }
            bool import = region != firm.RegionId;
            int days = (import ? 65 : 20) + (int)(Draw(on.Year, region, "fulfillment", product.Id,
                institutional ? "institution" : "households") * 80m);
            DateOnly delivery = on.AddDays(days);
            DateOnly pay = delivery.AddDays(institutional ? 55 : 0);
            string party = institutional ? "institutions" : "households";
            string order = FormattableString.Invariant($"{product.Id}/order/{on.Year}/{region}/{party}");
            if (rulesVersion != LegacyRulesVersion) order += on.ToString("/MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            if (import)
            {
                SetStock(product.Id, firm.RegionId, stock with { OnHand = stock.OnHand - quantity });
                var transit = Stock(product.Id, region);
                SetStock(product.Id, region, transit with { InTransit = transit.InTransit + quantity });
            }
            else
            {
                SetStock(product.Id, firm.RegionId, stock with { Locked = stock.Locked + quantity });
            }
            AddContract(new(order, firm.Id, External(party, region), product.Id, region, quantity, 0, total, 0, delivery, pay,
                firm.RegionId, institutional)
            {
                PreinstalledTarget = product.Kind == WorldAnnualProductKind.Computer && UsesIndependentOs(rulesVersion)
                    ? BookDevicePreinstall(product, region, institutional, on, delivery, order) : null
            });
            if (rulesVersion != LegacyRulesVersion)
            {
                var key = (product.Id, region, institutional);
                committedIndustryOrders[key] = committedIndustryOrders.GetValueOrDefault(key) + quantity;
                if (!institutional) householdOrders[(region, product.Kind)] = householdOrders.GetValueOrDefault((region, product.Kind)) + quantity;
                if (institutional && product.Kind == WorldAnnualProductKind.Computer)
                    committedInstitutionHardware[region] = committedInstitutionHardware.GetValueOrDefault(region) + quantity;
                string industry = product.Kind == WorldAnnualProductKind.Computer ? "hardware" :
                    product.Kind == WorldAnnualProductKind.Game ? "games" : "software";
                RecordIndustrySale(region, industry, total);
            }
        }

        private long QuotedUnits(WorldAnnualProduct product, string region, DateOnly on, bool institutional, out decimal unitPrice)
        {
            var firm = firms[product.CompanyId];
            var market = budgets[region];
            var route = Route(product, firm.RegionId, region, on);
            unitPrice = Round(product.UnitPrice * route.LandedCost);
            decimal spendable = institutional ? market.Institution : market.Household;
            if (spendable >= 0 && spendable < unitPrice) return 0;
            var adoption = regionalState[region];
            decimal demand = product.Kind switch
            {
                WorldAnnualProductKind.Computer when institutional => market.Environment.Population *
                    Math.Clamp(market.Environment.InstitutionalCapacity, 1m, 400m) / 1_400_000m,
                WorldAnnualProductKind.Computer when rulesVersion != LegacyRulesVersion =>
                    HouseholdInterest(Math.Max(0, market.Environment.Population - adoption.ComputerUsers),
                        market.Environment.IncomePerConsumer, unitPrice),
                WorldAnnualProductKind.Computer => Math.Min(rulesVersion == LegacyRulesVersion ? market.HouseholdHardwareRemaining :
                    Whole(market.Environment.Population * .10m),
                    market.Environment.Population * Math.Clamp(market.Environment.IncomePerConsumer * 3m / unitPrice, .000025m, .025m) +
                    adoption.ComputerUsers * .25m),
                _ when product.PlatformTarget != null => HouseholdInterest(platformUnits.GetValueOrDefault((product.PlatformTarget, region, false)),
                    market.Environment.IncomePerConsumer, unitPrice),
                _ when rulesVersion != LegacyRulesVersion => HouseholdInterest(Stock(product.CompatibleProductId, region).ActiveUnits,
                    market.Environment.IncomePerConsumer, unitPrice),
                _ => (Stock(product.CompatibleProductId, region).ActiveUnits + Stock(product.CompatibleProductId, region).InstitutionalUnits * .5m) * .28m
            };
            if (demand == 0 && spendable >= 0) return 0;
            decimal access = route.Access * (1 - Stress(region, on, "TradeAccess") * .65m);
            var drawKey = (product.Id, region, institutional);
            if (!salesDraws.TryGetValue(drawKey, out decimal preferenceDraw))
                salesDraws.Add(drawKey, preferenceDraw = Draw(on.Year, region, "sales", product.Id,
                    institutional ? "institution" : "households"));
            decimal buyerPreference = .45m + firm.Reputation * .55m + preferenceDraw * .65m;
            long unmet = Whole(demand * access * buyerPreference);
            if (rulesVersion != LegacyRulesVersion)
                unmet = Math.Max(0, unmet - (institutional ? committedIndustryOrders.GetValueOrDefault((product.Id, region, true)) :
                    householdOrders.GetValueOrDefault((region, product.Kind))));
            if (rulesVersion != LegacyRulesVersion && institutional && product.Kind == WorldAnnualProductKind.Computer)
                unmet = Math.Min(unmet, Math.Max(0, Whole(demand) - committedInstitutionHardware.GetValueOrDefault(region)));
            long maximum = Math.Min(Whole(spendable / unitPrice), unmet);
            return rulesVersion == LegacyRulesVersion && !institutional && product.Kind == WorldAnnualProductKind.Computer
                ? Math.Min(maximum, market.HouseholdHardwareRemaining) : maximum;
        }

        private WorldAnnualStock Stock(string productId, string region)
        {
            foreach (var stock in products[productId].Stocks)
                if (stock.RegionId == region) return stock;
            return new(region, 0, 0, 0, 0, 0, 0, 0, 0);
        }

        private void SetStock(string id, string region, WorldAnnualStock value)
        {
            var product = products[id];
            int index = -1;
            for (int i = 0; i < product.Stocks.Length; i++)
                if (product.Stocks[i].RegionId == region) { index = i; break; }
            var stocks = index >= 0 ? (WorldAnnualStock[])product.Stocks.Clone() : [.. product.Stocks, value];
            if (index >= 0) stocks[index] = value;
            products[id] = product with { Stocks = stocks };
        }

        private readonly Dictionary<string, int> pendingBySeller = new(StringComparer.Ordinal);
        private void AddContract(WorldAnnualContract order)
        {
            contracts.Add(order.Id, order);
            pendingBySeller[order.SellerId] = pendingBySeller.GetValueOrDefault(order.SellerId) + 1;
            Enqueue(order.Id, order.DeliverOn, WorldAnnualEventKind.Delivery, order.SellerId);
            Enqueue(order.Id, order.PayOn, WorldAnnualEventKind.Payment, order.SellerId);
        }

        private void Enqueue(string contractId, DateOnly due, WorldAnnualEventKind kind, string entity)
        {
            var item = new WorldAnnualEvent(contractId + "/" + kind, due, kind, entity, contractId);
            events.Enqueue(item, item);
        }

        internal void Settle(DateOnly through, CancellationToken cancel)
        {
            while (events.TryPeek(out var item, out _) && item.DueOn <= through)
            {
                cancel.ThrowIfCancellationRequested();
                events.Dequeue();
                switch (item.Kind)
                {
                    case WorldAnnualEventKind.Delivery: Deliver(contracts[item.ContractId]); break;
                    case WorldAnnualEventKind.Payment: Pay(contracts[item.ContractId]); break;
                    case WorldAnnualEventKind.LoanPayment: Repay(loans[item.ContractId], item.DueOn); break;
                    default: throw new InvalidOperationException($"events/{item.Id}: unrecognized stage");
                }
            }
        }

        private void Deliver(WorldAnnualContract order)
        {
            if (order.Delivered != 0) throw new InvalidOperationException($"contracts/{order.Id}: repeated delivery");
            var firm = firms[order.SellerId];
            var market = budgets[order.RegionId];
            decimal cost;
            if (order.ProductId == null)
            {
                cost = Round(order.Total * .22m);
                if (firm.RestrictedCash < cost) throw new InvalidOperationException($"contracts/{order.Id}: missing reserved supplies");
                firm = firm with { RestrictedCash = firm.RestrictedCash - cost, Cash = firm.Cash - cost };
                PostExternal(External("service-inputs", order.RegionId), cost);
            }
            else
            {
                var product = products[order.ProductId];
                var stock = Stock(product.Id, order.RegionId);
                long count = order.Quantity;
                bool imported = order.RegionId != order.OriginRegionId;
                if ((imported ? stock.InTransit : stock.Locked) < count)
                    throw new InvalidOperationException($"contracts/{order.Id}: missing physical reserve");
                stock = stock with { OnHand = stock.OnHand - (imported ? 0 : count), Locked = stock.Locked - (imported ? 0 : count),
                    InTransit = stock.InTransit - (imported ? count : 0), SoldToDate = stock.SoldToDate + count,
                    ActiveUnits = stock.ActiveUnits + (order.Institutional ? 0 : count),
                    InstitutionalUnits = stock.InstitutionalUnits + (order.Institutional ? count : 0) };
                SetStock(product.Id, order.RegionId, stock);
                if (product.Kind == WorldAnnualProductKind.Computer && UsesIndependentOs(rulesVersion)) AddDeviceDelivery(product, order);
                products[product.Id] = products[product.Id] with
                {
                    FirstDeliveredOn = product.FirstDeliveredOn ?? order.DeliverOn,
                    FirstHouseholdDeliveryOn = order.Institutional ? product.FirstHouseholdDeliveryOn :
                        product.FirstHouseholdDeliveryOn ?? order.DeliverOn
                };
                cost = count * product.UnitCost;
                firm = firm with { InventoryCost = firm.InventoryCost - cost };
                int quarter = (order.DeliverOn.Month - 1) / 3;
                if (product.Kind == WorldAnnualProductKind.Computer)
                {
                    market.HardwareSales += count;
                    market.HardwareByQuarter[quarter] += count;
                }
                if (product.Kind == WorldAnnualProductKind.Game)
                {
                    market.GameSales += count;
                    market.GamesByQuarter[quarter] += count;
                }
            }
            if (order.Institutional) market.InstitutionSpent += order.Total;
            else market.HouseholdSpent += order.Total;
            firms[firm.Id] = ChangeEarnings(firm with { Receivables = firm.Receivables + order.Total,
                Reputation = Math.Min(1m, firm.Reputation + .015m) }, order.Total - cost);
            PostExternal(order.BuyerId, 0, order.Total);
            contracts[order.Id] = order with { Delivered = order.Quantity };
        }

        private void Pay(WorldAnnualContract order)
        {
            if (order.Delivered != order.Quantity || order.Paid != 0)
                throw new InvalidOperationException($"contracts/{order.Id}: invalid payment stage");
            var firm = firms[order.SellerId];
            decimal levy = order.ProductId == null || order.OriginRegionId == order.RegionId ? 0m :
                order.Total - order.Quantity * products[order.ProductId].UnitPrice;
            PostExternal(order.BuyerId, -order.Total, -order.Total);
            PostExternal(External("customs", order.RegionId), levy);
            firms[firm.Id] = ChangeEarnings(firm with { Cash = firm.Cash + order.Total - levy,
                Receivables = firm.Receivables - order.Total }, -levy);
            contracts.Remove(order.Id);
            if (--pendingBySeller[order.SellerId] == 0) pendingBySeller.Remove(order.SellerId);
        }

        private void Repay(WorldAnnualLoan loan, DateOnly on)
        {
            var firm = firms[loan.CompanyId];
            decimal interest = Round(loan.Principal * loan.AnnualRate);
            decimal due = loan.Principal + interest;
            decimal cash = firm.Cash - firm.RestrictedCash;
            if (cash < due && firm.Receivables > 0)
            {
                var deferred = loan with { DueOn = on.AddMonths(4) };
                loans[loan.Id] = deferred;
                Enqueue(loan.Id, deferred.DueOn, WorldAnnualEventKind.LoanPayment, firm.Id);
                return;
            }
            decimal paid = Math.Min(cash, due);
            PostExternal(loan.LenderId, paid);
            firm = ChangeEarnings(firm with { Cash = firm.Cash - paid, Debt = firm.Debt - loan.Principal }, loan.Principal - paid);
            if (paid < due && !pendingBySeller.ContainsKey(firm.Id))
            {
                firm = firm with { ExitedOn = on, Staff = 0 };
                projects.Remove(firm.Id);
            }
            firms[firm.Id] = firm;
            loans.Remove(loan.Id);
        }
    }
}
