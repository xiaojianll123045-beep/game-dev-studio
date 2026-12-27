using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private ClimateTemperatureTargets CompanyClimateTargets => HeatBook.CompanyTargets ?? new(HeatRules.HeatTarget, HeatRules.CoolTarget);
    private ClimateTemperatureTargets ClimateTargets(int room) => HeatBook.RoomTargets.GetValueOrDefault(room) ?? CompanyClimateTargets;

    private Action AddClimateTargets(VBoxContainer parent, ClimateSpace room, ClimateSpace[] building, Action updateQuotes, bool companyOnly = false)
    {
        var card = StudioSurfaces.Section(parent, StudioSurfaces.Ivory, 8);
        var company = CompanyClimateTargets;
        var roomSettings = room == null ? company : ClimateTargets(room.Id);
        var overrideRoom = companyOnly ? null : new CheckButton { Text = H("room_targets"), ButtonPressed = HeatBook.RoomTargets.ContainsKey(room.Id) };
        card.AddChild(WorkspaceUi.Text(H("company_targets"), 15, DeskInk));
        var companyFields = Fields(company);
        if (!companyOnly) card.AddChild(overrideRoom);
        var roomFields = companyOnly ? default : Fields(roomSettings);
        var energy = WorkspaceUi.Text("", 13, DeskMuted);
        card.AddChild(energy);
        if (HeatBook.Last.Service >= 0)
            card.AddChild(WorkspaceUi.Text(ClimateMonthLossSummary(HeatBook.Last), 13, DeskMuted));
        companyFields.Winter.ValueChanged += _ => Update(false);
        companyFields.Summer.ValueChanged += _ => Update(false);
        if (!companyOnly)
        {
            roomFields.Winter.ValueChanged += _ => Update(true);
            roomFields.Summer.ValueChanged += _ => Update(true);
            overrideRoom.Toggled += _ => Update(true);
        }
        // Both pages can stay open. Refresh the existing fields and quotes when the other page commits.
        WatchCampusWindow(energy, () => company != CompanyClimateTargets, () => { ReadFields(); updateQuotes(); });
        ReadFields();
        return ReadFields;

        (SpinBox Winter, SpinBox Summer) Fields(ClimateTemperatureTargets values)
        {
            var row = WorkspaceUi.Actions();
            card.AddChild(row);
            SpinBox Add(string key, double value)
            {
                var field = WorkspaceUi.Stack(4);
                field.CustomMinimumSize = new(164, 0);
                row.AddChild(field);
                field.AddChild(WorkspaceUi.Text(H(key), 13, DeskInk));
                var input = new SpinBox { AllowGreater = true, AllowLesser = true, Value = value, Step = 1, Suffix = "°C" };
                field.AddChild(input);
                return input;
            }
            return (Add("building.heat", values.Winter), Add("building.cool", values.Summer));
        }

        void Update(bool local)
        {
            if (ModDecisionReadOnly || _closingMonth) return;
            var fields = local ? roomFields : companyFields;
            var values = new ClimateTemperatureTargets(fields.Winter.Value, fields.Summer.Value);
            if (!double.IsFinite(values.Winter) || !double.IsFinite(values.Summer) || values.Winter > values.Summer)
            {
                ReadFields();
                return;
            }
            if (!local) HeatBook.CompanyTargets = values;
            else if (overrideRoom.ButtonPressed)
            {
                ClimateSpaces(true);
                HeatBook.RoomTargets[room.Id] = values;
            }
            else HeatBook.RoomTargets.Remove(room.Id);
            CampusChanged();
            ReadFields();
            updateQuotes();
        }

        void ReadFields()
        {
            var companyValues = CompanyClimateTargets;
            company = companyValues;
            companyFields.Winter.SetValueNoSignal(companyValues.Winter);
            companyFields.Summer.SetValueNoSignal(companyValues.Summer);
            if (!companyOnly)
            {
                var roomValues = ClimateTargets(room.Id);
                roomFields.Winter.SetValueNoSignal(roomValues.Winter);
                roomFields.Summer.SetValueNoSignal(roomValues.Summer);
                roomFields.Winter.Editable = roomFields.Summer.Editable = overrideRoom.ButtonPressed;
            }
            if (room == null) { energy.Text = H("no_rooms"); return; }
            var installed = ClimateInstalled(room.Building);
            var region = ThermalData.Regions[room.Floor.Region];
            int Month(double temperature) => GameMonth + (Array.IndexOf(region.Monthly,temperature) - GameMonth % 12 + 12) % 12;
            string Season(string key, int month)
            {
                var estimate = EstimateClimate(building, building.Select(s => s.Id).ToHashSet(), installed, month);
                return H(key) + " · " + HF("energy_estimate", estimate.ElectricityKwh, estimate.FuelKwh, estimate.DistrictKwh) +
                    " · " + HF("estimate", estimate.Monthly, H(estimate.Comfortable ? "comfortable" : "uncomfortable"));
            }
            energy.Text = (companyOnly ? CampusRegionName(room.Floor.Region) + " · " + ClimateRoomName(room) + "\n" : "") + Season("building.heat", Month(region.Monthly.Min())) + "\n" + Season("building.cool", Month(region.Monthly.Max()));
        }
    }
}
