using System;
using System.Collections.Generic;
using System.Linq;
using WorldEconomy;

public sealed class F22PlayerCourt
{
    public int OpenedMonth { get; set; }
    public int EndsMonth { get; set; }
    public int? LegacyLot { get; set; }
    public bool Settled { get; set; }
    public decimal Proceeds { get; set; }
    public decimal StaffUnpaid { get; set; }
    public decimal SupplierUnpaid { get; set; }
    public decimal BankUnpaid { get; set; }
    public decimal BondUnpaid { get; set; }
}

public partial class IndustryCampaignData
{
    public F22PlayerCourt F22PlayerLiquidation { get; set; }
}

internal sealed record F22LiquidationPreview(int EndsMonth, CompetitorCourtLot[] Lots, int? LegacyLot, decimal EstateProceeds,
    double SeniorDue, decimal BankDue, decimal BondDue, string Reason);

public partial class GameManager
{
    private static bool F22LegacyEligible(CompetitorCourtLot lot) => lot.Kind is CompetitorLotKind.Technology or CompetitorLotKind.IP;

    private bool F22RetainsCourtTechnologyTitle(string party, string id) => party != PlayerTechCompany ||
        !Court.Auctions.Any(lot => lot.Seller == 0 && lot.Kind == CompetitorLotKind.Technology && lot.Key == id &&
            lot.Result == CompetitorLotResult.Sold);

    private static void ValidateF22PlayerCourt(IndustryCampaignData data, int month)
    {
        if (data.F22PlayerLiquidation is not {} file) return;
        if (file.OpenedMonth < 0 || file.OpenedMonth > month || file.EndsMonth - (long)file.OpenedMonth != 1 ||
            file.Settled && file.EndsMonth > month || data.CompanyFinance.GetValueOrDefault(0)?.Phase != CompanyFinancePhase.Liquidation ||
            file.Proceeds < 0 || file.StaffUnpaid < 0 || file.SupplierUnpaid < 0 || file.BankUnpaid < 0 || file.BondUnpaid < 0 ||
            file.LegacyLot.HasValue && !data.Liquidation.Auctions.Any(l => l.Seller == 0 && l.Id == file.LegacyLot && F22LegacyEligible(l)) ||
            data.Liquidation.Auctions.Where(l => l.Seller == 0).Any(l => l.OpenedAt != file.OpenedMonth || l.ClosedAt != file.EndsMonth ||
                file.Settled && l.Result == CompetitorLotResult.Open))
            throw new System.Text.Json.JsonException("Invalid player court register");
    }

    internal F22LiquidationPreview PreviewPlayerLiquidation()
    {
        if (!HasIndustryCampaign || Industry.F22PlayerLiquidation is not {} file)
            return new(0, [], null, 0, 0, 0, 0, Loc.Tr(F22Unavailable));
        var positions = Court.Auctions.Where(l => l.Seller == 0).ToArray();
        return new(file.EndsMonth, positions, file.LegacyLot, file.Proceeds, SeniorDue, Loan.Payoff,
            GetCompanyFinance().BondPrincipal + GetCompanyFinance().BondInterestDue,
            file.Settled || _closingMonth || _gameOver || ModDecisionReadOnly ? Loc.Tr(F22Unavailable) : null);
    }

    internal string PreviewPlayerCourtLegacy(int? lotId)
    {
        var preview = PreviewPlayerLiquidation();
        if (preview.Reason != null) return preview.Reason;
        if (lotId.HasValue && !preview.Lots.Any(l => l.Id == lotId && l.Result == CompetitorLotResult.Open && F22LegacyEligible(l)))
            return Loc.Tr(F22Unavailable);
        return null;
    }

    internal bool SelectPlayerCourtLegacy(int? lotId)
    {
        if (PreviewPlayerCourtLegacy(lotId) != null) return false;
        Industry.F22PlayerLiquidation.LegacyLot = lotId;
        return true;
    }

