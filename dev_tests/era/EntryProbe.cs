#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
public partial class EntryProbe : Node {
    private readonly record struct FinanceState(CompetitorTier Tier, CompanyFinancePhase? Phase, int Start, bool Suspended, int Good, bool Reported);
    private System.Collections.Generic.Dictionary<int, FinanceState> previousFinance;
    private void TraceFinance(IndustryCampaignData data, int month)
    {
        var next = new System.Collections.Generic.Dictionary<int, FinanceState>(data.Population.Active.Count);
        foreach (var company in data.Population.Active) {
            data.CompanyFinance.TryGetValue(company.Id, out var a);
            next.Add(company.Id, new(company.Tier, a?.Phase, a?.StartedMonth ?? -1,
                a?.LendingSuspended == true, a?.GoodStatements ?? 0, a?.LastStatement == month));
        }
        foreach (var group in next.Values.GroupBy(x => x))
            GD.Print($"FINSTATE month={month} {group.Key} count={group.Count()}");
        if (previousFinance != null) {
            foreach (var group in previousFinance.Where(x => !next.ContainsKey(x.Key)).GroupBy(x => x.Value))
                GD.Print($"FINLEFT month={month} {group.Key} count={group.Count()}");
            foreach (var group in next.Where(x => previousFinance.TryGetValue(x.Key, out var old) && old != x.Value)
                .GroupBy(x => (Before: previousFinance[x.Key], After: x.Value)))
                GD.Print($"FINCHANGE month={month} {group.Key.Before} -> {group.Key.After} count={group.Count()}");
        }
        previousFinance = next;
    }

