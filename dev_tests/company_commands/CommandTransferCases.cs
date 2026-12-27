#if DEBUG
using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Godot;

internal static class CommandTransferCases
{
    private const long Maximum = 1_000_000_000_000_000L;

    private sealed record CashState(OpeningAmount PlayerBalance, float PlayerProjection, int PlayerRevision,
        string PlayerCashbook, string PlayerAnnual, StudioWallet RivalWallet, string RivalCashbook,
        string RivalFinance, bool CheatsUsed, int? ControlledId);

    internal static void Run(GameManager game, int rivalId)
    {
        Require(SteamManager.QaIsolationActive && game.CommandDeskAvailable && !game.CareerCheatsUsed &&
            game.CommandControlledCompanyId == null, "transfer cases require a fresh isolated career");
        Require(rivalId > 0 && game.TryGetCheatTarget(rivalId, out _) && game.CommandAllowsFinance(rivalId),
            "transfer cases require a finance-eligible rival");
        game.TryGetCheatTarget(rivalId, out var rival);
        Require(rival.CashCompany?.CashBook != null, "transfer cases require an audited rival");
        string toRival = FormattableString.Invariant($"/execute as #0 run money transfer #{rivalId}");
        string toPlayer = FormattableString.Invariant($"/execute as #{rivalId} run money transfer #0");

        Reject(game, rival, "/execute as #0 run money transfer #0 1", "action_transfer_target");
        Reject(game, rival, FormattableString.Invariant($"/execute as #{rivalId} run money transfer #{rivalId} 1"),
            "action_transfer_target");
        Reject(game, rival, FormattableString.Invariant($"/execute as #0 run money transfer {rivalId} 1"),
            "action_transfer_target");
        Reject(game, rival, "/execute as #0 run money transfer @s 1", "action_transfer_target");
        Reject(game, rival, toRival + " 0", "invalid_argument");
        Reject(game, rival, toRival + " -1", "invalid_argument");
        Reject(game, rival, toRival + " 1000000000000001", "invalid_argument");

        // The exact upper endpoint parses, then fails the business cash check in either direction.
        Reject(game, rival, Amount(toRival, Maximum), "action_cash");
        Reject(game, rival, Amount(toPlayer, Maximum), "action_cash");
        Transfer(game, rival, toRival, 1, playerPays: true);
        Transfer(game, rival, toPlayer, 1, playerPays: false);

        // Fund the isolated fixture using the normal cashbook before testing the upper endpoint.
        Require(game.ResMgr.PostExactCorporateCash(Maximum + 1_000_000_000L, "cash_adjustment",
            detail: "qa/transfer-upper-endpoint"), "could not fund the upper endpoint fixture");
        Transfer(game, rival, toRival, Maximum, playerPays: true);
        Reject(game, rival, Amount(toRival, Maximum), "action_cash");
        GD.Print("COMPANY_QA TRANSFER exact [1, 1000000000000000], original/rival both directions, rejected ledgers unchanged");
    }

    private static string Amount(string route, long amount) => route + " " + amount.ToString(CultureInfo.InvariantCulture);

    private static void Reject(GameManager game, AIStudio rival, string command, string code)
    {
        var before = Capture(game, rival);
        var result = StudioCommands.Execute(game, command);
        Require(!result.Success && result.ConfirmationToken == null && result.Code == code,
            $"{command} expected {code}, got {result.Code}: {string.Join(" | ", result.Lines)}");
        Require(Capture(game, rival) == before, $"{command} changed a wallet, cashbook, or command state");
    }

    private static void Transfer(GameManager game, AIStudio rival, string route, long amount, bool playerPays)
    {
        string command = Amount(route, amount);
        var before = Capture(game, rival);
        int rivalId = rival.CashCompany.Id;
        int sourceId = playerPays ? 0 : rivalId;
        int destinationId = playerPays ? rivalId : 0;
        int playerCount = game.ResMgr.Cashbook.Count;
        int rivalCount = rival.CashCompany.CashBook.Vouchers.Count;
        var result = StudioCommands.Execute(game, command);
        if (!before.CheatsUsed)
        {
            Require(result.Code == "confirmation_required" && !string.IsNullOrEmpty(result.ConfirmationToken),
                $"{command} did not ask for first-write confirmation ({result.Code})");
            Require(Capture(game, rival) == before, $"{command} preview modified either ledger");
            result = StudioCommands.Confirm(game, result.ConfirmationToken);
        }
        Require(result.Success, $"{command} failed ({result.Code}): {string.Join(" | ", result.Lines)}");
        var after = Capture(game, rival);
        long playerDelta = playerPays ? -amount : amount;
        Require(after.PlayerBalance.CompareTo(before.PlayerBalance.Plus(OpeningAmount.FromWhole(playerDelta))) == 0 &&
            after.RivalWallet.ChangeFrom(before.RivalWallet) == -playerDelta, $"{command} did not conserve exact cash");
        Require(after.CheatsUsed && after.ControlledId == before.ControlledId,
            $"{command} did not preserve control and mark the career");

        string posting = FormattableString.Invariant($"command/transfer/{sourceId}/{destinationId}");
        var entry = game.ResMgr.Cashbook.Last();
        var voucher = rival.CashCompany.CashBook.Vouchers.Last();
        Require(game.ResMgr.Cashbook.Count == playerCount + 1 && after.PlayerRevision == before.PlayerRevision + 1 &&
            entry.ExactPosting == playerDelta && entry.Category == "cash_adjustment" && entry.Detail == posting &&
            entry.ExactBalance == after.PlayerBalance.ToString(), $"{command} did not write the expected player cashbook entry");
        Require(rival.CashCompany.CashBook.Vouchers.Count == rivalCount + 1 && voucher.ExactAmount == -playerDelta &&
            voucher.Kind == (playerPays ? StudioCashKind.Grant : StudioCashKind.Investment) && voucher.Source == posting,
            $"{command} did not write the expected rival voucher");
    }

    private static CashState Capture(GameManager game, AIStudio rival)
    {
        var player = game.ResMgr;
        var book = rival.CashCompany.CashBook;
        Require(book.ExpectedWallet == rival.Wallet && book.ReplayWallet() == rival.Wallet,
            "rival cashbook replay disagrees with the actual wallet");
        return new(player.CommandExactBalance(), player.Money, player.CashbookRevision, JsonSerializer.Serialize(player.Cashbook),
            JsonSerializer.Serialize(player.AnnualCashHistory()), rival.Wallet, JsonSerializer.Serialize(book),
            JsonSerializer.Serialize(rival.FinanceBook), game.CareerCheatsUsed, game.CommandControlledCompanyId);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif
