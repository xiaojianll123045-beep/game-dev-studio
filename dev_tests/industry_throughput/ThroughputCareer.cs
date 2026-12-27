#if DEBUG
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

public partial class ThroughputCareer : Node
{
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    public override async void _Ready()
    {
        try
        {
            CheckMonthlyLookups();
            var args = OS.GetCmdlineUserArgs();
            string output = args[0];
            bool reference = args[1] == "player";
            int warmup = int.Parse(args[2]), count = int.Parse(args[3]);
            for (int index = -warmup; index < count; index++)
            {
#if INDUSTRY_PROFILE
                CareerPhase.Reset();
#endif
                await RunCareer(output, reference, index);
            }
            GetTree().Quit();
        }
        catch (Exception e) { GD.PrintErr("THROUGHPUT_FAIL " + e); GetTree().Quit(1); }
    }

    private static void CheckMonthlyLookups()
    {
        static void Require(bool condition, string scenario)
        {
            if (!condition) throw new InvalidOperationException("Month lookup regression: " + scenario);
        }

        var first = new AIStudio { Name = "A", FoundedMonth = 1 };
        var second = new AIStudio { Name = "A", FoundedMonth = 2 };
        var studios = new List<AIStudio> { first, second };
        int identityReads = 0;
        var names = new MonthLookup<AIStudio, string>(studio => { identityReads++; return studio.Name; },
            StringComparer.Ordinal, studio => studio.ObserveLookupIdentity());
        AIStudio OperatingByName(string name) => names.Find(studios, name, AIStudio.LookupIdentityVersion, studio => studio.IsOperating);
        for (int i = 0; i < 5; i++) Require(OperatingByName("A") == first, "stable ordering");
        int readsBeforeHit = identityReads;
        Require(OperatingByName("A") == first && identityReads == readsBeforeHit, "cached hit skips identity scan");
        first.IsAcquired = true;
        Require(OperatingByName("A") == second, "live activity selects next operating match");
        first.IsAcquired = false;
        Require(OperatingByName("A") == first, "live activity restores first match");
        first.Name = "B";
        Require(OperatingByName("A") == second && OperatingByName("B") == first, "in-place rename");
        studios.Remove(first);
        Require(OperatingByName("B") == null, "retirement");
        studios = [first];
        Require(OperatingByName("B") == first && OperatingByName("A") == null, "restored roster");

        var ids = new MonthLookup<AIStudio, string>(CompetitorAI.IndustryStudioId, StringComparer.Ordinal, studio => studio.ObserveLookupIdentity());
        string earlyId = CompetitorAI.IndustryStudioId(first);
        for (int i = 0; i < 3; i++) Require(ids.Find(studios, earlyId, AIStudio.LookupIdentityVersion) == first, "founding identity");
        first.FoundedMonth++;
        Require(ids.Find(studios, earlyId, AIStudio.LookupIdentityVersion) == null &&
                ids.Find(studios, CompetitorAI.IndustryStudioId(first), AIStudio.LookupIdentityVersion) == first, "founding correction");

        var firm = new IndustryRivalFirm { Name = "Maker" };
        var firms = new List<IndustryRivalFirm> { firm };
        var makers = new MonthLookup<IndustryRivalFirm, string>(row => row.Name, StringComparer.Ordinal, row => row.ObserveLookupIdentity());
        IndustryRivalFirm Maker(string name) => makers.Find(firms, name, IndustryRivalFirm.LookupIdentityVersion);
        for (int i = 0; i < 3; i++) Require(Maker("Maker") == firm, "maker identity");
        var retired = new IndustryRivalFirm { Name = "Maker" };
        firms[0] = retired;
        for (int i = 0; i < 3; i++) Require(Maker("Maker") == retired, "archive replaces the same maker slot");
        retired.Name = "Archive";
        Require(Maker("Maker") == null && Maker("Archive") == retired, "maker rename");

        var release = new SoftwareRelease();
        var product = new RivalSoftwareProduct(earlyId, release);
        var library = new List<RivalSoftwareProduct> { product };
        var products = new MonthLookup<RivalSoftwareProduct, SoftwareRelease>(row => row.Release, ReferenceEqualityComparer.Instance);
        for (int i = 0; i < 3; i++) Require(products.Find(library, release) == product, "release identity");
        var bought = product with { CompanyId = CompetitorAI.IndustryStudioId(second) };
        library[0] = bought;
        Require(ReferenceEquals(products.Find(library, release), bought), "court transfer replaces the same slot");
        library.Clear();
        Require(products.Find(library, release) == null, "player acquisition removes rival release");

        var aliases = new MonthLookup<AIStudio, string>(studio => studio.Name, StringComparer.Ordinal,
            aliases: studio => studio == first ? [second.Name, "42"] : ["43"]);
        studios = [first, second];
        AIStudio ByAlias(string id) => aliases.Find(studios, id, eligible: studio => studio.IsOperating);
        for (int i = 0; i < 5; i++) Require(ByAlias("A") == first, "earlier alias takes priority over later name");
        Require(ByAlias("42") == first && ByAlias("43") == second, "numeric aliases");
        first.IsAcquired = true;
        Require(ByAlias("A") == second && ByAlias("42") == null, "aliases check live activity");
    }

