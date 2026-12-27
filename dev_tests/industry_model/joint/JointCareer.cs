#if DEBUG
using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

// Compiled into the project's Debug assembly only. No exported hooks or fake clocks.
public partial class GameManager
{
    internal bool JointCheckpoint(string path) => SaveGame(path);
    internal int JointLastMonth => Industry.LastMonth;
    internal bool JointWriting => _savingGame;
}

public partial class JointCareer : Node
{
    private GameManager game;
    private ulong seed;
    private string branch, profile;
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }
    private void Log(string test, object values) => GD.Print("JOINT " + JsonSerializer.Serialize(new
        { test, branch, seed, month = game?.GameMonth, values }));

    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            Check(args.Length >= 2, "expected logic|gui|languages seed [language] [migration field paths or click sequence]");
            seed = ulong.Parse(args[1]);
            string root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot/qa-joint/"));
            profile = Path.GetFullPath(ProjectSettings.GlobalizePath("user://"));
            Check(profile.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                "use a fresh isolated APPDATA under .godot/qa-joint; refusing a player profile");
            Check(OS.GetEnvironment("GDT_QA_NO_STEAM") == "1" && SteamManager.QaIsolationActive && !SteamManager.Initialized, "Steam isolation required");
            GlobalSettings.EnsureLoaded();
            int lang = Array.IndexOf(Loc.LangNames, args.Length > 2 ? args[2] : "en");
            Check(lang >= 0, "unknown language");
            GlobalSettings.Language = lang;
            Loc.Init();
            Loc.SetLang(lang);
            string version = ProjectSettings.GetSetting("application/config/version").AsString();
            Log("assembly", new { version, mod = ModManager.GameVersion, mvid = GetType().Assembly.ManifestModule.ModuleVersionId, mode = args[0], lang });
            Check(version == "1.0.0beta2" && ModManager.GameVersion == version, "project/mod version mismatch");
            if (args[0] == "logic") await Logic(args.Skip(3).DefaultIfEmpty("Chronicle").ToArray());
            else if (args[0] == "domains") { Buyers(); Diffusion(); Network(); await Open("domains"); ObserveDomains(); await Step(1); ObserveDomains(); }
            else if (args[0] == "authors") { ConsumerChoiceProbe.Run(); ChronicleChecks.Run(); CareerMobilityRegression.RunModel(); }
            else if (args[0] == "priceab") await ProbePriceAb();
            else if (args[0] == "buyerscheckout") await ProbeConsumerCheckoutReplay();
            else if (args[0] == "buyersphysical") await ProbeConsumerPhysical();
            else if (args[0] == "f17monthly") await ProbeF17Monthly();
            else if (args[0] is "buyers" or "buyersai" or "ecosystem" or "teams" or "signals")
            {
                var method = GetType().GetMethod(args[0] == "buyersai" ? "Probebuyersai" : args[0] == "uihistory" ? "ProbeUiHistory" : "Probe" + args[0], BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingMethodException(args[0]);
                await (Task)method.Invoke(this, null);
            }
            else if (args[0] == "silicon") {
                await Open("silicon");
                object result = null;
                game.KernelAfterFinanceProbe = () => result = game.RunSiliconSupplyCases();
                try { await Step(1); } finally { game.KernelAfterFinanceProbe = null; }
                Check(result != null, "silicon fixture skipped");
                Log("silicon", result);
            }
            else if (args[0] == "silicon-lease") {
                await Open("silicon-lease");
                object result = null;
                game.KernelAfterFinanceProbe = () => result = game.RunSiliconSupplyCases();
                try { await Step(1); } finally { game.KernelAfterFinanceProbe = null; }
                Check(result != null, "silicon fixture skipped");
                Log("silicon", result);
                int leaseMonth = game.GameMonth + 1;
                game.PrepareSiliconLeaseClaims(leaseMonth);
                await Step(leaseMonth);
                var before = game.CaptureSiliconLeaseClaims(leaseMonth);
                string slot = Checkpoint("silicon-lease-claims");
                await Open("silicon-lease-reload", slot, leaseMonth);
                var after = game.VerifySiliconLeaseClaims(before, leaseMonth);
                Log("silicon-lease-claims", after);
            }
            else if (args[0] == "payments") await ProbePayments();
            else if (args[0] == "equipment") await ProbeEquipment();
            else if (args[0] == "equipment-natural") await ProbeNaturalEquipment();
            else if (args[0] == "economy") await ProbeEconomy();
            else if (args[0] == "order") await ResearchOrder();
            else if (args[0] == "languages") Languages();
            else if (args[0] == "gui") await Graphics(args.Skip(3).ToArray());
            else if (args[0] == "uimarket") await Probeuimarket();
            else if (args[0] == "uitech") await Probeuitech();
            else if (args[0] == "uihistory") await ProbeUiHistory();
            else if (args[0] == "capital") await Probecapital();
            else if (args[0] == "capitalcourt") await Probecapitalcourt();
            else if (args[0] == "pipelinedeadlock") await Probepipelinedeadlock();
            else if (args[0] == "talent") await TalentEndToEnd();
            else if (args[0] == "workforce") await ProbeWorkforceRecovery();
            else if (args[0] == "workforce-platform") await ProbeWorkforcePlatform();
            else if (args[0] == "decisions") await Probedecisions();
            else if (args[0] == "notice") await QuarterlyNotice();
            else if (args[0] == "about") await AboutCredits();
            else throw new ArgumentException(args[0]);
            GD.Print($"JOINT_PASS {args[0]} {seed}");
            GetTree().Quit();
        }
        catch (Exception e) { GD.PrintErr("JOINT_FAIL " + branch + " " + e); GetTree().Quit(1); }
    }

    private async Task Open(string name, string slot = null, int month = 0, int? careerYear = null, Func<Task> openingForm = null)
    {
        if (game != null)
        {
            Check(!game.JointWriting, "outstanding save");
            GetTree().CurrentScene = this;
            game.QueueFree(); await Frame(); await Frame();
        }
        branch = name;
        GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
        GlobalSettings.NewGame = slot == null;
        GlobalSettings.LoadGame = slot != null;
        StudioSaveLibrary.ActivePath = slot;
        GlobalSettings.CustomSavePath = slot ?? "";
        GlobalSettings.WindowGuidesEnabled = GlobalSettings.AutoSaveEnabled = false;
        GlobalSettings.ReportPopupsEnabled = name == "notice";
        GlobalSettings.MusicEnabled = GlobalSettings.SoundEnabled = false;
        GD.Seed(seed);
        if (openingForm == null && slot == null && careerYear == null && OS.GetEnvironment("GDT_QA_1990_NA_OPENING") == "1" && SteamManager.QaIsolationActive)
            careerYear = 1990;
        game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        string standardCash = null;
        if (slot == null && careerYear is int year)
        {
            standardCash = WorldOpening.For(year)?.Area("NA").StandardCash;
            Check(standardCash != null, $"no standard NA opening for {year}");
            game.SetCareerOpening(year, "NA", standardCash);
        }
        game.SetIndustryReplaySeed(slot == null ? seed : seed ^ 1UL);
        game.Founder.HasCreated = slot == null && openingForm == null;
        game.Founder.Name = "Joint Career";
        game.Paused = true;
        await Frame(); GetTree().Root.AddChild(game); GetTree().CurrentScene = game;
        if (openingForm != null) await openingForm();
        for (int i = 0; i < 300 && (game.Engines.Count == 0 || game.GameMonth != month || game.UiLayer.FindChild("ToggleTime", true, false) == null); i++) await Frame();
        Check(game.HasStudioClock && game.Engines.Count > 0 && game.ReplayStreams?.Seed == seed, "career or replay stream failed to initialize");
        game.Paused = true;
        if (slot == null)
        {
            game.GetNode<EmployeeManager>("EmployeeManager").Employees.Single(x => x.IsFounder).Name = game.Founder.Name;
            if (name is not ("gui" or "order"))
            {
                game.GetNode<TutorialManager>("TutorialManager").SkipAll();
                game.ControlDismissTutorial();
            }
            if (careerYear == null && openingForm == null) game.ResMgr.SetCashDuringPlay(100_000_000, "cash_adjustment");
            else if (careerYear != null) Log("career-opening-cash", new { year = careerYear.Value, region = "NA", standardCash,
                initialCash = game.ResMgr.ExactCash.ToString(), ai = game.GetNodeOrNull<CompetitorAI>("CompetitorAI") is { } aiNode ? aiNode.OperatingStudios.Count() : 0 });
        }
        game.ControlRefreshPresentation(); game.CloseAll(); await Frame(); await Frame();
        Clock(month);
    }

    private void Clock(int expected) => Check(game.GameMonth == expected && game.JointLastMonth == expected &&
        game.Kernel.Month == expected && !game.Kernel.InFlight.HasValue && !game.Kernel.Interrupted,
        $"clock expected {expected} got {game.GameMonth}/{game.JointLastMonth}/{game.Kernel.Month} flight={game.Kernel.InFlight}");

    private string State(string expected = null)
    {
        var hash = game.IndustryWorldHash();
        Log("world", new { hash, expected });
        Check(expected == null || expected == hash, "world mismatch");
        return hash;
    }

    private async Task<string> Step(int target, string expected = null)
    {
        Clock(target - 1);
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long tick = Stopwatch.GetTimestamp();
        Check(game.StepIndustryMonth(), $"month {target} vetoed");
        Log("step", new { ms = Stopwatch.GetElapsedTime(tick).TotalMilliseconds, allocatedB = GC.GetAllocatedBytesForCurrentThread() - bytes });
        await Frame(); Clock(target);
        game.GetNodeOrNull<GameDevManager>("GameDevManager")?.ReportConsumerAllocateBenchmark(target);
        return State(expected);
    }

    private string Checkpoint(string name)
    {
        string path = Path.Combine(profile, name + ".json"), hash = State();
        Check(!File.Exists(path) && game.JointCheckpoint(path) && SaveFileIO.Inspect(path, out _, out _), "checkpoint failed or stale profile");
        using var doc = SaveFileIO.Read(path);
        var clock = SavedStudioClock.Read(doc.RootElement);
        Check(clock.Month == game.GameMonth && clock.Calendar.IsIndustry && IndustryReplayWorld.Hash(doc.RootElement.GetRawText()) == hash, "disk state mismatch");
        State(hash);
        Log("checkpoint", new { name, year = clock.Calendar.YearAt(clock.Month), monthOfYear = clock.Month % 12 + 1, bytes = new FileInfo(path).Length });
        return path;
    }

    private async Task Fault(string field, string before)
    {
        var hook = typeof(GameManager).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new MissingFieldException(field);
        Check(hook.GetValue(game) == null, "probe already owned");
        GlobalSettings.CustomSavePath = Path.Combine(profile, field + ".json");
        GlobalSettings.AutoSaveIntervalMonths = 3;
        GlobalSettings.AutoSaveEnabled = true;
        var auto = ProjectSettings.GlobalizePath(GlobalSettings.GetAutoSavePath());
        Check(!File.Exists(auto), "stale autosave");
        var kernel = game.Kernel;
        int hits = 0;
        var injected = new InvalidOperationException(field);
        hook.SetValue(game, (Action)(() => { hits++; throw injected; }));
        try { game.StepIndustryMonth(); throw new InvalidOperationException("fault did not propagate"); }
        catch (Exception e) when (ReferenceEquals(e, injected)) { }
        finally { hook.SetValue(game, null); }
        await Frame(); await Frame();
        Clock(11); State(before);
        Check(ReferenceEquals(kernel, game.Kernel), "kernel replaced after rollback");
        Check(hits == 1 && !game.JointWriting && !File.Exists(auto), "fault published work");
        Log("rollback", new { field, hits, published = false });
        GlobalSettings.AutoSaveEnabled = false;
    }

    private async Task Logic(string[] paths)
    {
        await Open("control");
        for (int m = 1; m <= 11; m++) await Step(m);
        var before = State();
        var slot = Checkpoint("december");
        var jan = await Step(12);
        var feb = await Step(13);
        Checkpoint("february");
        foreach (var test in new[] { "reload", "KernelAfterFinanceProbe", "KernelAfterChronicleProbe" })
        {
            await Open(test, slot, 11); State(before);
            if (test != "reload") await Fault(test, before);
            await Step(12, jan); await Step(13, feb);
        }
        using var doc = SaveFileIO.Read(slot);
        var old = JsonNode.Parse(doc.RootElement.GetRawText());
        void Witness(JsonNode parent, string key, JsonNode replacement)
        {
            Check(IndustryReplayWorld.Hash(old.ToJsonString()) == before, "unstable witness baseline");
            var original = parent[key];
            parent[key] = replacement;
            string altered = IndustryReplayWorld.Hash(old.ToJsonString());
            Log("sensitivity", new { key, before, altered });
            Check(altered != before, "ignored " + key);
            parent[key] = original;
            Check(IndustryReplayWorld.Hash(old.ToJsonString()) == before, "witness restoration failed");
        }
        Witness(old["employees"][0], "name", "Changed founder");
        Witness(old["room"]["StudioBenefits"], "Month", -1);
        Witness(old["room"]["StudioBenefits"], "Through", 0);
        var witness = old["industryCampaign"]["Chronicle"]["ObservedMonth"];
        Check(witness.GetValue<int>() == 11, "archive not posted");
        old["industryCampaign"]["Chronicle"]["ObservedMonth"] = 10;
        Check(IndustryReplayWorld.Hash(old.ToJsonString()) != before, "archive watermark not hashed");
        old["industryCampaign"]["Chronicle"]["ObservedMonth"] = 11;
        Check(IndustryReplayWorld.Hash(old.ToJsonString()) == before, "unstable checkpoint projection");
        foreach (var path in paths)
        {
            var parts = path.Split('.');
            var parent = old["industryCampaign"];
            foreach (var part in parts[..^1]) parent = parent[part];
            Check(parent.AsObject().Remove(parts[^1]), "missing migration fixture " + path);
            Log("omitted", new { path });
        }
        string legacy = Path.Combine(profile, "legacy.json");
        SaveFileIO.WriteAtomic(legacy, old.ToJsonString());
        await Open("legacy", legacy, 11);
        if (paths.Contains("Chronicle")) Check(game.IndustryChronicleEntries().Count == 0, "legacy archive invented history");
        var migrated = State();
        var rewritten = Checkpoint("upgraded");
        var next = await Step(12);
        await Open("upgraded", rewritten, 11); State(migrated); await Step(12, next);
    }
}
#endif
