using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private void RequestEmployeeComputers()
    {
        if (_workplace == null) return;
        var employees = _empMgr.Employees.OrderBy(e => e.Id).ToArray();
        Computers.PersonalRequestsMade.IntersectWith(employees.Select(e => e.Id));
        foreach (var employee in employees)
        {
            int id = employee.Id;
            if (_workplace.People.GetValueOrDefault(id) is not { Approved: false, Requested: false } assignment ||
                Computers.PersonalRequestsMade.Contains(id) || assignment is { Home: false, Occupied: null }) continue;
            var company = InstalledComputer(AssignedWorkSocket(id));
            if (Running(company) && (!assignment.Home || PC.Model(company.Build.Model)?.Portable == true)) continue;
            var options = new List<(string Id, string Name)>();
            ListPersonalWorkComputers(id, options);
            var model = options.Select(option => PC.Model(option.Id)).Where(m => !assignment.Home || m.Portable)
                .OrderBy(m => m.Rank).ThenBy(m => m.Year).ThenBy(m => m.Id, StringComparer.Ordinal).FirstOrDefault();
            if (model != null && WorkplaceRequestPersonal(employee, model.Id)) Computers.PersonalRequestsMade.Add(id);
        }
    }

    private ComputerAsset PersonalRepairSubstitute(string socket)
    {
        const string prefix = "work-personal/";
        if (socket == null || !socket.StartsWith(prefix, StringComparison.Ordinal) ||
            !int.TryParse(socket.AsSpan(prefix.Length), out int id) || _computers?.BorrowedForPersonalRepair.Contains(id) != true ||
            _workplace?.People.GetValueOrDefault(id)?.Approved != true || InstalledComputer(socket)?.Broken != true) return null;
        return InstalledComputer(MobileSocket(id));
    }

    private KeyValuePair<string, ComputerSocket> PersonalRepairSpare(int employee)
    {
        if (_workplace?.People.GetValueOrDefault(employee) is not { Approved: true } assignment ||
            InstalledComputer(PersonalSocket(employee)) is not { Broken: true } || Computers.Seats.ContainsKey(MobileSocket(employee))) return default;
        return Computers.Seats.Where(pair => WorkplaceStorage(pair.Key) && pair.Value.SwitchMonth == null &&
            pair.Value.Active is { Owner: null } device && Running(device) &&
            (!assignment.Home || PC.Model(device.Build.Model)?.Portable == true))
            .OrderBy(pair => pair.Value.Active.Id).FirstOrDefault();
    }

    private bool IssuePersonalRepairSpare(int employee)
    {
        var spare = PersonalRepairSpare(employee);
        if (spare.Value == null) return false;
        Computers.Seats.Remove(spare.Key);
        Computers.Seats.Add(MobileSocket(employee), spare.Value);
        Computers.BorrowedForPersonalRepair.Add(employee);
        WorkplaceInventoryChanged();
        return true;
    }

    private void ReturnPersonalRepairSpare(int employee)
    {
        if (!Computers.BorrowedForPersonalRepair.Remove(employee)) return;
        if (Computers.Seats.Remove(MobileSocket(employee), out var loan) && loan.Active is {} asset)
            Computers.Seats["work-store/" + asset.Id] = loan;
    }

    private bool RefusePersonalComputer(Employee employee)
    {
        if (_workplace?.People.GetValueOrDefault(employee.Id) is not { } assignment || !(assignment.Approved || assignment.Requested)) return false;
        ReturnPersonalRepairSpare(employee.Id);
        if (!WorkplaceApprovePersonal(employee, false)) return false;
        Computers.PersonalRequestsMade.Add(employee.Id);
        return true;
    }

    private void SettlePersonalComputerRepairs()
    {
        if (_workplace == null) return;
        foreach (var (employee, assignment) in _workplace.People)
        {
            var personal = InstalledComputer(PersonalSocket(employee));
            if (assignment.Approved && personal is { Broken: true })
            {
                personal.PersonalRepairDue ??= GameMonth + (int)OfficeComputerReliability.Config.Value.PersonalRepairMonths;
                if (personal.PersonalRepairDue <= GameMonth) PersonalComputerRepaired(employee);
            }
        }
        foreach (int employee in Computers.BorrowedForPersonalRepair.ToArray())
            if (_workplace.People.GetValueOrDefault(employee)?.Approved != true || InstalledComputer(PersonalSocket(employee))?.Broken != true)
                ReturnPersonalRepairSpare(employee);
    }
}
