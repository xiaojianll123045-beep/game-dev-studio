#if DEBUG
using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

public partial class EcoTiersStress : Node
{
    public override async void _Ready()
    {
        try {
            string root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot/eco-tiers-qa")) + Path.DirectorySeparatorChar;
            if (!SteamManager.QaIsolationActive || SteamManager.Initialized || DisplayServer.GetName() != "headless" ||
                !Path.GetFullPath(OS.GetUserDataDir()).StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new Exception("QA isolation required");
            var args = OS.GetCmdlineUserArgs();
            string mode = args[0]; int target = int.Parse(args[1]), samples = int.Parse(args[2]);
            if (mode is not ("natural" or "synthetic" or "mixed" or "queue" or "conservation" or "checkpoint" or "reopen" or "load" or "joint-startup") || target is < 0 or > 8000 || samples is < 1 or > 120 || mode == "load" && (target < 1 || target > 120)) throw new ArgumentException();
            var asm = typeof(EcoTiersStress).Assembly;
            GD.Print($"TIERS RUN {mode} target={target} samples={samples} config={asm.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration} DEBUG {asm.ManifestModule.ModuleVersionId}");
            GlobalSettings.EnsureLoaded(); GlobalSettings.Language = 1; Loc.Init();
            bool resume = mode is "reopen" or "load";
            int from = mode == "load" ? target : resume ? 6 : 0;
            string Slot = mode is "checkpoint" or "reopen" ? "user://promotion.json" : "user://tiers.json";
            GameManager game;
            GlobalSettings.NewGame = !resume; GlobalSettings.LoadGame = resume; GlobalSettings.SaveSlot = 1;
            GlobalSettings.CustomSavePath = resume ? Slot : ""; StudioSaveLibrary.ActivePath = resume ? Slot : null;
            GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless(); if (!resume) game.SetIndustryReplaySeed(701);
            game.Founder.HasCreated = !resume; game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game); GetTree().CurrentScene = game;
            for (int i = 0; i < 300 && (game.Engines.Count == 0 || game.UiLayer?.FindChild("ToggleTime", true, false) == null); i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!game.HasStudioClock || !game.HasIndustryCampaign || game.GameMonth != from || game.Kernel.Month != from || game.ReplayStreams?.Seed != 701)
                throw new Exception("Campaign mismatch");
            game.SetProcess(false);
            if (mode == "conservation") { GameManager.CheckEcoTiers(); game.CheckEcoTierLifecycle(); }
            else if (mode == "joint-startup") game.CheckEcoJointStartupBudget();
            else if (mode is "checkpoint" or "reopen") game.CheckEcoTierSave(resume, Slot);
            else if (mode == "load")
            {
                game.TraceEcoTierReload("loaded");
                game.MeasureEcoTiers(mode, 0, samples, "user://tiers-reloaded.json");
            }
            else game.MeasureEcoTiers(mode, target, samples, Slot);
            GD.Print("TIERS PASS"); GetTree().Quit();
        } catch (Exception ex) { GD.PrintErr("TIERS FAIL " + ex); GetTree().Quit(2); }
    }
}

public partial class GameManager
{
    internal void TraceEcoTierReload(string stage) =>
        GD.Print($"TIERS RELOAD stage={stage} month={GameMonth} world={IndustryWorldHash()}");

