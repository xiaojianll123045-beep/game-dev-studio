using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using WorldEconomy;

internal sealed record EmpireTaxRate(int Year,int Month,decimal Rate,string Source)
{
    internal int Period => 12 * Year + Month;
}
internal sealed record EmpireRegionalTaxTable(string Proxy, EmpireTaxRate[] IncomeTax, EmpireTaxRate[] ImportDuty);
internal sealed record EmpireTaxTable(EmpireTaxRate FallbackIncomeTax, EmpireTaxRate FallbackImportDuty,
    Dictionary<string,EmpireRegionalTaxTable> Regions)
{
    internal static readonly Lazy<EmpireTaxTable> Config = new(() => JsonSerializer.Deserialize<EmpireTaxTable>(
        FileAccess.GetFileAsString("res://scripts/world_economy/empire_taxes.json")));

    internal decimal Rate(string area,int year,int month,bool customs)
    {
        var region = Regions.GetValueOrDefault(area);
        var rates = customs ? region?.ImportDuty : region?.IncomeTax;
        var rate = rates?.Where(r => r.Period <= 12 * year + month).MaxBy(r => r.Period) ??
            (customs ? FallbackImportDuty : FallbackIncomeTax);
        if (rate.Rate is < 0 or > 1 || string.IsNullOrWhiteSpace(rate.Source)) throw new JsonException("Invalid tax rate");
        return rate.Rate;
    }
}

public sealed partial class EmpireState
{
    public CorporateIncomeTaxAccount IncomeTaxAccount { get; set; }
    public int CorporateTaxYear { get; set; }
    public decimal CorporateTaxYearProfit { get; set; }
    public decimal CorporateTaxYearAssessed { get; set; }
    public decimal CorporateTaxPayable { get; set; }
    public decimal IncomeTaxPaidSinceStatement { get; set; }
    public decimal LatestIncomeTax { get; set; }
    public decimal LatestIncomeTaxPayment { get; set; }
    public decimal PendingCustomsDuty { get; set; }
}

public partial class GameManager
{
    // These tables capture historical law at founding. Later surcharges come from simulated trade pressure.
    private FixF21TaxPolicy F21TaxPolicy(string region, int month) => FixF21TaxPolicy.For(region, _calendar.StartYear);

    private decimal CorporateTaxRate(string region, int month) => EmpireTaxTable.Config.Value.Rate(
        region, _calendar.StartYear, 1, false);

    private (decimal Assessed, decimal Paid) CloseCorporateTax(int month, double statementProfit)
    {
        var account = Empire.IncomeTaxAccount ??= new() {
            Year = Empire.CorporateTaxYear, Profit = Empire.CorporateTaxYearProfit,
            Assessed = Empire.CorporateTaxYearAssessed, Balance = Empire.CorporateTaxPayable
        };
        if (account.ClosedMonth >= month) return default;
        var policy = F21TaxPolicy(HomeRegion, month);
        // A prior-version payment could still be in this close's pre-tax operating expenses.
        statementProfit += (double)Empire.IncomeTaxPaidSinceStatement;
        Empire.IncomeTaxPaidSinceStatement = 0;
        var tax = account.Close(CalendarYearAt(month - 1), month, statementProfit, CorporateTaxRate(HomeRegion, month),
            _res.AvailableForBank, amount => _res.PostExactCorporateCash(amount, "corporate_tax", "world_economy.tax.income"),
            policy, Kernel.Finance.Pending.EligibleResearch, StudioDue <= 0, Empire.ResearchTax.Close(policy.ResearchExtraDeduction));
        Empire.CorporateTaxPayable = Math.Max(0, account.Balance);
        Empire.LatestIncomeTax = tax.Assessed;
        Empire.LatestIncomeTaxPayment = tax.Paid;
        return tax;
    }

    private void CloseStudioCorporateTaxes()
    {
        if (_competitor != null)
            foreach (var studio in _competitor.OperatingStudios) CloseStudioCorporateTax(studio);
        RetireSkippedDmRivalIncomeTaxDues();
    }

    private void CloseStudioCorporateTax(AIStudio studio)
    {
        if (studio.FinanceBook is not {} book) return;
        var firm = FindSettlementFirm(studio.Name);
        CloseAuditedStudioAccounts(studio, firm);
        var row = book.Period(GameMonth);
        if (book.IncomeTaxAccount?.ClosedMonth >= GameMonth) return;
        var account = book.IncomeTaxAccount ??= new();
        var company = PopulationCompany(studio.Name);
        string region = company == null ? HomeRegion : (company.RegisteredOffice ?? ResolveCompanyOffice(company)).Region;
        // Only the legal company's bound operating book can support a saved instruction.
        var risk = _dmFirmRiskPhase == DmRivalIncomeTaxPhase && company is { Id: > 0 } &&
            ReferenceEquals(company.AuditedOperatingBook, book) ? DmFirmRiskOpen : null;
        if (risk != null && account.ClosedMonth > 0 && account.Balance > 0)
            QueueDmRivalIncomeTaxDue(risk, company.Id, GameMonth, account.Balance);
        row.TaxDetails = F21CloseInputVat(studio, row.TaxDetails ?? new());
        row.Development = F21CloseDevelopment(GameMonth, studio);
        var policy = F21TaxPolicy(region, GameMonth);
        var tax = account.Close(CalendarYearAt(GameMonth - 1), GameMonth, row.Income - row.StatementCost + row.Development.TaxAdjustment,
            CorporateTaxRate(region, GameMonth), maximum => Math.Min(maximum, studio.Wallet.Available), amount => {
                studio.PostCash((double)amount, StudioCashKind.CorporateTax, "corporate_tax", exact: amount);
                return true;
            }, policy, row.EligibleResearch, F21RivalOrdinaryBillsAllowed(studio, firm), book.ResearchTax.Close(policy.ResearchExtraDeduction),
            risk == null ? null : (balance, pay) => ResolveDmRivalIncomeTaxDue(risk, company.Id, studio, balance, pay));
        row.TaxDetails = (row.TaxDetails ?? new()) with { LossCarryforward = account.RemainingLoss,
            CurrentYearLoss = account.CurrentYearLoss, PrepaidIncomeTax = Math.Max(0, -account.Balance), ResearchTaxSavings = account.ResearchTaxSavings, CustomsDuty = row.CustomsDuty };
        row.IncomeTax = tax.Assessed;
        row.IncomeTaxPaid = tax.Paid;
        if (risk != null && account.Balance > 0)
            QueueDmRivalIncomeTaxDue(risk, company.Id, checked(GameMonth + 1), account.Balance);
    }

    private decimal ImportDuty(string destination, string origin, decimal invoice) => origin == destination ? 0 :
        decimal.Round(invoice * (EmpireTaxTable.Config.Value.Rate(destination, _calendar.StartYear, 1, true) +
            (decimal)EconomicTradeRisk(destination)), 2);
}
