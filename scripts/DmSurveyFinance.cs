using System;
using System.Collections.Generic;
using System.Linq;

public sealed partial class IndustryKernelJournal
{
    public double DmSurveyExpense { get; set; }
}

public partial class GameManager
{
    private DmSurveyState DmSurveyBook => HasIndustryCampaign ? DynamicMarket?.Survey : null;
    private bool CanRunDmSurveyCommand => DmSurveyBook != null && !_closingMonth && !_gameOver && !ModDecisionReadOnly &&
        !_savingGame && !_careerQuitting && !_careerRestoreIncomplete &&
        (!GlobalSettings.MultiplayerCareerSaves || OfficeBoundary && !OfficeNeedsSave);
    private void ExecuteDmSurveyCommand(Action action)
    {
        var undo = IndustryKernelMonthUndo.Begin(this);
        try { action(); }
        catch { undo.Restore(); throw; }
        finally { undo.Release(); }
    }

    private AIStudio DmSurveyStudio(string company) => company == PlayerTechCompany || string.IsNullOrEmpty(company)
        ? null : _competitor?.Studios.Find(s => TechParty(s) == company);

    private bool DmSurveyOperating(string company) => company == PlayerTechCompany ? !_gameOver :
        DmSurveyStudio(company) is { IsOperating: true } s && !CourtFrozen(s.Name);
    private bool DmSurveyCompanyExists(string company) => company == PlayerTechCompany ? !_gameOver :
        DmSurveyStudio(company) is { IsOperating: true };

    private long DmSurveySpendable(string company, long upTo)
    {
        if (upTo <= 0) return 0;
        decimal bound = upTo / 100m;
        decimal available = company == PlayerTechCompany ? _res.AvailableForBank(bound) : DmSurveyStudio(company)?.Wallet.Available ?? 0;
        return (long)decimal.Floor(Math.Min(available, bound) * 100m);
    }

    internal long DmSurveyRestrictedCash(string companyId) => DmSurveyBook?.Contracts.Values.Sum(c =>
        c.Periods.Sum(p => c.Buyer == companyId ? p.Escrow : c.Supplier == companyId ? p.Guarantee : 0)) ?? 0;

    public IReadOnlyList<DmSurveyLedgerEntry> GetDmSurveyLedger(string companyId) => !DmSurveyPlayer(companyId)
        ? [] : DmSurveyBook.Ledger.Values.Where(x => x.Buyer == companyId || x.Supplier == companyId)
            .Where(x => x.Supplier == companyId || x.ExternalCosts == 0)
            .OrderBy(x => x.Month).ThenBy(x => x.Id, StringComparer.Ordinal).ToArray();

    // One clearance names both company wallet entries and their escrow movements. The caller commits the contract state in the same checkpoint.
    private void DmSurveyPost(DmSurveyLedgerEntry entry)
    {
        var ledger = DmSurveyBook.Ledger;
        if (ledger.TryGetValue(entry.Id, out var prior))
        {
            if (prior != entry) throw new InvalidOperationException("Conflicting survey clearance");
            return;
        }
        if ((decimal)entry.BuyerCash + entry.SupplierCash + entry.BuyerEscrow + entry.SupplierEscrow + entry.ExternalCosts != 0)
            throw new InvalidOperationException("Unbalanced survey clearance");

        if (entry.BuyerEscrow > 0) DmSurveyCash(entry.Buyer, -entry.BuyerEscrow, entry.Id, true);
        if (entry.SupplierEscrow > 0) DmSurveyCash(entry.Supplier, -entry.SupplierEscrow, entry.Id, true);
        if (entry.BuyerEscrow < 0)
        {
            long applied = entry.Reason == "amend" ? 0 : entry.AcceptedPrice;
            DmSurveyCash(entry.Buyer, -entry.BuyerEscrow - applied, entry.Id, true);
            DmSurveyRecognizeExpense(entry.Buyer, applied);
        }
        if (entry.SupplierEscrow < 0) DmSurveyCash(entry.Supplier, -entry.SupplierEscrow - entry.Penalty, entry.Id, true);
        if (entry.Penalty > 0)
        {
            DmSurveyRecognizeExpense(entry.Supplier, entry.Penalty);
            DmSurveyCash(entry.Buyer, entry.Penalty, entry.Id, false, compensation: true);
        }
        if (entry.AcceptedPrice > 0)
        {
            if (entry.BuyerEscrow == 0) DmSurveyCash(entry.Buyer, -entry.AcceptedPrice, entry.Id, false);
            DmSurveyCash(entry.Supplier, entry.AcceptedPrice, entry.Id, false);
        }
        if (entry.ExternalCosts > 0) DmSurveyCash(entry.Supplier, -entry.ExternalCosts, entry.Id, false);
        ledger.Add(entry.Id, entry);
    }

    private void DmSurveyRecognizeExpense(string company, long cents)
    {
        if (cents == 0) return;
        decimal amount = cents / 100m;
        if (company == PlayerTechCompany)
        {
            Kernel.Finance.Pending.DmSurveyExpense += (double)amount;
        }
        else if (DmSurveyStudio(company) is { } studio)
        {
            studio.OpenOperatingBooks(StudioPostingMonth);
            studio.FinanceBook.Period(StudioPostingMonth).Cost += (double)amount;
        }
    }

    private void DmSurveyCash(string company, long cents, string clearance, bool escrow, bool compensation = false)
    {
        if (cents == 0) return;
        decimal amount = cents / 100m;
        if (company == PlayerTechCompany)
        {
            string category = escrow ? (cents < 0 ? "corporate_investment" : "corporate_recovery") :
                compensation ? "dm_survey_compensation" : cents < 0 ? "research" : "outsource";
            if (!_res.PostExactCorporateCash(amount, category, operatingIncome: !escrow && cents > 0, detail: clearance))
                throw new InvalidOperationException("Survey wallet debit failed after funding check");
            if (escrow && cents < 0) _res.MonthlyCapitalOutflow -= (float)amount;
            if (escrow && cents > 0)
            {
                _res.MonthlyExpense += (float)amount;
                _res.MonthlyIncome += (float)amount;
                _res.MonthlyCapitalInflow += (float)amount;
            }
        }
        else
        {
            var studio = DmSurveyStudio(company) ?? throw new InvalidOperationException("Survey company wallet missing");
            if (amount < 0 && studio.Wallet.Available < -amount) throw new InvalidOperationException("Survey company funds changed");
            studio.OpenOperatingBooks(StudioPostingMonth);
            if (!escrow && !compensation && cents > 0) ReceiveStudioRevenue(studio, (float)amount, StudioCashKind.Contract, clearance, exact: amount);
            else studio.PostCash((double)amount, escrow ? StudioCashKind.Escrow : StudioCashKind.Contract, clearance, exact: amount);
        }
    }
}
