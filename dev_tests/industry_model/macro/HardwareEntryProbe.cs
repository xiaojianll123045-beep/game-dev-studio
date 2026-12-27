#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Text.Json;

public partial class HardwareEntryProbe : Node
{
    private static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }

    public override async void _Ready()
    {
        try {
            Check(OS.GetEnvironment("GDT_QA_NO_STEAM") == "1" && SteamManager.QaIsolationActive &&
                !SteamManager.Initialized && DisplayServer.GetName() == "headless", "isolated headless QA only");
            var args = OS.GetCmdlineUserArgs();
            if (args.Length > 0 && args[0] == "entry-replay") {
                await ReplayEntry(args);
                GetTree().Quit();
                return;
            }
            foreach (var (performance, experience, expected) in new (int, int, double)[] {
                (0, 0, 0), (150, 325, .005), (300, 650, .01),
                (600, 1300, .011), (3000, 6500, .019),
                (0, 940500, .999), (0, 941450, 1), (int.MaxValue, int.MaxValue, 1)
            }) {
                double reach = GameManager.RegionalHardwareNewBuyerReach(performance, experience);
                Check(reach is >= 0 and <= 1 && Math.Abs(reach - expected) <= 1e-12,
                    $"shared regional hardware reach: {performance}+{experience} expected {expected}, got {reach}");
            }
            GD.Print("HARDWARE_ENTRY_SHARED_REACH_PASS");
            var attempts = Enumerable.Range(1, 72).Select(month => GameManager.MonthlyVentureAttempts(2025, month)).ToArray();
            Check(attempts.Distinct().Order().SequenceEqual(new[] { 1, 2, 3 }) &&
                attempts.SequenceEqual(Enumerable.Range(1, 72).Select(month => GameManager.MonthlyVentureAttempts(2025, month))),
                "monthly independent draws must replay and produce all three counts");
            Check(GameManager.CanUseMonthlyVenturePool(12, 12, 1980, 1980, 1980) &&
                !GameManager.CanUseMonthlyVenturePool(13, 12, 1981, 1980, 1980) &&
                !GameManager.CanUseMonthlyVenturePool(12, 15, 1980, 1981, 1981), "monthly orders cannot roll or replace an annual pool");
            var early = new OpeningUserFact(100, "estimate", 1980, "NA", "users", [], null, null);
            var late = early with { Value = 200, ReferenceYear = 1990 };
            Check(GameManager.VentureAudienceWeight(early with { Value = 400 }, early) == 1 &&
                GameManager.VentureAudienceWeight(late, early) > 1 &&
                GameManager.VentureAudienceWeight(late with { MethodId = "other" }, early) == 1,
                "repeat annual anchors or different methods must not add user growth");
            var legacyVenture = System.Text.Json.JsonSerializer.Deserialize<CompetitorVentureOrder>(
                "{\"InvestorId\":-1,\"Sector\":1,\"SignedMonth\":12,\"Capital\":10000,\"HardwareRegion\":\"NA\"}");
            Check(legacyVenture is { MonthlyFunding: false, GameRegion: null, HardwareRegion: "NA" } &&
                !System.Text.Json.JsonSerializer.Serialize(legacyVenture).Contains("MonthlyFunding", StringComparison.Ordinal),
                "old pending hardware order acquired monthly fields");
            GD.Print("DYNAMIC_VENTURE_RULES_PASS");
            int units = HardwareEntryEconomics.BatchUnits(40, 0, 35, 30);
            var exact = HardwareEntryEconomics.Assess(units, 1200, 400, 1000, 800, 2, 4600);
            Check(units == 30 && exact.Viable && exact.Cash == 4600 && exact.Surplus == 800, "exact whole-batch cash threshold");
            Check(!HardwareEntryEconomics.Assess(units, 1200, 400, 1000, 800, 2, 4599.99m).Viable, "insufficient capital");
            Check(!HardwareEntryEconomics.Assess(HardwareEntryEconomics.BatchUnits(40, 0, 35, 0), 1200, 400, 1000, 800, 2, 99999).Viable,
                "no available production");
            Check(HardwareEntryEconomics.StressDemand(1) == 0 && HardwareEntryEconomics.StressDemand(40) == 30, "lender haircut boundary");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = Array.IndexOf(Loc.LangNames, "en");
            Loc.Init(); Loc.SetLang(GlobalSettings.Language);
            GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GD.Seed(2025);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.SetIndustryReplaySeed(2025);
            game.Founder.HasCreated = true;
            game.Founder.Name = "Hardware Entry QA";
            game.Paused = true;
            var tree = GetTree();
            // Match JointCareer: the probe's _Ready runs while the root is still attaching children.
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            tree.Root.AddChild(game);
            Check(game.GetParent() == tree.Root && game.IsInsideTree(), "career scene did not attach to the root");
            tree.CurrentScene = game;
            bool CareerReady() => game.HasStudioClock && game.Engines.Count > 0 && game.GameMonth == 0 &&
                game.ReplayStreams?.Seed == 2025UL && game.UiLayer?.FindChild("ToggleTime", true, false) != null &&
                game.GetNodeOrNull<TutorialManager>("TutorialManager") != null;
            for (int i = 0; i < 300 && !CareerReady(); i++)
                await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            Check(tree.CurrentScene == game && CareerReady(), "career clock, replay stream, UI or tutorial failed to initialize");
            game.GetNode<TutorialManager>("TutorialManager").SkipAll();
            game.ControlDismissTutorial(); game.CloseAll(); game.Paused = true;
            game.ResMgr.SetCashDuringPlay(100_000_000, "cash_adjustment");
            WorldEconomy.MonthClose signingService = null;
            for (int m = 1; m <= 3; m++) {
                Check(game.StepIndustryMonth() && game.GameMonth == m, "month step failed");
                if (m == 2) signingService = game.ProbePublishedHardwareService();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            game.ProbeHardwareVenture(signingService);
            WorldEconomy.Voucher regionalReceipt = null;
            game.KernelAfterFinanceProbe = () => {
                Check(regionalReceipt == null, "regional purchase callback repeated");
                regionalReceipt = game.ProbeHardwareRegionalPurchase();
            };
            try { Check(game.StepIndustryMonth() && game.GameMonth == 5 && regionalReceipt != null && game.ProbePublishedRegionalPurchase(regionalReceipt), "regional purchase month or callback failed"); }
            finally { game.KernelAfterFinanceProbe = null; }
            game.ProbeHardwareFounderAdmission();
            GD.Print("HARDWARE_ENTRY_PASS");
            SoundManager.QuitWithAudio(game);
        } catch (Exception error) { GD.PrintErr("HARDWARE_ENTRY_FAIL " + error); GetTree().Quit(1); }
    }

    private const string EntrySlot = "user://hardware-entry-replay.json";
    private static string EntrySha(string path) {
        using var stream = System.IO.File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private async Task ReplayEntry(string[] args)
    {
        // entry-replay <input> <sha> <worldHash> <output> <seed> <from> <through> [<region> <person> <wageCap>]
        Check(args.Length is 8 or 11, "entry-replay requires input, SHA, world hash, output, seed, from and through; optional region/person/wageCap");
        Check(OS.GetEnvironment("GDT_HARDWARE_ENTRY_TRACE") == "1", "entry-replay requires the production admission trace");
        var input = Path.GetFullPath(args[1]);
        var root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot/qa-entry"));
        var output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[4]));
        string relative = Path.GetRelativePath(root, output);
        Check(!Path.IsPathRooted(relative) && relative != "." && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
            !relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal),
            "entry output must be under .godot/qa-entry");
        var destination = new DirectoryInfo(output);
        for (var directory = destination; directory != null; directory = directory.Parent) {
            FileAttributes attributes;
            try { attributes = System.IO.File.GetAttributes(directory.FullName); }
            catch (FileNotFoundException) { continue; }
            catch (DirectoryNotFoundException) { continue; }
            Check((attributes & FileAttributes.ReparsePoint) == 0, "entry output path contains a reparse point");
            Check(directory != destination && (attributes & FileAttributes.Directory) != 0,
                "entry output must be new and its existing parents must be directories");
        }
        var seed = ulong.Parse(args[5], CultureInfo.InvariantCulture);
        int from = int.Parse(args[6], CultureInfo.InvariantCulture), through = int.Parse(args[7], CultureInfo.InvariantCulture);
        Check(from >= 1 && through >= from && through <= 552 &&
            (args.Length == 8 || through > from && (from + 1) % 3 == 0), "invalid entry replay range");
        string inputSha = EntrySha(input);
        Check(inputSha.Equals(args[2], StringComparison.OrdinalIgnoreCase), "entry checkpoint SHA mismatch");
        string slot = ProjectSettings.GlobalizePath(EntrySlot);
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = 1;
        Loc.Init();
        Directory.CreateDirectory(Path.GetDirectoryName(slot));
        System.IO.File.Copy(input, slot);
        Check(SaveFileIO.Inspect(EntrySlot, out _, out bool draft) && !draft, "entry checkpoint is not a complete career");
        GlobalSettings.NewGame = false;
        GlobalSettings.LoadGame = true;
        GlobalSettings.SaveSlot = 1;
        GlobalSettings.CustomSavePath = EntrySlot;
        StudioSaveLibrary.ActivePath = EntrySlot;
        GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
        GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.EnableIndustryHeadless();
        game.Founder.HasCreated = false;
        game.Paused = true;
        var tree = GetTree();
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        tree.Root.AddChild(game);
        tree.CurrentScene = game;
        // Data-only HUD initialization does not construct the desktop's ToggleTime button.
        bool Ready() => game.Engines.Count > 0 && game.HasIndustryCampaign && game.ReplayStreams != null;
        for (int i = 0; i < 300 && !Ready(); ++i) await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        bool industry = game.HasIndustryCampaign;
        int? epoch = industry ? game.CalendarYearAt(0) : null;
        int? kernelMonth = industry ? game.Kernel.Month : null;
        ulong? loadedSeed = game.ReplayStreams?.Seed;
        GD.Print("HARDWARE_ENTRY_REPLAY_LOAD " + JsonSerializer.Serialize(new {
            IndustryCareer = industry, Epoch = epoch, HasClock = game.HasStudioClock, Engines = game.Engines.Count,
            Month = game.GameMonth, KernelMonth = kernelMonth, ExpectedMonth = from, Seed = loadedSeed, ExpectedSeed = seed, InputSha = inputSha
        }));
        Check(industry && epoch == 1980 && game.Engines.Count > 0, "entry checkpoint did not restore a 1980 industry career");
        Check(game.GameMonth == from && kernelMonth == from, "entry checkpoint month or kernel month mismatch");
        Check(loadedSeed == seed, "entry checkpoint replay seed mismatch");
        Check(game.HasStudioClock, "entry checkpoint has no active studio clock");
        game.SetProcess(false);
        game.Paused = true;
        string worldHash = game.IndustryWorldHash();
        Check(worldHash.Equals(args[3], StringComparison.OrdinalIgnoreCase),
            $"entry checkpoint world hash mismatch: expected {args[3]}, actual {worldHash}");
        if (through == from) {
            var positions = game.ReplayStreams.Positions.ToArray();
            game.PrintHardwareEntryBoundary();
            Check(game.GameMonth == from && game.Kernel.Month == from, "boundary appraisal advanced a month clock");
            var replay = game.ReplayStreams;
            Check(replay != null && replay.Seed == seed && replay.Positions.Count == positions.Length &&
                positions.All(p => replay.Positions.TryGetValue(p.Key, out ulong position) && position == p.Value),
                "boundary appraisal changed named replay streams");
            string after = game.IndustryWorldHash();
            Check(after == worldHash, "boundary appraisal changed the world");
            Check(EntrySha(input).Equals(inputSha, StringComparison.OrdinalIgnoreCase), "entry replay input changed");
            GD.Print("HARDWARE_ENTRY_BOUNDARY_END " + JsonSerializer.Serialize(new {
                Month = game.GameMonth, KernelMonth = game.Kernel.Month, Seed = seed, NamedStreamsUnchanged = true,
                InputSha = inputSha, BeforeWorldHash = worldHash, AfterWorldHash = after
            }));
            return;
        }
        Directory.CreateDirectory(output);
        GD.Print("HARDWARE_ENTRY_REPLAY_START " + JsonSerializer.Serialize(new { seed, from, through, inputSha, worldHash, Policy = "idle-v1" }));
        game.ReplayHardwareEntry(through, output, EntrySlot, args.Length == 11 ? args[8] : null,
            args.Length == 11 ? long.Parse(args[9], CultureInfo.InvariantCulture) : 0,
            args.Length == 11 ? int.Parse(args[10], CultureInfo.InvariantCulture) : 0);
        Check(EntrySha(input).Equals(inputSha, StringComparison.OrdinalIgnoreCase), "entry replay input changed");
    }
}

