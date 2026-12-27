#if DEBUG
using System;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    // Use the isolated month's finance probe before the economy publishes its vouchers.
    internal object RunSiliconSupplyCases()
    {
        const int node = 1;
        Require(GameMonth > (EBook.Published?.Next.Closed ?? Industry.LastMonth),
            "run during an open industry period before CloseWorldEconomy");
        var regional = RegionalFoundries().First(f => f.Region == HomeRegion && FoundryNodeCapacity(f, node) > 0);
        var foundry = regional with { Id = "silicon-fixture", MonthlyUnits = 100, LeadMonths = 2 };
        string key = "vendor/" + foundry.Id;
        var product = new IndustryHardwareProduct { Id = 90100, Name = "Silicon fixture", Blueprint = new() { Asic = true, Binning = true, Process = node } };
        var wafer = new HardwareEngineeringWafer(150, 10, 1, .4, .8, .8, .7, .6, .3, .1, 300, 3, 4, 0, 100);
        Require(FoundryOutage(foundry, GameMonth) == 0 && FoundryOutage(foundry, GameMonth + 1) == 0,
            "run the fixture before a regional outage; shock behavior is asserted on a detached stock book");
        var opening = SiliconFoundryMonth(foundry, GameMonth);
        double initialQuote = SiliconSpotMultiplier(foundry, node, GameMonth);
        var lean = HardwareEngineeringPhysics.Slice(40, 0, 0, 2, .4, false);
        var large = HardwareEngineeringPhysics.Slice(140, 0, 0, 2, .4, false);
        var clean = HardwareEngineeringPhysics.Slice(140, 0, 0, 2, .15, false);
        Require(large.GoodPerWafer < lean.GoodPerWafer && clean.GoodPerWafer > large.GoodPerWafer, "area or process defect density did not affect yield");
        int free = B08FoundryContractRoom(foundry, node, GameMonth + 1, GameMonth + 2, (1, 1));
        int packaged = B08FoundryContractRoom(foundry, node, GameMonth + 1, GameMonth + 2, (1, 2));
        Require(packaged < free, "package/test did not constrain the same front-end capacity");

        _res.SetCashDuringPlay(0, "cash_adjustment");
        var noMoney = BuyFoundrySpot(product, foundry, 6, 10, 0, wafer, null, HomeRegion, "silicon/no-cash", false);
        Require(noMoney.Units == 0 && !HardwareDevelopment.SiliconSupply.ContainsKey(key) && product.InTransit.Count == 0 &&
            product.BinBook.Pending.Count == 0 && product.VerifiedProductionWafers == 0, "unfunded lot committed inventory or learning");
        _res.SetCashDuringPlay(1_000_000, "cash_adjustment");
        double balance = _res.Money;
        decimal price = SiliconSpotPrice(product, foundry, 10);
        var batch = BuyFoundrySpot(product, foundry, 6, 10, 0, wafer, null, HomeRegion, "silicon/paid", false);
        var stock = HardwareDevelopment.SiliconSupply[key];
        Require(batch.Units == 6 && stock.Packages == 9 && stock.SpotPackages == 9 && stock.Billed == 6 * price &&
            Math.Abs(opening.Wafers - stock.Wafers - .06) < 1e-8 && Math.Abs(balance - _res.Money - batch.Cash) <= .1,
            "invoice, tested dies, raw wafers, and cash did not reconcile");
        var buyer = _competitor.OperatingStudios.FirstOrDefault(studio =>
            BankArea(studio.Name).ToString() != HomeRegion && studio.Wallet.Available >= 100_000m)
            ?? throw new InvalidOperationException("silicon fixture requires a funded cross-border buyer");
        string destination = BankArea(buyer.Name).ToString();
        int openingVouchers = EBook.Pending.Count;
        var rivalProduct = new IndustryHardwareProduct { Id = 90101, Name = "Rival silicon", Blueprint = product.Blueprint with { Binning = false } };
        int beforeRival = B08RemainingSpotUnits(foundry, GameMonth, node, 1);
        var rivalOrder = BuyFoundrySpot(rivalProduct, foundry, 5, 10, 0, wafer, buyer, destination, "silicon/rival", false);
        Require(rivalOrder.Units == 5 && B08RemainingSpotUnits(foundry, GameMonth, node, 1) == beforeRival - 5 &&
            HardwareDevelopment.SiliconSupply[key].Packages == 14, "rival did not debit the same upstream foundry");
        Require(EBook.Pending.Count == openingVouchers + 1, "the rival's cross-border purchase did not produce a voucher");
        stock = HardwareDevelopment.SiliconSupply[key];
        var lot = product.InTransit.Single();
        IndustryHardwareFactory.Receive(product, lot.DueMonth - 1);
        Require(product.Inventory == 0 && product.BinBook.Stock == 0 && product.VerifiedProductionWafers == 0, "stock was available before receipt");
        IndustryHardwareFactory.Receive(product, lot.DueMonth);
        Require(product.Inventory == 6 && product.BinBook.Stock == 3 && product.InTransit.Count == 0 &&
            Math.Abs(product.VerifiedProductionWafers - .06) < 1e-8 &&
            Math.Abs(product.InventoryValue + product.BinBook.Basis - batch.Cash) < 1e-7, "receipt, grading, or inventory cost did not reconcile");

        var copy = JsonSerializer.Deserialize<IndustryHardwareDevelopmentState>(JsonSerializer.Serialize(HardwareDevelopment));
        SiliconSupplyRules.Validate(copy.SiliconSupply, GameMonth);
        var reloaded = copy.SiliconSupply[key];
        Require(JsonSerializer.Serialize(stock) == JsonSerializer.Serialize(reloaded), "stock ledger changed after round trip");
        var legacy = JsonSerializer.Deserialize<IndustryHardwareDevelopmentState>("{}");
        Require(legacy.SiliconSupply.Count == 0, "legacy campaign manufactured inventory in the past");
        double nominalWafers = foundry.MonthlyUnits / SiliconWaferScale;
        var restored = SiliconSupplyRules.Project(reloaded, GameMonth + 1, nominalWafers, 0);
        var interrupted = SiliconSupplyRules.Project(reloaded, GameMonth + 1, nominalWafers, .75);
        Require(restored.Packages == 0 && restored.Billed == 0 && restored.Wafers > interrupted.Wafers &&
            restored.Wafers > stock.Wafers && Math.Abs(restored.Wafers - opening.Wafers) < 1e-8,
            "raw material carry, disrupted delivery, or monthly package reset failed");

        double openingRate = SiliconSpotMultiplier(foundry, node, GameMonth + 1);
        int reserve = (int)Math.Floor(free * .9);
        var agreement = new FoundryCommitment { Foundry = foundry.Id, Region = foundry.Region, Product = product.Id,
            Process = node, Start = GameMonth, End = GameMonth + 1, Units = reserve, Lead = 1, LockedUnitPrice = 10 };
        Hardware.Products.Add(product);
        Engineering.FoundryCommitments.Add(agreement);
        try {
            double crowded = SiliconSpotMultiplier(foundry, node, GameMonth);
            double ended = SiliconSpotMultiplier(foundry, node, GameMonth + 1);
            // The actual design can carry more or less load than the packing fixture.
            var loads = B08FoundryLoads(product);
            Require(B08FoundryContractRoom(foundry, node, GameMonth, GameMonth + 1, loads) <
                B08FoundryContractRoom(foundry, node, GameMonth + 1, GameMonth + 2, loads), "long reservation did not displace an overlapping contract");
            Require(crowded > initialQuote && ended == openingRate && agreement.LockedUnitPrice == 10,
                "scarcity did not lift spot quotes, or expiry changed the locked rate");

            var spec = new IndustryChipSpec("silicon/nre", "Silicon NRE", PlayerTechCompany, IndustryChipKind.Coprocessor,
                new("silicon/nre/arch", 0, true), new("silicon/nre/isa", IndustryInstructionSetMode.New), node, true);
            var chip = new IndustryChipProject { Spec = spec };
            chip.AdvanceDesign(chip.DesignPersonYears);
            int payments = 0;
            bool Pay(double nre) { payments++; return nre == IndustryHardwareDevelopmentState.MaskCost(node); }
            Require(chip.TryTapeout(GameMonth, 2, 3, 100, .9999, Pay) && payments == 1, "NRE was not collected once at tapeout");
            var resumed = JsonSerializer.Deserialize<IndustryChipProject>(JsonSerializer.Serialize(chip));
            Require(!resumed.TryTapeout(GameMonth, 2, 3, 100, .9999, Pay), "in-flight tapeout charged NRE twice");
            resumed.AdvanceTapeout(GameMonth + 2);
            Require(resumed.PublishedMonth == GameMonth + 2 && !resumed.TryTapeout(GameMonth + 2, 2, 3, 100, .9999, Pay) &&
                payments == 1 && resumed.MaskSpent == IndustryHardwareDevelopmentState.MaskCost(node), "published design charged NRE a second time");
            string buyerId = RivalTechCompany(buyer.Name);
            var supply = new IndustryChipProject { Spec = spec, Stock = product, PublishedMonth = GameMonth };
            var trade = new IndustryHardwareDevelopmentState();
            trade.Chips.Add(supply);
            const string orderId = "silicon/assembly";
            Require(trade.PlaceOrder(new(orderId, buyerId, spec.Id, 2, IndustryChipAllocationPriority.Flagship, 0, 0, 40, GameMonth)), "invalid assembly fixture");
            double sellerCash = _res.Money;
            double buyerCash = buyer.Money;
            trade.CloseSupply(GameMonth, (_, _) => true, SettleChipSale, null, null);
            double componentBasis = trade.ConsumeAllocation(orderId, 2);
            Require(product.Inventory == 4 && trade.AllocatedChips.Count == 0 && componentBasis > 0 &&
                Math.Abs(_res.Money - sellerCash - componentBasis) <= .2 && Math.Abs(buyerCash - buyer.Money - componentBasis) <= .2,
                "downstream shipment, component basis, and buyer/seller cash did not reconcile");
            return new { paid = batch.Cash, stock.StartedWafers, stock.Packages, stock.Billed, crowded, ended, free, packaged,
                resumed.MaskSpent, componentBasis, downstreamUnits = 2, leases = RunNamedAssemblyLeaseCases(),
                replenishment = RunRivalReplenishmentCases() };
        } finally {
            Engineering.FoundryCommitments.Remove(agreement);
            Hardware.Products.Remove(product);
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }

    private object RunRivalReplenishmentCases()
    {
        var firm = ManufacturingFirms().First();
        var current = new IndustryHardwareProduct { Id = 2, F13Components = new() { Memory = 24, Media = 24 } };
        var previous = new IndustryHardwareProduct { Id = 1 };
        var book = new CompetitorManufacturingBook { Models = [current, previous], MarketMonth = GameMonth };
        book.RecentRetail.Add(new(GameMonth, [new(current.Id, 90, 0, 0, 0, 0, 0)], new(), new()));
        int company = CompetitorCompanyId(firm.Name);
        var rules = FactoryRules.Value;
        int PlanUnits() => PlanCompetitorFactory(ReadCompetitorFactoryClose(firm, book, current, company, 0, 0, rules), rules).Order.Units;
        void Check(int expected, string label)
        {
            int actual = PlanUnits();
            if (actual != expected) throw new InvalidOperationException($"replenishment {label}: expected {expected}, got {actual}");
        }

        int baseline = PlanUnits();
        if (baseline != 90) throw new InvalidOperationException($"replenishment baseline: expected 90, got {baseline}");
        previous.F13Service.Incident = new(GameMonth, true);
        previous.Inventory = 20;
        Check(baseline, "held old factory stock");
        previous.Inventory = 0;
        previous.InTransit.Add(new(GameMonth + 1, 30, 300));
        Check(baseline, "held old in-transit stock");
        previous.InTransit.Clear();
        book.Dealers.Shelves.Add(new(previous.Id, HomeRegion, 40, 100));
        Check(baseline, "held old dealer stock");
        previous.Inventory = 20;
        previous.InTransit.Add(new(GameMonth + 1, 30, 300));
        int blocked = PlanUnits();
        if (blocked != baseline) throw new InvalidOperationException("held old stock reduced the order");

        previous.F13Service.Incident = null;
        previous.RespinDue = 1;
        Check(baseline, "old model awaiting respin");
        previous.RespinDue = 0;
        previous.LaunchMonth = GameMonth + 1;
        Check(baseline, "old model not yet launched");
        previous.LaunchMonth = GameMonth;
        int saleable = PlanUnits();
        if (saleable != 0) throw new InvalidOperationException("saleable old inventory no longer substitutes");

        previous.F13Service.Incident = new(GameMonth, true);
        current.Inventory = 5;
        current.InTransit.Add(new(GameMonth + 1, 7, 70));
        book.Dealers.Shelves.Add(new(current.Id, HomeRegion, 8, 100));
        Check(70, "current-model direct, pipeline and dealer stock");
        // This is a planning assertion: the unchanged production path still caps requests by
        // capacity and components before calling FundBatch. A larger plan is not a funded lot.
        var planned = PlanUnits();
        double debit = 0;
        int funded = IndustryHardwareFactory.FundBatch(Math.Min(planned, Math.Min(12, current.F13Components.Available)), 10, 80,
            amount => { debit += amount; return true; });
        if (funded != 8 || debit != 80) throw new InvalidOperationException("replenishment probe exceeded the fixed funding or assembly budget");
        return new { baseline, blocked, saleable, currentCredits = planned, funded, debit };
    }

    private object RunNamedAssemblyLeaseCases()
    {
        int month = GameMonth;
        var lease = new IndustryCompetitorLease("assembly/A", "assembly/B", month, month + 5, 80, 24_000);
        int Slots(int staff, double protectedShare) => EffectiveRivalAssemblySlots(
            EmpireExploration.SplitStaff(staff, protectedShare).Delivery * 80, 1);
        var normal = AllocateRivalLeaseSlots([lease], month, _ => Slots(4, 0), _ => true).Single();
        int own = RivalNetAssemblySlots(320, 0, normal.Slots);
        int rented = RivalNetAssemblySlots(0, normal.Slots, 0);
        Check(own == 240 && rented == 80 && own + rented == 320, "owned and rented slots were double counted");

        var commitment = lease with { MonthlyUnits = 300 };
        var curtailed = AllocateRivalLeaseSlots([commitment], month, _ => Slots(4, .25), _ => true).Single();
        Check(curtailed.Slots == 240 && commitment.MonthlyUnits - curtailed.Slots == 60 &&
            RivalLeaseShortfallValue(commitment, curtailed.Slots) == 800, "exploration-protected seats counted as delivery or escaped the shortfall claim");

        // Material and funding limits are applied after reservations, never in the seller's delivery book.
        var empty = new FixF13Components();
        int fundedWhenNoComponents = IndustryHardwareFactory.FundBatch(Math.Min(rented, empty.Available), 20, 100_000,
            _ => throw new InvalidOperationException("debited idle buyer"));
        Check(fundedWhenNoComponents == 0 && RivalLeaseShortfallValue(lease, normal.Slots) == 0, "buyer's idle slots became a seller default");

        var second = lease with { Buyer = "assembly/C", MonthlyUnits = 180 };
        var first = lease with { Start = month - 1, MonthlyUnits = 170 };
        var sublet = lease with { Seller = "assembly/B", Buyer = "assembly/D", MonthlyUnits = 170 };
        int Physical(string name) => name == "assembly/A" ? Slots(4, .25) : 0;
        var competition = AllocateRivalLeaseSlots([second, sublet, first], month, Physical, _ => true);
        Check(competition.Single(x => x.Contract == first).Slots == 170 && competition.Single(x => x.Contract == second).Slots == 70 &&
            competition.Single(x => x.Contract == sublet).Slots == 0 && competition.Sum(x => x.Slots) == 240, "parallel leases oversubscribed or resold the same slots");
        Check(AllocateRivalLeaseSlots([commitment], month, _ => 0, _ => true).Single().Slots == 0, "closed supplier delivered slots");
        return new { own, rented, delivered = curtailed.Slots, shortfall = 60, claim = 800, contested = competition.Select(x => x.Slots).ToArray() };

        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }
    }

    private IndustryCompetitorLease[] _siliconClaimLeases;

    internal void PrepareSiliconLeaseClaims(int expectedMonth)
    {
        RequireLeaseProbe(!_closingMonth && expectedMonth == GameMonth + 1, "prepare before the next close");
        var actors = MarketRivals.Firms.Where(f => !f.AcquiredPlayerHardware && PopulationDeviceMaker(f) &&
            RivalStudio(f.Name) is { IsOperating: true } && PopulationCompany(f.Name)?.Divisions.Any(d => d.Kind == EmpireKind.Hardware) == true)
            .OrderBy(f => CompetitorCompanyId(f.Name)).Take(5).ToArray();
        RequireLeaseProbe(actors.Length == 5, "fixture needs five independent hardware rivals");
        foreach (var firm in new[] { actors[0], actors[2], actors[1] }) {
            var company = PopulationCompany(firm.Name);
            var hardware = company.Divisions.First(d => d.Kind == EmpireKind.Hardware);
            company.Divisions.RemoveAll(d => d != hardware);
            hardware.Quota = .25;
            firm.EmpireHoldings.Clear();
            firm.DivestedLines.Clear();
            var studio = RivalStudio(firm.Name);
            studio.IsListed = false;
            studio.EmployeeCount = 4;
            RequireLeaseProbe(ReadRivalLeaseSlots(firm) == 240, $"fixture supplier {firm.Name} must have 240 assembly slots");
        }

        var idle = actors[4];
        var model = new IndustryHardwareProduct {
            Id = idle.ModelQuarter + 1, Name = idle.Name,
            Blueprint = new() { Form = IndustryDevice.Home },
            F13Components = new() { Due = expectedMonth + 1 }
        };
        idle.Stage = 0;
        idle.Manufacturing = new() {
            Models = [model], PlanMonth = GameMonth,
            Order = new(GameMonth, model.Id, 80, 2, 0, 0, 0)
        };
        Industry.FactoryPlans.RemoveAll(p => p.Company == idle.Name);

        IndustryCompetitorLease Contract(int seller, int buyer, int slots, double prepaid) =>
            new(actors[seller].Name, actors[buyer].Name, expectedMonth, expectedMonth + 5, slots, prepaid);
        // The third obligation would easily clear the claims gate if zero builds were treated as zero delivery.
        _siliconClaimLeases = [Contract(0, 1, 300, 24_000), Contract(2, 3, 300, 600_000), Contract(1, 4, 80, 600_000)];
        Industry.Competitors.Leases.RemoveAll(l => actors.Any(f => l.Seller == f.Name || l.Buyer == f.Name));
        Industry.Competitors.Leases.AddRange(_siliconClaimLeases);
    }

    internal SiliconLeaseClaimEvidence CaptureSiliconLeaseClaims(int expectedMonth)
    {
        var contracts = _siliconClaimLeases;
        RequireLeaseProbe(contracts?.Length == 3 && contracts[0].Start == expectedMonth &&
            _rivalLeaseMonth == expectedMonth && ReferenceEquals(_rivalLeaseCampaign, Industry), "expected the real production lease snapshot");
        var delivery = ReadRivalLeaseDelivery();
        int Slots(IndustryCompetitorLease lease) => delivery.Single(row => row.Contract == lease).Slots;
        int low = Slots(contracts[0]), high = Slots(contracts[1]), idle = Slots(contracts[2]);
        RequireLeaseProbe(low == 240 && high == 240 && idle == 80 &&
            RivalLeaseShortfallValue(contracts[0], low) == 800 && RivalLeaseShortfallValue(contracts[1], high) == 20_000,
            $"production snapshot did not deliver 240/240/80; got {low}/{high}/{idle}");
        var firm = FindRivalFirm(contracts[2].Buyer);
        var book = firm?.Manufacturing;
        var model = book?.Models.SingleOrDefault(p => p.Id == firm.ModelQuarter + 1);
        var goods = EBook.Published.Applied.SingleOrDefault(v => v.Id.Close == expectedMonth &&
            v.Id.Actor == IndustryReplay.StudioKey(contracts[2].Buyer) && v.Id.Business == "factory" && v.Entry is WorldEconomy.Goods);
        RequireLeaseProbe(book?.ProductionMonth == expectedMonth && book.Built == 0 && model?.F13Components.Available == 0 &&
            goods?.Entry is WorldEconomy.Goods { Capacity: >= 80, Made: 0 }, "idle buyer did not reach real production with leased capacity and no kits");
        return VerifySiliconLeaseClaimState(contracts, expectedMonth, false);
    }

    internal SiliconLeaseClaimEvidence VerifySiliconLeaseClaims(SiliconLeaseClaimEvidence before, int expectedMonth)
    {
        RequireLeaseProbe(before?.Month == expectedMonth && _siliconClaimLeases == null, "expected freshly reopened career");
        var after = VerifySiliconLeaseClaimState(before.Contracts, expectedMonth, true);
        RequireLeaseProbe(after.Claim == before.Claim, "persisted claim changed after reopening");
        return after;
    }

    private SiliconLeaseClaimEvidence VerifySiliconLeaseClaimState(IndustryCompetitorLease[] contracts, int month, bool reloaded)
    {
        RequireLeaseProbe(!_closingMonth && GameMonth == month && Industry.F24RegulationMonth == month, "expected settled F24 month");
        RequireLeaseProbe(contracts.All(c => Industry.Competitors.Leases.Count(l => l == c) == 1), "test contracts missing or duplicated");
        string Id(IndustryCompetitorLease c) => $"delivery/{month}/{c.Buyer}/{c.Seller}/fab-lease/{c.Start}/{c.Until}";
        F24LegalClaim ReadClaim()
        {
            var ids = contracts.Select(Id).ToArray();
            var rows = Industry.F24LegalClaims.Where(c => ids.Contains(c.Id)).ToArray();
            RequireLeaseProbe(rows.Length == 1 && rows[0].Id == ids[1] &&
                rows[0].Kind == F24ClaimKind.CommercialDelivery && rows[0].Status == F24ClaimStatus.Eligible &&
                rows[0].IncidentMonth == month && rows[0].EvidenceAmount == 20_000m,
                "expected exactly the 20,000 claim; below-threshold and idle-buyer claims must be absent");
            return rows[0];
        }
        // Assert the actual month close (or persisted row) first. Replay only to test idempotence.
        var claim = ReadClaim();
        ObserveF24LeaseDelivery();
        RequireLeaseProbe(ReadClaim() == claim, "same-month lease observation changed or duplicated the claim");
        return new(month, contracts, claim, reloaded);
    }

    private static void RequireLeaseProbe(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}

internal sealed record SiliconLeaseClaimEvidence(int Month, IndustryCompetitorLease[] Contracts, F24LegalClaim Claim, bool Reloaded);
#endif
