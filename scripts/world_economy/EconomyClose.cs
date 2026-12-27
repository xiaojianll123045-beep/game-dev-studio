using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace WorldEconomy;

internal static class EconomyClose
{
    internal static decimal Unit(decimal value) => Math.Clamp(value, 0m, 1m);
    internal static decimal? Ratio(decimal numerator, decimal denominator) => denominator > 0 ? numerator / denominator : null;
    private static decimal? Change(decimal value, decimal? previous) => previous > 0 ? value / previous.Value - 1 : null;
    private static decimal Round(decimal x) => decimal.Round(x, 8, MidpointRounding.ToEven);
    private static void Require(bool ok, string reason) { if (!ok) throw new ArgumentException(reason); }

    internal static MonthClose Close(Rules rules, World prior, int month, IEnumerable<Envelope> coverage,
        IEnumerable<Voucher> receipts, IReadOnlyCollection<ExternalEvent> registry) =>
        Close(rules, prior, month, coverage, receipts, registry, null);

    internal static MonthClose Close(Rules rules, World prior, int month, IEnumerable<Envelope> coverage,
        IEnumerable<Voucher> receipts, IReadOnlyCollection<ExternalEvent> registry, Dictionary<Area, int[]> observationStreaks)
    {
        Require(month > 0 && month == checked(prior.Closed + 1), "Expected next close");
        var areas = coverage.ToDictionary(x => x.Area);
        Require(areas.Count == prior.Regions.Length && areas.Values.All(x => x.Complete && x.EventExposure != null && x.EventExposure.All(a => !string.IsNullOrWhiteSpace(a.Key) && a.Value is >= 0 and <= 1)), "Missing coverage or exposure");
        Require(prior.Regions.Select(r => r.Area).Distinct().Count() == prior.Regions.Length && prior.Regions.Length > 0 &&
            prior.Regions.All(r => Enum.IsDefined(r.Area) && areas.ContainsKey(r.Area)), "Invalid region set");
        var unique = new Dictionary<VoucherId, Voucher>();
        foreach (var row in receipts) {
            var key = row.Id;
            Require(key.Close == month && key.Line >= 0 && !string.IsNullOrWhiteSpace(key.Actor) && !string.IsNullOrWhiteSpace(key.Business) &&
                !string.IsNullOrWhiteSpace(key.Document) && areas.ContainsKey(row.Area), "Invalid voucher identity");
            if (unique.TryGetValue(key, out var first)) Require(first == row, "Conflicting voucher");
            else { Validate(row.Entry); unique.Add(key, row); }
        }
        var applied = unique.Values.OrderBy(r => r.Id.Actor, StringComparer.Ordinal).ThenBy(r => r.Id.Business, StringComparer.Ordinal)
            .ThenBy(r => r.Id.Document, StringComparer.Ordinal).ThenBy(r => r.Id.Line).ToImmutableArray();
        var byArea = applied.ToLookup(v => v.Area, v => v.Entry);
        int serviceYear = prior.OriginYear + (month - 1) / 12, serviceMonth = (month - 1) % 12 + 1;
        Require(registry.All(e => !string.IsNullOrWhiteSpace(e.Id) && Enum.IsDefined(e.Origin) && Enum.IsDefined(e.Channel) && e.Impulse is >= 0 and <= 1 && e.DurationMonths >= 1) &&
            registry.Select(e => e.Id).Distinct(StringComparer.Ordinal).Count() == registry.Count, "Invalid external definition");
        var seen = prior.AppliedExternalIds.ToHashSet(StringComparer.Ordinal);
        Require(seen.Count == prior.AppliedExternalIds.Length, "Duplicate historical receipt in snapshot");
        var events = registry.Where(e => !seen.Contains(e.Id) && e.Effective.Year == serviceYear && e.Effective.Month == serviceMonth)
            .OrderBy(e => e.Id, StringComparer.Ordinal).ToImmutableArray();
        seen.UnionWith(events.Select(e => e.Id));
        var active = registry.Where(e => seen.Contains(e.Id) && e.RemainingImpulse(serviceYear, serviceMonth) > 0).ToArray();
        var regions = ImmutableArray.CreateBuilder<RegionalClose>();
        var incidents = ImmutableArray.CreateBuilder<EconomyIncident>();
        foreach (var r in prior.Regions.OrderBy(x => x.Area)) {
            Require(active.All(e => areas[r.Area].EventExposure.ContainsKey(e.Id)), "Missing exposure to historical origin");
            var external = Enum.GetValues<Transmission>().Select(channel => Unit(active.Where(e => e.Channel == channel)
                .Sum(e => e.RemainingImpulse(serviceYear, serviceMonth) * areas[r.Area].EventExposure[e.Id]))).ToImmutableArray();
            var local = byArea[r.Area];
            int[] streaks = null;
            if (observationStreaks != null && !observationStreaks.TryGetValue(r.Area, out streaks))
                observationStreaks[r.Area] = streaks = new int[Enum.GetValues<Imbalance>().Length + 1];
            var regional = CloseRegion(rules, r, local, month, prior.OriginYear, prior.Seed, external, streaks);
            decimal pressure = EconomyIncidents.ImportPressure(rules, r.ImportPressure, local, regional);
            regional = regional with { Next = regional.Next with { ImportPressure = pressure } };
            regions.Add(regional);
            bool hasImports = regional.Trade.Any(t => t.Cleared > 0 && t.Product is Product.Chips or Product.Devices);
            bool recurringImports = hasImports && (streaks == null ? r.ImportPressure > 0 : streaks[^1] > 0);
            if (streaks != null) streaks[^1] = hasImports ? 1 : 0;
            incidents.AddRange(EconomyIncidents.Advance(rules, prior, month, r.Area, regional, recurringImports));
        }
        var closed = regions.ToImmutable();
        return new(prior with { Closed = month, Regions = closed.Select(x => x.Next).ToImmutableArray(),
            AppliedExternalIds = seen.Order(StringComparer.Ordinal).ToImmutableArray(), Incidents = incidents.ToImmutable() }, closed,
            events.Select(e => e.Id).ToImmutableArray(), applied, events);
    }

