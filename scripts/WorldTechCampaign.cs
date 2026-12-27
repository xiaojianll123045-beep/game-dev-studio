using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class IndustryCampaignData
{
    private WorldTechState _worldTechnology;
    internal WorldTechState WorldTechnology
    {
        get {
            if (_worldTechnology == null) WorldTechnology = new(WorldTechCatalog.PrerequisitesFor);
            return _worldTechnology;
        }
        set {
            _worldTechnology = value;
            Hardware.Engineering.ReadKernelPlugins = () => GameManager.PlayerKernelPlugins(value);
        }
    }
}

public partial class GameManager
{
    internal const string PlayerTechCompany = "player";
    internal WorldTechState WorldTechnology
    {
        get {
            var state = Industry.WorldTechnology;
            state.ReadLicenseMonth ??= () => GameMonth;
            return state;
        }
    }

    internal static string RivalTechCompany(string name) => "studio/" + IndustryReplay.StudioKey(name);

    private void InitializeWorldTechnology()
    {
        WorldTechnology.Record(new("2d_v1", PlayerTechCompany, WorldTechEvidenceKind.Snapshot,
            "opening_snapshot", 0, "opening/player/2d_v1"));
        ProjectDefaultStartChoices(WorldTechnology);
        ApplyClimateOpening(WorldTechnology, _calendar.StartYear);
        RestoreOpeningLiftTechnology(WorldTechnology, _calendar);
        IndustryScenarioMods.ApplyOpeningWorldTechnology(WorldTechnology);
    }

    // Opening choices describe what was already available in the market at month zero.
    // The same receipt IDs project this stock into saves from before choices used the ledger.
    private static void ProjectDefaultStartChoices(WorldTechState state)
    {
        foreach (var definition in WorldTechCatalog.BuiltIn.Definitions.Where(row => row.DefaultStartChoice))
            state.Record(new(definition.Id, null, WorldTechEvidenceKind.Snapshot, "opening_snapshot", 0,
                $"opening/world/{definition.Id}"));
    }

    // Older snapshots omitted the two historical inputs to the first standard retail console.
    // Preserve a save's own evidence whenever the technology has already been established.
    private static void RestoreOpeningConsoleTechnology(WorldTechState state, StudioCalendar calendar)
    {
        if (!calendar.IsIndustry) return;
        foreach (string id in new[] { "device.Home", "media.Cartridge" }) {
            var definition = WorldTechCatalog.BuiltIn.Find(id);
            if (KnownByOpening(definition, calendar.StartYear))
                RecordOpeningTechnology(state, definition, calendar.StartYear);
        }
    }

    private static void RestoreOpeningLiftTechnology(WorldTechState state, StudioCalendar calendar)
    {
        if (!calendar.IsIndustry) return;
        foreach (var definition in WorldTechCatalog.BuiltIn.Definitions.Where(d => d.Domain == "building_transport"))
            if (KnownByOpening(definition, calendar.StartYear))
                RecordOpeningTechnology(state, definition, calendar.StartYear);
    }

    // Only the original opening can supply missing market evidence. Store approvals remain separate.
    private static void RestoreOpeningDigitalCommerce(WorldTechState state, StudioCalendar calendar)
    {
        if (!calendar.IsIndustry) return;
        foreach (string id in new[] { "commerce.digital_payments", "media.Digital" }) {
            var definition = WorldTechCatalog.BuiltIn.Find(id);
            if (KnownByOpening(definition, calendar.StartYear))
                RecordOpeningTechnology(state, definition, calendar.StartYear);
        }
    }

