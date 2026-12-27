#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal static class EcoBaseTrace
{
    private static readonly JsonSerializerOptions Json = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter() }
    };

    internal static void Record(string output, GameManager game, IndustryCampaignData world, CompetitorAI rivals,
        ulong seed, int month, bool opening, string hash, double closeMs)
    {
        if (Godot.OS.GetEnvironment("ECO_BASE_TRACE") != "1") return;
        var studios = rivals.Studios.ToDictionary(s => s.Name, StringComparer.Ordinal);
        var firms = world.Rivals.Firms.ToLookup(f => f.Name, StringComparer.Ordinal);
        var investments = world.Competitors.Firms.ToLookup(f => f.Name, StringComparer.Ordinal);
        var systems = world.OsProjects.Products.ToLookup(p => p.CompanyId, StringComparer.Ordinal);
        var research = game.ActiveRivalProductResearch().ToLookup(p => p.CompanyId, StringComparer.Ordinal);
        var recruitment = game.Recruitment;
        var pendingHires = recruitment.Pending.ToLookup(h => h.Company, StringComparer.Ordinal);
        // Revisit the observed last-seat departure in the seed 701 QA career.
        object lastSeatWitness = null;
        if (seed == 701 && month is >= 21 and <= 23) {
            const long personId = 1803;
            var applicant = recruitment.Applicants.FirstOrDefault(person => person.Id == personId);
            var incumbents = studios.Keys.Append(TalentMarket.Player).Distinct(StringComparer.Ordinal)
                .OrderBy(company => company, StringComparer.Ordinal)
                .SelectMany(company => recruitment.Roster(company).Where(person => person.Id == personId)
                    .Select(person => new { company, person }));
            var pending = recruitment.Pending.Where(h => h.Person.Id == personId);
            lastSeatWitness = new { personId, applicant, incumbents, pending };
        }
        var companies = world.Population.Active.Where(c => c.Id > 0).OrderBy(c => c.Id).Select(c => {
            studios.TryGetValue(c.Name, out var studio);
            var firm = firms[c.Name].FirstOrDefault();
            var techId = studio == null ? null : CompetitorAI.IndustryStudioId(studio);
            return new { c.Id, c.Name, techId, c.Founded, c.Asset, industry = GameManager.EcoPopulationIndustry(c.Asset), c.Tier,
                region = c.RegisteredOffice?.Region, operating = studio?.IsOperating, cash = studio?.Money,
                employees = studio?.EmployeeCount, lastQuarterProfit = studio?.LastQuarterProfit,
                c.InRestructuring, c.TierHistory, c.ProfitableServiceQuarters, c.Funding,
                paidIn = c.CashBook?.Vouchers.FirstOrDefault(v => v.Kind == StudioCashKind.PaidIn),
                foundingVouchers = c.StartupGame != null && month >= c.Founded && month - c.Founded <= 2
                    ? c.CashBook?.Vouchers.Where(v => v.Month == month).ToArray() : null,
                peripheral = studio != null && game.EcoPeripheral(studio),
                researchFunding = studio?.IsOperating != true ? null : new {
                    freeCash = game.EcoResearchFreeCash(studio), threshold = game.EcoResearchThreshold(studio) },
                pendingHires = pendingHires[c.Name].OrderBy(h => h.Person.Id).Select(h => new {
                    h.Person.Id, h.Person.Domain, h.SignedMonth, h.StartMonth, h.ProjectReserve, h.SigningBonus }),
                roster = recruitment.Roster(c.Name).Where(h => h.Contract != null).OrderBy(h => h.Id)
                    .Select(h => new { h.Id, h.Domain, h.Contract }),
                investment = investments[c.Name].FirstOrDefault()?.Project,
                models = firm?.Manufacturing?.Models.OrderBy(x => x.Id).Select(m => new { m.Id, m.LaunchMonth,
                    m.Inventory, firstSale = m.FirstSale?.Month, monthUnits = m.LastSale?.Month == month ? m.LastSale.Units : 0 }),
                shipments = firm?.ShippedModels.OrderBy(x => x.Key).Select(x => new { modelQuarter = x.Key,
                    x.Value.FirstShipment, x.Value.TotalShipped, x.Value.Players }),
                systems = systems[techId].OrderBy(x => x.Id, StringComparer.Ordinal).Select(x => new { x.Id,
                    installs = x.InstallsByHardware.Values.Sum() }),
                research = research[techId].OrderBy(x => x.Id, StringComparer.Ordinal).Select(x => new {
                    x.Id, x.Kind, x.DirectionId, x.StartedMonth, x.RequiredPersonMonths, x.CompletedPersonMonths }),
                divisions = c.Divisions.OrderBy(x => x.Kind).Select(x => new { x.Kind, x.Staff }),
                accounts = c.GroupAccounts?.Where(x => x.Month == month),
                decision = !opening && c.GroupDecision?.Month == month ? c.GroupDecision : null };
        });
        var exits = world.Population.Archive.Where(c => !opening && c.Closed == month).OrderBy(c => c.Id)
            .Select(c => new { c.Id, c.Founded, c.Closed, c.Asset, industry = GameManager.EcoPopulationIndustry(c.Asset),
                c.Tier, c.UnpaidDebt, c.TierHistory, region = c.RegisteredOffice?.Region });
        var regions = world.ConsumerClose is {} closed && closed.Month == month && !opening
            ? closed.Regions.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => {
                var r = x.Value;
                var wallet = world.HouseholdBook?.Regions.GetValueOrDefault(x.Key);
                return new { region = x.Key, r.Parts, r.SupplyPull, r.Opportunities, r.Potential, denials = wallet?.Denials(),
                    wallet?.BaseOpening, wallet?.RequestedOpening, wallet?.PopulationLimitedOpening, wallet?.FundedOpening };
            }) : null;
        var window = world.CapitalWindow;
        var capital = window == null || opening ? null : new { window.Year, window.Close, window.Limits,
            spent = world.F22EquityPoolSpent,
            remaining = window.Limits.Select((cap, i) => Math.Max(0, cap - world.F22EquityPoolSpent[i])),
            draws = window.Draws.Where(d => d.Month == month) };
        var orders = world.EcoOrderFlows.Where(x => !opening && x.Month == month).GroupBy(x => x.Kind)
            .OrderBy(g => g.Key).Select(g => new { industry = g.Key, receipts = g.Sum(x => x.Receipts),
                delivered = g.Sum(x => x.Delivered), refunded = g.Sum(x => x.Refunded), gap = g.Sum(x => x.Gap) });
        var productOrders = world.EcoProductOrders.Where(x => !opening && (x.Order.Signed == month ||
                x.Order.Received == month || x.Order.Cancelled == month)).OrderBy(x => x.Work)
            .Select(x => new { x.Work, x.Kind, x.Order.Signed, x.Order.Received, x.Order.Cancelled, x.Order.Fee,
                buyer = world.Population.Active.FirstOrDefault(c => c.Name == x.Buyer)?.Id,
                seller = world.Population.Active.FirstOrDefault(c => c.Name == x.Order.F17Vendor)?.Id });
        var vendors = world.EcoVendorReceipts.OrderBy(x => x.Key, StringComparer.Ordinal)
            .SelectMany(x => x.Value.Where(r => !opening && r.Month == month).Select(r => new {
                company = world.Population.Active.FirstOrDefault(c => c.Name == x.Key)?.Id, r.Revenue, r.Delivered }));
        var gameSales = opening ? null : game.GetNode<GameDevManager>("GameDevManager").EcoSalesTrace(month);
        var tech = opening ? null : game.EcoTechTrace(month);
        var orderDiagnostics = opening ? null : game.EcoOrderDiagnostics(month);
        var deviceRegions = world.Empire.Markets.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => {
            var market = x.Value;
            var book = !opening && market.Books.LastOrDefault()?.Month == month ? market.Books.Last() : null;
            return new { region = x.Key, market.Installed, market.ReplacementDemand,
                deviceCloseObserved = book != null, sales = book?.Sales, replacements = book?.Replacements,
                choiceFrame = !opening && world.ConsumerChoice?.LastMonth == month && world.ConsumerChoice.Regions.ContainsKey(x.Key),
                hardwareRemainingCents = opening ? null : world.HouseholdBook?.Regions.GetValueOrDefault(x.Key)?.Available(HouseholdUse.Hardware) };
        });
        // Preserve the settled cohort vectors used by the next consumer market frame.
        var consumerState = world.ConsumerChoice;
        var consumerDemand = Godot.OS.GetEnvironment("GDT_QA_ECO_SALES_REGIONS") == "1" && consumerState != null
            ? consumerState.Regions.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new {
                region = x.Key, frameMonth = consumerState.LastMonth, x.Value.Population, x.Value.Opening,
                x.Value.Returning, x.Value.Used, x.Value.Waiting, x.Value.CheckoutWaiting }).ToArray()
            : null;
        using var writer = new StreamWriter(Path.Combine(output, "eco.jsonl"), append: !opening);
        writer.WriteLine(JsonSerializer.Serialize(new { schema = 1, opening, seed, month, lastMonth = world.LastMonth,
            hash, closeMs, companies, exits, regions, capital, orders, productOrders, vendors, gameSales, tech, orderDiagnostics,
            deviceRegions, consumerDemand, lastSeatWitness }, Json));
    }
}
#endif
