using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private double B08AssemblyChipCost(IndustryChipProject chip, IndustryHardwareProduct model, string buyer) =>
        model.Blueprint.B08CutChip ? B08CutChipPrice(chip, buyer, true) : ChipExpectedUnitCost(chip, buyer);

    private double B08CutChipPrice(IndustryChipProject chip, string buyer, bool internalBasis)
    {
        var bins = chip.Stock?.BinBook;
        if (buyer == chip.Spec.OwnerId)
            return internalBasis && bins is { Stock: > 0 } ? bins.Basis / bins.Stock : 0;
        return Math.Max(.01, Math.Round(ReadChipSupplyTerms(chip).WholesaleUnitPrice *
            HardwareEngineeringBalance.Get("b08CutWholesaleShare"), 2));
    }

    private static int B08CutChipAvailability(IndustryChipProject chip, int delivery)
    {
        var bins = chip.Stock?.BinBook;
        return bins == null ? 0 : (int)Math.Min(int.MaxValue, bins.Stock + bins.Pending.Where(lot => lot.Month <= delivery).Sum(lot => (long)lot.Units));
    }

    private ChipTradePreview B08PreviewCutChipTrade(IndustryChipProject chip, string buyer, int units, int delivery)
    {
        int available = Math.Min(units, B08CutChipAvailability(chip, delivery));
        double price = B08CutChipPrice(chip, buyer, false);
        string reason = PublishedChip(chip.Id) == null || chip.Stock?.BinBook.Listed != true || available <= 0 ? UnavailableChip :
            !CanSupplyChip(chip, buyer, ChipBuyerRegion(buyer)) ? ChipLicenseRefused :
            buyer != chip.Spec.OwnerId && available < ReadChipSupplyTerms(chip).MinimumUnits ? ChipMinimumOrder : null;
        return new(reason == null ? null : ChipReason(reason), available, price, available * price, delivery, 0);
    }

    private IEnumerable<F15ChipSource> B08ChipSourceGrades(string buyer, IndustryHardwareBlueprint board, IndustryChipProject chip, int demand)
    {
        yield return PreviewChipSource(buyer, board with { B08CutChip = false }, chip.Id, demand);
        if (B08CutChipAvailability(chip, GameMonth + 1) <= 0) yield break;
        var cut = PreviewChipSource(buyer, board with { B08CutChip = true }, chip.Id, demand);
        if (cut.Issue == F15ChipIssue.None) yield return cut;
    }
}