public partial class GameManager
{
    private const string EntryVentureSource = "external-venture/hardware";

    private object ProbeEntryFunding(CompetitorLegalCompany company)
    {
        var paid = company.CashBook?.Vouchers.Where(v => v.Kind == StudioCashKind.PaidIn && v.Source == EntryVentureSource).ToArray();
        if (paid is not { Length: 1 } || paid[0].ExactAmount is not decimal exact ||
            exact != (decimal)company.Funding.Cash || paid[0].Month != company.Funding.Month)
            throw new InvalidOperationException("missing, repeated or inexact hardware venture paid-in");
        return new { company.Id, company.Name, company.Founded, Region = company.RegisteredOffice?.Region, company.Funding,
            PaidIn = paid[0], Wallet = RivalStudio(company.Name)?.Wallet.Available };
    }

    private string ProbeEntryCheckpoint(string output, string slot)
    {
        string hash = IndustryWorldHash();
        if (!SaveGame(slot) || !SaveFileIO.Inspect(slot, out _, out bool draft) || draft || IndustryWorldHash() != hash)
            throw new InvalidOperationException("entry checkpoint save failed or changed the world");
        string file = Path.Combine(output, FormattableString.Invariant($"entry-{GameMonth:D3}.json"));
        System.IO.File.Copy(ProjectSettings.GlobalizePath(slot), file);
        GD.Print("HARDWARE_ENTRY_REPLAY_CHECKPOINT " + JsonSerializer.Serialize(new { GameMonth, File = file, Hash = hash,
            Sha = Convert.ToHexString(SHA256.HashData(System.IO.File.ReadAllBytes(file))) }));
        return hash;
    }

