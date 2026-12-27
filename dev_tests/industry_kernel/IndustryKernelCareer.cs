#if DEBUG
using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;

public partial class IndustryKernelCareer : Node
{
    private GameManager game;
    private const BindingFlags Access = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private object Call(string name, params object[] args) => typeof(GameManager).GetMethods(Access).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(game, args);
    private IndustryCampaignData Campaign => (IndustryCampaignData)typeof(GameManager).GetProperty("Industry", Access).GetValue(game);
    private void Decisions(string route,int month,StreamWriter commands)
    {
        var crew=game.GetNode<EmployeeManager>("EmployeeManager");
        void Log(string name,bool accepted) => commands.WriteLine($"{month}\t{name}\t{accepted}");
        if (route == "managed" && month > 252 && game.GetNode<ResourceManager>("ResourceManager").Money < 600000)
        {
            var teams = game.GetNode<TeamManager>("TeamManager");
            foreach (var team in teams.Teams.Where(t => t.Task == TeamTask.None))
                foreach (var contract in teams.AvailableContracts.OrderByDescending(c => c.Payment / c.RequiredMonths).ToArray())
                    if (teams.AcceptContract(team, contract)) { Log("accept-outsourcing", true); break; }
        }
        if(month==480 && route.StartsWith("scripted",StringComparison.Ordinal)) {
            // Story recruitment is a separate production path from the publicly drawn talent pool.
            commands.WriteLine($"{month}\tinput:hire-story-candidate\t0");
            Log("hire-scripted-recruit",crew.HireEmployee(crew.GenerateRecruit()));
        }
        else if (route == "managed" ? month >= 480 && crew.Employees.All(e => e.MonthsBeforeRetirement(game.GameMonth) < 120) : month == 480) {
            commands.WriteLine($"{month}\tinput:sign-first-public-candidate\t0");
            if(crew.PendingTalent.Count==0) crew.DrawCandidates(1,out _);
            if(crew.PendingTalent.FirstOrDefault() is {} hire) {
                var status=crew.SignCandidate(hire);Log("sign-candidate",status==EmployeeManager.DrawStatus.Ready);
                if(status!=EmployeeManager.DrawStatus.Ready)crew.PassCandidate(hire);
            }
        }
        if(!route.StartsWith("route-",StringComparison.Ordinal)) return;
        string id=route.Substring(6);
        var dev=game.GetNode<GameDevManager>("GameDevManager");
        if(id is "indie" or "vertical" or "channel") {
            var teams=game.GetNode<TeamManager>("TeamManager");
            foreach(var p in dev.Projects.ToArray()) {
                if(p.StagePlan is {PlannerId:0} plan) dev.AssignStagePlanner(p,plan,crew.Employees.FirstOrDefault(e=>dev.AvailableForPlanning(p,e)));
                if(p.Blueprint?.Prototype?.Phase==PrototypePhase.Review) {
                    if(game.PendingGarageDate(p))Call("ChooseIndustryDate",2);
                    dev.ResolvePrototype(p,PrototypeChoice.Commit);
                }
                if(GameDevManager.NeedsPlaytestReview(p))dev.TryApplyPlaytest(p,PlaytestChoice.Keep);
                if (GameDevManager.IsReleaseCandidate(p) && dev.CanReleaseNow(p)) {
                    dev.ReleaseGameDirect(p);
                    Log("release-game",p.IsReleased);
                }
            }
            if(month%12==1 && dev.Projects.All(p=>p.IsReleased) && teams.Teams.FirstOrDefault(t=>t.Task==TeamTask.None) is {} team){
                var p=dev.CreateProject("K"+month,GameGenre.SIM,GameTheme.Modern,Platform.PC,8,MarketingStrategy.LowKey,0,.35f);
                Log("start-game",p!=null && dev.StartDevelopment(p,team));
            }
        }
        if(month%12!=1) return;
        var empire=Campaign.Empire;
        var f=(EmpireFrame)Call("EmpireContext");
        if(id is "foundry" or "vertical") {
            if(!empire.Has(EmpireKind.Fab))Log("found-fab",empire.Found(f,EmpireKind.Fab));
            if(empire.Find(EmpireKind.Fab) is {} d && !empire.Assets.Any(a=>a.Kind==EmpireKind.Fab))Log("buy-plant",empire.BuyPlant(f,d,EmpireAssetClass.Packaging,"NA"));
        }
        if(id is "os" or "vertical") {
            foreach(var kind in new[]{EmpireKind.Software,EmpireKind.OS})if(!empire.Has(kind))Log("found-"+kind,empire.Found(f,kind));
            if(empire.Products.All(p=>p.Id!="office"))Log("launch-office",empire.Launch(f,"office","NA"));
        }
        if (id == "channel" && game.IndustryYear >= 2003 && game.GetNode<ServerManager>("ServerManager") is { HasNoServer: true } servers)
            Log("buy-channel-server", servers.UpgradeServer());
        if(id=="channel")foreach(var idea in IndustryCommerceConcept.All.Where(c=>c.Id is "royalty" or "store")) {
            if(game.IndustryYear>=idea.From && Campaign.Commerce.Trials.GetValueOrDefault(idea.Id)?.Joined is not >=0)Log("join-"+idea.Id,(bool)Call("JoinIndustryCommerce",idea));
        }
        if(id is "blue" or "vertical" && game.IndustryYear>=1986 && Campaign.Hardware.Products.Count==0){
            Campaign.Hardware.DraftName="Pilot"; Campaign.Hardware.Draft=new(){Form=IndustryDevice.Home,Price=149};
            Log("commission-hardware",(bool)Call("CommissionHardware"));
        }
    }
    private string Save() => (string)Call("BuildSaveJson");
    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            string dir = args[0], mode = args[1];
            var slot = "user://kernel-origin.json";
            GlobalSettings.EnsureLoaded();
            bool fresh = mode is "origin" or "os-model-origin" or "os-natural-origin";
            GlobalSettings.NewGame = fresh; GlobalSettings.LoadGame = !fresh;
            GlobalSettings.CustomSavePath = fresh ? "" : slot;
            StudioSaveLibrary.ActivePath = fresh ? null : slot;
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            if (!fresh) File.Copy(Path.Combine(dir, "origin.json"), ProjectSettings.GlobalizePath(slot), true);
            GD.Seed(198001);
            game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            bool headless = mode is "managed-headless" or "mature-fault" or "mature-fault-load";
            if (headless) game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(198001);
            game.Founder.HasCreated = fresh;
            game.Paused = true;
            await Frame(); GetTree().Root.AddChild(game); GetTree().CurrentScene = game;
            if (mode == "os-model-origin") {
                const string scenario = "user://kernel-os-scenario";
                Directory.CreateDirectory(ProjectSettings.GlobalizePath(scenario + "/data"));
                File.WriteAllText(ProjectSettings.GlobalizePath(scenario + "/" + IndustryScenarioMods.FileName), "{\"schema\":1,\"startYear\":2000}");
                if (!IndustryScenarioMods.Apply(new ModManifest { Id = "kernel_os_scenario", Folder = scenario }))
                    throw new Exception("Failed to apply later-start OS test scenario");
            }
            for (int i = 0; i < 180 && (game.Engines.Count == 0 || !headless && game.UiLayer.FindChild("ToggleTime", true, false) == null); i++) await Frame();
            if (game.Engines.Count == 0 || !game.HasStudioClock) throw new Exception("Career did not open");
            game.Paused = true; game.CloseAll(); Loc.SetLang(1);
            if (mode == "replay-locale-diff")
            {
                foreach (var run in new[] { "scripted-a", "scripted-locale" })
                {
                    string input = Path.Combine(dir, run + "-600.json");
                    File.WriteAllBytes(Path.Combine(dir, run + "-600-canonical.json"),
                        IndustryReplayWorld.Canonical(File.ReadAllText(input)));
                }
            }
            else if(mode=="archive") {
                Call("ShowIndustryDesk","archive");
                if(game.UiLayer.FindChild("ArchiveCabinet",true,false)==null)throw new Exception("archive navigation failed");
                var node=game.GetNode<GameDevManager>("GameDevManager");
                var p=node.CreateProject("Archive receipt",GameGenre.SIM,GameTheme.Modern,Platform.PC,8,MarketingStrategy.LowKey,0,.35f);
                game.RecordIndustryRelease(p);
                game.RecordIndustryMilestone("hw.first.design","industry.hardware.first.design","archive");
                if(!Campaign.Archive.Games.ContainsKey(p.DesktopId) || !Campaign.Archive.Events.ContainsKey("hw.first.design"))throw new Exception("archive hooks not invoked");
            }
            else if (fresh)
            {
                if (!(bool)Call("SaveGame",slot)) throw new Exception("Origin save failed");
                if (mode == "os-model-origin" && game.CampaignStartYear != 2000) throw new Exception("OS scenario epoch lost");
                File.Copy(ProjectSettings.GlobalizePath(slot),Path.Combine(dir,mode+".json"),true);
            }
            else if (mode is "legacy-assets" or "report-locale")
            {
                // Synthesize only the missing owner fields of an old slot. Use the actual wallet, save reader, sale and finance closer.
                var cash = game.GetNode<ResourceManager>("ResourceManager");
                var first = new IndustryHardwareLine { Process = 1 };
                var second = new IndustryHardwareLine { Process = 2 };
                if (!(bool)Call("InvestInLine",first,44000d) || !(bool)Call("InvestInLine",second,60000d)) throw new Exception("factory setup failed");
                Campaign.Hardware.Lines.Add(first); Campaign.Hardware.Lines.Add(second);
                game.RecordIndustryMilestone("hw.line/1","industry.hardware.milestone.line","1");
                game.RecordIndustryMilestone("hw.line/2","industry.hardware.milestone.line","2");
                Call("OnMonthEnd");
                string raw = Save(); var fixture = JsonNode.Parse(raw);
                var state = fixture["industryCampaign"];
                foreach (var line in state["Hardware"]["Lines"].AsArray()) line.AsObject().Remove("CapitalId");
                var fin = state["Kernel"]["Finance"].AsObject();
                foreach (string field in new[]{"LegacyBasisAllocated","BasisVouchers","LastLineId"}) fin.Remove(field);
                fin["Assets"] = JsonNode.Parse("[{\"Kind\":1,\"Start\":1,\"Cost\":104000}]");
                File.WriteAllText(ProjectSettings.GlobalizePath(slot),fixture.ToJsonString());
                double before = cash.Money;
                if (!(bool)Call("LoadGame",slot) || cash.Money!=before) throw new Exception("old asset restore mutated cash");
                var book = game.Kernel.Finance;
                var sell = Campaign.Hardware.Lines[1];
                if (!book.LegacyBasisAllocated || book.Assets.Count!=2 || book.Assets.Sum(a=>a.Cost)!=104000 ||
                    !book.BasisVouchers.Any(v=>v is {Source:IndustryBasisSource.MatchedReceipt,ReceiptAmount:44000}) ||
                    !book.BasisVouchers.Any(v=>v is {Source:IndustryBasisSource.Estimated,ReceiptAmount:60000})) throw new Exception("missing migration evidence");
                Campaign.Hardware.Lines.Remove(sell);
                Call("SellCapitalEquipment",sell.CapitalId,20000f,"stock","fixture","industry.rivals.income.divest");
                Call("OnMonthEnd");
                var closed = game.KernelLastStatement;
                if (Math.Abs(closed.Depreciation-44000d/96)>1e-7 || Math.Abs(closed.DisposalGain-(20000-60000*95d/96))>1e-7 ||
                    !(bool)Call("SaveGame",slot) || !(bool)Call("LoadGame",slot) || game.Kernel.Finance.BasisVouchers.Count(v=>v.Disposed)!=1)
                    throw new Exception("sale, depreciation, or second restore mismatch");
                if (mode == "report-locale") {
                    foreach (int language in new[]{1,0}) {
                        Loc.SetLang(language);
                        var panel = new VBoxContainer(); AddChild(panel);
                        Call("DrawIndustryAnnualCash",panel,1980,cash.AnnualCashHistory());
                        var labels = panel.FindChildren("*","Label",true,false).OfType<Label>().Select(l=>l.Text).ToArray();
                        string months = language == 0 ? "1980 年已结 2 个月" : "2 closed months in 1980";
                        var voucher = labels.Single(l => l.Contains(language == 0 ? "估算分摊" : "Estimated allocation"));
                        if (!labels.Contains(months) || !voucher.Contains("60,000") || !voucher.Contains("59,375") || voucher.Contains('{'))
                            throw new Exception("report template arguments missing");
                        GD.Print("KERNEL_REPORT " + months + " " + voucher); panel.Free();
                    }
                    CheckTranslatedReportTemplates(cash);
                }
                GD.Print(FormattableString.Invariant($"KERNEL_LEGACY_ASSETS retainedBasis=44000 retiredBasis={60000*95d/96} enteredCash=20000 depreciation={closed.Depreciation} gain={closed.DisposalGain}"));
            }
            else if (mode == "competitor-stock")
            {
                Call("OnMonthEnd");
                if (Campaign.Competitors.Month != 1 || Campaign.Competitors.DecisionMonth != 1 ||
                    Campaign.Population.Month != 1 || Campaign.Intelligence.Month != 1 || Campaign.Competitors.Firms.Count == 0)
                    throw new Exception("First rival close did not settle all monthly clocks and register company desks");
                string before = System.Text.Json.JsonSerializer.Serialize(Campaign.Competitors);
                Call("TickIndustryCampaign");
                if (!(bool)Call("SaveGame",slot) || !(bool)Call("LoadGame",slot) || System.Text.Json.JsonSerializer.Serialize(Campaign.Competitors) != before)
                    throw new Exception("Duplicate tick or save/load changed competitor commitments");
                var raw = JsonNode.Parse(Save());
                raw["industryCampaign"]["Competitors"]["Month"] = 2;
                using var corrupt = System.Text.Json.JsonDocument.Parse(raw.ToJsonString());
                var read = typeof(GameManager).GetMethod("ReadIndustryCampaign", BindingFlags.Static | BindingFlags.NonPublic);
                try { read.Invoke(null, new object[]{corrupt.RootElement,1}); throw new Exception("Future competitor month accepted"); }
                catch (TargetInvocationException e) when (e.InnerException is System.Text.Json.JsonException) { }
                // Founders join during the first quarterly market close, after that month's opening decisions.
                var founders = Campaign.Competitors.Firms.Select(d => d.Name).ToHashSet(StringComparer.Ordinal);
                Call("OnMonthEnd");
                if (Campaign.Competitors.Month != 2 || Campaign.Competitors.DecisionMonth != 2 ||
                    Campaign.Population.Month != 2 || Campaign.Intelligence.Month != 2 ||
                    !Campaign.Competitors.Firms.Any(d => founders.Contains(d.Name) && d.Close != null))
                    throw new Exception("Founding companies did not receive an opening decision snapshot on the next close");
                raw["industryCampaign"].AsObject().Remove("Competitors");
                File.WriteAllText(ProjectSettings.GlobalizePath(slot), raw.ToJsonString());
                if (!(bool)Call("LoadGame",slot)) throw new Exception("Old slot without competitor state rejected");
                Call("OnMonthEnd");
                if (Campaign.Competitors.Month != 2) throw new Exception("Old slot did not initialize monthly competitor decisions");
                double inventory = (double)Call("KernelInventory");
                var product = new IndustryHardwareProduct();
                Campaign.Hardware.Products.Add(product);
                product.ReceiveStock(3, 120); product.InTransit.Add(new(3, 2, 80));
                product.BinBook.Stock = 2; product.BinBook.Basis = 30; product.BinBook.Pending.Add(new(3, 1, 15));
                if ((double)Call("KernelInventory") - inventory != 245) throw new Exception("Cut inventory missing from combined cost");
                product.BinBook.Receive(3);
                if ((double)Call("KernelInventory") - inventory != 245) throw new Exception("Arrival double counted the cut lot");
                Campaign.Hardware.Products.Remove(product);
                GD.Print("KERNEL_COMPETITOR first=1 restored=1 founderDecision=2 oldSlot=2 invalidFuture=rejected flagship=200 cut=45 afterArrival=245");
            }
            else if (mode == "credit")
            {
                var cash = game.GetNode<ResourceManager>("ResourceManager");
                float before = cash.Money;
                if (game.FundStudioLoan(50000,1000000) || game.Loan.Principal != 0 || cash.Money != before)
                    throw new Exception("zero EBITDA admitted a loan or charged the wallet");
                // A controlled operating receipt uses the real wallet and feeds the normal rolling EBITDA calculation.
                cash.EarnMoney(200000,"game_sales"); Call("OnMonthEnd");
                before = cash.Money;
                float limit = game.Loan.GetMaxLoanAmount(before,0,0,false);
                if (!game.FundStudioLoan(50000,limit) || game.Loan.Principal != 50000 || cash.Money != before + 50000)
                    throw new Exception("positive cashflow, eligible loan failed");
                Call("OnMonthEnd"); float principal = game.Loan.Principal;
                if (principal is <=0 or >=50000 || game.KernelLastStatement.Interest <= 0 || !(bool)Call("SaveGame",slot) || !(bool)Call("LoadGame",slot) || game.Loan.Principal != principal)
                    throw new Exception("actual loan installment or restored balance failed");
                GD.Print(FormattableString.Invariant($"KERNEL_CREDIT loan=50000 principalAfterOneMonth={principal} interest={game.KernelLastStatement.Interest}"));
            }
            else if (mode is "fault-control" or "fault" or "fault-load" or "fault-phase" or "fault-late")
            {
                var cash = game.ResMgr;
                // Commands entered after the last disk checkpoint must survive rollback exactly once.
                if ((bool)typeof(GameManager).GetField("_tutorialOfferPending",Access).GetValue(game)) Call("ShowTutorialOffer");
                Call("AnswerTutorialOffer",false);
                game.Paused = false;
                Call("AdvanceStudioTime", .5f - game.MonthProgress);
                if (game.MonthProgress != .5f || game.Paused) throw new Exception("player clock did not reach mid-month");
                cash.SpendMoney(217, "research");
                Campaign.OperatingSystem.PendingLicensed = 12;
                var wallet = cash.Money;
                int revision = cash.CashbookRevision;
                string input = game.IndustryWorldHash();
                File.WriteAllText(Path.Combine(dir,mode+"-before.json"),Save());
                int saves = 0;
                ModAPI.RegisterSaveHandler("kernel-count-writes", () => { saves++; return ""; }, _ => {});
                int publications = 0;
                bool armed = mode != "fault-control";
                void Fail() {
                    if (!armed) return;
                    cash.SpendMoney(100, "research");
                    game.ReplayStreams.Get("test-aborted-command").Next();
                    game.PublishAfterMonth(() => publications++);
                    if ((bool)Call("SaveGame",slot) || (bool)Call("LoadGame",slot,false)) throw new Exception("slot accessible inside transaction");
                    throw new ApplicationException("kernel injected fault");
                }
                if (mode is "fault-phase" or "fault-late") ModMethodOverride.RegisterOverride(mode == "fault-phase" ? "monthly_PayRent" : "monthly_AutoSave", (_,_,original) => { original(); Fail(); return null; });
                else game.KernelAfterFinanceProbe = Fail;
                if (armed) {
                    for (int attempt = 0; attempt < 2; attempt++) {
                        int writes = saves;
                        try { Call("AdvanceStudioTime",.5f); throw new Exception("missing fault"); }
                        catch (TargetInvocationException e) when (e.GetBaseException().Message == "kernel injected fault") { }
                        int ordinaryWrites = saves - writes;
                        File.WriteAllText(Path.Combine(dir,mode+"-restored.json"),Save());
                        if (ordinaryWrites != 0 || publications != 0 || game.GameMonth != 0 || game.MonthProgress != .5f || game.Kernel.InFlight != null ||
                            cash.Money != wallet || cash.CashbookRevision != revision || input != game.IndustryWorldHash())
                            throw new Exception($"partial world after rollback month={game.GameMonth} progress={game.MonthProgress} cash={cash.Money} revision={cash.CashbookRevision}");
                    }
                    if (mode == "fault-load" && (!(bool)Call("SaveGame",slot) || !(bool)Call("LoadGame",slot))) throw new Exception("failed to resume player slot");
                }
                armed = false;
                game.Paused = false;
                int writesBefore = saves;
                Call("AdvanceStudioTime",.5f);
                if (saves != writesBefore || game.GameMonth != 1 || game.Kernel.Month != 1 || Campaign.OperatingSystem.Statement?.Installs != 12)
                    throw new Exception($"retry month={game.GameMonth}/{game.Kernel.Month} installs={Campaign.OperatingSystem.Statement?.Installs} writes={saves-writesBefore}");
                var outcomes = new List<string>();
                for (int i = 1; i <= 3; i++) {
                    if (i > 1) Call("OnMonthEnd");
                    outcomes.Add(game.IndustryWorldHash());
                    File.WriteAllText(Path.Combine(dir,mode+"-world-"+i+".json"),Save());
                }
                var control = Path.Combine(dir,"fault-control-hashes.txt");
                if (mode == "fault-control") File.WriteAllLines(control,outcomes);
                else if (!File.ReadAllLines(control).SequenceEqual(outcomes)) throw new Exception("retry diverged from clean control: " + string.Join(",",outcomes));
                GD.Print($"KERNEL_FAULT mode={mode} inputCash={wallet} inputRevision={revision} month=3 world={outcomes[^1]} ordinarySaveCalls=0");
            }
            else if (mode == "os-player-slot") CheckOsPlayerSlot(slot);
            else if (mode == "os-natural-career") await CheckNaturalOsCareer(dir);
            else if (mode == "os-certified-model") CheckCertifiedOsModel(slot);
            else if (mode == "os")
            {
                // Inject a pending OEM delivery at the OS boundary; all clock, ledger and restore calls are production code.
                Campaign.OperatingSystem.PendingLicensed = 12;
                Call("OnMonthEnd");
                var first = Campaign.OperatingSystem.Statement;
                if (first?.Installs != 12 || first.Royalties <= 0 || game.KernelLastStatement.Income < first.Royalties)
                    throw new Exception("OEM receipt missed the same finance close");
                if (Campaign.OperatingSystem.Statement?.Month != 1) throw new Exception("OS missed real market close");
                Call("TickIndustryCampaign");
                Call("OnMonthEnd");
                if (Campaign.OperatingSystem.Statement is not { Installs:0, Royalties:0 }) throw new Exception("OEM payment repeated");
                GD.Print(FormattableString.Invariant($"KERNEL_OS firstInstalls={first.Installs} firstRoyalties={first.Royalties} nextRoyalties={Campaign.OperatingSystem.Statement.Royalties}"));
                var raw = JsonNode.Parse(Save());
                if (Campaign.OperatingSystem.Statement?.Month != 2 || !(bool)Call("SaveGame",slot) || !(bool)Call("LoadGame",slot) || Campaign.OperatingSystem.LastMonth != 2)
                    throw new Exception("OS second month or normal restore failed");
                raw["industryCampaign"]["OperatingSystem"]["LastMonth"] = 3;
                using var damaged = System.Text.Json.JsonDocument.Parse(raw.ToJsonString());
                var read = typeof(GameManager).GetMethod("ReadIndustryCampaign", BindingFlags.Static | BindingFlags.NonPublic);
                try { read.Invoke(null, new object[]{damaged.RootElement,2}); throw new Exception("corrupt OS clock accepted"); }
                catch (TargetInvocationException e) when (e.InnerException is System.Text.Json.JsonException) { }
            }
            else if (mode is "jump" or "os-continuous" or "os-continuous-load")
            {
                var os = Campaign.OperatingSystem;
                os.PendingLicensed = 12;
                Call("OnMonthEnd");
                if (os.LicensedBase != 12 || os.Statement.Royalties != 90) throw new Exception("first OEM receipt");
                os.PendingLicensed = 4;
                game.ResMgr.EarnMoney(31,"outsource");
                if (!(bool)Call("SaveGame",slot) || !(bool)Call("LoadGame",slot)) throw new Exception("pending OEM slot");
                os = Campaign.OperatingSystem;
                var rules = IndustryOsRules.Read(Godot.FileAccess.GetFileAsString("res://scripts/HardwareEngineering/hw_os_balance.json"));
                if (mode == "jump") {
                    var calendar=(StudioCalendar)typeof(GameManager).GetField("_calendar",Access).GetValue(game);
                    game.GameMonth=119; game.MonthProgress=0;
                    typeof(GameManager).GetField("_settledBusinessDays",Access).SetValue(game,calendar.Start(119));
                    game.GetNode<EmployeeManager>("EmployeeManager").LastWorkMonth=game.IndustryTech.LastSettledMonth=119;
                    // QA has moved the business-day counter but not its daily consumers. The
                    // intermediate synthetic world is not a valid user slot until OnMonthEnd settles it.
                    byte[] durableSlot = File.ReadAllBytes(ProjectSettings.GlobalizePath(slot));
                    if ((bool)Call("SaveGame",slot) || !File.ReadAllBytes(ProjectSettings.GlobalizePath(slot)).SequenceEqual(durableSlot))
                        throw new Exception("incoherent QA clock overwrote the prior slot");
                    Call("OnMonthEnd");
                    if(!game.Kernel.World.Select(w=>w.Month).SequenceEqual(new[]{1,120}) || !game.Kernel.SkippedThrough.SequenceEqual(new[]{119}) ||
                        game.EconomicHistory.Closed.Single().Companies[IndustryEconomicHistory.Player].Receipts != 30 ||
                        os.Statement is not { Month:120, Installs:4, Royalties:30 } || Math.Abs(os.LicensedBase - (12*Math.Pow(rules.MonthlyRetention,119)+4)) > 1e-9)
                        throw new Exception("checkpoint gap aged or booked incorrectly");
                } else {
                    for (int month=2; month<=120; month++) {
                        if (month == 60 && mode.EndsWith("-load") && (!(bool)Call("SaveGame",slot) || !(bool)Call("LoadGame",slot))) throw new Exception("mid-run player slot");
                        Call("OnMonthEnd");
                        var receipt = Campaign.OperatingSystem.Statement;
                        if (receipt.Month != month || receipt.Royalties != (month==2 ? 30 : 0)) throw new Exception("missing/duplicate continuous receipt");
                    }
                    os = Campaign.OperatingSystem;
                    if (game.Kernel.World.Count != 120 || game.Kernel.SkippedThrough.Count != 0 ||
                        Math.Abs(os.LicensedBase - (12*Math.Pow(rules.MonthlyRetention,119)+4*Math.Pow(rules.MonthlyRetention,118))) > 1e-9)
                        throw new Exception("continuous OEM base");
                }
                if (!(bool)Call("SaveGame",slot) || !(bool)Call("LoadGame",slot)) throw new Exception("post-close player slot");
                Call("TickIndustryCampaign"); Call("OnMonthEnd");
                if(Campaign.OperatingSystem.Statement is not {Month:121, Installs:0, Royalties:0} || game.Kernel.Month!=121)throw new Exception("checkpoint month repeated");
                GD.Print(FormattableString.Invariant($"KERNEL_OS_CLOCK mode={mode} observed={game.Kernel.World.Count} licensed={Campaign.OperatingSystem.LicensedBase:R} month={game.GameMonth} world={game.IndustryWorldHash()}"));
            }
            else if (mode == "emergency-slot")
            {
                // A genuine prior 300-month slot has an unaccepted offer made before the recovery in cash.
                var input = JsonNode.Parse(File.ReadAllText(Path.Combine(dir,"origin.json")));
                int offered = (int)input["studioEventMonths"]["emergency_contract"];
                if (offered >= game.GameMonth) throw new Exception("Expected an earlier pending offer");
                var inbox = (System.Collections.IEnumerable)typeof(GameManager).GetField("_studioEvents",Access).GetValue(game);
                var item = inbox.Cast<object>().Single(e => (string)e.GetType().GetProperty("Key").GetValue(e) == "emergency_contract");
                var options = (GameManager.StudioEventOption[])item.GetType().GetProperty("Options").GetValue(item);
                float before = game.ResMgr.Money;
                float award = 50000 + offered * 1000;
                if (!options[0].Apply() || options[0].Apply() || game.ResMgr.Money != before + award)
                    throw new Exception("Restored emergency contract changed its original grant or paid twice");
                game.RemoveStudioEvent("emergency_contract");
                if (!(bool)Call("SaveGame",slot) || !(bool)Call("LoadGame",slot) || game.ResMgr.Money != before + award ||
                    JsonNode.Parse(Save())["studioEventMonths"].AsObject().ContainsKey("emergency_contract"))
                    throw new Exception("Claimed contract returned after save/load");
                GD.Print(FormattableString.Invariant($"KERNEL_EMERGENCY offered={offered} claimed={game.GameMonth} award={award:R}"));
            }
            else if (mode == "historical-slot")
            {
                // ReferenceOrigin is the untouched file written by the earlier build. Only the test slot is rewritten.
                var original = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "origin.json"))).AsObject();
                var meta = original["meta"].AsObject();
                int month = (int)meta["Month"];
                float cash = (float)meta["Money"];
                if (meta.ContainsKey("CampaignKind") || meta.ContainsKey("CampaignStartYear") || original.ContainsKey("industryCampaign") ||
                    game.HasIndustryCampaign || game.CampaignStartYear != StudioCalendar.LegacyStartYear ||
                    game.GameMonth != month || game.ResMgr.Money != cash || game.GetNode<EmployeeManager>("EmployeeManager").Employees.Count != original["employees"].AsArray().Count)
                    throw new Exception("Historical reference slot did not open with its original clock, wallet and roster");
                Call("OnMonthEnd");
                float after = game.ResMgr.Money;
                if (game.GameMonth != month + 1 || !(bool)Call("SaveGame", slot) || !(bool)Call("LoadGame", slot) ||
                    game.GameMonth != month + 1 || game.ResMgr.Money != after || game.HasIndustryCampaign)
                    throw new Exception("Historical slot failed its first month or save/load");
                Call("OnMonthEnd");
                if (game.GameMonth != month + 2 || !game.HasStudioClock) throw new Exception("Historical slot did not resume");
                GD.Print(FormattableString.Invariant($"KERNEL_HISTORICAL start={month} opening={cash:R} after={after:R} end={game.GameMonth} cash={game.ResMgr.Money:R}"));
            }
            else if (mode == "legacy-clock")
            {
                var old = JsonNode.Parse(Save()).AsObject();
                old["meta"].AsObject().Remove("CampaignKind");
                old["meta"].AsObject().Remove("CampaignStartYear");
                old.Remove("industryCampaign"); old.Remove("replaySimulation"); old.Remove("business");
                File.WriteAllText(ProjectSettings.GlobalizePath(slot),old.ToJsonString());
                if (!(bool)Call("LoadGame",slot) || game.HasIndustryCampaign || game.CampaignStartYear != StudioCalendar.LegacyStartYear)
                    throw new Exception("pre-epoch player slot");
                Call("OnMonthEnd");
                if (!(bool)Call("SaveGame",slot) || !(bool)Call("LoadGame",slot) || game.GameMonth != 1) throw new Exception("legacy clock round-trip");
                Call("OnMonthEnd"); if (game.GameMonth != 2) throw new Exception("legacy second month");
            }
            else if (mode == "migration")
            {
                Call("OnMonthEnd"); Call("OnMonthEnd");
                var old=JsonNode.Parse(Save()); old["industryCampaign"].AsObject().Remove("Kernel");
                File.WriteAllText(ProjectSettings.GlobalizePath(slot), old.ToJsonString());
                double cash=game.GetNode<ResourceManager>("ResourceManager").Money;
                if (!(bool)Call("LoadGame",slot) || game.Kernel.Month!=2 || game.Kernel.World.Count!=0 || cash!=game.GetNode<ResourceManager>("ResourceManager").Money) throw new Exception("incorrect old save baseline");
                Call("OnMonthEnd"); if(game.Kernel.World.Single().Month!=3 || !(bool)Call("SaveGame",slot) || !(bool)Call("LoadGame",slot)) throw new Exception("old slot continuation");
            }
            else
            {
                if(mode.StartsWith("funded",StringComparison.Ordinal) || mode.StartsWith("scripted",StringComparison.Ordinal)) game.GetNode<ResourceManager>("ResourceManager").SetCashDuringPlay(100000000,"cash_adjustment");
                Action method = headless ? game.CloseIndustryHeadlessMonth : typeof(GameManager).GetMethod("OnMonthEnd", Access).CreateDelegate<Action>(game);
                using var commands = new StreamWriter(Path.Combine(dir,mode+"-commands.tsv"),false) { AutoFlush = true };
                using var log = new StreamWriter(Path.Combine(dir,mode+".tsv"),false) { AutoFlush = true };
                log.WriteLine("month\tkernel\tnonKernelNumeric\tnonKernelFull\tworldDigest\tcash\thealthyHeads\tmaxShare\tplayerUnits\trivalUnits\tcloseUs\tcompetitorMonth");
                long directYear=0, dealerYear=0, rivalYear=0, regionalYear=0;
                long inventoryAdjusted() => Campaign.Hardware.ShippedUnits - Campaign.ExternalChannels.Shelves.Sum(s => (long)s.Units);
                long cumulativeRival() => Campaign.Rivals.Firms.Sum(f => f.ShippedModels.Values.Sum(m => (long)m.Players));
                long playerPrevious=inventoryAdjusted(), rivalPrevious=cumulativeRival();
                for (int i=1;i<=600;i++)
                {
                    int old = game.GameMonth;
                    if (headless || mode == "managed" || mode.StartsWith("funded",StringComparison.Ordinal) || mode.StartsWith("scripted",StringComparison.Ordinal) || mode.StartsWith("route-",StringComparison.Ordinal)) Decisions(headless ? "managed" : mode == "route-dealer" ? "route-blue" : mode,i,commands);
                    if (mode == "route-dealer" && Campaign.Hardware.Products.FirstOrDefault(p => p.FirstSale != null && !p.Retired) is {} product &&
                        game.GameMonth % 3 == 1 && game.ResMgr.Money >= 4000)
                        Call("BidDistribution","NA","hw/" + product.Id,4000);
                    if (i==301 && mode=="scripted-split" && (!(bool)Call("SaveGame",slot) || !(bool)Call("LoadGame",slot))) throw new Exception("mid-career save/load failed");
                    if (i==301 && mode=="scripted-locale") Loc.SetLang(0);
                    if (i == 301 && mode is ("mature-fault" or "mature-fault-load")) {
                        string priorWorld = game.IndustryWorldHash();
                        var ledger = game.Kernel.Finance;
                        var settlements = ledger.Statements;
                        var last = settlements[^1];
                        var wallet = game.ResMgr;
                        int revision = wallet.CashbookRevision;
                        game.KernelAfterFinanceProbe = () => {
                            wallet.SpendMoney(217,"research");
                            game.ReplayStreams.Get("mature-rollback-test").Next();
                            settlements.Clear();
                            throw new ApplicationException("mature rollback probe");
                        };
                        for (int attempt=0; attempt<2; ++attempt) {
                            try { method(); throw new Exception("Missing mature rollback exception"); }
                            catch (ApplicationException e) when (e.Message == "mature rollback probe") { }
                            if (game.GameMonth != 300 || game.Kernel.Finance != ledger || ledger.Statements != settlements ||
                                settlements.Count != 300 || !ReferenceEquals(last,settlements[^1]) || wallet.CashbookRevision != revision ||
                                game.IndustryWorldHash() != priorWorld) throw new Exception("Mature rollback lost wallet, history, clock or random state");
                        }
                        game.KernelAfterFinanceProbe = null;
                        if (mode == "mature-fault-load" && (!(bool)Call("SaveGame",slot) || !(bool)Call("LoadGame",slot)))
                            throw new Exception("Mature retry could not use the player slot");
                    }
                    game.MonthProgress=0;
                    long start=Stopwatch.GetTimestamp(); method();
                    double us=Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                    if (game.GameMonth != old+1 || game.Kernel.Month != game.GameMonth) break;
                    if (Campaign.Competitors.Month != i) throw new Exception($"Competitor month {Campaign.Competitors.Month} after close {i}");
                    var world=game.Kernel.World[^1]; var stmt=game.KernelLastStatement;
                    string published="-", external="-", all="-", worldDigest="-";
                    if (i<=3 || i%12==0) {
                        string raw=Save(); worldDigest=IndustryReplayWorld.Hash(raw);
                        var save=JsonNode.Parse(raw).AsObject(); save["industryCampaign"].AsObject().Remove("Kernel");
                        var numeric=new StringBuilder(); Canonical(save,numeric,false); var full=new StringBuilder();Canonical(save,full,true);all=Hash(full.ToString());
                        external=Hash(numeric.ToString()); published=game.Kernel.Digest();
                        if (i<=3 || i==600) File.WriteAllText(Path.Combine(dir,mode+"-"+i+".json"), save.ToJsonString());
                    }
                    log.WriteLine(FormattableString.Invariant($"{i}\t{published}\t{external}\t{all}\t{worldDigest}\t{stmt.Closing}\t{world.HealthyHeads}\t{world.LargestShare}\t{world.PlayerShipments}\t{world.RivalShipments}\t{us:F1}\t{Campaign.Competitors.Month}"));
                    long playerNow=inventoryAdjusted(), rivalNow=cumulativeRival();
                    long dealer=Campaign.ExternalChannels.Receipts.Where(r=>r.Month==i && r.Item.StartsWith("hw/",StringComparison.Ordinal)).Sum(r=>(long)r.Units);
                    if (world.PlayerShipments != playerNow-playerPrevious || world.RivalShipments != rivalNow-rivalPrevious)
                        throw new Exception($"Hardware unit reconciliation failed in month {i}: player {world.PlayerShipments}/{playerNow-playerPrevious}, rival {world.RivalShipments}/{rivalNow-rivalPrevious}");
                    directYear+=world.PlayerShipments-dealer; dealerYear+=dealer; rivalYear+=world.RivalShipments;
                    regionalYear+=Campaign.Empire.Markets.Values.Sum(area=>area.Books.Where(b=>b.Month==i).Sum(b=>b.Sales.Sum(x=>(long)x)));
                    playerPrevious=playerNow; rivalPrevious=rivalNow;
                    if(i % 12 == 0 && game.CalendarYearAt(i-1) is 1985 or 2000 or 2015 or 2025) {
                        var annual=game.EconomicHistory.Years.Single(y=>y.ThroughMonth==i);
                        var releases=game.EconomicHistory.Closed.SelectMany(m=>m.Titles.Values).ToArray();
                        var known=releases.Where(t=>t.DevelopmentCost.HasValue).ToArray();
                        var named=game.EconomicHistory.Closed.SelectMany(m=>m.Companies.Values).GroupBy(c=>c.Id,StringComparer.Ordinal)
                            .Select(g=>new {Id=g.Key,Amount=g.Sum(c=>c.Receipts)}).OrderByDescending(c=>c.Amount).ThenBy(c=>c.Id,StringComparer.Ordinal).First();
                        var top=annual.Companies.First();
                        if (annual.ObservedMonths!=12 || known.Length!=annual.CostSamples || releases.Length!=annual.Releases ||
                            known.Select(r=>r.DevelopmentCost).Average()!=annual.AverageDevelopmentCost || top.Id!=named.Id || top.Receipts!=named.Amount)
                            throw new Exception("Economic history differs from monthly receipts at " + i);
                        long units=game.Kernel.World.TakeLast(12).Sum(w=>w.PlayerShipments+w.RivalShipments);
                        var evidence=new {year=game.CalendarYearAt(i-1),directYear,dealerYear,rivalYear,regionalYear,annual};
                        File.WriteAllText(Path.Combine(dir,$"{mode}-anchor-{evidence.year}.json"),System.Text.Json.JsonSerializer.Serialize(evidence));
                        GD.Print(FormattableString.Invariant($"KERNEL_ANCHOR year={evidence.year} hardwareRecorded={units} directUnits={directYear} dealerUnits={dealerYear} rivalUnits={rivalYear} regionalHouseholds={regionalYear} releases={annual.Releases} knownCosts={annual.CostSamples} playerCosts={annual.PlayerSamples} meanCost={annual.AverageDevelopmentCost} topReportedRevenue={top.Receipts} healthy={world.HealthyHeads} share={world.LargestShare}"));
                    }
                    if (i % 12 == 0) {
                        if (dealerYear > 0) GD.Print($"KERNEL_DEALER month={i} units={dealerYear}");
                        directYear=dealerYear=rivalYear=regionalYear=0;
                    }
                    if (!game.HasStudioClock) break;
                    if (i%12==0) { game.CloseAll(); await Frame(); }
                }
            }
            if (mode.StartsWith("route-",StringComparison.Ordinal) || mode.StartsWith("funded",StringComparison.Ordinal) || mode.StartsWith("scripted",StringComparison.Ordinal)) {
                var w=game.Kernel.World.LastOrDefault();
                File.WriteAllText(Path.Combine(dir,mode+"-end.json"), System.Text.Json.JsonSerializer.Serialize(new {game.GameMonth,observed=w?.Month,game.HasStudioClock, cash=game.GetNode<ResourceManager>("ResourceManager").Money, walls=w?.Walls, games=game.GetNode<GameDevManager>("GameDevManager").CompletedProjects.Count, hardware=Campaign.Hardware.ShippedUnits, ceremony=Campaign.Frontiers.CeremonyMonth, debt=game.KernelLastStatement?.Debt, products=Campaign.Empire.Products.Count, assets=Campaign.Empire.Assets.Count}));
            }
            if (headless && game.FindChildren("*","Control",true,false).Count != 0) throw new Exception("Headless career instantiated UI controls");
            GD.Print("KERNEL_CAREER_DONE "+mode+" month="+game.GameMonth+" observed="+game.Kernel.Month);
            GetTree().Quit();
        }
        catch(Exception e) { GD.PrintErr("KERNEL_CAREER_ERROR "+e);GetTree().Quit(1); }
    }
    private Task CheckNaturalOsCareer(string dir)
    {
        Task run = null;
        StartNaturalOsCareer(dir, ref run);
        return run ?? throw new InvalidOperationException("Natural OS driver was not included in this test build");
    }
    partial void StartNaturalOsCareer(string dir, ref Task run);

    private void CheckNoOwnHardware()
    {
        var hw = Campaign.Hardware;
        if (hw.Products.Count != 0 || hw.Lines.Count != 0 || hw.ShippedUnits != 0)
            throw new Exception("Expected a studio with zero owned hardware products, lines and shipments");
    }

    private void PressOsButton(string caption)
    {
        var page = new VBoxContainer();
        AddChild(page);
        try {
            game.BuildIndustryOperatingSystem(page);
            var button = page.FindChildren("*", "Button", true, false).OfType<Button>()
                .Single(b => b.Text.StartsWith(caption, StringComparison.Ordinal));
            if (button.Disabled) throw new Exception($"OS action disabled at month {game.GameMonth}: {caption}");
            button.EmitSignal(Button.SignalName.Pressed);
        } finally { page.Free(); }
    }

    private void CheckOsPlayerSlot(string slot)
    {
        CheckNoOwnHardware();
        float opening = game.ResMgr.Money;
        PressOsButton(Loc.Tr("industry.os.node.Timer"));
        int due = Campaign.Hardware.Engineering.ResearchDue;
        double cost = HardwareEngineeringBalance.Get("osResearchCost");
        if (due != 2 || game.ResMgr.Money != opening - cost) throw new Exception("OS research purchase");
        Call("OnMonthEnd");
        if (!(bool)Call("SaveGame", slot) || !(bool)Call("LoadGame", slot) || Campaign.Hardware.Engineering.ResearchDue != due)
            throw new Exception("Research in progress failed player-slot round trip");
        Call("OnMonthEnd");
        var os = Campaign.OperatingSystem;
        if (Campaign.Hardware.Engineering.Researched != HardwareEngineeringPlugin.Timer || os.KernelMonth != due || os.LastMonth != due ||
            Campaign.Hardware.LastMonth == due || !(bool)Call("SaveGame", slot)) throw new Exception("No-factory OS research completion");
        CheckNoOwnHardware();
        byte[] good = File.ReadAllBytes(ProjectSettings.GlobalizePath(slot));
        using var savedSlot = SaveFileIO.Read(slot);
        string world = game.IndustryWorldHash();
        float cash = game.ResMgr.Money;
        int revision = game.ResMgr.CashbookRevision;
        foreach (string watermark in new[]{"LastMonth", "KernelMonth"}) {
            var bad = JsonObject.Create(savedSlot.RootElement);
            var data = bad["industryCampaign"]["OperatingSystem"];
            data[watermark] = due + 1;
            if (watermark == "LastMonth") data["Statement"]["Month"] = due + 1;
            string badSlot = "user://future-os-" + watermark + ".json";
            File.WriteAllText(ProjectSettings.GlobalizePath(badSlot), bad.ToJsonString());
            if ((bool)Call("LoadGame", badSlot) || !ReferenceEquals(Campaign.OperatingSystem, os) || game.GameMonth != due ||
                game.ResMgr.Money != cash || game.ResMgr.CashbookRevision != revision || game.IndustryWorldHash() != world)
                throw new Exception("Future OS watermark accepted or mutated live world: " + watermark);
            GD.Print($"KERNEL_OS_REJECT watermark={watermark} saved={due} future={due+1} wallet={cash:R} unchanged=true");
        }
        if (!good.SequenceEqual(File.ReadAllBytes(ProjectSettings.GlobalizePath(slot))) || !(bool)Call("LoadGame", slot))
            throw new Exception("Prior player slot lost after rejected load");
        Call("TickIndustryCampaign"); Call("OnMonthEnd");
        CheckNoOwnHardware();
        if (Campaign.OperatingSystem.KernelMonth != due + 1 || Campaign.OperatingSystem.LastMonth != due + 1 ||
            Campaign.Hardware.Engineering.ResearchDue != -1) throw new Exception("OS clock did not resume");
        GD.Print($"KERNEL_OS_LAB cost={cost} complete={due} resumed={game.GameMonth} ownProducts=0 ownLines=0 ownUnits=0");
    }

    private void CheckCertifiedOsModel(string slot)
    {
        var rules = IndustryOsRules.Read(Godot.FileAccess.GetFileAsString("res://scripts/HardwareEngineering/hw_os_balance.json"));
        void AdvanceMonth() {
            int before = game.GameMonth;
            Call("OnMonthEnd");
            if (game.GameMonth != before + 1) throw new Exception($"OEM career stopped at {before}");
        }
        // The later-start scenario produces compatible retail devices. Set only compiler maturity to the publishing gate.
        if (game.GameMonth != 0 || game.CampaignStartYear != 2000 || !game.IndustryTech.CompilerAvailable)
            throw new Exception("Certified model test needs the 2000 opening slot from os-model-origin");
        game.IndustryTech.CompilerMaturity = rules.CompilerMaturity;
        CheckNoOwnHardware();
        Campaign.Hardware.Draft.Architecture = 2;
        foreach (string node in new[]{"Timer", "Preempt", "Hal"}) {
            string caption = Loc.Tr("industry.os.node." + node);
            PressOsButton(caption);
            int due = Campaign.Hardware.Engineering.ResearchDue;
            if (due <= game.GameMonth) throw new Exception("OS research did not start: " + node);
            while (game.GameMonth < due) AdvanceMonth();
            PressOsButton(caption);
        }
        PressOsButton(Loc.Tr("industry.os.kernel.Balanced"));
        PressOsButton(string.Format(Loc.Tr("industry.os.buildGui"), rules.GuiCost));
        PressOsButton(Loc.Tr("industry.os.model.Oem"));
        if (Campaign.OperatingSystem.Release?.Distribution != IndustryOsDistribution.Oem) throw new Exception("OEM release failed");

        // Choose a current model with an actual retail history, a solvent independent buyer and the highest recent volume.
        IndustryRivalFirm firm = null;
        while (firm == null && game.GameMonth < 48) {
            AdvanceMonth();
            firm = (from sale in Campaign.MarketDeviceSales where sale.Month == game.GameMonth
                    from rival in Campaign.Rivals.Firms where rival.Name == sale.Maker && rival.ModelQuarter == sale.ModelQuarter
                    && (bool)Call("IndependentRival", rival) && ((AIStudio)Call("RivalStudio", rival.Name)).Money > 10000
                    orderby sale.Units descending, sale.CompanyId select rival).FirstOrDefault();
        }
        if (firm == null) throw new Exception("No eligible rival retail model");
        string maker = firm.Name;
        int model = firm.ModelQuarter, signed = game.GameMonth;
        string driver = $"rival/{maker}/{model}";
        long baseline = firm.ShippedModels[model].Players;
        double support = rules.CertificationCost + rules.SupportMonths * rules.SupportPerMonth;
        string modelName = maker + " · " + Call("EngineeringDate", firm.ShippedModels[model].FirstShipment);
        PressOsButton(string.Format(Loc.Tr("industry.os.certify"), modelName, support));
        if (Campaign.OperatingSystem.Drivers.Count != 1 || Campaign.OperatingSystem.Drivers[driver].Observed != baseline ||
            game.ResMgr.Cashbook.Last().Amount != -support) throw new Exception("Certifying the SKU did not establish the sale baseline");
        while (firm.ShippedModels[model].Players == baseline && game.GameMonth < signed + 36) {
            AdvanceMonth();
            if (Campaign.OperatingSystem.Statement is not { Installs:0, Royalties:0 }) throw new Exception("Charged before incremental shipments");
        }
        int retailMonth = game.GameMonth;
        long total = firm.ShippedModels[model].Players, delta = total - baseline;
        long retail = Campaign.MarketDeviceSales.Where(s => s.Month > signed && s.Maker == maker && s.ModelQuarter == model).Sum(s => (long)s.Units);
        if (delta <= 0 || delta != retail || Campaign.OperatingSystem.PendingLicensed != 0 || Campaign.OperatingSystem.Drivers[driver].Observed != baseline ||
            !(bool)Call("SaveGame", slot)) throw new Exception($"No unbilled retail increment: {driver}, {baseline}->{total}, receipts={retail}");
        ResourceManager.CashEntry[] PlayerVouchers() => game.ResMgr.Cashbook.Where(e => e.ReasonKey == "industry.os.cash.oem").ToArray();
        StudioCashVoucher[] BuyerVouchers() => ((CompetitorLegalCompany)Call("PopulationCompany", maker)).CashBook.Vouchers
            .Where(v => v.Kind == StudioCashKind.Royalty && v.Source == "player-os").ToArray();
        string directWorld = null;
        foreach (bool reload in new[]{false,true}) {
            if (reload && !(bool)Call("LoadGame", slot)) throw new Exception("Unbilled retail slot did not load");
            if (PlayerVouchers().Length != 0 || BuyerVouchers().Length != 0) throw new Exception("Unexpected opening OEM vouchers");
            AdvanceMonth();
            var os = Campaign.OperatingSystem;
            var statement = os.Statement;
            double adoption = rules.LicensedAdoption;
            if (Campaign.Rivals.Firms.Any(f => f.EntrantKey == 4 && (bool)Call("IndependentRival", f))) adoption /= 1 + rules.OpenAdoption;
            long units = (long)Math.Floor(delta * Math.Clamp(adoption * (1 + rules.SdkAdoption * game.IndustryTech.SdkEase), 0, 1));
            double unitPrice = rules.OemFee * (double)Call("DipRate", maker);
            var paid = BuyerVouchers().Single();
            var received = PlayerVouchers().Single();
            var cashbook = game.ResMgr.Cashbook;
            float previous = cashbook.TakeWhile(e => e != received).Last().Balance;
            if (units <= 0 || os.Drivers[driver].Observed != total || statement.Month != retailMonth + 1 || statement.Installs != units ||
                statement.Royalties != units * unitPrice || received.Category != "engine_license" || received.Amount != statement.Royalties ||
                received.Balance - previous != received.Amount || paid.Month != statement.Month || paid.Amount != -received.Amount ||
                game.KernelLastStatement.Month != statement.Month || game.KernelLastStatement.Receipts < received.Amount)
                throw new Exception($"OEM mismatch {driver} units={units}/{statement.Installs}, price={unitPrice:R}, statement={statement.Royalties:R}, buyer={paid.Amount:R}, wallet={received.Amount:R}");
            CheckNoOwnHardware();
            GD.Print(FormattableString.Invariant($"KERNEL_OS_MODEL reload={reload} maker={maker} model={model} signed={signed} baseline={baseline} retailMonth={retailMonth} shipped={total} retailDelta={retail} close={statement.Month} installs={units} carry={os.Drivers[driver].InstallCarry:R} unitPrice={unitPrice:R} buyer={paid.Amount:R} wallet={received.Amount:R} day={received.Day} before={previous:R} after={received.Balance:R} ownUnits=0"));
            string world = game.IndustryWorldHash();
            if (reload && directWorld != world) throw new Exception("Player reload changed OEM world outcome");
            directWorld = world;
            int revision = game.ResMgr.CashbookRevision;
            Call("TickIndustryCampaign");
            if (game.ResMgr.CashbookRevision != revision || game.IndustryWorldHash() != world || os.Statement != statement ||
                PlayerVouchers().Length != 1 || BuyerVouchers().Length != 1) throw new Exception("Same-month duplicate OEM postings");
        }
        if (!(bool)Call("SaveGame", slot) || !(bool)Call("LoadGame", slot)) throw new Exception("Paid OEM slot did not round-trip");
        Call("TickIndustryCampaign"); AdvanceMonth();
        if (Campaign.OperatingSystem.Statement is not { Installs:0, Royalties:0 } || Campaign.OperatingSystem.Drivers[driver].Observed != total ||
            PlayerVouchers().Length != 1 || BuyerVouchers().Length != 1) throw new Exception("Paid OEM contract charged again");
        CheckNoOwnHardware();
        if (!(bool)Call("SaveGame", slot)) throw new Exception("Final OEM evidence slot failed");
        GD.Print($"KERNEL_OS_MODEL_NEXT month={game.GameMonth} installs=0 royalties=0 buyerVouchers=1 playerVouchers=1 worldAtReceipt={directWorld}");
    }

    private void CheckTranslatedReportTemplates(ResourceManager cash)
    {
        // A fixture dictionary with reordered arguments distinguishes lookup-before-format from English fallback.
        int language = Array.IndexOf(Loc.LangNames, "fr");
        int previousLanguage = Loc.CurrentLang;
        var tables = (Dictionary<string, string>[])typeof(Loc).GetField("InlineTexts", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        var previous = tables[language];
        var panel = new VBoxContainer();
        AddChild(panel);
        try
        {
            tables[language] = new(previous, StringComparer.Ordinal) {
                ["{0} closed months in {1}"] = "year={1} months={0}",
                ["Equipment {0} · {1} · vintage {2} · cost {3} · basis removed {4}"] = "net={4} cost={3} vintage={2} source={1} equipment={0}",
                [", day {0} original posting {1}"] = " receipt={1} day={0}" };
            Loc.SetLang(language);
            Call("DrawIndustryAnnualCash", panel, 1980, cash.AnnualCashHistory());
            var labels = panel.FindChildren("*", "Label", true, false).OfType<Label>().Select(l => l.Text).ToArray();
            var voucher = labels.Single(label => label.StartsWith("net=", StringComparison.Ordinal)).Replace("\u2066", "").Replace("\u2069", "");
            if (!labels.Contains("year=1980 months=2") || !voucher.StartsWith("net=¥59,375 cost=¥60,000 vintage=1 source=", StringComparison.Ordinal) ||
                !voucher.EndsWith(" equipment=2 receipt=¥60,000 day=1", StringComparison.Ordinal))
                throw new Exception("Report ignored the translated format or argument order");
            GD.Print("KERNEL_REPORT_TEST_DICTIONARY year=1980 months=2 " + voucher);
        }
        finally
        {
            tables[language] = previous;
            Loc.SetLang(previousLanguage);
            panel.Free();
        }
    }
    private static void Canonical(JsonNode n,StringBuilder output,bool strings)
    {
        if (n is JsonObject obj) {
            output.Append('{'); foreach(var pair in obj.OrderBy(p=>p.Key,StringComparer.Ordinal)) { output.Append(System.Text.Json.JsonSerializer.Serialize(pair.Key)); Canonical(pair.Value,output,strings); } output.Append('}');
        } else if(n is JsonArray array) { output.Append('['); foreach(var item in array) Canonical(item,output,strings);output.Append(']'); }
        else if(n is JsonValue v && (strings || v.GetValueKind()!=System.Text.Json.JsonValueKind.String)) output.Append(v.ToJsonString()).Append(',');
    }
}
#endif
