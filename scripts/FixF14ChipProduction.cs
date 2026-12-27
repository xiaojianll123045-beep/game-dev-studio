using System;
using System.Linq;
using System.Collections.Generic;

public enum IndustryChipManufacturing { OwnOnly, OwnThenFoundry, FoundryOnly }
public sealed record IndustryChipPolicy(IndustryChipManufacturing Manufacturing, bool SellExternally, IndustryBid FoundryBid);
internal sealed record ChipProjectPreview(string Reason, double DesignPersonYears, double MaskCost, int FirstBatchWafers,
    int FirstBatchUnits, double FirstBatchCost, int FirstBatchLead, int MaximumProcess);
internal sealed record ChipPolicyPreview(string Reason, IndustryChipPolicy Policy, int ReservedUnits, int SpotUnits, double FirstBatchWafersRemaining);
internal sealed record ChipFoundryPreview(string Reason, string Foundry, string Region, int Start, int End,
    int AvailableUnits, int RequestedUnits, decimal UnitPrice, decimal Deposit, decimal Freight, decimal Duty,
    decimal PortFee, int DeliveryLead, long DownstreamMonthlyUnits);

public partial class GameManager
{
    private int ChipMaximumProcess(IndustryChipManufacturing route, IndustryRivalFirm firm)
    {
        string owner = firm == null ? PlayerTechCompany : RivalTechCompany(firm.Name);
        int own = route == IndustryChipManufacturing.FoundryOnly ? 0 : Enumerable.Range(1, ChipCompanyProcess(owner))
            .Where(process => F15ChipRules.WaferCapacity(ChipFabTier(owner), process) > 0).DefaultIfEmpty(0).Max();
        int outside = route == IndustryChipManufacturing.OwnOnly ? 0 : RegionalFoundries()
            .Select(f => FixF14Foundry.SupportedProcess(f, CurrentFoundryProcess().Tier)).DefaultIfEmpty(0).Max();
        return Math.Min(firm == null ? HardwareLimits.Process : 8, Math.Max(own, outside));
    }

    private IndustryHardwareQuote ChipProductionQuote(IndustryChipProject chip, IndustryHardwareProduct stock)
    {
        var firm = MarketRivals.Firms.Find(f => RivalTechCompany(f.Name) == chip.Spec.OwnerId);
        var quote = firm == null ? HardwareQuote(stock.Blueprint, 1, false) : RivalBoardQuote(firm, stock.Blueprint);
        return RampProductionQuote(quote, stock.VerifiedProductionWafers);
    }

    internal IndustryChipSpec MakeHardwareChipProposal(string id, string name, IndustryHardwareBlueprint draft,
        IndustryChipKind kind, int firstBatchWafers, IndustryChipPolicy policy) => draft == null || policy == null ? null :
        new(id, name?.Trim(), PlayerTechCompany, kind, new("chip-arch/" + id, draft.Architecture - 1, draft.Risc),
            new("isa/" + id, IndustryInstructionSetMode.New, 1), draft.Process, policy.SellExternally) {
                FirstBatchWafers = firstBatchWafers, Manufacturing = policy.Manufacturing, FoundryBid = policy.FoundryBid,
                Binning = draft.Binning, FabTier = draft.FabTier, Redundancy = draft.SpareGroups, Frequency = draft.Vf,
                MaskIndex = draft.IntermediateMaskIndex, Chiplet = draft.Chiplet, Accelerator = draft.Accelerator
            };

