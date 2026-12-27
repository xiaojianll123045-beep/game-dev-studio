using System;
using System.Collections.Generic;
using System.Linq;

public sealed record FixF21ResearchCosts(decimal Cost = 0, decimal Subsidy = 0,
    decimal UnassessedCost = 0, decimal GrossDeduction = 0);

public sealed class FixF21ResearchTaxBook
{
    public Dictionary<string, FixF21ResearchCosts> Projects { get; set; } = new(StringComparer.Ordinal);

    public decimal AssessedNetCost { get; set; }
    public decimal AssessedDeduction { get; set; }

    internal void Record(string project, decimal cost, decimal subsidy)
    {
        var previous = Projects.GetValueOrDefault(project) ?? new();
        Projects[project] = previous with { Cost = previous.Cost + cost,
            Subsidy = previous.Subsidy + subsidy, UnassessedCost = previous.UnassessedCost + cost };
    }

    internal decimal Close(decimal rate)
    {
        decimal eligible = 0, deduction = 0;
        foreach (string project in Projects.Keys.ToArray()) {
            var row = Projects[project];
            if (row.UnassessedCost != 0) {
                row = row with { GrossDeduction = row.GrossDeduction + row.UnassessedCost * rate, UnassessedCost = 0 };
                Projects[project] = row;
            }
            decimal net = Math.Max(0, row.Cost - Math.Max(0, row.Subsidy));
            eligible += net;
            // Allocate project subsidies pro rata over that project's dated eligible costs.
            if (row.Cost > 0) deduction += row.GrossDeduction * net / row.Cost;
        }
        decimal change = deduction - AssessedDeduction;
        AssessedNetCost = eligible;
        AssessedDeduction = deduction;
        return change;
    }
}

public partial class GameManager
{
    private void F21RecordResearch(AIStudio studio, string project, decimal cost = 0, decimal subsidy = 0)
    {
        if (!HasIndustryCampaign || string.IsNullOrEmpty(project) || cost == 0 && subsidy == 0) return;
        if (studio == null) Empire.ResearchTax.Record(project, cost, subsidy);
        else {
            studio.OpenOperatingBooks(StudioPostingMonth);
            studio.FinanceBook.ResearchTax.Record(project, cost, subsidy);
        }
    }
}
