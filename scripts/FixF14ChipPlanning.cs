using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record ChipSystemOption(string ChipId, string Name, string Supplier, IndustryHardwareBlueprint Blueprint,
    string Reason, double UnitPrice, double AssemblyCost, double Performance, double Watts, int AvailableUnits,
    int ReservedUnits, int LeadMonths, double Score, string InstructionSet, int QuotedUnits, int ContractUnits, double TotalComponentCost);

internal static class FixF14ChipPlanning
{
    internal static bool Fits(IndustryChipKind chip, IndustryDevice device) => chip switch {
        IndustryChipKind.Graphics => device is IndustryDevice.GraphicsCard or IndustryDevice.Desktop or IndustryDevice.Arcade,
        IndustryChipKind.Coprocessor => device is IndustryDevice.Coprocessor or IndustryDevice.Peripheral,
        IndustryChipKind.Soc => device is IndustryDevice.Handheld or IndustryDevice.Touch or IndustryDevice.Home or IndustryDevice.Peripheral,
        _ => device is IndustryDevice.Desktop or IndustryDevice.Home or IndustryDevice.Arcade or IndustryDevice.BaseStation
    };

    internal static double Score(double performance, double watts, double cost, int available, int demand, int lead,
        double supplyWeight, double leadPenalty)
    {
        double coverage = Math.Clamp((double)available / Math.Max(1, demand), 0, 1);
        return performance * (1 - supplyWeight * (1 - coverage)) /
            (Math.Max(1, cost) * (1 + Math.Max(0, watts) / 100) * (1 + leadPenalty * lead));
    }
}

public partial class GameManager
{
    private static IndustryHardwareBlueprint BindSystemChip(IndustryHardwareBlueprint board, IndustryChipProject chip) =>
        RivalSoftwareStack(F15ChipRules.ApplyChip(board with {
            Memory = Math.Min(board.Memory, HardwareEngineeringStack.MemoryTiers(chip.Spec.Architecture.Complexity + 1))
        }, chip));

    private static bool SystemChipMatchesBoard(IndustryChipProject chip, IndustryHardwareBlueprint board) =>
        F15ChipRules.ApplyChip(board, chip) == board;

    internal ChipSystemOption[] PreviewHardwareSystemChips(IndustryHardwareBlueprint board, int units) => board == null ? [] :
        SystemChipOptions(board, PlayerTechCompany, units, null).ToArray();

