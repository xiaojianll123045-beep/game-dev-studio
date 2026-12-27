using Godot.Collections;
using System.Linq;

public partial class ModBridge
{
    public string industry_economy_indicators(string region) => _gm?.PublishedEconomicIndicators(region) ?? "{}";
    public Dictionary industry_campus_summary() => _gm?.ReadModCampus() ?? new();

    public Array<Dictionary> industry_competitors() =>
        _gm?.ReadModIndustryCompetitors() ?? new();

    public Dictionary industry_runtime_fee_preview(int engine_slot)
    {
        if (_gm?.HasIndustryCampaign != true || (uint)engine_slot >= (uint)_gm.Engines.Count)
            return new();

        var quote = _gm.PreviewRuntimeFee(_gm.Engines[engine_slot]);
        return new()
        {
            ["engine_slot"] = engine_slot,
            ["can_apply"] = quote.Customers > 0,
            ["customer_count"] = quote.Customers,
            ["active_installs"] = quote.Installs,
            ["amount"] = quote.Amount
        };
    }

    public Dictionary industry_runtime_fee_receipt()
    {
        if (_gm?.RuntimeFeeReceipt is not { } receipt) return new();
        return new()
        {
            ["event_id"] = EngineRuntimeFeeEvent.Id,
            ["month"] = receipt.Month,
            ["engine_slot"] = receipt.EngineSlot,
            ["active_installs"] = receipt.ActiveInstalls,
            ["amount"] = receipt.Amount,
            ["affected_company_ids"] = (int[])receipt.AffectedCompanyIds.Clone(),
            ["published"] = receipt.Published
        };
    }

    public Dictionary industry_exploration_quotas() =>
        _gm?.ReadModIndustryExploration() ?? new();
}

public partial class GameManager
{
    internal Dictionary ReadModCampus()
    {
        if (!HasIndustryCampaign) return new();
        var owners = Estate.Floors.Select(f => f.Division).Where(owner => owner != CampusEstate.Vacant)
            .Concat(Empire.Divisions.Select(CampusOwner)).Append("Studio").Distinct().Order(System.StringComparer.Ordinal).ToArray();
        var departments = new Dictionary();
        foreach (string owner in owners) departments[owner] = DivisionSummary(owner, null);

        var regions = new Dictionary();
        var hubs = Empire.Divisions.SelectMany(d => d.Hubs).Append("NA").Concat(Estate.Floors.Select(f => f.Region)).ToHashSet();
        foreach (var region in EmpireRules.Value.Regions.Where(r => hubs.Contains(r.Id)))
        {
            var floors = Estate.Floors.Where(f => f.Region == region.Id).ToArray();
            var totals = CampusStats(null, region.Id);
            var allocations = new Dictionary();
            foreach (string owner in owners.Where(owner => floors.Any(f => f.Division == owner)
                || Empire.Divisions.Any(d => CampusOwner(d) == owner && d.Hubs.Contains(region.Id))))
                allocations[owner] = DivisionSummary(owner, region.Id);
            bool owned = floors.Any(f => f.Owned), leased = floors.Any(f => f.Id != 1 && !f.Owned);
            bool heritage = Estate.HeritageFloor > 0 && floors.Any(f => f.Id == Estate.HeritageFloor);
            regions[region.Id] = new Dictionary
            {
                ["company_id"] = 0, ["region_id"] = region.Id, ["floor_count"] = floors.Length,
                ["ownership_type"] = owned && leased ? "MIXED_TENURE" : owned ? "OWNED_CAMPUS" : leased ? "LEASED" : floors.Length > 0 ? "FOUNDING_GARAGE" : "UNDEVELOPED",
                ["total_seat_capacity"] = totals.Seats, ["division_seat_allocations"] = allocations,
                ["amenity_score"] = totals.Amenity, ["has_heritage_garage_museum"] = heritage,
                ["landmark_rep_bonus"] = heritage ? System.Math.Min(CR.MaxLandmarkRep, CR.LandmarkRep) : 0,
                ["monthly_rent_opex_usd"] = floors.Sum(f => f.MonthlyRent(CR, GameMonth)),
                ["monthly_amenity_opex_usd"] = totals.AmenityUpkeep, ["monthly_facilities_opex_usd"] = totals.Upkeep,
                ["real_estate_book_nav_usd"] = floors.Sum(f => f.RealEstateNav(CR, GameMonth)) + Estate.Sites(region.Id).Sum(s=>s.Land+s.Assets.Values.Where(a=>a.Life==CR.ShellLife).Sum(a=>a.Book(GameMonth))),
                ["monthly_campus_depreciation_usd"] = Estate.MonthlyDepreciation(CR, GameMonth, region.Id)
            };
        }
        return new() { ["preferred_build_freedom_tier"] = Estate.PreferredTier.ToString(), ["floor_count"] = Estate.Floors.Count,
            ["book_nav"] = Estate.Book(CR,GameMonth), ["regions"] = regions, ["divisions"] = departments };

        Dictionary DivisionSummary(string owner, string region)
        {
            var stats = CampusStats(owner, region);
            return new() { ["seats"] = stats.Seats, ["lab_infra"] = stats.Lab, ["crowding_ratio"] = stats.Crowding,
                ["collaboration_ratio"] = stats.Collaboration, ["amenity_score"] = stats.Amenity, ["monthly_upkeep"] = stats.Upkeep,
                ["connectivity_factor"] = Estate.Connectivity(CR, owner, CampusPeer(owner), region) };
        }
    }

