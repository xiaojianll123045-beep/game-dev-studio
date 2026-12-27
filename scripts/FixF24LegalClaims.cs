using System;
using System.Collections.Generic;
using System.Linq;

public enum F24ClaimKind { CommercialDelivery, UnpaidWages }
public enum F24ClaimStatus { Eligible, Filed, Settled, Awarded, Dismissed, Paid, Expired }

public sealed record F24LegalClaim(string Id, F24ClaimKind Kind, string Claimant, string Respondent, string Region,
    string Contract, int IncidentMonth, decimal EvidenceAmount, F24ClaimStatus Status = F24ClaimStatus.Eligible,
    int DueMonth = -1, decimal Outstanding = 0, decimal Recovered = 0);

public sealed record F24LegalQuote(bool Available, string Reason, decimal Fee, decimal Amount, int DueMonth);

public partial class IndustryCampaignData
{
    public List<F24LegalClaim> F24LegalClaims { get; set; } = new();
}

public partial class GameManager
{
    private const string F24WorkerClaimants = "employees";
    public IReadOnlyList<F24LegalClaim> CareerLegalClaims() => HasIndustryCampaign ? Industry.F24LegalClaims
        .Where(c => PlayerPressureId(c.Claimant) || PlayerPressureId(c.Respondent)).ToArray() : Array.Empty<F24LegalClaim>();

    private F24LegalClaim FindCareerClaim(string id) => Industry.F24LegalClaims.Find(c => c.Id == id);

    public F24LegalQuote PreviewCareerClaim(string id, bool settle = false) =>
        QuoteCareerClaim(id, PlayerTechCompany, settle);

    private F24LegalQuote QuoteCareerClaim(string id, string actor, bool settle)
    {
        var claim = HasIndustryCampaign ? FindCareerClaim(id) : null;
        var r = FixF24Regulation.Rules;
        bool eligible = claim != null && (settle
            ? actor == claim.Respondent && claim.Status is F24ClaimStatus.Eligible or F24ClaimStatus.Filed
            : actor == claim.Claimant && claim.Status == F24ClaimStatus.Eligible) &&
            GameMonth - claim.IncidentMonth < r.ClaimFilingWindow;
        if (!eligible) return new(false, Loc.Tr("world_economy.pressure.Invalid"), 0, 0, GameMonth);
        decimal principal = ClaimPrincipal(claim);
        decimal amount = settle && claim.Kind == F24ClaimKind.CommercialDelivery ? decimal.Ceiling(principal * r.SettlementRate) : principal;
        decimal fee = settle ? amount : claim.Kind == F24ClaimKind.UnpaidWages ? 0 : decimal.Ceiling(amount * r.ClaimFilingRate);
        bool funded = actor == F24WorkerClaimants || F24AvailableCash(actor, fee) >= fee;
        return new(amount > 0 && funded, amount <= 0 ? Loc.Tr("world_economy.pressure.Invalid") : funded ? "" : Loc.Tr("fix.f24.unfunded"),
            fee, amount, settle ? GameMonth : GameMonth + r.ClaimMonths);
    }

    public bool TryCareerClaim(string id, bool settle = false) => !ModDecisionReadOnly && ExecuteCareerClaim(id, PlayerTechCompany, settle);

    private bool ExecuteCareerClaim(string id, string actor, bool settle)
    {
        var quote = QuoteCareerClaim(id, actor, settle);
        if (!quote.Available) return false;
        var claim = FindCareerClaim(id);
        int index = Industry.F24LegalClaims.IndexOf(claim);
        if (!settle) {
            if (!PayF24CorporateCost(actor, quote.Fee, "contract_claim_filing")) return false;
            Industry.F24LegalClaims[index] = claim with { Status = F24ClaimStatus.Filed, DueMonth = quote.DueMonth };
        } else {
            decimal amount = CollectCareerClaim(claim, quote.Amount);
            if (amount <= 0) return false;
            Industry.F24LegalClaims[index] = claim with { Status = F24ClaimStatus.Settled, DueMonth = GameMonth,
                Outstanding = quote.Amount - amount, Recovered = amount };
        }
        return true;
    }