    internal void MeasureEcoTiers(string mode, int target, int samples, string slot)
    {
        int startingMonth = GameMonth;
        EnsureCompetitorPopulation();
        string Counts() => $"full={Population.Active.Count(c => c.Id > 0 && c.Tier == CompetitorTier.Full)} specialist={Population.Active.Count(c => c.Id > 0 && c.Tier == CompetitorTier.Specialist)} archived={Population.Archive.Count} staffed={_competitor.OperatingStudios.Count(s => s.EmployeeCount > 0 && PopulationCompany(s.Name) != null)}";
        GD.Print("TIERS NATURAL " + Counts());
        var timer = Stopwatch.StartNew();
        if (mode == "queue") {
            _populationByName.Clear(); Population.Active.Clear(); Population.WorkQueue.Clear(); Population.WorkCursor = 0;
            for (int i = 1; i <= target; i++) Population.Active.Add(new() { Id = i, Name = "Queue" + i, Tier = CompetitorTier.Specialist, OrganizationBound = true, CompilerEstateBound = true });
        } else if (mode is "synthetic" or "mixed") {
            int add = target - Population.Active.Count(c => c.Id > 0);
            EmpireKind[] sectors = [EmpireKind.Games, EmpireKind.Software, EmpireKind.Engine, EmpireKind.OS, EmpireKind.Compiler];
            for (int i = 0; i < add; i++) {
                bool big = mode == "mixed" && i < 30;
                var sector = mode == "mixed" ? sectors[i % sectors.Length] : EmpireKind.Software;
                var studio = FundPopulationStartup(sector, null, "Stress " + i, big ? 120 : PopRules.Founders, null, big ? 30000000 : PopRules.SeedCash);
                if (studio == null || PopulationCompany(studio.Name) is not {} c) throw new Exception("Admission " + i);
                if (big) PromotePopulationCompany(c);
                if (big && c.Tier != CompetitorTier.Full || !studio.IsOperating || c.Id <= 0 || BoardFor(c.Id) == null) throw new Exception("Missing operator " + i);
                if (i % 100 == 99) GD.Print($"TIERS ADMIT {i+1} {timer.ElapsedMilliseconds} ms");
            }
        }
        if (mode == "mixed") GD.Print($"TIERS MIXED large={_competitor.OperatingStudios.Count(s => s.EmployeeCount >= 120 && PopulationCompany(s.Name) != null)}");
        GD.Print($"TIERS READY setupMs={timer.ElapsedMilliseconds} " + Counts());
        var times = new double[samples];
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var phase = new System.Collections.Generic.Dictionary<string,double>();
        var detail = new System.Collections.Generic.Dictionary<string,double>();
        var calls = new System.Collections.Generic.Dictionary<string,int>();
        var recovery = new System.Collections.Generic.Dictionary<string,double>();
        static void Add(System.Collections.Generic.Dictionary<string,double> dict,string key,double ms) => dict[key] = (dict.TryGetValue(key,out double t) ? t : 0) + ms;
        static string Digest(object value) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
        var oldPhase = EcoPhaseElapsed; var oldRival = RivalCloseSample; var oldRecovery = RecoveryBuildPhaseSample;
        var oldSoftwareCandidate = SoftwareCandidateSample;
        bool traceSoftware = System.Environment.GetEnvironmentVariable("ECO_SOFTWARE_CANDIDATE_TRACE") == "1";
        using var softwareTrace = traceSoftware ? System.Security.Cryptography.IncrementalHash.CreateHash(
            System.Security.Cryptography.HashAlgorithmName.SHA256) : null;
        int softwareSamples = 0;
        if (softwareTrace != null) SoftwareCandidateSample = sample =>
        {
            softwareTrace.AppendData(System.Text.Encoding.UTF8.GetBytes(FormattableString.Invariant(sample) + "\n"));
            softwareSamples++;
        };
        EcoPhaseElapsed = (p,t) => Add(phase,p.ToString(),t);
        RivalCloseSample = (_,p,t,_) => { Add(detail,p,t); calls[p] = (calls.TryGetValue(p,out int n) ? n : 0) + 1; };
        RecoveryBuildPhaseSample = (p,t,_) => Add(recovery,p,t);
        try {
        for (int i = 0; i < samples; i++) {
            phase.Clear(); detail.Clear(); recovery.Clear(); calls.Clear();
            softwareSamples = 0;
            timer.Restart();
            if (mode == "queue") SchedulePopulationQuarter(i + 1);
            else if (!StepIndustryMonth() || GameMonth != startingMonth + i + 1 || Kernel.Month != GameMonth) throw new Exception("Month stopped " + GameMonth);
            timer.Stop(); times[i] = timer.Elapsed.TotalMilliseconds;
            timer.Restart();
            GD.Print($"TIERS SAMPLE {i+1} ms={times[i]:F3} managed={GC.GetTotalMemory(false)} work={Population.WorkQueue.Count} " + Counts());
            if (mode != "queue") {
                if (softwareTrace != null)
                    GD.Print($"TIERS SOFTWARE month={GameMonth} rows={softwareSamples} hash={Convert.ToHexString(softwareTrace.GetHashAndReset())}");
                var positions = Digest(ReplayStreams.Positions.OrderBy(pair => pair.Key,StringComparer.Ordinal).ToArray());
                var ledger = Digest(_competitor.Studios.OrderBy(s => s.Name,StringComparer.Ordinal).Select(s => new { s.Name, s.Money, s.CashRemainder, s.EmployeeCount, s.LastQuarterProfit, s.FinanceBook }).ToArray());
                var projects = Digest(_rivalProductResearch.Active.OrderBy(p => p.Id,StringComparer.Ordinal).Select(p => new { p.Id,p.CompanyId,p.StartedMonth,p.RequiredPersonMonths,p.CompletedPersonMonths }).ToArray());
                var payroll = Digest(_competitor.Studios.OrderBy(s => s.Name,StringComparer.Ordinal).Select(s => new { s.Name,s.Payroll.Contracts,s.Payroll.RegionalStaff }).ToArray());
                var decisions = Digest(Population.Active.Select(c => new { c.Id,c.Tier,c.GroupDecision,c.GroupAccounts,c.TierHistory }).ToArray());
                var operators = _competitor.OperatingStudios.Where(s => PopulationCompany(s.Name) is { Id: > 0 }).ToArray();
                var peripheral = operators.Where(EcoPeripheral).ToArray();
                var projectsByOwner = _rivalProductResearch.Active.Select(p => p.CompanyId).ToHashSet(StringComparer.Ordinal);
                var participation = new { total = operators.Length, small = peripheral.Length, funded = peripheral.Count(EcoResearchFunded),
                    activeOwners = operators.Count(s => projectsByOwner.Contains(CompetitorAI.IndustryStudioId(s))),
                    smallOwners = peripheral.Count(s => projectsByOwner.Contains(CompetitorAI.IndustryStudioId(s))) };
                var agreements = Industry.DirectedResearch?.ToArray() ?? Array.Empty<DirectedJointResearch>();
                var jointResearch = Digest(agreements);
                var jointPartners = Digest(agreements.Select(p => new { p.Lead, p.Partner, p.Tech, p.Receipt }).ToArray());
                GD.Print("TIERS PROFILE " + JsonSerializer.Serialize(new { month = GameMonth, world = IndustryWorldHash(), participation, positions, ledger, jointResearch, jointPartners, jointCount = agreements.Length, calls, projects, payroll, decisions, phase, detail, recovery, otherMs = times[i] - phase.Values.Sum() - recovery.Values.Sum() - detail.Where(p => p.Key.StartsWith("Clock.", StringComparison.Ordinal)).Sum(p => p.Value), observationMs = timer.Elapsed.TotalMilliseconds }));
            }
        }
        } finally { EcoPhaseElapsed = oldPhase; RivalCloseSample = oldRival; RecoveryBuildPhaseSample = oldRecovery; SoftwareCandidateSample = oldSoftwareCandidate; }
        if (samples > 1) GD.Print($"TIERS WARM first={times[0]:F3} afterFirstMean={times.Skip(1).Average():F3}");
        process.Refresh(); long peak = process.PeakWorkingSet64;
        GD.Print("TIERS SUMMARY " + JsonSerializer.Serialize(new { mode, target, samples, meanMs=times.Average(), p95Ms=times.Order().ElementAt((int)Math.Ceiling(samples*.95)-1), maxMs=times.Max(), peak, working=process.WorkingSet64, stepsPerSecond=1000/times.Average() }));
        if (mode == "queue") return;
        timer.Restart();
        if (!SaveGame(slot)) throw new Exception("Save failed");
        timer.Stop();
        GD.Print($"TIERS SAVE bytes={new FileInfo(ProjectSettings.GlobalizePath(slot)).Length} ms={timer.Elapsed.TotalMilliseconds:F2}");
        if (!SaveFileIO.Inspect(slot, out _, out bool draft) || draft) throw new Exception("Save inspection failed");
        TraceEcoTierReload("saved");
    }
}
#endif
