using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed partial class IndustryKernelJournal
{
    // Noncash conversion of a prior refundable equipment deposit into a posted factory asset.
    public double EquipmentEscrowCapex { get; set; }
}

internal sealed record EquipmentRegionRule([property: JsonPropertyName("blocks_advanced_tool_quota")] bool Blocked,
    [property: JsonPropertyName("litho_quota_bid_priority")] double BidPriority);
internal sealed record EquipmentAuctionRules(double HistoryWeight, int BaseLeadQuarters, int CustomsMonthsAtBlock,
    double ReferenceRisk, double BlockRisk, int ValueQuarters, double QuarterDiscount, double[] ModeWeights,
    double NeutralRiskAppetite, double AppetiteFloor, double ScarcityWeight, double MaxReserveMultiple,
    Dictionary<string, EquipmentRegionRule> Regions)
{
    internal static EquipmentAuctionRules Read(JsonElement section)
    {
        var r = section.Deserialize<EquipmentAuctionRules>();
        if (r is not { HistoryWeight: >= 0 and <= 1, BaseLeadQuarters: >= 4 and <= 8, CustomsMonthsAtBlock: >= 0,
            BlockRisk: > 0 and <= 1, ReferenceRisk: >= 0, ValueQuarters: > 0, QuarterDiscount: > 0,
            ModeWeights.Length: 3, NeutralRiskAppetite: >= 0 and <= 1, AppetiteFloor: > 0 and <= 1,
            ScarcityWeight: >= 0 and <= 1, MaxReserveMultiple: >= 1, Regions.Count: > 0 } || r.ReferenceRisk >= r.BlockRisk ||
            r.Regions.Values.Any(v => v == null || v.BidPriority is < 0 or > 1) || r.ModeWeights.Any(v => v <= 0 || v > 1))
            throw new JsonException("Invalid equipment auction rules");
        return r;
    }
}

public partial class GameManager
{
    private static readonly Lazy<EquipmentAuctionRules> AuctionRules = new(() => EquipmentAuctionRules.Read(IndustryCompetitorSpec.Section("equipment")));
    internal double PlayerEquipmentRestrictedCash => Engineering.EquipmentAuctions.Sum(a => a.Bids.Sum(b =>
        (b.Buyer == RivalPlayer ? b.Frozen : 0) + (b.ReleasedTo == RivalPlayer ? b.RefundDue : 0)));
    private static EquipmentAuctionRules ToolRules => AuctionRules.Value;
    private static EquipmentRegionRule EquipmentRuleForRegion(string region)
    {
        if (EconomicRegionCatalog.LegacyId(region) is not { } legacy) return null;
        return ToolRules.Regions.GetValueOrDefault(region) ?? ToolRules.Regions.GetValueOrDefault(legacy);
    }
    private bool LegacyEquipmentRouteBlocked => !PreviewEquipmentExport("NA",
        Engineering.EquipmentRegion.Length > 0 ? Engineering.EquipmentRegion : EngineeringFabRegion, 2).Available;

    private bool FreezeEquipmentOffer(HardwareEquipmentBid b)
    {
        b.CompanyId = CompetitorCompanyId(b.Buyer);
        if (b.CompanyId < 0) return false;
        var studio = b.CompanyId == 0 ? null : RivalStudio(b.Buyer);
        float before = b.CompanyId == 0 ? _res.Money : studio.Money;
        float amount = (float)b.Price;
        if (amount > before || !(before - amount < before)) return false;
        if (b.CompanyId == 0) {
            if (!_res.SpendMoney(amount, "corporate_investment", b.Region)) return false;
            b.Frozen = (double)before - _res.Money;
        } else {
            studio.PostCash(-(amount), StudioCashKind.Escrow, b.Region);
            b.Frozen = (double)before - studio.Money;
        }
        b.Deposit = b.Frozen;
        return true;
    }

    private void ReleaseEquipmentOffer(HardwareEquipmentBid b, EquipmentBidResult result, string recipient)
    {
        if (b.Result != EquipmentBidResult.Pending || b.Frozen <= 0) return;
        b.ReleasedTo = recipient;
        b.RefundDue = b.Frozen;
        b.Frozen = 0;
        b.Result = result;
        PayEquipmentRefund(b);
    }

    private void PayEquipmentRefund(HardwareEquipmentBid b)
    {
        bool player = b.ReleasedTo == RivalPlayer;
        var studio = player ? null : _competitor.Studios.Find(s => s.Name == b.ReleasedTo);
        if (!player && studio == null) return;
        float before = player ? _res.Money : studio.Money;
        // Never credit more than the refundable principal when the wallet has changed float precision.
        float target = (float)((double)before + b.RefundDue);
        if ((double)target - before > b.RefundDue) target = MathF.BitDecrement(target);
        if (target <= before || !float.IsFinite(target)) return;
        float amount = target - before;
        if ((double)(before + amount) - before > b.RefundDue) amount = MathF.BitDecrement(amount);
        if (!float.IsFinite(amount) || before + amount <= before) return;
        if (player) _res.EarnMoney(amount, "corporate_recovery", b.Region);
        else studio.PostCash(amount, StudioCashKind.Escrow, b.Region);
        b.Released += (double)(player ? _res.Money : studio.Money) - before;
        b.RefundDue = b.Deposit - b.Released;
    }

