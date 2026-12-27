#if DEBUG
using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Result = StudioCommands.CommandResult;

internal static class CommandPermissionCases
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly string[][] DebugWrites =
    [
        ["test"], ["modkit", "set", "employee", "0", "Fatigue", "44"],
        ["modkit", "setcell", "qa_missing_table", "0", "0", "1"]
    ];

    internal static async Task Run(GameManager game)
    {
        Require(SteamManager.QaIsolationActive && !SteamManager.Initialized && !game.CareerCheatsUsed,
            "permission suite requires an isolated fresh career");
        Require(!GlobalSettings.MultiplayerCareerSaves && !game.IsIronmanCareer && game.CommandControlledCompanyId == null,
            "unexpected opening permission fixture");
        int rival = game.CheatCompanyRows().First(row => row.Id > 0 && game.CanCommandControl(row.Id)).Id;
        var console = game.GetTree().Root.GetNode<ModConsole>("ConsoleRuntime");
        float before = ModAPI.GetMoney();
        var employee = game.GetNode<EmployeeManager>("EmployeeManager").Employees.First();
        float fatigue = employee.Fatigue;
        TestProtectedCareers(game, console, rival);
        foreach (string[] command in DebugWrites)
        {
            Reply(Dispatch(console, true, command), "local_only");
            Reply(Dispatch(console, false, command), "development_requires_cheated_career");
        }
        Require(Dispatch(console, true, "money").ok && Dispatch(console, false, "modkit", "tables").ok,
            "inspection did not remain available");
        Require(ModAPI.GetMoney() == before && employee.Fatigue == fatigue && !game.CareerCheatsUsed,
            "protected routes changed the active career");
        GD.Print("COMPANY_QA PERMISSION_PROTECTED ironman=blocked multiplayer=blocked host=blocked guest=blocked debug_clean=blocked external=blocked");

        var ownBalance = StudioCommands.Execute(game, "/money");
        Require(ownBalance.Success, "baseline own cash query failed");
        foreach (int depth in new[] { 2, 4 })
        {
            var nested = StudioCommands.Execute(game, Chain(rival, depth, "money"));
            Require(nested.Success && nested.Lines.SequenceEqual(ownBalance.Lines) && game.CommandControlledCompanyId == null,
                $"depth {depth} failed to resolve the final company without taking control");
        }
        Failure(StudioCommands.Execute(game, Chain(rival, 5, "money add 1")), "execute_depth");
        Require(ModAPI.GetMoney() == before && !game.CareerCheatsUsed, "over-depth execution changed the career");
        GD.Print("COMPANY_QA PERMISSION_NESTING depth2=pass depth4=pass depth5=execute_depth");

        const int confirmedAmount = 10;
        await TestNaturalExpiry(game, Chain(rival, 4, $"money add {confirmedAmount}"), confirmedAmount);
        Require(ModAPI.GetMoney() == before + 10 && game.CareerCheatsUsed && game.CommandAchievementsBlocked,
            "fresh confirmation did not apply exactly one write and mark the career");

        Require(game.TryCommandControl(rival, out _), "failed to acquire test control lease");
        try
        {
            foreach (string[] command in DebugWrites) Reply(Dispatch(console, false, command), "legacy_control_active");
            Require(employee.Fatigue == fatigue, "legacy debug command edited the original company under rival control");
        }
        finally { Require(game.TryReturnCommandControl(), "failed to restore original context"); }
        var changed = Dispatch(console, false, DebugWrites[1]);
        Require(changed.ok && employee.Fatigue == 44 && game.CommandAchievementsBlocked,
            $"debug Mod SDK fixture write did not succeed in the marked career: {changed.code}");
        float testCash = ModAPI.GetMoney();
        var debugTest = Dispatch(console, false, DebugWrites[0]);
        Require(debugTest.ok && ModAPI.GetMoney() == testCash + 35_000 && game.CommandAchievementsBlocked,
            $"isolated debug test did not execute its existing cash fixture: {debugTest.code}");
        GD.Print("COMPANY_QA PERMISSION_DEBUG marked_set=pass marked_test=pass controlled=blocked");
    }

    private static void TestProtectedCareers(GameManager game, ModConsole console, int rival)
    {
        var ironman = typeof(GameManager).GetProperty(nameof(GameManager.IsIronmanCareer), Instance);
        Require(ironman != null, "missing Ironman policy fixture");
        ironman.SetValue(game, true);
        try { TestBlocked("policy_ironman"); }
        finally { ironman.SetValue(game, false); }

        GlobalSettings.MultiplayerCareerSaves = true;
        try
        {
            TestBlocked("policy_multiplayer");
            Require(!StudioCommands.Execute(game, $"/execute as #{rival} run money").Success,
                "multiplayer read exposed a rival wallet");
        }
        finally { GlobalSettings.MultiplayerCareerSaves = false; }

        // Only set local in-memory match state. No transport, host/join call or external service is used.
        var multiplayer = StudioMultiplayer.Instance;
        var state = typeof(StudioMultiplayer).GetProperty(nameof(StudioMultiplayer.State), Instance);
        var hosting = typeof(StudioMultiplayer).GetField("_hosting", Instance);
        Require(multiplayer != null && !multiplayer.InRoom && multiplayer.State == null && state != null && hosting != null,
            "expected inactive local multiplayer autoload");
        bool previousHosting = multiplayer.IsHost;
        state.SetValue(multiplayer, new StudioMatchState { Phase = StudioMatchPhase.Office });
        try
        {
            hosting.SetValue(multiplayer, true);
            TestBlocked("policy_multiplayer");
            hosting.SetValue(multiplayer, false);
            TestBlocked("policy_multiplayer");
        }
        finally
        {
            state.SetValue(multiplayer, null);
            hosting.SetValue(multiplayer, previousHosting);
        }

        void TestBlocked(string code)
        {
            Failure(StudioCommands.Execute(game, "/money add 10"), code);
            Failure(StudioCommands.Execute(game, "/legacy money set 600000"), code);
            foreach (string[] command in DebugWrites) Reply(Dispatch(console, false, command), code);
            Require(StudioCommands.Execute(game, "/money").Success && !game.CareerCheatsUsed,
                $"{code} blocked ordinary own-company query or marked the save");
        }
    }

    private sealed record CashSnapshot(string ExactBalance, float Cash, int Count, int Revision, string Book);

    private static CashSnapshot ReadCash(GameManager game) => new(game.ResMgr.CommandExactBalance().ToString(),
        game.ResMgr.Money, game.ResMgr.Cashbook.Count, game.ResMgr.CashbookRevision,
        JsonSerializer.Serialize(game.ResMgr.Cashbook));

    private static async Task TestNaturalExpiry(GameManager game, string command, int amount)
    {
        var exact = game.ResMgr.CommandExactBalance();
        var before = ReadCash(game);
        int month = game.GameMonth, load = game.CommandLoadGeneration, control = game.CommandControlGeneration;
        var pending = StudioCommands.Execute(game, command);
        Failure(pending, "confirmation_required", expectToken: true);
        long started = System.Environment.TickCount64;
        GD.Print("COMPANY_QA PERMISSION_TIMEOUT_WAIT target_ms=121000");
        try
        {
            // Pass real elapsed time to the production monotonic clock, without editing the token.
            long elapsed;
            while ((elapsed = System.Environment.TickCount64 - started) < 121_000)
                await Task.Delay(121_000 - (int)elapsed);
            Require(month == game.GameMonth && load == game.CommandLoadGeneration && control == game.CommandControlGeneration &&
                game.CommandControlledCompanyId == null && !game.CareerCheatsUsed, "another event invalidated the expiry fixture");
            Failure(StudioCommands.Confirm(game, pending.ConfirmationToken), "confirmation_stale");
            Require(ReadCash(game) == before && !game.CareerCheatsUsed, "expired confirmation changed cash or its ledger");
            var fresh = StudioCommands.Execute(game, command);
            Failure(fresh, "confirmation_required", expectToken: true);
            Require(StudioCommands.Confirm(game, fresh.ConfirmationToken).Success, "fresh confirmation after timeout failed");
            var after = ReadCash(game);
            var entry = game.ResMgr.Cashbook.Last();
            Require(after.Count == before.Count + 1 && after.Revision == before.Revision + 1 &&
                after.ExactBalance == exact.Plus(OpeningAmount.FromWhole(amount)).ToString() &&
                entry.ExactBalance == after.ExactBalance && entry.ExactPosting == amount && game.CareerCheatsUsed,
                "fresh confirmation did not commit one exact cashbook entry");
            Failure(StudioCommands.Confirm(game, fresh.ConfirmationToken), "confirmation_stale");
            Require(ReadCash(game) == after, "replayed confirmation changed cash or its ledger");
            GD.Print($"COMPANY_QA PERMISSION_TIMEOUT elapsed_ms={elapsed} expired=confirmation_stale ledger_expired=unchanged entries_added=1 exact_posting={entry.ExactPosting} replay=confirmation_stale");
        }
        finally { StudioCommands.CancelConfirmation(game, pending.ConfirmationToken); }
    }

    private static string Chain(int rival, int depth, string leaf) => "/" + string.Concat(Enumerable.Range(0, depth)
        .Select(index => $"execute as #{(index == depth - 1 ? 0 : rival)} run ")) + leaf;

    private static ConsoleReply Dispatch(ModConsole console, bool external, params string[] args) =>
        (ConsoleReply)typeof(ModConsole).GetMethod("Dispatch", Instance).Invoke(console, [args, external]);

    private static void Reply(ConsoleReply reply, string code) =>
        Require(!reply.ok && reply.code == code, $"expected console {code}, got {reply.code}: {string.Join(" | ", reply.output)}");

    private static void Failure(Result reply, string code, bool expectToken = false) =>
        Require(!reply.Success && reply.Code == code && (reply.ConfirmationToken != null) == expectToken,
            $"expected command {code}, got {reply.Code}: {string.Join(" | ", reply.Lines)}");

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
#endif
