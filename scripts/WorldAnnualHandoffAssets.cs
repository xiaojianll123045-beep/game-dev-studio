using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

public sealed record WorldAnnualHouseholdInstallation(string ProductId, string RegionId, long Units);
public sealed record WorldAnnualCustodiedStock(string CompanyId, string ProductId, string RegionId, long Units, decimal UnitCost);

public partial class GameManager
{
    private static WorldAnnualCustodiedStock[] OpeningExitedHardwareInventory(WorldAnnualSnapshot snapshot)
    {
        var exited = snapshot.Firms.Where(firm => !firm.Active).Select(firm => firm.Id).ToHashSet(StringComparer.Ordinal);
        return snapshot.Products.Where(product => product.Kind == WorldAnnualProductKind.Computer && exited.Contains(product.CompanyId))
            .SelectMany(product => product.Stocks.Where(stock => stock.OnHand > stock.Locked).Select(stock =>
                new WorldAnnualCustodiedStock(product.CompanyId, product.Id, stock.RegionId, stock.OnHand - stock.Locked, product.UnitCost)))
            .OrderBy(stock => stock.CompanyId, StringComparer.Ordinal).ThenBy(stock => stock.ProductId, StringComparer.Ordinal)
            .ThenBy(stock => stock.RegionId, StringComparer.Ordinal).ToArray();
    }

    private static void ValidateAnnualCustodiedStock(WorldAnnualHandoffLedger ledger, WorldAnnualSnapshot snapshot)
    {
        var expected = OpeningExitedHardwareInventory(snapshot);
        if (ledger.ExitedHardwareInventory == null) ledger.ExitedHardwareInventory = expected;
        else if (!ledger.ExitedHardwareInventory.SequenceEqual(expected))
            throw new JsonException("Invalid annual exited hardware custody");
    }

    private static string AnnualDeliveryBatchId(string contractId, int month) =>
        contractId + "/carry/" + month.ToString(CultureInfo.InvariantCulture);

    private static decimal AnnualDeliveredAmount(WorldAnnualContract order, long units) =>
        units == order.Quantity ? order.Total : AnnualMoney(order.Total * ((decimal)units / order.Quantity));

    private static bool IsAnnualHouseholdDelivery(WorldAnnualProduct product, WorldAnnualContract order) =>
        product?.Kind == WorldAnnualProductKind.Computer && !order.Institutional;

    private const string AnnualShipmentEvidencePrefix = "annual.delivery/";

    private static string AnnualShipmentEvidenceId(string company, string productId, string batchId) =>
        AnnualShipmentEvidencePrefix + company + "/" + productId + "/" + batchId;

    private void RecordAnnualHardwareShipmentTechnology(WorldAnnualProduct product, WorldAnnualFirm seller,
        string batchId, WorldAnnualDeliveryReceipt delivery)
    {
        // Annual product data identifies the desktop form. Its imported engineering blueprint is a placeholder.
        if (delivery.Units <= 0 || !AnnualHouseholdDesktop(product) || product.CompanyId != seller.Id) return;
        var technology = WorldTechnology;
        string company = AnnualTechnologyCompany(seller.Id);
        if (!HasAnnualShipmentAuthorization(technology.ToSave().Evidence.Where(row => row.TechId == product.TechId)
                .ToLookup(row => row.CompanyId, StringComparer.Ordinal), company, delivery.CloseMonth) ||
            WorldTechCatalog.PrerequisitesFor(product.TechId) is not { } prerequisites ||
            prerequisites.Any(id => !technology.IsAvailable(id) || technology.FirstEvidence(id)?.Month > delivery.CloseMonth)) return;
        technology.Record(new(product.TechId, company, WorldTechEvidenceKind.Actual, HardwareShipmentSource,
            delivery.CloseMonth, AnnualShipmentEvidenceId(company, product.Id, batchId)));
    }

    private static bool HasAnnualShipmentAuthorization(ILookup<string, WorldTechEvidence> evidence, string company, int month)
    {
        var chain = new HashSet<string>(StringComparer.Ordinal);
        return HasAuthorization(company, month);

        bool HasAuthorization(string owner, int at)
        {
            if (!chain.Add(owner)) return false;
            try
            {
                return evidence[owner].Any(row => row.Kind != WorldTechEvidenceKind.PartialProgress &&
                    !(row.Month > at) && !(row.LicenseEndMonth <= at) &&
                    row.Source is not (HardwareShipmentSource or "shipped_software") &&
                    !row.EvidenceId.StartsWith(AnnualShipmentEvidencePrefix, StringComparison.Ordinal) &&
                    (row.SourceCompanyId is { } supplier
                        ? HasAuthorization(supplier, row.Month ?? at)
                        : row.Kind != WorldTechEvidenceKind.Acquisition || row.Source == "reverse_engineering_restoration"));
            }
            finally { chain.Remove(owner); }
        }
    }

