using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private sealed record CapacityPreviewRow(string Key, string Name, IndustryChipAllocationPriority Phase,
        int Requested, int Allocated, int ContractUnits, double Relationship);

    private static string CapacityText(string zh, string en, string ar) => Loc.IsRTL ? ar : Loc.UiText(zh, en);

    private static string CapacityPhaseName(IndustryChipAllocationPriority phase) => phase switch {
        IndustryChipAllocationPriority.Contract => CapacityText("合同", "Contracts", "العقود"),
        IndustryChipAllocationPriority.Flagship => CapacityText("旗舰", "Flagship", "الطرازات الرئيسية"),
        IndustryChipAllocationPriority.Slim => CapacityText("薄版", "Slim", "الطرازات النحيفة"),
        _ => CapacityText("现货代工", "Spot foundry", "التصنيع الفوري لدى المسابك")
    };

    private void DrawHardwareCapacityPreview(VBoxContainer sheet)
    {
        var card = WorkspaceUi.Card(sheet);
        void Redraw()
        {
            WorkspaceUi.Clear(card);
            var (rows, capacity, unused) = PreviewHardwareCapacity();
            WorkspaceUi.Heading(card, CapacityText("产能调配预览", "Production allocation preview", "معاينة توزيع الطاقة الإنتاجية"));
            card.AddChild(WorkspaceUi.Text(CapacityText(
                "按上期零售订单和已登记的芯片订单估算，未扣现金限制及企业中标生产。",
                "Estimate from last month's retail orders and booked chip orders, before cash limits and design-win production.",
                "تقدير يستند إلى طلبات التجزئة للشهر الماضي وطلبات الشرائح المسجلة، قبل احتساب السيولة وإنتاج عقود التصميم.")));
            card.AddChild(WorkspaceUi.Text(Loc.TrF("ui.line_available", capacity, unused)));
            foreach (var phase in Enum.GetValues<IndustryChipAllocationPriority>()) {
                var group = rows.Where(r => r.Phase == phase).ToArray();
                if (group.Length == 0) continue;
                WorkspaceUi.Heading(card, CapacityPhaseName(phase));
                foreach (var row in group) {
                    card.AddChild(WorkspaceUi.Text(Loc.TrF("ui.line_allocated", row.Name, row.Allocated, row.Requested)));
                    if (group.First(r => r.ContractUnits == row.ContractUnits && r.Relationship == row.Relationship).Key == row.Key) continue;
                    var prioritize = WorkspaceUi.ActionButton(CapacityText("本档优先", "Prioritize within tier", "الأولوية داخل الفئة"),
                        () => { if (PrioritizeHardwareCapacity(row.Key)) Redraw(); });
                    prioritize.Disabled = _closingMonth || _gameOver || ModDecisionReadOnly;
                    card.AddChild(prioritize);
                }
            }
        }
        Redraw();
    }

    private bool PrioritizeHardwareCapacity(string key)
    {
        if (!HasIndustryCampaign || _closingMonth || _gameOver || ModDecisionReadOnly) return false;
        var ranks = Hardware.ProductionPriority ??= new(StringComparer.Ordinal);
        var ordered = ranks.Where(pair => pair.Key != key).OrderBy(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => pair.Key).Append(key).ToArray();
        for (int i = 0; i < ordered.Length; i++) ranks[ordered[i]] = i + 1;
        return true;
    }

    private (CapacityPreviewRow[] Rows, long Capacity, long Remaining) PreviewHardwareCapacity()
    {
        int month = Math.Max(GameMonth, Hardware.LastMonth + 1);
        double availability = HardwareProductionAvailability;
        var models = Hardware.Products.Where(p => !p.Retired && !p.Runout && p.LaunchMonth <= month && p.RespinDue <= 0 &&
            (p.ShippedUnits > 0 || HardwareFirstShipmentError(p).Length == 0)).ToArray();
        bool optical = OpticalLineInUse || models.Any(p => p.Blueprint.Medium == IndustryMedium.Disc && p.LastSale.Orders > 0);
        var lines = Hardware.Lines.Select(source => {
            var line = new IndustryHardwareLine { Process = source.Process, Tooling = source.Tooling,
                RetoolUntil = source.RetoolUntil, Expansions = source.Expansions };
            IndustryHardwareFactory.PrepareLine(line, month, IndustryEngineeringFactor,
                line.Tooling == IndustryTooling.Disc && !optical ? 0 : availability);
            return line;
        }).ToArray();
        int[] lineUnits = lines.Select((line, i) => IndustryHardwareCapacityPlan.LineUnits(line, LineProductionFactor(Hardware.Lines[i]))).ToArray();
        var plan = new IndustryHardwareCapacityPlan(lineUnits);
        int[] bids = HardwareProductionBids(availability);
        var spot = new Dictionary<(string Supplier, int Process), double>();
        var rows = new List<CapacityPreviewRow>();
        var orders = HardwareDevelopment.PrioritizedOrders(month).Where(order => HardwareDevelopment.Chips.Find(c => c.Id == order.ChipId)
            is { } chip && CanSupplyChip(chip, order.BuyerId, ChipBuyerRegion(order.BuyerId), order.ContractUnits > 0)).ToArray();
        var chipRequests = ChipCapacityRequests(month, orders).Where(r => r.Chip.Spec.OwnerId == PlayerTechCompany).ToArray();
        var chipAvailable = chipRequests.Select(r => r.Chip).Distinct().ToDictionary(c => c, c =>
            Math.Max(0L, (long)(c.Stock?.Inventory ?? 0) + (c.Stock?.InTransit.Sum(lot => (long)lot.Units) ?? 0) -
                orders.Where(o => !o.B08CutChip && o.ChipId == c.Id).Sum(o => (long)o.Units)));
        double chipWafers = month == GameMonth && HardwareDevelopment.ChipFabUseMonth == month ?
            HardwareDevelopment.ChipFabWafersUsed.GetValueOrDefault(PlayerTechCompany) : 0;
        double rawWafers = SiliconOwnedAvailable(PlayerTechCompany, F15ChipRules.WaferCapacity(ChipFabTier(PlayerTechCompany), 1), month);
        var firstWafers = chipRequests.Select(r => r.Chip).Distinct().ToDictionary(c => c, c => c.InitialWafersRemaining);
        var built = new Dictionary<IndustryHardwareProduct, int>();
        var contracted = new Dictionary<IndustryHardwareProduct, int>();
        int AllocateSpot(IndustryHardwareBlueprint board, int requested, double load, double packageLoad, Func<RegionalFoundry, bool> eligible = null)
        {
            int process = board.ChipId == null ? FoundryProcess(board) : 0;
            int bid = (int)board.Bid;
            int total = 0;
            foreach (var foundry in OrderSpotFoundries(RegionalFoundries().Where(f => eligible?.Invoke(f) ?? true),
                board.Bid, process, month, f => f.LeadMonths)) {
                if (total >= requested || bids[bid] <= 0) break;
                var key = (foundry.Id, process);
                int accepted = Math.Min(requested - total, Math.Min(bids[bid], B08RemainingSpotUnits(foundry, month, process, load, spot, packageLoad)));
                if (accepted <= 0) continue;
                spot[key] = spot.GetValueOrDefault(key) + accepted * load;
                if (process != 0) {
                    var packKey = (foundry.Id, -1);
                    spot[packKey] = spot.GetValueOrDefault(packKey) + accepted * packageLoad;
                }
                bids[bid] -= accepted;
                total += accepted;
            }
            return total;
        }
        foreach (var phase in Enum.GetValues<IndustryChipAllocationPriority>()) {
            var work = new List<(string Key, int ContractUnits, double Relationship, Action Estimate)>();
            foreach (var request in chipRequests.Where(r => r.Priority == phase)) {
                var chip = request.Chip;
                string key = CapacityKey(chip);
                work.Add((key, request.ContractUnits, request.Relationship, () => {
                    var stock = chip.Stock ?? NewChipStock(chip.Spec);
                    var policy = chip.OperatingPolicy;
                    var quote = ChipProductionQuote(chip, stock);
                    bool own = phase is IndustryChipAllocationPriority.Flagship or IndustryChipAllocationPriority.Slim ||
                        phase == IndustryChipAllocationPriority.Contract && request.FirstBatchWafers <= 0;
                    var launch = request with { FirstBatchWafers = Math.Min(request.FirstBatchWafers, firstWafers[chip]), Target = 0 };
                    int needed = (int)Math.Max(Math.Max(0, request.Target - chipAvailable[chip]), ChipCapacityTarget(launch, stock, own));
                    if (needed == 0) return;
                    int reserved = phase == IndustryChipAllocationPriority.Contract && policy.Manufacturing != IndustryChipManufacturing.OwnOnly
                        ? Math.Min(needed, ChipFoundryReservations(chip, month)) : 0;
                    int onLine = !request.OnlyReservation && phase != IndustryChipAllocationPriority.Spot && ChipManufacturingRoute(chip.Spec, true, policy.Manufacturing)
                        ? (int)Math.Clamp(Math.Floor(Math.Min(rawWafers, ChipOwnedWaferCapacity(chip.Spec) - chipWafers) * quote.Wafer.GoodPerWafer), 0, needed - reserved) : 0;
                    double ownStarts = IndustryHardwareFactory.WaferStarts(onLine, quote.Wafer);
                    chipWafers += ownStarts;
                    rawWafers -= ownStarts;
                    var board = stock.Blueprint with { Bid = policy.FoundryBid };
                    int external = phase == IndustryChipAllocationPriority.Spot && policy.Manufacturing != IndustryChipManufacturing.OwnOnly
                        ? AllocateSpot(board, needed, B08FoundryLoad(quote.Foundry), 1 + SiliconCutRatio(stock, quote.Foundry), f => ChipFoundryEligible(chip.Spec, f)) : 0;
                    int units = reserved + onLine + external;
                    firstWafers[chip] = Math.Max(0, firstWafers[chip] - IndustryHardwareFactory.WaferStarts(reserved + external, quote.Foundry) -
                        IndustryHardwareFactory.WaferStarts(onLine, quote.Wafer));
                    chipAvailable[chip] += units;
                    rows.Add(new(key, chip.Spec.Name, phase, needed, units, request.ContractUnits, request.Relationship));
                }));
            }
            foreach (var model in models.Where(p => phase is IndustryChipAllocationPriority.Contract or IndustryChipAllocationPriority.Spot
                ? p.Overflow && p.Blueprint.ChipId == null : IndustryHardwareCapacityPlan.ModelPriority(p) == phase)) {
                string key = CapacityKey(model);
                work.Add((key, 0, 0, () => {
                    int demand = model.LastSale.Orders;
                    long received = model.InTransit.Where(l => l.DueMonth <= month).Sum(l => (long)l.Units);
                    var stock = new IndustryHardwareProduct { StockTarget = model.StockTarget,
                        Inventory = (int)Math.Min(int.MaxValue, model.Inventory + received) };
                    var pipeline = model.InTransit.Where(l => l.DueMonth > month).ToArray();
                    long booked = pipeline.Sum(l => (long)l.Units);
                    int components = IndustryHardwareCapacityPlan.ComponentLimit(model, HardwareDevelopment, PlayerAssemblyOrder(model));
                    if (model.F13Components.LastMonth >= 0 || model.ShippedUnits == 0) {
                        var parts = model.F13Components;
                        long delivery = parts.Due <= month ? Math.Min((long)parts.Memory + parts.MemoryOrdered, (long)parts.Media + parts.MediaOrdered) : parts.Available;
                        components = (int)Math.Min(components, delivery);
                    }
                    int reserved = contracted.GetValueOrDefault(model);
                    int made = built.GetValueOrDefault(model);
                    int needed;
                    int units;
                    if (phase is IndustryChipAllocationPriority.Flagship or IndustryChipAllocationPriority.Slim) {
                        needed = Math.Max(0, Math.Min(IndustryHardwareFactory.OwnDemand(stock, demand, booked), components) - reserved);
                        units = plan.Allocate(needed, i => lines[i].Fits(model.Blueprint) ? plan.Remaining[i] : 0,
                            (i, offered) => {
                                if (!model.Blueprint.Asic || model.Blueprint.ChipId != null) return offered;
                                var wafer = ApplyProductionRamp(HardwareQuoteForBid(model.Blueprint, 1, model.CrossArchitecture,
                                    model.Blueprint.Bid, Hardware.Lines[i]), model).Wafer;
                                double free = Math.Max(0, F15ChipRules.WaferCapacity(ChipFabTier(PlayerTechCompany), model.Blueprint.Process) - chipWafers);
                                int accepted = Math.Min(offered, B08WholeUnits(Math.Max(0, Math.Min(free, rawWafers)), wafer.GoodPerWafer));
                                double starts = IndustryHardwareFactory.WaferStarts(accepted, wafer);
                                chipWafers += starts;
                                rawWafers -= starts;
                                return accepted;
                            }, i => IndustryHardwareCapacityPlan.LineRank(lines[i]));
                        built[model] = units;
                    } else {
                        var load = B08FoundryLoads(model);
                        var foundry = SpotFoundry(model.Blueprint, month, spot, b08Load: load.Wafer, packageLoad: load.Packages);
                        int lead = (foundry?.LeadMonths ?? IndustryHardwareFactory.OwnLead) + Engineering.PdkDelay;
                        needed = Math.Max(0, IndustryHardwareFactory.ExternalDemand(stock, demand, made, booked,
                            pipeline.Where(l => !l.OwnLine).Sum(l => (long)l.Units), lead, components) - reserved);
                        if (phase == IndustryChipAllocationPriority.Contract) {
                            long available = Engineering.FoundryCommitments.Where(c => c.ChipId == null && c.Product == model.Id && c.Start <= month && month < c.End)
                                .Sum(c => (long)FoundryDeliverable(c, month));
                            if (Engineering.ContractProduct == model.Id && Engineering.ContractActive(month, model.Blueprint.Process))
                                available += LegacyPlayerDeliverable(month);
                            if (available == 0) return;
                            units = (int)Math.Min(needed, available);
                            contracted[model] = units;
                        } else units = AllocateSpot(model.Blueprint, needed, load.Wafer, load.Packages);
                    }
                    rows.Add(new(key, model.Name, phase, needed, units, 0, 0));
                }));
            }
            foreach (var item in CapacityOrder(work, b => b.ContractUnits, b => b.Relationship, b => CapacityRank(b.Key))) item.Estimate();
        }
        return (rows.ToArray(), lineUnits.Sum(n => (long)n), plan.Remaining.Sum(n => (long)n));
    }
}