    private object[] ProbeEntryOffers(string region, long personId, int cap)
    {
        var p = Recruitment.ActiveJobseekers(GameMonth).SingleOrDefault(x => x.Id == personId);
        if (p == null || p.Domain != TalentMarketDomain.Hardware || CareerApplicantRegion(p) != region || HomeRegion != region ||
            _roomMgr.FreeWorkstations == 0 || cap <= 0 || _res.Money < (long)cap + TalentMarket.PostingFee + TalentMarket.OfferFee)
            return [];
        int attraction = MarketAttraction(p.Domain, cap), market = MarketWage(p);
        if (market <= 0 || attraction < 30 + 10 * (p.Rank / 3)) return [];
        var job = Recruitment.Post(TalentMarket.Player, p.Domain, p.Rank, p.Rank, 1, cap, attraction, GameMonth, PayMarketFee);
        if (job == null) return [];
        int wage = Math.Max(1, Recruitment.QuoteOffer(job, p, market));
        var offer = wage <= cap ? Recruitment.Offer(job.Id, p.Id, wage, market, GameMonth, PayMarketFee, CurrentRegionalWageIndex(HomeRegion)) : null;
        if (offer?.State != TalentOfferState.Ready) {
            Recruitment.CancelJob(job.Id, TalentMarket.Player);
            return [];
        }
        return [new { Person = p.Id, p.LastOffer, p.Salary, cap, ActualWage = offer.Salary, offer.Month, offer.VacancyId }];
    }

