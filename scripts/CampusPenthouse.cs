using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

public partial class GameManager
{
    // The roof remains the same room when another storey is commissioned. The building's
    // first floor provides a stable save key, independent of which floor opened the lift.
    private int _campusGalleryLayout;

    private int[] CampusGalleryLayouts(CampusFloor floor) => Estate.Floors
        .Where(f => f.Building == floor.Building && (f.Id == floor.Building ||
            Industry.CampusInteriors.GetValueOrDefault(f.Id)?.GalleryProps.Count > 0))
        .Select(f => f.Id).Order().ToArray();

    private CampusInterior CampusGalleryInterior(CampusFloor floor, bool edit = false)
    {
        if (floor == null) return null;
        int id = _campusGalleryLayout;
        if (id != floor.Building && (id <= 0 || !Estate.Floors.Any(f => f.Id == id && f.Building == floor.Building)))
            id = floor.Building;
        if (Industry.CampusInteriors.TryGetValue(id, out var style)) return style;
        if (!edit) return null;
        return Industry.CampusInteriors[id] = new CampusInterior();
    }

    private void AddCampusGalleryLayouts(Container row, CampusFloor floor)
    {
        var ids = CampusGalleryLayouts(floor);
        if (ids.Length < 2) return;
        // Earlier beta saves could hold several decorated galleries in one building.
        // Keep each arrangement selectable without relocating or discarding its exhibits.
        var choices = new OptionButton { Name = "CampusGalleryLayouts" };
        Theme.StyleOptionButton(choices);
        foreach (int id in ids) choices.AddItem(CText("gallery") + " · " + CText("floor") + " " + id);
        choices.Select(Math.Max(0, Array.IndexOf(ids, _campusGalleryLayout)));
        choices.ItemSelected += index => { _campusGalleryLayout = ids[(int)index]; CampusChanged(); };
        row.AddChild(choices);
    }
}
