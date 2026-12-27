using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private IndustryHardwareBlueprint NormalizeChipBoard(IndustryHardwareBlueprint board) =>
        board?.ChipId is { } id && HardwareDevelopment.Chips.Find(chip => chip.Id == id) is { } chip
            ? F15ChipRules.ApplyChip(board, chip) : board;

    private static bool ChipFitsForm(IndustryChipKind kind, IndustryDevice form) => form switch {
        IndustryDevice.GraphicsCard => kind == IndustryChipKind.Graphics,
        IndustryDevice.Coprocessor or IndustryDevice.Peripheral => kind == IndustryChipKind.Coprocessor,
        _ => kind is IndustryChipKind.FlagshipCpu or IndustryChipKind.Soc
    };

    private double ChipSupplyUnitPrice(IndustryChipProject chip, string buyer)
    {
        if (chip.Spec.OwnerId == buyer) return 0;
        var terms = ReadChipSupplyTerms(chip);
        return HardwareDevelopment.ChipAgreements.Find(a => a.ChipId == chip.Id && a.BuyerId == buyer &&
            a.StartMonth <= GameMonth + 1 && GameMonth + 1 < a.EndMonth)?.UnitPrice ?? terms.WholesaleUnitPrice;
    }

    private bool ChipIsaMismatch(IndustryHardwareBlueprint baseline, IndustryChipProject chip)
    {
        if (baseline?.ChipId is { } prior && HardwareDevelopment.Chips.Find(row => row.Id == prior) is { } previous)
            return previous.Spec.InstructionSet.Id != chip.Spec.InstructionSet.Id;
        return baseline != null && baseline.Risc != chip.Spec.Architecture.Risc;
    }

    internal F15ChipSource PreviewChipSource(string buyer, IndustryHardwareBlueprint board, string chipId, int demand)
    {
        if (!HasIndustryCampaign || board == null || demand < 0 || !Enum.IsDefined(board.Form) ||
            HardwareDevelopment.Chips.Find(project => project.Id == chipId) is not { } chip)
            return new(F15ChipIssue.Invalid, null, null, 0, 0, 0, null, false, 0);
        var firm = MarketRivals.Firms.Find(row => RivalTechCompany(row.Name) == buyer);
        var candidate = F15ChipRules.ApplyChip(board, chip);
        if (!ChipFitsForm(chip.Spec.Kind, board.Form) || buyer != chip.Spec.OwnerId && (PublishedChip(chip.Id) == null || !CanSupplyChip(chip, buyer, ChipBuyerRegion(buyer), HasChipAgreement(chip, buyer))))
            return new(F15ChipIssue.Supply, chip, candidate, 0, 0, 0, null, false, 0);
        if (board.B08CutChip && !B08PreviewCutChipTrade(chip, buyer, Math.Max(1, demand), GameMonth + 1).Available)
            return new(F15ChipIssue.Supply, chip, candidate, 0, 0, 0, null, false, 0);
        if (firm != null) candidate = RivalSoftwareStack(candidate with {
            Memory = Math.Min(candidate.Memory, HardwareEngineeringStack.MemoryTiers(candidate.Architecture))
        });
        else if (candidate.Memory > HardwareEngineeringStack.MemoryTiers(candidate.Architecture))
            return new(F15ChipIssue.Manufacturing, chip, candidate, 0, 0, 0, null, false, 0);
        var quote = firm == null ? HardwareQuote(candidate, HardwareEfficiency(candidate), false) : RivalBoardQuote(firm, candidate);
        var baseline = firm == null ? PreviousHardware(board)?.Blueprint ?? board :
            firm.Manufacturing?.Models.LastOrDefault()?.Blueprint ?? board;
        bool mismatch = ChipIsaMismatch(baseline, chip);
        int stock = (board.B08CutChip ? chip.Stock?.BinBook.Stock : chip.Stock?.Inventory) ?? 0;
        int expected = board.B08CutChip ? B08CutChipAvailability(chip, GameMonth + 1) :
            stock + (int)Math.Min(int.MaxValue - stock, chip.Stock?.InTransit.Sum(lot => (long)lot.Units) ?? 0);
        var policy = chip.OperatingPolicy;
        int lead = board.B08CutChip || stock >= Math.Max(1, demand) ? 1 : ChipManufacturingRoute(chip.Spec, true, policy.Manufacturing) ? IndustryHardwareFactory.OwnLead + 1 :
            (SelectChipFoundry(chip.Spec)?.LeadMonths ?? 0) + Engineering.PdkDelay + 1;
        double price = board.B08CutChip ? B08CutChipPrice(chip, buyer, false) : ChipSupplyUnitPrice(chip, buyer);
        double score = F15ChipRules.SupplierScore(quote.Performance, quote.Extras + price, quote.Watts / quote.Envelope.Watts, lead,
            1 - Math.Min(1, (double)expected / Math.Max(1, demand)), mismatch);
        var issue = quote.ThermalBlocked || quote.VolumeBlocked ? F15ChipIssue.Manufacturing :
            expected < Math.Max(1, demand) && !ChipManufacturingRoute(chip.Spec, true, policy.Manufacturing) && !ChipManufacturingRoute(chip.Spec, false, policy.Manufacturing)
                ? F15ChipIssue.Supply : F15ChipIssue.None;
        return new(issue, chip, candidate, price, stock, lead, quote, mismatch, score);
    }

    internal IEnumerable<F15ChipSource> PlayerChipSources(IndustryHardwareBlueprint board, int demand) => HardwareDevelopment.Chips
        .Where(chip => chip.Spec.OwnerId == PlayerTechCompany || PublishedChip(chip.Id) != null && (chip.OperatingPolicy.SellExternally || HasChipAgreement(chip, PlayerTechCompany)))
        .SelectMany(chip => B08ChipSourceGrades(PlayerTechCompany, board, chip, demand)).OrderByDescending(source => source.Score);

    private IndustryHardwareBlueprint SelectRivalChipSource(IndustryRivalFirm firm, IndustryHardwareBlueprint design)
    {
        if (firm.ShippedModels.GetValueOrDefault(firm.ModelQuarter)?.TotalShipped > 0 || design.ChipId != null) return design;
        string buyer = RivalTechCompany(firm.Name);
        int demand = Math.Max(1, firm.LastOrders);
        var original = RivalBoardQuote(firm, design);
        var quote = HardwareDevelopment.Chips.Where(chip => PublishedChip(chip.Id) != null)
            .SelectMany(chip => B08ChipSourceGrades(buyer, design, chip, demand))
            .Where(source => source.Issue == F15ChipIssue.None && RivalCatalogMaskReady(firm, source.Board) &&
                source.UnitPrice + source.Quote.Extras <= firm.Price * (1 - CompetitorConfig.Value.SafeMargin))
            .OrderByDescending(source => source.Score).ThenBy(source => source.Chip.Id, StringComparer.Ordinal).FirstOrDefault();
        if (quote == null) return design;
        var lead = IndustryHardwareFactory.FoundryLead(design.Bid, Engineering.PdkDelay);
        double score = F15ChipRules.SupplierScore(original.Performance, original.FoundryInvoice,
            original.Watts / original.Envelope.Watts, lead, 0, false);
        return quote.Score >= score || original.FoundryInvoice > firm.Price * (1 - CompetitorConfig.Value.SafeMargin) ? quote.Board : design;
    }

    private static double ChipBatchRoyalty(IndustryChipProject chip, F15ChipLicense license, int units, HardwareEngineeringWafer wafer)
    {
        if (license == null || units == 0) return 0;
        double cutRatio = chip.Stock.Blueprint.Binning && wafer.Cut > 0 ? wafer.Cut / wafer.Flagship : 0;
        return license.PerChip * (units + (cutRatio == 0 ? 0 :
            Math.Floor(chip.Stock.BinBook.Fraction + units * cutRatio + 1e-10)));
    }

    private int FundChipLot(IndustryChipProject chip, int requested, double unit, HardwareEngineeringWafer wafer) =>
        B08FundChipLot(chip, requested, unit, wafer, out _, out _);

    private int B08FundChipLot(IndustryChipProject chip, int requested, double unit, HardwareEngineeringWafer wafer,
        out double paid, out double perDieRoyalty)
    {
        paid = 0;
        perDieRoyalty = 0;
        var license = HardwareDevelopment.DesignLicense(chip.Spec, GameMonth);
        if (HardwareDevelopment.RemainsSubjectToChipLicense(chip.Spec) && license == null) return 0;
        double balance = ChipCompanyCash(chip.Spec.OwnerId);
        if (requested <= 0 || unit <= 0 || !double.IsFinite(unit) || wafer.GoodPerWafer <= 0) return 0;
        double Royalty(int units) => ChipBatchRoyalty(chip, license, units, wafer);
        int low = 0, high = (int)Math.Min(requested, Math.Floor(balance / unit));
        while (low < high) {
            int trial = low + (int)(((long)high - low + 1) / 2);
            if (trial * unit + Royalty(trial) <= balance) low = trial;
            else high = trial - 1;
        }
        double royalty = Royalty(low);
        if (low == 0 || !PayChipBuyer(chip.Spec.OwnerId, low * unit + royalty, chip.Spec.Name)) return 0;
        paid = low * unit + royalty;
        perDieRoyalty = license?.PerChip ?? 0;
        if (royalty > 0) CreditChipIp(license, royalty);
        return low;
    }

    private double ChipFabWafersAvailable(IndustryChipSpec spec) => B08OwnedWafersAvailable(spec.OwnerId, spec.Process);

    private void RecordChipFabWafers(IndustryChipSpec spec, int units, HardwareEngineeringWafer wafer)
    {
        double starts = IndustryHardwareFactory.WaferStarts(units, wafer);
        B08DebitOwnedWafers(spec.OwnerId, starts);
        var firm = MarketRivals.Firms.Find(row => RivalTechCompany(row.Name) == spec.OwnerId);
        var history = firm == null ? Engineering.WaferStarts : FactoryBook(firm).WaferStarts;
        history[spec.Process] = history.GetValueOrDefault(spec.Process) + starts;
    }
}
