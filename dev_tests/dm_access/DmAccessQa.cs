#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;

public partial class DmAccessQa : Node
{
    private const string Buyer = "player";
    private const string Economy = "US";
    private const string Metric = "dm.survey.metric.experience";
    private GameManager game;
    private string seller;
    private int sellerId, failed, passed;
    private DmSurveyState Book => game.DynamicMarket.Survey;
    private int Next => Math.Max(game.GameMonth + 1, Book.LastClosedMonth + 1);

    public override async void _Ready()
    {
        try
        {
            var expected = OS.GetEnvironment("DM_ACCESS_PROFILE");
            var relative = Path.GetRelativePath(expected, OS.GetUserDataDir());
            Require(Path.IsPathFullyQualified(expected) && !Path.IsPathRooted(relative) && relative != ".." &&
                !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                SteamManager.QaIsolationActive && !SteamManager.Initialized, "isolated Godot profile and Steam guard");
            string mode = OS.GetCmdlineUserArgs().Single();
            Require(mode is "contracts" or "ui" && (mode == "contracts") == (DisplayServer.GetName() == "headless"), "mode and display");
            Log($"START {mode} mvid={typeof(GameManager).Module.ModuleVersionId} display={DisplayServer.GetName()} user={OS.GetUserDataDir()}");
            await OpenCareer(mode == "contracts");
            if (mode == "contracts")
            {
                await Case("A08-quote", () => { QuoteGradient(); return Task.CompletedTask; });
                await Case("A08-installments", () => { Installments(); return Task.CompletedTask; });
                await Case("A08-timeouts", () => { Timeouts(); return Task.CompletedTask; });
                await Case("A16-amendments", () => { Amendments(); return Task.CompletedTask; });
            }
            else
            {
                await Case("A17-four-entries-ten-pages", Navigate);
                await Case("A17-six-presets", Presets);
                await Case("A17-revocation-history-export-control", Access);
            }
        }
        catch (Exception e) { failed++; GD.PrintErr($"DM_ACCESS FATAL {e}"); }
        Log($"SUMMARY pass={passed} fail={failed}");
        GetTree().Quit(failed == 0 ? 0 : 1);
    }

    private async Task Case(string id, Func<Task> test)
    {
        try { await test(); passed++; Log($"PASS {id}"); }
        catch (Exception e) { failed++; GD.PrintErr($"DM_ACCESS FAIL {id} {e}"); }
        finally { if (game.CommandControlledCompanyId != null) game.TryReturnCommandControl(); }
    }

