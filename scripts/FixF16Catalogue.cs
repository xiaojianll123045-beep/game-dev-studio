using System;
using System.Globalization;

public partial class GameManager
{
    private static int? ExchangeSeries(GameProject root)
    {
        if (root.ExchangeFamilyId is int assigned) return assigned;
        // A legacy Exchange order stored both the canonical brand and the numbered issue title.
        int id = Array.FindIndex(ExchangeModel.Targets, t => t.IpEn == root.IPName);
        if (id < 0) return null;
        var target = ExchangeModel.Targets[id];
        return IsNumberedIssue(root.Name, target.IpEn) || IsNumberedIssue(root.Name, target.IpZh) ? id : null;
    }

    private static bool IsNumberedIssue(string title, string brand) => title != null && title.StartsWith(brand + " ", StringComparison.Ordinal) &&
        int.TryParse(title.AsSpan(brand.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int issue) && issue >= 2;
}
