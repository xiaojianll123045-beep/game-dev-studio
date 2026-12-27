using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private string EngineeringFabRegion => Empire.Find(EmpireKind.Fab)?.Hub ?? LatestFactoryReceipt(Hardware.Lines)?.Region ?? HomeRegion;
    private double EngineeringTradeRisk(string region)
    {
        if (ActiveIncident("tariff")) return 1;
        if (Empire.Find(EmpireKind.Fab)?.Hub == region) return EmpireRegionalToolRisk;
        var regions = EmpireRules.Value.Regions;
        string legacyRegion = EconomicRegionCatalog.LegacyId(region);
        var policy = regions.FirstOrDefault(row => row.Id == region) ??
            regions.FirstOrDefault(row => row.Id == legacyRegion);
        if (policy == null) throw new ArgumentException("Unknown equipment trade region", nameof(region));
        return EmpireState.Tariff(IndustryYear, policy);
    }
    private double EngineeringMemoryPrice => ActiveIncident("fire") ? Math.Max(2.5, EmpireMemoryPriceIndex) : EmpireMemoryPriceIndex;
    private bool EngineeringEmbargo => Empire.EmbargoStart >= 0 && GameMonth < Empire.EmbargoStart + 48;
    internal double HardwareEngineeringRivalProcess(int process) => Engineering.RivalDensity.GetValueOrDefault(process,
        HardwareEngineeringPhysics.Density(process, 0, true, false, 1));
    // Only the hiring settlement has the number of departed process specialists actually recruited.
    internal void HardwareEngineeringProcessHire(int process, double hiredFraction)
    {
        if (process is < 1 or > 8 || !double.IsFinite(hiredFraction) || hiredFraction <= 0) return;
        Engineering.PoachedProcess[process] = Math.Min(1, Engineering.PoachedProcess.GetValueOrDefault(process) + hiredFraction);
    }
    private void EngineeringIndustryOrders()
    {
        var e = Engineering;
        foreach (var f in MarketRivals.Firms.Where(IndependentRival).OrderBy(f => f.Name, StringComparer.Ordinal)) {
            if (f.Manufacturing != null) continue; // The production phase already posted actual wafer starts.
            foreach (var row in f.ShippedModels.OrderBy(p => p.Key)) {
                string key = f.Name + "/" + row.Key;
                long total = row.Value.Players;
                long previous = e.ObservedFoundryOrders.GetValueOrDefault(key, e.OrdersInitialized ? 0 : total);
                e.ObservedFoundryOrders[key] = total;
                if (total <= previous || !HasRivalSample(f, row.Key, GameMonth, out _, out var board)) continue;
                int process = board.Process;
                int units = (int)Math.Min(int.MaxValue, total - previous);
                if (f.Asset != "foundry" && f.DivestedLines.Count == 0) {
                    var quote = HardwareEngineeringPhysics.Evaluate(board, e.FoundryStarts.GetValueOrDefault(process), true, false, 1, 1, 0);
                    e.FoundryStarts[process] = e.FoundryStarts.GetValueOrDefault(process) + units / Math.Max(.001, quote.GoodPerWafer);
                }
            }
        }
        e.OrdersInitialized = true;
        foreach (int process in e.WaferStarts.Keys.Concat(e.PoachedProcess.Keys).Distinct().OrderBy(p => p)) {
            double own = HardwareEngineeringPhysics.Density(process, e.WaferStarts.GetValueOrDefault(process), false, false, 1);
            bool shared = e.SharedNodes.Contains(process);
            e.RivalDensity[process] = HardwareEngineeringPhysics.Leak(HardwareEngineeringRivalProcess(process), own, e.PoachedProcess.GetValueOrDefault(process), shared);
        }
        e.PoachedProcess.Clear();
    }
    private bool TryQuoteDesignWin(IndustryHardwareProduct part, out IndustryRivalFirm buyer, out IndustryHardwareQuote quote)
    {
        buyer = null;
        quote = default;
        var e = Engineering;
        if (e.LastDesignWinYear == IndustryYear || e.DesignWinUntil > GameMonth || e.DesignWinTransit.Count > 0 ||
            part is not { Retired: false, FirstSale: not null } ||
            part.Blueprint.Form is not (IndustryDevice.GraphicsCard or IndustryDevice.Coprocessor or IndustryDevice.BaseStation) ||
            !EquipmentMarketAvailable) return false;
        buyer = MarketRivals.Firms.Where(f => PopulationDeviceMaker(f) && !DipReplaced(f.Name, RivalPlayer) && f.ShippedModels.Count > 0)
            .OrderByDescending(f => f.LastOrders).ThenBy(f => f.Name, StringComparer.Ordinal).FirstOrDefault();
        if (buyer == null) return false;
        quote = HardwareQuote(part.Blueprint, 1, part.CrossArchitecture);
        return quote.Watts <= quote.Envelope.Watts * .85 && Math.Min(quote.UnitBom, quote.OutsourcedBom) <= quote.Envelope.Price * .75;
    }

    private IndustryRivalFirm DesignWinSecondSource(IndustryRivalFirm buyer) => MarketRivals.Firms
        .Where(f => IndependentRival(f) && f != buyer && OwnRivalFab(f))
        .OrderByDescending(f => f.Asset == "foundry").ThenBy(f => f.Name, StringComparer.Ordinal).FirstOrDefault();

    private bool EngineeringSignDesignWin(IndustryHardwareProduct p, bool secondSource)
    {
        if (!TryQuoteDesignWin(p, out var buyer, out var quote)) return false;
        var source = secondSource ? DesignWinSecondSource(buyer) : null;
        if (secondSource && source == null) return false;
        var e = Engineering;
        e.DesignWinProduct = p.Id; e.DesignWinBuyer = buyer.Name; e.SecondSource = secondSource; e.DesignWinUntil = GameMonth + HardwareEngineeringBalance.Int("fabContractMonths") + 1; e.LastDesignWinYear = IndustryYear;
        DipPact(buyer.Name,RivalPlayer,CompetitorPact.DesignWin,e.DesignWinUntil);
        if (secondSource) {
            DipPact(source.Name,RivalPlayer,CompetitorPact.SecondSource,e.DesignWinUntil);
            source.Performance = Math.Max(source.Performance, quote.Performance);
            int node = p.Blueprint.Process;
            e.RivalDensity[node] = Math.Min(HardwareEngineeringRivalProcess(node), HardwareEngineeringPhysics.Density(node, e.WaferStarts.GetValueOrDefault(node), false, false, 1));
        }
        return true;
    }
    private void EndEngineeringDesignWin()
    {
        var e = Engineering;
        // Prepaid lots still belong to the manufacturer when the customer stops buying.
        Hardware.Products.Find(p => p.Id == e.DesignWinProduct)?.InTransit.AddRange(e.DesignWinTransit);
        e.DesignWinTransit.Clear();
        DipPair(e.DesignWinBuyer, RivalPlayer)?.End(CompetitorPact.DesignWin, GameMonth);
        if (e.SecondSource && e.DesignWinUntil > GameMonth) {
            foreach (int id in Diplomacy.Peers(0))
                Diplomacy.PairById(0, id)?.End(CompetitorPact.SecondSource, GameMonth);
        }
        e.DesignWinUntil = Math.Min(e.DesignWinUntil, GameMonth);
    }

    private void EngineeringFulfillDesignWin(int[] bids)
    {
        var e = Engineering;
        if (GameMonth >= e.DesignWinUntil && e.DesignWinTransit.Count == 0 || Hardware.Products.Find(p => p.Id == e.DesignWinProduct) is not {} p) return;
        var buyer = RivalStudio(e.DesignWinBuyer);
        if (buyer == null || DipReplaced(e.DesignWinBuyer, RivalPlayer)) {
            EndEngineeringDesignWin();
            return;
        }
        var q = ApplyProductionRamp(HardwareQuote(p.Blueprint, 1, p.CrossArchitecture), p);
        int planned = GameMonth >= e.DesignWinUntil ? 0 : HardwareEngineeringBalance.Int("designWinUnits") * (e.SecondSource ? 2 : 1);
        double price = q.Envelope.Price * .80 * DipRate(buyer.Name);
        int need = (int)Math.Min(planned, Math.Max(0, buyer.Money) / price);
        if (p.F13Service.Incident != null) return;
        string componentOrder = PlayerAssemblyOrder(p);
        OpenAssemblySupply(p, need + p.LastSale.Orders, EngineeringFabRegion);
        BalanceAssemblySupply(p, EngineeringFabRegion);
        int components = Math.Min(p.F13Components.Available, IndustryHardwareCapacityPlan.ComponentLimit(p, HardwareDevelopment, componentOrder));
        int delivered = 0;
        IndustryHardwareFactory.FoundryIntake intake = default;
        var due = e.DesignWinTransit.Where(l => l.DueMonth <= GameMonth).ToArray();
        foreach (var lot in due) {
            intake = intake.WithArrival(lot, GameMonth);
            p.VerifiedProductionWafers += lot.LearningWafers;
            // Stock for this B2B contract was prepaid when the foundry accepted the order.
            int shipped = (int)Math.Min(lot.Units, Math.Max(0, Math.Floor(buyer.Money / price) - delivered));
            delivered += shipped;
            e.DesignWinTransit.Remove(lot);
            if (lot.Units > shipped) e.DesignWinTransit.Add(lot with {
                DueMonth = GameMonth + 1, Units = lot.Units - shipped,
                Cost = lot.Cost * (lot.Units - shipped) / lot.Units, FoundryPurchase = null, LearningWafers = 0
            });
        }
        string region = EngineeringFabRegion;
        if (intake.Units > 0) PostFoundryIntake("player", EconomyArea(region), p.Id, intake);
        int fromFoundry = delivered;
        foreach (var line in Hardware.Lines.Where(l => l.Fits(p.Blueprint))) {
            int requestedOnLine = Math.Min(components, Math.Min(need - delivered, line.Capacity - line.LastBuilt - line.Reserved));
            int feasible = B08LimitOwnedSilicon(PlayerTechCompany, p.Blueprint, requestedOnLine, q.Wafer);
            int made = IndustryHardwareFactory.FundBatch(feasible, q.FabInvoice, _res.Money, n => HardwareSpend(n, "production", p.Name));
            double chipBasis = TakeAssemblyChips(p, componentOrder, made);
            p.F13Components.Use(made);
            components -= made;
            if (p.Blueprint.ChipId == null) p.BinBook.Split(GameMonth, GameMonth, made, made * q.FabInvoice + chipBasis, p.Blueprint, q.Wafer);
            line.LastBuilt += made; delivered += made;
            if (made > 0 && p.Blueprint.ChipId == null) {
                if (p.Blueprint.Asic) {
                    double starts = IndustryHardwareFactory.WaferStarts(made, q.Wafer);
                    B08DebitOwnedWafers(PlayerTechCompany, starts);
                    p.VerifiedProductionWafers += starts;
                }
                e.WaferStarts[p.Blueprint.Process] = e.WaferStarts.GetValueOrDefault(p.Blueprint.Process) + IndustryHardwareFactory.WaferStarts(made, q.Wafer);
            }
        }
        int bid = (int)p.Blueprint.Bid;
        int requested = Math.Max(0, need - delivered - e.DesignWinTransit.Sum(l => l.Units));
        if (p.Blueprint.ChipId != null) {
            int lead = IndustryHardwareDesign.LeadMonths(p.Blueprint.Bid) + e.PdkDelay;
            if (GameMonth + lead < e.DesignWinUntil) {
                int assembled = IndustryHardwareFactory.FundBatch(Math.Min(components, Math.Min(requested, bids[bid])),
                    q.FoundryInvoice, _res.Money, n => HardwareSpend(n, "production", p.Name));
                if (assembled > 0) {
                    p.F13Components.Use(assembled);
                    bids[bid] -= assembled;
                    e.DesignWinTransit.Add(IndustryHardwareFactory.PaidLot(p, GameMonth, lead, assembled, q.FoundryInvoice,
                        componentBasis: TakeAssemblyChips(p, componentOrder, assembled)));
                }
            }
        } else if (requested > 0 && q.Foundry.GoodPerWafer > 0) {
            QueueFoundrySpot(PlayerTechCompany, "design-win/" + CapacityKey(p), p, e.PdkDelay, CapacityRank(CapacityKey(p)),
                supplier => requested > 0 && bids[bid] > 0 && p.F13Components.Available > 0 &&
                    GameMonth + FoundrySpotLead(p, supplier, e.PdkDelay) < e.DesignWinUntil,
                supplier => {
                    if (supplier == null) return;
                    int start = p.InTransit.Count;
                    var batch = FillSpotFoundry(p, Math.Min(p.F13Components.Available, Math.Min(requested, bids[bid])), q.Foundry, supplier);
                    if (batch.Units == 0) return;
                    e.SharedNodes.Add(p.Blueprint.Process);
                    e.FoundryStarts[p.Blueprint.Process] = e.FoundryStarts.GetValueOrDefault(p.Blueprint.Process) +
                        IndustryHardwareFactory.WaferStarts(batch.Units, q.Foundry);
                    p.F13Components.Use(batch.Units);
                    bids[bid] -= batch.Units;
                    requested -= batch.Units;
                    e.DesignWinTransit.Add(p.InTransit[start]);
                    p.InTransit.RemoveAt(start);
                }, B08FoundryLoad(q.Foundry), 1 + SiliconCutRatio(p, q.Foundry));
        }
        if (p.Blueprint.ChipId != null) QueueAssemblyComponents(p, componentOrder, PlayerTechCompany, need + p.LastSale.Orders);
        int ordered = Math.Max(need, delivered);
        double gross = delivered * price;
        DipSupply(buyer.Name, RivalPlayer, ordered * price, gross,
            1 - Math.Min(q.UnitBom, q.OutsourcedBom) / price, DipRate(buyer.Name) < 1,
            undelivered: (ordered - delivered) * price);
        PostDesignWinSettlement(region, p, ordered, delivered, fromFoundry, gross);
        if (delivered == 0) return;
        buyer.PostCash(-((float)gross), StudioCashKind.Contract, "foundry-delivery");
        HardwareEarn(gross, "hardware", p.Name); e.DesignWinUnits += delivered; e.DesignWinReceipts += gross;
        RecordIndustryTechnologyProduction(p.Blueprint, delivered);
    }
}