    private void OpenPlayerCourtCase()
    {
        if (Industry.F22PlayerLiquidation != null) return;
        var file = new F22PlayerCourt { OpenedMonth = GameMonth, EndsMonth = GameMonth + 1 };
        Industry.F22PlayerLiquidation = file;
        void List(CompetitorLotKind kind, string key, string title, double basis, int end = 0) {
            if (!double.IsFinite(basis) || basis <= 0) return;
            Court.Auctions.Add(new() { Id = ++Court.LastLot, Seller = 0, Kind = kind, Key = key, Title = title,
                Book = basis, EndOfLife = end, OpenedAt = GameMonth, ClosedAt = file.EndsMonth });
        }
        foreach (var line in Hardware.Lines.Where(l => l.CapitalId > 0)) {
            var value = CourtLineValue(line);
            if (value.End > file.EndsMonth)
                List(CompetitorLotKind.Line, CourtNumber(line.CapitalId), CourtNumber(line.CapitalId), value.Book, value.End);
        }
        foreach (var work in _devMgr.CompletedProjects.Where(p => p.IsReleased && !string.IsNullOrWhiteSpace(p.IPName) && CourtAllowsPlayerIP(p.IPName))
            .GroupBy(p => p.IPName, StringComparer.Ordinal)) {
            var anchor = work.MaxBy(p => p.Revenue);
            var key = $"player-ip/{Uri.EscapeDataString(work.Key)}/{(int)anchor.Genre}/{(int)anchor.Theme}";
            List(CompetitorLotKind.IP, key, work.Key, work.Sum(p => Math.Max(0, (double)p.Revenue)) * CourtRules.Value.ClearancePrice);
        }
        var evidence = WorldTechnology.ToSave().Evidence.Where(r => r.CompanyId == PlayerTechCompany && !(r.Month > GameMonth))
            .GroupBy(r => r.TechId);
        foreach (var tech in evidence.Where(g => g.Any(WorldTechOpenSource.HasTitle) && WorldTechnology.IsAvailable(g.Key))) {
            double appraisal = MinimumTechnologyPrice(tech.Key, PlayerTechCompany, exclusive: false);
            bool published = tech.Any(row => WorldTechOpenSource.IsPublication(row) && !WorldTechnology.IsPublicationWithdrawn(row));
            if (!published) List(CompetitorLotKind.Technology, tech.Key, tech.Key, appraisal * CourtRules.Value.ClearancePrice);
        }
        RecordInboxItem(InboxEventKind.CompanyLiquidation, "baseline:player", Founder.CompanyName);
        PlanCourtBidOrders();
    }

    private bool OwnsPlayerCourtLot(CompetitorCourtLot lot) => Industry.F22PlayerLiquidation is { Settled: false } &&
        (lot.Kind switch {
            CompetitorLotKind.Line => Hardware.Lines.Any(l => CourtNumber(l.CapitalId) == lot.Key) && lot.EndOfLife > GameMonth,
            CompetitorLotKind.IP => CourtAllowsPlayerIP(lot.Title) && _devMgr.CompletedProjects.Any(p => p.IsReleased && p.IPName == lot.Title),
            CompetitorLotKind.Technology => WorldTechnology.IsAvailable(lot.Key),
            _ => false
        });

    private void ConveyPlayerCourtLot(CompetitorCourtLot lot, int id, float price)
    {
        var buyer = RivalStudio(CourtName(id));
        buyer.PostCash(-price, StudioCashKind.Investment, "player-court/" + lot.Id);
        if (lot.Kind == CompetitorLotKind.Line) {
            var line = Hardware.Lines.Single(l => CourtNumber(l.CapitalId) == lot.Key);
            Hardware.Lines.Remove(line);
            CourtFirm(id).DivestedLines.Add(line);
            line.PreAuctionRivalCharge = 0;
            SellCapitalEquipment(line.CapitalId, price, "corporate_recovery", buyer.Name, null);
            IndustryMonthlyDepreciation = (float)IndustryHardwareMonthlyDepreciation;
        } else {
            _res.EarnMoney(price, "corporate_recovery", lot.Title);
            Kernel.Finance.Pending.DisposalProceeds += price;
            if (lot.Kind == CompetitorLotKind.Technology)
                RecordIndustryEvidence(WorldTechnology, [new(lot.Key, TechParty(buyer), WorldTechEvidenceKind.Acquisition,
                    "acquisition_title", GameMonth, "player-court/" + lot.Id, PlayerTechCompany)]);
        }
        Industry.F22PlayerLiquidation.Proceeds += (decimal)price;
    }

    private void TickPlayerCourtCase()
    {
        if (GetCompanyFinance().Phase != CompanyFinancePhase.Liquidation) return;
        OpenPlayerCourtCase();
        var file = Industry.F22PlayerLiquidation;
        if (file.Settled || GameMonth < file.EndsMonth) return;
        foreach (var lot in Court.Auctions.Where(l => l.Seller == 0 && l.Result == CompetitorLotResult.Open).ToArray()) SettleCourtLot(lot);
        var preserved = Court.Auctions.Find(l => l.Id == file.LegacyLot && l.Seller == 0 && F22LegacyEligible(l));
        // A sold corporate right stays with the winner. The founder retains only a nonexclusive archive copy.
        if (preserved != null) _victoryMgr.RecordF22CourtLegacy(preserved.Title);
        DivestPlayerForWorkout(courtFinal: true);
        var account = GetCompanyFinance();
        file.StaffUnpaid = (decimal)_victoryMgr.WagesDue;
        file.SupplierUnpaid = (decimal)(Math.Max(0, SeniorDue - _victoryMgr.WagesDue) + Industry.Warehouse.WriteOff(GameMonth));
        file.BankUnpaid = Loan.Payoff;
        file.BondUnpaid = account.BondPrincipal + account.BondInterestDue;
        if (Loan.HasActiveLoan) {
            decimal capital = Loan.ExactPrincipal;
            PostPlayerPrincipal("court-loss", Credit.Book(accelerated: capital - Loan.BilledPrincipal, loss: capital));
            Loan.ClearContract(player: false);
        }
        account.Bonds.Clear();
        file.Settled = true;
        CompetitorLiquidationSettled?.Invoke(0, CompetitorCourtStage.Archived);
        ShowGameOver();
    }
}
