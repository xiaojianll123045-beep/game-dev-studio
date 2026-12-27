using Godot;
using System;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    internal void VerifyS03()
    {
        static void Require(bool ok, string message) => S03Probe.Require(ok, message);
        Require(HasStudioClock && HasIndustryCampaign && !IndustryEmployerPolicies, "S03 industry fixture initialized");
        int month = GameMonth, seed = MarketRivals.Seed;
        var person = new Employee { Id = 750, Name = "S03 Transferred Employee", Salary = 22000,
            BirthMonth = GameMonth - 34 * 12, Ambition = 90, Loyalty = 25, ProjectsCompleted = 7 };
        person.SetSkill(SkillType.Art, 4);
        var artSkill = person.Skills[SkillType.Art];
        artSkill.Exp = 312;
        person.Skills[SkillType.Art] = artSkill;
        _empMgr.Employees.Add(person);
        while (RivalDraw(MarketRivals.Seed, GameMonth, "studio-poaching", 100) >= 30) MarketRivals.Seed++;
        PlanIndustryPoachingOrder();
        var queued = Industry.PoachingOrder;
        Require(queued?.EmployeeId == person.Id && queued.Offer == MarketPoachingOffer(person), "A13 independent industry order uses market wage");
        Industry.PoachingOrder = null;
        person.Salary = 5500;
        PlanIndustryPoachingOrder();
        Require(Industry.PoachingOrder?.Offer == queued.Offer, "A13 independent industry order ignores current wage");
        Industry.PoachingOrder = null;
        var oldCharter = Gov.Charter;
        Gov.Charter = IndustryCharter.Group;
        GameMonth += (3 - GameMonth % 3) % 3;
        PlanIndustryPoachingOrder();
        var governed = Industry.PoachingOrder;
        Require(governed?.EmployeeId == person.Id && governed.Offer == MarketPoachingOffer(person) && governed.RetentionDue > GameMonth,
            "A13 governance order uses market wage");
        Industry.PoachingOrder = null;
        person.Salary = 45000;
        PlanIndustryPoachingOrder();
        Require(Industry.PoachingOrder?.Offer == governed.Offer, "A13 governance offer ignores current wage");
        Industry.PoachingOrder = null;
        GameMonth = month;
        Gov.Charter = oldCharter;
        MarketRivals.Seed = seed;
        S03Probe.Record("A13", new { independent = queued.Offer, governance = governed.Offer, incumbentLow = 5500, incumbentHigh = 45000 });

        var rival = CorpActions.Targets.First(s => s.EmployeeCount > 1 && ReferenceEquals(RivalStudio(s.Name), s));
        rival.Money = Math.Max(rival.Money, 10000000);
        int originalStaff = rival.EmployeeCount;
        float originalWages = rival.ContractWages();
        Require(TrySettleIndustryPoachingDeparture(person, rival, rival.Name, 27000, 0), "A15 live transfer to rival");
        Require(rival.EmployeeCount == originalStaff + 1 && !_empMgr.Employees.Contains(person), "A15 source employee now works at rival");
        string contract = $"poached/{person.Id}";
        using var payrollSave = JsonDocument.Parse(JsonSerializer.Serialize(rival.Payroll));
        rival.Payroll = payrollSave.RootElement.Deserialize<StudioPayroll>();
        var savedRoster = JsonSerializer.Serialize(Industry.PoachedStaff);
        Industry.PoachedStaff = JsonSerializer.Deserialize<System.Collections.Generic.List<IndustryPoachedStaff>>(savedRoster);
        Require(CorpActions.Execute(ActionType.Poach, rival, new AlwaysSucceed()), "A15 normal corporate action succeeds");
        var returned = _empMgr.PendingTalent.Single();
        Require(returned.Id == person.Id && returned.Name == person.Name && returned.BirthMonth == person.BirthMonth &&
            returned.GetSkillLevel(SkillType.Art) == 4 && returned.Skills[SkillType.Art].Exp == person.Skills[SkillType.Art].Exp &&
            returned.ProjectsCompleted == 7 && returned.Salary == 27000 && returned.RecruitmentOrigin == rival.Name,
            "A15 moved the same named employee with career and contract terms");
        Require(rival.EmployeeCount == originalStaff && rival.ContractWages() == originalWages &&
            !rival.Payroll.Contracts.Any(c => c.Source == contract) && Industry.PoachedStaff?.Any(p => p.Contract == contract) != true,
            "A15 removed the matching contract and its wage exactly once");
        Require(_empMgr.SignCandidate(returned) == EmployeeManager.DrawStatus.Ready, "A15 candidate can sign");
        S03Probe.Record("A15", new { returned.Id, returned.Name, returned.Salary, returned.ProjectsCompleted, originalStaff, originalWages });

        var anonymous = new AIStudio { Name = "S03 Aggregate Payroll", EmployeeCount = 4 };
        anonymous.RegisterStaffContract("older-band", 13500, IndustryDepartment.Research, 1);
        anonymous.RegisterStaffContract("later-band", 17100, IndustryDepartment.Plant, 3);
        Require(TryTransferRivalStaff(anonymous, out var banded) && banded.Salary == 13500 && banded.GetSkillLevel(SkillType.Program) > 0 &&
            anonymous.EmployeeCount == 3 && anonymous.Payroll.Contracts.Single().Source == "later-band" &&
            anonymous.Payroll.Contracts.Single().Count == 3, "A15 aggregated source breaks out exact payroll row without trimming unrelated staff");
        var loadedPayroll = JsonSerializer.Deserialize<StudioPayroll>(JsonSerializer.Serialize(anonymous.Payroll));
        Require(loadedPayroll.PoachedSeatSerial == 1 && JsonSerializer.Deserialize<StudioPayroll>("{}").PoachedSeatSerial == 0, "A15 seat serial save round trip and old save default");
        S03Probe.Record("A15 aggregate", new { banded.Salary, remaining = anonymous.Payroll.Contracts.Single().Count });

        GameMonth++;
        int lastDay = _calendar.Start(GameMonth) - 1;
        ulong climateSeed = Industry.Replay.DomainSeed("campus.climate/illness");
        var staff = Enumerable.Range(10000, 2000).Where(id =>
                (IndustryReplayState.Mix(climateSeed ^ ((ulong)(uint)lastDay << 32) ^ (uint)id) >> 11) * (1.0 / 9007199254740992.0) < HeatRules.SickChance)
            .Take(3).Select(id => new Employee { Id = id, Name = "Climate " + id, Salary = 30000 }).ToArray();
        Require(staff.Length == 3, "A16 fixed climate replay supplies three sick staff");
        _empMgr.Employees.AddRange(staff);
        HeatBook.Current = new() { Service = GameMonth - 1, FromDay = _calendar.Start(GameMonth - 1), ThroughDay = lastDay };
        foreach (var employee in staff)
            HeatBook.StaffHeatHistory[employee.Id] = Enumerable.Range(0, HeatRules.SickExposureDays)
                .Select(days => new ClimateDailyExposure(lastDay - 1 - days, 1)).ToList();
        var reading = new ClimateRoomReading { Stress = 1 };
        Expose(new RoomAttendance(null, staff, 0, [], 0), HeatBook.Current, reading, lastDay, airRisk: 0);
        Require(reading.SickStarts == 3 && staff.All(e => e.SickDays > 0), "A16 actual HVAC illness path marked all three employees");
        HeatBook.Current.SickStarts[staff[0].Id]++; // Two illnesses in this month still name the worker once.
        CloseClimateService();
        bool IsHealthNotice(StudioToast notice) => notice.Title == Loc.Tr("staff.health_summary");
        int previousNotices = _studioToasts.Count;
        MonthEndPhase_EmployeeSatisfaction();
        var illness = _studioToasts.Skip(previousNotices).Single(IsHealthNotice);
        Require(illness.Message.Contains("(3)") && staff.All(e => illness.Message.Contains(e.DisplayName)) &&
            !illness.Message.Contains("(6)"), "A16 completed HVAC absences appear once per person in a single month-end report");
        GameMonth++;
        previousNotices = _studioToasts.Count;
        MonthEndPhase_EmployeeSatisfaction();
        Require(!_studioToasts.Skip(previousNotices).Any(IsHealthNotice), "A16 no replay next month");
        _empMgr.Employees.RemoveAll(e => staff.Contains(e));
        S03Probe.Record("A16", new { illness.Message });

        while (_studioToasts.First is { } toast) DismissStudioToast(toast);
        var junior = new Employee { Id = 770, Name = "S03 junior captain" };
        junior.SetSkill(SkillType.Art, 2);
        _empMgr.Employees.Add(junior);
        var team = _teamMgr.CreateTeam("S03 captain team", [junior]);
        Require(_uiLayer.GetNodeOrNull<Control>("StudioDesk") == null && _uiLayer.IsVisibleInTree(), "A18 independent industry desktop without office");
        ShowEmployeeContextMenu(junior);
        var menu = FindChild("_ctxMenu", true, false) as PopupMenu;
        Require(menu != null && menu.GetItemIndex(3) >= 0, "A18 captain command exposed in context menu");
        menu.EmitSignal(PopupMenu.SignalName.IdPressed, 3L);
        Require(team.Captain == junior && _noticePanel.GetParent() == _uiLayer && _noticePanel.IsVisibleInTree(), "A18 appointment publishes visible desktop toast");
        string tip = Loc.TrF("career.captain_mentoring_requirement", Employee.MinimumMentorLevel);
        var body = _noticePanel.FindChild("NoticeBody", true, false);
        Require(body.GetChildren().OfType<Label>().Any(l => l.IsVisibleInTree() && l.Text.Contains(tip)), "A18 localized mentoring threshold rendered");
        S03Probe.Record("A18", new { tip, visible = _noticePanel.IsVisibleInTree() });
        _teamMgr.RemoveFromTeam(team, junior);
        _empMgr.Employees.Remove(junior);
        GameMonth = month + 2;
    }

    private sealed class AlwaysSucceed : Random
    {
        public override double NextDouble() => 0;
    }
}