    private IEnumerable<ChipSystemOption> SystemChipOptions(IndustryHardwareBlueprint reference, string buyer, int units, IndustryRivalFirm firm)
    {
        int month = GameMonth + 1;
        foreach (var chip in HardwareDevelopment.Chips) {
            bool own = chip.Spec.OwnerId == buyer;
            int demand = units > 0 ? units : own ? 1 : ReadChipSupplyTerms(chip).MinimumUnits;
            if (!own && (chip.PublishedMonth > GameMonth || !chip.PublishedMonth.HasValue)) continue;
            var option = BindSystemChip(reference, chip);
            bool compatible = ChipFitsForm(chip.Spec.Kind, reference.Form) && (reference.ChipId != null || reference.OfficeBuild == null ||
                option.Architecture == reference.Architecture && option.Risc == reference.Risc) &&
                (reference.Compatibility != IndustryCompatibility.LegacyChip || option.Risc == reference.Risc);
            var trade = chip.PublishedMonth.HasValue ? PreviewChipTrade(chip, buyer, demand, month) : new ChipTradePreview(null, demand, 0, 0, month, 0);
            var quote = firm == null ? HardwareQuote(option, 1, false) : RivalBoardQuote(firm, option);
            int inventory = chip.Stock?.Inventory ?? 0;
            long due = chip.Stock?.InTransit.Where(l => l.DueMonth <= month).Sum(l => (long)l.Units) ?? 0;
            long commitments = HardwareDevelopment.ChipAgreements.Where(a => a.ChipId == chip.Id && a.BuyerId != buyer &&
                a.StartMonth <= month && month < a.EndMonth).Sum(a => (long)a.MonthlyUnits);
            long queued = HardwareDevelopment.Orders.Where(o => o.ChipId == chip.Id && o.BuyerId != buyer &&
                o.DeliveryMonth <= month && o.ContractUnits == 0).Sum(o => (long)o.Units);
            int available = (int)Math.Clamp(inventory + due - commitments - queued, 0, int.MaxValue);
            int reserved = ChipFoundryReservations(chip, month);
            int lead = available > 0 ? 1 : Math.Max(1, (chip.Stock?.InTransit.Select(l => l.DueMonth).DefaultIfEmpty(month + 2).Min() ?? month + 2) - GameMonth);
            string reason = !compatible || quote.ThermalBlocked || quote.VolumeBlocked || !MaskFits(option)
                ? ChipReason(IncompatibleChip) : trade.Reason;
            double assembly = firm != null && OwnRivalFab(firm) ? quote.FabInvoice : quote.FoundryInvoice;
            if (firm != null && !OwnRivalFab(firm) && SpotFoundry(option, month) is { } vendor) {
                decimal invoice = (decimal)(assembly * vendor.PriceFactor);
                var (duty, freight) = FoundryLanding(ChipBuyerRegion(buyer), vendor.Region, invoice, option, true);
                assembly = (double)(invoice + duty + freight);
            }
            double component = own ? ChipManufacturingUnitCost(chip) : trade.UnitPrice;
            double score = FixF14ChipPlanning.Score(quote.Performance, quote.Watts, assembly + component, available, demand, lead,
                HardwareEngineeringBalance.Get("f14ChipSupplyWeight"), HardwareEngineeringBalance.Get("f14ChipLeadPenalty"));
            yield return new(chip.Id, chip.Spec.Name, chip.Spec.OwnerId, option, reason, trade.UnitPrice, assembly, quote.Performance,
                quote.Watts, available, reserved, lead, score, chip.Spec.InstructionSet.Id, trade.Units, trade.ContractUnits, trade.Total);
        }
    }

    internal IndustrySystemDesignProject TryStartHardwareSystemWithChip(string id, string name, IndustryHardwareBlueprint board,
        int firstBatch, string chipId)
    {
        if (!CanStartPlayerProductResearch || firstBatch < 0) return null;
        if (chipId == null) return StartHardwareSystem(id, name, board, firstBatch);
        var option = PreviewHardwareSystemChips(board, firstBatch).FirstOrDefault(row => row.ChipId == chipId);
        return option is { Reason: null } ? StartHardwareSystem(id, name, option.Blueprint, firstBatch) : null;
    }

