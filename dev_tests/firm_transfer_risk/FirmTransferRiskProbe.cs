#if DEBUG
using System;
using System.Linq;
using Godot;

public partial class FirmTransferRiskProbe : Node
{
    public override async void _Ready()
    {
        try {
            Require(SceneFilePath == "res://dev_tests/firm_transfer_risk/FirmTransferRiskProbe.tscn" &&
                SteamManager.QaIsolationActive && !SteamManager.Initialized && DisplayServer.GetName() == "headless",
                "requires the isolated headless Debug scene");
            Require(Guid.TryParse(OS.GetEnvironment("GDT_FIRM_TRANSFER_RISK_QA_MVID"), out var mvid) &&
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
            game.ProbeDmFirmTransferRisk();
            GD.Print("FIRM TRANSFER RISK PASS");
            GetTree().Quit(0);
        } catch (Exception error) {
            GD.PrintErr($"FIRM TRANSFER RISK FAIL {error}");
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
    private sealed class FirmTransferFault : Exception { }
    private sealed class FirmTransferCountryFixtureDone : Exception { }

    internal void ProbeDmFirmTransferRisk()
    {
        var require = FirmTransferRiskProbe.Require;
        require(StepIndustryMonth() && GameMonth == 1 && Kernel.Month == 1, "commit M1");
        var risk = DynamicMarket.Enterprise.Risk;
        var opening = IndustryWorldHash();
        var at = new DmFirmRiskPoint(2, (int)MonthClosePhase.Taxes + 1);
        int buyerId = -1, otherId = -1, abortedBuyerId = -1;
        DmFirmRiskForecast beforeBuyer = null, beforePlayer = null, beforeOther = null;
        DmFirmCashEvidence finalBuyer = null, finalPlayer = null;
        bool seen = false;
        bool injected = false;
        require(KernelAfterFinanceProbe == null && _dmFirmTransferPhase == null, "start without a phase or finance fixture");
        KernelAfterFinanceProbe = FailAfterTransfer;
        try { StepIndustryMonth(); }
        catch (FirmTransferFault) { injected = true; }
        finally { KernelAfterFinanceProbe = null; }
        require(injected && GameMonth == 1 && Kernel.Month == 1 && !Kernel.InFlight.HasValue &&
            _dmFirmTransferPhase == null && IndustryWorldHash() == opening, "rollback discards staged IDs and partial cash");

        CheckUnknownCountry();
        KernelAfterFinanceProbe = TransferAndRefund;
        StudioMonthPhaseCompleted += CheckCompletedPhase;
        try {
            require(StepIndustryMonth() && GameMonth == 2 && Kernel.Month == 2 && seen && _dmFirmTransferPhase == null,
                "retry commits M2 after one targeted Taxes review");
        } finally {
            KernelAfterFinanceProbe = null;
            StudioMonthPhaseCompleted -= CheckCompletedPhase;
        }
        GD.Print($"FIRM TRANSFER RISK verified month=2 player=0 registered={buyerId} uninvolved={otherId}");

        DmFirmRiskForecast Forecast(int id) => risk.Forecasts.TryGetValue(DmFirmRiskState.AccountKey(new(id, DmFirmRiskCurrency)), out var row) ? row : null;

        (int Id, AIStudio Studio) FindBuyer()
        {
            var units = DynamicMarket.Enterprise.Units;
            foreach (var company in Population.Active.OrderBy(company => company.Id))
                if (company.Id > 0 && units.RegisteredCountries.ContainsKey(company.Id) && !CourtFrozen(company.Id) &&
                    DmFirmRiskStudio(company.Name) is { } studio && studio.Wallet.Available >= 192m &&
                    FrontierPatentPayment(studio.Money, DipBalance(RivalPlayer), 64) == 64 &&
                    FrontierPatentPayment(studio.Money - 64f, DipBalance(RivalPlayer) + 64f, 128) == 128)
                    return (company.Id, studio);
            throw new InvalidOperationException("missing funded operating company with a registered country");
        }

        void FailAfterTransfer()
        {
            var (id, studio) = FindBuyer();
            abortedBuyerId = id;
            require(_dmFirmTransferPhase?.At == at && PostDiplomacyTransfer(studio.Name, RivalPlayer, 64, "research", "publishing_royalty") &&
                _dmFirmTransferPhase.Companies.SetEquals(new[] { 0, id }), "stage both IDs before failure");
            throw new FirmTransferFault();
        }

        void TransferAndRefund()
        {
            var (id, studio) = FindBuyer();
            require(id == abortedBuyerId, "retry selects the same funded registered company");
            buyerId = id;
            otherId = Population.Active.Where(row => row.Id > 0 && row.Id != id && Forecast(row.Id) != null)
                .Select(row => row.Id).OrderBy(candidateId => candidateId).First();
            beforeBuyer = Forecast(id);
            beforePlayer = Forecast(0);
            beforeOther = Forecast(otherId);
            string other = PopulationById(otherId).Name;
            require(_dmFirmTransferPhase?.At == at && _dmFirmTransferPhase.Companies.Count == 0, "retry has an empty current phase");
            require(!PostDiplomacyTransfer(studio.Name, other, 0, "research", "publishing_royalty") &&
                !PostDiplomacyTransfer(studio.Name, other, float.MaxValue, "research", "publishing_royalty") &&
                _dmFirmTransferPhase.Companies.Count == 0, "zero and rejected transfers leave no marks");
            require(PostDiplomacyTransfer(studio.Name, RivalPlayer, 64, "research", "publishing_royalty") &&
                PostDiplomacyTransfer(studio.Name, RivalPlayer, 128, "research", "publishing_royalty"), "two real transfers succeed");
            require(_dmFirmTransferPhase.Companies.SequenceEqual(new[] { 0, id }) && Forecast(id) == beforeBuyer &&
                Forecast(0) == beforePlayer, "mark each side once and defer review");
            float openingCash = studio.Money;
            ReleaseDiplomacyBond(studio.Name, 256);
            require(studio.Money > openingCash, "real bond release changes the recipient wallet");
            finalBuyer = DmFirmRivalCash(studio);
            finalPlayer = DmFirmPlayerCash();
        }

        void CheckCompletedPhase(MonthClosePhase phase)
        {
            if (phase != MonthClosePhase.Taxes) return;
            require(!seen && _dmFirmTransferPhase == null, "observer runs outside the completed phase scope");
            MarkDmFirmTransfer(PopulationById(otherId).Name, RivalPlayer);
            require(_dmFirmTransferPhase == null && Forecast(otherId) == beforeOther, "expired phase cannot mark another party");
            CheckSide(Forecast(buyerId), beforeBuyer, finalBuyer);
            CheckSide(Forecast(0), beforePlayer, finalPlayer);
            seen = true;
        }

        void CheckUnknownCountry()
        {
            int id = -1;
            DmFirmRiskForecast prior = null;
            DmFirmCashEvidence cash = null;
            bool checkedUnknown = false;
            KernelAfterFinanceProbe = StageUnknown;
            StudioMonthPhaseCompleted += ObserveUnknown;
            try { StepIndustryMonth(); }
            catch (FirmTransferCountryFixtureDone) { checkedUnknown = true; }
            finally {
                KernelAfterFinanceProbe = null;
                StudioMonthPhaseCompleted -= ObserveUnknown;
            }
            require(checkedUnknown && GameMonth == 1 && Kernel.Month == 1 && !Kernel.InFlight.HasValue &&
                _dmFirmTransferPhase == null && DynamicMarket.Enterprise.Units.RegisteredCountries.ContainsKey(id) &&
                IndustryWorldHash() == opening, "controlled missing-country branch restores the original committed career");
            GD.Print($"FIRM TRANSFER RISK verified unknown-country company={id} month=2 (rolled back)");

            void StageUnknown()
            {
                var (selected, studio) = FindBuyer();
                id = selected;
                // Model a region-only legacy company inside the aborted fixture branch. Its legal ID and wallets are real.
                var countries = DynamicMarket.Enterprise.Units.RegisteredCountries;
                require(countries.Remove(id), "remove country provenance in the controlled branch");
                _dmFirmRiskGroups.Remove(id);
                prior = Forecast(id);
                var before = DmFirmRivalCash(studio);
                require(_dmFirmTransferPhase?.At == at && _dmFirmTransferPhase.Companies.Count == 0 &&
                    PostDiplomacyTransfer(studio.Name, RivalPlayer, 64, "research", "publishing_royalty") &&
                    _dmFirmTransferPhase.Companies.SetEquals(new[] { 0, id }) && Forecast(id) == prior,
                    "unregistered country still stages both actual company IDs");
                cash = DmFirmRivalCash(studio);
                require(cash.Available < before.Available, "controlled transfer debits real available cash");
            }

            void ObserveUnknown(MonthClosePhase phase)
            {
                if (phase != MonthClosePhase.Taxes) return;
                require(_dmFirmTransferPhase == null && !DynamicMarket.Enterprise.Units.RegisteredCountries.ContainsKey(id) &&
                    !_dmFirmRiskGroups.ContainsKey(id), "missing country and group at the completed phase");
                var after = Forecast(id);
                CheckSide(after, prior, cash);
                require(after.Dependency == DmFirmRiskState.AccountKey(after.Account), "uses the company dependency fallback");
                throw new FirmTransferCountryFixtureDone();
            }
        }

        void CheckSide(DmFirmRiskForecast after, DmFirmRiskForecast before, DmFirmCashEvidence cash)
        {
            int increment = before?.CheckedAt == at && before.Cash == cash ? 0 : 1;
            require(after != null && after.CheckedAt == at && after.Cash == cash &&
                after.Version == (before?.Version ?? 0) + increment, "one final-wallet review per participant");
        }
    }
}
#endif