    private static void Validate(Entry entry)
    {
        bool valid = entry switch {
            Goods g => Enum.IsDefined(g.Product) && g.Capacity >= g.Made && g.Made >= 0 && g.Arrived >= 0 && g.Scrapped >= 0 && g.BoundaryIn >= 0 && g.BoundaryOut >= 0 &&
                (g.ArrivalUnitMonths == null || g.Arrived > 0 && g.ArrivalUnitMonths >= 0),
            FabActivity f => FabClose.Valid(f.Capacity, f.Made, f.LeasedOut),
            ContractFoundryStart batch => batch.Valid,
            Sale s => Enum.IsDefined(s.Product) && s.Orders >= s.Units && s.Units >= 0 && s.Gross >= 0 &&
                s.TicketPrice is not < 0 && (s.Units > 0 || s.Gross == 0),
            Credit c => c.Drawn >= 0 && c.Repaid >= 0 && c.WrittenOff >= 0 && c.Due >= 0 && c.Accelerated >= 0 &&
                c.Prepaid >= 0 && c.Prepaid <= c.Repaid && c.Converted >= 0 && (c.ContractBasis ||
                c.Due >= c.WrittenOff && c.Prepaid == 0 && c.Accelerated == 0 && c.Converted == 0),
            BilledPrincipal b => b.Outstanding >= 0,
            FactorBill b => Enum.IsDefined(b.Factor) && b.Quantity > 0 && b.Gross >= 0,
            ImportClearance t => Enum.IsDefined(t.Origin) && Enum.IsDefined(t.Product) && !string.IsNullOrWhiteSpace(t.Currency) &&
                t.Requested >= t.Cleared && t.Cleared >= 0 && t.ForeignInvoice >= 0 && t.CustomsValue >= 0 && t.Duty >= 0 && t.Freight >= 0 &&
                (t.Cleared > 0 || t.BuyerPaid == 0 && t.ForeignInvoice == 0) && (t.ForeignInvoice == 0) == (t.CustomsValue == 0) && t.BuyerPaid == t.CustomsValue + t.Duty + t.Freight,
            Activity a => a.Hires >= 0 && a.Layoffs >= 0 && a.Opened >= 0 && a.Exited >= 0 && (a.ClosedFirms==null || a.ClosedFirms>=0 && a.ClosedFirms<=a.Exited) && a.BuiltArea >= 0 && a.RemovedArea >= 0 && a.LetArea >= 0 && a.ReturnedArea >= 0,
            WideCompanyAccounts a => double.IsFinite(a.Opening) && double.IsFinite(a.Closing) && double.IsFinite(a.Profit) &&
                double.IsFinite(a.Interest) && double.IsFinite(a.Receipts) && a.Receipts >= 0 && double.IsFinite(a.Payments) && a.Payments >= 0 &&
                double.IsFinite(a.Debt) && a.Debt >= 0 && double.IsFinite(a.Capex) && a.Capex >= 0 && !string.IsNullOrEmpty(a.ExactClosing),
            CompanyAccounts a => a.Receipts >= 0 && a.Payments >= 0 && a.Debt >= 0 && a.Capex >= 0,
            _ => false
        };
        Require(valid, "Invalid realized flow");
    }

