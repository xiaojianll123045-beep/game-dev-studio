using System;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    internal static void ValidateIndustryArchive(IndustryCampaignData state, int month)
    {
        var a = state.Archive;
        static bool Id(string text) => !string.IsNullOrWhiteSpace(text);
        static bool Amount(double x) => double.IsFinite(x) && x >= 0;
        bool Month(int m) => m >= 0 && m <= month;
        static bool Optional(double? x) => !x.HasValue || Amount(x.Value);
        if (a?.Games == null || a.Devices == null || a.Events == null || a.FirstHitGame != null && !a.Games.ContainsKey(a.FirstHitGame))
            throw new JsonException("Invalid archive index");
        foreach (var (id, g) in a.Games) {
            if (!Id(id) || g == null || !Id(g.Name) || !Month(g.Month) || !Enum.IsDefined(g.Genre) || !Enum.IsDefined(g.Platform) || g.Score is < 0 or > 100)
                throw new JsonException("Invalid archived game");
            if (g.Receipt is not { } r) continue;
            if (!Month(r.Month) || r.Month < g.Month || r.Units < 0 || r.Refunds < 0 || !Amount(r.Gross) || !Amount(r.Net) || !Optional(r.Paid) ||
                r.Steps is not { Length: > 0 } || r.Steps.Any(s => s == null || !Id(s.Key) || !double.IsFinite(s.After) || !Amount(s.Basis) || s.Key == "factor" && !Id(s.Argument)) ||
                !r.Steps[^1].Total || !r.Steps.Any(s => s.Key == "archive.net" && s.Total && s.After == r.Net) ||
                r.Paid.HasValue != r.Steps.Any(s => s.Key == "paid" && s.Total && s.After == r.Paid))
                throw new JsonException("Invalid archived launch receipt");
        }
        foreach (var (id, d) in a.Devices) {
            if (id < 1 || d == null || !Id(d.Name) || !Month(d.Month) || !ValidHardwareBlueprint(d.Design) ||
                d.Units <= 0 || d.Orders < d.Units || d.Players < 0 || d.Players > d.Units || d.Copies < 0 ||
                !Amount(d.Gross) || !Amount(d.Software) || !Amount(d.Cost) || !Amount(d.Bom) || !Optional(d.Retail) || !Optional(d.Watts) ||
                !Optional(d.Yield) || d.Yield > 1 || d.Funnel is { } f && (!Amount(f.Alpha) || f.Alpha > 1 ||
                    !Amount(f.Beta) || f.Beta > 1 || !Amount(f.Tie) || !Amount(f.WriteDown)))
                throw new JsonException("Invalid archived hardware");
            if (d.DieAreas is { } areas && (areas.Any(kv => !Id(kv.Key) || !Amount(kv.Value)) || !(areas.Values.Sum() is > 0 and < double.PositiveInfinity)))
                throw new JsonException("Invalid archived die areas");
        }
        foreach (var (id, item) in a.Events) {
            if (!Id(id) || item?.Entry is not { } e || e.Id != id || !IsArchiveMilestone(id) || !Id(e.Key) || !Month(e.Month) ||
                item.DeviceId is <= 0 || e.Names == null || e.Names.Any(n => n == null) || item.Facts == null || item.Facts.Any(kv => !Id(kv.Key) || !double.IsFinite(kv.Value)))
                throw new JsonException("Invalid archived chronicle entry");
        }
    }
}
