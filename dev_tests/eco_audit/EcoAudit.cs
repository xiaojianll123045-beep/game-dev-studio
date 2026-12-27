#if DEBUG
using Godot;
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

public partial class EcoAudit : Node
{
    private const string Slot = "user://audit.json";
    private GameManager game;
    private int failures;
    private void Check(string name, Action run)
    {
        try { run(); GD.Print("AUDIT PASS " + name); }
        catch (Exception e) { failures++; GD.PrintErr($"AUDIT FAIL {name} {e}"); }
    }
    public override async void _Ready()
    {
        try
        {
            if (!SteamManager.QaIsolationActive || SteamManager.Initialized || DisplayServer.GetName() != "headless")
                throw new Exception("Require isolated QA profile");
            var args = OS.GetCmdlineUserArgs();
            string mode = args[0];
            int from = args.Length > 1 ? int.Parse(args[1]) : 0;
            int end = args.Length > 2 ? int.Parse(args[2]) : from;
            bool resume = args.Length > 3;
            GD.Print($"AUDIT RUN {mode} {from}..{end} {typeof(EcoAudit).Assembly.ManifestModule.ModuleVersionId}");
            GlobalSettings.EnsureLoaded(); GlobalSettings.Language = 1; Loc.Init();
            if (resume)
            {
                string path = Path.GetFullPath(args[3]);
                string root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot")) + Path.DirectorySeparatorChar;
                if (!path.StartsWith(root + "eco-", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(path) != "checkpoint.json") throw new Exception("Fixture path");
                var bytes = File.ReadAllBytes(path);
                GD.Print("AUDIT INPUT " + Convert.ToHexString(SHA256.HashData(bytes)));
                File.WriteAllBytes(ProjectSettings.GlobalizePath(Slot), bytes);
                if (!SaveFileIO.Inspect(Slot, out _, out bool draft) || draft) throw new Exception("Invalid checkpoint");
            }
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
            GD.Print($"AUDIT START {from} {game.IndustryWorldHash()}");
            if (mode == "suite") Suite();
            if (mode == "batch") Check(mode, AuditBatch);
            if (mode == "desktop") Check(mode, game.GetNode<GameDevManager>("GameDevManager").EcoDesktopMediaComparison);
            if (mode == "media-reorder")
            {
                game.GetNode<GameDevManager>("GameDevManager").AuditMediaReorder(resume);
                if (!resume) game.AuditCheckpoint(Slot);
                GD.Print("AUDIT PASS media-reorder");
            }
            if (mode is "media-replay" or "media-control" or "warehouse-replay")
            {
                string inputDirectory = resume ? Path.GetDirectoryName(Path.GetFullPath(args[3])) : null;
                if (resume) game.AuditWorldSnapshot("reopened", Path.Combine(inputDirectory, "pre-save.canonical.json"));
                else
                {
                    if (mode == "media-replay") game.GetNode<GameDevManager>("GameDevManager").AuditMediaReorder(false);
                    if (mode == "warehouse-replay") game.AuditWarehouseOpening();
                    game.AuditWorldCheckpoint(Slot);
                }
                for (int m = from + 1; m <= end; m++)
                {
                    if (!game.StepIndustryMonth() || game.GameMonth != m || game.Kernel.Month != m)
                        throw new Exception("Stopped before M" + m);
                    if (mode == "warehouse-replay") game.AuditWarehouseClose(m);
                    game.AuditWorldSnapshot("m" + m, resume ? Path.Combine(inputDirectory, "m" + m + ".canonical.json") : null);
                }
                if (mode == "warehouse-replay") game.AuditWarehouseFinalSave(Slot);
                GD.Print("AUDIT PASS " + mode);
                GetTree().Quit(0);
                return;
            }
            if (mode == "bank") Check(mode, game.AuditBankSettlement);
            if (mode == "warehouse-priority")
            {
                if (!resume) game.AuditWarehousePriorityOpening(Slot);
                game.AuditWarehousePriorityPayments();
                game.AuditWarehouseFinalSave(Slot);
                GD.Print("AUDIT PASS warehouse-priority");
                GetTree().Quit(0);
                return;
            }
            if (mode == "bank-exact") Check(mode, () => game.AuditExactBankTransfer(resume, Slot));
            if (mode == "warehouse-transfer") Check(mode, game.AuditWarehouseOwnerTransfer);
            if (mode is "startup-ai-order-audit" or "startup-player-order-audit" or "startup-media-audit")
                Check(mode, () => game.AuditStartupCommitments(mode));
            if (mode == "capital") game.AuditPaidIn();
            if (mode == "parity") Check(mode, game.AuditAiParity);
            if (mode == "independent") Check(mode, game.DebugEcoIndependentOs);
            if (mode == "console") Check(mode, game.DebugEcoConsoleLaunch);
            if (mode == "estate") Check("tech-estate", game.DebugEcoTechEstate);
            if (mode == "lifecycle") Check(mode, game.CheckEcoTierLifecycle);
            if (mode == "office") Check(mode, game.VerifyEcoOffices);
            if (mode == "execution")
            {
                int mask = game.EcoCostCheckExecution();
                GD.Print("AUDIT EXECUTION mask=" + mask);
                if (mask != 3) throw new Exception("Missing dispatch or mixed execution");
            }
            if (mode == "rent") game.AuditLease();
            if (mode is "scarce" or "stocked") game.GetNode<GameDevManager>("GameDevManager").AuditStock(mode == "scarce" ? 20 : 100);
            if (mode == "legacy") Check("legacy-entry", () => GD.Print(game.EcoEntryAudit()));
            for (int m = from + 1; m <= end; m++)
            {
                game.AuditTreatment(mode);
                if (!game.StepIndustryMonth()) throw new Exception("Stopped before M" + m);
                int count = game.EcoCoreAssertMonth(m);
                if (count != EconomicRegionCatalog.ActiveIds.Count) throw new Exception("Unexpected regional count");
                GD.Print($"AUDIT MONTH {m} {count} {game.IndustryWorldHash()}");
                game.AuditEconomyMonth(m);
                if (mode == "capital") game.AuditPaidIn();
                if (mode is "office-load" or "rent") Check(mode, game.VerifyEcoOfficeClose);
            }
            if (end > from || mode == "office") game.AuditCheckpoint(Slot);
            if (mode is "scarce" or "stocked") game.GetNode<GameDevManager>("GameDevManager").AuditNextOpening();
        }
        catch (Exception e) { failures++; GD.PrintErr("AUDIT ERROR " + e); }
        GD.Print("AUDIT END failures=" + failures); GetTree().Quit(failures == 0 ? 0 : 2);
    }
    private void AuditBatch()
    {
        var snapshot = Enumerable.Range(0, 4096).ToArray();
        var digest = game.IndustryWorldHash();
        int[] published = null;
        try
        {
            published = EcoMonthBatch.Map("audit-fail", snapshot, static x => x == 137 ? throw new InvalidOperationException("injected") : x*x);
        }
        catch (InvalidOperationException e) when (e.Message == "injected") { }
        catch (AggregateException e) when (e.Flatten().InnerExceptions.All(x => x.Message == "injected")) { }
        if (published != null || digest != game.IndustryWorldHash()) throw new Exception("Partial publication");
        var retry = EcoMonthBatch.Map("audit-retry", snapshot, static x => x*x);
        var small = EcoMonthBatch.Map("audit-small", new[] { 3, 2 }, static x => x*x);
        if (!retry.SequenceEqual(snapshot.Select(x => x*x)) || !small.SequenceEqual(new[] { 9, 4 }) ||
            digest != game.IndustryWorldHash()) throw new Exception("Unordered batch or world mutation");
    }
    private void Suite()
    {
        Check("capital", EcoCapitalRegression.Run);
        Check("demand", EcoDemandRegression.Run);
        Check("sales", EcoSalesRegression.Run);
        Check("devices", EcoDevicesRegression.Run);
        Check("tech", EcoTechRegression.Run);
        Check("jobs", TalentMarket.EcoJobsSelfTest);
        Check("orders", game.RunEcoOrdersRegression);
        Check("tiers", GameManager.CheckEcoTiers);
        Check("group", GameManager.EcoGroupRegression);
        Check("cost", GameManager.EcoCostRegression);
        Check("preview", game.EcoCostCheckPreview);
        Check("entry", () => GD.Print(game.EcoEntryAudit()));
        Check("vendors", () => GD.Print("AUDIT VENDORS " + game.EcoVendorRegression()));
        Check("lang", () => EcoLangProbe.Run(game));
        Check("sales-live", () => EcoSalesRegression.Live(game));
    }
}
#endif
