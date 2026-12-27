#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class AtlasRegionsEquipmentProbe : Node
{
    public override void _Ready()
    {
        try
        {
            Loc.Init();
            var game = new GameManager();
            try { game.CheckAtlasEquipmentRegions(); }
            finally { AtlasDetachedGameCleanup.Free(game); }
            GD.Print("ATLAS_REGIONS_EQUIPMENT PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"ATLAS_REGIONS_EQUIPMENT FAIL {error}");
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    internal void CheckAtlasEquipmentRegions()
    {
        _calendar = new(0, 0, 1980, StudioScenarioKind.Industry);
        GameMonth = 0;
        RequireEquipmentRegion(EconomicRegionCatalog.ActiveIds.Count == 16, "active region count");
        foreach (string region in EconomicRegionCatalog.ActiveIds.Append(EconomicRegionCatalog.LegacyEmergingId))
        {
            string legacy = EconomicRegionCatalog.LegacyId(region);
            var legacyQuote = PreviewEquipmentExport("NA", legacy, 2);
            var quote = PreviewEquipmentExport("NA", region, 2);
            RequireEquipmentRegion(quote.Available && quote.Destination == region &&
                quote.CustomsMonths == legacyQuote.CustomsMonths && quote.PermitMonths == 0, $"equipment route {region}");
            RequireEquipmentRegion(EquipmentRuleForRegion(region) == ToolRules.Regions[legacy], $"auction terms {region}");
            RequireEquipmentRegion(RegionalWaferBid(4, IndustryYear, region) == RegionalWaferBid(4, IndustryYear, legacy),
                $"wafer bid {region}");

            var state = new IndustryCampaignData
            {
                LastMonth = 0,
                RivalResourceOrders = new(1, IndustryYear, [new(1, "Probe Rival", region, 2, 1000)], [])
            };
            ValidateIndustryRivalResourceOrders(state);
        }

        RequireEquipmentRegion(!PreviewEquipmentExport("NA", "unknown", 2).Available, "unknown destination");
        var invalid = new IndustryCampaignData
        {
            LastMonth = 0,
            RivalResourceOrders = new(1, IndustryYear, [new(1, "Probe Rival", "unknown", 2, 1000)], [])
        };
        try
        {
            ValidateIndustryRivalResourceOrders(invalid);
            throw new InvalidOperationException("unknown queued bid destination was accepted");
        }
        catch (JsonException) { }
        CheckAtlasRivalFabRegions();

        GameMonth = (1995 - 1980) * 12;
        foreach (string region in EconomicRegionCatalog.EmergingIds.Append(EconomicRegionCatalog.LegacyEmergingId))
        {
            var restricted = PreviewEquipmentExport("NA", region, 3);
            RequireEquipmentRegion(restricted is { Available: true, PermitMonths: 3, PermitFee: 10000m }, $"NA permit {region}");
            RequireEquipmentRegion(PreviewEquipmentExport("EU", region, 3).PermitMonths == 0, $"early EU route {region}");
            RequireEquipmentRegion(PreviewEquipmentExport("NA", region, 2).PermitMonths == 0, $"lower tier {region}");
        }
        GameMonth = (1996 - 1980) * 12;
        RequireEquipmentRegion(PreviewEquipmentExport("EU", "CAS", 3) is { Available: true, PermitMonths: 2, PermitFee: 8000m },
            "EU permit effective date");
        GameMonth = (2022 - 1980) * 12;
        RequireEquipmentRegion(!PreviewEquipmentExport("NA", "EA", 3).Available &&
            PreviewEquipmentExport("EU", "EA", 3).Available, "source-specific export denial");
    }

    private void CheckAtlasRivalFabRegions()
    {
        const string name = "Atlas Foundry";
        const string activeHub = "CAS";
        var firm = new IndustryRivalFirm { Name = name };
        MarketRivals.Firms.Add(firm);
        var fab = new EmpireDivision { Kind = EmpireKind.Fab, Hub = activeHub };
        var company = new CompetitorLegalCompany { Id = 1, Name = name, Divisions = [fab] };
        Population.Active.Add(company);
        IndexPopulationCompany(company);
        RequireEquipmentRegion(EquipmentRivalRegion(name) == activeHub, "active rival fab without an installation receipt");

        fab.Hub = "unknown";
        firm.EmpireHoldings.Add(new(EmpireKind.Fab, 0, 0, 0, 0, 0) { FabRegion = activeHub });
        RequireEquipmentRegion(EquipmentRivalRegion(name) == activeHub, "acquired rival fab without an installation receipt");
        firm.EmpireHoldings.Add(new(EmpireKind.Fab, 1, 0, 0, 0, 0) { FabRegion = EconomicRegionCatalog.LegacyEmergingId });
        RequireEquipmentRegion(EquipmentRivalRegion(name) == EconomicRegionCatalog.LegacyEmergingId, "legacy rival fab holding");

        firm.EmpireHoldings.Clear();
        firm.DivestedLines.Add(new IndustryHardwareLine { CapitalId = 1 });
        Engineering.EquipmentAuctions.Add(new HardwareEquipmentAuction
        {
            Bids = [new() { InstalledLineId = 1, Installed = 0, Result = EquipmentBidResult.Installed, Region = "EU" }]
        });
        RequireEquipmentRegion(EquipmentRivalRegion(name) == "EU", "installed factory receipt fallback");
        fab.Hub = activeHub;
        RequireEquipmentRegion(EquipmentRivalRegion(name) == activeHub, "current fab takes priority over the installed receipt");
    }

    private static void RequireEquipmentRegion(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif
