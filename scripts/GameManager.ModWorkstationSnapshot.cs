using System;
using System.Linq;
using Dict = Godot.Collections.Dictionary;

public partial class GameManager
{
    partial void ReadModWorkstationCatalog(string subjectId, ref ModWorldRead result)
    {
        var catalog = OfficeComputerCatalog.Data;
        if (subjectId.Length == 0)
        {
            result = ModWorldRead.Ok("office_computer_catalog", GameMonth, new()
            {
                ["model_ids"] = catalog.Models.Select(model => "model/" + model.Id).Order(StringComparer.Ordinal).ToArray(),
                ["part_ids"] = catalog.Parts.Select(part => "part/" + part.Id).Order(StringComparer.Ordinal).ToArray(),
                ["roles"] = catalog.Roles
            });
            return;
        }
        ComputerEntry entry = null;
        if (subjectId.StartsWith("model/", StringComparison.Ordinal)) entry = catalog.Model(subjectId["model/".Length..]);
        if (subjectId.StartsWith("part/", StringComparison.Ordinal)) entry = catalog.Part(subjectId["part/".Length..]);
        if (entry == null)
        {
            result = ModWorldRead.NotFound;
            return;
        }

        var data = new Dict
        {
            ["id"] = subjectId, ["catalog_id"] = entry.Id, ["tech_id"] = entry.Tech,
            ["name"] = entry.Name, ["name_zh"] = entry.Zh, ["name_en"] = entry.En, ["role"] = entry.Role,
            ["historical_year"] = entry.Year, ["historical_sources"] = entry.Source, ["prerequisites"] = entry.Requires,
            ["world_available"] = WorldTechnology.IsAvailable(entry.Tech)
        };
        if (entry.Month is int month) data["historical_month"] = month;
        if (entry is ComputerModel model)
        {
            data["rank"] = model.Rank;
            data["portable"] = model.Portable;
            data["upgradeable"] = model.Upgradeable;
        }
        if (entry is ComputerPart part)
        {
            data["group"] = part.Group;
            data["watts"] = part.Watts;
            data["base_cost"] = part.Cost;
            data["boost"] = part.Boost;
        }
        result = ModWorldRead.Ok("office_computer_catalog", GameMonth, data);
    }
}
