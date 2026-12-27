using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private const string DmRivalIncomeTaxSource = "scheduled-rival-income-tax";
    private const string DmRivalIncomeTaxPrefix = "rival-income-tax/";
    private const int DmRivalIncomeTaxPhase = (int)MonthClosePhase.Taxes + 1;

    private static string DmRivalIncomeTaxId(int companyId, int month) =>
        FormattableString.Invariant($"{DmRivalIncomeTaxPrefix}{companyId}/{month}");

    private static DmFirmHardDue QueueDmRivalIncomeTaxDue(DmFirmRiskState risk, int companyId, int month, decimal balance) =>
        risk.QueueDue(DmRivalIncomeTaxId(companyId, month), new(companyId, DmFirmRiskCurrency),
            new(month, DmRivalIncomeTaxPhase), DmFirmMinor(balance), DmRivalIncomeTaxSource);

    private decimal ResolveDmRivalIncomeTaxDue(DmFirmRiskState risk, int companyId, AIStudio studio, decimal balance, Func<decimal> pay)
    {
        if (balance <= 0)
        {
            risk.ClearDue(risk.Pending.GetValueOrDefault(DmRivalIncomeTaxId(companyId, GameMonth)));
            return pay();
        }

        var due = QueueDmRivalIncomeTaxDue(risk, companyId, GameMonth, balance);
        var receipt = risk.ResolveDue(due, due.At, DmFirmRivalCash(studio),
            () => DmFirmMinor(balance - pay()), independentCompanyOrder: true);
        return (receipt.Due.Amount - receipt.Unpaid) / 100m;
    }

    private void RetireSkippedDmRivalIncomeTaxDues()
    {
        if (_dmFirmRiskPhase != DmRivalIncomeTaxPhase || DmFirmRiskOpen is not { } risk) return;
        foreach (var due in risk.Pending.Values.Where(due => due.Source == DmRivalIncomeTaxSource &&
            due.At.Month == GameMonth).ToArray()) risk.ClearDue(due);
    }

    private void RetireDmRivalIncomeTaxDuesForCompany(int companyId)
    {
        if (DynamicMarket?.Enterprise?.Risk is not { } risk) return;
        string id = DmRivalIncomeTaxId(companyId, GameMonth);
        risk.ClearDue(risk.Pending.GetValueOrDefault(id));
        id = DmRivalIncomeTaxId(companyId, checked(GameMonth + 1));
        risk.ClearDue(risk.Pending.GetValueOrDefault(id));
    }

    private static void ValidateDmRivalIncomeTaxSave(IndustryCampaignData candidate, int savedMonth)
    {
        if (candidate.Kernel.DynamicMarket.Enterprise?.Risk is not { } risk) return;
        var dues = risk.Pending.Values.Where(due => due.Source == DmRivalIncomeTaxSource ||
            due.Id.StartsWith(DmRivalIncomeTaxPrefix, StringComparison.Ordinal)).ToArray();
        if (dues.Length == 0) return;

        var companies = candidate.Population.Active.ToDictionary(company => company.Id);
        foreach (var due in dues)
        {
            int id = due.Account.CompanyId;
            if (id <= 0 || due.Account.Currency != DmFirmRiskCurrency || due.Source != DmRivalIncomeTaxSource ||
                due.At.Month != (long)savedMonth + 1 || due.At.Phase != DmRivalIncomeTaxPhase ||
                due.Id != DmRivalIncomeTaxId(id, due.At.Month) || !companies.TryGetValue(id, out var company))
                throw new JsonException("Invalid rival income tax instruction");
            if (company.AuditedOperatingBook?.IncomeTaxAccount is not { Balance: > 0 } tax ||
                tax.ClosedMonth != savedMonth || tax.Balance > decimal.MaxValue / 100m ||
                DmFirmMinor(tax.Balance) != due.Amount)
                throw new JsonException("Rival income tax instruction disagrees with the saved tax account");
        }
    }
}
