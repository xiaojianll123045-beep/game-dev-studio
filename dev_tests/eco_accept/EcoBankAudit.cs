#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class GameManager
{
    internal void AuditBankSettlement()
    {
        var c = Population.Active.First(x => x.Id > 0 && !x.InRestructuring && CourtFirm(x.Id) == null &&
            RivalStudio(x.Name) is { IsOperating: true, Audited: true, Money: > 20000 } && !Court.Companies.ContainsKey(x.Id));
        var s = RivalStudio(c.Name);
        var before = s.Wallet;
        // Controlled terms isolate collection from the underwriting decision.
        var loan = new LoanSystem();
        if (!loan.SignTerms(12000, 12000, null, 12, _ => (12000d, .12), levelPayments: true)) throw new Exception("Sign");
        var account = new CompetitorWorkout { TermLoan = loan, BankPrincipal = loan.ExactPrincipal, LastBankBill = GameMonth };
        Court.Companies[c.Id] = account;
        s.OpenOperatingBooks(StudioPostingMonth);
        s.PostBankCash(loan.ExactPrincipal, StudioCashKind.Loan);
        PostRivalBank(s.Name, account, WorldEconomy.Credit.Book(drawn: loan.ExactPrincipal));
        var issued = s.Wallet;
        if (issued.ChangeFrom(before) != 12000 || TryDrawRivalBankLoan(s.Name, 1, 500)) throw new Exception("Repeated draw");
        SettleStudioBank(s, account);
        if (issued != s.Wallet) throw new Exception("Debited in signing month");
        foreach (var tier in new[] { CompetitorTier.Full, CompetitorTier.Specialist })
        {
            c.Tier = tier; BindTierOne(c, s);
            account = JsonSerializer.Deserialize<CompetitorWorkout>(JsonSerializer.Serialize(account));
            Court.Companies[c.Id] = account;
            if (account.BankPrincipal != 12000 || account.TermLoan?.ExactPrincipal != 12000 || s.Wallet != issued)
                throw new Exception("Lost debt or cash during tier transition");
        }
        GameMonth++;
        SettleStudioBank(s, account);
        var paid = s.Wallet;
        decimal principal = 12000m - account.BankPrincipal, debit = -paid.ChangeFrom(issued);
        if (principal <= 0 || debit <= principal || account.LastBankBill != GameMonth) throw new Exception("First bill");
        int entries = c.CashBook.Vouchers.Count;
        SettleStudioBank(s, account);
        if (s.Wallet != paid || c.CashBook.Vouchers.Count != entries || account.BankPrincipal != 12000 - principal ||
            TryDrawRivalBankLoan(s.Name, 1, 500) || c.CashBook.ReplayWallet() != paid) throw new Exception("Duplicate bill or ledger mismatch");
        GD.Print($"AUDIT BANK company={c.Id} issued=12000 principal={principal} interest={debit-principal} outstanding={account.BankPrincipal}");
    }

    internal void AuditPaidIn()
    {
        foreach (var c in Population.Active.Where(x => x.Id > 0 && x.CashBook?.Origin == "incorporation" && x.Funding != null))
        {
            var book = c.CashBook;
            if (book.Vouchers.FirstOrDefault() is not { Kind: StudioCashKind.PaidIn } v || v.Amount != c.Funding.Cash ||
                book.Vouchers.Count(x => x.Kind == StudioCashKind.PaidIn) != 1 || book.ReplayWallet() != RivalStudio(c.Name).Wallet)
                throw new Exception("Paid-in mismatch " + c.Id);
            if (c.Founded == GameMonth) GD.Print($"AUDIT PAIDIN {c.Id} {c.Tier} {v.Amount}");
        }
    }
}
#endif