    internal void ReplayHardwareEntry(int through, string output, string slot, string region, long personId, int wageCap)
    {
        int from = GameMonth;
        int traces = 0, signed = 0;
        bool[] phases = new bool[3];
        int venture = (int)CompanyEquityRound.Venture;
        CompetitorVentureOrder[] due = [];
        int poolYear = 0;
        decimal spent = 0;
        object[] Funding(int month) {
            int source = Industry.CompanyRegister.Find(EntryVentureSource);
            return source < 0 ? [] : Population.Active.Where(c => c.Funding is {} f && f.InvestorId == source &&
                f.Month == month && c.Tier == CompetitorTier.Full && c.RegisteredOffice != null &&
                c.Divisions.Any(d => d.Kind == EmpireKind.Hardware)).Select(ProbeEntryFunding).ToArray();
        }
        void Evidence(string kind, object value) => GD.Print("HARDWARE_ENTRY_REPLAY_" + kind + " " + JsonSerializer.Serialize(value));
        void Phase(MonthClosePhase phase)
        {
            switch (phase) {
                case MonthClosePhase.ResearchProgress:
                    phases[0] = true;
                    if (due.Length == 0) return;
                    var paid = Funding(GameMonth);
                    var today = Population.Active.Where(c => c.Funding?.Month == GameMonth).Select(c => new { c.Id, c.RegisteredOffice, c.Funding }).ToArray();
                    int investor = Industry.CompanyRegister.Find(EntryVentureSource);
                    foreach (var company in Population.Active.Where(c => c.Funding?.InvestorId == investor && c.Funding.Month == GameMonth &&
                        c.RegisteredOffice != null && c.Tier == CompetitorTier.Full && c.Divisions.Any(d => d.Kind == EmpireKind.Hardware))) {
                        if (company.Founded != GameMonth || due.Count(o => o.HardwareRegion == company.RegisteredOffice.Region &&
                            o.Capital == company.Funding.Cash && o.InvestorId == -1 && o.Sector == 1) != 1)
                            throw new InvalidOperationException("new company does not match one signed regional venture");
                    }
                    Evidence("AFTER_MACRO", new { GameMonth, due, paid, today, Queue = Population.VentureOrders.ToArray(),
                        BeforeYear = poolYear, AfterYear = Industry.F22EquityPoolYear, BeforeSpent = spent,
                        AfterSpent = Industry.F22EquityPoolSpent[venture],
                        SameYearDelta = poolYear == Industry.F22EquityPoolYear ? Industry.F22EquityPoolSpent[venture] - spent : (decimal?)null });
                    if (Population.VentureOrders.Any(o => due.Contains(o)))
                        throw new InvalidOperationException("existing venture order survived normal next-month consumption");
                    return;
                case MonthClosePhase.RivalSettlement:
                    if (GameMonth % 3 != 0) return;
                    phases[1] = true;
                    traces++;
                    var orders = Population.VentureOrders.Where(o => o.SignedMonth == GameMonth && o.HardwareRegion != null).ToArray();
                    signed += orders.Length;
                    var appraisals = HardwareVentureCandidates(GameMonth).ToDictionary(c => c.Analysis.Region, StringComparer.Ordinal);
                    var rows = OpeningRegionalRules.Regions.Select(area => {
                        var c = appraisals.GetValueOrDefault(area.Id);
                        var a = c?.Analysis;
                        var reasons = new List<string>();
                        if (a == null) reasons.Add("no_appraisal");
                        if (a != null) {
                            if (a.Founders < PopRules.Founders) reasons.Add("founders");
                            if (a.ReachableEstimate <= a.AlternativeSupply) reasons.Add("demand_after_alternatives");
                            if (a.AssemblyCapacity == a.Capacity) reasons.Add("assembly_limit");
                            if (a.FoundryCapacity == a.Capacity) reasons.Add("foundry_limit");
                            if (a.BatchUnits > 0 && a.MonthlySurplus <= 0) reasons.Add("surplus");
                            if (a.BatchUnits > 0 && a.PaybackHeadroom < 0) reasons.Add("payback");
                            if (a.StartupCash > a.Capital) reasons.Add("capital");
                            if (HasUnlaunchedHardwareVenture(area.Id)) reasons.Add("cooldown");
                            if (a.Viable && orders.All(o => o.HardwareRegion != area.Id)) reasons.Add("viable_without_order");
                        }
                        return new { area.Id, Appraisal = a, Reasons = reasons, Candidates = c?.People.Select(p => new { p.Id, p.LastOffer, p.Salary }).ToArray() };
                    }).ToArray();
                    Evidence("QUARTER", new { GameMonth, StageEvidence = "post_rival_settlement", orders, rows });
                    return;
                case MonthClosePhase.TalentMarket:
                    if (GameMonth % 3 != 0) return;
                    phases[2] = true;
                    Evidence("TALENT", new { GameMonth, Person = personId,
                        Pending = Recruitment.Pending.Where(h => h.SignedMonth == GameMonth).Select(h => new { h.Company, h.Person.Id, h.Person.Salary, h.SignedMonth, h.StartMonth }).ToArray(),
                        PersonStillAvailable = personId > 0 && Recruitment.ActiveJobseekers(GameMonth).Any(p => p.Id == personId),
                        RecruitedByPlayer = personId > 0 && _empMgr.Employees.Any(e => e.Hr.MarketPersonId == personId) });
                    return;
            }
        }
        Evidence("OPENING_CANDIDATES", new { GameMonth,
            People = Recruitment.ActiveJobseekers(GameMonth).Where(p => p.Domain == TalentMarketDomain.Hardware)
                .OrderBy(p => p.Id).Select(p => new { p.Id, p.LastOffer, p.Salary, Region = CareerApplicantRegion(p) }).ToArray() });
        if (region != null) {
            var offer = ProbeEntryOffers(region, personId, wageCap);
            Evidence("OFFER", new { GameMonth, region, personId, offer });
            if (offer.Length == 0) {
                Evidence("END", new { GameMonth, Status = "NO_ELIGIBLE_OFFER" });
                return;
            }
        }
        StudioMonthPhaseCompleted += Phase;
        try {
            for (int month = from + 1; month <= through; ++month) {
                if (month % 3 == 0 && (GameMonth != from || region == null)) ProbeEntryCheckpoint(output, slot);
                due = Population.VentureOrders.Where(o => o.HardwareRegion != null && o.SignedMonth == month - 1).ToArray();
                poolYear = Industry.F22EquityPoolYear;
                spent = Industry.F22EquityPoolSpent[venture];
                Array.Clear(phases);
                if (!StepIndustryMonth() || GameMonth != month || Kernel.Month != month || Industry.LastMonth != month || !phases[0] ||
                    month % 3 == 0 && (!phases[1] || !phases[2]))
                    throw new InvalidOperationException("incomplete entry replay monthly close");
                int source = Industry.CompanyRegister.Find(EntryVentureSource);
                object[] funding = source < 0 ? [] : Population.Active.Where(c => c.Funding?.InvestorId == source && c.Tier == CompetitorTier.Full && c.RegisteredOffice != null &&
                    c.Divisions.Any(d => d.Kind == EmpireKind.Hardware)).Select(ProbeEntryFunding).ToArray();
                Evidence("CLOSE", new { GameMonth, Hash = IndustryWorldHash(), funding, PoolYear = Industry.F22EquityPoolYear,
                    VentureSpent = Industry.F22EquityPoolSpent[venture], Queue = Population.VentureOrders.ToArray() });
                if (due.Length > 0 && month != through && (month + 1) % 3 != 0) ProbeEntryCheckpoint(output, slot);
            }
            string endHash = ProbeEntryCheckpoint(output, slot);
            Evidence("END", new { GameMonth, Hash = endHash, Quarters = traces, Signed = signed,
                Status = signed == 0 ? "NO_SIGNING_IN_SEGMENT" : "SIGNED_IN_SEGMENT" });
        } finally { StudioMonthPhaseCompleted -= Phase; }
    }

    internal bool ProbePublishedRegionalPurchase(WorldEconomy.Voucher receipt) =>
        EBook.Published is {} published && published.Applied.Count(v => v == receipt) == 1;

