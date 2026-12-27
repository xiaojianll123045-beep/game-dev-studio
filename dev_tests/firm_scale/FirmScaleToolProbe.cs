#if DEBUG
using System;
using System.Linq;
using Godot;

public partial class FirmScaleToolProbe : Node
{
    public override async void _Ready()
    {
        try
        {
            FirmScaleProbe.Check(SteamManager.QaIsolationActive && !SteamManager.Initialized && DisplayServer.GetName() == "headless",
                "tool fixture requires an isolated headless profile");
            FirmScaleProbe.Check(Guid.TryParse(OS.GetEnvironment("GDT_FIRM_SCALE_QA_MVID"), out var mvid) &&
                mvid == typeof(GameManager).Module.ModuleVersionId, "tool fixture requires the locked Debug assembly");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            const ulong seed = 198001;
            const int year = 1980;
            const string home = "USA";
            GD.Seed(seed);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(seed);
            string area = EconomicRegionCatalog.ForEconomy(home);
            game.SetCareerOpening(year, area, WorldOpening.For(year).Area(area).StandardCash, home);
            game.Founder.HasCreated = true;
            game.Founder.CompanyName = "QA Tool Scale";
            game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int frame = 0; frame < 3000 && (game.AnnualHistory == null || game.Engines.Count == 0); frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            FirmScaleProbe.Check(game.HasIndustryCampaign && game.AnnualHistory != null && game.Engines.Count > 0 &&
                game.GameMonth == 0 && game.Kernel.Month == 0 && game.ReplayStreams?.Seed == seed, "production career M0 ready");
            game.SetStudioClockPaused(true);
            game.SetProcess(false);
            game.CloseAll();
            game.FirmScaleCheckToolPlans();
            GD.Print("FIRM_SCALE PASS tools");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("FIRM_SCALE FAIL tools " + error);
            GetTree().Quit(1);
        }
    }
}