    internal static void ValidateAnnualShipmentTechnology(IndustryCampaignData state, WorldTechState technology)
    {
        var allEvidence = technology.ToSave().Evidence;
        var receipts = allEvidence.Where(row =>
            row.EvidenceId.StartsWith(AnnualShipmentEvidencePrefix, StringComparison.Ordinal)).ToArray();
        if (receipts.Length == 0) return;
        if (state.AnnualHistory?.Snapshot is not { } snapshot || state.AnnualHandoff is not { } ledger)
            throw new JsonException("Annual shipment technology receipt has no inherited deliveries");

        var products = snapshot.Products.ToDictionary(product => product.Id, StringComparer.Ordinal);
        var contracts = snapshot.Contracts.ToDictionary(order => order.Id, StringComparer.Ordinal);
        var expected = new Dictionary<string, WorldTechEvidence>(StringComparer.Ordinal);
        foreach (var (batchId, batch) in ledger.Deliveries)
        {
            if (batch.Units <= 0 || !contracts.TryGetValue(batch.ContractId ?? batchId, out var order) ||
                order.ProductId != batch.ProductId || !products.TryGetValue(batch.ProductId, out var product) ||
                product.CompanyId != order.SellerId || !AnnualHouseholdDesktop(product)) continue;
            string company = AnnualTechnologyCompany(order.SellerId);
            string id = AnnualShipmentEvidenceId(company, product.Id, batchId);
            if (!expected.TryAdd(id, new(product.TechId, company, WorldTechEvidenceKind.Actual, HardwareShipmentSource, batch.CloseMonth, id)))
                throw new JsonException("Ambiguous annual shipment technology identity");
        }
        var desktopEvidence = allEvidence.Where(row => row.TechId == DmFirmDesktopFormTech)
            .ToLookup(row => row.CompanyId, StringComparer.Ordinal);
        foreach (var receipt in receipts)
            if (!expected.Remove(receipt.EvidenceId, out var wanted) || receipt != wanted ||
                !HasAnnualShipmentAuthorization(desktopEvidence, wanted.CompanyId, wanted.Month.Value))
                throw new JsonException("Invalid annual shipment technology receipt");
    }

    private static Dictionary<string, long> ValidateAnnualDeliveryBatches(WorldAnnualHandoffLedger ledger, int openingYear,
        IReadOnlyDictionary<string, WorldAnnualContract> orders, IReadOnlyDictionary<string, WorldAnnualProduct> products,
        IReadOnlySet<string> completedDeliveries)
    {
        var totals = new Dictionary<string, long>(StringComparer.Ordinal);
        var months = new HashSet<(string Contract, int Month)>();
        foreach (var (key, receipt) in ledger.Deliveries.OrderBy(row => row.Value?.CloseMonth))
        {
            if (receipt == null || !orders.TryGetValue(receipt.ContractId ?? key, out var order) ||
                order.ProductId == null || order.Delivered != 0 || receipt.ProductId != order.ProductId ||
                receipt.Units <= 0 || receipt.CloseMonth < AnnualHandoffMonth(openingYear, order.DeliverOn) + 1 ||
                receipt.CloseMonth > ledger.ClosedMonth || receipt.RegionId != order.RegionId ||
                receipt.Institutional != order.Institutional || receipt.RivalShipment != ledger.HardwareModels.ContainsKey(order.ProductId))
                throw new JsonException("Invalid annual asset delivery receipt");
            long prior = totals.GetValueOrDefault(order.Id);
            DateOnly actualDate = order.DeliverOn;
            if (receipt.ContractId != null)
            {
                if (!IsAnnualHouseholdDelivery(products[order.ProductId], order))
                    throw new JsonException("Invalid annual partial delivery product");
                var monthStart = new DateOnly(openingYear, 1, 1).AddMonths(receipt.CloseMonth - 1);
                if (monthStart > actualDate) actualDate = monthStart;
            }
            else if (receipt.Units != order.Quantity)
                throw new JsonException("Invalid annual single-batch delivery");
            if (receipt.DeliveredOn != actualDate || receipt.Units > order.Quantity - prior ||
                !months.Add((order.Id, receipt.CloseMonth)) ||
                key != (prior == 0 ? order.Id : AnnualDeliveryBatchId(order.Id, receipt.CloseMonth)))
                throw new JsonException("Invalid annual delivery batch sequence");
            totals[order.Id] = prior + receipt.Units;
        }
        foreach (var order in orders.Values.Where(order => order.ProductId != null && order.Delivered == 0))
            if (completedDeliveries.Contains(order.Id) != (totals.GetValueOrDefault(order.Id) == order.Quantity))
                throw new JsonException("Invalid annual order delivery completion");
        return totals;
    }