    internal WorldEconomy.Voucher ProbeHardwareRegionalPurchase()
    {
        static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
        var opening = WorldOpening.For(1980);
        var previousOpening = _opening;
        if (OpeningSnapshot == null)
            _opening = new(1980, "NA", opening.Area("NA").StandardCash, opening.Area("NA").StandardCash) { Snapshot = opening };
        try {
            var prototype = new IndustryRivalFirm { Name = HardwareTrialSku, Type = "silicon", Asset = "hardware",
                ModelQuarter = RivalQuarter, Sdk = .65, EntrantKey = 2 };
            var board = RivalReferenceBlueprint(prototype) with { Asic = false, Chiplet = false, Binning = false,
                Price = IndustryHardwareDesign.Envelope(IndustryDevice.Home).Price };
            var quote = RivalBoardQuote(prototype, board);
            var product = new IndustryHardwareProduct { Blueprint = board };
            const int units = 2;
            int process = B08FoundryLane(product, FoundryProcess(board));
            double load = process == 0 ? 1 : B08FoundryLoad(quote.Foundry);
            var supplier = RegionalFoundries().Where(f => f.Region != "AU" &&
                B08RemainingSpotUnits(f, GameMonth, process, load) >= units).OrderBy(f => f.Id, StringComparer.Ordinal).FirstOrDefault();
            Check(supplier != null && quote.Foundry is { GoodPerWafer: > 0 }, "no eligible supplier for two-unit import comparison");
            var na = opening.Area("NA");
            var au = opening.Area("AU");
            var quoteNa = ApplyHardwareEntryOpeningSupply(quote, na);
            var quoteAu = ApplyHardwareEntryOpeningSupply(quote, au);
            Check(quoteNa == quote && ApplyHardwareEntryOpeningSupply(quote, null) == quote &&
                au.ChipCostFactor == 1.18 && quoteAu.FoundryInvoice == quote.FoundryInvoice * 1.18 &&
                quoteAu.OutsourcedBom == quote.OutsourcedBom * 1.18, "opening premium must apply once, before currency and charges");
            var batchNa = QuoteHardwareEntryBatch(product, supplier, quoteNa, "NA", na, units);
            var batchAu = QuoteHardwareEntryBatch(product, supplier, quoteAu, "AU", au, units);
            Check(batchAu.ArrivalLead == batchNa.ArrivalLead + 1, "AU lead applied incorrectly");

            // Register only for the route and settlement checks; leave no fixture company at month close.
            const string name = "QA AU Import Buyer";
            var register = Industry.CompanyRegister;
            var keys = register.Companies.ToList();
            var buyer = new AIStudio { Name = name, FoundedMonth = GameMonth, Money = 0, EmployeeCount = 0 };
            var firm = new IndustryRivalFirm { Name = name, Type = prototype.Type, Asset = prototype.Asset,
                EntrantKey = prototype.EntrantKey, ModelQuarter = prototype.ModelQuarter, Sdk = prototype.Sdk };
            int cashVersion = Industry.TierOneCashVersion;
            Check(register.Find(name) < 0 && !_populationByName.ContainsKey(name) &&
                !_competitor.Studios.Any(s => s.Name == name) && !MarketRivals.Firms.Any(f => f.Name == name),
                "regional buyer fixture collides with an existing company");
            CompetitorLegalCompany company = null;
            try {
                register.Register(name);
                company = new() { Id = register.Find(name), Name = name, Founded = GameMonth,
                    Tier = CompetitorTier.Full, Asset = "hardware", RegisteredOffice = new("AU", "division/Hardware") };
                // The new ID is last in the register; append without disturbing other company indexes or work queues.
                Check(Population.Active.Count == 0 || Population.Active[^1].Id < company.Id, "fixture company ID is not the newest");
                _populationByName.Add(name, company);
                Population.Active.Add(company);
                _competitor.Studios.Add(buyer);
                MarketRivals.Firms.Add(firm);
                BindTierOne(company, buyer);
                buyer.PostCash(100000, StudioCashKind.PaidIn, "qa-import-fixture", exact: 100000m);
                var destination = BankArea(buyer.Name);
                int delay = FoundryPdkDelay(buyer);
                Check(destination == WorldEconomy.Area.AU && delay == FoundryEmbargoDelay + 1,
                    "formal buyer route did not resolve AU and its extra month");
                var real = RivalBoardQuote(firm, board);
                Check(real.FoundryInvoice == quoteAu.FoundryInvoice && real.OutsourcedBom == quoteAu.OutsourcedBom,
                    "registered buyer and prospective AU quotes differ");
                decimal wallet = buyer.Wallet.Available;
                const string document = "qa/206/paid-au";
                var purchase = BuyFoundrySpot(product, supplier, units, (decimal)(real.FoundryInvoice * supplier.PriceFactor),
                    delay, real.Foundry, buyer, destination.ToString(), document, true);
                Check(purchase.Units == units, "formal spot purchase did not clear fixture batch");
                var lot = product.InTransit.Single();
                Check(lot.Units == units && lot.DueMonth == GameMonth + batchAu.ArrivalLead && lot.Origin == supplier.Region &&
                    lot.ClearedRegion == "AU" && lot.FoundryPurchase?.Invoice == batchAu.Invoice, "paid lot invoice or arrival disagrees with appraisal");
                var clearance = EBook.Pending.Single(v => v.Id.Document == document && v.Entry is WorldEconomy.ImportClearance);
                var import = (WorldEconomy.ImportClearance)clearance.Entry;
                Check(import.Cleared == units && import.CustomsValue == batchAu.Invoice && import.Duty == batchAu.Duty &&
                    import.Freight == batchAu.Freight && import.BuyerPaid == batchAu.Invoice + batchAu.Duty + batchAu.Freight &&
                    wallet - buyer.Wallet.Available == batchAu.Invoice + batchAu.Duty + batchAu.Freight + batchAu.Vat + batchAu.PortFee,
                    "formal import tax, freight or VAT cash differs from appraisal");
                GD.Print("HARDWARE_ENTRY_REGION_PAID " + JsonSerializer.Serialize(new { GameMonth, Supplier = supplier.Id, units,
                    NA = new { batchNa.Invoice, batchNa.Duty, batchNa.Freight, batchNa.Vat, batchNa.ArrivalLead },
                    AU = new { batchAu.Invoice, batchAu.Duty, batchAu.Freight, batchAu.Vat, batchAu.ArrivalLead }, ActualInvoice = import.CustomsValue,
                    ActualDue = lot.DueMonth, Destination = destination.ToString(), RegionalExtraMonths = delay - FoundryEmbargoDelay }));
                return clearance;
            } finally {
                MarketRivals.Firms.Remove(firm);
                _competitor.Studios.Remove(buyer);
                if (company != null) Population.Active.Remove(company);
                _populationByName.Remove(name);
                register.Companies = keys;
                Industry.TierOneCashVersion = cashVersion;
            }
        } finally { _opening = previousOpening; }
    }

