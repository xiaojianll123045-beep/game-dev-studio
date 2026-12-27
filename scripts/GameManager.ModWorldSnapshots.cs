using System;
using System.Linq;
using Godot.Collections;

public partial class GameManager
{
    internal ModWorldRead ReadModWorldSnapshot(string domain, string subjectId)
    {
        if (!_careerInitialized) return ModWorldRead.NotReady;
        var result = ModWorldRead.Unavailable;
        switch (domain)
        {
            case "world_tech": return ReadModWorldTechnology(subjectId);
            case "career_calendar": return ReadModCareerCalendar(subjectId);
            case "basic_insurance": return ReadModBasicInsurance(subjectId);
            case "opening": ReadModOpeningSnapshot(subjectId, ref result); break;
            case "climate": ReadModClimateSnapshot(subjectId, ref result); break;
            case "economy": ReadModEconomySnapshot(subjectId, ref result); break;
            case "insurance": ReadModInsuranceSnapshot(subjectId, ref result); break;
            case "workstation": ReadModWorkstationCatalog(subjectId, ref result); break;
            case "building_preset": ReadModBuildingPresetCatalog(subjectId, ref result); break;
        }
        return result;
    }

    // Implement each projection in its own GameManager partial once the chapter exposes its source.
    partial void ReadModOpeningSnapshot(string subjectId, ref ModWorldRead result);
    partial void ReadModClimateSnapshot(string subjectId, ref ModWorldRead result);
    partial void ReadModEconomySnapshot(string subjectId, ref ModWorldRead result);
    partial void ReadModInsuranceSnapshot(string subjectId, ref ModWorldRead result);
    partial void ReadModWorkstationCatalog(string subjectId, ref ModWorldRead result);
    partial void ReadModBuildingPresetCatalog(string subjectId, ref ModWorldRead result);

    private ModWorldRead ReadModCareerCalendar(string subjectId)
    {
        if (subjectId.Length != 0) return ModWorldRead.NotFound;
        return ModWorldRead.Ok("career_calendar", GameMonth, new()
        {
            ["start_year"] = CampaignStartYear,
            ["year"] = IndustryYear,
            ["kind"] = HasIndustryCampaign ? "industry" : "legacy"
        });
    }

    private ModWorldRead ReadModWorldTechnology(string id)
    {
        const string source = "world_tech_state";
        var state = WorldTechnology;
        if (id.Length == 0)
        {
            var ids = WorldTechCatalog.BuiltIn.Definitions.Select(definition => definition.Id)
                .Concat(TechTreeData.AllTech.Keys.Where(key => TechTreeData.ModPrerequisites(key) != null))
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            return ModWorldRead.Ok(source, GameMonth, new() { ["ids"] = ids });
        }

        var prerequisites = WorldTechCatalog.PrerequisitesFor(id);
        var evidence = state.FirstEvidence(id);
        if (prerequisites == null && evidence == null) return ModWorldRead.NotFound;
        var data = new Dictionary
        {
            ["id"] = id,
            ["known"] = prerequisites != null,
            ["prerequisites"] = prerequisites?.ToArray() ?? System.Array.Empty<string>(),
            ["available"] = state.IsAvailable(id),
            ["player_has_acquired"] = state.HasAcquired(PlayerTechCompany, id),
            ["player_can_use"] = state.CanUse(PlayerTechCompany, id)
        };
        if (WorldTechCatalog.BuiltIn.Find(id) is { } definition)
        {
            data["tech_domain"] = definition.Domain;
            data["historical_source"] = definition.Source;
            data["loc_key"] = definition.LocKey;
            if (definition.HistoricalYear is int year) data["historical_year"] = year;
            if (definition.HistoricalMonth is int month) data["historical_month"] = month;
        }
        if (evidence != null)
        {
            var origin = new Dictionary
            {
                ["evidence_id"] = evidence.EvidenceId,
                ["kind"] = evidence.Kind.ToString(),
                ["source"] = evidence.Source
            };
            if (evidence.CompanyId is { } companyId) origin["company_id"] = companyId;
            if (evidence.SourceCompanyId is { } sourceCompanyId) origin["source_company_id"] = sourceCompanyId;
            if (evidence.Month is int month) origin["month"] = month;
            data["origin"] = origin;
        }
        return ModWorldRead.Ok(source, GameMonth, data);
    }

    private ModWorldRead ReadModBasicInsurance(string id)
    {
        if (id.Length != 0 && id is not ("legal" or "cyber")) return ModWorldRead.NotFound;
        if (ResMgr is not { } resource) return ModWorldRead.NotReady;
        var policies = new Dictionary();
        if (id.Length == 0 || id == "legal")
            AddPolicy("legal", resource.HasLegalInsurance, resource.LegalInsuranceExpiryMonth);
        if (id.Length == 0 || id == "cyber")
            AddPolicy("cyber", resource.HasCyberInsurance, resource.CyberInsuranceExpiryMonth);
        return ModWorldRead.Ok("resource_manager", GameMonth, new() { ["policies"] = policies });

        void AddPolicy(string policyId, bool active, int expiry)
        {
            var policy = new Dictionary { ["active"] = active };
            if (active) policy["expiry_month"] = expiry;
            policies[policyId] = policy;
        }
    }
}
