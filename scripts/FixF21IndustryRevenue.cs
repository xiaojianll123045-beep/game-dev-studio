using System;
using System.Linq;
using System.Text.Json;
using Godot;

internal sealed record FixF21RevenueAnchor(int Year, double Receipts);

internal static class FixF21IndustryRevenue
{
    private static readonly Lazy<FixF21RevenueAnchor[]> Reference = new(() => {
        var rows = JsonSerializer.Deserialize<FixF21RevenueAnchor[]>(FileAccess.GetFileAsString("res://scripts/world_economy/fix_f21_revenue.json"));
        if (rows == null || !rows.Any(row => row.Year == 1990 && row.Receipts > 0) || rows.Where((row, i) =>
                !double.IsFinite(row.Receipts) || row.Receipts < 0 || i > 0 && rows[i - 1].Year >= row.Year).Any())
            throw new JsonException("Invalid industry revenue anchors");
        return rows;
    });

    internal static double Baseline => Reference.Value.Single(row => row.Year == 1990).Receipts;

    internal static double ReferenceReceipts(int year)
    {
        var anchors = Reference.Value;
        int index = Array.FindLastIndex(anchors, row => row.Year <= year);
        return index >= 0 ? anchors[index].Receipts : 0;
    }

    internal static double OperatingReceipts(EconomicMonth month) =>
        month.Companies.Values.Sum(c => Math.Max(0, c.Receipts - c.NonOperatingReceipts));

    internal static double AnnualReceipts(IndustryEconomicHistory history, int openingYear, int through)
    {
        var months = history.Closed.Where(m => m.Month > through - 12 && m.Month <= through).ToArray();
        // A closed period with no receipts is an observation. Only missing periods permit an estimate.
        return months.Length > 0 ? months.Sum(OperatingReceipts) * (12d / months.Length) : ReferenceReceipts(openingYear);
    }
}

public partial class GameManager
{
    private double F21IndustryScale(int through)
    {
        return FixF21IndustryRevenue.AnnualReceipts(EconomicHistory, _calendar.StartYear, through) / FixF21IndustryRevenue.Baseline;
    }
}