    private void CapitalizeEquipmentDeposit(HardwareEquipmentBid b)
    {
        b.Paid = b.Frozen;
        b.Frozen = 0;
        if (b.CompanyId != 0) return;
        var finance = Kernel.Finance;
        if (b.DivisionOrder) {
            finance.Pending.DivisionCapex = (finance.Pending.DivisionCapex ?? Empire.PendingCapex) + b.Paid;
            Empire.PendingCapex += b.Paid;
            Empire.Assets.Add(new(EmpireKind.Fab, EmpireAssetClass.Equipment, b.Paid, GameMonth, b.Region));
        } else {
            finance.Pending.EquipmentEscrowCapex += b.Paid;
            finance.Assets.Add(new(IndustryKernelAssetKind.Equipment, KernelNextBookMonth, b.Paid, -b.Tier, IndustryBasisSource.Posted));
        }
    }

    private readonly record struct EquipmentOfferClose(double Wallet, double Demand, double PackagedBefore,
        double PackagedAfter, double Available, double InHouse, int NewCapacity, double VendorPremium,
        double RetailAfterAssembly, double Capex, CompetitorGovernanceMode Mode, double Appetite, double RegionalPriority);

    private readonly struct EquipmentOfferTerms(EquipmentAuctionRules rules)
    {
        internal EquipmentAuctionRules Rules { get; } = rules;
        internal double Discount { get; } = Math.Pow(1 + rules.QuarterDiscount, -rules.BaseLeadQuarters);
        internal double AnnuityNumerator { get; } = 1 - Math.Pow(1 + rules.QuarterDiscount, -rules.ValueQuarters);
    }

    private double RivalEquipmentOffer(IndustryRivalFirm firm, AIStudio studio, int tier, string region) =>
        QuoteRivalEquipmentOffer(firm, studio, CompetitorCompanyId(firm.Name), tier, region, EquipmentReserve, new EquipmentOfferTerms(ToolRules));

    private double QuoteRivalEquipmentOffer(IndustryRivalFirm firm, AIStudio studio, int companyId, int tier, string region,
        double reserve, in EquipmentOfferTerms terms)
    {
        var rules = terms.Rules;
        if (EquipmentRuleForRegion(region) is not { } regionalRule) return 0;
        double wallet = CompetitorConfig.Value.Wallet(studio.Money, studio.EmployeeCount);
        double demand = Math.Max(firm.LastOrders, 3 * (firm.Manufacturing?.Ewma ?? 0));
        if (wallet < reserve || demand <= 0) return 0;
        var board = RivalModelBlueprint(firm, firm.ModelQuarter);
        var existing = board with { FabTier = tier - 1 };
        var improved = board with { FabTier = tier, Chiplet = tier == 3 || board.Chiplet };
        double before = RivalModelWafer(firm, existing).Packaged, after = RivalModelWafer(firm, improved).Packaged;
        int available = CompetitorProductionCapacity(firm, studio);
        int installed = 0;
        if (firm.Asset != "foundry")
            foreach (var line in firm.DivestedLines)
                if (GameMonth >= line.RetoolUntil && line.Fits(board)) installed = checked(installed + line.Capacity);
        var governance = BoardFor(companyId);
        var close = new EquipmentOfferClose(wallet, demand, before, after, available,
            firm.Asset == "foundry" ? available : Math.Min(available, installed),
            new IndustryHardwareLine { Process = board.Process }.Capacity,
            before * (IndustryHardwareDesign.BidPremium(board.Bid) - 1), firm.Price - RivalBoardQuote(firm, board).Extras,
            HardwareEngineeringBalance.At("capex", tier),
            governance?.Mode ?? (studio.IsListed ? CompetitorGovernanceMode.PUBLIC_INSTITUTIONAL : CompetitorGovernanceMode.FOUNDER_PRIVATE),
            governance?.Dna[0] ?? rules.NeutralRiskAppetite, regionalRule.BidPriority);
        return PriceRivalEquipmentOffer(close, terms, reserve);
    }

