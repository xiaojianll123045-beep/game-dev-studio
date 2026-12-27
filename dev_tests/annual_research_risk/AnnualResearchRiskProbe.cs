#if DEBUG
using System;
using System.Linq;
using Godot;

public partial class AnnualResearchRiskProbe : Node
{
    public override async void _Ready()
    {
        try
        {
            Require(SceneFilePath == "res://dev_tests/annual_research_risk/AnnualResearchRiskProbe.tscn" &&
                SteamManager.QaIsolationActive && !SteamManager.Initialized && DisplayServer.GetName() == "headless",
                "requires the isolated headless Debug scene");
            Require(Guid.TryParse(OS.GetEnvironment("GDT_ANNUAL_RESEARCH_RISK_QA_MVID"), out var mvid) &&
                mvid == typeof(GameManager).Module.ModuleVersionId, "loaded assembly differs from the launcher lock");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            const ulong seed = 198001;
            GD.Seed(seed);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(seed);
            string region = EconomicRegionCatalog.ForEconomy("USA");
            game.SetCareerOpening(1980, region, WorldOpening.For(1980).Area(region).StandardCash, "USA");
            game.Founder.HasCreated = true;
            game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int frame = 0; frame < 300 && (game.AnnualHistory == null || game.Engines.Count == 0); frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Require(game.HasIndustryCampaign && game.HasStudioClock && game.Engines.Count > 0 && game.GameMonth == 0 &&
                game.Kernel.Month == 0 && game.ReplayStreams?.Seed == seed, "formal M0 career did not open");
            game.SetStudioClockPaused(true);
            game.SetProcess(false);
            game.CloseAll();
            game.ProbeAnnualResearchRisk();
            GD.Print("ANNUAL RESEARCH RISK PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"ANNUAL RESEARCH RISK FAIL {error}");
            GetTree().Quit(1);
        }
    }

    internal static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}

public partial class GameManager
{
    private sealed class AnnualResearchRiskFault : Exception { }