    private void RecordFoundryDeliveryClaim(string buyer, string supplier, string contract, double amount)
    {
        if (!double.IsFinite(amount) || amount >= (double)decimal.MaxValue || amount < (double)FixF24Regulation.Rules.ContractClaimMinimum) return;
        string claimant = PlayerPressureId(buyer) ? PlayerTechCompany : buyer;
        string respondent = PlayerPressureId(supplier) ? PlayerTechCompany : supplier;
        string id = $"delivery/{GameMonth}/{claimant}/{respondent}/{contract}";
        int index = Industry.F24LegalClaims.FindIndex(c => c.Id == id);
        if (index < 0) Industry.F24LegalClaims.Add(new(id, F24ClaimKind.CommercialDelivery, claimant, respondent,
            PlayerPressureId(respondent) ? HomeRegion : StudioOfficeRegion(PressureStudio(respondent)) ?? HomeRegion,
            contract, GameMonth, (decimal)amount));
        else if (Industry.F24LegalClaims[index].Status == F24ClaimStatus.Eligible) {
            var prior = Industry.F24LegalClaims[index];
            Industry.F24LegalClaims[index] = prior with { EvidenceAmount = Math.Max(prior.EvidenceAmount, (decimal)amount) };
        }
    }

    private void ObserveF24ChipDelivery(IndustryChipProject chip, IndustryChipOrder order, IndustryChipSupplyReceipt receipt)
    {
        if (chip != null && receipt.Delivered > 0)
            Industry.F24ChipDeliveries.Add(new(GameMonth, new(ChipBuyerRegion(order.BuyerId), chip.Spec.Kind.ToString(), "chip"), chip.Spec.OwnerId, receipt.Delivered));
    }

    private decimal UnpaidCareerWages(string respondent) => PlayerPressureId(respondent)
        ? (decimal)Math.Max(0, _victoryMgr?.WagesDue ?? 0) : Math.Max(0, PressureStudio(respondent)?.Payroll?.WageBalance ?? 0);

    private void RecordLaborClaim(string respondent)
    {
        decimal wages = UnpaidCareerWages(respondent);
        if (wages < FixF24Regulation.Rules.LaborClaimMinimum || Industry.F24LegalClaims.Any(c => c.Kind == F24ClaimKind.UnpaidWages &&
            c.Respondent == respondent && (c.Status is F24ClaimStatus.Eligible or F24ClaimStatus.Filed || c.Outstanding > 0))) return;
        string id = $"wages/{GameMonth}/{respondent}";
        Industry.F24LegalClaims.Add(new(id, F24ClaimKind.UnpaidWages, F24WorkerClaimants, respondent,
            PlayerPressureId(respondent) ? HomeRegion : StudioOfficeRegion(PressureStudio(respondent)) ?? HomeRegion,
            id, GameMonth, wages));
    }

    private decimal ClaimPrincipal(F24LegalClaim claim) => claim.Kind == F24ClaimKind.UnpaidWages
        ? Math.Min(claim.EvidenceAmount, UnpaidCareerWages(claim.Respondent)) : claim.EvidenceAmount;