    internal WorldEconomy.MonthClose ProbePublishedHardwareService() => EBook.Published;

    private void ProbeHardwareOnsiteService(int observed, EmpireRegionMarket observedMarket, WorldEconomy.MonthClose serviceReport)
    {
        static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
        const string region = "NA";
        var liveMarket = Empire.Markets[region];
        var book = EBook;
        var liveReport = book.Published;
        int serviceClose = GameMonth - 1;
        try {
            Empire.Markets[region] = observedMarket;
            Check(serviceReport?.Next.Closed == serviceClose, "service control needs the genuine preceding close");
            WorldEconomy.MonthClose Report(int close, decimal multiplier, bool includeRegion = true)
            {
                var rows = serviceReport.Regions;
                int index = rows.IndexOf(rows.Single(r => r.Next.Area == WorldEconomy.Area.NA));
                rows = includeRegion ? rows.SetItem(index, rows[index] with { Next = rows[index].Next with { OnsiteDemandMultiplier = multiplier } })
                    : rows.RemoveAt(index);
                return serviceReport with { Next = serviceReport.Next with { Closed = close }, Regions = rows };
            }
            HardwareEntryAnalysis Read(WorldEconomy.MonthClose report)
            {
                book.Published = report;
                return HardwareVentureCandidates(observed, region).Single().Analysis;
            }
            var neutral = Read(Report(serviceClose, 1m));
            var shocked = Read(Report(serviceClose, .4m));
            double legacy = OnsiteDemandMultiplier(region, observed - 1);
            var expired = Read(Report(serviceClose - 1, .4m));
            var premature = Read(Report(serviceClose + 1, .4m));
            var missingRegion = Read(Report(serviceClose, .4m, includeRegion: false));
            var missing = Read(null);
            Check(neutral.Month == observed && shocked.Month == observed && shocked.RequestedServiceClose == serviceClose &&
                shocked.PublishedServiceClose == serviceClose && shocked.OnsiteMultiplier == .4 &&
                shocked.ReachableEstimate < neutral.ReachableEstimate &&
                (GameMonth == observed ? legacy == .4 : legacy == 1),
                "current service shock or previous lookup fallback differs at a fixed observation month");
            Check(expired.OnsiteMultiplier == 1 && premature.OnsiteMultiplier == 1 && missingRegion.OnsiteMultiplier == 1 &&
                missing.OnsiteMultiplier == 1 && missing.PublishedServiceClose == null,
                "expired, premature, or missing service data should be neutral");
            GD.Print("HARDWARE_ENTRY_SERVICE " + JsonSerializer.Serialize(new { GameMonth, Observed = observed, serviceClose,
                LegacyOnsite = legacy, NeutralReach = neutral.ReachableEstimate, ShockedReach = shocked.ReachableEstimate,
                Fresh = shocked.OnsiteMultiplier, Expired = expired.OnsiteMultiplier, Future = premature.OnsiteMultiplier,
                MissingRegion = missingRegion.OnsiteMultiplier, MissingReport = missing.OnsiteMultiplier }));
        } finally {
            book.Published = liveReport;
            Empire.Markets[region] = liveMarket;
        }
    }

