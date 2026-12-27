using System;
using System.Linq;
using Godot;
using Dict = Godot.Collections.Dictionary;
using Rows = Godot.Collections.Array<Godot.Collections.Dictionary>;

public partial class GameManager
{
    partial void ReadModOpeningSnapshot(string subjectId, ref ModWorldRead result)
    {
        if (_opening is not { } choice || OpeningSnapshot is not { } opening) return;
        string regionId = subjectId.Length == 0 ? choice.Region : subjectId;
        var region = opening.Regions.FirstOrDefault(row => row.Id == regionId);
        if (region == null)
        {
            result = ModWorldRead.NotFound;
            return;
        }

        var observations = new Dict();
        foreach (var (id, row) in region.Observations.OrderBy(item => item.Key, StringComparer.Ordinal))
            observations[id] = new Dict { ["area"] = row.Area, ["year"] = row.Year, ["value"] = row.Value, ["source"] = row.Source };
        var sourceMetrics = new Dict();
        if (region.Data is { } metrics)
        {
            foreach (var (id, metric) in metrics.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                sourceMetrics[id] = new Dict
                {
                    ["value"] = metric.Value is double value ? (Variant)value : default,
                    ["unit"] = metric.Unit, ["status"] = metric.Status, ["estimated"] = metric.IsEstimate,
                    ["area"] = metric.Area, ["year"] = metric.Year is int year ? (Variant)year : default,
                    ["sources"] = metric.Sources, ["note_en"] = metric.NoteEn, ["note_zh"] = metric.NoteZh
                };
            }
        }
        var assets = new Rows();
        foreach (var asset in opening.Assets.OrderBy(row => row.Id, StringComparer.Ordinal))
        {
            var entry = new Dict { ["id"] = asset.Id, ["year"] = asset.Year, ["source"] = asset.Source };
            if (asset.Month is int month) entry["month"] = month;
            assets.Add(entry);
        }
        var seededTechIds = WorldTechnology.Snapshot()
            .Where(row => row.Kind == WorldTechEvidenceKind.Snapshot && row.Month == 0)
            .Select(row => row.TechId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        result = ModWorldRead.Ok("world_opening", 0, new()
        {
            ["opening_schema"] = opening.Schema, ["year"] = choice.Year, ["as_of"] = opening.AsOf,
            ["future"] = opening.Future, ["home_region_id"] = choice.Region,
            ["initial_cash"] = choice.Capital, ["standard_initial_cash"] = choice.Standard,
            ["custom_capital"] = choice.Custom, ["opening_source"] = opening.Source,
            ["economic_source"] = opening.EconomicSource, ["technology_ids"] = opening.Technology,
            ["seeded_technology_ids"] = seededTechIds,
            ["assets"] = assets, ["region_ids"] = opening.Regions.Select(row => row.Id).ToArray(),
            ["region"] = new Dict
            {
                ["id"] = region.Id, ["standard_cash"] = region.StandardCash,
                ["market_millions"] = region.MarketMillions, ["labor_index"] = region.LaborIndex,
                ["piracy_index"] = region.PiracyIndex, ["grid_index"] = region.GridIndex,
                ["chip_cost_factor"] = region.ChipCostFactor, ["extra_chip_months"] = region.ExtraChipMonths,
                ["hemisphere"] = region.Hemisphere, ["source"] = region.Source,
                ["observations"] = observations, ["pending"] = region.Pending,
                ["source_metrics"] = sourceMetrics,
                ["commercial_electricity_cny"] = region.CommercialElectricityCny is double tariff ? (Variant)tariff : default
            }
        });
    }
}
