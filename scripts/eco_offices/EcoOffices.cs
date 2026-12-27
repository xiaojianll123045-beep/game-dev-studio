using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using WorldEconomy;

internal sealed record EcoOfficeQuote(string Area, string Region, int Seats, int Staff, int Remote,
    decimal Setup, decimal Monthly, double WageIndex, double Collaboration, bool Open, bool CanOpen,
    string Reason, string RentSource, int Pending, int Month, string WageSource);
internal sealed record EcoLease(int Seats, decimal Monthly, int Opened);
internal sealed record EcoPosting(string Area, bool Remote);
internal sealed class EcoOfficeBook
{
    public Dictionary<string,EcoLease> Offices { get; set; } = new();
    public Dictionary<long,EcoPosting> Offers { get; set; } = new();
    public Dictionary<int,EcoPosting> Staff { get; set; } = new();
    public int Closed { get; set; } = -1;
}

public partial class IndustryCampaignData
{
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal EcoOfficeBook OfficeNetwork { get; set; }
}

public partial class GameManager
{
    private static readonly Lazy<string[]> EcoOfficeAreas = new(() => EconomicRegionCatalog.ActiveIds
        .Select(region => region == "SAS" ? "IND" : region).ToArray());
    private static string[] OfficeAreas => EcoOfficeAreas.Value;
    private static string OfficeRegion(string area) => area == "IND" ? EconomicRegionCatalog.ForEconomy(area) : area;
    private const int OfficeMetresPerSeat = 10;

    private static void ValidateEcoOffices(IndustryCampaignData data, int month)
    {
        if (data.OfficeNetwork is not {} book) return;
        bool Invalid(EcoPosting p) => p == null || !OfficeAreas.Contains(p.Area) ||
            !p.Remote && !book.Offices.ContainsKey(p.Area);
        if (book.Closed < -1 || book.Closed > month || book.Offices == null || book.Offers == null || book.Staff == null ||
            book.Offers.Any(p => p.Key <= 0 || Invalid(p.Value)) || book.Staff.Any(p => p.Key <= 0 || Invalid(p.Value)) ||
            book.Offices.Any(p => !OfficeAreas.Contains(p.Key) || p.Value is not {} lease ||
                lease.Opened < 0 || lease.Opened > month || lease.Monthly <= 0 || lease.Monthly > int.MaxValue ||
                lease.Seats is < 1 or > 500 || book.Staff.Values.Concat(book.Offers.Values)
                    .Count(x => !x.Remote && x.Area == p.Key) > lease.Seats))
            throw new JsonException("Invalid overseas office register");
    }

    internal EcoOfficeQuote[] EcoOfficeOptions(int seats = 8)
    {
        if (!HasIndustryCampaign || seats is < 1 or > 500) return Array.Empty<EcoOfficeQuote>();
        var book = Industry.OfficeNetwork;
        return OfficeAreas.Select(area => {
            string region = OfficeRegion(area);
            var lease = book?.Offices.GetValueOrDefault(area);
            int size = lease?.Seats ?? seats;
            // No comparable national office-rent series in the opening atlas. Use observed
            // local leases net of site premiums, falling back to the campus regional model.
            double siteIndex = OpeningRegionalRules.Regions.First(r => r.Id == region).Labor *
                (double)(EconomicRegion(region)?.Next.RentIndex ?? 1);
            double land = 0, rate = CR.LeasePerArea * siteIndex;
            ReadConstructionMarket(region, ref land, ref rate);
            decimal monthly = lease?.Monthly ?? Math.Max(1m, decimal.Ceiling((decimal)rate * size * OfficeMetresPerSeat));
            decimal setup = lease != null ? 0m : Math.Max(1m, decimal.Ceiling((decimal)(CR.FitoutPerArea * siteIndex) * size * OfficeMetresPerSeat));
            string reason = lease != null ? "open" : _gameOver ? "unavailable" :
                Math.Min(GovernanceCash, _res.Money) < (double)setup ? "cash" : "";
            int Count(bool remote) => book?.Staff.Values.Count(p => p.Area == area && p.Remote == remote) ?? 0;
            int pending = book?.Offers.Count(p => p.Value.Area == area && !p.Value.Remote && EcoHireLive(p.Key)) ?? 0;
            return new EcoOfficeQuote(area, region, size, Count(false), Count(true), setup, monthly,
                EcoWageIndex(area), OfficeLink(region, HomeRegion), lease != null, reason == "", reason,
                "regional", pending, GameMonth, EcoWageSource(area));
        }).ToArray();
    }

    internal bool TryOpenEcoOffice(EcoOfficeQuote quote, out string reason)
    {
        reason = "invalid";
        if (quote == null || EcoOfficeOptions(quote.Seats).FirstOrDefault(q => q.Area == quote.Area) is not {} now) return false;
        if (!now.CanOpen) { reason = now.Reason; return false; }
        if (now != quote) { reason = "stale"; return false; }
        if (!PayDivisionCash((double)now.Setup, "division_capex")) { reason = "cash"; return false; }
        var book = Industry.OfficeNetwork ??= new();
        book.Offices.Add(now.Area, new(now.Seats, now.Monthly, GameMonth));
        reason = "";
        MarkHUDDirty();
        return true;
    }

    private void CloseEcoOfficesMonth()
    {
        if (Industry.OfficeNetwork is not {} book || book.Closed >= GameMonth) return;
        PruneEcoOfficeOffers(book);
        foreach (var (area,lease) in book.Offices) {
            if (lease.Opened >= GameMonth) continue;
            if (!PayDivisionCash((double)lease.Monthly, "rent")) { Empire.Arrears += (double)lease.Monthly; continue; }
            PostEconomy(GameMonth, "player", "lease", "branch/" + area, EconomyArea(OfficeRegion(area)),
                new FactorBill(Factor.LeaseM2Month, lease.Seats * OfficeMetresPerSeat, lease.Monthly));
        }
        book.Closed = GameMonth;
    }
}
