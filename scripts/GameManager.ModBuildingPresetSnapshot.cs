using System;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    partial void ReadModBuildingPresetCatalog(string subjectId, ref ModWorldRead result)
    {
        if (!HasIndustryCampaign) return;
        var choices = CampusPresetChoices()
            .Where(choice => !string.IsNullOrWhiteSpace(choice.Package.Id))
            .GroupBy(choice => choice.Key == "catalog/" + choice.Package.Id ? choice.Key : "blueprint/" + choice.Package.Id,
                StringComparer.Ordinal)
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single().Package, StringComparer.Ordinal);
        if (subjectId.Length == 0)
        {
            result = ModWorldRead.Ok("campus_preset_library", GameMonth,
                new() { ["ids"] = choices.Keys.Order(StringComparer.Ordinal).ToArray() });
            return;
        }
        if (!choices.TryGetValue(subjectId, out var package))
        {
            result = ModWorldRead.NotFound;
            return;
        }
        var preset = package.Preset;
        result = ModWorldRead.Ok("campus_preset_library", GameMonth, new()
        {
            ["id"] = subjectId, ["blueprint_id"] = package.Id, ["blueprint_schema"] = package.Version,
            ["scope"] = package.Scope, ["name"] = PresetName(preset), ["name_zh"] = preset.NameZh, ["name_en"] = preset.NameEn,
            ["location"] = preset.Tags.Location.ToString(), ["style_decade"] = preset.Tags.StyleDecade,
            ["scale"] = preset.Tags.Scale.ToString(), ["use"] = preset.Tags.Use.ToString(), ["tenure"] = preset.Tenure.ToString(),
            ["blueprint_json"] = JsonSerializer.Serialize(package)
        });
    }
}
