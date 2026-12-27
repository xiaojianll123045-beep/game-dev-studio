using Godot;
using System;
using System.Collections.Generic;

public partial class GameManager
{
    private ClimateSchedule ClimateScheduleFor(ClimateSpace room) => HeatBook.RoomSchedules.TryGetValue(room.Id, out var schedule)
        ? schedule : HeatBook.BuildingSchedules.GetValueOrDefault(room.Building);

    private void AddClimateSchedules(VBoxContainer sheet, ClimateSpace room, Action refresh)
    {
        var card = StudioSurfaces.Section(sheet, StudioSurfaces.Ivory, 8);
        card.AddChild(WorkspaceUi.Text(H("schedule"), 15, DeskInk));
        AddPicker("building_schedule", room.Building, HeatBook.BuildingSchedules, false);
        AddPicker("room_schedule", room.Id, HeatBook.RoomSchedules, true);

        void AddPicker(string label, int id, Dictionary<int,ClimateSchedule> settings, bool inherit)
        {
            var row = WorkspaceUi.Actions();
            card.AddChild(row);
            row.AddChild(WorkspaceUi.Text(H(label), 13, DeskInk));
            var picker = new OptionButton();
            StyleBusinessPicker(picker);
            row.AddChild(picker);
            if (inherit) picker.AddItem(H("inherit"));
            foreach (var value in Enum.GetValues<ClimateSchedule>()) picker.AddItem(H("schedule_" + value));
            picker.Select(settings.TryGetValue(id, out var selected) ? (int)selected + (inherit ? 1 : 0) : 0);
            picker.ItemSelected += index => {
                if (ModDecisionReadOnly || _closingMonth) return;
                ClimateSpaces(true);
                if (inherit && index == 0) settings.Remove(id);
                else settings[id] = (ClimateSchedule)(index - (inherit ? 1 : 0));
                CampusChanged();
                refresh();
            };
        }
    }
}