    internal void ProbeHardwareFounderAdmission()
    {
        static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
        const string region = "NA", slot = "user://hardware-entry-wages-fixture.json";
        int month = GameMonth;
        int venture = (int)CompanyEquityRound.Venture;
        for (int i = 0; i < PopRules.Founders; i++) Recruitment.AddReleased(
            new TalentApplicant(0, "QA admission " + i, TalentMarketDomain.Hardware, 0, 10, 0, month, month,
                TalentSource.Released) {
                Region = region, Satisfaction = 0, ReviewSince = month - 12, MonthsWithoutResults = 24
            }, month);
        var terms = HardwareVentureCandidates(month, region).Single();
        Check(terms.People.Length == PopRules.Founders && terms.People.All(p => p.Salary > 0),
            "expected a full locally priced team");
        // Controlled underwriting terms exercise the production admission and accounting path.
        // They do not assert that this career's hardware demand can support a natural startup.
        int capital = Math.Max(4600, checked((int)decimal.Ceiling((decimal)terms.Office.MoveCost)));
        var approved = terms with { Analysis = terms.Analysis with { Viable = true, StartupCash = capital } };
        var raised = approved with { Analysis = approved.Analysis with { StartupCash = capital + 300 } };
        var order = new CompetitorVentureOrder(-1, 1, month - 1, capital) { HardwareRegion = region };
        decimal spent = Industry.F22EquityPoolSpent[venture];
        string before = IndustryWorldHash();
        AdmitQuotedHardwareVenture(order, order.Capital, raised);
        Check(IndustryWorldHash() == before && Industry.F22EquityPoolSpent[venture] == spent,
            "over-signed-cap wage fixture changed applicants, funds or world");

        var unavailable = approved with { People = approved.People.Select((p, i) => i == 0 ? p with { Id = long.MaxValue } : p).ToArray() };
        Check(!AdmitQuotedHardwareVenture(order, order.Capital, unavailable) && IndustryWorldHash() == before &&
            Industry.F22EquityPoolSpent[venture] == spent, "missing founder authorized a paid-in company");
        var beforeIds = Population.Active.Select(c => c.Id).ToHashSet();
        Check(AdmitQuotedHardwareVenture(order, order.Capital, approved), "founder contracts did not settle");
        int companyId = Population.Active.Single(c => !beforeIds.Contains(c.Id)).Id;
        void CheckAdmission()
        {
            var company = Population.Active.Single(c => c.Id == companyId);
            var studio = RivalStudio(company.Name);
            var roster = Recruitment.Roster(company.Name);
            Check(company.Funding.Month == month && company.Funding.Cash == order.Capital &&
                Industry.F22EquityPoolSpent[venture] == spent + order.Capital && studio.EmployeeCount == approved.People.Length &&
                roster.Count == approved.People.Length && studio.Payroll.Contracts.Count == approved.People.Length,
                "wrong startup funding or roster count");
            ProbeEntryFunding(company);
            foreach (var quote in approved.People) {
                string contract = MarketContract(quote.Id);
                var hire = roster.Single(p => p.Id == quote.Id);
                var pay = studio.Payroll.Contracts.Single(c => c.Source == contract);
                Check(hire.Salary == quote.Salary && hire.Contract == contract && pay.Salary == quote.Salary && pay.Count == 1 &&
                    Recruitment.FindApplicant(quote.Id) == null, "quote, employed identity, payroll contract and jobseeker disagree");
            }
        }
        CheckAdmission();
        var entrant = PopulationById(companyId);
        Check(Recruitment.Roster(entrant.Name).All(p => p.Satisfaction == 100 && p.ReviewSince == -1 && p.MonthsWithoutResults == 0),
            "founders inherited unresolved reviews from their previous employers");
        SettleTalentAiResignations();
        CheckAdmission();
        GD.Print("DYNAMIC_VENTURE_SAME_MONTH_FOUNDERS_PASS");
        string saved = IndustryWorldHash();
        Check(SaveGame(slot) && SaveFileIO.Inspect(slot, out _, out bool draft) && !draft && IndustryWorldHash() == saved,
            "controlled admission checkpoint did not save exactly");
        Check(LoadGame(slot) && GameMonth == month && Kernel.Month == month, "controlled admission checkpoint did not reload");
        CheckAdmission();
        Check(Population.VentureOrders.All(o => o.HardwareRegion == null), "hardware venture revived on reload");
        GD.Print("HARDWARE_ENTRY_FOUNDER_ADMISSION_PASS " + JsonSerializer.Serialize(new {
            Month = month, Company = companyId, RejectedCapital = raised.Analysis.StartupCash,
            PaidIn = order.Capital, QuotedWages = approved.People.Select(p => new { p.Id, p.Salary }),
            BeforeSaveHash = saved, AfterLoadHash = IndustryWorldHash(), Fixture = "controlled_admission_terms"
        }));
    }

