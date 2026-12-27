using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal static partial class StudioCommands
{
    private const long CommandCashMaximum = 1_000_000_000_000_000L;

    static partial void RegisterActions(Registry registry)
    {
        var amount = Param.Integer("amount", 1, CommandCashMaximum);
        registry.Add("money", "", ReadCompanyMoney, canExecuteAs: true, description: "Read a company’s cash balance.");
        registry.Add("money add", "<amount>", c => ChangeCompanyMoney(c, 1), [amount],
            canExecuteAs: true, mutates: true, validate: c => ChangeCompanyMoney(c, 1, true), description: "Add cash to the company wallet.");
        registry.Add("money remove", "<amount>", c => ChangeCompanyMoney(c, -1), [amount],
            canExecuteAs: true, mutates: true, validate: c => ChangeCompanyMoney(c, -1, true), description: "Remove cash from the company wallet.");
        registry.Add("money transfer", "<#id> <amount>", c => TransferCompanyMoney(c),
            [Param.Text("company", TransferCompanyCompletions), amount], canExecuteAs: true, mutates: true,
            validate: c => TransferCompanyMoney(c, true), affectedTargets: c =>
                [CommandActionTarget(c), ReadTransferDestination(c.Arg(0))], description: "Transfer available operating cash to another company ID.");
        registry.Add("employees", "", ReadCompanyEmployees, canExecuteAs: true, description: "Read staff totals and named employee records.");
        registry.Add("strategy", "<balanced|aggressive|copycat|nichehunter>", c => ChangeCompanyStrategy(c),
            [Param.Choice("strategy", "balanced", "aggressive", "copycat", "nichehunter")],
            canExecuteAs: true, mutates: true, validate: c => ChangeCompanyStrategy(c, true), description: "Set the rival studio’s game strategy.");
        registry.Add("channel game", "<region> <on|off>", c => ChangeCompanyChannel(c),
            [Param.Text("region", c => c.Game?.CommandGameRegions()), Param.Choice("mode", "on", "off")],
            canExecuteAs: true, mutates: true, validate: c => ChangeCompanyChannel(c, true), description: "Open or close paid game distribution in a foreign region.");
    }

    private static int CommandActionTarget(CommandContext context) => context.TargetId ?? context.Game?.CommandControlledCompanyId ?? 0;
    private static string ActionText(string suffix, string fallback, params object[] args)
    {
        string key = "cheat.action." + suffix;
        return Loc.HasKey(key) ? Loc.TrF(key, args) : string.Format(CultureInfo.CurrentCulture, fallback, args);
    }

    private static CommandResult ActionUnavailable(int offset = -1) =>
        Error("action_unavailable", "This operation is unavailable for that company.", offset);
    private static CommandResult ActionNoChange() =>
        Error("action_no_change", "The company already uses that setting.");
    private static CommandResult ActionCashUnavailable(int offset) =>
        Error("action_cash", "The company cannot make this payment from available funds.", offset);

    private static CommandResult ReadCompanyMoney(CommandContext context)
    {
        int id = CommandActionTarget(context);
        if (context.Game == null || !context.Game.TryReadCommandWallet(id, out var wallet)) return ActionUnavailable();
        return CommandResult.Ok(ActionText("balance", "#{0} {1} · Cash: {2}", id, wallet.Name, wallet.ExactBalance()));
    }

    private static CommandResult ChangeCompanyMoney(CommandContext context, int sign, bool validate = false)
    {
        var game = context.Game;
        int id = CommandActionTarget(context);
        if (game == null || !game.TryReadCommandWallet(id, out var wallet) || !game.CommandAllowsFinance(id)) return ActionUnavailable();
        long delta = sign * context.Value<long>(0);
        if (!wallet.TryProject(delta, out var expected)) return ActionCashUnavailable(context.ArgOffset(0));
        if (validate) return CommandResult.Ok();
        if (!game.CommitCommandCash(wallet, delta, expected)) return ActionCashUnavailable(context.ArgOffset(0));
        return CommandResult.Ok(ActionText("balance", "#{0} {1} · Cash: {2}", id, wallet.Name, wallet.ExactBalance()));
    }

    private static IEnumerable<string> TransferCompanyCompletions(CommandContext context) => context.Game?.CheatCompanyRows()
        .Where(c => c.Id != CommandActionTarget(context)).Select(c => "#" + c.Id.ToString(CultureInfo.InvariantCulture))
        ?? Enumerable.Empty<string>();

    private static int ReadTransferDestination(string text) => text is { Length: > 1 } && text[0] == '#' &&
        int.TryParse(text.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? id : -1;

    private static CommandResult TransferCompanyMoney(CommandContext context, bool validate = false)
    {
        var game = context.Game;
        int sourceId = CommandActionTarget(context), destinationId = ReadTransferDestination(context.Arg(0));
        if (destinationId < 0 || destinationId == sourceId)
            return Error("action_transfer_target", "Enter a different destination company as #ID.", context.ArgOffset(0));
        if (game == null || !game.TryReadCommandWallet(sourceId, out var source) || !game.CommandAllowsFinance(sourceId))
            return ActionUnavailable();
        if (!game.TryReadCommandWallet(destinationId, out var destination) || !game.CommandAllowsFinance(destinationId))
            return ActionUnavailable(context.ArgOffset(0));
        long amount = context.Value<long>(1);
        if (!game.CommandCanTransfer(source, amount) || !source.TryProject(-amount, out var afterDebit) ||
            !destination.TryProject(amount, out var afterCredit)) return ActionCashUnavailable(context.ArgOffset(1));
        var result = CommandResult.Ok(ActionText("transfer", "#{0} {1} → #{2} {3} · {4:N0}",
            sourceId, source.Name, destinationId, destination.Name, amount));
        if (validate) return result;
        return game.CommitCommandCash(source, -amount, afterDebit, destination, afterCredit)
            ? result : ActionCashUnavailable(context.ArgOffset(1));
    }

    private static CommandResult ReadCompanyEmployees(CommandContext context)
    {
        int id = CommandActionTarget(context);
        if (context.Game == null || !context.Game.TryGetCheatTarget(id, out var studio)) return ActionUnavailable();
        var (name, staff, people) = context.Game.ReadCommandCompanyEmployees(studio);
        return CommandResult.Ok(new[] { ActionText("employees", "#{0} {1} · Employees: {2:N0} · Named records: {3:N0}",
                id, name, staff, people.Length) }
            .Concat(people.Select(person => $"{person.Id} · {person.Name}")).ToArray());
    }

    private static CommandResult ChangeCompanyStrategy(CommandContext context, bool validate = false)
    {
        var game = context.Game;
        int id = CommandActionTarget(context);
        if (game == null || !game.CanCommandControl(id) || !game.TryGetCheatTarget(id, out var studio)) return ActionUnavailable();
        var strategy = Enum.Parse<AIStrategy>(context.Arg(0), ignoreCase: true);
        if (game.CommandStrategyAlreadySet(id, studio, strategy)) return ActionNoChange();
        if (validate) return CommandResult.Ok();
        if (!game.TryCommandStudioStrategy(id, strategy)) return ActionUnavailable();
        string strategyToken = context.Arg(0).ToLowerInvariant();
        string strategyName = Text("world_dir.type." + strategyToken, strategyToken);
        return CommandResult.Ok(ActionText("strategy", "#{0} {1} · Strategy: {2}", id, studio.Name, strategyName));
    }

    private static CommandResult ChangeCompanyChannel(CommandContext context, bool validate = false)
    {
        var game = context.Game;
        int id = CommandActionTarget(context);
        if (game == null || !game.TryGetCheatTarget(id, out var studio) || !game.CommandAllowsFinance(id)) return ActionUnavailable();
        string region = context.Arg(0).ToUpperInvariant();
        if (!game.CommandGameRegions().Contains(region, StringComparer.Ordinal))
            return Error("action_region", "Enter a valid economic region ID.", context.ArgOffset(0));
        bool enable = string.Equals(context.Arg(1), "on", StringComparison.OrdinalIgnoreCase);
        var quote = game.ReadCommandGameChannel(studio, region, enable);
        if (quote == null) return ActionUnavailable();
        if (quote.Enabled == enable) return ActionNoChange();
        if (quote.BlockReason != null) return CommandResult.Fail("action_channel_blocked", quote.BlockReason);
        if (validate) return CommandResult.Ok();
        if (!game.ApplyCommandGameChannel(studio, quote)) return ActionUnavailable();
        return CommandResult.Ok(ActionText(enable ? "channel_on" : "channel_off",
            enable ? "#{0} · Game distribution in {1} enabled. Paid now: {2:N0}." : "#{0} · Game distribution in {1} disabled.",
            id, region, quote.DueNow));
    }
}

public partial class GameManager
{
#if DEBUG
    internal static Func<int, bool> CommandQaRejectCashPosting;
#endif

    internal sealed record CommandWallet(int Id, string Name, ResourceManager Player, AIStudio Studio)
    {
        internal string ExactBalance() => Studio == null ? Player.CommandExactBalance().ToString() : ReadStudioBalance(Studio.Wallet).ToString();

        private static OpeningAmount ReadStudioBalance(StudioWallet wallet)
        {
            double balance = (double)wallet.Balance;
            var baseAmount = Math.Abs(balance) < (double)decimal.MaxValue / 2
                ? CommandDecimal((decimal)balance) : OpeningAmount.FromDouble(balance);
            return baseAmount.Plus(CommandDecimal(wallet.Remainder));
        }

        private static OpeningAmount CommandDecimal(decimal value)
        {
            if (!OpeningAmount.TryRead(value.ToString(CultureInfo.InvariantCulture), out var amount, signed: true))
                throw new InvalidOperationException("Invalid studio cash remainder.");
            return amount;
        }

        internal bool TryProject(long change, out OpeningAmount projected)
        {
            projected = default;
            if (Studio == null)
            {
                if (!float.IsFinite(Player.Money)) return false;
                var balance = Player.CommandExactBalance();
                if (change < 0 && balance.CompareTo(OpeningAmount.FromWhole(-change)) < 0) return false;
                projected = balance.Plus(OpeningAmount.FromWhole(change));
                return true;
            }

            var wallet = Studio.Wallet;
            if (!float.IsFinite(wallet.Balance) || Math.Abs((double)wallet.Balance) >= (double)decimal.MaxValue / 2 ||
                (change < 0 && wallet.Available < -(decimal)change) ||
                (Studio.Audited && (Studio.CashManager == null || Studio.CashCompany.CashBook.ExpectedWallet != wallet))) return false;
            var next = wallet.Post(change, StudioCashRounding.Nearest, change);
            if (next.ChangeFrom(wallet) != change) return false;
            projected = ReadStudioBalance(next);
            return true;
        }

        internal bool Post(long change, string detail, bool secondTransferLeg = false)
        {
#if DEBUG
            if (secondTransferLeg && SteamManager.QaIsolationActive && CommandQaRejectCashPosting?.Invoke(Id) == true)
                return false;
#endif
            return Studio == null ? Player.PostCommandCash(change, detail) : PostStudio(change, detail);
        }

        private bool PostStudio(long change, string detail)
        {
            // Grants can recur and leave the original subscribed-capital voucher intact.
            Studio.PostCash(change, change > 0 ? StudioCashKind.Grant : StudioCashKind.Investment, detail, exact: change);
            return true;
        }
    }

    internal bool TryReadCommandWallet(int id, out CommandWallet wallet)
    {
        wallet = null;
        if (_res == null || !TryGetCheatTarget(id, out var studio)) return false;
        wallet = new(id, studio?.Name ?? Founder.CompanyName, _res, studio);
        return true;
    }

    internal bool CommandAllowsFinance(int id) => !HasIndustryCampaign ||
        (!GetCompanyFinance(id).Frozen && !CourtFrozen(id) && (id == 0 || PopulationById(id)?.InRestructuring != true));

    internal bool CommandCanTransfer(CommandWallet source, long amount)
    {
        if (source.Studio is not { } studio) return ExecutiveCashSnapshot(1).Balance(1) >= amount;
        return RivalResearchAvailableCash(studio) >= amount && CompetitorInvestmentCash(studio) >= amount;
    }

    internal bool CommitCommandCash(CommandWallet source, long change, OpeningAmount afterDebit,
        CommandWallet destination = null, OpeningAmount afterCredit = default)
    {
        // Roll back cashbooks, periods and player operating side effects together, including a rejected second leg.
        var undo = IndustryKernelMonthUndo.Begin(this);
        bool committed = false;
        try
        {
            string detail = destination == null ? FormattableString.Invariant($"command/adjust/{source.Id}") :
                FormattableString.Invariant($"command/transfer/{source.Id}/{destination.Id}");
            if (destination == null)
                committed = source.Post(change, detail) && source.ExactBalance() == afterDebit.ToString();
            else
                // Post the rival leg first when the player is the source. The player debit can enqueue rescue UI.
                committed = source.Studio == null
                    ? destination.Post(-change, detail) && destination.ExactBalance() == afterCredit.ToString() &&
                        source.Post(change, detail, secondTransferLeg: true) && source.ExactBalance() == afterDebit.ToString()
                    : source.Post(change, detail) && source.ExactBalance() == afterDebit.ToString() &&
                        destination.Post(-change, detail, secondTransferLeg: true) && destination.ExactBalance() == afterCredit.ToString();
            if (committed) MarkHUDDirty();
            return committed;
        }
        finally
        {
            try { if (!committed) undo.Restore(); }
            finally { undo.Release(); }
        }
    }

    internal (string Name, int Staff, (long Id, string Name)[] People) ReadCommandCompanyEmployees(AIStudio studio) => studio == null
        ? (Founder.CompanyName, _empMgr.Employees.Count, _empMgr.Employees.OrderBy(person => person.Id)
            .Select(person => ((long)person.Id, person.Name)).ToArray())
        : (studio.Name, studio.EmployeeCount, (_recruitment?.Roster(studio.Name) ?? Array.Empty<TalentApplicant>())
            .OrderBy(person => person.Id).Select(person => (person.Id, person.Name)).ToArray());

    internal bool CommandStrategyAlreadySet(int id, AIStudio studio, AIStrategy strategy) => studio.Strategy == strategy &&
        !PendingIndustryStudioActions.Any(action => action.CompanyId == id && action.Company == studio.Name && action.Strategy != strategy);

    internal IEnumerable<string> CommandGameRegions() => OpeningRegionalRules.Regions.Select(r => r.Id).Where(MarketChannelState.ValidRegion);

    internal FixF02ChannelQuote ReadCommandGameChannel(AIStudio studio, string region, bool enabled) =>
        !HasIndustryCampaign || region == F02ChannelHome(F02Owner(studio)) ? null :
        F02ChannelQuote(F02Owner(studio), region, enabled, studio);

    internal bool ApplyCommandGameChannel(AIStudio studio, FixF02ChannelQuote quote)
    {
        if (!F02SetChannel(quote, F02Owner(studio), studio)) return false;
        MarkHUDDirty();
        return true;
    }
}

public partial class ResourceManager
{
    internal OpeningAmount CommandExactBalance() => _wallet ?? OpeningAmount.FromFloat(Money);

    internal bool PostCommandCash(long change, string source)
    {
        if (change == 0 || (change < 0 && AvailableForBank(-(decimal)change) < -(decimal)change)) return false;
        if (!_wallet.HasValue) RestoreOpeningWallet(OpeningAmount.FromFloat(Money));
        // Book the exact external adjustment without treating it as operating revenue or expense.
        RecordCashChange(Money + change, "cash_adjustment", detail: source, posting: change, operatingShare: 0, exactPosting: change);
        return true;
    }
}
