using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private double EquipmentReserve => HardwareEngineeringBalance.Get("bidReserve");
    private int EquipmentClose => GameMonth - GameMonth % 12 + 11;
    private static int AnnualToolSupply => (int)Math.Clamp(RivalLimit("annual_equipment_units", 2), 0, int.MaxValue);
    private HardwareEquipmentAuction CurrentEquipmentAuction => Engineering.EquipmentAuctions.LastOrDefault(a => a.Year == IndustryYear);
    private HardwareEquipmentAuction OpenEquipmentAuction()
    {
        if (CurrentEquipmentAuction is {} current) return current;
        var auction = new HardwareEquipmentAuction { Sealed = true, Year = IndustryYear, Close = EquipmentClose, Supply = AnnualToolSupply };
        Engineering.EquipmentAuctions.Add(auction);
        return auction;
    }

    private System.Collections.Generic.IEnumerable<HardwareEquipmentBid> OpenEquipmentOrders(string owner) => Engineering.EquipmentAuctions
        .SelectMany(a => a.Bids).Where(b => b.Outstanding && EquipmentRecipient(b) == owner);
    private HardwareEquipmentBid OutstandingEquipment(string buyer) => OpenEquipmentOrders(buyer).FirstOrDefault();
    private HardwareEquipmentBid DeliveredPlayerEquipment(int tier) => OpenEquipmentOrders(RivalPlayer).FirstOrDefault(b =>
        !b.DivisionOrder && b.Tier == tier && b.Result == EquipmentBidResult.Delivered && !EquipmentDeliveryBlocked(b));
    private bool CanCommissionEquipment(int tier)
    {
        if (tier is < 1 or > 3) return false;
        if (tier == 1 && (!EquipmentMarketAvailable || CurrentEquipmentAuction is { Sealed: false } || Engineering.EquipmentDue >= 0)) return true;
        if (DeliveredPlayerEquipment(tier) != null) return true;
        // EquipmentDue is reserved for the bundled, already-paid award in pre-auction saves.
        return Engineering.EquipmentDue >= 0 && GameMonth >= Engineering.EquipmentDue && !LegacyEquipmentRouteBlocked;
    }
    private bool CanBidForEquipment(double bid, bool division = false, int divisionTier = 0) => HasIndustryCampaign && EquipmentMarketAvailable && GameMonth < EquipmentClose &&
        Engineering.LastBidYear != IndustryYear && (division || Engineering.InstalledTier < 3) && Engineering.EquipmentDue < 0 &&
        OutstandingEquipment(RivalPlayer) == null && BestEquipmentRoute(EngineeringFabRegion, divisionTier > 0 ? divisionTier : Math.Max(1, Engineering.InstalledTier + 1)).Available &&
        double.IsFinite(bid) && bid >= EquipmentReserve && bid <= EquipmentReserve * ToolRules.MaxReserveMultiple && bid <= _res.Money;
    private bool SubmitEquipmentBid(double price, int divisionTier = 0, string source = null)
    {
        bool division = divisionTier > 0;
        if (!CanBidForEquipment(price, division, divisionTier)) return false;
        var auction = OpenEquipmentAuction();
        if (auction.Cleared >= 0 || auction.Bids.Any(b => b.Buyer == RivalPlayer)) return false;
        var offer = new HardwareEquipmentBid { Buyer = RivalPlayer, Region = EngineeringFabRegion, Price = price, DivisionOrder = division, Tier = division ? divisionTier : Math.Max(auction.Sealed ? 1 : 2, Engineering.InstalledTier + 1) };
        offer.SourceRegion = source ?? BestEquipmentRoute(offer.Region, offer.Tier).Source;
        var route = EquipmentRoute(offer);
        if (!route.Available || _res.AvailableForBank(decimal.MaxValue) < (decimal)price + route.PermitFee) return false;
        if (auction.Sealed && !FreezeEquipmentOffer(offer)) return false;
        if (auction.Sealed) auction.Bids.Insert(0, offer);
        else auction.Bids.Add(offer);
        Engineering.LastBidYear = IndustryYear;
        return true;
    }

    private string EquipmentRivalRegion(string name) => ResolveEquipmentRivalRegion(name, null);

    private string ResolveEquipmentRivalRegion(string name, RivalEquipmentPlanning planning) =>
        FindRivalFabRegion(name, planning) ?? StartingEquipmentRegion(name);

    private string FindRivalFabRegion(string name, RivalEquipmentPlanning planning = null)
    {
        var firm = FindRivalFirm(name);
        if (RivalFabHub(name, firm) is {} hub) return hub;
        if (firm == null) return null;
        var site = planning == null ? LatestFactoryReceipt(firm.DivestedLines) : planning.LatestReceipt(firm.DivestedLines);
        return site?.Region;
    }

    private string RivalFabHub(string name, IndustryRivalFirm firm)
    {
        string current = PopulationCompany(name)?.Divisions.Find(d => d.Kind == EmpireKind.Fab)?.Hub;
        if (EconomicRegionCatalog.LegacyId(current) != null) return current;
        string hub = null;
        int month = int.MinValue;
        if (firm != null) {
            foreach (var holding in firm.EmpireHoldings)
                if (holding.Kind == EmpireKind.Fab && holding.FabRegion != null && (hub == null || holding.Month > month)) {
                    hub = holding.FabRegion;
                    month = holding.Month;
                }
        }
        return EconomicRegionCatalog.LegacyId(hub) != null ? hub : null;
    }

    private string StartingEquipmentRegion(string name)
    {
        // A company without a located factory retains its stable starting destination for new tools.
        var regions = EmpireRules.Value.Regions;
        return regions[RivalDraw(MarketRivals.Seed, 0, "tool-region/" + IndustryReplay.StudioKey(name), regions.Length)].Id;
    }
    private int RivalEquipmentTier(string name)
    {
        var firm = FindRivalFirm(name);
        return Engineering.EquipmentAuctions.SelectMany(a => a.Bids).Where(b => b.Result == EquipmentBidResult.Installed &&
            (b.InstalledLineId == 0 ? b.Recipient == name : firm?.DivestedLines.Any(l => l.CapitalId == b.InstalledLineId) == true))
            .Select(b => b.Tier).DefaultIfEmpty(StartingEquipmentTier(firm)).Max();
    }
    private static int StartingEquipmentTier(IndustryRivalFirm firm) =>
        firm?.Asset == "foundry" || firm?.DivestedLines.Count > 0 || firm?.EmpireHoldings.Any(h => h.Kind == EmpireKind.Fab) == true ? 1 : 0;

    private readonly record struct EquipmentBidder(int Id, int SourceIndex, IndustryRivalFirm Firm);

    private sealed class RivalEquipmentPlanning
    {
        internal readonly List<EquipmentBidder> Candidates = new();
        internal readonly HashSet<string> Excluded = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, int> OwnerTiers = new(StringComparer.Ordinal);
        internal readonly Dictionary<int, int> LineTiers = new();
        private readonly Dictionary<int, (HardwareEquipmentBid Bid, int Order)> receipts = new();

        internal void Clear()
        {
            Candidates.Clear(); Excluded.Clear(); OwnerTiers.Clear(); LineTiers.Clear();
            receipts.Clear();
        }

        internal void RecordLineReceipt(HardwareEquipmentBid bid, int order)
        {
            if (!receipts.TryGetValue(bid.InstalledLineId, out var previous) || bid.Installed > previous.Bid.Installed)
                receipts[bid.InstalledLineId] = (bid, order);
        }

        internal HardwareEquipmentBid LatestReceipt(List<IndustryHardwareLine> lines)
        {
            HardwareEquipmentBid latest = null;
            int order = 0;
            foreach (var line in lines)
                if (receipts.TryGetValue(line.CapitalId, out var receipt) && (latest == null ||
                    receipt.Bid.Installed > latest.Installed || receipt.Bid.Installed == latest.Installed && receipt.Order < order)) {
                    latest = receipt.Bid;
                    order = receipt.Order;
                }
            return latest;
        }
    }

    private RivalEquipmentPlanning _rivalEquipmentPlanning;

    // Standalone fixtures collect on the same rules without the monthly kernel's stagger.
    private void CollectEquipmentBids(HardwareEquipmentAuction auction)
    {
        foreach (var offer in ReadRivalEquipmentBids(auction)) SubmitRivalEquipmentBid(auction, offer);
    }

    private IEnumerable<IndustryRivalEquipmentOffer> ReadRivalEquipmentBids(HardwareEquipmentAuction auction)
    {
        if (auction.Sealed && !EquipmentMarketAvailable) yield break;
        var planning = _rivalEquipmentPlanning ??= new();
        planning.Clear();
        bool staggered = KernelPhase == IndustryKernelPhase.Rivals;
        int phase = GameMonth % 3;
        foreach (var bid in auction.Bids) planning.Excluded.Add(bid.Buyer);
        var firms = MarketRivals.Firms;
        for (int i = 0; i < firms.Count; i++) {
            var firm = firms[i];
            if ((staggered && planning.Excluded.Contains(firm.Name)) || !IndependentRival(firm)) continue;
            int id = CompetitorCompanyId(firm.Name);
            if (!staggered || id % 3 == phase) planning.Candidates.Add(new(id, i, firm));
        }
        if (planning.Candidates.Count == 0) yield break;
        planning.Candidates.Sort(static (left, right) => {
            int byId = left.Id.CompareTo(right.Id);
            return byId == 0 ? left.SourceIndex.CompareTo(right.SourceIndex) : byId;
        });

        // The same receipt scan supplies exclusions, installed tiers and the latest factory sites.
        int receiptOrder = 0;
        foreach (var book in Engineering.EquipmentAuctions) foreach (var bid in book.Bids) {
            if (bid.Outstanding) planning.Excluded.Add(EquipmentRecipient(bid));
            if (bid.InstalledLineId > 0) planning.RecordLineReceipt(bid, receiptOrder++);
            if (bid.Result != EquipmentBidResult.Installed) continue;
            if (bid.InstalledLineId != 0)
                planning.LineTiers[bid.InstalledLineId] = Math.Max(bid.Tier, planning.LineTiers.GetValueOrDefault(bid.InstalledLineId));
            else if (bid.Recipient != null)
                planning.OwnerTiers[bid.Recipient] = Math.Max(bid.Tier, planning.OwnerTiers.GetValueOrDefault(bid.Recipient));
        }
        double reserve = EquipmentReserve;
        var terms = auction.Sealed ? new EquipmentOfferTerms(ToolRules) : default;
        foreach (var candidate in planning.Candidates) {
            var firm = candidate.Firm;
            if (planning.Excluded.Contains(firm.Name)) continue;
            int installed = planning.OwnerTiers.GetValueOrDefault(firm.Name);
            foreach (var line in firm.DivestedLines)
                installed = Math.Max(installed, planning.LineTiers.GetValueOrDefault(line.CapitalId));
            if (installed == 0) installed = StartingEquipmentTier(firm);
            int tier = (auction.Sealed ? installed : Math.Max(1, installed)) + 1;
            if (tier > 3 || !PopulationCanInstall(firm.Name, tier)) continue;
            var studio = RivalStudio(firm.Name);
            string region = ResolveEquipmentRivalRegion(firm.Name, planning);
            if (!BestEquipmentRoute(region, tier).Available) continue;
            double price;
            if (auction.Sealed) {
                price = QuoteRivalEquipmentOffer(firm, studio, candidate.Id, tier, region, reserve, terms);
            } else {
                int premium = RivalDraw(MarketRivals.Seed, auction.Year, "tool-offer/" + IndustryReplay.StudioKey(firm.Name), 81);
                double multiplier = 1 + premium / 100d + (firm.Asset == "foundry" ? .45 : 0) + Math.Min(.40, Math.Max(0, firm.LastOrders) / 1000d);
                price = Math.Min(CompetitorConfig.Value.Wallet(studio.Money, studio.EmployeeCount), Math.Round(reserve * multiplier));
            }
            if (price >= reserve) yield return new(candidate.Id, firm.Name, region, tier, price);
        }
    }

    private void SubmitRivalEquipmentBid(HardwareEquipmentAuction auction, IndustryRivalEquipmentOffer offer)
    {
        if (auction.Cleared >= 0 || auction.Bids.Exists(b => b.Buyer == offer.Company) || OutstandingEquipment(offer.Company) != null ||
            MarketRivals.Firms.Find(f => f.Name == offer.Company) is not {} firm || !IndependentRival(firm) ||
            CompetitorCompanyId(offer.Company) != offer.CompanyId || !PopulationCanInstall(offer.Company, offer.Tier) ||
            RivalEquipmentTier(offer.Company) >= offer.Tier || !BestEquipmentRoute(offer.Region, offer.Tier).Available) return;
        var bid = new HardwareEquipmentBid { Buyer = offer.Company, Region = offer.Region, Tier = offer.Tier, Price = offer.Price };
        var route = BestEquipmentRoute(bid.Region, bid.Tier);
        bid.SourceRegion = route.Source;
        if (RivalStudio(bid.Buyer) is not { } bidder || bidder.Wallet.Available < (decimal)bid.Price + route.PermitFee) return;
        if (!auction.Sealed) {
            auction.Bids.Add(bid);
            return;
        }
        if (!FreezeEquipmentOffer(bid)) return;
        int slot = auction.Bids.FindIndex(other => other.CompanyId > bid.CompanyId);
        auction.Bids.Insert(slot < 0 ? auction.Bids.Count : slot, bid);
    }

    private void ClearEquipmentAuction(HardwareEquipmentAuction auction)
    {
        if (auction.Sealed) { ClearSealedEquipment(auction); return; }
        int remaining = auction.Supply;
        foreach (var bid in auction.Bids.OrderByDescending(b => b.Price).ThenBy(b => IndustryReplay.StudioKey(b.Buyer), StringComparer.Ordinal)) {
            bool player = bid.Buyer == RivalPlayer;
            var firm = player ? null : MarketRivals.Firms.Find(f => f.Name == bid.Buyer);
            var route = EquipmentRoute(bid);
            if (!route.Available) { bid.Result = EquipmentBidResult.Sanctioned; continue; }
            if (player ? Engineering.EquipmentDue >= 0 || (bid.DivisionOrder ? Empire.Find(EmpireKind.Fab) == null : Engineering.InstalledTier >= bid.Tier) :
                firm == null || !IndependentRival(firm) || !PopulationCanInstall(firm.Name,bid.Tier) || RivalEquipmentTier(bid.Buyer) >= bid.Tier) { bid.Result = EquipmentBidResult.Ineligible; continue; }
            if (remaining == 0) { bid.Result = auction.Supply == 0 ? EquipmentBidResult.NoSupply : EquipmentBidResult.Outbid; continue; }
            var studio = player ? null : RivalStudio(bid.Buyer);
            float before = player ? _res.Money : studio.Money;
            double available = player ? before : CompetitorConfig.Value.Wallet(before, studio.EmployeeCount);
            if (bid.Price + (double)route.PermitFee > available || before - (float)bid.Price >= before || player && !PayEquipmentAward(bid)) {
                bid.Result = EquipmentBidResult.Unfunded; continue;
            }
            if (!player) studio.PostCash(-((float)bid.Price), StudioCashKind.Investment, bid.Region);
            bid.Paid = (double)before - (player ? _res.Money : studio.Money);
            BuyEquipmentPermit(bid, route);
            int customs = route.CustomsMonths + route.PermitMonths;
            bid.Lead = Math.Clamp(HardwareEngineeringBalance.Int("equipmentLeadMonths") - 6 + customs +
                RivalDraw(MarketRivals.Seed, auction.Year, "tool-lead/" + IndustryReplay.StudioKey(bid.Buyer), 7), 12, 24);
            bid.Due = GameMonth + bid.Lead;
            bid.Result = EquipmentBidResult.InTransit;
            remaining--;
        }
        auction.Cleared = GameMonth;
    }

    private bool PayEquipmentAward(HardwareEquipmentBid bid)
    {
        if (!bid.DivisionOrder) return SpendEquipment(bid.Price, -bid.Tier);
        float before = _res.Money;
        if (!PayDivisionCash(bid.Price, "division_capex")) return false;
        double basis = (double)before - _res.Money;
        Empire.Assets.Add(new(EmpireKind.Fab, EmpireAssetClass.Equipment, basis, GameMonth, bid.Region));
        Empire.PendingCapex += basis;
        return true;
    }

    // Manual and delegated division procurement use the player's single seat in the annual book.
    private EmpireEquipmentResult ProcureDivisionEquipment(EmpireAssetClass kind, string region, double installationCost)
    {
        int tier = kind == EmpireAssetClass.Packaging ? 3 : 2;
        var bid = OpenEquipmentOrders(RivalPlayer).FirstOrDefault(b => b.DivisionOrder && b.Tier == tier && b.Region == region);
        if (bid == null) {
            if (region != EngineeringFabRegion) return EmpireEquipmentResult.Rejected;
            return SubmitEquipmentBid(EquipmentReserve * 1.5, tier) ? EmpireEquipmentResult.Submitted : EmpireEquipmentResult.Rejected;
        }
        if (bid.Result != EquipmentBidResult.Delivered || EquipmentDeliveryBlocked(bid)) return EmpireEquipmentResult.Rejected;
        float before = _res.Money;
        if ((before - (float)installationCost) >= before || !PayDivisionCash(installationCost, "division_capex")) return EmpireEquipmentResult.Rejected;
        FinishEquipmentInstallation(bid, (double)before - _res.Money);
        return EmpireEquipmentResult.Installed;
    }

    private void TickEquipmentAuctions()
    {
        if (!EquipmentMarketAvailable && Engineering.EquipmentAuctions.Count == 0 && Engineering.EquipmentDue < 0) return;
        if (Engineering.EquipmentMonth >= GameMonth) return;
        Engineering.EquipmentMonth = GameMonth;
        if (Engineering.EquipmentDue >= GameMonth && LegacyEquipmentRouteBlocked) Engineering.EquipmentDue++;
        // A real quota block on the main region is what the "sanction bypass" reading needs.
        if (!BestEquipmentRoute(EngineeringFabRegion, 3).Available) Engineering.SanctionBlockSeen = true;
        foreach (var a in Engineering.EquipmentAuctions) {
            foreach (var bid in a.Bids) {
                if (bid.Outstanding) AdvanceEquipmentDelivery(bid);
                if (bid.RefundDue > 0) PayEquipmentRefund(bid);
            }
            if (a.Cleared < 0 && a.Year < IndustryYear) ClearEquipmentAuction(a);
        }
        if (!EquipmentMarketAvailable && CurrentEquipmentAuction == null) return;
        var current = OpenEquipmentAuction();
        if (current.Cleared >= 0) return;
        if (KernelPhase == null) CollectEquipmentBids(current);
        if (GameMonth >= current.Close) ClearEquipmentAuction(current);
    }
    private void AdvanceEquipmentDelivery(HardwareEquipmentBid bid)
    {
        var owner = EquipmentRecipient(bid);
        if (bid.Result == EquipmentBidResult.InTransit && bid.Due <= GameMonth && EquipmentRoute(bid) is { Available: true } route &&
            route.PermitMonths > 0 && !bid.ExportPermit && BuyEquipmentPermit(bid, route)) {
            bid.Due = GameMonth + route.PermitMonths;
        }
        if (EquipmentDeliveryBlocked(bid)) {
            if (bid.Result == EquipmentBidResult.InTransit) bid.Due = Math.Max(GameMonth, bid.Due) + 1;
            return;
        }
        if (GameMonth < bid.Due) return;
        if (bid.Result == EquipmentBidResult.InTransit) {
            bid.Arrival = GameMonth;
            bid.Result = EquipmentBidResult.Delivered;
        }
        if (owner == RivalPlayer) return;
        var studio = RivalStudio(owner);
        if (studio == null || !PopulationCanInstall(owner,bid.Tier)) return;
        double cost = HardwareEngineeringBalance.At("capex", bid.Tier);
        float before = studio.Money;
        if (CompetitorConfig.Value.Wallet(before, studio.EmployeeCount) < cost || before - (float)cost >= before) return;
        var firm = MarketRivals.Firms.Find(f => f.Name == owner);
        if (firm == null) {
            // A stock-exchange acquirer can be an operating studio without a hardware business yet.
            var seller = MarketRivals.Firms.Find(f => f.Name == bid.Buyer);
            if (seller == null) return;
            AddRival(studio, seller.Type, seller.Asset, RivalQuarter, IndustryYear);
            firm = MarketRivals.Firms[^1];
        }
        var line = EquipmentInstallationLine(firm.DivestedLines, bid);
        studio.PostCash(-((float)cost), StudioCashKind.Investment, bid.Region);
        InstallOnFactoryLine(firm.DivestedLines, line, bid);
        FinishEquipmentInstallation(bid, (double)before - studio.Money);
    }
    private void FinishEquipmentInstallation(HardwareEquipmentBid bid, double paid)
    {
        bid.Result = EquipmentBidResult.Installed;
        bid.Installed = GameMonth;
        bid.InstallationPaid = paid;
        string recipient = EquipmentRecipient(bid);
        string owner = recipient == RivalPlayer ? PlayerTechCompany : RivalTechCompany(recipient);
        RecordHardwareTechnology(HardwareFabTechnology(bid.Tier), owner, "equipment_installation",
            FormattableString.Invariant($"hardware.equipment/{owner}/{bid.Tier}/{GameMonth}"));
    }
}