    private decimal CollectCareerClaim(F24LegalClaim claim, decimal due)
    {
        decimal amount = F24AvailableCash(claim.Respondent, due);
        if (claim.Kind == F24ClaimKind.UnpaidWages) {
            decimal balance = UnpaidCareerWages(claim.Respondent);
            amount = Math.Min(balance, amount);
            if (amount <= 0) return 0;
            if (PlayerPressureId(claim.Respondent)) {
                if (!_res.PostExactCorporateCash(-amount, "salary", "labor_award")) return 0;
                _victoryMgr.WagesDue = (float)(balance - amount);
            } else if (PressureStudio(claim.Respondent) is { Payroll: { } payroll } studio) {
                studio.PostCash(-(double)amount, StudioCashKind.Payroll, "salary", exact: -amount);
                payroll.WageBalance -= amount;
            } else return 0;
            return amount;
        }
        if (amount <= 0 || !PlayerPressureId(claim.Claimant) && PressureStudio(claim.Claimant) == null) return 0;
        if (!PayF24CorporateCost(claim.Respondent, amount, "contract_award")) return 0;
        if (PlayerPressureId(claim.Claimant)) _res.PostExactCorporateCash(amount, "corporate_recovery", "contract_award");
        else PressureStudio(claim.Claimant).PostCash((double)amount, StudioCashKind.Contract, "contract_award", exact: amount);
        return amount;
    }

    private static double RivalLeaseShortfallValue(IndustryCompetitorLease lease, int delivered) =>
        lease.Prepaid / (lease.Until - lease.Start + 1) * (lease.MonthlyUnits - delivered) / lease.MonthlyUnits;

    private void ObserveF24LeaseDelivery()
    {
        // Shortfalls are against reserved slots, not the buyer's funded builds or component inventory.
        // Aggregate identical legacy obligations so they cannot overwrite the same monthly claim.
        var shortfalls = ReadRivalLeaseDelivery().Where(row => row.Contract.Prepaid > 0 && row.Slots < row.Contract.MonthlyUnits)
            .GroupBy(row => (row.Contract.Buyer, row.Contract.Seller, row.Contract.Start, row.Contract.Until));
        foreach (var group in shortfalls) {
            var (buyer, seller, start, until) = group.Key;
            if (PressureStudio(buyer) is not { IsOperating: true }) continue;
            RecordFoundryDeliveryClaim(buyer, seller, $"fab-lease/{start}/{until}",
                group.Sum(row => RivalLeaseShortfallValue(row.Contract, row.Slots)));
        }
    }

    private void CloseCareerLegalClaims()
    {
        ObserveF24LeaseDelivery();
        RecordLaborClaim(PlayerTechCompany);
        foreach (var studio in _competitor.OperatingStudios) RecordLaborClaim(studio.Name);
        for (int i = 0; i < Industry.F24LegalClaims.Count; i++) {
            var claim = Industry.F24LegalClaims[i];
            if (claim.Status == F24ClaimStatus.Eligible) {
                if (ClaimPrincipal(claim) <= 0 || GameMonth - claim.IncidentMonth >= FixF24Regulation.Rules.ClaimFilingWindow)
                    Industry.F24LegalClaims[i] = claim with { Status = F24ClaimStatus.Expired };
                else if (claim.IncidentMonth < GameMonth && !PlayerPressureId(claim.Claimant))
                    ExecuteCareerClaim(claim.Id, claim.Claimant, false);
                continue;
            }
            if (claim.Status == F24ClaimStatus.Filed && GameMonth >= claim.DueMonth) {
                decimal award = ClaimPrincipal(claim);
                claim = claim with { Status = award > 0 ? F24ClaimStatus.Awarded : F24ClaimStatus.Dismissed, Outstanding = award };
            }
            if (claim.Status == F24ClaimStatus.Awarded || claim.Status == F24ClaimStatus.Settled && claim.Outstanding > 0) {
                decimal nominal = claim.Kind == F24ClaimKind.UnpaidWages ? Math.Min(claim.Outstanding, UnpaidCareerWages(claim.Respondent)) : claim.Outstanding;
                decimal paid = CollectCareerClaim(claim, nominal);
                claim = claim with { Outstanding = nominal - paid, Recovered = claim.Recovered + paid,
                    Status = nominal == paid ? F24ClaimStatus.Paid : claim.Status };
            }
            Industry.F24LegalClaims[i] = claim;
        }
    }
}
