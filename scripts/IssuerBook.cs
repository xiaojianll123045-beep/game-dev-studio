using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// Only governance-specific facts live here. The host stock register owns the current
// listing flag, total shares, quote, IPO proceeds and monthly closes.
internal sealed class IssuerBook
{
    internal sealed record Report(int Day, int Year, int Quarter, long Revenue, long Profit, long Cash, long Debt, int? Qoq, int? Yoy);
    internal sealed record Bar(int Day, int Open, int High, int Low, int Close);
    internal sealed record Notice(int Day, string Zh, string En);
    internal enum Application { None, Review, Offering }
    [JsonRequired] public int Version { get; set; } = 1;
    [JsonRequired] public int Through { get; set; }
    [JsonRequired] public Application Pending { get; set; }
    [JsonRequired] public int PhaseEnd { get; set; }
    [JsonRequired] public int OfferCents { get; set; }
    [JsonRequired] public int Retry { get; set; }
    [JsonRequired] public int FirstListed { get; set; }
    [JsonRequired] public int FounderShares { get; set; }
    [JsonRequired] public int Delisted { get; set; }
    [JsonRequired] public int WarningSince { get; set; }
    [JsonRequired] public int LossQuarters { get; set; }
    [JsonRequired] public int DistressedMonths { get; set; }
    [JsonRequired] public int Refinancings { get; set; }
    [JsonRequired] public int LastFinancing { get; set; }
    [JsonRequired] public int LastBuyback { get; set; }
    [JsonRequired] public int DividendReport { get; set; }
    [JsonRequired] public List<Report> Reports { get; set; } = new();
    [JsonRequired] public List<Notice> Notices { get; set; } = new();
    [JsonRequired] public List<Bar> Bars { get; set; } = new();

    internal static IssuerBook Read(string json)
    {
        if (json == "") return new();
        if (json == null || json.Length > 160000) throw new JsonException("Invalid issuer section");
        var b = JsonSerializer.Deserialize<IssuerBook>(json);
        if (b == null || b.Version != 1 || b.Through < 0 || !Enum.IsDefined(b.Pending) || b.PhaseEnd < 0 || b.Retry < 0 ||
            b.FounderShares < 0 || b.OfferCents is < 0 or > 10000000 || b.Refinancings is < 0 or > 2 ||
            b.LossQuarters < 0 || b.DistressedMonths < 0 || (b.Pending == Application.None) != (b.PhaseEnd == 0) ||
            (b.Pending == Application.Offering) != (b.OfferCents > 0) || (b.FirstListed > 0) != (b.FounderShares > 0) ||
            b.Reports == null || b.Reports.Count > 20 || b.Notices == null || b.Notices.Count > 40 || b.Bars == null || b.Bars.Count > 260)
            throw new JsonException("Invalid issuer governance state");
        foreach (int d in new[]{ b.FirstListed, b.Delisted, b.WarningSince, b.LastFinancing, b.LastBuyback, b.DividendReport })
            if (d < 0 || d > b.Through || (d > 0 && (b.FirstListed == 0 || d < b.FirstListed))) throw new JsonException("Invalid issuer date");
        if ((b.FirstListed == 0 && (b.Refinancings != 0 || b.LossQuarters != 0 || b.DistressedMonths != 0)) ||
            (b.FirstListed > 0 && b.LastFinancing < b.FirstListed) ||
            (b.Pending != Application.None && b.FirstListed > 0 && b.Delisted == 0) || (b.WarningSince > 0 && b.Delisted > 0))
            throw new JsonException("Inconsistent issuer history");
        long last = (long)b.Through + 1;
        foreach (var r in b.Reports) {
            if (r == null || b.FirstListed == 0 || r.Day < b.FirstListed || r.Day >= last || r.Year < 1 || r.Quarter is < 1 or > 4 ||
                r.Revenue is < 0 or > 3000000000L || r.Profit < -3000000000L || r.Profit > r.Revenue || r.Debt < 0 ||
                r.Qoq is < -100000 or > 100000 || r.Yoy is < -100000 or > 100000) throw new JsonException("Invalid issuer report");
            last = r.Day;
        }
        last = b.Through;
        foreach (var n in b.Notices) {
            if (n == null || n.Day < 1 || n.Day > last || string.IsNullOrWhiteSpace(n.Zh) || string.IsNullOrWhiteSpace(n.En) || n.Zh.Length > 300 || n.En.Length > 400)
                throw new JsonException("Invalid issuer notice");
            last = n.Day;
        }
        int previous = 0;
        foreach (var bar in b.Bars) {
            if (bar == null || b.FirstListed == 0 || bar.Day < b.FirstListed || bar.Day <= previous || bar.Day > b.Through || bar.Low < 1 ||
                bar.High > 10000000 || bar.Low > Math.Min(bar.Open,bar.Close) || bar.High < Math.Max(bar.Open,bar.Close)) throw new JsonException("Invalid issuer quote");
            previous = bar.Day;
        }
        return b;
    }
}