    private static SectorClose Market(Rules rules, Sector s, IEnumerable<Goods> supply, IEnumerable<Sale> sales)
    {
        Require(Enum.IsDefined(s.Product) && s.Stock >= 0 && (s.Stocked || s.Stock == 0) && s.BasePrice > 0 && s.Quote > 0, "Invalid opening market");
        long capacity = supply.Sum(x => x.Capacity), made = supply.Sum(x => x.Made), arrived = supply.Sum(x => x.Arrived), scrap = supply.Sum(x => x.Scrapped);
        long orders = sales.Sum(x => x.Orders), sold = sales.Sum(x => x.Units);
        decimal gross = sales.Sum(x => x.Gross);
        long inbound=supply.Sum(g=>g.BoundaryIn), outbound=supply.Sum(g=>g.BoundaryOut);
        long deliverable = checked(s.Stock + made + arrived + inbound - scrap - outbound);
        Require(deliverable >= sold && (s.Stocked || (arrived == 0 && scrap == 0 && inbound==0 && outbound==0)), "Unbacked fulfillment or invalid service stock");
        long stock = s.Stocked ? deliverable - sold : 0;
        // Unused service slots expire. Normalize by max(demand, supply) so shortage and surplus stay bounded.
        decimal gap = (orders - (decimal)deliverable) / Math.Max(1L, Math.Max(orders, deliverable));
        decimal factor = Math.Clamp(rules.PriceSpeed * gap, -rules.MaxPriceMove, rules.MaxPriceMove);
        decimal quote = Math.Clamp(Round(s.Quote * (1 + factor)), s.BasePrice * rules.QuoteFloor, s.BasePrice * rules.QuoteCeiling);
        decimal? lead = arrived > 0 && supply.Where(g => g.Arrived > 0).All(g => g.ArrivalUnitMonths.HasValue)
            ? supply.Sum(g => g.ArrivalUnitMonths.GetValueOrDefault()) / arrived : null;
        return new(s with { Quote = quote, Stock = stock }, s.Stock, capacity, made, arrived, scrap, orders, sold, gross, s.Quote,
            Ratio(gross, sold), Ratio(made, capacity), orders - sold, Ratio(orders - sold, capacity), lead, quote / s.Quote - 1, inbound, outbound);
    }