    private async Task OpenCareer(bool headless)
    {
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = Array.IndexOf(Loc.LangNames, "en");
        GlobalSettings.FirstLaunchEaNoticeSeen = true;
        GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
        GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        Loc.Init();
        GlobalSettings.NewGame = true;
        GlobalSettings.LoadGame = false;
        GlobalSettings.SaveSlot = 1;
        GlobalSettings.CustomSavePath = "";
        StudioSaveLibrary.ActivePath = null;
        game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        if (headless) game.EnableIndustryHeadless();
        game.SetIndustryReplaySeed(701);
        game.Founder.HasCreated = true;
        game.Paused = true;
        await Frame();
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        for (int i = 0; i < 300 && (game.Engines.Count == 0 || game.UiLayer?.FindChild("ToggleTime", true, false) == null); i++) await Frame();
        Require(game.Engines.Count > 0 && game.HasIndustryCampaign && game.Kernel.Month == game.GameMonth &&
            game.ReplayStreams?.Seed == 701 && game.DmSurveySessionCompany == Buyer, "career startup");
        game.Paused = true;
        if (headless) game.SetProcess(false);
        foreach (var row in game.CheatCompanyRows().Where(r => r.Id > 0 && game.CanCommandControl(r.Id)))
        {
            if (!game.TryCommandControl(row.Id, out _)) continue;
            string company = game.DmSurveySessionCompany;
            bool configured = game.ConfigureDmSurveyDepartment(company,
                new(new(90, 45, 24), default, [Economy], [DmSurveyMethod.Probability], true, false, 0, 5));
            Require(game.TryReturnCommandControl(), "return from supplier fixture");
            if (!configured) continue;
            seller = company; sellerId = row.Id; break;
        }
        Require(seller != null, "operating supplier with 159 staff hours");
        Log($"FIXTURE seed=701 month={game.GameMonth} supplier={seller} supplierId={sellerId}");
    }

    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    private static void Log(string value) => GD.Print($"DM_ACCESS {value}");
    private void AtSeller(Action action)
    {
        Require(game.TryCommandControl(sellerId, out _) && game.DmSurveySessionCompany == seller, "take supplier control");
        try { action(); }
        finally { Require(game.TryReturnCommandControl() && game.DmSurveySessionCompany == Buyer, "return buyer control"); }
    }
    private static object Call(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(target, args);

    private static DmSurveyTerms Terms(int start, int target = 400, long price = 300_000, long bond = 30_000, int lag = 0) =>
        new(new(Metric, [Economy]), DmSurveyMethod.Probability, start, start, start, start + lag, start + lag,
            start + lag + 2, start + lag + 3, target, .05, 1, price, bond);
    private DmSurveyPeriod Period(string id, int installment = 0) => Book.Contracts[id].Periods[installment];
    private DmSurveyLedgerEntry[] Ledger(string id) => Book.Ledger.Values.Where(e => e.ContractId == id).ToArray();
    private void Sign(string id, params DmSurveyTerms[] terms)
    {
        Require(game.RequestDmSurvey(Buyer, id, terms), "request " + id);
        AtSeller(() =>
        {
            Require(game.QuoteDmSurvey(seller, id, terms), "quote " + id);
            Require(game.ConfirmDmSurvey(seller, id, 1), "supplier confirm " + id);
        });
        Require(game.ConfirmDmSurvey(Buyer, id, 1), "buyer confirm " + id);
        Require(Period(id).Escrow == terms[0].Price && Period(id).Guarantee == terms[0].Guarantee, "locked price and bond " + id);
    }
    private DmSurveySample[] Samples(int month, int count) => Enumerable.Range(0, count).Select(i =>
        new DmSurveySample($"dm-access-{month}-{i}", "dm-access-source", null, Economy, Metric, month, month, i * 100 < count * 56,
            DmSurveyMethod.Probability, "dm-access-frame", "dm-access-eligible", AuthorizedCompany: seller,
            RepresentativeFrame: true, GeographyVersion: "dm-access-geography")).ToArray();
    // Deterministic spotlight of the production close methods with controlled observation input.
    private void Close(int month, int count = 0, bool history = false)
    {
        game.GameMonth = month;
        var active = typeof(GameManager).GetProperty("DynamicMarketMonth", BindingFlags.Instance | BindingFlags.NonPublic)!;
        active.SetValue(game, new DmCoreMonth(month, 701));
        game.CloseDmSurveyMonth(month, Samples(month, count));
        if (history) game.CloseDmHistoryMonth();
        game.DynamicMarket.LastClosedMonth = month;
        active.SetValue(game, null);
    }

    private void QuoteGradient()
    {
        int m = Next;
        var weak = Terms(m, 225) with { MaximumError = .07 };
        var strong = Terms(m);
        var low = GameManager.EstimateDmSurveyPrice(weak, 100, 5);
        var high = GameManager.EstimateDmSurveyPrice(strong, 100, 5);
        Require(low.Total == 132_500 && high.Total == 150_000 && low.ExpectedCost == 61_125 && high.ExpectedCost == 62_000, "quote breakdown");
        double? lowError = DmSurveySampling.Summarize("low", weak, Samples(m, 225), m).SamplingError;
        double? highError = DmSurveySampling.Summarize("high", strong, Samples(m, 400), m).SamplingError;
        Require(lowError > .05 && highError == .049, "225 versus 400 sampling precision");
        Log($"QUOTE totals={low.Total}/{high.Total} cost={low.ExpectedCost}/{high.ExpectedCost} error={lowError}/{highError}");
    }

    private void Installments()
    {
        int m = Next;
        const string id = "dm-access-installments";
        Sign(id, Terms(m), Terms(m + 1));
        Require(Period(id, 1).Escrow == 0, "second installment unlocked");
        Close(m, 400);
        Require(Period(id).Status == DmSurveyPeriodStatus.Accepted, "400 auto accepted");
        Require(Book.Reports[Period(id).ReportId].View is { EffectiveSamples: 400, Estimate: .56, SamplingError: .049 }, "accepted report statistics");
        Close(m + 1, 225);
        var after = Ledger(id);
        Require(Period(id, 1).Status == DmSurveyPeriodStatus.Refunded && Period(id, 1).Warning.EffectiveSamples == 225, "225 shortfall refunded");
        Require(after.Sum(e => e.BuyerCash) == -270_000 && after.Sum(e => e.SupplierCash) == 266_875 &&
            after.Sum(e => e.ExternalCosts) == 3125 && after.Sum(e => e.BuyerEscrow) == 0 && after.Sum(e => e.SupplierEscrow) == 0 &&
            after.Sum(e => e.AcceptedPrice) == 300_000 && after.Sum(e => e.Penalty) == 30_000, "both party ledgers reconcile");
        Close(m + 1, 400);
        Require(Ledger(id).SequenceEqual(after), "same-month close retries do not post again");
        Log($"INSTALLMENTS buyer={after.Sum(e => e.BuyerCash)} supplier={after.Sum(e => e.SupplierCash)} cost={after.Sum(e => e.ExternalCosts)}");
    }

    private void Timeouts()
    {
        foreach (var (key, count, disputed, accepted) in new[] { ("missing", 0, false, false), ("dispute-good", 400, true, true), ("dispute-weak", 225, true, false) })
        {
            int m = Next;
            var terms = Terms(m) with { AcceptanceMonth = m + 1 };
            Sign(key, terms);
            Close(m, count);
            if (disputed) Require(game.DisputeDmSurvey(Buyer, key, 0, 1), "open dispute before deadline");
            Close(m + 1);
            if (disputed)
            {
                Require(Period(key).Status == DmSurveyPeriodStatus.Disputed && Period(key).Escrow == terms.Price, "dispute stays pending");
                Close(m + 2);
            }
            Require(Period(key).Status == (accepted ? DmSurveyPeriodStatus.Accepted : DmSurveyPeriodStatus.Refunded), "deadline outcome " + key);
            var rows = Ledger(key);
            Close(game.GameMonth);
            Require(Ledger(key).SequenceEqual(rows) && rows.Count(e => e.AcceptedPrice > 0 || e.Penalty > 0) == 1, "deadline retry " + key);
            Log($"TIMEOUT {key} reason={Period(key).Reason} rows={rows.Length}");
        }
    }

    private void Amendments()
    {
        foreach (string key in new[] { "delay", "reject", "down", "up", "preauth", "over", "wrong-version", "unfunded" })
        {
            int m = Next;
            string id = "dm-access-amend-" + key;
            var original = Terms(m, price: 1_200_000, bond: 120_000, lag: 1);
            Sign(id, original);
            var department = Book.Departments[seller];
            var healthy = department.Plan;
            department.Plan = healthy with { Attendance = .1 };
            try { Close(m, 80); } finally { department.Plan = healthy; }
            var period = Period(id);
            Require(period.Warning?.Risks.Contains("precision") == true && period.Warning.RemainingWork.Sampling > 0, "actual capacity shortfall warning " + key);
            var candidate = original with { DeliveryMonth = m + 2, AcceptanceMonth = m + 2, DisputeEndMonth = m + 3 };
            if (key is "down" or "preauth" or "over" or "wrong-version") candidate = candidate with { Price = 300_000, Guarantee = 30_000, TargetEffectiveSamples = 225, MaximumError = .07 };
            if (key is "up" or "unfunded") candidate = candidate with { Price = key == "up" ? 1_800_000 : 100_000_000_000_000, Guarantee = 180_000 };
            string before = AmendmentState(period, id);
            DmSurveyAmendmentAuthority Authority(string side, int version, long max) => new(side, 0, version, m + 1, 0, max, 200_000, m + 2, .1, 1, false);
            if (key is "preauth" or "over" or "wrong-version")
            {
                Require(game.AuthorizeDmSurveyAmendment(Buyer, id, Authority("qa-buyer", 1, key == "over" ? 299_999 : 500_000)), "buyer preauth " + key);
                AtSeller(() => Require(game.AuthorizeDmSurveyAmendment(seller, id, Authority("qa-seller", key == "wrong-version" ? 2 : 1, 500_000)) == (key != "wrong-version"), "supplier preauth " + key));
            }
            Require(game.ProposeDmSurveyAmendment(Buyer, id, 0, 1, "qa-change", [candidate], m + 1), "propose " + key);
            Require(!game.ProposeDmSurveyAmendment(Buyer, id, 0, 1, "qa-duplicate", [candidate], m + 1), "one formal proposal " + key);
            Require(!game.ConfirmDmSurveyAmendment(Buyer, id, 0, 99, "qa-change", 0), "stale explicit version " + key);
            if (key == "reject") AtSeller(() => Require(game.RejectDmSurveyAmendment(seller, id, 0, "qa-change"), "explicit rejection"));
            if (key is "delay" or "down" or "up" or "unfunded")
            {
                Require(game.ConfirmDmSurveyAmendment(Buyer, id, 0, 1, "qa-change", 0), "buyer confirms " + key);
                Require(AmendmentState(period, id) == before, "unilateral confirmation preserves reserve " + key);
                AtSeller(() => Require(game.ConfirmDmSurveyAmendment(seller, id, 0, 1, "qa-change", 0) == (key != "unfunded"), "supplier confirms " + key));
            }
            bool applied = key is "delay" or "down" or "up" or "preauth";
            if (applied)
            {
                var row = Ledger(id).Single(e => e.Reason == "amend");
                Require(period.Version == 2 && period.Escrow == candidate.Price && period.Guarantee == candidate.Guarantee &&
                    row.BuyerCash == original.Price - candidate.Price && row.SupplierCash == original.Guarantee - candidate.Guarantee &&
                    period.Terms.DeliveryMonth == m + 2 && period.History.Count == 2, "atomic amendment " + key);
                string saved = AmendmentState(period, id);
                Require(game.ConfirmDmSurveyAmendment(Buyer, id, 0, 1, "qa-change", 0) && AmendmentState(period, id) == saved, "idempotent confirmation " + key);
            }
            else Require(AmendmentState(period, id) == before, "failed change preserves old terms, remaining hours, cash and bond " + key);
            Log($"AMEND {key} version={period.Version} escrow={period.Escrow} guarantee={period.Guarantee} result={period.Amendment.Result ?? "pending"}");
            Require(game.CancelDmSurvey(Buyer, id, 0, period.Version), "cleanup contract " + key);
        }
    }
    private string AmendmentState(DmSurveyPeriod p, string contract) =>
        System.Text.Json.JsonSerializer.Serialize(new { p.Terms, p.Version, p.Escrow, p.Guarantee, p.Completed, p.Reservations, Entries = Ledger(contract) });
}
#endif