    internal ChipProjectPreview PreviewHardwareChipProject(IndustryChipSpec spec)
    {
        if (spec?.Architecture == null || spec.InstructionSet == null || spec.OwnerId != PlayerTechCompany ||
            !Enum.IsDefined(spec.Kind) || !Enum.IsDefined(spec.InstructionSet.Mode) || spec.Process is < 1 or > 8 || spec.FirstBatchWafers < 0)
            return new(ChipReason(InvalidChip), 0, 0, 0, 0, 0, 0, 0);
        var draft = new IndustryChipProject { Spec = spec };
        int maximum = ChipMaximumProcess(draft.OperatingPolicy.Manufacturing, null);
        double mask = IndustryHardwareDevelopmentState.MaskCost(spec.Process);
        double designWork = draft.DesignPersonYears / (1 + LegacyTalents.GetChipDesignBonus());
        string error = HardwareChipProjectError(spec, maximum);
        if (error != null) return new(ChipReason(error), designWork, mask, spec.FirstBatchWafers, 0, 0, 0, maximum);
        var stock = NewChipStock(spec);
        var quote = ChipProductionQuote(draft, stock);
        var foundry = draft.OperatingPolicy.Manufacturing == IndustryChipManufacturing.OwnOnly ? null :
            OrderFoundries(RegionalFoundries().Where(f => ChipFoundryEligible(spec, f)), spec.FoundryBid).FirstOrDefault();
        bool own = ChipManufacturingRoute(spec, true);
        double good = own ? quote.Wafer.GoodPerWafer : quote.Foundry.GoodPerWafer;
        int units = (int)Math.Clamp(Math.Floor(spec.FirstBatchWafers * good), 0, int.MaxValue);
        decimal baseUnit = (decimal)(own ? quote.FabInvoice - quote.Extras :
            (quote.FoundryInvoice - quote.Extras) * (foundry?.PriceFactor ?? 1));
        decimal invoice = units * (own || foundry == null ? baseUnit : SiliconSpotPrice(stock, foundry, baseUnit));
        var (duty, freight) = foundry != null && !own ? FoundryLanding(HomeRegion, foundry.Region, invoice, stock.Blueprint, false) : default;
        int lead = own ? IndustryHardwareFactory.OwnLead : (foundry?.LeadMonths ?? 0) + FoundryPdkDelay(null);
        return new(good <= 0 ? ChipReason(NoChipCapacity) : null, designWork, mask, spec.FirstBatchWafers, units,
            (double)(invoice + duty + freight), lead, maximum);
    }

    private string HardwareChipProjectError(IndustryChipSpec spec, int maximum)
    {
        if (!CanStartPlayerProductResearch || !HardwareWorkshopReady || !WorldTechnology.IsAvailable("asic")) return UnavailableChip;
        if (spec.Process > maximum) return NoChipCapacity;
        var issue = PreviewHardwareChip(spec).Issue;
        if (issue != F15ChipIssue.None) return issue == F15ChipIssue.Rights ? ChipLicenseRefused :
            issue == F15ChipIssue.Manufacturing ? IncompatibleChip : InvalidChip;
        if (spec.Process > 1 && !WorldTechnology.IsAvailable(ProcessTechId(NewChipStock(spec).Blueprint.NodeNm)) ||
            spec.Chiplet && !WorldTechnology.IsAvailable("chiplets") || !MaskFits(NewChipStock(spec).Blueprint)) return IncompatibleChip;
        return null;
    }

    internal ChipPolicyPreview PreviewChipProductionPolicy(string chipId, IndustryChipPolicy policy)
    {
        var chip = HardwareDevelopment.Chips.Find(c => c.Id == chipId && c.Spec.OwnerId == PlayerTechCompany);
        if (chip == null || policy == null || !Enum.IsDefined(policy.Manufacturing) || !Enum.IsDefined(policy.FoundryBid))
            return new(ChipReason(InvalidChip), policy, 0, 0, 0);
        int month = GameMonth + 1;
        int reserved = ChipFoundryReservations(chip, month);
        var load = B08FoundryLoads(chip.Stock, chip: chip);
        int spot = (int)Math.Min(int.MaxValue, RegionalFoundries().Where(f => ChipFoundryEligible(chip.Spec, f))
            .Sum(f => (long)B08RemainingSpotUnits(f, month, chip.Spec.Process, load.Wafer, packageLoad: load.Packages)));
        string reason = !CanStartPlayerProductResearch ? UnavailableChip :
            chip.Spec.Process > ChipMaximumProcess(policy.Manufacturing, null) ? NoChipCapacity :
            policy.Manufacturing == IndustryChipManufacturing.OwnOnly && Engineering.FoundryCommitments.Any(c => c.ChipId == chip.Id && c.End > month)
                ? UnavailableChip : null;
        return new(reason == null ? null : ChipReason(reason), policy, reserved, spot, chip.InitialWafersRemaining);
    }

