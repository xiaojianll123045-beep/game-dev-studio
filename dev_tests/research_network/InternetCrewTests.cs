#if DEBUG
using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    internal void RnCrewTests()
    {
        const double tolerance = 1e-9;
        var person = _empMgr.Employees.FirstOrDefault(e => CanJoinProductCrew(e) &&
            !_teamMgr.IsOnTeamVacation(e) && IndustryPlanningShare(e) > tolerance);
        if (person == null) throw new InvalidOperationException("Network staffing fixture needs an available employee");

        var network = person.Talent.Ability(TalentAbility.Network);
        bool hadPin = Automation.ProductPins.TryGetValue(person.Id, out var priorPin);
        bool hadCrew = Automation.ProductCrew.TryGetValue(person.Id, out var priorCrew);
        var board = new IndustrySystemDesignProject
        {
            Id = "rn-crew-test",
            OwnerId = PlayerTechCompany,
            Name = "Network crew fixture",
            Blueprint = new IndustryHardwareBlueprint { Form = IndustryDevice.Home },
        };
        string crewId = BoardCrewId(board);
        try
        {
            person.Talent.SetAbility(TalentAbility.Network, 30);
            Automation.ProductPins.Remove(person.Id);
            Automation.ProductCrew.Remove(person.Id);
            double idle = InternetInputs().PlayerEngineers;
            var dayCount = _calendar.MonthLength(GameMonth);
            double contribution = Math.Max(0, IndustryPlanningShare(person) - SoftwareTimeAlreadyUsed(person.Id, GameMonth, dayCount));
            if (contribution <= tolerance) throw new InvalidOperationException("Network staffing fixture has no spare time");

            void Expect(string label, double value)
            {
                double actual = InternetInputs().PlayerEngineers;
                if (Math.Abs(actual - value) > tolerance)
                    throw new InvalidOperationException($"Network staffing {label}: expected {value:R}, got {actual:R}");
            }

            HardwareDevelopment.Systems.Add(board);
            Automation.ProductPins[person.Id] = crewId;
            Expect("pinned to active board", idle - contribution);
            Automation.ProductPins.Remove(person.Id);
            Automation.ProductCrew[person.Id] = crewId;
            Expect("automatically assigned to active board", idle - contribution);
            board.AdvanceDesign(board.RemainingPersonYears);
            Expect("completed board releases worker", idle);
            HardwareDevelopment.Systems.Remove(board);
            Expect("stale assignment releases worker", idle);
            GD.Print("RN CREW pinned+automatic active, completed, stale");
        }
        finally
        {
            HardwareDevelopment.Systems.Remove(board);
            if (hadPin) Automation.ProductPins[person.Id] = priorPin;
            else Automation.ProductPins.Remove(person.Id);
            if (hadCrew) Automation.ProductCrew[person.Id] = priorCrew;
            else Automation.ProductCrew.Remove(person.Id);
            person.Talent.SetAbility(TalentAbility.Network, network.Level, network.Experience);
        }
    }
}
#endif
