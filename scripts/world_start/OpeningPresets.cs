using System.Collections.Generic;

public partial class GameManager
{
    partial void CollectOpeningPresets(List<string> ids)
    {
        foreach (var entry in CampusPresetData.All) {
            var package = new CampusBlueprint(CampusPresetData.Schema, entry.Scope, null, null) { Id = entry.Id, Preset = entry.Configuration };
            var target = new PresetDestination(HomeRegion, "Studio", null, true);
            if (CampusPresetPermission(package, target) == null) { ids.Add(entry.Id); continue; }
            foreach (var floor in Estate.Floors) {
                if (floor.Region != HomeRegion || floor.Division != "Studio") continue;
                if (CampusPresetPermission(package, new(HomeRegion, "Studio", floor, false)) != null) continue;
                ids.Add(entry.Id); break;
            }
        }
    }
}