    private async Task RunCareer(string output, bool reference, int index)
    {
        const string slot = "user://throughput-origin.json";
        GlobalSettings.EnsureLoaded();
#if INDUSTRY_STEP6
        ulong baseSeed = ulong.Parse(OS.GetCmdlineUserArgs()[4]);
        ulong seed = checked(baseSeed + (ulong)Math.Max(0, index));
        GlobalSettings.Language = 1;
        Loc.Init();
        GlobalSettings.IndustryCareerStarted = true;
        GlobalSettings.NewGame = true;
        GlobalSettings.LoadGame = false;
        GlobalSettings.CustomSavePath = "";
        StudioSaveLibrary.ActivePath = null;
        StepSixMeter.Reset();
#else
        const ulong seed = 198001;
        GlobalSettings.NewGame = false;
        GlobalSettings.LoadGame = true;
        GlobalSettings.CustomSavePath = StudioSaveLibrary.ActivePath = slot;
#endif
        GlobalSettings.TutorialCompleted = true;
        GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.AutoSaveEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
#if !INDUSTRY_STEP6
        File.Copy(Path.Combine(output, "origin.json"), ProjectSettings.GlobalizePath(slot), true);
#endif
        GD.Seed(seed);
        var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        if (!reference) game.EnableIndustryHeadless();
        game.SetIndustryReplaySeed(seed);
#if INDUSTRY_STEP6
        game.Founder.HasCreated = true;
#endif
        game.Paused = true;
        await Frame();
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        for (int i = 0; i < 180 && game.Engines.Count == 0; i++) await Frame();
        if (!game.HasStudioClock || game.GameMonth != 0 || game.Engines.Count == 0) throw new Exception("Origin load failed");
        game.Paused = true;
        game.CloseAll();
        Loc.SetLang(1);
        game.ResMgr.SetCashDuringPlay(100000000, "cash_adjustment");
#if INDUSTRY_STEP6
        if (game.ReplayStreams?.Seed != seed) throw new Exception("Career seed was replaced");
#endif
        var crew = game.GetNode<EmployeeManager>("EmployeeManager");
        var playerClose = typeof(GameManager).GetMethod("OnMonthEnd", BindingFlags.Instance | BindingFlags.NonPublic).CreateDelegate<Action>(game);
        bool trace = System.Environment.GetEnvironmentVariable("CAREER_TRACE") == "1";
        void Trace(int month)
        {
            if (!trace) return;
            string data = (string)typeof(GameManager).GetMethod("BuildSaveJson", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(game,null);
            File.WriteAllBytes(Path.Combine(output,$"trace-{index}-{month}.json"), IndustryReplayWorld.Canonical(data));
        }
        Trace(0);
        var cash = new double[600];
#if INDUSTRY_STEP6
        int peakRelations = 0, peakFirms = 0;
        bool playerBid = false;
#endif
#if INDUSTRY_TIER1_ASSERT
        var audit = new TierOneCheckMeter();
        bool checkObserver = System.Environment.GetEnvironmentVariable("CAREER_CHECK_OBSERVER") == "1";
        byte[] ObserverState() => IndustryReplayWorld.Canonical((string)typeof(GameManager)
            .GetMethod("BuildSaveJson", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(game, null));
#endif
        long tickTime = 0;
        long start = Stopwatch.GetTimestamp();
        for (int month = 1; month <= 600; month++)
        {
            if (month == 480 && !crew.HireEmployee(crew.GenerateRecruit())) throw new Exception("Month 480 hire failed");
#if INDUSTRY_STEP6
            if (!playerBid && game.IndustryYear >= 1986) playerBid = game.StepSixEquipmentBid();
            StepSixMeter.BeginMonth();
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
#endif
            long t = Stopwatch.GetTimestamp();
            if (reference) { game.MonthProgress = 0; playerClose(); }
            else game.CloseIndustryHeadlessMonth();
            tickTime += Stopwatch.GetTimestamp() - t;
#if INDUSTRY_STEP6
            StepSixMeter.EndMonth(GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
            var coverage = game.StepSixCoverage();
            peakRelations = Math.Max(peakRelations,coverage.Relations);
            peakFirms = Math.Max(peakFirms,coverage.Firms);
#endif
            if (game.GameMonth != month || game.Kernel.Month != month || game.KernelLastStatement.Month != month || !game.HasStudioClock)
                throw new Exception($"Career stopped at month {month}");
#if INDUSTRY_TIER1_ASSERT
            byte[] before = checkObserver && month is 1 or 12 or 600 ? ObserverState() : null;
            audit.Check(game, seed, output);
            if (month == 600) audit.Check(game, seed, output, terminal: true);
            if (before != null && !before.AsSpan().SequenceEqual(ObserverState()))
                throw new Exception($"Assertion changed saved state at seed {seed}, month {month}");
#endif
            if (trace && month is 1 or 12 or 600) Trace(month);
            cash[month - 1] = game.ResMgr.Money;
            if (month % 12 == 0)
            {
                game.CloseAll();
                await Frame();

            }
        }
        var seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
        if (!reference && game.FindChildren("*", "Control", true, false).Count != 0)
            throw new Exception("Headless game created a Control: " + string.Join(",",game.FindChildren("*", "Control",true,false).Select(n=>n.GetPath())));
        var raw = (string)typeof(GameManager).GetMethod("BuildSaveJson",BindingFlags.Instance | BindingFlags.NonPublic).Invoke(game,null);
        var canonical = IndustryReplayWorld.Canonical(raw);
        if (System.Environment.GetEnvironmentVariable("CAREER_TRACE") == "1") File.WriteAllBytes(Path.Combine(output,"canonical.json"),canonical);
        string world = Convert.ToHexString(SHA256.HashData(canonical));
        string cashHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(cash)));
        GD.Print("THROUGHPUT " + JsonSerializer.Serialize(new { index, months=game.GameMonth, seconds, tickUs=tickTime*1e6/Stopwatch.Frequency/600,
#if INDUSTRY_STEP6
            seed, step6=StepSixMeter.Snapshot(canonical,seed,peakRelations,peakFirms,playerBid),
#endif
#if INDUSTRY_TIER1_ASSERT
            tier1=audit.Snapshot(), observerChecked=checkObserver,
#endif
            cash=cash[^1], world, cashHash, stages=PhaseResults() }));
        GetTree().CurrentScene = this;
        game.QueueFree();
        await Frame();
        await Frame();
    }

    private static object PhaseResults()
    {
#if INDUSTRY_PROFILE
        return CareerPhase.Snapshot();
#else
        return null;
#endif
    }
}
#endif
