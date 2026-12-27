using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    internal static void ValidateWorldTechReverseEngineering(IndustryCampaignData data, WorldTechState state, int month)
    {
        RestorePlayerHardwareShipmentEvidence(data, state, month);
        RestoreHouseholdHdShipments(data, state, month);
        ValidateSoftwareSamples(data, state, month);
        var orders = data.TeardownOrders ?? throw new JsonException("Missing reverse-engineering order book");
        var completed = new Dictionary<(string Company, string Technology), WorldTechTeardownOrder>();
        var seen = new HashSet<(string Company, string Technology)>();
        var makers = data.Rivals.Firms.ToDictionary(f => SavedRivalTechCompany(data, f.Name), StringComparer.Ordinal);
        var settlements = state.ToSave().Evidence.Where(r => r.Source is TeardownSource or RestorationSource)
            .ToDictionary(r => (r.TechId, r.EvidenceId));
        foreach (var order in orders) {
            if (order == null || !ValidReverseEngineeringCompany(order.CompanyId) || !ValidReverseEngineeringCompany(order.SourceCompanyId) ||
                order.CompanyId == order.SourceCompanyId || string.IsNullOrWhiteSpace(order.TechId) ||
                !seen.Add((order.CompanyId, order.TechId)) || order.SourceKind is not ("hardware" or "software") ||
                order.ModelQuarter < 0 || order.FirstShipment < 0 || order.OrderedMonth < order.FirstShipment ||
                order.OrderedMonth > month || !ValidCompletion(order.DueMonth, order.CompletedMonth, month) ||
                !float.IsFinite(order.Fee) || order.Fee <= 0 || !double.IsFinite(order.Grade) || order.Grade is <= 0 or >= 1 ||
                !IsShipmentReceipt(state.Receipt(order.TechId, TeardownSampleReceiptId(order)),
                    order.SourceCompanyId, order.FirstShipment, order.SourceKind))
                throw new JsonException("Invalid reverse-engineering sample or paid order");
            if (order.AcquiredHardwareSample && (order.SourceKind != "hardware" ||
                !makers.TryGetValue(order.SourceCompanyId, out var acquired) || !acquired.AcquiredPlayerHardware ||
                acquired.Manufacturing.Models.Find(product => product.Id == order.ModelQuarter) is not { } model ||
                model.FirstSale?.Month != order.FirstShipment || !RivalProductTechnologies(model.Blueprint).Contains(order.TechId, StringComparer.Ordinal)))
                throw new JsonException("Invalid acquired reverse-engineering sample");
            if (!order.AcquiredHardwareSample && order.SourceKind == "hardware" && makers.TryGetValue(order.SourceCompanyId, out var maker) &&
                (!HasRivalSample(maker, order.ModelQuarter, month, out var sale, out var board) || sale.FirstShipment != order.FirstShipment ||
                 !RivalProductTechnologies(board).Contains(order.TechId, StringComparer.Ordinal)))
                throw new JsonException("Reverse-engineering sample differs from the archived shipped model");
            var rules = ReverseEngineeringBalance.Value;
            int duration = order.DueMonth - order.OrderedMonth;
            int quarters = duration / rules.QuarterMonths;
            if (duration <= 0 || duration % rules.QuarterMonths != 0 || quarters < rules.TeardownMinimumQuarters ||
                quarters - rules.TeardownMinimumQuarters >= rules.TeardownQuarterVariants)
                throw new JsonException("Invalid reverse-engineering term");
            if (order.CompletedMonth is not int end) continue;
            var expected = TeardownEvidence(order, end);
            if (!settlements.Remove((expected.TechId, expected.EvidenceId), out var row))
                throw new JsonException("Reverse-engineering order missing its settlement receipt");
            if (row == (expected with { RestorationGrade = null }) && order.Buyer == null && order.SampleKind == null)
                state.RestoreTeardownGrade(row, order.Grade);
            else if (row != expected)
                throw new JsonException("Reverse-engineering receipt differs from its paid order");
            completed.Add((order.CompanyId, order.TechId), order);
        }
        seen.Clear();
        foreach (var order in data.RestorationOrders ?? throw new JsonException("Missing restoration order book")) {
            if (order == null || !ValidReverseEngineeringCompany(order.CompanyId) || string.IsNullOrWhiteSpace(order.TechId) ||
                !seen.Add((order.CompanyId, order.TechId)) || !completed.TryGetValue((order.CompanyId, order.TechId), out var teardown) ||
                teardown.CompletedMonth > order.OrderedMonth || order.OrderedMonth > month ||
                order.FromGrade != teardown.Grade || !ValidCompletion(order.DueMonth, order.CompletedMonth, month))
                throw new JsonException("Invalid restoration order");
            var (fee, duration) = RestorationTerms(order.FromGrade);
            if (order.Fee != fee || (long)order.DueMonth - order.OrderedMonth != duration)
                throw new JsonException("Invalid restoration quote");
            if (order.CompletedMonth is not int end) continue;
            var receipt = RestorationEvidence(order, end);
            if (!settlements.Remove((receipt.TechId, receipt.EvidenceId), out var row) || row != receipt)
                throw new JsonException("Restoration order missing its matching settlement receipt");
        }
        if (settlements.Count != 0) throw new JsonException("Reverse-engineering settlement without a paid order");
    }

    private static bool ValidReverseEngineeringCompany(string id) => id == PlayerTechCompany ||
        id?.StartsWith("studio/", StringComparison.Ordinal) == true && id.Length > "studio/".Length && !id.Any(char.IsControl);

    private static bool ValidCompletion(int due, int? completed, int month) => due >= 0 &&
        (completed == null || completed >= due && completed <= month);

    private static void ValidateSoftwareSamples(IndustryCampaignData data, WorldTechState state, int month)
    {
        var receipts = state.ToSave().Evidence.Where(r => r.Source == SoftwareShipmentSource)
            .ToDictionary(r => (r.TechId, r.EvidenceId));
        var samples = data.SoftwareSamples ?? throw new JsonException("Missing software samples");
        var releases = new HashSet<(string, string)>();
        for (int i = 0; i < samples.Count; i++) {
            var sample = samples[i];
            if (sample == null || sample.Number != i + 1 || !ValidReverseEngineeringCompany(sample.CompanyId) ||
                sample.Month < 0 || sample.Month > month || string.IsNullOrWhiteSpace(sample.ReleaseId) ||
                !releases.Add((sample.CompanyId, sample.ReleaseId)) || sample.Technologies is not { Count: > 0 })
                throw new JsonException("Invalid shipped software sample");
            foreach (var (tech, grade) in sample.Technologies) {
                if (string.IsNullOrWhiteSpace(tech) || !double.IsFinite(grade) || grade is <= 0 or > 1 ||
                    !receipts.Remove((tech, SoftwareShipmentReceiptId(sample.Number)), out var row) ||
                    !IsShipmentReceipt(row, sample.CompanyId, sample.Month, "software") || (row.RestorationGrade ?? 1) != grade)
                    throw new JsonException("Shipped software differs from its technology receipt");
            }
        }
        if (receipts.Count != 0) throw new JsonException("Software shipment receipt without a sample");
        if (data.ProjectSoftwareImplementations == null || data.ProjectSoftwareImplementations.Any(pair =>
            !Guid.TryParseExact(pair.Key, "N", out _) || pair.Value == null || pair.Value.Any(p =>
                string.IsNullOrWhiteSpace(p.Key) || !double.IsFinite(p.Value) || p.Value is <= 0 or > 1)))
            throw new JsonException("Invalid project software implementation");
    }
}
