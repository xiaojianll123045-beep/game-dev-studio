using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private const string DmRivalBankSource = "scheduled-rival-bank-installment";
    private const int DmRivalBankPhase = (int)MonthClosePhase.RivalSettlement + 1;

    private static string DmRivalBankId(int companyId, long generation, int month) =>
        FormattableString.Invariant($"rival-bank/{companyId}/{generation}/{month}");

    private static bool CanScheduleDmRivalBank(CompetitorWorkout workout, CompanyFinanceAccount finance) =>
        workout != null && !workout.BankCalled &&
        (workout.Stage is CompetitorCourtStage.Monitoring or CompetitorCourtStage.Recovered) &&
        finance is not { Frozen: true } && workout.TermLoan?.PreviewNextBankBill() is { Total: > 0 };

    private static void ValidateDmRivalBankSave(IndustryCampaignData candidate, int savedMonth)
    {
        var companies = candidate.Liquidation?.Companies;
        if (companies != null)
            foreach (var workout in companies.Values)
            {
                if (workout.LastBankBill > savedMonth) throw new JsonException("Rival bank billing is later than the save month");
                workout.TermLoan?.ValidateBankBillDates(savedMonth);
            }
        if (candidate.Kernel.DynamicMarket.Enterprise?.Risk is not { } risk) return;
        foreach (var (id, due) in risk.Pending)
        {
            if (due.Source != DmRivalBankSource && !id.StartsWith("rival-bank/", StringComparison.Ordinal)) continue;
            int companyId = due.Account.CompanyId;
            var workout = companies?.GetValueOrDefault(companyId);
            var finance = candidate.CompanyFinance?.GetValueOrDefault(companyId);
            if (companyId <= 0 || due.Source != DmRivalBankSource || due.Account.Currency != DmFirmRiskCurrency ||
                due.At.Phase != DmRivalBankPhase || due.At.Month != (long)savedMonth + 1 ||
                !CanScheduleDmRivalBank(workout, finance) || workout.BankContractGeneration <= 0 ||
                id != DmRivalBankId(companyId, workout.BankContractGeneration, due.At.Month))
                throw new JsonException("Rival bank instruction disagrees with the saved contract");
        }
    }

    private void ScheduleDmRivalBankDue(int companyId, CompetitorWorkout workout)
    {
        if (!HasIndustryCampaign || DynamicMarket.Enterprise?.Risk is not { } risk || companyId <= 0) return;
        if (!CanScheduleDmRivalBank(workout, Industry.CompanyFinance.GetValueOrDefault(companyId)))
        {
            RetireDmRivalBankDue(companyId);
            return;
        }
        var bill = workout.TermLoan.PreviewNextBankBill();
        int nextMonth = checked(GameMonth + 1);
        workout.IdentifyExistingBankContract();
        string id = DmRivalBankId(companyId, workout.BankContractGeneration, nextMonth);
        foreach (var old in risk.Pending.Values.Where(row => row.Source == DmRivalBankSource &&
            row.Account.CompanyId == companyId && row.At.Month >= nextMonth && row.Id != id).ToArray()) risk.ClearDue(old);
        risk.QueueDue(id, new(companyId, DmFirmRiskCurrency),
            new(nextMonth, DmRivalBankPhase), DmFirmMinor(bill.Total), DmRivalBankSource);
    }

    private void ScheduleDmRivalBankMonth()
    {
        foreach (var (companyId, workout) in Court.Companies)
            if (workout.TermLoan != null && PopulationById(companyId) is { } company &&
                DmFirmRiskStudio(company.Name) != null) ScheduleDmRivalBankDue(companyId, workout);
    }

    private DmFirmHardDue ConfirmDmRivalBankDue(AIStudio studio, CompetitorWorkout workout, LoanSystem loan)
    {
        if (DmFirmRiskOpen is not { } risk || _dmFirmRiskPhase != DmRivalBankPhase) return null;
        string id = DmRivalBankId(CompetitorCompanyId(studio.Name), workout.BankContractGeneration, GameMonth);
        if (!risk.Pending.TryGetValue(id, out var due)) return null;
        var actual = loan.Installments.LastOrDefault(bill => bill.BankDueMonth == GameMonth);
        if (actual is { Total: > 0 })
            return risk.QueueDue(id, due.Account, due.At, DmFirmMinor(actual.Total), DmRivalBankSource);
        risk.ClearDue(due);
        return null;
    }

    private void RetireDmRivalBankDue(int companyId)
    {
        if (!HasIndustryCampaign || DynamicMarket.Enterprise?.Risk is not { } risk) return;
        foreach (var due in risk.Pending.Values.Where(due => due.Source == DmRivalBankSource &&
            due.Account.CompanyId == companyId).ToArray()) risk.ClearDue(due);
    }

    private void RetireSkippedDmRivalBankDues()
    {
        if (DmFirmRiskOpen is not { } risk || _dmFirmRiskPhase != DmRivalBankPhase) return;
        foreach (var due in risk.Pending.Values.Where(due => due.Source == DmRivalBankSource &&
            due.At.Month == GameMonth).ToArray()) risk.ClearDue(due);
    }
}
