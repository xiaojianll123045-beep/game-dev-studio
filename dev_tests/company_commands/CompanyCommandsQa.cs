#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Result = StudioCommands.CommandResult;

public partial class CompanyCommandsQa : Node
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const string CleanSlot = "user://company-commands-qa-clean.json";
    private const string ChangedSlot = "user://company-commands-qa-changed.json";
    private GameManager _game;
    private bool _graphical;

    public override async void _Ready()
    {
        int exit = 1;
        try
        {
            AssertIsolation();
            string[] args = OS.GetCmdlineUserArgs();
            Require(args.Length == 1 && args[0] is "world" or "reopen" or "ui" or "legacy" or "project" or "load-fault" or "incorporation" or "handback" or "release" or "natural-ai" or "desk-ui" or "transfer" or "permission", "select exactly one QA mode");
            _graphical = args[0] is "ui" or "desk-ui";
            Require(_graphical == (DisplayServer.GetName() != "headless"), "wrong display driver for suite");
            Print("START", new { mode = args[0], mvid = typeof(GameManager).Module.ModuleVersionId, display = DisplayServer.GetName() });
            await OpenCareer(args[0] == "reopen" ? ChangedSlot : null);
            if (args[0] == "world") await RunWorld();
            if (args[0] == "reopen") RunReopen();
            if (args[0] == "ui") await RunUi();
            if (args[0] == "legacy") RunLegacy();
            if (args[0] == "project") { RunRegionalProject(); RunLiveProject(); }
            if (args[0] == "load-fault") RunLoadFault();
            if (args[0] == "incorporation") RunIncorporation();
            if (args[0] == "handback") RunHandback();
            if (args[0] == "release") CommandReleaseCases.Run(_game);
            if (args[0] == "natural-ai") RunNaturalAi();
            if (args[0] == "desk-ui") await RunDeskUi();
            if (args[0] == "permission") await CommandPermissionCases.Run(_game);
            if (args[0] == "transfer") CommandTransferCases.Run(_game, _game.CheatCompanyRows().First(row => row.Id > 0 && _game.CommandAllowsFinance(row.Id) && Studio(row.Id).Audited && Studio(row.Id).Money > 100000).Id);
            GD.Print($"COMPANY_QA PASS {args[0]}");
            exit = 0;
        }
        catch (Exception ex) { GD.PrintErr($"COMPANY_QA FAIL {ex}"); }
        GetTree().Quit(exit);
    }

    private static void AssertIsolation()
    {
        string profile = OS.GetEnvironment("APPDATA");
        Require(Path.IsPathFullyQualified(profile) && SteamManager.QaIsolationActive && !SteamManager.Initialized,
            "isolated profile and Steam QA guard required");
        string relative = Path.GetRelativePath(profile, OS.GetUserDataDir());
        Require(!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal),
            "user:// escaped the QA profile");
    }

    private async Task OpenCareer(string slot)
    {
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = Array.IndexOf(Loc.LangNames, "en");
        GlobalSettings.FirstLaunchEaNoticeSeen = true;
        GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
        GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        Loc.Init();
        if (slot != null) Require(SaveFileIO.Inspect(slot, out _, out bool draft) && !draft, "missing or invalid QA checkpoint");
        GlobalSettings.NewGame = slot == null;
        GlobalSettings.LoadGame = slot != null;
        GlobalSettings.SaveSlot = 1;
        GlobalSettings.CustomSavePath = slot ?? "";
        StudioSaveLibrary.ActivePath = slot;
        _game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        if (!_graphical) _game.EnableIndustryHeadless();
        if (slot == null) _game.SetIndustryReplaySeed(701);
        _game.Founder.HasCreated = slot == null;
        _game.Paused = true;
        await Frame();
        GetTree().Root.AddChild(_game);
        GetTree().CurrentScene = _game;
        for (int i = 0; i < 300 && (_game.Engines.Count == 0 || _game.UiLayer?.FindChild("ToggleTime", true, false) == null); i++) await Frame();
        Require(_game.Engines.Count > 0 && _game.HasIndustryCampaign && _game.Kernel.Month == _game.GameMonth && _game.ReplayStreams?.Seed == 701,
            "career opening or replay seed mismatch");
        if (!_graphical) _game.SetProcess(false);
        _game.Paused = true;
    }

    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    private static void Require(bool assertion, string message)
    {
        if (!assertion) throw new InvalidOperationException(message);
    }

    private static void Print(string step, object data) => GD.Print($"COMPANY_QA {step} {JsonSerializer.Serialize(data)}");

    private object GameCall(string name, Type[] types, params object[] arguments)
    {
        var method = typeof(GameManager).GetMethod(name, Instance, null, types, null);
        Require(method != null, $"missing production method {name}");
        return method.Invoke(_game, arguments);
    }

    private string SaveJson() => (string)GameCall("SerializeSaveJson", [typeof(bool)], false);
    private static string Digest(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private string WorldDigest() => Digest(SaveJson());

    private void Save(string slot)
    {
        Require((bool)GameCall("SaveGame", [typeof(string)], slot), $"failed to save {slot}");
        Require(SaveFileIO.Inspect(slot, out _, out bool draft) && !draft, $"invalid checkpoint {slot}");
    }

    private void Load(string slot)
    {
        Require((bool)GameCall("LoadGame", [typeof(string), typeof(bool)], slot, false), $"failed to load {slot}");
        _game.Paused = true;
    }

    private bool Eligible()
    {
        var method = typeof(AchievementV231Progress).GetMethod("Eligible", BindingFlags.Static | BindingFlags.NonPublic);
        Require(method != null, "missing V2.3.1 qualification predicate");
        return (bool)method.Invoke(null, [_game]);
    }

    private Result Execute(string command) => StudioCommands.Execute(_game, command);

    private Result Success(string command)
    {
        var result = Execute(command);
        Require(result.Success, $"{command}: [{result.Code}] {string.Join(" | ", result.Lines)}");
        return result;
    }

    private string Token(string command)
    {
        var result = Execute(command);
        Require(result.Code == "confirmation_required" && !string.IsNullOrEmpty(result.ConfirmationToken), $"missing confirmation for {command}: {result.Code}");
        return result.ConfirmationToken;
    }

    private void Rejected(string command)
    {
        string before = WorldDigest();
        var result = Execute(command);
        Require(!result.Success && result.Code != "confirmation_required" && WorldDigest() == before, $"rejection mutated career: {command}, {result.Code}");
    }

    private void TokenRejected(string token)
    {
        string before = WorldDigest();
        var result = StudioCommands.Confirm(_game, token);
        Require(!result.Success && WorldDigest() == before, $"stale token changed the career: {result.Code}");
    }

    private sealed record CompanySample(int Id, double? Cash, int? Staff, string Ledger, string Operations);

    private CompanySample Capture(int id)
    {
        var view = _game.ReadCompanyOperations(id);
        Require(view != null && view.Id == id, $"no operations record for #{id}");
        var rival = id == 0 ? null : _game.GetNode<CompetitorAI>("CompetitorAI").Studios.SingleOrDefault(s => s.CashCompany?.Id == id);
        string ledger = id == 0 ? JsonSerializer.Serialize(_game.ResMgr.Cashbook, new JsonSerializerOptions { IncludeFields = true }) :
            JsonSerializer.Serialize(rival?.CashCompany?.CashBook);
        if (rival?.CashCompany?.CashBook is { } book) Require(rival.Money == book.Replay(), $"cash replay differs for #{id}");
        return new(id, view.Cash, view.Staff, Digest(ledger), Digest(JsonSerializer.Serialize(view)));
    }

    private async Task RunWorld()
    {
        Require(_game.GameMonth == 0 && Eligible(), "fresh career qualification precondition");
        string pure = WorldDigest();
        Print("HELP", Success("/help").Lines);
        Rejected("/company \"unterminated");
        Rejected("/" + new string('x', 2048));
        Rejected("/help " + string.Join(" ", Enumerable.Repeat("x", 65)));
        var completion = StudioCommands.Complete(_game, "/hel tail", 4);
        Require(completion.Matches.Any(x => x.Contains("help", StringComparison.Ordinal)) && completion.Start >= 0 &&
            completion.Start + completion.Length <= 4, "help completion failed to preserve command suffix");
        Require(Eligible() && WorldDigest() == pure, "query, syntax failure or completion changed the career");
        Save(CleanSlot);
        await RunCompanySequence();
    }

    private AIStudio Studio(int id) => _game.GetNode<CompetitorAI>("CompetitorAI").Studios.Single(s => s.CashCompany?.Id == id);

    private void RunCashConfirmationCases(int source, int destination)
    {
        string transfer = $"/execute as #{source} run money transfer #{destination} 1";
        string token = Token(transfer);
        Studio(destination).IsAcquired = true;
        try { TokenRejected(token); }
        finally { Studio(destination).IsAcquired = false; }
        token = Token(transfer);
        var studio = Studio(source);
        studio.PostCash(-(double)studio.Wallet.Available, StudioCashKind.Investment, "qa/external-payment", exact: -studio.Wallet.Available);
        var low = Capture(source); var receiver = Capture(destination);
        TokenRejected(token);
        Require(Capture(source) == low && Capture(destination) == receiver && Eligible(), "insufficient payer retry changed either book");
        Load(CleanSlot);
        string atLimit = Token($"/execute as #{destination} run money add 1000000000000000");
        StudioCommands.CancelConfirmation(_game, atLimit);
        Rejected($"/execute as #{destination} run money add 1000000000000001");
        Require(Eligible(), "cash boundaries changed eligibility");
        foreach (bool throws in new[] { false, true })
        {
            var payerBefore = Capture(source);
            var receiverBefore = Capture(destination);
            var payerWallet = Studio(source).Wallet;
            string before = WorldDigest();
            token = Token(transfer);
            int calls = 0;
            bool debitObserved = false;
            GameManager.CommandQaRejectCashPosting = id => {
                calls++;
                var payer = Studio(source);
                var debit = payer.CashCompany.CashBook.Vouchers.Last();
                debitObserved = id == destination && debit.ExactAmount == -1 && payer.Wallet.ChangeFrom(payerWallet) == -1m &&
                    Capture(destination) == receiverBefore && _game.CommandAchievementsBlocked;
                if (throws) throw new ArithmeticException("QA second transfer leg exception");
                return true;
            };
            Result result;
            try { result = StudioCommands.Confirm(_game, token); }
            finally { GameManager.CommandQaRejectCashPosting = null; }
            Require(calls == 1 && debitObserved && !result.Success && result.Code == (throws ? "command_failed" : "action_cash") &&
                Capture(source) == payerBefore && Capture(destination) == receiverBefore &&
                WorldDigest() == before && Eligible(), "second leg failure did not roll back career");
            Print("ROLLBACK", new { source, destination, throws, result.Code, debitObserved });
        }
    }

    private void ControlIs(int? expected)
    {
        Require(_game.CommandControlledCompanyId == expected, $"expected control #{expected}, got #{_game.CommandControlledCompanyId}");
        var explicitCompany = Success($"/company info #{expected ?? 0}");
        Require(Success("/company info").Lines.SequenceEqual(explicitCompany.Lines), "default company differs from active context");
        Require(Success("/company info @p").Lines.SequenceEqual(Success("/company info #0").Lines), "@p must remain original");
    }

    private async Task RunCompanySequence()
    {
        var rivals = _game.GetNode<CompetitorAI>("CompetitorAI").Studios.Where(s => s.CashCompany?.Id is > 0 &&
            _game.CanCommandControl(s.CashCompany.Id) && s.EmployeeCount > 0 && s.Money > 100000)
            .OrderBy(s => s.CashCompany.Id).Take(2).ToArray();
        Require(rivals.Length == 2, "seed did not open two controllable audited companies");
        int b = rivals[0].CashCompany.Id, c = rivals[1].CashCompany.Id;
        var a0 = Capture(0); var b0 = Capture(b); var c0 = Capture(c);
        Print("OPEN", new { a = a0, b = b0, c = c0 });
        ControlIs(null);
        Success("/company list @a[type=original] 1 1");
        Success("/company list @a[type=rival,status=active] 1 2");
        Success("/company list @a[name=\"QA, absent \"\"quoted\"\"\"]");
        Rejected("/company list @a[type=rival,type=original]");
        Rejected("/company list @a[unrecognized=value]");
        Rejected("/company info @a[type=original]");
        Rejected("/execute as @a[type=original] run money add 1");
        string originalName = _game.Founder.CompanyName;
        _game.Founder.CompanyName = Studio(b).Name;
        try
        {
            string duplicate = "\"" + Studio(b).Name.Replace("\"", "\"\"") + "\"";
            var ambiguous = Execute("/company info " + duplicate);
            Require(!ambiguous.Success && ambiguous.Code.EndsWith("ambiguous"), "duplicate company name was resolved silently");
            Success("/company info #0");
            Success($"/company info #{b}");
        }
        finally { _game.Founder.CompanyName = originalName; }
        Rejected("/company info #2147483647");
        Rejected("/execute as #0 run control #" + b);
        Rejected("/execute as #0 run execute as #0 run execute as #0 run execute as #0 run execute as #0 run money");
        string token = Token($"/control #{b}");
        StudioCommands.CancelConfirmation(_game, token);
        TokenRejected(token);
        Require(Eligible() && Capture(0) == a0 && Capture(b) == b0 && Capture(c) == c0, "cancel affected save or eligibility");
        ControlIs(null);

        token = Token($"/control #{b}");
        Load(CleanSlot);
        TokenRejected(token);
        Require(Eligible(), "load of clean save changed qualification");
        token = Token($"/execute as #{c} run money add 10000");
        Require(_game.TryCommandControl(b, out _), "fixture could not switch default company");
        TokenRejected(token);
        ControlIs(b);
        Require(_game.TryReturnCommandControl() && Eligible(), "stale confirmation altered active control or qualification");
        Require(_game.TryCommandControl(b, out _), "ABA initial control fixture");
        token = Token($"/execute as #{c} run money add 1");
        Require(_game.TryCommandControl(c, out _) && _game.TryCommandControl(b, out _), "ABA control fixture");
        TokenRejected(token);
        Require(_game.TryReturnCommandControl() && Eligible(), "ABA confirmation altered qualification or control");
        RunCashConfirmationCases(b, c);
        token = Token($"/control #{b}");
        Studio(b).IsAcquired = true;
        try { TokenRejected(token); }
        finally { Studio(b).IsAcquired = false; }
        ControlIs(null);

        token = Token($"/control #{b}");
        Require(StudioCommands.Confirm(_game, token).Success && _game.CareerCheatsUsed && !Eligible(), "confirmed control did not mark career");
        TokenRejected(token);
        ControlIs(b);
        Success("/employees"); Success("/projects"); Success("/money");
        Require(Success("/company info @s").Lines.SequenceEqual(Success($"/company info #{b}").Lines) &&
            Success("/execute as #0 run company info @s").Lines.SequenceEqual(Success("/company info #0").Lines) &&
            Success($"/execute as #{c} run company info @s").Lines.SequenceEqual(Success($"/company info #{c}").Lines),
            "@s does not follow the innermost company context");
        Success("/money add 10000");
        Require(Capture(b).Cash == b0.Cash + 10000 && Capture(b).Ledger != b0.Ledger && Capture(0) == a0 && Capture(c) == c0, "B cash operation was not isolated");
        var b1 = Capture(b);
        Success($"/execute as #{c} run money add 20000");
        Require(Capture(c).Cash == c0.Cash + 20000 && Capture(c).Ledger != c0.Ledger && Capture(b) == b1 && Capture(0) == a0, "C cash operation was not isolated");
        ControlIs(b);
        Rejected($"/execute as #{c} run money remove 999999999999999999");
        ControlIs(b);
        Success("/money remove 1000");
        var beforeTransfer = Capture(b); var beforeRecipient = Capture(c);
        Success($"/money transfer #{c} 3000");
        Require(Capture(b).Cash == beforeTransfer.Cash - 3000 && Capture(c).Cash == beforeRecipient.Cash + 3000 && Capture(0) == a0, "transfer balances do not conserve cash in B and C");
        Require(Capture(b).Ledger != beforeTransfer.Ledger && Capture(c).Ledger != beforeRecipient.Ledger, "transfer was not posted to both books");
        RunExactCashCases(b, c);
        RunChannelCase(b, c);
        Print("MUTATED", new { a = Capture(0), b = Capture(b), c = Capture(c) });

        var cStrategy = Studio(c).Strategy;
        var chosenStrategy = Studio(b).Strategy == AIStrategy.Aggressive ? AIStrategy.Copycat : AIStrategy.Aggressive;
        Success("/strategy " + chosenStrategy.ToString().ToLowerInvariant());
        Require(Studio(b).Strategy == chosenStrategy && Studio(c).Strategy == cStrategy, "strategy changed wrong company");
        int busyChecks = 0;
        ModAPI.RegisterActionHook(ModAPI.GameHook.BeforeMonthlySalary, () => {
            var result = Execute("/money add 1000");
            Require(!result.Success && result.Code == "policy_busy", $"live month close allowed writes: {result.Code}");
            busyChecks++;
        });
        int month = _game.GameMonth;
        int bLedgerRows = Studio(b).CashCompany.CashBook.Vouchers.Count;
        Require(_game.StepIndustryMonth() && _game.GameMonth == month + 1 && _game.Kernel.Month == month + 1, "normal month close failed during control");
        Require(busyChecks == 1 && Studio(b).Strategy == chosenStrategy, "close guard or controlled strategy persistence failed");
        ControlIs(b);
        var bVouchers = Studio(b).CashCompany.CashBook.Vouchers.Skip(bLedgerRows).ToArray();
        Require(Studio(b).Payroll?.BilledMonth == _game.GameMonth, "controlled company did not settle payroll");
        Print("MONTH", new { month = _game.GameMonth, bVouchers, a = Capture(0), b = Capture(b), c = Capture(c) });
        Success("/return");
        ControlIs(null);
        Require(_game.StepIndustryMonth() && _game.GameMonth == month + 2, "normal month close failed after handback");
        Print("RETURN", new { month = _game.GameMonth, bStrategy = Studio(b).Strategy.ToString(), pending = _game.PendingIndustryStudioActions.Where(x => x.CompanyId == b || x.CompanyId == c).ToArray() });

        Success($"/control #{b}");
        Save(ChangedSlot);
        Print("SAVED", new { month = _game.GameMonth, a = Capture(0), b = Capture(b), c = Capture(c), sha = Digest(System.IO.File.ReadAllText(ProjectSettings.GlobalizePath(ChangedSlot))) });
        Load(CleanSlot);
        Require(Eligible() && !_game.CareerCheatsUsed, "cheats contaminated the clean slot");
        ControlIs(null);
        Load(ChangedSlot);
        Require(!Eligible() && _game.CareerCheatsUsed, "cheated slot became eligible on same-process load");
        ControlIs(null);
        Success($"/control #{b}");
        Studio(b).IsAcquired = true;
        ControlIs(null);
        Rejected($"/control #{b}");
        Studio(b).IsAcquired = false;
        Success($"/control #{c}");
        var closed = _game;
        GameCall("BackToMainMenu", Type.EmptyTypes);
        for (int i = 0; i < 300 && IsInstanceValid(closed); i++) await Frame();
        Require(!IsInstanceValid(closed) && GetTree().CurrentScene?.SceneFilePath == "res://scenes/menu.tscn", "career did not turn over into menu");
        await OpenCareer(null);
        Require(Eligible(), "qualification leaked into a new career");
        ControlIs(null);
    }

    private void RunExactCashCases(int b, int c)
    {
        var studio = Studio(c);
        studio.PostCash(0.37, StudioCashKind.Grant, "qa/external-fraction", exact: 0.37m);
        var initial = studio.Wallet;
        var book = studio.CashCompany.CashBook;
        int paidIn = book.Vouchers.Count(v => v.Kind == StudioCashKind.PaidIn);
        int before = book.Vouchers.Count;
        Success($"/execute as #{c} run money add 1");
        Success($"/execute as #{c} run money add 2");
        StudioCashVoucher[] entries = book.Vouchers.Skip(before).ToArray();
        Require(book.Vouchers.Count(v => v.Kind == StudioCashKind.PaidIn) == paidIn &&
            entries.Length == 2 && entries.All(v => v.Kind == StudioCashKind.Grant) &&
            entries[0].ExactAmount == 1 && entries[1].ExactAmount == 2 &&
            studio.Wallet.ChangeFrom(initial) == 3 && book.ReplayWallet() == studio.Wallet && book.ExpectedWallet == studio.Wallet,
            "repeated AI grants misposted startup capital or sub-unit cash");
        Success("/execute as #0 run money add 1");
        Require(_game.ResMgr.Cashbook.Last().ExactPosting == 1, "original exact posting missing");
        ControlIs(b);
        Print("EXACT", new { payer = b, recipient = c, paidIn, entries, wallet = studio.Wallet.ToString() });
    }

    private void RunChannelCase(int b, int c)
    {
        var studio = Studio(b);
        var quote = _game.OpeningRegionalRules.Regions.Select(r => _game.ReadCommandGameChannel(studio, r.Id, true))
            .FirstOrDefault(x => x is { Enabled: false, BlockReason: null });
        Require(quote != null, "no eligible foreign channel for selected owner");
        var a = Capture(0); var other = Capture(c); var initial = studio.Wallet;
        Success($"/channel game {quote.Region} on");
        Require(_game.ReadCommandGameChannel(studio, quote.Region, true).Enabled && studio.Wallet.ChangeFrom(initial) == -quote.DueNow,
            "channel activation did not post quoted charge to B");
        Success($"/channel game {quote.Region} off");
        Require(!_game.ReadCommandGameChannel(studio, quote.Region, true).Enabled && Capture(0) == a && Capture(c) == other,
            "channel toggle changed the wrong account");
        Print("CHANNEL", new { company = b, quote.Region, quote.DueNow });
    }

    private void RunReopen()
    {
        Require(_game.GameMonth >= 2 && _game.CareerCheatsUsed && !Eligible(), "reopened career lost calendar or cheat fuse");
        ControlIs(null);
        var rivals = _game.GetNode<CompetitorAI>("CompetitorAI").Studios.Where(s => s.CashCompany?.CashBook?.Vouchers.Any(v =>
            v.Source.Contains("cheat", StringComparison.OrdinalIgnoreCase) || v.Source.Contains("command", StringComparison.OrdinalIgnoreCase)) == true)
            .OrderBy(s => s.CashCompany.Id).Select(s => Capture(s.CashCompany.Id)).ToArray();
        Print("REOPEN", new { month = _game.GameMonth, a = Capture(0), rivals, sha = Digest(System.IO.File.ReadAllText(ProjectSettings.GlobalizePath(ChangedSlot))) });
    }
    private void RunNaturalAi()
    {
        var rows = from company in _game.CheatCompanyRows()
            where company.Id > 0 && _game.CanCommandControl(company.Id)
            let studio = Studio(company.Id)
            where _game.CanPlanIndustryStudioActions(studio)
            from month in Enumerable.Range(_game.GameMonth + 1, 3)
            let direction = _game.IndustryStudioStrategicDirection(studio, company.Id, month)
            where direction.HasValue
            orderby month, company.Id
            select new { company.Id, Studio = studio, Month = month, Direction = direction.Value };
        var target = rows.FirstOrDefault();
        if (target == null)
        {
            foreach (var candidate in _game.CheatCompanyRows().Where(x => x.Id > 0 && _game.CanCommandControl(x.Id)).Take(10))
            {
                var studio = Studio(candidate.Id);
                var firm = GameCall("FindRivalFirm", [typeof(string)], studio.Name);
                if (firm == null) GameCall("AddRival", [typeof(AIStudio), typeof(string), typeof(string), typeof(int), typeof(int)],
                    studio, "platform", "patent", _game.GameMonth / 3, 2000);
                else GameCall("PromotePopulationCompany", [typeof(CompetitorLegalCompany)], studio.CashCompany);
                target = rows.FirstOrDefault();
                if (target != null) break;
            }
        }
        Require(target != null, "no independent AI with an eligible planning phase after production admission");
        var chosen = new[] { AIStrategy.Aggressive, AIStrategy.Copycat, AIStrategy.NicheHunter }
            .First(strategy => strategy != target.Direction && strategy != target.Studio.Strategy);
        Require(StudioCommands.Confirm(_game, Token($"/control #{target.Id}")).Success, "natural AI control failed");
        Success("/strategy " + chosen.ToString().ToLowerInvariant());
        Success("/return");
        while (_game.GameMonth < target.Month) Require(_game.StepIndustryMonth(), "AI planning close failed");
        var order = _game.PendingIndustryStudioActions.SingleOrDefault(x => x.CompanyId == target.Id && x.EffectiveMonth == target.Month + 1);
        Require(order?.Strategy == target.Direction && target.Studio.Strategy == chosen, "natural AI did not schedule the expected post-return strategy");
        Require(_game.StepIndustryMonth() && target.Studio.Strategy == target.Direction &&
            !_game.PendingIndustryStudioActions.Contains(order), "natural AI strategy order was not applied");
        Print("NATURAL_AI", new { target.Id, planned = target.Month, effective = target.Month + 1, chosen = chosen.ToString(), applied = target.Direction.ToString() });
    }

    private static void MouseClick(Button button)
    {
        Require(button.IsVisibleInTree() && !button.Disabled && button.Size.X > 0 && button.Size.Y > 0, "desk button inaccessible");
        Vector2 point = button.GetGlobalTransformWithCanvas() * (button.Size / 2);
        var viewport = button.GetViewport();
        if (viewport is Window window && window.IsEmbedded())
        {
            var root = button.GetTree().Root;
            point = root.GetScreenTransform().AffineInverse() * button.GetScreenTransform() * (button.Size / 2);
            viewport = root;
        }
        viewport.PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
        foreach (bool pressed in new[] { true, false })
            viewport.PushInput(new InputEventMouseButton { Position = point, GlobalPosition = point, ButtonIndex = MouseButton.Left,
                ButtonMask = pressed ? MouseButtonMask.Left : 0, Pressed = pressed }, true);
    }

    private async Task RunDeskUi()
    {
        GlobalSettings.DisplayMode = 0;
        GlobalSettings.Resolution = Array.IndexOf(GlobalSettings.Resolutions, new Vector2I(1280, 720));
        GetTree().Root.Mode = Window.ModeEnum.Windowed;
        GetTree().Root.Size = new Vector2I(1280, 720);
        var console = GetTree().Root.GetNode<ModConsole>("ConsoleRuntime");
        Button ButtonField(string name) => (Button)typeof(ModConsole).GetField(name, Instance).GetValue(console);
        int owner = _game.CheatCompanyRows().First(x => x.Id > 0 && _game.CanCommandControl(x.Id)).Id;
        Require(StudioCommands.Confirm(_game, Token($"/control #{owner}")).Success, "desk fixture control failed");
        Press(GetTree().Root, Key.F10);
        await Frame(); await Frame();
        var terminal = console.GetNode<Window>("Terminal");
        var output = (RichTextLabel)terminal.FindChild("Output", true, false);
        var employee = terminal.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == "/employees");
        var a = Capture(0); var b = Capture(owner);
        int pressed = 0, guiEvents = 0;
        employee.Pressed += () => pressed++;
        employee.GuiInput += _ => guiEvents++;
        MouseClick(employee);
        await Frame();
        string team = output.GetParsedText();
        Print("DESK_QUERY", new { owner, pressed, guiEvents, team, available = _game.CommandDeskAvailable, hovered = employee.GetViewport().GuiGetHoveredControl()?.Name.ToString() });
        Require(team.Contains($"/execute as #{owner} run employees") && team.Contains(Studio(owner).Name) &&
            Capture(0) == a && Capture(owner) == b, "desk query hit wrong target or mutated state");
        terminal.EmitSignal(Window.SignalName.CloseRequested);
        var quick = ButtonField("_quickReturn");
        for (int i = 0; i < 120 && !quick.IsVisibleInTree(); i++) await Frame();
        MouseClick(quick);
        await Frame();
        Require(_game.CommandControlledCompanyId == null && Capture(0) == a && Capture(owner) == b, "quick return missed or changed the company state");
        Print("DESK_MOUSE", new { owner, query = "employees", returned = _game.CommandControlledCompanyId == null });
    }

    private void RunHandback()
    {
        var ai = _game.GetNode<CompetitorAI>("CompetitorAI");
        var controlled = _game.CheatCompanyRows().Where(r => r.Id > 0 && _game.CanCommandControl(r.Id)).Take(2).ToArray();
        Require(controlled.Length == 2, "need two eligible companies for handback comparison");
        var target = Studio(controlled[0].Id);
        var comparison = Studio(controlled[1].Id);
        var targetInitial = target.Strategy;
        var selected = targetInitial == AIStrategy.Aggressive ? AIStrategy.Copycat : AIStrategy.Aggressive;
        var other = comparison.Strategy == AIStrategy.Balanced ? AIStrategy.NicheHunter : AIStrategy.Balanced;
        var confirm = StudioCommands.Confirm(_game, Token($"/control #{controlled[0].Id}"));
        Require(confirm.Success, "handback control confirmation failed");
        void Order(AIStudio owner, AIStrategy strategy, int month) => _game.PendingIndustryStudioActions.Add(new(owner.CashCompany.Id, owner.Name, month, strategy, null));
        Order(target, selected, 1); Order(comparison, other, 1);
        Require(_game.StepIndustryMonth() && target.Strategy == targetInitial && comparison.Strategy == other &&
            !_game.PendingIndustryStudioActions.Any(x => x.EffectiveMonth == 1), "controlled/AI comparison did not consume first orders as expected");
        Success("/return");
        _game.PendingIndustryStudioActions.RemoveAll(x => x.CompanyId == target.CashCompany.Id && x.EffectiveMonth == 2);
        Order(target, selected, 2);
        Require(_game.StepIndustryMonth() && target.Strategy == selected &&
            !_game.PendingIndustryStudioActions.Any(x => x.EffectiveMonth == 2), "returned company did not consume strategy order through month close");
        Print("AI_HANDBACK", new { target = target.CashCompany.Id, comparison = comparison.CashCompany.Id, previous = targetInitial.ToString(), applied = selected.ToString(), evidence = "seeded order, production settlement" });
    }

    private void RunIncorporation()
    {
        var method = typeof(GameManager).GetMethod("FundPopulationStartup", Instance);
        Require(method != null, "production incorporation entry missing");
        var studio = (AIStudio)method.Invoke(_game, [EmpireKind.Games, null, "QA Incorporated", null, null, 2_000_000, false, null, null, 0]);
        Require(studio?.CashCompany?.CashBook is { Origin: "incorporation" }, "production fixture did not record paid-in capital");
        int id = studio.CashCompany.Id;
        studio.PostCash(.37, StudioCashKind.Grant, "qa/external-fraction", exact: .37m);
        var initial = studio.Wallet;
        var first = StudioCommands.Confirm(_game, Token($"/execute as #{id} run money add 1"));
        Require(first.Success, $"incorporation grant failed: {first.Code}");
        Success($"/execute as #{id} run money add 2");
        var expected = studio.Wallet;
        Require(expected.ChangeFrom(initial) == 3, "incorporated wallet did not receive exactly three");
        Save(ChangedSlot);
        Load(ChangedSlot);
        studio = Studio(id);
        var book = studio.CashCompany.CashBook;
        var entries = book.Vouchers.Where(v => v.Source == $"command/adjust/{id}").ToArray();
        Require(book.Vouchers.Count(v => v.Kind == StudioCashKind.PaidIn) == 1 && entries.Length == 2 &&
            entries.All(v => v.Kind == StudioCashKind.Grant) && entries[0].ExactAmount == 1 && entries[1].ExactAmount == 2 &&
            studio.Wallet == expected && book.ReplayWallet() == expected && book.ExpectedWallet == expected,
            "incorporation save and replay changed capital or grants");
        Print("INCORPORATION", new { id, expected.Remainder, entries, paidIn = 1 });
    }

    private void RunLoadFault()
    {
        Save(CleanSlot);
        var token = Token("/money add 10000");
        Require(StudioCommands.Confirm(_game, token).Success && !Eligible(), "failed to create modified target slot");
        Save(ChangedSlot);
        Load(CleanSlot);
        Require(Eligible(), "clean reload precondition");
        string sourcePath = ProjectSettings.GlobalizePath(CleanSlot);
        string original = Digest(System.IO.File.ReadAllText(sourcePath));
        string autosave = ProjectSettings.GlobalizePath(GlobalSettings.GetAutoSavePath());
        bool autoExisted = System.IO.File.Exists(autosave);
        string autoHash = autoExisted ? Digest(System.IO.File.ReadAllText(autosave)) : null;
        int calls = 0;
        _game.CommandQaBeforeLoadCommit = () => { calls++; throw new System.IO.IOException("QA late load failure"); };
        try { Require(!(bool)GameCall("LoadGame", [typeof(string), typeof(bool)], ChangedSlot, false), "injected load succeeded"); }
        finally { _game.CommandQaBeforeLoadCommit = null; }
        Require(calls == 1 && !_game.CareerCheatsUsed && !Eligible() && _game.CommandAchievementsBlocked, "failed load leaked eligibility or target flag");
        Require(!(bool)GameCall("SaveGame", [typeof(string)], CleanSlot), "manual save allowed quarantined world");
        GameCall("SaveRecoveryAfterMonth", Type.EmptyTypes);
        string acquired = (string)GameCall("CommitPlayerAcquisitionChange", [typeof(Action)], (Action)(() => { }));
        string acquiredPath = ProjectSettings.GlobalizePath(GameManager.B10AcquisitionCheckpointPath(701, _game.Founder.Name));
        Require(acquired != null && !System.IO.File.Exists(acquiredPath) && Digest(System.IO.File.ReadAllText(sourcePath)) == original &&
            System.IO.File.Exists(autosave) == autoExisted && (!autoExisted || Digest(System.IO.File.ReadAllText(autosave)) == autoHash),
            "quarantined world generated acquisition or recovery file or altered source");
        Load(CleanSlot);
        Require(Eligible() && !_game.CommandAchievementsBlocked, "successful reload did not clear quarantine");
        Save(CleanSlot);
        Print("LOAD_GATE", new { lateCallback = calls, manual = "blocked", recovery = "blocked", acquisition = "blocked", eligibleAfterReload = Eligible() });
    }

    private void RunLegacy()
    {
        string before = WorldDigest();
        var console = GetTree().Root.GetNode<ModConsole>("ConsoleRuntime");
        var method = typeof(ModConsole).GetMethod("Dispatch", Instance);
        ConsoleReply Dispatch(bool external, params string[] command) => (ConsoleReply)method.Invoke(console, [command, external]);
        Require(Dispatch(true, "money").ok && Dispatch(true, "modkit", "tables").ok && Eligible(), "legacy read incorrectly gated");
        foreach (string[] command in new string[][] { ["money", "600000"], ["test"], ["modkit", "set", "x", "x", "x", "1"], ["modkit", "setcell", "x", "x", "x", "1"] })
            Require(Dispatch(true, command).code == "local_only", "remote dispatch allowed " + string.Join(" ", command));
        foreach (string[] command in new string[][] { ["test"], ["modkit", "set", "x", "x", "x", "1"], ["modkit", "setcell", "x", "x", "x", "1"] })
            Require(Dispatch(false, command).code == "development_requires_cheated_career", "clean career allowed a developer write");
        Success("/legacy money get");
        var token = Token("/legacy money set 600000");
        StudioCommands.CancelConfirmation(_game, token);
        TokenRejected(token);
        int target = _game.CheatCompanyRows().First(row => row.Id > 0 && _game.CanCommandControl(row.Id)).Id;
        Require(_game.TryCommandControl(target, out _) && Dispatch(false, "money").code == "legacy_control_active" &&
            Dispatch(false, "test").code == "legacy_control_active" && _game.TryReturnCommandControl(), "legacy dispatch bypassed control lease");
        Require(Eligible() && WorldDigest() == before, "legacy rejection, read or cancel mutated the career");
        Print("LEGACY", new { controls = target, eligible = Eligible(), bridge = "read ok, writes local_only" });
    }

    private void RunLiveProject()
    {
        var ai = _game.GetNode<CompetitorAI>("CompetitorAI");
        var company = ai.Studios.First(s => s.CashCompany?.Id is > 0 && s.EmployeeCount >= 10 && _game.CanCommandControl(s.CashCompany.Id));
        int owner = company.CashCompany.Id;
        long serial = ++company.LastWorkSerial;
        const string name = "QA production schedule";
        ai.UpcomingReleases.Add((company, new AIStudio.AIGameRelease { Name = name, WorkSerial = serial,
            Score = 50, Genre = GameGenre.ACT, Theme = GameTheme.Modern, EngineSlot = -1, ReleaseMonth = 4,
            Production = new RivalGameProduction(1000000) }, 4));
        string work = CompetitorAI.GetRivalWorkId(company, ai.UpcomingReleases.Last().game);
        string command = $"/execute as #{owner} run project delay {work} 3";
        Require(Success($"/projects #{owner}").Lines.Any(x => x.Contains(work)), "company project query omitted fixture");
        _game.LegacyProductionContracts.Add(work);
        try { Require(Execute(command).Code == "project_obligation", "existing contract failed to block delay"); }
        finally { _game.LegacyProductionContracts.Remove(work); }
        Rejected($"/execute as #0 run project delay {work} 3");
        var result = StudioCommands.Confirm(_game, Token(command));
        Require(result.Success && ai.UpcomingReleases.Single(t => t.game.WorkSerial == serial && t.studio == company).game.CommandReleaseNotBefore == 7,
            "actual project command did not persist floor");
        var a = _game.ReadCommandGameProjects(0);
        for (int month = 1; month <= 2; month++)
        {
            Require(_game.StepIndustryMonth(), $"project close {month} failed");
            var row = ai.UpcomingReleases.Single(t => t.game.WorkSerial == serial && t.studio == company);
            Require(row.game.CommandReleaseNotBefore == 7 && row.game.ReleaseMonth >= 7 &&
                row.game.Production.LastMonth == month && row.game.Production.FinishedWork > 0 &&
                company.Payroll.BilledMonth == month && company.Releases.All(x => x.WorkSerial != serial),
                "delay altered production or wages or allowed early release");
            Print("PROJECT_MONTH", new { owner, work, month, row.game.ReleaseMonth, row.game.CommandReleaseNotBefore, row.game.Production });
        }
        Require(_game.ReadCommandGameProjects(0).SequenceEqual(a), "AI delay inserted an original-company project");
        Save(ChangedSlot);
        Load(ChangedSlot);
        Require(_game.ReadCommandGameProjects(owner).Single(x => x.Id == work).ReleaseNotBefore == 7 &&
            Success($"/projects #{owner}").Lines.Any(x => x.Contains(work)), "project floor or query lost on reload");
    }

    private static void RunRegionalProject()
    {
        var rivals = new CompetitorAI();
        try
        {
            var studio = new AIStudio { Name = "QA Regional Studio", FoundedMonth = 1, EmployeeCount = 2 };
            var population = new IndustryCompetitorPopulation();
            rivals.UpcomingReleases.Add((studio, new AIStudio.AIGameRelease { Name = "QA delayed", WorkSerial = 1,
                CommandReleaseNotBefore = 25, Production = new RivalGameProduction(12, 4, LastMonth: 20) }, 1));
            rivals.UpcomingReleases.Add((studio, new AIStudio.AIGameRelease { Name = "QA ordinary", WorkSerial = 2 }, 2));
            rivals.MoveRegionalOrders(studio, population, 20);
            Require(rivals.UpcomingReleases.Count == 0, "regional transfer left duplicate in live queue");
            var saved = JsonSerializer.Deserialize<IndustryCompetitorPopulation>(JsonSerializer.Serialize(population));
            var delayed = saved.SignedTitles.Single(x => x.Order.WorkSerial == 1);
            var ordinary = saved.SignedTitles.Single(x => x.Order.WorkSerial == 2);
            Require(delayed.Due == 25 && delayed.Order.CommandReleaseNotBefore == 25 && delayed.Order.Studio == studio.Name &&
                delayed.Order.Production?.FinishedWork == 4 && ordinary.Due == 22 && ordinary.Order.CommandReleaseNotBefore == 0,
                "queue transfer or serialization lost release floor, owner or production");
            Print("REGIONAL", new { delayed, ordinary });
        }
        finally { rivals.Free(); }
    }

    private static void Press(Viewport viewport, Key key, uint unicode = 0)
    {
        foreach (bool pressed in new[] { true, false })
            viewport.PushInput(new InputEventKey { Keycode = key, Unicode = unicode, Pressed = pressed }, true);
    }

    private async Task RunUi()
    {
        GlobalSettings.DisplayMode = 0;
        GlobalSettings.Resolution = Array.IndexOf(GlobalSettings.Resolutions, new Vector2I(1280, 720));
        GetTree().Root.Mode = Window.ModeEnum.Windowed;
        GetTree().Root.Size = new Vector2I(1280, 720);
        var runtime = GetTree().Root.GetNode<ModConsole>("ConsoleRuntime");
        for (int i = 0; i < 120 && !_game.CommandDeskAvailable; i++) await Frame();
        Require(_game.CommandDeskAvailable, "actual desktop blocked command entry");
        var titles = new HashSet<string>();
        foreach (string locale in new[] { "zh", "en", "de", "ar", "ja" })
        {
            int lang = Array.IndexOf(Loc.LangNames, locale);
            Require(lang >= 0, $"unknown locale {locale}");
            Loc.SetLang(lang);
            Press(GetTree().Root, Key.Slash, (uint)'/');
            await Frame();
            await Frame();
            var terminal = runtime.GetNode<Window>("Terminal");
            var edit = (LineEdit)terminal.FindChild("Command", true, false);
            var output = (RichTextLabel)terminal.FindChild("Output", true, false);
            Require(GetTree().Root.Size == new Vector2I(1280,720) && terminal.Visible && edit.Text == "/" && edit.HasFocus(),
                $"{locale}: slash entry, focus or actual resolution failed");
            Require(terminal.Size.X <= 1280 && terminal.Size.Y <= 720 && edit.IsVisibleInTree() && edit.Size.X > 32 && edit.Size.Y > 12,
                $"{locale}: console does not fit");
            titles.Add(terminal.Title);
            edit.Text = "/money ";
            edit.CaretColumn = edit.Text.Length;
            Press(terminal, Key.Tab);
            string first = edit.Text;
            Press(terminal, Key.Tab);
            Require(first != edit.Text && first.StartsWith("/money ") && edit.Text.StartsWith("/money "), $"{locale}: Tab did not cycle actions");
            edit.Text = "/help";
            edit.EmitSignal(LineEdit.SignalName.TextSubmitted, edit.Text);
            Require(output.GetParsedText().Contains("/company", StringComparison.Ordinal), $"{locale}: registered help missing: {output.GetParsedText()}");
            edit.Text = "/company 😀 draft";
            Press(terminal, Key.Up);
            Require(edit.Text == "/help", $"{locale}: history previous command missing");
            Press(terminal, Key.Down);
            Require(edit.Text == "/company 😀 draft", $"{locale}: history did not restore draft");
            var cash = Capture(0);
            edit.Text = "/money add 10000";
            edit.EmitSignal(LineEdit.SignalName.TextSubmitted, edit.Text);
            Require(!edit.IsVisibleInTree() && Capture(0) == cash && Eligible(), $"{locale}: confirmation did not guard the write");
            terminal.EmitSignal(Window.SignalName.CloseRequested);
            await Frame();
            Require(!terminal.Visible && Capture(0) == cash && Eligible(), $"{locale}: close did not cancel confirmation");
            Print("UI", new { locale, title = terminal.Title, window = terminal.Size.ToString(), suggestions = first });
        }
        Require(titles.Count > 1, "window titles never localized");
        Press(GetTree().Root, Key.F10);
        await Frame();
        var legacyWindow = runtime.GetNode<Window>("Terminal");
        var legacy = (LineEdit)legacyWindow.FindChild("Command", true, false);
        Require(legacyWindow.Visible && legacy.Text == "", "F10 legacy entry was replaced by slash prefill");
        legacy.EmitSignal(LineEdit.SignalName.TextSubmitted, "money");
        Require(legacy.IsVisibleInTree() && Eligible(), "legacy money query changed eligibility");
        legacyWindow.EmitSignal(Window.SignalName.CloseRequested);
    }
}
#endif