    private static double PriceRivalEquipmentOffer(in EquipmentOfferClose close, in EquipmentOfferTerms terms, double reserve)
    {
        var rules = terms.Rules;
        double units = Math.Min(close.Demand, 3d * close.NewCapacity);
        double converted = Math.Min(units, Math.Max(0, close.Demand - 3 * close.InHouse));
        double incremental = Math.Min(units, Math.Max(0, close.Demand - 3d * close.Available));
        // The same public vendor premium and this producer's own wafer yield price the buy/build alternatives.
        double savings = (units - incremental) * (close.PackagedBefore - close.PackagedAfter) +
            (converted - incremental) * close.VendorPremium;
        savings += incremental * Math.Max(0, close.RetailAfterAssembly - close.PackagedAfter);
        double npv = terms.Discount * (savings * terms.AnnuityNumerator / rules.QuarterDiscount - close.Capex);
        double preference = rules.ModeWeights[(int)close.Mode] * (rules.AppetiteFloor + (1 - rules.AppetiteFloor) * close.Appetite);
        double ceiling = Math.Min(close.Wallet, Math.Min(reserve * rules.MaxReserveMultiple, Math.Max(0, npv)));
        double utilizationWeight = 1 - rules.ScarcityWeight * (1 - converted / units);
        return Math.Floor(ceiling * preference * close.RegionalPriority * utilizationWeight);
    }

    internal static double EquipmentScore(double price, double history, double penalty, double weight) =>
        price * (1 - weight + weight * history) * (1 - penalty);
    internal static int CompareEquipmentOffers(HardwareEquipmentBid left, HardwareEquipmentBid right)
    {
        int score = right.EffectiveBid.CompareTo(left.EffectiveBid);
        return score == 0 ? left.CompanyId.CompareTo(right.CompanyId) : score;
    }

    internal void ClearSealedEquipment(HardwareEquipmentAuction a)
    {
        if (a.Cleared >= 0) return;
        int total = 0;
        var rules = ToolRules;
        Span<int> previousWins = a.Bids.Count <= 64 ? stackalloc int[a.Bids.Count] : new int[a.Bids.Count];
        previousWins.Clear();
        foreach (var prior in Engineering.EquipmentAuctions) {
            if (prior.Year >= a.Year) break;
            if (prior.Cleared < 0) continue;
            foreach (var won in prior.Bids) {
                if (!won.Awarded) continue;
                total++;
                for (int i = 0; i < a.Bids.Count; i++)
                    if (won.Buyer == a.Bids[i].Buyer) { previousWins[i]++; break; }
            }
        }
        for (int i = 0; i < a.Bids.Count; i++) {
            var b = a.Bids[i];
            if (b.Result != EquipmentBidResult.Pending) continue;
            b.HistoricalShare = total == 0 ? 0 : previousWins[i] / (double)total;
            b.SanctionPenalty = EngineeringTradeRisk(b.Region);
            b.EffectiveBid = EquipmentScore(b.Price, b.HistoricalShare, b.SanctionPenalty, rules.HistoryWeight);
            if (!EquipmentRoute(b).Available) { ReleaseEquipmentOffer(b, EquipmentBidResult.Sanctioned, b.Buyer); continue; }
            var firm = MarketRivals.Firms.Find(f => f.Name == b.Buyer);
            bool eligible = b.CompanyId == 0 ? Engineering.EquipmentDue < 0 && (b.DivisionOrder ? Empire.Find(EmpireKind.Fab) != null : Engineering.InstalledTier < b.Tier) :
                firm != null && IndependentRival(firm) && PopulationCanInstall(firm.Name,b.Tier) && RivalEquipmentTier(b.Buyer) < b.Tier;
            if (!eligible) ReleaseEquipmentOffer(b, EquipmentBidResult.Ineligible, b.Buyer);
        }
        int remaining = a.Supply;
        // The sealed list is kept in company-ID order. Rank indices in stack storage to preserve that order in the save.
        Span<int> ranked = a.Bids.Count <= 64 ? stackalloc int[a.Bids.Count] : new int[a.Bids.Count];
        int count = 0;
        for (int i = 0; i < a.Bids.Count; i++) {
            if (a.Bids[i].Result != EquipmentBidResult.Pending) continue;
            int place = count++;
            while (place > 0 && CompareEquipmentOffers(a.Bids[i], a.Bids[ranked[place-1]]) < 0) {
                ranked[place] = ranked[place-1]; place--;
            }
            ranked[place] = i;
        }
        foreach (int index in ranked[..count]) {
            var b = a.Bids[index];
            if (remaining == 0) { ReleaseEquipmentOffer(b, a.Supply == 0 ? EquipmentBidResult.NoSupply : EquipmentBidResult.Outbid, b.Buyer); continue; }
            var route = EquipmentRoute(b);
            if (!BuyEquipmentPermit(b, route)) { ReleaseEquipmentOffer(b, EquipmentBidResult.Unfunded, b.Buyer); continue; }
            CapitalizeEquipmentDeposit(b);
            int customs = route.CustomsMonths + route.PermitMonths;
            b.Lead = Math.Clamp(3 * ToolRules.BaseLeadQuarters + customs, 12, 24);
            b.Due = GameMonth + b.Lead;
            b.Result = EquipmentBidResult.InTransit;
            remaining--;
        }
        a.Cleared = GameMonth;
    }
}
