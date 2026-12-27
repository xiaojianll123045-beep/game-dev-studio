#if DEBUG
using System;
using System.Linq;
using Godot;

public partial class FirmScaleDriverProbe : Node
{
    public override async void _Ready()
    {
        try
        {
            FirmScaleProbe.Check(SteamManager.QaIsolationActive && !SteamManager.Initialized && DisplayServer.GetName() == "headless",
                "driver fixture requires an isolated headless profile");
            FirmScaleProbe.Check(Guid.TryParse(OS.GetEnvironment("GDT_FIRM_SCALE_QA_MVID"), out var mvid) &&
                mvid == typeof(GameManager).Module.ModuleVersionId, "driver fixture requires the locked Debug assembly");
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
            game.Founder.CompanyName = "QA Driver Scale";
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
            game.FirmScaleCheckDrivers();
            GD.Print("FIRM_SCALE PASS drivers");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("FIRM_SCALE FAIL drivers " + error);
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    internal void FirmScaleCheckDrivers()
    {
        const string author = "qa-os-author", maker = "qa-hardware-maker", other = "qa-other-maker";
        var board = new IndustryHardwareBlueprint { Form = IndustryDevice.Desktop };
        var version = new OsVersion { Major = 1, ReleasedMonth = GameMonth,
            Hardware = [OsTargetFromBlueprint("qa-native", board)] };
        var system = new OsProduct { Id = "qa-firm-driver-os", Name = "QA Driver OS", CompanyId = author,
            Architecture = OsArchitecture.Preemptive, License = new(OsLicensePolicy.FirstPartyPreinstall),
            Versions = [new() { Major = 2, SupportEndedMonth = GameMonth }, version] };
        DriverModel[] rows = [new("qa-z", "remote", maker, board.Form, board),
            new("qa-a", "first", maker, board.Form, board), new("qa-a", "duplicate", other, board.Form, board),
            new("qa-m", "other", other, board.Form, board)];
        int builds = 0;
        var catalog = new DriverCatalog(() => { builds++; return rows; });
        FirmScaleProbe.Check(builds == 0, "the driver directory is lazy");
        int openingMonth = GameMonth;
        GameMonth = 1;
        var installed = new IndustryHardwareSystemSale(0, system.Id, version.Major, "qa-a", board.Form, HomeRegion, 100_000, 1);
        HardwareDevelopment.HardwareSystemSales.Add(installed);
        OsProjects.Products.Add(system);
        try
        {
            AssertIds(Compare(author), "qa-a", "qa-m", "qa-z");
            AssertIds(Compare(maker));
            FirmScaleProbe.Check(builds == 1, "companies reuse the same directory before any change");
            SetOpen(author, true);
            AssertIds(Compare(maker), "qa-a", "qa-z");
            AssertIds(Compare(other), "qa-m");
            var interested = Compare(maker, OsMakerPersonality.Technology);
            AssertIds(interested, "qa-a", "qa-z");
            FirmScaleProbe.Check(interested.All(option => option.Interest > 0),
                "each surviving market-interest row carries a positive interest");

            string expectedWork = DriverResearchId(system.Id, version.Major, "qa-a");
            foreach (bool indexed in new[] { false, true })
            {
                var first = Read(author, indexed).Single(option => option.Model.Id == "qa-a");
                var competing = Read(maker, indexed).Single(option => option.Model.Id == "qa-a");
                FirmScaleProbe.Check(StartDriverResearch(other, first, 100) == null &&
                    Read(maker, indexed).Any(option => option.Model.Id == "qa-a"),
                    "failed start leaves the competing maker eligible");
                FirmScaleProbe.Check(StartDriverResearch(author, first, 100) == expectedWork &&
                    !Read(maker, indexed).Any(option => option.Model.Id == "qa-a") &&
                    StartDriverResearch(maker, competing, 100) == null,
                    "successful author start removes the conflicting option before the next company selects");
                var work = OsProjects.FollowUps.Single(row => row.Id == expectedWork);
                FirmScaleProbe.Check(work.CompanyId == author && work.Driver?.HardwareId == "qa-a",
                    "both paths start the same real driver work with the same owner and hardware");
                OsProjects.FollowUps.Remove(work);
            }
            system.TransferTo(other);
            AssertIds(Compare(other), "qa-a", "qa-m", "qa-z");
            SetOpen(other, false);
            AssertIds(Compare(author));
            AssertIds(Compare(maker));
            rows[1] = rows[1] with { OwnerId = other };
            SetOpen(other, true);
            catalog.Invalidate();
            AssertIds(Compare(maker), "qa-z");
            AssertIds(Compare(other), "qa-a", "qa-m", "qa-z");
            FirmScaleProbe.Check(builds == 2, "rebuilding after a hardware ownership change sees the updated first row");
            GD.Print($"FIRM_SCALE DRIVER work={expectedWork} catalogs={builds}");
        }
        finally
        {
            OsProjects.FollowUps.RemoveAll(row => row.ProductId == system.Id);
            OsProjects.Products.Remove(system);
            HardwareDevelopment.HardwareSystemSales.Remove(installed);
            GameMonth = openingMonth;
        }

        void SetOpen(string owner, bool open) => FirmScaleProbe.Check(OsProjects.SetCommercialOffer(owner, system.Id, version.Major,
            FixF12OsOffer.FromLicense(new(open ? OsLicensePolicy.OpenSource : OsLicensePolicy.FirstPartyPreinstall)), true),
            "the current OS owner can update the live commercial offer");

        DriverResearchOption[] Read(string company, bool indexed, OsMakerPersonality? personality = null) =>
            DriverResearchOptions(company, personality, indexed ? catalog : null, () => rows)
                .Where(option => option.System.Id == system.Id).ToArray();

        DriverResearchOption[] Compare(string company, OsMakerPersonality? personality = null)
        {
            var direct = Read(company, false, personality);
            var indexed = Read(company, true, personality);
            FirmScaleProbe.Check(indexed.SequenceEqual(direct), "driver candidates, source, work and interest retain production order");
            return indexed;
        }

        static void AssertIds(DriverResearchOption[] options, params string[] expected) =>
            FirmScaleProbe.Check(options.Select(option => option.Model.Id).SequenceEqual(expected),
                "fixture checks exact eligible driver model IDs in source order");
    }
}
#endif