    private static WorldTechState ReadWorldTechnology(JsonElement root, IndustryCampaignData industry, SavedStudioClock clock)
    {
#if DEBUG
        long readStart = StudioSaveLibrary.MeasuringRecoveryValidation ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
#endif
        int currentMonth = clock.Month;
        industry.MigrateCampusLiftPits();
        var legacyKernel = ReadLegacyKernelFlags(root);
        if (root.TryGetProperty("worldTech", out var saved))
        {
#if DEBUG
            long decodeStart = StudioSaveLibrary.MeasuringRecoveryValidation ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            long worldBytes = GC.GetAllocatedBytesForCurrentThread();
            void WorldStep(string stage)
            {
                if (decodeStart == 0) return;
                Godot.GD.Print($"WORLD CHECK {stage} ms={System.Diagnostics.Stopwatch.GetElapsedTime(decodeStart).TotalMilliseconds:F1} MiB={(GC.GetAllocatedBytesForCurrentThread()-worldBytes)/1048576.0:F1}");
                worldBytes = GC.GetAllocatedBytesForCurrentThread();
                decodeStart = System.Diagnostics.Stopwatch.GetTimestamp();
            }
#endif
            var parsed = saved.Deserialize<WorldTechSave>();
#if DEBUG
            if (decodeStart != 0) StudioSaveLibrary.RecoveryWorldTechDecodeMs = System.Diagnostics.Stopwatch.GetElapsedTime(decodeStart).TotalMilliseconds;
            WorldStep("decode");
#endif
            var fixedSave = FixLegacyEngineReceipts(root, parsed, industry);
            var inherited = legacyKernel.HasValue ? LegacyKernelEvidence(industry, currentMonth, legacyKernel.Value) : null;
#if DEBUG
            WorldStep("legacy");
#endif
            // Keep the legacy migration's normalized JSON path. For current saves, validate the
            // original JSON (including duplicate fields) against the object we already decoded.
            var state = ReferenceEquals(parsed, fixedSave)
                ? WorldTechState.FromParsedSave(saved, parsed, WorldTechCatalog.PrerequisitesFor, inherited)
                : WorldTechState.FromSave(JsonSerializer.SerializeToElement(fixedSave), WorldTechCatalog.PrerequisitesFor, inherited);
#if DEBUG
            WorldStep("state");
#endif
            if (state.ToSave().Evidence.Any(row => row.Month > currentMonth))
                throw new JsonException("World technology receipt is from a future month.");
#if DEBUG
            WorldStep("future");
#endif
            ValidateWorldTechCooperation(industry, state, currentMonth);
            ValidateWorldTechReverseEngineering(industry, state, currentMonth);
            ValidateWorldTechPaidLicenses(industry, state, currentMonth);
            ValidateWorldTechPoaching(industry, state, currentMonth);
#if DEBUG
            WorldStep("rights");
#endif
            ValidateRivalResearch(industry, state, currentMonth);
            ValidatePortfolioEvidence(industry, state, currentMonth);
#if DEBUG
            WorldStep("portfolio");
#endif
            if (industry.AnnualHistory == null) RestoreOpeningDigitalCommerce(state, clock.Calendar);
            // Annual saves inherit the public choice catalogue independently of their generated inventions.
            else ProjectDefaultStartChoices(state);
            ValidateAnnualShipmentTechnology(industry, state);
#if DEBUG
            WorldStep("shipment");
#endif
#if DEBUG
            if (readStart != 0) StudioSaveLibrary.RecoveryWorldTechReadMs = System.Diagnostics.Stopwatch.GetElapsedTime(readStart).TotalMilliseconds;
#endif
            return state;
        }
        if (industry.AnnualHistory != null)
            throw new JsonException("Annual world history is missing its world technology ledger.");

        var receipts = new List<WorldTechEvidence>();
        void Inherit(string id, string company, string method) => receipts.Add(new(id, company,
            WorldTechEvidenceKind.Legacy, method, null, $"{method}/{company}/{id}"));

        var research = ReadTechSave(root).Researched;
        foreach (var id in research.Distinct(StringComparer.Ordinal))
            Inherit(id, PlayerTechCompany, "legacy_studio_research");

        if (industry.LoadedSimulation?.Market.Firms is { } firms)
        {
            int i = 0;
            foreach (var row in root.GetProperty("competitors").EnumerateArray())
            {
                string name = row.GetProperty("name").GetString();
                string owner = "studio/" + (industry.Replay?.StudioKeys.GetValueOrDefault(name) ?? name);
                foreach (var (id, acquired) in firms[i++].Technology ?? new Dictionary<string, bool>())
                    if (acquired) Inherit(id, owner, "legacy_studio_technology");
            }
        }
        if (root.TryGetProperty("engines", out var engines))
            foreach (var engine in engines.EnumerateArray())
                foreach (var id in engine.GetProperty("techs").EnumerateArray().Select(item => item.GetString()))
                    if (!receipts.Any(row => row.CompanyId == PlayerTechCompany && row.TechId == id))
                        Inherit(id, PlayerTechCompany, "legacy_applied_engine");
        if (industry.PhysicsBriefDelivered)
            Inherit("physics_v1", PlayerTechCompany, "legacy_physics_brief");
        if (industry.GarageContracts.ScrollingUnlocked)
            Inherit(GarageScrollingTech, PlayerTechCompany, "legacy_scrolling_contract");
        var installed = industry.Campus.Floors.SelectMany(floor => floor.Rooms)
            .Select(slot => CampusFacilityAccess.RequiredTechnology(slot.Room.FacilityId))
            .Where(id => id != null).Distinct(StringComparer.Ordinal);
        foreach (var id in installed)
            Inherit(id, PlayerTechCompany, "legacy_installed_facility");

        var migrated = WorldTechState.FromSave(JsonSerializer.SerializeToElement(new WorldTechSave(1, receipts)),
            WorldTechCatalog.PrerequisitesFor);
        ProjectDefaultStartChoices(migrated);
        ProjectLegacyIndustryWorldTech(migrated, industry, currentMonth, legacyKernel.GetValueOrDefault());
        ProjectLegacyEmpireSoftware(migrated, industry.Empire);
        ProjectLegacyRivalProductTechnology(industry, migrated, currentMonth);
        ValidateWorldTechCooperation(industry, migrated, currentMonth);
        ValidateWorldTechReverseEngineering(industry, migrated, currentMonth);
        ValidateWorldTechPaidLicenses(industry, migrated, currentMonth);
        ValidateWorldTechPoaching(industry, migrated, currentMonth);
        ValidateRivalResearch(industry, migrated, currentMonth);
        ValidatePortfolioEvidence(industry, migrated, currentMonth);
        RestoreOpeningConsoleTechnology(migrated, clock.Calendar);
        RestoreOpeningLiftTechnology(migrated, clock.Calendar);
        RestoreOpeningDigitalCommerce(migrated, clock.Calendar);
#if DEBUG
        if (readStart != 0) StudioSaveLibrary.RecoveryWorldTechReadMs = System.Diagnostics.Stopwatch.GetElapsedTime(readStart).TotalMilliseconds;
#endif
        return migrated;
    }
}