public partial class GameManager
{
    internal void FirmScaleCheckToolPlans()
    {
        EnsureCompetitorPopulation();
        CheckAnnualOpeningToolRoutes();
        Industry.AnnualHistory = null;
        TechAvailability.InitializeNewCareer(1980);
        var studio = _competitor.OperatingStudios.Where(row => row.EmployeeCount == 4 && !EcoGameStartupProtected(row) &&
            F17IndependentCompany(row.Name) && F17VendorCapacity(row) > 0 &&
            PopulationCompany(row.Name) is { Tier: CompetitorTier.Specialist, InRestructuring: false } && row.Money > 0)
            .OrderBy(row => row.MonthlyStaffCost).ThenBy(row => row.Name, StringComparer.Ordinal).First();
        var company = PopulationCompany(studio.Name);
        company.Asset = "games";
        company.SoftwareOnly = false;
        company.PuzzleAcquired = false;
        company.OrganizationBound = true;
        company.Divisions = [new() { Kind = EmpireKind.Games, Staff = studio.EmployeeCount }];
        GameMonth = Kernel.Month = Industry.LastMonth = 2;
        int year = CalendarYearAt(GameMonth);
        TechAvailability.AdvanceMonth(year, GameMonth);
        studio.OpenOperatingBooks(StudioPostingMonth);
        studio.PostCash(500000d, StudioCashKind.Sale, "qa-tool-capital", exact: 500000m);
        string owner = CompetitorAI.IndustryStudioId(studio);
        string home = StudioOfficeRegion(studio) ?? HomeRegion;
        FirmScaleProbe.Check(F11LanguageEntitled(owner, "ASM") && B06SoftwareCanUse(owner, "PDP", "ASM", 0),
            "the representative company has a real PDP/ASM entitlement");
        CheckEngineEligibility();
        HardwareDevelopment.HardwareSystemSales.Add(new(GameMonth - 1, "PDP", 0,
            "qa-tool-pdp", IndustryDevice.Desktop, home, 2_000_000, 50));

        var previousSampler = RivalToolPlanSample;
        var openingReplay = Industry.Replay;
        var before = openingReplay.Positions.OrderBy(row => row.Key, StringComparer.Ordinal).ToArray();
        try
        {
            var reference = Read(false);
            var optimized = Read(true);
            FirmScaleProbe.Check(reference.Rows.SequenceEqual(optimized.Rows) && reference.Positions.SequenceEqual(optimized.Positions),
                "ordered candidates, winners, existing work IDs and all replay positions match");
            FirmScaleProbe.Check(reference.Rows.Any(row => row.StartsWith("candidate|", StringComparison.Ordinal)) &&
                reference.Rows.Any(row => row.StartsWith("winner|DeveloperTools|False|", StringComparison.Ordinal)) &&
                reference.Rows.Any(row => row.StartsWith("winner|DeveloperTools|True|", StringComparison.Ordinal)),
                "both debugger and development suite produce nonempty real plans");
            FirmScaleProbe.Check(reference.Rows.Any(row => row.StartsWith("zero|candidate|DeveloperTools|", StringComparison.Ordinal) &&
                !row.EndsWith("|-Infinity", StringComparison.Ordinal)), "zero-install non-specialist still scores at least one channel choice");
            FirmScaleProbe.Check(!ReferenceEquals(optimized.Developer, optimized.Suite) &&
                !ReferenceEquals(optimized.Developer.ProductLine, optimized.Suite.ProductLine) &&
                optimized.Developer.DesktopId != optimized.Suite.DesktopId,
                "a shared route never reuses a project, product line, or work ID");
            GD.Print($"FIRM_SCALE TOOL_PLANS rows={reference.Rows.Length} developer={reference.Developer.DesktopId} suite={reference.Suite.DesktopId}");
        }
        finally
        {
            Industry.Replay = openingReplay;
            RivalToolPlanSample = previousSampler;
        }

        (string[] Rows, System.Collections.Generic.KeyValuePair<string, ulong>[] Positions, SoftwareProject Developer, SoftwareProject Suite) Read(bool reuse)
        {
            Industry.Replay = new IndustryReplayState { Seed = openingReplay.Seed,
                Positions = before.ToDictionary(row => row.Key, row => row.Value, StringComparer.Ordinal),
                StudioKeys = new(openingReplay.StudioKeys, StringComparer.Ordinal) };
            var rows = new System.Collections.Generic.List<string>();
            RivalToolPlanSample = row => rows.Add(FormattableString.Invariant(row));
            var installed = new RivalResearchInstalledMarket(this, GameMonth, shareSoftwareSetup: true);
            var lookups = reuse ? new RivalToolPlanLookups(this, studio, owner, year) : null;
            var cohorts = HardwareDevelopment.HardwareSystemSales.ToArray();
            HardwareDevelopment.HardwareSystemSales.Clear();
            try
            {
                var zero = new RivalResearchInstalledMarket(this, GameMonth);
                FirmScaleProbe.Check(!IsSoftwareSpecialist(studio), "the zero-install counterexample uses a non-specialist");
                RivalToolPlanSample = row =>
                {
                    string text = FormattableString.Invariant(row);
                    string[] fields = text.Split('|');
                    if (fields[0] == "candidate" && int.TryParse(fields[4], out int major) &&
                        zero.Read(home, new(fields[3], major)) is (0, 0))
                        text = "zero|" + text;
                    rows.Add(text);
                };
                RivalSoftwarePlan(studio, owner, year, SoftwareCategory.DeveloperTools, zero,
                    lookups: reuse ? new RivalToolPlanLookups(this, studio, owner, year) : null);
            }
            finally
            {
                HardwareDevelopment.HardwareSystemSales.AddRange(cohorts);
                RivalToolPlanSample = row => rows.Add(FormattableString.Invariant(row));
            }
            RivalSoftwarePlan(studio, owner, year, SoftwareCategory.SystemTools, installed, lookups: lookups);
            var developer = RivalSoftwarePlan(studio, owner, year, SoftwareCategory.DeveloperTools, installed, lookups: lookups);
            RivalSoftwarePlan(studio, owner, year, SoftwareCategory.SystemTools, installed, lookups: lookups);
            var suite = RivalSoftwarePlan(studio, owner, year, SoftwareCategory.DeveloperTools, installed, suite: true, lookups: lookups);
            return (rows.ToArray(), Industry.Replay.Positions.OrderBy(row => row.Key, StringComparer.Ordinal).ToArray(), developer, suite);
        }

        void CheckAnnualOpeningToolRoutes()
        {
            var opening = AnnualHistory;
            var frozen = opening.Snapshot;
            var computer = frozen.Products.First(row => row.Kind == WorldAnnualProductKind.Computer);
            var originalRoutes = RivalToolRoutes(null).ToArray();
            using (var timing = new RivalToolPlanTiming(this, GameMonth))
                FirmScaleProbe.Check(originalRoutes.Length > 0 && RivalToolRoutes(timing).SequenceEqual(originalRoutes),
                    "MoveNext timing preserves the nonempty opening route order");
            const string upper = "QA-R25-SYSTEM";
            const string lower = "qa-r25-system";
            const string softwareOnly = "QA-R25-SOFTWARE";
            var first = frozen with { Products = [
                computer with { Id = lower, Kind = WorldAnnualProductKind.Software },
                computer with { Id = lower },
                computer with { Id = upper },
                computer with { Id = softwareOnly, Kind = WorldAnnualProductKind.Software }] };
            var second = first with { Products = [computer with { Id = lower, Kind = WorldAnnualProductKind.Game }] };
            Check(first, upper, 1);
            Check(first, lower, null);
            Check(first, softwareOnly, null);
            Check(second, upper, null);
            Check(null, upper, null);
            Check(first, upper, 1);

            var os = new OsProduct { Id = upper, Versions = [
                new() { Major = 7, ReleasedMonth = GameMonth },
                new() { Major = 9, ReleasedMonth = GameMonth + 1 },
                new() { Major = 3, ReleasedMonth = GameMonth },
                new() { Major = 2, ReleasedMonth = GameMonth, SupportEndedMonth = GameMonth }] };
            try
            {
                Industry.AnnualHistory = new() { Snapshot = first };
                FirmScaleProbe.Check(EcosystemDevelopmentRoutes(upper, GameMonth).Single().MajorVersion == 1,
                    "annual computer routes use major 1");
                OsProjects.Products.Add(os);
                FirmScaleProbe.Check(EcosystemDevelopmentRoutes(upper, GameMonth).Select(row => row.MajorVersion)
                    .SequenceEqual(new[] { 7, 3 }), "published OS overrides annual identity and preserves eligible version order");
                OsProjects.Products.Remove(os);
                Industry.AnnualHistory = new() { Snapshot = second };
                FirmScaleProbe.Check(EcosystemDevelopmentRoutes(upper, GameMonth).Single().MajorVersion == 0,
                    "replacement snapshot with a non-computer ID falls back to major 0");
            }
            finally
            {
                OsProjects.Products.Remove(os);
                Industry.AnnualHistory = opening;
            }

            static void Check(WorldAnnualSnapshot snapshot, string id, int? expected)
            {
                FirmScaleProbe.Check(AnnualOpeningSystemVersion(snapshot, id, reference: true) == expected &&
                    AnnualOpeningSystemVersion(snapshot, id, reference: false) == expected,
                    $"annual version lookup parity for {id}");
            }
        }

        void CheckEngineEligibility()
        {
            int engineMajor = EngineSystemMajor("PDP");
            var otherRoute = new SoftwareSystemSupport("PDP", engineMajor + 1);
            var terms = FixF07Economy.Rules.RivalLicense;
            var first = new F07EngineOffer("qa-same-engine", "qa-seller", "qa-1", terms,
                new("ASM", [new(otherRoute.SystemId, otherRoute.MajorVersion)]));
            var second = first with { Technical = new("ASM", [new("PDP", engineMajor)]) };
            var tied = second with { Id = "qa-tie" };
            var matching = CompatibleRivalEngineOffers([first, second, tied], otherRoute.SystemId, engineMajor, "ASM", _ => false).ToArray();
            FirmScaleProbe.Check(matching.SequenceEqual(new[] { second, tied }),
                "compatibility filters before resolving duplicate IDs, uses engine major, and preserves tied input order");
        }
    }
}
#endif
