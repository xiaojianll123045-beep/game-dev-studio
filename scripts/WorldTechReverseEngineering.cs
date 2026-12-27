using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData
{
    public List<WorldTechTeardownOrder> TeardownOrders { get; set; } = new();
}

// A paid sample remains in the lab even if the maker goes out of business or replaces the model.
public sealed record WorldTechTeardownOrder(
    [property: JsonRequired] string SourceCompanyId, [property: JsonRequired] int ModelQuarter,
    [property: JsonRequired] string TechId, [property: JsonRequired] int FirstShipment,
    [property: JsonRequired] int OrderedMonth, [property: JsonRequired] int DueMonth,
    [property: JsonRequired] float Fee, [property: JsonRequired] double Grade,
    [property: JsonRequired] int? CompletedMonth)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string Buyer { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string SampleKind { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool AcquiredHardwareSample { get; init; }
    [JsonIgnore] public string CompanyId => Buyer ?? GameManager.PlayerTechCompany;
    [JsonIgnore] public string SourceKind => SampleKind ?? "hardware";
}

public partial class GameManager
{
    private const string RivalProductSource = "shipped_product";
    private const string TeardownSource = "reverse_engineering";

    private static string ProductReceiptId(string company, int quarter) =>
        FormattableString.Invariant($"product/{company}/{quarter}");

    private static IEnumerable<string> RivalProductTechnologies(IndustryHardwareBlueprint board) => ShippedHardwareTechnologies(board);

    private static void RecordRivalOutput(WorldTechState state, IndustryHardwareBlueprint board, string company,
        int month, string receipt, double? productionGrade = null) =>
        RecordShippedHardwareEvidence(state, board, company, month, receipt, productionGrade);

    // The factory clears the NRE quote after verification and stamps the governance board's
    // launch quarter only after payment and successful stepping. Public news is a rolling log.
    internal void RecordValidatedRivalMask(IndustryRivalFirm firm, IndustryHardwareProduct model)
    {
        if (model == null || firm.ModelQuarter != RivalQuarter || model.Id != firm.ModelQuarter + 1 ||
            model.RespinDue != 0 || model.OriginalMaskNre != 0 || model.LaunchMonth > GameMonth ||
            model.Blueprint is not { Asic: true } || firm.Manufacturing?.Models.Contains(model) != true ||
            firm.ModelBlueprints.GetValueOrDefault(firm.ModelQuarter) != model.Blueprint || !ValidHardwareBlueprint(model.Blueprint)) return;
        var job = firm.Manufacturing.Mask;
        bool funded = job is { Funded: true, Nre: > 0 } && double.IsFinite(job.Nre) && ReferenceEquals(job.Product, model);
        if (!funded && BoardFor(CompetitorCompanyId(firm.Name))?.LaunchQuarter != firm.ModelQuarter) return;
        string company = RivalTechCompany(firm.Name);
        string receipt = FormattableString.Invariant($"mask/{company}/{firm.ModelQuarter}/{model.Blueprint.MaskRevision}");
        if (model.MaskResearchProjectId is {} projectId) {
            // Only the live factory transition still holds this very funded job. Later observation is read-only.
            var study = ResearchBook.Projects[projectId];
            if (!funded || study.Status != "active" || study.CompanyId != company || study.TechId != "hardware_design" ||
                !study.Payments.Exists(p => p.Purpose == "nre" && p.Charge > 0) ||
                BoardFor(study.LegalCompanyId)?.PendingMaskResearch?.ProjectId != projectId) return;
            receipt = projectId + "/discovery";
            WorldTechnology.Record(new(study.TechId, company, WorldTechEvidenceKind.Actual, "ai_research", GameMonth, receipt));
            study.Complete(GameMonth, receipt);
            return;
        }
        // NRE pays for a custom hardware design. Bundled third-party software confers no authorship rights.
        if (!WorldTechnology.ToSave().Evidence.Any(r => r.TechId == "hardware_design" && r.EvidenceId == receipt))
            WorldTechnology.Record(new("hardware_design", company, WorldTechEvidenceKind.Actual, "ai_research", GameMonth, receipt));
    }

    private void ObserveValidatedRivalMasks()
    {
        foreach (var firm in MarketRivals.Firms) {
            if (firm.ModelQuarter != RivalQuarter || firm.Manufacturing == null) continue;
            var model = firm.Manufacturing.Models.Find(p => p.Id == firm.ModelQuarter + 1 && p.LaunchMonth <= GameMonth);
            if (model != null) RecordValidatedRivalMask(firm, model);
        }
    }

    private static bool HasRivalSample(IndustryRivalFirm firm, int quarter, int month, out IndustryRivalModel sale,
        out IndustryHardwareBlueprint board)
    {
        sale = firm.ShippedModels.GetValueOrDefault(quarter);
        board = firm.ModelBlueprints.GetValueOrDefault(quarter);
        return ValidRivalSample(quarter, month, sale, board);
    }

    private static bool TryPlayerTeardownSample(IndustryCampaignData data, IndustryHardwareProduct product, int month,
        out int first, out IndustryHardwareBlueprint board)
    {
        first = -1;
        board = null;
        if (product?.FirstSale is not { Units: > 0, Month: >= 0 } sale || sale.Month < product.LaunchMonth ||
            sale.Month > month || sale.Units > product.ShippedUnits) return false;
        var shippedDesign = product.Blueprint;
        if (data.Archive.Devices.TryGetValue(product.Id, out var archived)) {
            if (archived.Month != sale.Month || archived.Units != sale.Units || archived.Name != product.Name) return false;
            shippedDesign = archived.Design;
        }
        if (!ValidHardwareBlueprint(shippedDesign)) return false;
        first = sale.Month;
        board = shippedDesign;
        return true;
    }

    private static bool ValidRivalSample(int quarter, int month, IndustryRivalModel sale, IndustryHardwareBlueprint board) =>
        quarter >= 0 && sale is { TotalShipped: > 0, FirstShipment: >= 0 } && quarter <= sale.FirstShipment / 3 &&
            sale.FirstShipment <= month && ValidHardwareBlueprint(board) && (sale.Medium == null || sale.Medium == board.Medium);

    private static bool ConfirmHouseholdRivalMask(IndustryRivalFirm firm, int quarter, int month, IndustryHardwareBlueprint sold = null)
    {
        var sale = firm.ShippedModels.GetValueOrDefault(quarter);
        var board = StoredRivalBlueprint(firm, quarter);
        if (!ValidRivalSample(quarter, month, sale, board) || sale.Players <= 0 || !UsesHouseholdDisplay(board) ||
            sold != null && (sale.FirstShipment != month || (sold with { Price = board.Price }) != board)) return false;
        var product = firm.Manufacturing?.Models.Find(p => p.Id == quarter + 1);
        if (product != null && (product.LaunchMonth > sale.FirstShipment || (product.Blueprint with { Price = board.Price }) != board)) return false;
        // The installed-base calculation reads the model catalogue. Repair a missing entry
        // only from a matching physical factory model and a dated sell-through record.
        firm.ModelBlueprints.TryAdd(quarter, board);
        return true;
    }

    private void RecordShippedRivalTechnology(string id, string supplier, int firstShipment, IndustryHardwareBlueprint sold)
    {
        if (firstShipment != GameMonth || !id.StartsWith(supplier + "/", StringComparison.Ordinal) ||
            !int.TryParse(id.AsSpan(supplier.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int quarter) ||
            FindRivalFirm(supplier) is not {} firm) return;
        bool household = ConfirmHouseholdRivalMask(firm, quarter, GameMonth, sold);
        if (!HasRivalSample(firm, quarter, GameMonth, out var sale, out var board) ||
            sale.FirstShipment != firstShipment || (sold with { Price = board.Price }) != board) return;
        if (DmFirmHouseholdDesktop(board) && OpenDmFirmCapacity != null && !WorldTechnology.IsAvailable(DmFirmDesktopFormTech) &&
            (firm.Manufacturing?.Models.Find(model => model.Id == quarter + 1) is not { } verified ||
             !CanUseValidatedDmDesktop(firm, verified.Blueprint))) {
            ObserveDmFirmDesktop(firm, "shipment-missing-validated-design");
            return;
        }
        if (quarter == firm.ModelQuarter && firm.Manufacturing?.Models.Find(p => p.Id == quarter + 1) is {} product)
            RecordValidatedRivalMask(firm, product);
        string company = RivalTechCompany(supplier);
        var productionGrade = firm.Manufacturing?.Models.Find(p => p.Id == quarter + 1)?.TechRestorationGrade;
        RecordRivalOutput(WorldTechnology, board, company, firstShipment, ProductReceiptId(company, quarter), productionGrade);
        if (household)
            foreach (var shipment in RivalHouseholdShipments(sale, board, company, quarter)) RecordHouseholdHd(WorldTechnology, shipment);
    }

    // Use the detached save's stable-name table. The live game can belong to another campaign during load.
    private static string SavedRivalTechCompany(IndustryCampaignData data, string name) =>
        "studio/" + (data.Replay?.StudioKeys.GetValueOrDefault(name) ?? name);

    internal static void ProjectLegacyRivalProductTechnology(IndustryCampaignData data, WorldTechState state, int month)
    {
        var sales = from firm in data.Rivals.Firms
                    from pair in firm.ShippedModels
                    where HasRivalSample(firm, pair.Key, month, out _, out _) || ConfirmHouseholdRivalMask(firm, pair.Key, month)
                    let company = SavedRivalTechCompany(data, firm.Name)
                    select (firm, quarter: pair.Key, pair.Value.FirstShipment, company);
        foreach (var s in sales.OrderBy(x => x.FirstShipment).ThenBy(x => x.company, StringComparer.Ordinal).ThenBy(x => x.quarter))
            RecordRivalOutput(state, s.firm.ModelBlueprints[s.quarter], s.company, s.FirstShipment,
                ProductReceiptId(s.company, s.quarter), s.firm.Manufacturing?.Models.Find(p => p.Id == s.quarter + 1)?.TechRestorationGrade);
    }

    private static void RestoreHouseholdHdShipments(IndustryCampaignData data, WorldTechState state, int month)
    {
        // This detached load step runs on both the ledger and pre-ledger save paths.
        ValidateReverseEngineeringPayments(data, month);
        IEnumerable<HouseholdShipment> Shipments()
        {
            foreach (var product in data.Hardware.Products) {
                if (PlayerHouseholdShipment(product, product.FirstSale, month) is {} first) yield return first;
                if (product.LastSale.Month != product.FirstSale?.Month &&
                    PlayerHouseholdShipment(product, product.LastSale, month) is {} last) yield return last;
            }
            foreach (var firm in data.Rivals.Firms) {
                string company = SavedRivalTechCompany(data, firm.Name);
                foreach (int quarter in firm.ShippedModels.Keys)
                    if (ConfirmHouseholdRivalMask(firm, quarter, month))
                        foreach (var shipment in RivalHouseholdShipments(firm.ShippedModels[quarter], firm.ModelBlueprints[quarter], company, quarter))
                            yield return shipment;
            }
        }
        foreach (var shipment in Shipments().OrderBy(s => s.Month).ThenBy(s => s.Company, StringComparer.Ordinal)
                     .ThenBy(s => s.Receipt, StringComparer.Ordinal))
            RecordHouseholdHd(state, shipment);
    }
}
