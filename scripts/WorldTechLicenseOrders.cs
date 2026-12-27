using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record WorldTechLicenseOrder(GameManager.RivalTechnologyQuote Quote, string Work);

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string> TechnologyListings { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<WorldTechLicenseOrder> TechnologyOrders { get; set; }
}

public partial class GameManager
{
    private IEnumerable<string> PlayerLicensableTitles() => WorldTechnology.ToSave().Evidence
        .Where(e => e.CompanyId == PlayerTechCompany && !(e.Month > GameMonth) && WorldTechOpenSource.HasTitle(e) &&
            F22RetainsCourtTechnologyTitle(PlayerTechCompany, e.TechId) && WorldTechnology.IsAvailable(e.TechId))
        .Select(e => e.TechId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

    private bool SetTechnologyListing(string id, bool listed)
    {
        if (_gameOver || KernelPhase.HasValue || !HasIndustryCampaign) return false;
        if (!listed) {
            if (Industry.TechnologyListings?.Remove(id) != true) return false;
            if (Industry.TechnologyListings.Count == 0) Industry.TechnologyListings = null;
            if (Industry.TechnologyOrders is {} orders) {
                orders.RemoveAll(o => o.Quote.Seller == PlayerTechCompany && o.Quote.TechId == id);
                if (orders.Count == 0) Industry.TechnologyOrders = null;
            }
            return true;
        }
        if (Industry.TechnologyListings?.Contains(id) == true || !PlayerLicensableTitles().Contains(id)) return false;
        (Industry.TechnologyListings ??= new()).Add(id);
        return true;
    }

    private sealed record TechnologyDemand(AIStudio Buyer, string TechId, string Work, double Opportunity);

    private IEnumerable<TechnologyDemand> FundedTechnologyDemand(int monthsAhead)
    {
        foreach (var desk in Industry.Competitors.Firms) {
            if (desk.Project is not { Spent: > 0 } project || project.Due <= GameMonth + monthsAhead || RivalStudio(desk.Name) is not {} studio) continue;
            string id = project.Move switch {
                "research" => project.SignedPilotRoute ?? BoardFor(CompetitorCompanyId(desk.Name))?.PilotRoute,
                "sdk" when project.Target == "eda" => project.Target,
                _ => null
            };
            if (!string.IsNullOrEmpty(id)) yield return new(studio, id, project.EvidenceKey(), project.Budget - project.Spent);
        }
        foreach (var (studio, title, remaining) in _competitor.UpcomingReleases) {
            if (remaining <= monthsAhead || title.WorkSerial <= 0 || title.ProductionCost is not > 0) continue;
            string work = FormattableString.Invariant($"title/{title.WorkSerial}");
            // The selected genre, theme and modules are the studio's actual signed strategy.
            // Bound the bid by the game's forecast contribution after its signed royalty and paid content.
            double margin = CompetitorAI.ForecastLicenseContribution(title);
            if (margin <= 0) continue;
            if (GameInitialUnlocks.GenreResearchId(title.Genre) is {} genre) yield return new(studio, genre, work, margin);
            if (GameInitialUnlocks.ThemeResearchId(title.Theme) is {} theme) yield return new(studio, theme, work, margin);
            if ((title.ModuleMask & DesignBlueprint.GarageScrolling) != 0) yield return new(studio, GarageScrollingTech, work, margin);
        }
    }

    private void PlanTechnologyCatchUpOrders()
    {
        var needs = FundedTechnologyDemand(1).Where(n => WorldTechnology.IsAvailable(n.TechId))
            .OrderByDescending(n => n.Opportunity).ThenBy(n => TechParty(n.Buyer), StringComparer.Ordinal)
            .ThenBy(n => n.TechId, StringComparer.Ordinal).ThenBy(n => n.Work, StringComparer.Ordinal).ToArray();
        if (needs.Length == 0) return;
        var rows = WorldTechnology.ToSave().Evidence;
        var publicTech = rows.Where(e => WorldTechOpenSource.IsPublication(e) && !WorldTechnology.IsPublicationWithdrawn(e)).Select(e => e.TechId).ToHashSet(StringComparer.Ordinal);
        var titles = rows.Where(WorldTechOpenSource.HasTitle).Where(e => e.CompanyId != null)
            .Select(e => (e.TechId, e.CompanyId)).Distinct().OrderBy(e => e.CompanyId, StringComparer.Ordinal).ToLookup(e => e.TechId, e => e.CompanyId);
        var studios = _competitor.OperatingStudios.ToDictionary(TechParty, StringComparer.Ordinal);
        var signed = (Industry.TechnologyOrders ?? Enumerable.Empty<WorldTechLicenseOrder>()).Select(o => o.Quote.Buyer).ToHashSet(StringComparer.Ordinal);
        foreach (var order in Population.LicenseOrders)
            if (order.TechId != null && PopulationById(order.BuyerId) is {} buyer) signed.Add(RivalTechCompany(buyer.Name));
        foreach (var need in needs) {
            string to = TechParty(need.Buyer);
            if (signed.Contains(to) || publicTech.Contains(need.TechId)) continue;
            foreach (string from in titles[need.TechId]) {
                if (from == to || from == PlayerTechCompany && Industry.TechnologyListings?.Contains(need.TechId) != true) continue;
                var seller = studios.GetValueOrDefault(from);
                if (from != PlayerTechCompany && seller == null) continue;
                var quote = TechnologyQuotes(seller, need.Buyer).FirstOrDefault(q => q.TechId == need.TechId);
                if (quote == null || quote.Price > need.Opportunity || !CanPayTechnologyQuote(need.Buyer, seller, quote.Price)) continue;
                (Industry.TechnologyOrders ??= new()).Add(new(quote, need.Work));
                signed.Add(to);
                break;
            }
        }
    }

    private void SettleTechnologyCatchUpOrders()
    {
        if (_competitor != null && ModAPI.IsFeatureEnabled(ModAPI.Features.CompetitorSystem)) {
            var adopted = new HashSet<(string, string)>();
            foreach (var need in FundedTechnologyDemand(0).OrderByDescending(n => n.Opportunity)) {
                string recipient = TechParty(need.Buyer);
                if (adopted.Contains((recipient, need.TechId)) || need.Opportunity < OpenIntegrationCost(need.TechId)) continue;
                if (AdoptOpenTechnology(recipient, need.TechId)) adopted.Add((recipient, need.TechId));
            }
        }
        if (Industry.TechnologyOrders is not { Count: > 0 } orders || orders.All(o => o.Quote.Month >= GameMonth)) return;
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.CompetitorSystem) || _competitor == null) {
            Industry.TechnologyOrders = null;
            return;
        }
        var publicTech = WorldTechnology.ToSave().Evidence.Where(e => WorldTechOpenSource.IsPublication(e) && !WorldTechnology.IsPublicationWithdrawn(e)).Select(e => e.TechId).ToHashSet(StringComparer.Ordinal);
        var needs = FundedTechnologyDemand(0).Where(n => !publicTech.Contains(n.TechId) && n.Opportunity > 0)
            .GroupBy(n => (TechParty(n.Buyer), n.TechId, n.Work)).ToDictionary(g => g.Key, g => g.Max(n => n.Opportunity));
        var studios = _competitor.OperatingStudios.ToDictionary(TechParty, StringComparer.Ordinal);
        foreach (var order in orders) {
            var q = order.Quote;
            if (q.Month != GameMonth - 1 || (!needs.TryGetValue((q.Buyer, q.TechId, order.Work), out var opportunity) || q.Price > opportunity) ||
                !studios.TryGetValue(q.Buyer, out var buyer)) continue;
            var seller = studios.GetValueOrDefault(q.Seller);
            if (seller == null && q.Seller != PlayerTechCompany) continue;
            SettleTechnologyQuote(q with { Month = GameMonth }, seller, buyer);
        }
        orders.RemoveAll(o => o.Quote.Month < GameMonth);
        if (orders.Count == 0) Industry.TechnologyOrders = null;
    }

    private static void ValidateTechnologyOrders(IndustryCampaignData data, int month)
    {
        if (data.TechnologyListings is {} listings && (listings.Any(string.IsNullOrWhiteSpace) || listings.Count != listings.Distinct().Count()))
            throw new JsonException("Invalid technology listings");
        if (data.TechnologyOrders is not {} orders) return;
        bool Registered(string id) => id?.StartsWith("studio/", StringComparison.Ordinal) == true && data.CompanyRegister.Find(id[7..]) > 0;
        var buyers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var order in orders) {
            if (order?.Quote is not {} q || q.Month != month || string.IsNullOrWhiteSpace(q.TechId) || string.IsNullOrWhiteSpace(order.Work) ||
                !Registered(q.Buyer) || q.Seller != PlayerTechCompany && !Registered(q.Seller) || q.Seller == q.Buyer ||
                !(float.IsFinite(q.Price) && q.Price > 0) || !buyers.Add(q.Buyer)) throw new JsonException("Invalid technology purchase order");
        }
    }
}

public partial class CompetitorAI
{
    internal static double ForecastLicenseContribution(AIStudio.AIGameRelease title)
    {
        double receipts = StudioGameReceipts(title, title.ReleaseMonth - 1, title.ReleaseMonth);
        return receipts * (1 - title.RoyaltyRate) - title.ProductionCost.GetValueOrDefault();
    }
}
