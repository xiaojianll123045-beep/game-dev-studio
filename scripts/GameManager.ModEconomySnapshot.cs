using System;
using System.Linq;
using Dict = Godot.Collections.Dictionary;

public partial class GameManager
{
    partial void ReadModEconomySnapshot(string subjectId, ref ModWorldRead result)
    {
        if (!HasIndustryCampaign) return;
        string[] regions = Enum.GetNames<WorldEconomy.Area>();
        if (subjectId.Length != 0 && !regions.Contains(subjectId, StringComparer.Ordinal))
        {
            result = ModWorldRead.NotFound;
            return;
        }
        if (Industry.Economy?.Published?.Next is not { } world)
        {
            result = ModWorldRead.NotReady;
            return;
        }
        if (subjectId.Length == 0)
        {
            result = ModWorldRead.Ok("world_economy", world.Closed, new() { ["region_ids"] = regions });
            return;
        }
        string indicators = PublishedEconomicIndicators(subjectId);
        result = indicators == "{}" ? ModWorldRead.NotFound : ModWorldRead.Ok("world_economy", world.Closed,
            new Dict { ["region_id"] = subjectId, ["indicators_json"] = indicators });
    }
}