    internal Array<Dictionary> ReadModIndustryCompetitors()
    {
        var rows = new Array<Dictionary>();
        if (!HasIndustryCampaign || Industry.Population == null) return rows;
        // Active is kept in legal company ID order by the population system.
        foreach (var company in Industry.Population.Active)
        {
            if (company.Id <= 0) continue;
            var row = new Dictionary
            {
                ["company_id"] = company.Id,
                ["name"] = company.Name,
                ["tier"] = (int)company.Tier,
                ["archetype"] = CompetitorPopulationSpecies(company.Id)?.ToString() ?? "",
                ["strategy_month_phase"] = company.Id % 3
            };
            if (RivalStudio(company.Name) is { IsOperating: true } studio && studio.Payroll?.Offices is {} offices) {
                var leases = new Array<Dictionary>();
                foreach (var lease in offices) leases.Add(new() {
                    ["region"] = lease.Region ?? "", ["tier"] = lease.Tier.ToString(), ["units"] = lease.Units,
                    ["signed_month"] = lease.SignedMonth, ["capacity"] = lease.Seats, ["area_m2"] = (double)lease.Area,
                    ["monthly_rent"] = (double)lease.ExactRent
                });
                row["office_leases"] = leases;
                row["office_capacity"] = studio.OfficeSeats.Value;
                row["office_monthly_rent"] = (double)offices.Sum(l => l.ExactRent);
            }
            rows.Add(row);
        }
        return rows;
    }

    internal Dictionary ReadModIndustryExploration()
    {
        if (!HasIndustryCampaign) return new();

        bool locked = IndustryExplorationKpiLocked;
        var divisions = new Dictionary();
        foreach (var division in Empire.Divisions)
        {
            var details = new Dictionary
            {
                ["configured"] = division.Quota,
                ["effective"] = System.Math.Min(division.Quota, LeadershipQuotaCap)
            };
            divisions[CampusOwner(division)] = details;
            if (Empire.Find(division.Kind) == division) divisions[division.Kind.ToString()] = details;
        }
        var studio = new Dictionary();
        foreach (var department in System.Enum.GetValues<IndustryDepartment>())
            studio[department.ToString()] = StudioExplorationQuota(department);

        return new()
        {
            ["board_kpi_locked"] = locked,
            ["cap"] = LeadershipQuotaCap,
            ["divisions"] = divisions,
            ["studio"] = studio
        };
    }
}