    internal bool TrySetChipProductionPolicy(string chipId, IndustryChipPolicy policy)
    {
        if (PreviewChipProductionPolicy(chipId, policy).Reason != null) return false;
        HardwareDevelopment.Chips.Find(c => c.Id == chipId).ProductionPolicy = policy;
        return true;
    }

    private int ChipFoundryReservations(IndustryChipProject chip, int month) => (int)Math.Min(int.MaxValue, Engineering.FoundryCommitments
        .Where(c => c.ChipId == chip.Id && c.Start <= month && month < c.End).Sum(c => (long)FoundryDeliverable(c, month)));

    internal ChipFoundryPreview[] PreviewChipFoundryOffers(string chipId, int units, int months)
    {
        var chip = HardwareDevelopment.Chips.Find(c => c.Id == chipId && c.Spec.OwnerId == PlayerTechCompany);
        if (chip == null) return [];
        return RegionalFoundries().Select(f => PreviewChipFoundryCommitment(chip, f, units, months)).ToArray();
    }

    private ChipFoundryPreview PreviewChipFoundryCommitment(IndustryChipProject chip, RegionalFoundry supplier, int units, int months)
    {
        var rules = FoundryMarketRules.Config.Value;
        int start = Math.Max(GameMonth + 1, (chip.PublishedMonth ?? chip.TapeoutDueMonth) ?? GameMonth + 1);
        if (months < rules.MinMonths || months > rules.MaxMonths || units <= 0 || supplier == null)
            return new(ChipReason(InvalidChip), supplier?.Id, supplier?.Region, start, start, 0, units, 0, 0, 0, 0, 0, 0, 0);
        int room = ChipFoundryEligible(chip.Spec, supplier)
            ? B08FoundryContractRoom(supplier, chip.Spec.Process, start, start + months, B08FoundryLoads(chip.Stock, chip: chip)) : 0;
        var stock = chip.Stock ?? NewChipStock(chip.Spec);
        var offerBoard = stock.Blueprint with { Bid = chip.OperatingPolicy.FoundryBid };
        var quote = ChipProductionQuote(chip, stock);
        decimal unit = Math.Max(.01m, SiliconContractPrice(supplier, chip.Spec.Process,
            (decimal)((quote.FoundryInvoice - quote.Extras) * supplier.PriceFactor)));
        decimal deposit = unit * units * months * (decimal)HardwareEngineeringBalance.Get("contractDeposit");
        var studio = chip.Spec.OwnerId == PlayerTechCompany ? null : HardwareCompanyStudio(chip.Spec.OwnerId);
        var (duty, freight) = FoundryLanding(ChipBuyerRegion(chip.Spec.OwnerId), supplier.Region, unit * units, offerBoard, false);
        var (portFee, portLead) = FoundryPort(stock, supplier, start);
        long downstream = HardwareDevelopment.ChipAgreements.Where(a => a.ChipId == chip.Id && a.EndMonth > start).Sum(a => (long)a.MonthlyUnits);
        string reason = chip.OperatingPolicy.Manufacturing == IndustryChipManufacturing.OwnOnly ||
            !chip.PublishedMonth.HasValue && !chip.TapeoutDueMonth.HasValue ||
            chip.Spec.OwnerId == PlayerTechCompany && !CanStartPlayerProductResearch ? UnavailableChip : units > room || quote.Foundry.GoodPerWafer <= 0
            ? NoChipCapacity : (studio?.Wallet.Available ?? (decimal)_res.Money) < deposit ? InsufficientChipFunds : null;
        return new(reason == null ? null : ChipReason(reason), supplier.Id, supplier.Region, start, start + months, room, units, unit,
            deposit, freight, duty, portFee, supplier.LeadMonths + portLead + FoundryPdkDelay(studio), downstream);
    }

