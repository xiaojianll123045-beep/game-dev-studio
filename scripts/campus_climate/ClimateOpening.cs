using System;
using System.Collections.Generic;
using System.Globalization;

public partial class GameManager
{
    private static void ApplyClimateOpening(WorldTechState state, int year)
    {
        var stock = ThermalData.Read<Dictionary<string,string[]>>("opening_hvac.json");
        if (!stock.TryGetValue(year.ToString(CultureInfo.InvariantCulture), out var technologies)) return;
        foreach (var id in technologies)
        {
            var definition = WorldTechCatalog.BuiltIn.Find(id);
            if (definition == null) continue;
            // Share the identical evidence ID and source with the §2 opening loader.
            state.Record(new(id,null,WorldTechEvidenceKind.Snapshot,definition.Source,0,FormattableString.Invariant($"world_start/{year}/{id}")));
        }
    }
}
