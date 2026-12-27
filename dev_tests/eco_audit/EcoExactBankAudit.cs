#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

public partial class GameManager
{
    private const string ExactBankSource = "qa/bank/exact-transfer";
    // Captured production M1 office_move posting, with the positive mirror for cash conservation.
    private const double OriginalOfficeMove = 2934.665481970227;
    private const decimal ExactBankTransfer = 2934.66548197023m;

    internal void AuditExactBankTransfer(bool resume, string slot)
    {
        var companies = Population.Active.Where(c => c.CashBook != null && RivalStudio(c.Name) is { Audited: true }).OrderBy(c => c.Id).ToArray();
        if (!resume)
        {
            var payer = RivalStudio(companies.First(c => RivalStudio(c.Name).Wallet.Available > ExactBankTransfer).Name);
            var payee = RivalStudio(companies.First(c => c.Name != payer.Name).Name);
            if (OriginalOfficeMove == (double)ExactBankTransfer) throw new InvalidOperationException("Office move fixture must reproduce mismatched projections");
            payer.PostCash(-OriginalOfficeMove, StudioCashKind.Expense, ExactBankSource, exact: -ExactBankTransfer);
            payee.PostCash(OriginalOfficeMove, StudioCashKind.Expense, ExactBankSource, exact: ExactBankTransfer);
        }

        var transfers = companies.Select(c => (Company: c, Voucher: c.CashBook.Vouchers.SingleOrDefault(v => v.Source == ExactBankSource)))
            .Where(row => row.Voucher != null).OrderBy(row => row.Voucher.Amount).ToArray();
        if (transfers.Length != 2 || transfers.Sum(x => x.Voucher.ExactAmount) != 0 ||
            transfers[0].Voucher.ExactAmount != -ExactBankTransfer || transfers[1].Voucher.ExactAmount != ExactBankTransfer)
            throw new InvalidOperationException("Exact transfer failed conservation");
        foreach (var (company, voucher) in transfers)
        {
            var book = company.CashBook;
            var live = RivalStudio(company.Name).Wallet;
            if (voucher.Amount != (double)voucher.ExactAmount.Value || book.Vouchers[^1] != voucher || book.ReplayWallet() != live)
                throw new InvalidOperationException("Exact transfer differs from wallet replay");
            var opening = new StudioCashBook { Origin = book.Origin, Opening = book.Opening, OpeningRemainder = book.OpeningRemainder,
                Month = book.Month, Vouchers = book.Vouchers.Take(book.Vouchers.Count - 1).ToList() }.ReplayWallet();
            var changed = live.ChangeFrom(opening);
            if (changed != voucher.ExactAmount) throw new InvalidOperationException("Exact transfer differs from actual cash debit");
            GD.Print($"AUDIT BANK EXACT resume={resume} id={company.Id} amount={voucher.Amount:R} exact={voucher.ExactAmount} cashDelta={changed} balance={live.Balance:R} remainder={live.Remainder}");
        }
        if (resume) return;

        AuditCheckpoint(slot);
        using var saved = SaveFileIO.Read(slot);
        var original = JsonNode.Parse(saved.RootElement.GetRawText());
        var broken = FindExactBankVoucher(original) ?? throw new InvalidOperationException("Cash transfer missing in checkpoint");
        broken["Amount"] = broken["Amount"].GetValue<double>() + 0.01;
        string malformed = original.ToJsonString();
        bool rejected = false;
        try { SaveFileIO.ValidateForWrite(malformed); }
        catch (JsonException e) when (e.Message.Contains("Inconsistent bank voucher amount", StringComparison.Ordinal)) { rejected = true; }
        if (!rejected) throw new InvalidOperationException("Damaged bank voucher was accepted for saving");
        const string corruptSlot = "user://audit-corrupt-bank.json";
        File.WriteAllText(ProjectSettings.GlobalizePath(corruptSlot), malformed);
        if (SaveFileIO.Inspect(corruptSlot, out _, out _)) throw new InvalidOperationException("Damaged bank voucher was accepted on read");
        GD.Print("AUDIT BANK EXACT corruptAmount=+0.01 saveRejected=True inspectRejected=True");
    }

    private static JsonObject FindExactBankVoucher(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            if (obj["Source"] is JsonValue v && v.TryGetValue<string>(out string source) && source == ExactBankSource && obj["ExactAmount"] != null)
                return obj;
            foreach (var (_, child) in obj) if (FindExactBankVoucher(child) is {} found) return found;
        }
        if (node is JsonArray arr)
            foreach (var child in arr) if (FindExactBankVoucher(child) is {} found) return found;
        return null;
    }
}
#endif