    private static void MemorySample(int month, string phase)
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var info = GC.GetGCMemoryInfo();
        GD.Print($"MEM month={month} phase={phase} rss={process.WorkingSet64 >> 20} peak={process.PeakWorkingSet64 >> 20} managed={GC.GetTotalMemory(false) >> 20} committed={info.TotalCommittedBytes >> 20} gen2={GC.CollectionCount(2)}");
        if (process.PeakWorkingSet64 > 4294967296L) throw new Exception($"Memory limit exceeded month={month} phase={phase} bytes={process.PeakWorkingSet64}");
    }
    async Task Frames(){for(int i=0;i<12;i++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
    public override async void _Ready(){try{
        if(!SteamManager.QaIsolationActive) throw new Exception("isolation");
        if(OS.GetEnvironment("GDT_CHECK_TIERS")=="1") {
            GameManager.CheckResearchPromotion();
            GetTree().Quit(0); return;
        }
        if(OS.GetEnvironment("GDT_CHECK_SAVINGS_PACK")=="1") {
            if (!GlobalSettings.AutoSaveEnabled || GlobalSettings.AutoSaveIntervalMonths != 5 ||
                !Enumerable.Range(1, 12).Where(GlobalSettings.AutoSaveDue).SequenceEqual(new[] { 5, 10 }))
                throw new Exception("Auto-save default schedule");
            GlobalSettings.AutoSaveEnabled = false;
            if (Enumerable.Range(1, 12).Any(GlobalSettings.AutoSaveDue)) throw new Exception("Auto-save disabled");
            GlobalSettings.AutoSaveEnabled = true;
            GD.Print("AUTOSAVE PASS months=5,10 disabled=0");
            CampusPersistence.CheckDecodeBudget();
            CampusPersistence.CheckRiskDefaults();
            CompetitorAI.CheckOwnerSlots();
            CompetitorAI.CheckDividendOwners();
            MarketCompetitionExitState.CheckExitBatch();
            SavePayload.CheckRotationScan();
            DmFirmPrefixState.CheckPackedReceipts();
            DmFirmPrefixState.CheckReceiptOrder();
            GameManager.CheckCourtOrders();
            GameManager.CheckCourtSurveys();
            CompetitorAI.CheckCourtHoldings();
            GameManager.CheckPortDraws();
            GameManager.CheckSavingResiduals();
            GameManager.CheckRefundSlots();
            GameManager.CheckSavingSlots();
            GameManager.CheckRetailWorkOrder();
            DmCohortService.CheckCompactMonth();
            DmCohortService.CheckSavingsPacking();
            GetTree().Quit(0); return;
        }
        if(OS.GetEnvironment("GDT_CHECK_LANGUAGE_FIT")=="1") {
            GameManager.CheckLanguageFit();
            GetTree().Quit(0); return;
        }
        if(OS.GetEnvironment("GDT_AI_100")=="1")GameManager.CheckResearchPromotion();
        if(OS.GetEnvironment("GDT_COURT_TRACE")=="1")GameManager.CheckCourtSources();
        GlobalSettings.EnsureLoaded(); GlobalSettings.Language=0; Loc.Init();
        if (OS.GetEnvironment("GDT_VERIFY_RELEASE_WORKER") == "1")
        {
            var req = WorldAnnualEngine.Prepare(2010, 318018062656523079UL, "none");
            var cancel = System.Threading.CancellationToken.None;
            for (int iteration = 0; iteration < 2; iteration++)
            {
                if (iteration == 1) {
                    if (WorldAnnualEngine.TryLoadWorkerOpening(req, cancel) == null) throw new Exception("missing cached opening");
                    WorldAnnualEngine.ClearOpeningForRetry(req);
                    if (WorldAnnualEngine.TryLoadWorkerOpening(req, cancel) != null) throw new Exception("retry retained cache");
                }
                var client = AnnualWorkerClient.Create(req);
                var info = client.Info;
                info.WorkingDirectory = ProjectSettings.GlobalizePath("res://build/data");
                info.FileName = System.IO.Path.Combine(info.WorkingDirectory, "GameTycoon.exe");
                int pathIndex = info.ArgumentList.IndexOf("--path");
                if (pathIndex >= 0) { info.ArgumentList.RemoveAt(pathIndex); info.ArgumentList.RemoveAt(pathIndex); }
                var events = new System.Collections.Concurrent.ConcurrentQueue<WorldAnnualProgress>();
                var result = await Task.Run(() => client.Generate(req, events, cancel));
                GD.Print($"RELEASE PASS run={iteration} seed={req.WorldSeed} events={events.Count}");
            }
            GetTree().Quit(); return;
        }
        if(OS.GetEnvironment("GDT_POPULATION_CEILING_CHECK")=="1")
        {
            foreach(int y in new[]{2031,2050,2100})
            {
                long total=0;
                foreach(var economy in EconomyData.All)
                {
                    long people=EconomyData.Get(economy.Code,y).Population;
                    if(people!=EconomyData.Get(economy.Code,2030).Population)throw new Exception($"Population drift {economy.Code} {y}");
                    total=checked(total+people);
                }
                if(total<=0)throw new Exception("Missing population");
                GD.Print($"POPULATION PASS year={y} baseline=2030 economies={EconomyData.All.Count} people={total}");
            }
            GetTree().Quit(0);return;
        }
        GlobalSettings.NewGame=GlobalSettings.IndustryCareerStarted=GlobalSettings.TutorialCompleted=true;
        GlobalSettings.LoadGame=GlobalSettings.AutoSaveEnabled=GlobalSettings.WindowGuidesEnabled=GlobalSettings.ReportPopupsEnabled=false;
        var game=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        if (OS.GetEnvironment("GDT_CHECK_WIZARD") != "1") game.EnableIndustryHeadless();
        game.SetIndustryReplaySeed(701); game.Founder.HasCreated=true; game.Paused=true;
        int year = int.TryParse(OS.GetEnvironment("GDT_ENTRY_YEAR"), out int testYear) ? testYear : 2010;
        game.SetCareerOpening(year,"NA","100000");
        await Frames(); GetTree().Root.AddChild(game); GetTree().CurrentScene=game; await Frames();
        game.SetStudioClockPaused(true); game.SetProcess(false); game.CloseAll();
        if (OS.GetEnvironment("GDT_WIZARD_STEP") == "1")
        {
            var flow = new NewGameWorkflow(game, () => Enum.GetValues<GameGenre>(), () => Enum.GetValues<GameTheme>());
            var wizard = NewGameWizard.Create(flow, () => { });
            game.AddChild(wizard); wizard.Size = new Vector2(1100, 600); await Frames();
            var primary = (Button)wizard.FindChild("WizardPrimary", true, false);
            GD.Print("WIZ press");
            var timer = System.Diagnostics.Stopwatch.StartNew();
            primary.EmitSignal(BaseButton.SignalName.Pressed);
            GD.Print($"WIZ returned ms={timer.ElapsedMilliseconds}");
            await Frames();
            int options = wizard.FindChildren("*", "OptionButton", true, false).Count;
            GD.Print($"WIZ after ms={timer.ElapsedMilliseconds} options={options} nodes={GetTree().GetNodeCount()}");
            if (options < 2) throw new Exception("technology page missing");
            GetTree().Quit(); return;
        }
        if(WorldAnnualEngine.EntryCohorts(0,100,20,10)!=0 || WorldAnnualEngine.EntryCohorts(100,0,20,10)!=0 ||
            WorldAnnualEngine.EntryCohorts(100,100,1,10)!=0 || WorldAnnualEngine.EntryCohorts(80,100,20,10)!=8)
            throw new Exception("entry boundaries");
        var snapshot=game.AnnualHistory.Snapshot;
        var active=snapshot.Firms.Where(f=>f.Active).ToArray();
        var directory=game.BuildWorldDirectorySnapshot();
        var rows=directory.Companies;
        var deferred=rows.Where(c=>c.StudioDetail!=null).ToArray();
        if(year==2010 && deferred.Length==0)throw new Exception("missing deferred company details");
        foreach(var row in deferred.Take(3)) {
            var detail=GameManager.FindCompanyDetail(directory,row.StableId);
            if(detail.Company.StudioDetail!=null || row.StudioDetail==null || detail.Company.StableId!=row.StableId ||
                !detail.Products.SequenceEqual(directory.Products.Where(p=>p.CompanyStableId==row.StableId)))throw new Exception("directory detail mismatch");
        }
        GD.Print($"DIRECTORY PASS deferred={deferred.Length}");
        game.CheckBackgroundOpening();
        if(rows.Count(c=>c.IsPlayer)!=1 || rows.Any(c=>!c.IsOperating || c.IsHistorical || c.StatusKey is not ("active" or "controlled" or "restructuring"))) throw new Exception("inactive company in opening");
        GD.Print($"OPEN active={active.Length} listed={rows.Count} economies={active.Select(f=>f.RegisteredEconomyId).Distinct().Count()} small={active.Count(f=>f.Staff<=5)} "+string.Join(",",active.GroupBy(f=>f.Industry).Select(g=>g.Key+"="+g.Count())));
        if(rows.Select(c=>c.StableId).Distinct().Count()!=rows.Count || rows.Count!=active.Length+1)throw new Exception("handoff");
        if(active.Select(f=>f.Id).Distinct().Count()!=active.Length) throw new Exception("identity");
        if(WorldAnnualEngine.HouseholdGap(100,80,80)!=0 || WorldAnnualEngine.HouseholdGap(50,90,10)!=50 ||
            WorldAnnualEngine.HouseholdInterest(100,5,10)<=WorldAnnualEngine.HouseholdInterest(100,5,20) ||
            WorldAnnualEngine.HouseholdInterest(0,5,10)!=0 || WorldAnnualEngine.EntryCohorts(50000,50000,100000,1)!=50000) throw new Exception("demand");
        GD.Print("SOURCES "+string.Join(",",active.GroupBy(f=>f.FoundingSource).Select(g=>g.Key+"="+g.Count())));
        GD.Print($"STAFF {active.Sum(f=>(long)f.Staff)} CASH {active.Sum(f=>f.Cash)}");
        if(OS.GetEnvironment("GDT_OPEN_ONLY")=="1"){GetTree().Quit(0);return;}
        GlobalSettings.AutoSaveIntervalMonths=1; GlobalSettings.AutoSaveEnabled=true;
        StudioSaveLibrary.MeasureRecoverySave=true;
        if (OS.GetEnvironment("GDT_VERIFY_APPLICANTS") == "1")
        {
            using var duplicate = System.Text.Json.JsonDocument.Parse("""{"version":1,"evidence":[{"techId":"a","tech\u0049d":"b"}]}""");
            try
            {
                WorldTechState.FromParsedSave(duplicate.RootElement, new WorldTechSave(1, Array.Empty<WorldTechEvidence>()), _ => null, null);
                throw new Exception("Escaped duplicate accepted");
            }
            catch (System.Text.Json.JsonException e) when (e.Message.Contains("Duplicate world technology field")) { GD.Print("TECH DUPLICATE PASS"); }
        }
        if (OS.GetEnvironment("DSH_MONTH_UNDO_PROFILE") == "1") IndustryKernelMonthUndo.DiagnosticOutput = line => GD.Print(line);
        int callbacks = 0;
        bool queueTest = OS.GetEnvironment("GDT_QUEUE_TEST") == "1";
        if (queueTest) StudioSaveLibrary.RecoveryWriteCompleted = _ => ++callbacks;
        string path=StudioSaveLibrary.RecoveryPaths()[0];
        var target=ProjectSettings.GlobalizePath(path);
        var previous=System.IO.File.GetLastWriteTimeUtc(target);
        bool openingOnly=OS.GetEnvironment("GDT_SAVE_INITIAL")=="1";
        if (OS.GetEnvironment("GDT_CHECK_WIZARD") == "1") {
            new DevMenu(game).Show();
            await Frames();
            var cards = GetTree().Root.FindChild("DevelopmentCards", true, false);
            var button = cards.GetChild<Button>(0);
            GD.Print($"WIZ click {button.AccessibilityName}");
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            button.EmitSignal(BaseButton.SignalName.Pressed);
            GD.Print($"WIZ returned ms={elapsed.ElapsedMilliseconds}");
            await Frames();
            var wizard = GetTree().Root.FindChildren("*", "", true, false).OfType<NewGameWizard>().Single();
            if (!wizard.IsVisibleInTree() || wizard.Size.X <= 0) throw new Exception("Wizard hidden");
            GD.Print($"WIZ PASS ms={elapsed.ElapsedMilliseconds} size={wizard.Size}");
            GetTree().Quit(0); return;
        }
        var hits=new System.Collections.Generic.Dictionary<string,int>();
        bool immediate=OS.GetEnvironment("GDT_IMMEDIATE_CLICK")=="1";
        if(immediate)GameManager.ProbeCatalogBoundary();
        game.VerifyMonthPrefetchResults=immediate || OS.GetEnvironment("GDT_TIMING_ONLY")!="1";
        game.MonthPrefetchObserved=(m,f,q,s,k)=>{var key=s+"/"+k;hits.TryGetValue(key,out int n);hits[key]=n+1;};
        int months = !openingOnly && int.TryParse(OS.GetEnvironment("GDT_ENTRY_MONTHS"), out int span) ? Math.Clamp(span,1,120) : 1;
        int overruns=0;
        long peakTurnMs=0,prevTurnMs=0;
        int slowestMonth=0,over30=0,risingSteps=0;
        for(int step=1;step<=months;step++){
        MemorySample(step, "start");
        previous=System.IO.File.GetLastWriteTimeUtc(target);
        hits.Clear();
        var prefetchWatch=System.Diagnostics.Stopwatch.StartNew();
        if(!immediate)await game.PrepareNextMonthPrefetchForDiagnostics();
        GD.Print($"MONTH PREPARE ms={prefetchWatch.ElapsedMilliseconds}");
        game.EcoPhaseElapsed=(phase,ms)=>{if(ms>=100)GD.Print($"MONTH PHASE {phase} ms={ms:F1}");};
        var pauseStart = GC.GetTotalPauseDuration();
        int gen2Start = GC.CollectionCount(2);
        var watch=System.Diagnostics.Stopwatch.StartNew(); long last=-10000;
        if(immediate)_=game.PrepareNextMonthPrefetchForDiagnostics();
        var totals = new System.Collections.Generic.Dictionary<string,(double Ms,long Bytes,int Count)>();
        GameManager.RivalCloseSample=(m,stage,ms,bytes)=>{
            if(stage.StartsWith("Court.",StringComparison.Ordinal)) {
                totals.TryGetValue(stage,out var old);
                totals[stage]=(old.Ms+ms,old.Bytes+bytes,old.Count+1);
            }
            if(stage=="Finance.Liquidation") foreach(var pair in totals.Where(t=>t.Key.StartsWith("Court.",StringComparison.Ordinal)))
                GD.Print($"COURT month={m} {pair.Key} calls={pair.Value.Count} ms={pair.Value.Ms:F1} MiB={pair.Value.Bytes/1048576}");
            if(stage.StartsWith("Rival.Research.",StringComparison.Ordinal) || stage.StartsWith("SoftwareQuote.",StringComparison.Ordinal)) {
                totals.TryGetValue(stage,out var prior);
                totals[stage]=(prior.Ms+ms,prior.Bytes+bytes,prior.Count+1);
            }
            if(ms>70)GD.Print($"DETAIL {stage} ms={ms:F1} MiB={bytes/1048576}");
        };
        game.MonthDetailProbe = key => { if(watch.ElapsedMilliseconds-last>=10000){last=watch.ElapsedMilliseconds;GD.Print($"STEP {last} {key}");} };
        long startSave = -1, endSave = -1;
        game.RecoveryBoundaryProbe = entering => {
            if (entering) startSave = watch.ElapsedMilliseconds;
            else endSave = watch.ElapsedMilliseconds;
        };
        try { if(openingOnly)game.CheckOpeningWrite(path);else game.CloseIndustryHeadlessMonth(); }
        finally { game.RecoveryBoundaryProbe = null; }
        GD.Print("PREFETCH "+string.Join(",",hits));
        GameManager.RivalCloseSample=null;
        long closeMs=watch.ElapsedMilliseconds;
        StudioSaveLibrary.DrainRecoveryWrites();
        long monthMs=watch.ElapsedMilliseconds;
        if (startSave >= 0 && endSave >= startSave)
            GD.Print($"TURN SPLIT month={step} beforeMs={startSave} saveMs={endSave-startSave} afterMs={monthMs-endSave} outsideMs={monthMs-(endSave-startSave)}");
        if (queueTest && callbacks != step) throw new Exception($"Queue callbacks {callbacks} expected {step}");
        if (queueTest) GD.Print($"QUEUE PASS callbacks={callbacks}");
        GD.Print($"TURN GC month={step} pauseMs={(GC.GetTotalPauseDuration()-pauseStart).TotalMilliseconds:F1} gen2={GC.CollectionCount(2)-gen2Start}");
        if(!openingOnly && monthMs>=20000)overruns++;
        if (!openingOnly) {
            if (monthMs>peakTurnMs) { peakTurnMs=monthMs; slowestMonth=step; }
            if (monthMs>30000) over30++;
            risingSteps=step>1 && monthMs>prevTurnMs ? risingSteps+1 : 0;
            GD.Print($"TURN TREND month={step} deltaMs={(step==1?0:monthMs-prevTurnMs)} risingSteps={risingSteps} peakMonth={slowestMonth} peakMs={peakTurnMs} over30={over30}");
            prevTurnMs=monthMs;
        }
        GD.Print($"TURN month={step} closeMs={closeMs} drainMs={monthMs-closeMs} totalMs={monthMs} under20={monthMs<20000}");
        foreach(var (stage,sum) in totals.OrderByDescending(x=>x.Value.Ms))
            GD.Print($"RESEARCH TOTAL {stage} calls={sum.Count} ms={sum.Ms:F1} MiB={sum.Bytes/1048576}");
        GD.Print($"CLOSED {monthMs}");
        GD.Print($"SAVE COST build={StudioSaveLibrary.RecoveryBuildMs:F0} validate={StudioSaveLibrary.RecoveryValidateMs:F0} join={StudioSaveLibrary.RecoveryCampaignJoinMs:F0} campaign={StudioSaveLibrary.RecoveryCampaignReadMs:F0}");
        MemorySample(step, "saved");
        if(!System.IO.File.Exists(target)||System.IO.File.GetLastWriteTimeUtc(target)<=previous)throw new Exception("no fresh recovery save");
        GD.Print($"RECOVERY bytes={new System.IO.FileInfo(target).Length}");
        if (step == 3 && SteamManager.QaIsolationActive && OS.GetEnvironment("GDT_STAGE_FAULT") == "1")
        {
            var slots = StudioSaveLibrary.RecoveryPaths().Select(p => ProjectSettings.GlobalizePath(p)).ToArray();
            static string HashSlot(string p)
            {
                using var stream = System.IO.File.OpenRead(p);
                return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
            }
            var before = slots.Select(HashSlot).ToArray();
            using var rejected = SaveFileIO.OpenScratch(System.IO.Path.GetDirectoryName(target));
            rejected.Write("{}"u8);
            try
            {
                DeskSaveRotation.StageAndValidate(rejected, slots, () => throw new System.Text.Json.JsonException("QA rejected"));
                throw new Exception("Invalid staging succeeded");
            }
            catch (System.Text.Json.JsonException e) when (e.Message == "QA rejected") { }
            if (!before.SequenceEqual(slots.Select(HashSlot))) throw new Exception("Rejected snapshot changed recovery");
            GD.Print("STAGE FAULT PASS slots=3");
        }
        // Diagnostic control only. The ordinary probe always reads the completed file.
        if(!openingOnly && OS.GetEnvironment("GDT_ENTRY_SAVE_ONLY_DIAGNOSTIC")=="1")
        {
            if(game.GameMonth!=step || game.Kernel.Month!=step || game.Kernel.Interrupted)throw new Exception("month");
            GD.Print($"SAVE ONLY DIAGNOSTIC month={step}");
            if(step==months)
            {
                GC.GetTotalMemory(true);
                MemorySample(step,"after-final-diagnostic-gc");
                GC.KeepAlive(game);
            }
            continue;
        }
        void VerifyReadback()
        {
            watch.Restart();
            using var save=SaveFileIO.ReadForLoad(path,out var clock,out var loaded,splitRecruitment:true);
            using(var proc=System.Diagnostics.Process.GetCurrentProcess()) GD.Print($"READ ms={watch.ElapsedMilliseconds} peakMiB={proc.PeakWorkingSet64/1048576}");
            MemorySample(step, "loaded");
            if(SaveFileIO.ReadFormatVersion(save.RootElement)!=1 || save.RootElement.TryGetProperty("__version",out _))throw new Exception("save format");
            GD.Print("SAVE FORMAT PASS version=1");
            int expected=openingOnly?0:step;
            if(clock.Month!=expected || loaded.Kernel.Month!=expected || loaded.Background.Month!=expected ||
                loaded.AnnualHistory.Snapshot.Firms.Count(f=>f.Active)!=active.Length ||
                game.AnnualHistory.SnapshotHash!=loaded.AnnualHistory.SnapshotHash ||
                !(snapshot.ServicePools ?? Array.Empty<WorldAnnualServicePool>()).SequenceEqual(
                    loaded.AnnualHistory.Snapshot.ServicePools ?? Array.Empty<WorldAnnualServicePool>()))
                throw new Exception("reload");
            GD.Print("RELOAD PASS");
            if(openingOnly)return;
            if(step==1)game.CheckBackgroundFirstMonth(loaded.Background);
            if(year==1980 && step==1)game.CheckCourtRemoval();
            if(game.GameMonth!=step || game.Kernel.Month!=step || game.Kernel.Interrupted)throw new Exception("month");
            loaded.Background.ValidateLedger(step);
            if (OS.GetEnvironment("GDT_FINANCE_TRACE")=="1") TraceFinance(loaded, step);
            if (OS.GetEnvironment("GDT_DM_GROWTH")=="1") {
                var samples = loaded.Kernel.DynamicMarket.Survey.RecentSamples;
                if (!samples.SequenceEqual(game.Kernel.DynamicMarket.Survey.RecentSamples)) throw new Exception("Survey readback mismatch");
                GD.Print($"SURVEY MATCH month={step} samples={samples.Count}");
            }
            if(OS.GetEnvironment("GDT_AI_100")=="1")game.CheckTierIdentityPool(loaded.Background,active.Length);
            var groups=loaded.Kernel.DynamicMarket.Cohorts.Groups;
            var sales = loaded.Kernel.DynamicMarket.Retail.Receipts.Values.Where(r => r.Month == step).ToArray();
            if (OS.GetEnvironment("GDT_PAYER_TRACE")=="1") foreach (var receipt in sales) {
                GD.Print("PAYER "+System.Text.Json.JsonSerializer.Serialize(new { step, receipt.ProductId, receipt.VendorId, receipt.Region, receipt.UnitMinor, receipt.Units, receipt.RefundedMinor, receipt.RevokedUnits, receipt.Payers }));
            }
            GD.Print($"RETAIL SALES month={step} rows={sales.Length} products={sales.Select(r=>r.ProductId).Distinct().Count()} units={sales.Sum(r=>(decimal)r.Units)} gross={sales.Sum(r=>(decimal)r.Units*r.UnitMinor)} refunded={sales.Sum(r=>(decimal)r.RefundedMinor)}");
            long runs=groups.Sum(g=>g.SavingsBuckets?.Sum(b=>b.Cells.Sum(c=>(long)c.Runs.Count)) ?? g.Layers.Count);
            long profiles=0,cells=0,historyRuns=0,spans=0;
            long savingsOnly=0, mixedBalances=0;
            foreach(var group in groups) if(group.SavingsBuckets != null) foreach(var bucket in group.SavingsBuckets) {
                profiles++; cells+=bucket.Cells.Count;
                if (bucket.Cells.Count > 1) {
                    int other = bucket.Cells.Select(c => (c.WalletMinor,c.LockedMinor,c.PendingMinor,c.DeferredRefundMinor,
                        c.SavingRoomMinor,c.CashByUse,c.OrdinaryRefundCarry)).Distinct().Count();
                    savingsOnly += bucket.Cells.Count - other;
                    mixedBalances += other - 1;
                }
                bool history=bucket.Profile.History.Count>0 || bucket.Profile.HistoryClusters.Count>0;
                foreach(var cell in bucket.Cells) foreach(var run in cell.Runs) {
                    if(history) historyRuns++;
                    spans+=run.Households.Count;
                }
            }
            GD.Print($"SAVINGS month={step} profiles={profiles} cells={cells} historyRuns={historyRuns} spans={spans}");
            GD.Print($"BALANCE month={step} savingsOnly={savingsOnly} other={mixedBalances}");
            GD.Print($"COHORT month={step} groups={groups.Count} runs={runs} people={groups.Sum(g=>g.Count)}");
        }
        VerifyReadback();
        if(openingOnly){GetTree().Quit(0);return;}
        var closed=game.BuildWorldDirectorySnapshot().Companies;
        if(closed.Any(c=>!c.IsOperating || c.IsHistorical || c.StatusKey is not ("active" or "controlled" or "restructuring"))) throw new Exception("inactive company after close");
        GD.Print($"ENTRY PASS monthMs={monthMs} activeAI={closed.Count(c=>!c.IsPlayer)} player={closed.Count(c=>c.IsPlayer)}");
        }
        using var finalProcess=System.Diagnostics.Process.GetCurrentProcess();
        long peakBytes=finalProcess.PeakWorkingSet64;
        if(peakBytes<=0 || peakBytes>4L*1024*1024*1024)throw new Exception($"Peak working set outside budget bytes={peakBytes} limit=4294967296");
        GD.Print($"MEMORY PASS peakBytes={peakBytes}");
        GD.Print($"TURN SUMMARY months={months} atLeast20s={overruns}");
        GetTree().Quit(0);
    }catch(Exception e){GD.Print("ENTRY FAIL "+e);GetTree().Quit(1);}}
}
public partial class GameManager {
    internal void CheckTierIdentityPool(L3World restored, int named)
    {
        int needed = checked(99100 - named);
        if (needed < 0 || named < 100) throw new Exception("Named tier outside capacity");
        static long[] SelectIds(L3World pool, int count) {
            var ids = new long[count];
            int used = 0;
            foreach (var segment in pool.Regions.SelectMany(r => r.Buckets).SelectMany(b => b.Segments).OrderBy(s => s.First)) {
                int take = (int)Math.Min(segment.Count, count - used);
                for (int i = 0; i < take; i++) ids[used++] = checked(segment.First + i);
                if (used == count) break;
            }
            if (used != count) throw new Exception("Insufficient active L3 IDs");
            for (int i = 1; i < used; i++) if (ids[i] <= ids[i-1]) throw new Exception("Overlapping L3 IDs");
            return ids;
        }
        var live = Industry.Background;
        if (live.ActiveCount != restored.ActiveCount || !SelectIds(live, needed).SequenceEqual(SelectIds(restored, needed)))
            throw new Exception("Tier candidate identity mismatch");
        GD.Print($"TIER ID PASS month={GameMonth} named={named} candidates={needed} remaining={live.ActiveCount-needed} total={checked(live.ActiveCount+named)}");
    }
    internal void CheckBackgroundOpening(){
        var pool=Industry.Background; pool.ValidateLedger(GameMonth);
        var snapshot = AnnualHistory.Snapshot;
        var annual = snapshot.ServicePools ?? Array.Empty<WorldAnnualServicePool>();
        if (AnnualHistory.StartYear == 2010 && annual.Length == 0)
            throw new Exception("2010 opening has no annual service pools");
        var annualByRegion = annual.ToLookup(row => row.RegionId, StringComparer.Ordinal);
        foreach (var region in pool.Regions)
        {
            var expected = annualByRegion[region.Id];
            var services = region.Buckets.Where(bucket => bucket.Sector == "services").ToArray();
            var totals = (services.Sum(bucket => bucket.Count), services.Sum(bucket => bucket.Staff),
                services.Sum(bucket => bucket.Cash), services.Sum(bucket => bucket.Revenue));
            if (totals != (expected.Sum(row => row.Count), expected.Sum(row => row.Staff),
                expected.Sum(row => row.Cash), expected.Sum(row => row.Revenue)))
                throw new Exception($"L3 opening service balances differ in {region.Id}");
            var expectedCohorts = expected.GroupBy(row => (row.FirstYear - AnnualHistory.StartYear) * 12)
                .OrderBy(cohort => cohort.Key).Select(cohort => (cohort.Key, cohort.Sum(row => row.Count)));
            var actualCohorts = services.SelectMany(bucket => bucket.Segments).GroupBy(segment => segment.Month)
                .OrderBy(cohort => cohort.Key).Select(cohort => (cohort.Key, cohort.Sum(segment => segment.Count)));
            if (!expectedCohorts.SequenceEqual(actualCohorts))
                throw new Exception($"L3 opening service founding cohorts differ in {region.Id}");
        }
        if (annualByRegion.Any(group => pool.Regions.All(region => region.Id != group.Key)))
            throw new Exception("L3 opening is missing an annual service region");
        GD.Print($"L3 SERVICE HANDOFF PASS rows={annual.Length} count={annual.Sum(row => row.Count)} staff={annual.Sum(row => row.Staff)} cash={annual.Sum(row => row.Cash)}");
        if(OS.GetEnvironment("GDT_OPEN_ONLY")=="1" && pool.ActiveCount>0){
            var before=System.Text.Json.JsonSerializer.Serialize(pool);
            var sample=System.Text.Json.JsonSerializer.Deserialize<L3World>(before);
            if(AnnualHistory.StartYear==2010 && AnnualHistory.WorldSeed==701){
                foreach(var sector in new[]{"art","audio","qa"})
                    if(!sample.TryBuyService(HomeRegion,sector,30000m))throw new Exception("L3 opening purchase "+sector);
                sample.Advance(1); sample.ValidateLedger(1);
                GD.Print("L3 OPEN ORDERS PASS art audio qa");
            }
            if(_uiLayer==null){ _uiLayer=new Control(); AddChild(_uiLayer); _uiLayer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); }
            var body=new VBoxContainer(); AddChild(body); DirectoryBackground(body)();
            var jump=(LineEdit)body.FindChild("BackgroundPage",true,false);
            jump.EmitSignal(LineEdit.SignalName.TextSubmitted,"9223372036854775807");
            var tree=(Godot.Tree)body.FindChild("WorldBackground",true,false);
            var root=tree.GetRoot();
            if(root.GetChildCount()!=(pool.ActiveCount-1)%12+1)throw new Exception("L3 page size");
            root.GetFirstChild().Select(0); tree.EmitSignal(Godot.Tree.SignalName.ItemActivated);
            if(_openPanel==null||!_openPanel.IsInsideTree()||_openPanel.FindChildren("*","Label",true,false).Count<5)throw new Exception("L3 details window");
            if(pool.CachedViews!=1||before!=System.Text.Json.JsonSerializer.Serialize(pool))throw new Exception("L3 inspection");
            GD.Print($"L3 UI PASS page={jump.Text} rows={root.GetChildCount()}"); body.QueueFree();
        }
        GD.Print($"L3 OPEN count={pool.ActiveCount} free={pool.Regions.Sum(x=>x.FreeWorkers)} "+string.Join(",",pool.Regions.SelectMany(x=>x.Buckets).GroupBy(b=>b.Sector).Select(g=>$"{g.Key}={g.Sum(b=>b.Count)} sales={g.Sum(b=>b.Revenue)}")));
    }
    internal void CheckBackgroundFirstMonth(L3World loaded)
    {
        var background = Industry.Background;
        if (background.Month != 1) throw new Exception("L3 did not settle the first month");
        background.ValidateLedger(1);
        loaded.ValidateLedger(1);
        var services = ServiceBalances(background);
        if (AnnualHistory.StartYear == 2010 && services.Sum(row => row.Payroll) <= 0m)
            throw new Exception("L3 services did not pay first-month wages");
        if (!services.SequenceEqual(ServiceBalances(loaded)))
            throw new Exception("L3 first-month service balances differ after reload");
        GD.Print($"L3 SERVICE MONTH PASS sales={services.Sum(row => row.Revenue)} payroll={services.Sum(row => row.Payroll)}");

        static (string Region, long Count, long Staff, decimal Cash, decimal Revenue, decimal Payroll)[] ServiceBalances(L3World world) =>
            world.Regions.OrderBy(region => region.Id, StringComparer.Ordinal).SelectMany(region => region.Buckets
                .Where(bucket => bucket.Sector == "services").Select(bucket =>
                    (region.Id, bucket.Count, bucket.Staff, bucket.Cash, bucket.Revenue, bucket.Payroll))).ToArray();
    }
    internal void CheckOpeningWrite(string path){if(!SaveGame(path,null))throw new Exception("opening save");}
    internal void CheckCourtRemoval(){
        var names = AnnualHistory.Snapshot.Firms.Where(firm => firm.Active).Select(firm => firm.Name).ToHashSet();
        var s = _competitor.Studios.FirstOrDefault(studio => names.Contains(studio.Name) && studio.IsOperating &&
            !studio.IsAcquired && !ControlsCorporateStudio(studio) && PopulationCompany(studio.Name) is { Id: > 0 })
            ?? throw new Exception("no eligible court removal target");
        int id=PopulationCompany(s.Name).Id;int before=BuildWorldDirectorySnapshot().Companies.Count;
        _competitor.FinishCourtClosure(s);
        if(_competitor.Studios.Contains(s)||Population.Active.Any(c=>c.Id==id)||Industry.Competitors.PendingDecisions.Any(d=>d.Name==s.Name)||
            Industry.CompetitorBoards.Any(b=>b.CompanyId==id)||BuildWorldDirectorySnapshot().Companies.Count!=before-1||
            !Population.Archive.Any(a=>a.Id==id&&a.Bankrupt))throw new Exception("court removal");
        GD.Print("COURT PASS activeRemoved=1");
    }
}
#endif