    private static RegionalClose CloseRegion(Rules rules, Region r, IEnumerable<Entry> entries, int month, int openingYear, ulong seed, ImmutableArray<decimal> external, int[] streaks)
    {
        var goods = entries.OfType<Goods>().ToLookup(x => x.Product);
        var sales = entries.OfType<Sale>().ToLookup(x => x.Product);
        var products = r.Sectors.Select(x => x.Product).ToHashSet();
        Require(products.Count == r.Sectors.Length && products.Count > 0 && goods.All(g => products.Contains(g.Key)) && sales.All(g => products.Contains(g.Key)), "Missing product opening");
        Require(r.Debt >= 0 && r.Occupied >= 0 && r.Occupied <= r.FloorArea && r.Employed >= 0 && r.Employed <= r.Workforce && r.Firms >= 0 &&
            r.PriorCreditExpansion is >= 0 and <= 1 && r.Confidence is >= 0 and <= 1 && r.RentIndex > 0, "Invalid regional opening");
        var markets = r.Sectors.OrderBy(x => x.Product).Select(s => Market(rules, s, goods[s.Product], sales[s.Product])).ToImmutableArray();
        var fabs = entries.OfType<FabActivity>().ToArray();
        var fab = fabs.Length == 0 ? null : new FabClose(fabs.Sum(f => f.Capacity), fabs.Sum(f => f.Made), fabs.Sum(f => f.LeasedOut));
        var activity = entries.OfType<Activity>().ToArray();
        var credit = entries.OfType<Credit>().ToArray();
        long employed = checked(r.Employed + activity.Sum(a => (long)a.Hires) - activity.Sum(a => (long)a.Layoffs));
        long exits = activity.Sum(a => (long)a.Exited);
        long closures=activity.Sum(a=>(long)(a.ClosedFirms??a.Exited));
        long firms = checked(r.Firms + activity.Sum(a => (long)a.Opened) - exits);
        decimal floor = r.FloorArea + activity.Sum(a => a.BuiltArea - a.RemovedArea);
        decimal occupied = r.Occupied + activity.Sum(a => a.LetArea - a.ReturnedArea);
        decimal drawn = credit.Sum(c => c.Drawn), repaid = credit.Sum(c => c.Repaid), writtenOff = credit.Sum(c => c.WrittenOff), due = credit.Sum(c => c.Due);
        decimal fundedPrincipal = r.Debt + drawn;
        decimal converted = credit.Sum(c => c.Converted);
        decimal debt = fundedPrincipal - repaid - writtenOff - converted;
        var billed = entries.OfType<BilledPrincipal>().SingleOrDefault();
        var modern = credit.Where(c => c.ContractBasis).ToArray();
        Require(billed != null || modern.Length == 0, "Missing billed principal balance");
        // Principal due during service either remains billed at close or was retired while due.
        // A legacy payment cannot distinguish an installment from a voluntary prepayment.
        var detail = billed == null ? null : new CreditBreakdown(modern.Sum(c => c.Due), modern.Sum(c => c.Accelerated),
            modern.Sum(c => c.Prepaid), converted, billed.Outstanding, modern.Length == credit.Length
                ? billed.Outstanding + modern.Sum(c => c.Repaid - c.Prepaid + c.WrittenOff + c.Converted) : null,
            credit.Where(c => !c.ContractBasis).Sum(c => c.Due));
        // Borrower balances and principal postings can differ by a fraction of a cent.
        // Compare both excesses at currency precision and preserve the posted voucher amounts.
        decimal excessPrincipal = Math.Max(-debt, (detail == null ? due : detail.ScheduledDue + detail.Accelerated) - fundedPrincipal);
        bool principalCovered = excessPrincipal <= 0 || (fundedPrincipal > 0 &&
            decimal.Round(excessPrincipal, 2, MidpointRounding.AwayFromZero) == 0);
        long workforce = r.Jobseekers is int available ? checked(employed + available) : r.Workforce;
        Require(principalCovered && employed >= 0 && employed <= workforce && exits <= r.Firms && firms >= 0 && occupied >= 0 && occupied <= floor, "Inconsistent regional stocks");
        debt = Math.Max(0, debt);
        decimal? vacancy = Ratio(floor - occupied, floor), unemployment = Ratio(workforce - employed, workforce);
        decimal? defaults = detail == null ? Ratio(writtenOff, due) : detail.DefaultExposure is decimal exposure ? Ratio(writtenOff, exposure) : null;
        decimal output = activity.Sum(a => a.ConstantPriceValueAdded), nominal = activity.Sum(a => a.NominalValueAdded);
        var final = markets.Where(m => m.Next.FinalConsumption).Select(m => {
            var consumerSales = sales[m.Next.Product].Where(s => s.CountsAsFinalConsumption);
            return (m.Next.BasePrice, Orders: consumerSales.Sum(s => s.Orders), Units: consumerSales.Sum(s => s.Units), Gross: consumerSales.Sum(s => s.Gross));
        }).ToArray();
        decimal consumption = final.Sum(m => m.Units * m.BasePrice), spending = final.Sum(m => m.Gross);
        var prices = RegionalEconometrics.ClosePrices(month, r.RetailBasket,
            markets.Where(m => m.Next.FinalConsumption).SelectMany(m => sales[m.Next.Product]).Where(s => s.CountsAsFinalConsumption));
        decimal? inflation = prices.Inflation;
        decimal? openingUnemployment = r.OpeningUnemployment ?? unemployment;
        decimal priceLevel = prices.Basket?.Index ?? 1;
        decimal nominalWage = RegionalWageIndex.Advance(r with { Workforce = workforce }, employed,
            activity.Sum(a => (long)a.Hires), openingUnemployment ?? rules.UnemploymentTarget, priceLevel);
        decimal nominalIncome = RegionalEconometrics.NominalIncome(nominalWage, unemployment, openingUnemployment);
        decimal realIncome = RegionalEconometrics.RealIncome(nominalIncome, priceLevel);
        decimal? growth = Change(output, r.RealOutput);
        decimal? excess = markets.Where(m => m.Next.Stocked && m.Orders > 0 && m.Utilization.HasValue).Select(m => (decimal?)Math.Min(
            Unit(m.Next.Stock / (decimal)Math.Max(1L, m.Orders) - rules.StockCoverTarget),
            Math.Min(Unit((1 - m.Utilization.Value) / (1 - rules.SlackTarget)),
                Unit(Math.Max(-m.PriceChange, 1 - m.Next.Quote / m.Next.BasePrice) / rules.PriceFallScale)))).Max();
        decimal? leverage = Ratio(r.Debt, r.NominalOutput.GetValueOrDefault());
        decimal? creditSignal = defaults.HasValue && leverage.HasValue ? Math.Min(r.PriorCreditExpansion, Math.Min(Unit(leverage.Value / rules.LeverageScale), Unit(defaults.Value / rules.DefaultScale))) : null;
        decimal expansion = Unit((drawn - repaid) / Math.Max(1m, r.Debt) / rules.CreditGrowthScale);
        decimal nextExpansion = Round(r.PriorCreditExpansion + rules.MemoryWeight * (expansion - r.PriorCreditExpansion));
        decimal? demandContraction = null;
        if (growth.HasValue && r.RealConsumption is > 0) {
            // Last month's purchases are a lower bound on its qualified demand. Count only the
            // loss that remains even if every current consumer order had been filled at base prices.
            decimal purchases = r.RealConsumption.Value;
            decimal orders = final.Sum(m => m.BasePrice * m.Orders);
            decimal demandLoss = Math.Max(0, purchases - orders) / purchases;
            demandContraction = Math.Min(Unit(-growth.Value), demandLoss);
        } else if (r.RealOutput.HasValue && r.RealConsumption.HasValue &&
            ((r.RealOutput == 0 && output >= 0) || (r.RealConsumption == 0 && consumption >= 0))) {
            demandContraction = 0;
        }
        decimal? recession = demandContraction.HasValue ? Unit(demandContraction.Value / rules.ContractionScale) : null;
        decimal?[] signals = [excess, creditSignal, vacancy.HasValue ? Unit((vacancy.Value - rules.VacancyTarget) / rules.VacancyScale) : null,
            recession, r.Firms > 1 ? Unit(closures / (decimal)r.Firms / rules.ExitScale) : null];
        Require(r.Pressures.Length == signals.Length && r.Pressures.Select(p => p.Kind).Distinct().Count() == signals.Length && r.Pressures.All(p => Enum.IsDefined(p.Kind) && p.Memory is >= 0 and <= 1 && p.Peak is >= 0 and <= 1 && (p.Began == null || p.Began > 0 && p.Began < month)), "Invalid opening crisis history");
        var crises = r.Pressures.OrderBy(p => p.Kind).Select(p => {
            int index = (int)p.Kind;
            var signal = signals[index];
            bool observed = signal.HasValue && (p.Kind != Imbalance.Recession || r.RealConsumption is > 0);
            if (streaks != null) streaks[index] = observed ? Math.Min(3, streaks[index] + 1) : 0;
            return Accumulate(rules, month, p, signal, streaks == null ? month >= 3 : streaks[index] >= 3);
        }).ToImmutableArray();
        decimal tightness = Unit(crises[(int)Imbalance.CreditDefaults].Next.Memory + external[(int)Transmission.Credit]);
        // Confidence already has its own adjustment speed. Its demand input is the observed
        // fractional loss; saturation of the crisis indicator does not imply a 100% demand loss.
        // Employment already contributes to household income. Confidence carries the remaining credit and demand signal.
        decimal target = Unit(1 - tightness - demandContraction.GetValueOrDefault());
        if (rules.Incidents is {} policy && crises[(int)Imbalance.Recession].Next.Began.HasValue)
            target = Unit(target - policy.RecessionDemandLoss);
        decimal confidence = Round(r.Confidence + rules.ConfidenceSpeed * (target - r.Confidence));
        decimal rent = vacancy.HasValue ? Math.Clamp(Round(r.RentIndex * (1 + rules.RentSpeed * (rules.VacancyTarget - vacancy.Value))), rules.QuoteFloor, rules.QuoteCeiling) : r.RentIndex;
        var monetary = rules.Monetary?.Step(r.Area, openingYear, rules.BaseAnnualRate, r.MonetaryPolicyRate, r.ExpectedInflation, inflation);
        var next = r with { Workforce = workforce, MonetaryPolicyRate = monetary?.Policy, ExpectedInflation = monetary?.ExpectedInflation, Sectors = markets.Select(m => m.Next).ToImmutableArray(), Employed = employed, Firms = firms, Debt = debt, FloorArea = floor,
            WageMultiplier = nominalWage, NominalIncomeMultiplier = nominalIncome, RealIncomeMultiplier = realIncome,
            OpeningUnemployment = openingUnemployment,
            EnergyPriceMultiplier = 1 + external[(int)Transmission.EnergySupply],
            OnsiteDemandMultiplier = 1 - external[(int)Transmission.OnsiteDemand],
            Occupied = occupied, RentIndex = rent, Confidence = confidence, PriorCreditExpansion = nextExpansion, NominalOutput = nominal, RealOutput = output, RealConsumption = consumption, Basket = prices.Basket?.Index,
            RetailBasket = prices.Basket, B12BasketAnchor = null,
            Pressures = crises.Select(c => c.Next).ToImmutableArray() };
        // A keyed local stream makes observation reads idempotent and independent of the business streams.
        var lane = new IndustryReplayState { Seed = seed }.Get(FormattableString.Invariant($"economy/observation/{r.Area}/{month}"));
        decimal leading = Unit(confidence + rules.ObservationNoise * (2 * (decimal)lane.NextDouble() - 1));
        var bills = entries.OfType<FactorBill>().ToLookup(b => b.Factor);
        var factors = Enum.GetValues<Factor>().Select(f => {
            decimal quantity = bills[f].Sum(b => b.Quantity), gross = bills[f].Sum(b => b.Gross);
            return new FactorPrice(f, quantity, gross, Ratio(gross, quantity));
        }).ToImmutableArray();
        var imports = entries.OfType<ImportClearance>().GroupBy(t => (t.Origin, t.Product, t.Currency))
            .OrderBy(g => g.Key.Origin).ThenBy(g => g.Key.Product).ThenBy(g => g.Key.Currency, StringComparer.Ordinal);
        var trade = imports.Select(g => {
            Require(g.Key.Origin != r.Area, "Domestic flow in import account");
            decimal basis = g.Sum(t => t.CustomsValue);
            long requested = g.Sum(t => t.Requested), cleared = g.Sum(t => t.Cleared);
            return new TradeClose(g.Key.Origin, g.Key.Product, g.Key.Currency, requested, cleared, Ratio(basis, g.Sum(t => t.ForeignInvoice)),
                Ratio(g.Sum(t => t.Duty), basis), Ratio(requested - cleared, requested), g.Sum(t => t.BuyerPaid));
        }).ToImmutableArray();
        return new(next, markets, crises, drawn, repaid, writtenOff, due, defaults, vacancy, unemployment, nominal, growth, spending,
            consumption, inflation, 1 - tightness, (monetary?.Policy ?? rules.BaseAnnualRate) + rules.CreditSpread * tightness, external[(int)Transmission.Credit], Round(leading), factors, trade, external) { BilledEnergyMultiplier = r.EnergyPriceMultiplier, Fab = fab, CreditBook = detail, MatchedRetailItems = prices.Matches };
    }

    private static CrisisClose Accumulate(Rules rules, int month, Pressure prior, decimal? signal, bool canEnter)
    {
        if (!signal.HasValue) return new(prior, null, "unobserved", prior.Began, prior.Peak);
        decimal memory = Round(prior.Memory + rules.MemoryWeight * (signal.Value - prior.Memory));
        bool enter = canEnter && !prior.Began.HasValue && memory >= rules.Enter, leave = prior.Began.HasValue && memory <= rules.Leave;
        int? start = prior.Began ?? (enter ? month : null);
        decimal peak = start.HasValue ? Math.Max(prior.Peak, memory) : 0;
        return new(new(prior.Kind, memory, leave ? null : start, leave ? 0 : peak), signal,
            enter ? "enter" : leave ? "leave" : start.HasValue ? "active" : "quiet", start, peak);
    }
}