    private static void ValidateAnnualExternalCash(WorldAnnualHandoffLedger ledger, WorldAnnualSnapshot snapshot,
        IReadOnlyDictionary<string, WorldAnnualProduct> products, IReadOnlySet<string> delivered, IReadOnlySet<string> paid)
    {
        var expected = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var order in snapshot.Contracts)
        {
            if (order.ProductId == null && delivered.Contains(order.Id))
                AddAnnualExternal(expected, "external/service-inputs/" + order.RegionId, AnnualMoney(order.Total * .22m));
            if (!paid.Contains(order.Id)) continue;
            AddAnnualExternal(expected, order.BuyerId, -order.Total);
            if (order.ProductId != null && order.OriginRegionId != order.RegionId)
            {
                decimal levy = order.Total - order.Quantity * products[order.ProductId].UnitPrice;
                if (levy != 0) AddAnnualExternal(expected, "external/customs/" + order.RegionId, levy);
            }
        }
        var loans = snapshot.Loans.ToDictionary(loan => loan.Id, StringComparer.Ordinal);
        foreach (var row in snapshot.PendingEvents.Where(row => row.Kind == WorldAnnualEventKind.LoanPayment && ledger.CompletedEvents.Contains(row.Id)))
        {
            var loan = loans[row.ContractId];
            AddAnnualExternal(expected, loan.LenderId, loan.Principal + AnnualMoney(loan.Principal * loan.AnnualRate));
        }
        // Earlier saves do not itemize spend on research that has since completed.
        var researchAccounts = snapshot.Projects.Join(snapshot.Firms, project => project.CompanyId, firm => firm.Id,
            (project, firm) => "external/research-inputs/" + firm.RegionId).ToHashSet(StringComparer.Ordinal);
        if (expected.Any(row => ledger.ExternalCashChanges.GetValueOrDefault(row.Key) != row.Value) ||
            ledger.ExternalCashChanges.Any(row => !expected.ContainsKey(row.Key) && (!researchAccounts.Contains(row.Key) || row.Value <= 0)))
            throw new JsonException("Invalid annual external cash or customs balance");
    }

    private static void ValidateAnnualHouseholdInstallations(WorldAnnualHandoffLedger ledger, DmCohortState cohorts,
        IReadOnlyDictionary<string, WorldAnnualContract> orders, IReadOnlyDictionary<string, WorldAnnualProduct> products,
        WorldAnnualSnapshot snapshot)
    {
        var installations = ledger.HouseholdInstallations;
        if (installations == null || installations.Any(row => !ledger.Deliveries.TryGetValue(row.Key, out var delivery) ||
                !delivery.HasInstallationEvidence || row.Value != new WorldAnnualHouseholdInstallation(delivery.ProductId, delivery.RegionId, delivery.Units)))
            throw new JsonException("Invalid annual household installation evidence");
        var householdBatches = ledger.Deliveries.Where(row => IsAnnualHouseholdDelivery(products[row.Value.ProductId],
            orders[row.Value.ContractId ?? row.Key])).ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal);
        if (ledger.Deliveries.Any(row => row.Value.HasInstallationEvidence != (row.Value.ContractId != null) ||
                row.Value.HasInstallationEvidence && (!householdBatches.ContainsKey(row.Key) || !installations.ContainsKey(row.Key))))
            throw new JsonException("Missing annual household installation evidence");
        if (cohorts == null || householdBatches.Count == 0) return;
        var liveUnits = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var group in cohorts.Groups)
        foreach (var layer in DmCohortService.ReadExactLayers(group))
        foreach (var (batchId, device) in layer.Devices)
        {
            if (!householdBatches.TryGetValue(batchId, out var delivery)) continue;
            long prior = liveUnits.GetValueOrDefault(batchId);
            var product = products[delivery.ProductId];
            var target = AnnualCarryHardwareTarget(snapshot, product, orders[delivery.ContractId ?? batchId]);
            if (device == null || device.Id != batchId || device.HardwareId != product.Id ||
                device.SystemId != target.System || device.SystemMajor != target.Major ||
                device.PlatformId != Platform.PC.ToString() || DmCohortGroupRegion(group) != delivery.RegionId ||
                layer.Count <= 0 || layer.Count > delivery.Units - prior)
                throw new JsonException("Invalid live annual household installation");
            liveUnits[batchId] = prior + layer.Count;
        }
    }
}
