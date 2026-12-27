using System.Collections.Generic;
using System.Linq;

public partial class IndustryCampaignData
{
    public IndustryPacingState Pacing { get; set; } = new();
}

public enum IndustryOfficeCycle { Garage, Annual, Urgent }

// EndMonth is the opening of the next period. Profit log row 3 closes March, not April.
public sealed record IndustryOfficeReport(int EndMonth, IndustryOfficeCycle Cycle, int Months, long Revenue, long Expense);

public sealed class IndustryPacingState
{
    public int LastClose { get; set; }
    public IndustryOfficeCycle LastCycle { get; set; }
    public List<IndustryOfficeCycle> Pending { get; set; } = new();
    public List<IndustryOfficeReport> Reports { get; set; } = new();

    internal static int Period(IndustryOfficeCycle cycle) => cycle == IndustryOfficeCycle.Annual ? 12 : 3;
    internal static int NextReview(int month, IndustryOfficeCycle cycle) => month - month % Period(cycle) + Period(cycle);

    internal void Close(int month, IndustryOfficeCycle cycle, bool group)
    {
        if (month <= LastClose) return;
        // Keep the closing quarter of a crisis even when ordinary scheduling resumes on the first.
        bool urgent = cycle == IndustryOfficeCycle.Urgent || LastClose == month - 1 && LastCycle == IndustryOfficeCycle.Urgent;
        if (month % 3 == 0 && (urgent || !group)) Pending.Add(urgent ? IndustryOfficeCycle.Urgent : IndustryOfficeCycle.Garage);
        if (month % 12 == 0 && group) Pending.Add(IndustryOfficeCycle.Annual);
        LastClose = month;
        LastCycle = cycle;
    }

    // The month transaction resolves against posted profits. At the next close, an older
    // pending report can still resolve from available rows and stay visibly partial.
    internal void Post(IReadOnlyList<(int month, long revenue, long expense)> ledger, int currentMonth)
    {
        if (Pending.Count == 0 || currentMonth == LastClose && !ledger.Any(row => row.month == LastClose)) return;
        foreach (var cycle in Pending)
        {
            int start = LastClose - Period(cycle);
            var rows = ledger.Where(row => row.month > start && row.month <= LastClose).ToList();
            Reports.Add(new(LastClose, cycle, rows.Count, rows.Sum(r => r.revenue), rows.Sum(r => r.expense)));
        }
        Pending.Clear();
    }
}
