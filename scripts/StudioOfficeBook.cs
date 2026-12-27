using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal enum OfficeVerb { License, Joint, ListWork, Bid, Accept, Decline, Withdraw, StartProject, PublishProject, Acquire }
internal sealed record OfficeRequest(string Id, long Base, OfficeVerb Verb, string Target, string Item, int Amount, long Limit = 0, string Research = null, OfficeProjectPlan Plan = null)
{
    internal bool Valid => Guid.TryParseExact(Id, "N", out _) && Base > 0 && Enum.IsDefined(Verb) &&
        Target is { Length: <= 96 } && Item is { Length: <= 256 } && !Target.Any(char.IsControl) && !Item.Any(char.IsControl) && Amount >= 0 && Limit >= 0 && (Research == null || Research is {Length: > 0 and <= 256} && !Research.Any(char.IsControl)) &&
        (Verb != OfficeVerb.Acquire || Target != "" && Item == Target && Amount > 0 && Limit == 0 && Research == null) &&
        (Verb == OfficeVerb.StartProject ? Target == "" && Item == "" && Amount == 0 && Limit == 0 && Research == null && Plan?.Valid == true :
            Plan == null && (Verb != OfficeVerb.PublishProject || Target == "" && Guid.TryParseExact(Item,"N",out _) && Amount == 0 && Limit == 0 && Research == null));
}
internal sealed record OfficeOrder(string Room, string Actor, int Signed, OfficeRequest Request);
internal sealed record OfficeResult(OfficeOrder Order, int Month, string Status);
internal sealed record OfficeFirm(string Id, string Name)
{
    public long B01DeliveryPayableCents { get; set; }
    public long B01DeliveryPaid { get; set; }
    public long Cash { get; set; }
    public string SteamOwner { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string LanOwner { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long OpeningCash { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string,OfficeProject> Projects { get; set; }
}
internal sealed record OfficeDeal(string Id, OfficeVerb Kind, string Developer, string Sponsor, string Item, int Fee, int Month)
{
    public string Status { get; set; } = "open";
    public long PriceLimit { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string OriginalTitle { get; init; }
    public string Project { get; set; }
    public string Tech { get; set; }
    public int? Closed { get; set; }
}
internal sealed class OfficeBook
{
    [JsonRequired] public int Version { get; set; } = 1;
    [JsonRequired] public string Campaign { get; set; } = Guid.NewGuid().ToString("N");
    public long Revision { get; set; }
    public Dictionary<string, OfficeFirm> Firms { get; set; } = new();
    public Dictionary<string, OfficeResult> Results { get; set; } = new();
    public Dictionary<string, OfficeDeal> Deals { get; set; } = new();
    internal static string Key(string actor, string id) => actor + "/" + id;
    internal bool Party(string id) => id != null && (id == GameManager.PlayerTechCompany || Firms.ContainsKey(id));
    // A completed offer is the sole ownership record. Operating seats remain unchanged.
    internal Dictionary<string,string> OfficeParents()
    {
        var parents = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var deal in Deals.Values.Where(d => d.Kind == OfficeVerb.Acquire && d.Status == "delivered")) {
            if (!CanAcquire(parents,deal.Developer,deal.Sponsor)) throw new JsonException("Invalid room ownership");
            parents.Add(deal.Sponsor,deal.Developer);
        }
        return parents;
    }
    internal static bool CanAcquire(Dictionary<string,string> parents,string buyer,string target)
    {
        if (parents.ContainsKey(target)) return false;
        int remaining = parents.Count;
        while (parents.TryGetValue(buyer,out var parent)) {
            if (remaining-- == 0) return false;
            buyer = parent;
        }
        return buyer != target;
    }
    private static bool OfficeOwnerValid(string token) => token == null || token.Length == 64 && token.All(char.IsAsciiHexDigit);
    internal void Validate(int month)
    {
        if (Version != 1 || !Guid.TryParseExact(Campaign,"N",out _) || Revision < 1 || Firms == null || Deals == null || Results == null ||
            Firms.Any(p => p.Value is not {} f || p.Key != f.Id || !f.Id.StartsWith("office/",StringComparison.Ordinal) ||
                !Guid.TryParseExact(f.Id[7..],"N",out _) || !StudioCareerPresence.DisplayText(f.Name) || f.Cash < 0 || f.OpeningCash < 0 || f.B01DeliveryPayableCents < 0 || f.B01DeliveryPaid < 0 || !OfficeOwnerValid(f.SteamOwner) ||
                !OfficeOwnerValid(f.LanOwner) || f.LanOwner == null && f.OpeningCash != 0 || f.SteamOwner != null && f.LanOwner != null) ||
            Firms.Values.Where(f => f.SteamOwner != null).GroupBy(f => f.SteamOwner).Any(g => g.Count() > 1) ||
            Firms.Values.Where(f => f.LanOwner != null).GroupBy(f => f.LanOwner, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1) ||
            Results.Any(p => p.Value is not {} r || r.Order is not {} o || o.Request?.Valid != true || p.Key != Key(o.Actor,o.Request.Id) ||
                !Party(o.Actor) || !Guid.TryParseExact(o.Room,"N",out _) || o.Request.Base >= Revision || o.Signed < 0 || o.Signed >= month ||
                r.Month != o.Signed + 1 || r.Month > month || r.Status is not ("applied" or "unavailable")) ||
            Deals.Any(p => p.Value is not {} d || p.Key != d.Id || !Results.ContainsKey(d.Id) || !Party(d.Developer) || !Party(d.Sponsor) ||
                d.Fee < 0 || d.Month < 0 || d.Month > month || d.Closed > month || d.Closed < d.Month || string.IsNullOrEmpty(d.Item) ||
                d.Status is not ("open" or "working" or "delivered" or "declined" or "withdrawn" or "expired") ||
                (d.Status == "open" || d.Status == "working") != (d.Closed == null) ||
                d.Status == "working" && (string.IsNullOrEmpty(d.Project) || string.IsNullOrEmpty(d.Tech))))
            throw new JsonException("Invalid multiplayer career register");
    }
}
public partial class IndustryCampaignData
{
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal OfficeBook NetworkCareer { get; set; }
}
