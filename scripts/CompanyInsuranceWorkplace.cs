using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal static (int ReturnDays, string Source) CompanyInsuranceWorkplaceInfo(string region)
    {
        var risk = InsuranceRiskData.Current;
        return (risk.AccidentDays(region), risk.Regions.GetValueOrDefault(region)?.AccidentSource);
    }

    private void AdvanceStudioWorkplaceAccident(int day)
    {
        if (_gameOver) return;
        ulong seed = ReplayStreams?.DomainSeed("studio-workplace-accident") ?? (ulong)_calendar.StartYear;
        ulong roll = IndustryReplayState.Mix(seed ^ (ulong)day);
        int returnDays = CompanyInsuranceWorkplaceInfo(HomeRegion).ReturnDays;
        if (roll % (ulong)returnDays != 0) return;

        // Physical desks in the base studio. Campus sites have their own staffing and insurance identifiers.
        const string siteId = "studio";
        string eventId = FormattableString.Invariant($"{siteId}/workplace-injury/day/{day}");
        if (_insurance.Incidents.ContainsKey(eventId)) return;
        var site = InsurableSites().FirstOrDefault(s => s.Id == siteId);
        if (site == null) return;

        var crowded = _roomMgr.CrowdedDesks().Where(d => d.Value.EmployeeId.HasValue)
            .Select(d => d.Value.EmployeeId.Value).ToHashSet();
        var present = _empMgr.Employees.Where(e => !e.IsFounder && crowded.Contains(e.Id) && e.SickDays <= 0 &&
            GameDevManager.WorkingThisMonth(e) && !_teamMgr.IsOnTeamVacation(e)).OrderBy(e => e.Id).ToArray();
        if (present.Length == 0) return;

        var employee = present[(int)(IndustryReplayState.Mix(roll) % (ulong)present.Length)];
        string voucher = eventId + "/medical";
        // The receipt and the loss line refer to the same exact medical debit.
        decimal charge = WorkplaceMedicalCharge(HomeRegion, GameMonth);
        if (charge <= 0 || !_res.CanSpendExactMoney((double)charge) ||
            !_res.SpendMoney((float)charge, "workplace_medical", voucher)) return;

        string employeeId = FormattableString.Invariant($"employee/{employee.Id}");
        if (RecordInsuranceIncident(new(eventId, siteId, null, GameMonth, day, "workplace_injury", site.Fire, site.Security, false,
            [new("medical", employeeId, "employee_injury", charge, 0, voucher)])))
            ShowToast(InsuranceName("workplace_injury"),
                Loc.TrF("insurance.notice.workplace_injury", employee.DisplayName, charge), Theme.Warning);
    }
}
