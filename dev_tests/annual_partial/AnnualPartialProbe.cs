#if DEBUG
using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Godot;

public partial class AnnualPartialProbe : Node
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    public override void _Ready()
    {
        try
        {
            Require(SteamManager.QaIsolationActive && DisplayServer.GetName() == "headless", "isolated headless profile");
            Run();
            GD.Print("ANNUAL_PARTIAL PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ANNUAL_PARTIAL FAILED: " + error);
            GetTree().Quit(1);
        }
    }

    private static void Run()
    {
        var game = new GameManager();
        ulong gameId = LogDetachedNode(nameof(GameManager), game);
        ulong touchId = 0, timerId = 0;
        try
        {
            var touch = game.TouchContext;
            var timer = (Timer)typeof(TouchContextInput).GetField("_timer", PrivateInstance).GetValue(touch);
            touchId = LogDetachedNode(nameof(TouchContextInput), touch);
            timerId = LogDetachedNode("TouchContextInput.Timer", timer);
            var competitor = new CompetitorAI();
            ulong competitorId = LogDetachedNode(nameof(CompetitorAI), competitor);
            try
            {
                Run(game, competitor);
            }
            finally
            {
                competitor.Free();
                CheckReleased(nameof(CompetitorAI), competitorId);
            }
        }
        finally
        {
            AtlasDetachedGameCleanup.Free(game);
            if (timerId != 0) CheckReleased("TouchContextInput.Timer", timerId);
            if (touchId != 0) CheckReleased(nameof(TouchContextInput), touchId);
            CheckReleased(nameof(GameManager), gameId);
        }
    }

    private static ulong LogDetachedNode(string label, Node node)
    {
        ulong id = node.GetInstanceId();
        GD.Print($"ANNUAL_PARTIAL NODE {label} id={id} class={node.GetClass()} inTree={node.IsInsideTree()} parent={node.GetParent()?.GetInstanceId()}");
        return id;
    }

    private static void CheckReleased(string label, ulong id)
    {
        bool alive = GodotObject.IsInstanceIdValid(id);
        GD.Print($"ANNUAL_PARTIAL NODE RELEASE {label} id={id} alive={alive}");
        Require(!alive, $"Detached node still alive: {label} #{id}");
    }

    private static void Run(GameManager game, CompetitorAI competitor)
    {
        const string buyer = "external/households/NA", customs = "external/customs/NA", id = "test/order", productId = "test/desktop";
        var day = new DateOnly(1980, 1, 3);
        var firm = new WorldAnnualFirm("test/firm", "Warehouse", "EU", day.AddYears(-2), day.AddDays(-4),
            "hardware", 50m, 0m, 12m, 0m, 0m, 0m, 72m, 0, 0m, 10m, 2m, 72m, 0m);
        var product = new WorldAnnualProduct(productId, firm.Id, WorldAnnualProductKind.Computer, day.AddYears(-1),
            "device.Desktop", 2m, 3m, [new("EU", 2, 0, 0, 0, 0, 0, 0, 0), new("NA", 0, 0, 3, 0, 0, 0, 0, 0)],
            "Desktop", day.AddYears(2), null, 5, 0);
        var order = new WorldAnnualContract(id, firm.Id, buyer, productId, "NA", 3, 0, 10.01m, 0m, day, day.AddDays(10), "EU", false);
        var delivery = new WorldAnnualEvent("delivery", day, WorldAnnualEventKind.Delivery, firm.Id, id);
        var payment = new WorldAnnualEvent("payment", order.PayOn, WorldAnnualEventKind.Payment, firm.Id, id);
        var workstation = product with { Id = "test/workstation", TechId = "hardware_design", Stocks = [], Name = "Workstation" };
        var workstationOrder = new WorldAnnualContract("test/institution", firm.Id, "external/institutions/EU", workstation.Id,
            "EU", 1, 0, 3m, 0m, day.AddMonths(3), day.AddMonths(3).AddDays(7), "EU", true);
        var workstationDelivery = new WorldAnnualEvent("workstation-delivery", workstationOrder.DeliverOn,
            WorldAnnualEventKind.Delivery, firm.Id, workstationOrder.Id);
        var workstationPayment = new WorldAnnualEvent("workstation-payment", workstationOrder.PayOn,
            WorldAnnualEventKind.Payment, firm.Id, workstationOrder.Id);
        typeof(GameManager).GetField("_competitor", PrivateInstance).SetValue(game, competitor);
        var state = (IndustryCampaignData)typeof(GameManager).GetProperty("Industry", PrivateInstance).GetValue(game);
        state.AnnualHistory = new() { StartYear = 1980, WorldSeed = 701, GenerationId = "test", SnapshotHash = "test",
            Snapshot = new(day.AddDays(-3), [], [firm], [product, workstation], [], [], [order, workstationOrder],
                [delivery, payment, workstationDelivery, workstationPayment], [], []) };
        state.AnnualHandoff = new() { GenerationId = "test", SnapshotHash = "test" };
        var ledger = state.AnnualHandoff;
        ledger.ReservedInventory.Add(productId, 3);
        ledger.ReservedInventory.Add(workstation.Id, 1);
        ledger.Firms.Add(firm.Id, new() { ClosedCash = 50m, FixedAssets = 12m, AccumulatedDepreciation = 2m, PaidInCapital = 72m });
        string company = "studio/" + firm.Id;
        var technology = game.WorldTechnology;
        foreach (string prerequisite in WorldTechCatalog.PrerequisitesFor(product.TechId))
            technology.Record(new(prerequisite, null, WorldTechEvidenceKind.Snapshot, "opening_snapshot", null, "test/" + prerequisite));
        technology.Record(new(product.TechId, company, WorldTechEvidenceKind.Snapshot, "opening_snapshot", null, "test/desktop-knowledge"));
        var cohorts = game.DynamicMarket.Cohorts;
        var group = new DmCohortGroup { Id = "group", EconomyId = "NA", HardConstraintId = "legacy-region",
            ClassId = "0", PurposeId = "household", CurrencyId = "SIM", Layers = [new() { Id = "first", Count = 1 }] };
        cohorts.Groups.Add(group);
        Check(0);
        Require(ShipmentEvidence().Length == 0, "frozen desktop knowledge alone does not issue a shipment receipt");
        Require(ledger.ExitedHardwareInventory.Single() == new WorldAnnualCustodiedStock(firm.Id, productId, "EU", 2, 2m), "exit custody");
        Close(1);
        Require(ledger.Deliveries[id].ContractId == id && ledger.Deliveries[id].Units == 1 && ledger.HouseholdInstallations[id].Units == 1, "first actual batch");
        Require(group.Layers.Single().Devices.ContainsKey(id), "first batch is physically installed");
        Require(ShipmentEvidence().Single() is { TechId: "device.Desktop", Month: 1 } first && first.CompanyId == company &&
            first.EvidenceId.EndsWith("/" + id, StringComparison.Ordinal), "desktop receipt identifies the actual first batch and seller");
        Require(ledger.ReservedInventory[productId] == 2 && ledger.Firms[firm.Id].Receivables == 3.34m &&
            ledger.Firms[firm.Id].RetainedEarnings == 1.34m && ledger.ExternalPayableChanges[buyer] == 3.34m &&
            ledger.CompletedEvents.Count == 0 && ledger.ExternalCashChanges.Count == 0, "M1 keeps unfilled stock and unsettled payment");
        Check(1);
        string beforeReplay = JsonSerializer.Serialize(ledger);
        Close(1);
        Require(JsonSerializer.Serialize(ledger) == beforeReplay && ShipmentEvidence().Length == 1, "M1 replay");

        var holding = group.Layers.Single();
        var installed = holding.Devices[id];
        holding.Devices[id] = installed with { HardwareId = "wrong-product" };
        Reject(1, "forged product");
        holding.Devices[id] = installed;
        var other = new DmCohortGroup { Id = "other", EconomyId = "EU", HardConstraintId = "legacy-region",
            ClassId = "0", PurposeId = "household", CurrencyId = "SIM", Layers = [holding] };
        cohorts.Groups.Remove(group);
        cohorts.Groups.Add(other);
        Reject(1, "forged region");
        cohorts.Groups.Clear();
        cohorts.Groups.Add(group);
        var excess = new DmCohortLayer { Id = "excess", Count = 1 };
        excess.Devices.Add(id, installed);
        group.Layers.Add(excess);
        Reject(1, "forged installed quantity");
        group.Layers.Remove(excess);
        var evidence = ledger.HouseholdInstallations[id];
        ledger.HouseholdInstallations.Remove(id);
        Reject(1, "missing installation record");
        ledger.HouseholdInstallations.Add(id, evidence);
        var replacement = DmCohortService.PlanFulfilment(holding, 1, 1,
            new(0, 0, AddDevice: new("replacement", "PC"), RemoveDeviceId: id), 701, 1, "qa-replacement", 0, "replacement");
        Require(replacement.Units == 1 && !replacement.Delivered.Devices.ContainsKey(id), "market plan replaces the annual device");
        group.Layers[0] = replacement.Delivered;
        Check(1);
        group.Layers[0] = holding;
        group.Layers.Add(new() { Id = "second", Count = 1 });
        DmCohortService.PackSavings(cohorts);
        state.Kernel.DynamicMarket.Cohorts = JsonSerializer.Deserialize<DmCohortState>(JsonSerializer.Serialize(cohorts));
        cohorts = game.DynamicMarket.Cohorts;
        group = cohorts.Groups.Single();
        state.AnnualHandoff = ledger = JsonSerializer.Deserialize<WorldAnnualHandoffLedger>(JsonSerializer.Serialize(ledger));
        Check(1);
        Close(2);
        const string secondId = id + "/carry/2";
        var second = ledger.Deliveries[secondId];
        Require(second.ContractId == id && second.Units == 2 && ledger.HouseholdInstallations[secondId].Units == 2 &&
            group.Layers.Where(layer => layer.Devices.ContainsKey(secondId)).Sum(layer => layer.Count) == 2, "M2 packed state unloads and installs remaining units");
        Require(group.Layers.All(layer => !layer.Devices.ContainsKey(id)), "older single-unit batch retires on the real month close");
        Require(ledger.ReservedInventory[productId] == 0 && ledger.CompletedEvents.SetEquals([delivery.Id, payment.Id]) &&
            ledger.Firms[firm.Id].Receivables == 0 && ledger.Firms[firm.Id].ClosedCash == 59m && ledger.Firms[firm.Id].RetainedEarnings == 3m &&
            ledger.ExternalPayableChanges[buyer] == 0 && ledger.ExternalCashChanges[buyer] == -10.01m && ledger.ExternalCashChanges[customs] == 1.01m &&
            ledger.ExitedHardwareInventory.Single().Units == 2, "final remainder, original-cost debit, payment and exit custody");
        Check(2);
        ledger.ExternalCashChanges.Remove(customs);
        Reject(2, "missing customs");
        ledger.ExternalCashChanges.Add(customs, 1.01m);
        ledger.ExternalCashChanges[buyer] *= 2;
        Reject(2, "duplicate payment cash");
        ledger.ExternalCashChanges[buyer] = -10.01m;
        ledger.Deliveries[secondId] = second with { Units = 3 };
        Reject(2, "over-delivered contract");
        ledger.Deliveries[secondId] = second;
        var custody = ledger.ExitedHardwareInventory[0];
        ledger.ExitedHardwareInventory[0] = custody with { Units = 1 };
        Reject(2, "lost exit custody");
        ledger.ExitedHardwareInventory[0] = custody;
        Close(3);
        Require(ledger.Deliveries.Count == 2 && ledger.Firms[firm.Id].ClosedCash == 59m, "later months cannot repeat delivery or payment");
        Check(3);

        var desktopReceipts = ShipmentEvidence();
        Require(desktopReceipts.Length == 2 && desktopReceipts.All(row => row.TechId == "device.Desktop" && row.CompanyId == company) &&
            desktopReceipts.Any(row => row.Month == 2 && row.EvidenceId.EndsWith("/" + secondId, StringComparison.Ordinal)),
            "only the two fulfilled desktop batches have technology evidence");
        Close(4);
        Require(ledger.Deliveries[workstationOrder.Id] is { Units: 1, Institutional: true } &&
            ledger.ReservedInventory[workstation.Id] == 0 && ShipmentEvidence().SequenceEqual(desktopReceipts),
            "workstation ships without technology inferred from the placeholder");
        Check(4);
        var savedTechnology = technology.ToSave();
        var restored = ReadTechnology(savedTechnology);
        GameManager.ValidateAnnualShipmentTechnology(state, restored);
        var technologyReceipt = desktopReceipts[0];
        RejectTechnology(technologyReceipt with { EvidenceId = technologyReceipt.EvidenceId + "/changed" }, "altered receipt ID");
        RejectTechnology(technologyReceipt with { EvidenceId = "annual.delivery/studio/other/test/desktop/test/order" }, "orphan receipt");
        RejectTechnology(technologyReceipt with { CompanyId = "studio/test/other" }, "foreign seller");
        RejectTechnology(technologyReceipt with { Month = technologyReceipt.Month + 1 }, "wrong delivery month");
        RejectTechnology(technologyReceipt with { TechId = workstation.TechId }, "wrong product technology");
        RejectTechnology(technologyReceipt, "duplicate receipt", append: true);
        var savedBatch = ledger.Deliveries[id];
        ledger.Deliveries[id] = savedBatch with { Units = 0 };
        RejectTechnology(technologyReceipt, "nonpositive shipment");
        ledger.Deliveries[id] = savedBatch with { ProductId = workstation.Id };
        RejectTechnology(technologyReceipt, "wrong delivery product");
        ledger.Deliveries[id] = savedBatch;
        var independent = savedTechnology.Evidence.Single(row => row.EvidenceId == "test/desktop-knowledge");
        var origin = independent with { CompanyId = "studio/test/licensor", EvidenceId = "test/licensor-desktop" };
        var license = new WorldTechEvidence(product.TechId, company, WorldTechEvidenceKind.Acquisition, "technology_license",
            0, "test/desktop-license", origin.CompanyId, LicenseEndMonth: 2);
        var withoutRights = savedTechnology.Evidence.Where(row => row != independent).ToArray();
        var firstBatchOnly = withoutRights.Where(row => row.EvidenceId != desktopReceipts[1].EvidenceId).ToArray();
        RejectTechnologyRows(withoutRights, "two real deliveries cannot authorize each other");
        RejectTechnologyRows(firstBatchOnly, "a real delivery cannot authorize its own receipt");
        RejectTechnologyRows(withoutRights.Append(independent with {
            Kind = WorldTechEvidenceKind.Actual, Month = 3, EvidenceId = "test/late-desktop-discovery" }), "late discovery");
        RejectTechnologyRows(withoutRights.Append(origin).Append(license), "second delivery at exclusive expiry");
        GameManager.ValidateAnnualShipmentTechnology(state, ReadTechnology(savedTechnology with {
            Evidence = firstBatchOnly.Append(origin).Append(license).ToArray() }));
        var circular = license with { CompanyId = origin.CompanyId, SourceCompanyId = company, EvidenceId = "test/circular-license" };
        RejectTechnologyRows(withoutRights.Append(license).Append(circular).Append(origin with { CompanyId = null }),
            "circular licensors with only a public origin");

        // Older saves recorded a single full receipt and may have no surviving device or installation evidence.
        foreach (var layer in group.Layers) layer.Devices.Remove(secondId);
        ledger.HouseholdInstallations.Clear();
        ledger.Deliveries.Remove(secondId);
        ledger.Deliveries[id] = new(day, 1, productId, "NA", 3, false, false);
        Check(4);
        Require(ledger.HouseholdInstallations.Count == 0, "legacy read leaves missing history untouched");
        GameManager.ValidateAnnualShipmentTechnology(state, ReadTechnology(savedTechnology with {
            Evidence = savedTechnology.Evidence.Except(desktopReceipts).ToArray() }));

        static WorldTechState ReadTechnology(WorldTechSave save) =>
            WorldTechState.FromSave(JsonSerializer.SerializeToElement(save), WorldTechCatalog.PrerequisitesFor);
        void RejectTechnology(WorldTechEvidence evidence, string reason, bool append = false)
        {
            var rows = append ? savedTechnology.Evidence.Append(evidence) :
                savedTechnology.Evidence.Select(row => row == technologyReceipt ? evidence : row);
            RejectTechnologyRows(rows, reason);
        }
        void RejectTechnologyRows(System.Collections.Generic.IEnumerable<WorldTechEvidence> rows, string reason)
        {
            try { GameManager.ValidateAnnualShipmentTechnology(state, ReadTechnology(savedTechnology with { Evidence = rows.ToArray() })); }
            catch (JsonException) { return; }
            throw new InvalidOperationException("Accepted bad annual technology save: " + reason);
        }
        WorldTechEvidence[] ShipmentEvidence() => technology.ToSave().Evidence.Where(row => row.Source == "shipped_product").ToArray();
        void Close(int month) { game.GameMonth = month; game.SettleAnnualIndustryHandoff(month); }
        void Check(int month) => GameManager.ValidateAnnualIndustryProgress(state, month);
        void Reject(int month, string reason)
        {
            try { Check(month); }
            catch (JsonException) { return; }
            throw new InvalidOperationException("Accepted bad save: " + reason);
        }
    }

    private static void Require(bool result, string message)
    {
        if (!result) throw new InvalidOperationException(message);
    }
}
#endif
