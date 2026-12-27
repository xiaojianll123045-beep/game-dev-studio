using System;
using System.Collections.Generic;
using System.Linq;

public partial class Employee
{
    internal string LastLoyaltyCause { get; set; }
    internal string LastAmbitionCause { get; set; }
    internal bool LastLoyaltyIncreased { get; set; }
    internal bool LastAmbitionIncreased { get; set; }

    internal void ChangeDisposition(bool loyalty, float delta, string cause)
    {
        float old = loyalty ? Loyalty : Ambition;
        float updated = Math.Clamp(old + delta, 0, 100);
        if (updated == old) return;
        if (loyalty)
        {
            Loyalty = updated;
            LastLoyaltyCause = cause;
            LastLoyaltyIncreased = updated > old;
        }
        else
        {
            Ambition = updated;
            LastAmbitionCause = cause;
            LastAmbitionIncreased = updated > old;
        }
    }

    internal string DispositionText(bool loyalty)
    {
        float score = loyalty ? Loyalty : Ambition;
        string key = loyalty ? "staff.loyalty" : "staff.ambition";
        string band = score < 40 ? "low" : score >= 70 ? "high" : "medium";
        string text = Loc.Tr(key) + " · " + Loc.Tr("mod_risk." + band);
        string cause = loyalty ? LastLoyaltyCause : LastAmbitionCause;
        bool increased = loyalty ? LastLoyaltyIncreased : LastAmbitionIncreased;
        return cause == null ? text : text + " · " + (increased ? "↑ " : "↓ ") + Loc.Tr(cause);
    }
}

public partial class GameManager
{
    internal static string StaffHealthSummary(IReadOnlyList<Employee> sick, IReadOnlyList<Employee> burnout)
    {
        var lines = new List<string>(2);
        AddLine("popup.sick", sick);
        AddLine("popup.burnout", burnout);
        return string.Join("\n", lines);

        void AddLine(string key, IReadOnlyList<Employee> staff)
        {
            if (staff.Count == 0) return;
            string names = string.Join(Loc.Tr("career.name_separator"), staff.Select(employee => employee.DisplayName));
            lines.Add($"{Loc.Tr(key)} ({staff.Count}) · {names}");
        }
    }

    private Employee _storyBurnout;
    private int _storyBurnoutMonth = -1;

    internal void RecordStoryBurnout(Employee employee)
    {
        _storyBurnout = employee;
        _storyBurnoutMonth = GameMonth;
    }

    private void PublishStaffHealthSummary(IReadOnlyList<Employee> sick, IReadOnlyList<Employee> burnout)
    {
        if (_storyBurnoutMonth == GameMonth && _storyBurnout != null && _empMgr.Employees.Contains(_storyBurnout))
            burnout = burnout.Append(_storyBurnout).Distinct().ToArray();
        _storyBurnout = null;
        if (sick.Count + burnout.Count == 0) return;
        QueueStudioReport("staff", "health", GameMonth, GameMonth.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Loc.Tr("staff.health_summary"), StaffHealthSummary(sick, burnout), DeskGold);
    }
}
