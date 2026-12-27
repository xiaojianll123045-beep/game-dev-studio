using System;
using System.Collections.Generic;
using System.Linq;

public partial class Employee
{
    internal void AlignRecruitmentRole(SkillType target)
    {
        var original = Profession;
        if (original == target) return;
        int oldLevel = GetSkillLevel(target);
        SetSkill(target, GetSkillLevel(original));
        SetSkill(original, oldLevel);
        _preferredRole = target;
        Talent.EvaluateRank();
        SyncGameSkills();
    }
}

public partial class EmployeeManager
{
    internal void StartWaitingHires()
    {
        if (_hiring) return;
        _pendingTalent.RemoveAll(e => e.SignedForStartMonth >= 0 &&
            (_gm.GameMonth - e.SignedForStartMonth >= 3 || e.IsRetirementDue(_gm.GameMonth)));
        _hiring = true;
        try
        {
            foreach (var employee in _pendingTalent.Where(e => e.SignedForStartMonth >= 0)
                .OrderBy(e => e.SignedForStartMonth).ThenBy(e => e.Id).ToArray())
            {
                if (_rooms.FreeWorkstations == 0) break;
                CommitHire(employee, 0, signing: true);
            }
        }
        finally { _hiring = false; }
    }

    internal bool CanAddPoachingCandidate => !_hiring && _pendingTalent.Count < BulkTalentDrawCount;

    internal bool AddPoachingCandidate(AIStudio studio)
    {
        if (!CanAddPoachingCandidate || !_gm.TryTransferRivalStaff(studio, out var person)) return false;
        if (person.Id < 2 || Employees.Any(e => e.Id == person.Id) || _pendingTalent.Any(e => e.Id == person.Id))
            person.Id = NextAvailableId();
        _nextId = Math.Max(_nextId, person.Id + 1);
        _pendingTalent.Add(person);
        return true;
    }
}

public partial class GameManager
{
    private readonly record struct RivalStaffSeat(IndustryPoachedStaff Profile, List<StudioEmployment> Rows, int Index);

    internal bool HasTransferableRivalStaff(AIStudio studio) => FindRivalStaffSeat(studio) != null;

    private RivalStaffSeat? FindRivalStaffSeat(AIStudio studio)
    {
        if (studio is not { IsOperating: true, IsAcquired: false, EmployeeCount: > 1 } || PoolBarsDirectedSolicitation(TalentMarket.Player, studio.Name)) return null;
        var contracts = studio.Payroll?.Contracts;
        if (HasIndustryCampaign && contracts != null && Industry.PoachedStaff is { } profiles)
            foreach (var profile in profiles.Where(row => row.Studio == studio.Name &&
                row.Contract.StartsWith("poached/", StringComparison.Ordinal)))
            {
                int index = contracts.FindIndex(c => c.Source == profile.Contract && c.Salary > 0);
                if (index >= 0 && !DeserializeEmp(profile.Person).IsRetirementDue(GameMonth) && LegacyTalentTransferAllowed(studio, profile.Contract))
                    return new(profile, contracts, index);
            }

        // The named scientist market has its own hiring flow. Reserve its seats when choosing an anonymous employee.
        int uncontracted = studio.EmployeeCount - (contracts?.Sum(c => c.Count) ?? 0);
        if (HasIndustryCampaign)
            uncontracted -= MarketRivals.Scientists.Count(s => s.Employer == studio.Name &&
                contracts?.Any(c => c.Source == "scientist/" + s.Name) != true);
        if (uncontracted > 0)
        {
            if (studio.Payroll?.RegionalStaff is { Count: > 0 } bands) return new(null, bands, 0);
            return new(null, null, -1);
        }
        int anonymous = contracts?.FindIndex(c => !c.Source.StartsWith("scientist/", StringComparison.Ordinal) &&
            !c.Source.StartsWith("poached/", StringComparison.Ordinal) && LegacyTalentTransferAllowed(studio, c.Source)) ?? -1;
        return anonymous >= 0 ? new RivalStaffSeat(null, contracts, anonymous) : null;
    }

    internal bool TryTransferRivalStaff(AIStudio studio, out Employee person)
    {
        person = null;
        if (FindRivalStaffSeat(studio) is not { } seat) return false;
        var contract = seat.Rows?[seat.Index];
        var incumbent = contract != null && studio.Payroll?.Contracts == seat.Rows
            ? Recruitment.Roster(studio.Name).FirstOrDefault(p => p.Contract == contract.Source)
            : Recruitment.Roster(studio.Name).FirstOrDefault(p => p.Contract == null);
        if (incumbent != null) {
            person = MarketEmployee(incumbent);
            person.MonthsEmployed = 0;
            person.Hr.Career = incumbent.Career?.Leave(GameMonth);
            Recruitment.TakeIncumbent(studio.Name, incumbent.Id);
            RemoveDepartedMarketProfile(studio, incumbent);
        }
        else if (seat.Profile != null)
        {
            person = DeserializeEmp(seat.Profile.Person);
            Industry.PoachedStaff.Remove(seat.Profile);
            if (Industry.PoachedStaff.Count == 0) Industry.PoachedStaff = null;
        }
        else
        {
            // Aggregate rosters already pay for these seats. Give the departing seat a reproducible identity.
            studio.Payroll ??= new();
            long serial = studio.Payroll.PoachedSeatSerial++;
            int seed = HasIndustryCampaign ? MarketRivals.Seed : studio.FoundedMonth;
            using var rng = new Godot.RandomNumberGenerator { Seed = (ulong)RivalDraw(seed, studio.FoundedMonth,
                FormattableString.Invariant($"corporate-poaching/{studio.Name}/{serial}"), int.MaxValue) + 1 };
            person = new Employee {
                Name = EmployeeManager.GeneratePersonName(rng),
                BirthMonth = GameMonth - rng.RandiRange(19 * 12, 56 * 12 - 1)
            };
            var skill = contract?.Department switch {
                IndustryDepartment.Research => SkillType.Program,
                IndustryDepartment.Plant => SkillType.Network,
                _ => person.Profession
            };
            float wage = contract?.Salary ?? AIStudio.UnrankedSalary;
            for (int level = 10; level <= TalentProgression.MaximumLevel; level++)
            {
                person.Talent.SetAbility((TalentAbility)skill, level);
                person.Talent.EvaluateRank();
                if (StaffMarketPay(person, StudioOfficeRegion(studio)) >= wage) break;
            }
            person.SyncGameSkills();
        }
        person.Salary = contract?.Salary ?? AIStudio.UnrankedSalary;
        person.RecruitmentOrigin = studio.Name;
        studio.ReleaseStaffSeat(seat.Rows, seat.Index);
        if (HasIndustryCampaign && PopulationCompany(studio.Name) is { } company)
            SyncPopulationJobs(company, studio, FindRivalFirm(studio.Name));
        return true;
    }

    internal float StaffStartingPay(Employee employee) => StaffMarketPay(employee);

    // Temporary ABI for the old recruitment screen. Candidate supply belongs to the shared market.
    internal int StaffRecruitmentQuality() => 0;
}