    private IndustryHardwareBlueprint SelectRivalSystemChip(IndustryRivalFirm firm, IndustryHardwareBlueprint internalDesign)
    {
        if (internalDesign == null || internalDesign.ChipId != null || HardwareDevelopment.Chips.Count == 0) return internalDesign;
        string buyer = RivalTechCompany(firm.Name);
        int demand = Math.Max(1, firm.LastOrders);
        var baseline = RivalBoardQuote(firm, internalDesign);
        double cost = OwnRivalFab(firm) ? baseline.FabInvoice : baseline.FoundryInvoice;
        double threshold = FixF14ChipPlanning.Score(baseline.Performance, baseline.Watts, cost, demand, demand, 0,
            HardwareEngineeringBalance.Get("f14ChipSupplyWeight"), HardwareEngineeringBalance.Get("f14ChipLeadPenalty"));
        double margin = 1 - CompetitorConfig.Value.SafeMargin;
        var best = SystemChipOptions(internalDesign, buyer, demand, firm).Where(option => option.Reason == null &&
            PublishedChip(option.ChipId) != null && option.AvailableUnits > 0 && option.Score > threshold &&
            option.AssemblyCost + (option.UnitPrice > 0 ? option.UnitPrice : ChipManufacturingUnitCost(PublishedChip(option.ChipId))) <= firm.Price * margin &&
            RivalCatalogMaskReady(firm, option.Blueprint)).OrderByDescending(option => option.Score).ThenBy(option => option.ChipId, StringComparer.Ordinal).FirstOrDefault();
        return best?.Blueprint ?? internalDesign;
    }
    private IEnumerable<(IndustryChipSpec Spec, string Direction, double Opportunity)> RivalChipResearchOptions(AIStudio studio, IndustryRivalFirm firm)
    {
        string owner = RivalTechCompany(studio.Name);
        var published = HardwareDevelopment.Chips.Where(c => c.Spec.OwnerId == owner && c.PublishedMonth <= GameMonth).ToArray();
        var reference = RivalReferenceBlueprint(firm);
        int frontier = ChipMaximumProcess(IndustryChipManufacturing.OwnThenFoundry, firm);
        foreach (var kind in Enum.GetValues<IndustryChipKind>()) {
            if (kind == IndustryChipKind.Graphics && !WorldTechnology.IsAvailable(AcceleratorTechnology(IndustryAccelerator.Graphics)) ||
                kind == IndustryChipKind.Soc && !WorldTechnology.IsAvailable("risc")) continue;
            var line = published.Where(c => c.Spec.Kind == kind).ToArray();
            var prior = line.OrderByDescending(c => c.PublishedMonth).FirstOrDefault();
            int generation = line.Length + 1;
            int previousComplexity = prior?.Spec.Architecture.Complexity ?? -1;
            int maximumComplexity = Math.Min(3, Math.Max(0, QualifiedHardwareGeneration - 1));
            if (prior != null && prior.Spec.Process >= frontier && previousComplexity >= maximumComplexity) continue;
            string direction = FormattableString.Invariant($"hardware/chip/{kind}/{generation}");
            for (int node = frontier; node >= Math.Max(1, prior?.Spec.Process ?? 1); node--) {
                int complexity = Math.Min(maximumComplexity, Math.Max(previousComplexity + (prior?.Spec.Process == node ? 1 : 0), node - 1));
                string id = FormattableString.Invariant($"ai-chip/{owner}/{kind}/{generation}/{node}");
                var inherited = prior ?? published.OrderByDescending(c => c.PublishedMonth).FirstOrDefault(c =>
                    c.Spec.Architecture.Risc == reference.Risc);
                var isa = inherited == null ? new IndustryInstructionSetDesign(id + "/isa", IndustryInstructionSetMode.New) :
                    inherited.Spec.InstructionSet with { Mode = IndustryInstructionSetMode.PreviousGeneration };
                var spec = new IndustryChipSpec(id, RivalProductName(studio, Loc.Tr("rival.research.chip")) + " " + generation,
                    owner, kind, new(id + "/arch", complexity, inherited?.Spec.Architecture.Risc ?? reference.Risc), isa, node, true) {
                    FirstBatchWafers = HardwareEngineeringBalance.Int("f14AiChipBatchWafers"),
                    FoundryBid = reference.Bid, FabTier = Math.Min(reference.FabTier, node - 1)
                };
                if (!MaskFits(NewChipStock(spec).Blueprint)) continue;
                bool homeMarket = FixF14ChipPlanning.Fits(kind, reference.Form);
                double opportunity = (homeMarket ? 1.3 : 1) * (1 + .18 * (node - 1)) * (prior != null ? 1.12 : 1);
                yield return (spec, direction, opportunity);
                if (prior == null && spec.Architecture.Risc && WorldTechnology.CanUse(owner, "risc") &&
                    ResearchableChipInstructionSets().OrderBy(standard => standard.Id, StringComparer.Ordinal).FirstOrDefault() is { } openIsa)
                    yield return (spec with { Id = id + "/" + openIsa.Id, InstructionSet = new(openIsa.Id, IndustryInstructionSetMode.New) },
                        direction + "/" + openIsa.Id, opportunity);
            }
        }
    }

}