    internal void ProbeHardwareVenture(WorldEconomy.MonthClose signingService)
    {
        static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
        // Fixture controls the available household pool, not a SKU order, production or sale.
        var market = Empire.Markets["NA"];
        const int form = 0;
        market.Orders[form] = 5_000_000;
        market.StockoutBuyers[form] = market.RetryingBuyers[form] = 0;
        TalentApplicant AddFounder(int i, int salary = 0) => Recruitment.AddReleased(new TalentApplicant(0, "QA entrant " + i,
            TalentMarketDomain.Hardware, 0, 10, salary, GameMonth, GameMonth, TalentSource.Released) { Region = "NA" }, GameMonth);
        var liveRecruitment = Recruitment;
        var livePlans = Population.VentureOrders.ToArray();
        try {
            // Isolate applicants only, so this test cannot pass from whatever the seed happens to recruit.
            _recruitment = new TalentMarket(2025);
            void CheckShortage(int count) {
                string unchanged = IndustryWorldHash();
                var quote = ReadHardwareEntryAnalysis("NA").SingleOrDefault();
                Check(quote is { Viable: false } && quote.Founders == count, "founder shortage must produce a rejected quote");
                Check(ReadHardwareEntryAnalysis().Count > 1, "founder shortage stopped evaluation of other regions");
                Check(IndustryWorldHash() == unchanged, "shortage appraisal mutated world");
                PlanPopulationEntrepreneurship();
                Check(Population.VentureOrders.All(o => o.HardwareRegion == null), "founder shortage queued hardware funding");
                var spentBefore = Industry.F22EquityPoolSpent[(int)CompanyEquityRound.Venture];
                int companiesBefore = Population.Active.Count, studiosBefore = _competitor.Studios.Count;
                // Call the same revalidation used by next month's settlement with an otherwise funded plan.
                TryAdmitHardwareVenture(new(-1, 1, GameMonth, PopRules.SeedCash) { HardwareRegion = "NA" }, PopRules.SeedCash);
                Check(Industry.F22EquityPoolSpent[(int)CompanyEquityRound.Venture] == spentBefore &&
                    Population.Active.Count == companiesBefore && _competitor.Studios.Count == studiosBefore,
                    "founder shortage financed or created a company");
                GD.Print($"HARDWARE_ENTRY_FOUNDERS_REJECTED founders={count} spent=0 newCompanies=0");
            }
            Population.VentureOrders.Clear();
            CheckShortage(0);
            var first = AddFounder(0);
            int marketWage = MarketWage(first, "NA");
            int retained = checked(marketWage + 250);
            var experienced = AddFounder(1, retained);
            for (int i = 2; i < PopRules.Founders - 1; i++) AddFounder(i);
            CheckShortage(PopRules.Founders - 1);
            string beforeQuote = IndustryWorldHash();
            var shortTeam = HardwareVentureCandidates(GameMonth, "NA").Single();
            Check(shortTeam.People.Single(p => p.Id == first.Id).Salary == marketWage &&
                shortTeam.People.Single(p => p.Id == experienced.Id).Salary == retained &&
                Recruitment.FindApplicant(first.Id).Salary == 0 && IndustryWorldHash() == beforeQuote,
                "founder quote did not preserve reservation pay or mutated jobseekers");
            AddFounder(PopRules.Founders - 1);
            var team = HardwareVentureCandidates(GameMonth, "NA").Single();
            Check(team.People.Length == PopRules.Founders && team.People.Any(p => p.Id == first.Id), "zero-salary jobseeker was not counted");
            string competingContract = MarketContract(first.Id);
            Recruitment.EmployApplicant("QA competing employer", first.Id, GameMonth, competingContract, agreedSalary: marketWage);
            var competing = Recruitment.Roster("QA competing employer").Single();
            Check(competing.Id == first.Id && competing.Salary == marketWage && competing.Contract == competingContract &&
                Recruitment.FindApplicant(first.Id) == null, "actual employment did not transfer quoted pay and identity");
            CheckShortage(PopRules.Founders - 1);
            // Controlled arithmetic keeps all non-wage economics fixed and viable.
            // Preserve the positive-profit but too-slow recovery regression independently of payroll fixtures.
            var exactPayback = HardwareEntryEconomics.Assess(40, 475m, 400, 1000, 800, 2, 4600);
            var justLate = HardwareEntryEconomics.Assess(40, 474.99m, 400, 1000, 800, 2, 4600);
            Check(exactPayback.Viable && exactPayback.Surplus == 75m && exactPayback.Cash == 4600 &&
                !justLate.Viable && justLate.Surplus == 74.99m && justLate.Cash == 4600,
                "the 24-month positive-profit boundary must include equality only");
            var slowPayback = HardwareEntryEconomics.Assess(40, 450, 400, 1000, 800, 5, 10000);
            Check(slowPayback.Surplus == 50 && slowPayback.Cash == 8200 && !slowPayback.Viable &&
                24 * slowPayback.Surplus < 1000 + 5 * 400, "positive-profit venture passed the 24-month recovery gate");
            var atSigning = HardwareEntryEconomics.Assess(40, 1200, 400, 1000, 800, 2, 10000);
            int signedCapital = (int)decimal.Ceiling(atSigning.Cash);
            var atAdmission = HardwareEntryEconomics.Assess(40, 1200, 500, 1000, 800, 2, 10000);
            Check(atSigning.Viable && atAdmission.Viable && atAdmission.Cash > signedCapital && atAdmission.Cash <= 10000,
                "higher payable wages should exceed the original ceiling despite sufficient pool funds");
            GD.Print("HARDWARE_ENTRY_FOUNDER_WAGE_PASS");
        } finally {
            _recruitment = liveRecruitment;
            Population.VentureOrders.Clear();
            Population.VentureOrders.AddRange(livePlans);
        }
        for (int i = 0; i < PopRules.Founders; i++) AddFounder(i);
        // Recompute the live AU appraisal from its selected supplier and actual batch, not the fixed purchase fixture.
        var beforeAu = IndustryWorldHash();
        var au = ReadHardwareEntryAnalysis("AU").Single();
        Check(au.Capacity == Math.Min(au.AssemblyCapacity, au.FoundryCapacity) &&
            au.FoundryCapacity == Math.Min(au.WaferCapacity, au.PackagingCapacity) &&
            au.BatchUnits == HardwareEntryEconomics.BatchUnits(au.ReachableEstimate, au.AlternativeSupply, au.AssemblyCapacity, au.FoundryCapacity) &&
            au.BatchCash == au.BatchInvoice + au.BatchDuty + au.BatchFreight + au.BatchVat && beforeAu == IndustryWorldHash(),
            "AU appraisal batch cost, constraints or read-only behavior differs");
        GD.Print("HARDWARE_ENTRY_AU_APPRAISAL " + JsonSerializer.Serialize(au));
        var existing = Population.VentureOrders.Count;
        var before = IndustryWorldHash();
        var appraisal = ReadHardwareEntryAnalysis("NA").SingleOrDefault();
        var advertised = ReadHardwareEntryAnalysis("NA", 500).SingleOrDefault();
        GD.Print("HARDWARE_ENTRY_APPRAISAL " + JsonSerializer.Serialize(new { appraisal, advertised }));
        Check(before == IndustryWorldHash() && existing == Population.VentureOrders.Count, "appraisal mutated save state");
        GD.Print("HARDWARE_ENTRY_COSTS " + JsonSerializer.Serialize(new { Upfront = appraisal?.Upfront, LeadMonths = appraisal?.LeadMonths, BatchCash = appraisal?.BatchCash, MonthlySurplus = appraisal?.MonthlySurplus, PaybackHeadroom = appraisal?.PaybackHeadroom }));
        Check(appraisal is { ObservedStockoutUnits: 0, AlternativeSupply: 0, Viable: false, PaybackHeadroom: < 0 },
            "empty shelf fixture must remain rejected at market wages");
        var spent = Industry.F22EquityPoolSpent[(int)CompanyEquityRound.Venture];
        int companiesBefore = Population.Active.Count, studiosBefore = _competitor.Studios.Count;
        PlanPopulationEntrepreneurship();
        Check(Population.VentureOrders.All(o => o.HardwareRegion == null), "payback-rejected opportunity queued funding");
        Check(Industry.F22EquityPoolSpent[(int)CompanyEquityRound.Venture] == spent, "rejected appraisal charged upfront");
        int observed = GameMonth;
        var observedMarket = new EmpireRegionMarket {
            Orders = (double[])market.Orders.Clone(), RetryingBuyers = (int[])market.RetryingBuyers.Clone(),
            StockoutBuyers = (int[])market.StockoutBuyers.Clone(), Books = [market.Books.Last()]
        };
        ProbeHardwareOnsiteService(observed, observedMarket, signingService);
        var recheckService = EBook.Published;
        Check(StepIndustryMonth() && GameMonth == observed + 1, "rejection month failed");
        ProbeHardwareOnsiteService(observed, observedMarket, recheckService);
        Check(Population.Active.Count == companiesBefore && _competitor.Studios.Count == studiosBefore, "payback-rejected opportunity created a company");
        Check(Industry.F22EquityPoolSpent[(int)CompanyEquityRound.Venture] == spent, "rejected opportunity spent venture pool");
        string rejection = appraisal.MonthlySurplus <= 0 ? "nonpositive_monthly_surplus" : "payback_over_24_months";
        GD.Print("HARDWARE_ENTRY_ADMISSION_REJECTED " + JsonSerializer.Serialize(new { reason = rejection, companiesBefore, companiesAfter = Population.Active.Count }));
    }
}
#endif
