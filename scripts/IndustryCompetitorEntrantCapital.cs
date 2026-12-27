using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public enum EntrantCapitalAccount { Cash, InvestmentInSubsidiary, PaidInCapital, DueToParent }

public sealed record EntrantCapitalPosting(int CompanyId, EntrantCapitalAccount Account, decimal Debit, decimal Credit);

public sealed record EntrantCapitalTransfer(int EntrantKey, int Month, int ParentId, int SubsidiaryId,
    EntrantCapitalPosting[] Postings)
{
    [JsonIgnore] public decimal SubsidiaryEquity => SubsidiaryCredit(EntrantCapitalAccount.PaidInCapital);
    [JsonIgnore] public decimal SubsidiaryLiability => SubsidiaryCredit(EntrantCapitalAccount.DueToParent);

    private decimal SubsidiaryCredit(EntrantCapitalAccount account) => Postings
        .Where(p => p.CompanyId == SubsidiaryId && p.Account == account).Sum(p => p.Credit - p.Debit);

    // A permanent contribution has no repayment obligation. The parent records an investment and the subsidiary equity.
    internal static EntrantCapitalTransfer Contribution(int key, int month, int parent, int subsidiary, decimal cash) =>
        new(key, month, parent, subsidiary, [
            new(parent, EntrantCapitalAccount.InvestmentInSubsidiary, cash, 0),
            new(parent, EntrantCapitalAccount.Cash, 0, cash),
            new(subsidiary, EntrantCapitalAccount.Cash, cash, 0),
            new(subsidiary, EntrantCapitalAccount.PaidInCapital, 0, cash)
        ]);
}

public sealed class EntrantCapitalBook
{
    public List<EntrantCapitalTransfer> Journal { get; set; } = new();
}

public partial class IndustryCampaignData
{
    // Missing on saves without a new-style entry. EntryFunding remains the parent cash subledger.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EntrantCapitalBook EntrantCapital { get; set; }
}

public partial class GameManager
{
    private const string EntrantParentPrefix = "entrant-parent/";
    private static string EntrantParent(string source) => EntrantParentPrefix + source;

    private static bool AvailableEntrantCapital(CompetitorEntryFunding funds) =>
        funds.Remaining > 0 && funds.Remaining < (double)decimal.MaxValue &&
        (decimal)funds.Remaining > 0 && (double)(decimal)funds.Remaining == funds.Remaining;

    private void PayEntrantCapital(int key, CompetitorEntryFunding funds, CompetitorLegalCompany company, AIStudio studio)
    {
        var parentKey = EntrantParent(funds.Source);
        Industry.CompanyRegister.Register(parentKey);
        int parent = Industry.CompanyRegister.Find(parentKey);
        var transfer = EntrantCapitalTransfer.Contribution(key, GameMonth, parent, company.Id, (decimal)funds.Remaining);

        studio.PostCash(funds.Remaining, StudioCashKind.PaidIn, funds.Source, exact: transfer.SubsidiaryEquity);
        Industry.Competitors.EntryFunding[key] = funds with { Month = GameMonth, Transferred = funds.Remaining, Remaining = 0 };
        company.Funding = new(parent, GameMonth, funds.Remaining);
        company.ParentId = parent;
        (Industry.EntrantCapital ??= new()).Journal.Add(transfer);
    }

    private static void ValidateEntrantCapital(IndustryCampaignData data, int month)
    {
        var population = data.Population;
        if (population?.Active == null || population.Archive == null)
            throw new JsonException("Missing entrant capital counterparties");
        var registered = data.CompanyRegister.Companies;
        bool IsEntrantParent(int id) => id > 0 && id <= registered.Count &&
            registered[id - 1].StartsWith(EntrantParentPrefix, StringComparison.Ordinal);
        var subsidiaries = population.Active.Where(c => c != null && IsEntrantParent(c.ParentId)).Select(c => c.Id)
            .Concat(population.Archive.Where(c => c != null && IsEntrantParent(c.ParentId)).Select(c => c.Id)).ToHashSet();
        if (data.EntrantCapital == null && subsidiaries.Count == 0) return;
        var journal = data.EntrantCapital?.Journal ?? throw new JsonException("Missing entrant capital journal");
        var keys = new HashSet<int>();
        int priorMonth = -1;
        foreach (var transfer in journal) {
            if (transfer == null || !keys.Add(transfer.EntrantKey) || transfer.Month < priorMonth || transfer.Month > month ||
                !data.Competitors.EntryFunding.TryGetValue(transfer.EntrantKey, out var funds) ||
                transfer.Month != funds.Month || funds.Remaining != 0 || funds.Transferred <= 0 ||
                funds.Transferred >= (double)decimal.MaxValue || (double)(decimal)funds.Transferred != funds.Transferred ||
                transfer.ParentId <= 0 || transfer.ParentId != data.CompanyRegister.Find(EntrantParent(funds.Source)) ||
                transfer.SubsidiaryId == transfer.ParentId || !subsidiaries.Remove(transfer.SubsidiaryId) || transfer.Postings == null)
                throw new JsonException("Invalid entrant capital transfer");

            var expected = EntrantCapitalTransfer.Contribution(transfer.EntrantKey, transfer.Month,
                transfer.ParentId, transfer.SubsidiaryId, (decimal)funds.Transferred);
            if (!transfer.Postings.SequenceEqual(expected.Postings)) throw new JsonException("Unbalanced entrant capital transfer");

            var company = population.Active.Find(c => c?.Id == transfer.SubsidiaryId);
            var closed = population.Archive.Find(c => c?.Id == transfer.SubsidiaryId);
            string name = company?.Name ?? closed?.Name;
            if (name == null || (company?.Founded ?? closed.Founded) != transfer.Month ||
                (company?.ParentId ?? closed.ParentId) != transfer.ParentId ||
                !data.Rivals.Firms.Exists(f => f.Name == name && f.EntrantKey == transfer.EntrantKey) ||
                company != null && company.Funding != new CompetitorFunding(transfer.ParentId, transfer.Month, funds.Transferred))
                throw new JsonException("Entrant capital counterparty mismatch");

            if (company?.CashBook is { Origin: "incorporation" } cash &&
                (cash.Opening != 0 || cash.OpeningRemainder != 0 || cash.Vouchers?.FirstOrDefault() is not
                    { Kind: StudioCashKind.PaidIn } voucher || voucher.Month != transfer.Month ||
                    voucher.Source != funds.Source || voucher.Amount != funds.Transferred || voucher.ExactAmount != expected.SubsidiaryEquity))
                throw new JsonException("Entrant capital cash voucher mismatch");
            priorMonth = transfer.Month;
        }
        if (subsidiaries.Count != 0) throw new JsonException("Missing subsidiary capital transfer");
    }
}