    internal bool TrySignChipFoundryCommitment(string chipId, string foundryId, int units, int months)
    {
        var chip = HardwareDevelopment.Chips.Find(c => c.Id == chipId && c.Spec.OwnerId == PlayerTechCompany);
        return chip != null && TryBookChipFoundry(chip, RegionalFoundries().FirstOrDefault(f => f.Id == foundryId), units, months);
    }

    private bool TryBookChipFoundry(IndustryChipProject chip, RegionalFoundry foundry, int units, int months)
    {
        var preview = PreviewChipFoundryCommitment(chip, foundry, units, months);
        if (preview.Reason != null) return false;
        return BookRegionalFoundry(chip.Stock ?? NewChipStock(chip.Spec), foundry, units, months, preview.UnitPrice, preview.Start, chip);
    }

    private int ChipProductionAvailability(IndustryChipProject chip, int month)
    {
        var stock = chip.Stock ?? NewChipStock(chip.Spec);
        var policy = chip.OperatingPolicy;
        int own = !ChipManufacturingRoute(chip.Spec, true, policy.Manufacturing) ? 0 :
            (int)Math.Clamp(Math.Floor(ChipOwnedWaferCapacity(chip.Spec) * ChipProductionQuote(chip, stock).Wafer.GoodPerWafer), 0, int.MaxValue);
        int reserved = policy.Manufacturing == IndustryChipManufacturing.OwnOnly ? 0 : ChipFoundryReservations(chip, month);
        return own + reserved;
    }

    private void RecordChipWaferStarts(IndustryChipProject chip, double starts, bool own)
    {
        if (!double.IsFinite(starts) || starts <= 0) return;
        if (chip.InitialWafersRemaining > 0)
            chip.InitialWaferStarts = Math.Min(chip.Spec.FirstBatchWafers, chip.Spec.FirstBatchWafers - chip.InitialWafersRemaining + starts);
        chip.ProductionStartMonth ??= GameMonth;
        int node = chip.Spec.Process;
        if (!own) {
            Engineering.FoundryStarts[node] = Engineering.FoundryStarts.GetValueOrDefault(node) + starts;
            Engineering.SharedNodes.Add(node);
        }
    }

    private void AutoReserveRivalChipFoundry(IndustryChipOrder[] orders)
    {
        foreach (var chip in HardwareDevelopment.Chips.Where(c => c.Spec.OwnerId != PlayerTechCompany && c.PublishedMonth <= GameMonth &&
            c.OperatingPolicy.Manufacturing != IndustryChipManufacturing.OwnOnly && HardwareCompanyStudio(c.Spec.OwnerId) != null)) {
            var eligible = orders.Where(o => !o.B08CutChip && o.ChipId == chip.Id && CanSupplyChip(chip, o.BuyerId,
                ChipBuyerRegion(o.BuyerId), o.ContractUnits > 0));
            int start = GameMonth + 1;
            if (Engineering.FoundryCommitments.Any(c => c.ChipId == chip.Id && c.End > start)) continue;
            if (!eligible.Any(o => o.ContractUnits > 0) && !HardwareDevelopment.ChipSales.Any(s => s.ChipId == chip.Id && s.Month >= GameMonth - 3)) continue;
            int requested = (int)Math.Clamp(eligible.Sum(o => (long)o.Units) - ChipProductionAvailability(chip, start), 0, int.MaxValue);
            if (requested <= 0) continue;
            int months = FoundryMarketRules.Config.Value.MinMonths;
            var offers = OrderFoundries(RegionalFoundries(), chip.OperatingPolicy.FoundryBid);
            foreach (var supplier in offers) {
                int units = Math.Min(requested, B08FoundryContractRoom(supplier, chip.Spec.Process, start, start + months, B08FoundryLoads(chip.Stock, chip: chip)));
                if (units > 0 && TryBookChipFoundry(chip, supplier, units, months)) break;
            }
        }
    }

}