    internal void ProbeAnnualResearchRisk()
    {
        const string first = "qa-annual-rd/z-first";
        const string second = "qa-annual-rd/a-second";
        const string zero = "qa-annual-rd/zero";
        var require = AnnualResearchRiskProbe.Require;
        require(StepIndustryMonth() && GameMonth == 1 && Kernel.Month == 1, "commit M1");
        var opening = IndustryWorldHash();
        var history = AnnualHistory;
        var at = new DmFirmRiskPoint(2, (int)MonthClosePhase.ResearchProgress + 1);
        DateOnly due = new(history.StartYear, 2, 1);
        bool fault = true, caught = false, observed = false;
        Exception stageError = null;
        int ownerId = -1, controlId = -1, abortedOwnerId = -1;
        AIStudio ownerStudio = null;
        DmFirmRiskForecast ownerBefore = null, controlBefore = null, playerBefore = null;
        var interceptors = GameplayInterceptors.Active ?? throw new InvalidOperationException("monthly interceptor registry unavailable");
        long hook = interceptors.Register("month.TeamChemistry", "after",
            Callable.From<string, Godot.Collections.Dictionary, Variant, Variant>((_, _, _) =>
            {
                try { Stage(); }
                catch (Exception error) { stageError = error; }
                return default;
            }));
        require(hook != 0, "install research fixture after macro and before production");
        StudioMonthPhaseCompleted += Observe;
        try
        {
            try { StepIndustryMonth(); }
            catch (AnnualResearchRiskFault) { caught = true; }
            require(caught && observed && GameMonth == 1 && Kernel.Month == 1 && !Kernel.InFlight.HasValue &&
                _dmFirmTransferPhase == null && ReferenceEquals(AnnualHistory, history) && IndustryWorldHash() == opening,
                "post-research failure rolls back vouchers, projects and forecasts");
            fault = false;
            observed = false;
            require(StepIndustryMonth() && observed && GameMonth == 2 && Kernel.Month == 2 && _dmFirmTransferPhase == null,
                "the same month retries and commits");
            CheckVouchers();
        }
        finally
        {
            StudioMonthPhaseCompleted -= Observe;
            interceptors.Remove(hook);
        }

        DmFirmRiskForecast Forecast(int id) => DynamicMarket.Enterprise.Risk.Forecasts.TryGetValue(
            DmFirmRiskState.AccountKey(new(id, DmFirmRiskCurrency)), out var value) ? value : null;

        void Stage()
        {
            require(_dmFirmTransferPhase?.At == at && GameMonth == 2 && ReferenceEquals(AnnualHistory, history),
                "fixture enters the formal ResearchProgress phase once after macro");
            var active = history.Snapshot.Firms.Where(firm => firm.Active &&
                    !history.Snapshot.Projects.Any(project => project.CompanyId == firm.Id))
                .Select(firm => (Firm: firm, Id: Industry.CompanyRegister.Find(firm.Id)))
                .Where(row => row.Id > 0 && !CourtFrozen(row.Id) && !_dmFirmTransferPhase.Companies.Contains(row.Id) &&
                    PopulationById(row.Id)?.Founded == AnnualHandoffMonth(history.StartYear, row.Firm.FoundedOn))
                .Select(row => (row.Firm, row.Id, Studio: RivalStudio(PopulationById(row.Id).Name)))
                .Where(row => row.Studio is { IsOperating: true, Audited: true })
                .OrderBy(row => row.Id).ToArray();
            var owner = active.First(row => row.Studio.EmployeeCount >= 2 &&
                row.Studio.Wallet.Available > (decimal)CompetitorConfig.Value.Reserve(row.Studio.EmployeeCount) + 2_000m &&
                FrontierPatentPayment(row.Studio.Money, DipBalance(RivalPlayer), 64) == 64);
            var control = active.First(row => row.Id != owner.Id);
            ownerId = owner.Id;
            controlId = control.Id;
            ownerStudio = owner.Studio;
            if (fault) abortedOwnerId = ownerId;
            require(abortedOwnerId == ownerId, "retry chooses the same owner by permanent ID");

            // Exercise the same-phase curve preservation even when this legal company is independently reviewed.
            var risk = DynamicMarket.Enterprise.Risk;
            var account = new DmFirmRiskAccount(ownerId, DmFirmRiskCurrency);
            ownerBefore = Forecast(ownerId);
            if (ownerBefore?.CheckedAt != at || ownerBefore.CurveVersion != "macro/2")
                ownerBefore = risk.SetForecast(ObserveDmFirmLiquidity(account, at, DmFirmRiskClose) with { CurveVersion = "macro/2" });
            controlBefore = Forecast(controlId);
            playerBefore = Forecast(0);

            var technologies = WorldTechCatalog.BuiltIn.Definitions.OrderBy(row => row.Id, StringComparer.Ordinal).ToArray();
            var targets = technologies.Where(row => row.Prerequisites.All(WorldTechnology.IsAvailable) &&
                !WorldTechnology.CanUse(AnnualTechnologyCompany(owner.Firm.Id), row.Id) &&
                !WorldTechnology.CanUse(AnnualTechnologyCompany(control.Firm.Id), row.Id)).Take(2).ToArray();
            require(targets.Length == 2, "two catalogued research targets with established prerequisites");
            WorldAnnualProject[] projects = [new(first, owner.Firm.Id, targets[0].Id, .99m, 99m, 1, due),
                new(second, owner.Firm.Id, targets[1].Id, .99m, 99m, 1, due),
                new(zero, control.Firm.Id, targets[0].Id, .99m, 99m, 0, due)];
            foreach (var project in projects)
                Industry.AnnualHandoff.Projects.Add(project.Id, new(project.Progress, project.Invested, project.Staff, project.NextMilestoneOn));
            // Replace the project input for one formal phase. Keep the validated opening snapshot for the committed career.
            Industry.AnnualHistory = new WorldAnnualHistoryState
            {
                StartYear = history.StartYear, WorldSeed = history.WorldSeed, RulesVersion = history.RulesVersion,
                DataFingerprint = history.DataFingerprint, ModFingerprint = history.ModFingerprint, GenerationId = history.GenerationId,
                SnapshotHash = history.SnapshotHash, Years = history.Years, MapArchive = history.MapArchive,
                Snapshot = history.Snapshot with { Projects = history.Snapshot.Projects.Concat(projects).ToArray() },
            };
            if (!fault)
                require(PostDiplomacyTransfer(ownerStudio.Name, RivalPlayer, 64, "research", "publishing_royalty"),
                    "retry includes a real same-phase bilateral payment for the same owner");
        }

        void Observe(MonthClosePhase phase)
        {
            if (phase != MonthClosePhase.ResearchProgress) return;
            if (stageError is { } error) throw new InvalidOperationException("annual fixture staging failed", error);
            require(ownerStudio != null && !observed && _dmFirmTransferPhase == null, "review completes before phase publication");
            CheckVouchers();
            var ledger = Industry.AnnualHandoff;
            require(!ledger.Projects.ContainsKey(first) && !ledger.Projects.ContainsKey(second) &&
                ledger.Projects.TryGetValue(zero, out var carry) && carry.NextMilestoneOn == due.AddMonths(1) &&
                carry.Invested == 99m && carry.Progress == .99m &&
                !RivalStudio(PopulationById(controlId).Name).CashCompany.CashBook.Vouchers.Any(row => row.Source == zero),
                "zero staff reschedules without payment or progress");
            require(ReferenceEquals(Forecast(controlId), controlBefore), "unpaid control does not enqueue a review");
            var after = Forecast(ownerId);
            require(after != null && after.Cash == DmFirmRivalCash(ownerStudio) && after.CheckedAt == at &&
                after.CurveVersion == ownerBefore.CurveVersion && after.Version == ownerBefore.Version + 1,
                "both annual charges and any bilateral change share one final-wallet review preserving the curve");
            if (!fault)
            {
                var player = Forecast(0);
                require(player != null && player.CheckedAt == at && player.Cash == DmFirmPlayerCash() &&
                    player.Version == (playerBefore?.Version ?? 0) + 1, "bilateral counterparty is also reviewed");
            }
            observed = true;
            if (fault) throw new AnnualResearchRiskFault();
            ledger.Projects.Remove(zero);
            Industry.AnnualHistory = history;
        }

        void CheckVouchers()
        {
            var rows = ownerStudio.CashCompany.CashBook.Vouchers.Where(row => row.Source == first || row.Source == second).ToArray();
            require(rows.Length == 2 && rows[0].Source == first && rows[1].Source == second &&
                rows.All(row => row.Month == 2 && row.Kind == StudioCashKind.Expense && row.ExactAmount == -1m),
                "two exact annual expenses post once, in snapshot order");
            var completions = WorldTechnology.ToSave().Evidence.Where(row => row.EvidenceId == first + "/completed" ||
                row.EvidenceId == second + "/completed").ToArray();
            require(completions.Length == 2 && completions.All(row => row.Month == 2 && row.Source == "annual_research"),
                "each paid project has one annual completion receipt");
        }
    }
}
#endif
