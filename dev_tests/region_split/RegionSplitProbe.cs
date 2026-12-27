#if DEBUG
using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using WorldEconomy;

public partial class RegionSplitProbe : Node
{
    private const string Slot = "user://region-split.json";
    private string LegacySlot => OS.GetEnvironment("REGION_QA_LEGACY_SAVE");
    private const int Year = 1980;
    private static readonly string[] Regions = ["NA", "EU", "EA", "CAM", "CAR", "SAM", "SEA", "SAS", "CAS", "WAS", "NAF", "EAF", "WAF", "MAF", "SAF", "AU"];
    private static readonly string[] Defaults = ["USA", "DEU", "CHN", "MEX", "CUB", "BRA", "IDN", "IND", "KAZ", "TUR", "EGY", "KEN", "NGA", "COD", "ZAF", "AUS"];

    internal static void Require(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
    }

    public override async void _Ready()
    {
        try
        {
            string cache = Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot"));
            string profile = Path.GetFullPath(OS.GetEnvironment("APPDATA"));
            Require(SteamManager.QaIsolationActive && !SteamManager.Initialized && DisplayServer.GetName() == "headless" &&
                Path.GetDirectoryName(profile).Equals(cache, StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileName(profile).StartsWith("region-split-qa-", StringComparison.Ordinal), "isolation required");
            var args = OS.GetCmdlineUserArgs();
            string mode = args[0], country = args[1];
            int count = int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture);
            Require(args.Length == 3 && mode is "catalog" or "career" or "reopen" or "legacy" or "payments" or "payments-foreign" or "payments-local" or "round-fixture" or "parity" && count is >= 0 and <= 60, "arguments");
            GD.Print($"REGION BUILD {typeof(GameManager).Assembly.ManifestModule.ModuleVersionId} {mode} {country}");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            if (mode == "catalog") { CheckCatalog(); CheckHistoricalMarkets(); }
            else if (mode == "round-fixture") GameDevManager.VerifySmallMarket();
            else if (mode == "legacy") await Legacy();
            else if (mode is "payments" or "payments-foreign" or "payments-local")
            {
                var game = await Open(country, null);
                for (int n = 0; n < count; n++) Step(game, checkRegions: false);
                var dev = game.GetNode<GameDevManager>("GameDevManager");
                string region = EconomicRegionCatalog.ForEconomy(country);
                if (mode == "payments-foreign") dev.EcoRegionalForeignDesktopPayment(region);
                else if (mode == "payments-local") dev.EcoRegionalLocalDesktopPayment(region);
                else dev.EcoRegionalDesktopPayments(region);
                GD.Print($"REGION PAYMENT WORLD {game.IndustryWorldHash()}");
            }
            else
            {
                bool reopen = mode == "reopen";
                var game = await Open(country, reopen ? Slot : null);
                string actualCountry = reopen && (country is "KAZ" or "UZB") ? "BRA" : country;
                CheckHeadquarters(game, actualCountry);
                if (reopen)
                {
                    Require(game.RegionQaFoundingCountry == country, "founding country lost on reopen");
                    if (country is "KAZ" or "UZB") game.RegionQaPrintEstate("reopen");
                }
                else
                {
                    game.RegionQaCheckIndiaAndWages();
                    game.RegionQaCheckOperatingCompanies(0);
                }
                for (int n = 0; n < count; n++)
                {
                    Step(game);
                    if (!reopen && country is "KAZ" or "UZB") game.RegionQaCompareRecruitment(n + 1 == count && count >= 12);
                }
                if (mode == "career" && count > 0 && (country is "KAZ" or "UZB"))
                {
                    game.RegionQaPrintEstate("before");
                    game.RegionQaRelocate("UZB");
                    CheckHeadquarters(game, "UZB");
                    game.RegionQaRelocate("BRA");
                    CheckHeadquarters(game, "BRA");
                    GD.Print($"REGION MOVED founded={game.RegionQaFoundingCountry} home={game.HomeRegion}/{game.HomeEconomy}");
                    game.RegionQaPrintEstate("saved");
                    SaveAndInspect(game, Slot);
                }
            }
            GD.Print($"REGION PASS {mode} {country}");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"REGION FAIL {error}");
            GetTree().Quit(2);
        }
    }

    private static void CheckCatalog()
    {
        Require(EconomicRegionCatalog.ActiveIds.SequenceEqual(Regions), "16 active economic regions");
        Require(WorldAtlas.Markets.Count == 22, "22 geographic options");
        var listed = Regions.SelectMany(EconomicRegionCatalog.Economies).Select(e => e.Code).Order(StringComparer.Ordinal);
        Require(listed.SequenceEqual(EconomyData.All.Select(e => e.Code).Order(StringComparer.Ordinal)), "playable country coverage and uniqueness");
        foreach (string market in WorldAtlas.Markets)
        {
            var options = EconomyData.All.Where(e => e.Market == market).ToArray();
            Require(options.Length > 0, $"empty geography {market}");
            foreach (var option in options)
            {
                string expected = option.Region == "EM" ? market : option.Region;
                Require(EconomicRegionCatalog.ForEconomy(option.Code) == expected &&
                    EconomicRegionCatalog.ForEconomy(option.Iso2) == expected, $"{market}/{option.Code} economic mapping");
            }
            GD.Print($"REGION ATLAS {market} {options.Length} {string.Join(",", options.Select(e => EconomicRegionCatalog.ForEconomy(e.Code)).Distinct())}");
        }
        Require(EconomicRegionCatalog.Economies("CAS").Select(e => e.Code).Order(StringComparer.Ordinal).SequenceEqual(new[] { "KAZ", "KGZ", "TJK", "TKM", "UZB" }), "Central Asian membership");
        Require(EconomicRegionCatalog.ForEconomy("CYP") == "EU" && EconomicRegionCatalog.ForEconomy("IND") == "SAS", "CYP/IND exceptions");
        foreach (var (region, country) in Regions.Zip(Defaults))
            Require(EconomicRegionCatalog.DefaultEconomy(region) == country, $"default {region}");
        foreach (int year in WorldOpening.Years)
        {
            var total = EmpireRegionalEconomyData.Annual("EM", year);
            var split = EconomicRegionCatalog.EmergingIds.Select(r => EmpireRegionalEconomyData.Annual(r, year)).ToArray();
            Require(split.Sum(c => c.Population) == total.Population && split.Sum(c => c.Computers) == total.Computers &&
                split.Sum(c => c.Internet) == total.Internet, $"annual census conservation {year}");
            foreach (var (expected, actual) in new[] { (total.Potential, split.Sum(c => c.Potential)),
                (total.LowIncome, split.Sum(c => c.LowIncome)), (total.MiddleIncome, split.Sum(c => c.MiddleIncome)),
                (total.HighIncome, split.Sum(c => c.HighIncome)) })
                Close(expected, actual, $"annual budget inputs {year}");
        }
    }

    private static void CheckHistoricalMarkets()
    {
        string[] split = EconomicRegionCatalog.EmergingIds.ToArray();
        foreach (var (id, month) in new[] { ("VCS", 9), ("O2", 5) })
        {
            Require(split.Where(r => FixF04MarketRules.B02HistoricalConsoleRegion(id, r)).SequenceEqual(new[] { "SAM" }) &&
                FixF04MarketRules.SystemLaunch(id, "SAM", 0) == 1983 &&
                FixF04MarketRules.B02SystemLaunchMonth(id, "SAM", 0) == month, $"historical coverage {id}");
            GD.Print($"REGION HISTORICAL {id} SAM 1983-{month:D2}");
        }
        foreach (int year in WorldOpening.Years)
            for (int form = 0; form < 3; form++)
                Close(FixF04MarketRules.OpeningDevices("EM", form, year), split.Sum(r => FixF04MarketRules.OpeningDevices(r, form, year)), $"historical installed stock {year}/{form}");
        foreach (var (year, lines, router, peering) in new[] { (2000, 35_000, 140, 160), (2020, 350_000, 28_000, 32_000) })
        {
            var net = InternetPolicy.CreateOpening(year);
            var networks = net.Networks.Where(n => n.OwnerId == "carrier-em").ToArray();
            var keys = networks.Select(n => n.Id).ToHashSet();
            Require(networks.Length == 12 && networks.Select(n => n.RegionId).ToHashSet().SetEquals(split) &&
                net.Actors.Count(a => a.Id == "carrier-em") == 1 && networks.Sum(n => n.AccessLines) == lines, $"network opening conservation {year}");
            Close(router, networks.Sum(n => n.RouterMbps), $"router capacity {year}");
            Close(peering, net.Links.Where(l => keys.Contains(l.A) || keys.Contains(l.B)).Sum(l => l.Mbps), $"peering capacity {year}");
            GD.Print($"REGION NETWORK {year} lines={lines} router={router} links={peering}");
        }
    }

    private async Task<GameManager> Open(string country, string slot)
    {
        ulong seed = ulong.TryParse(OS.GetEnvironment("REGION_QA_REPLAY_SEED"), out ulong selectedSeed) ? selectedSeed : 701;
        bool resume = slot != null;
        GlobalSettings.NewGame = !resume;
        GlobalSettings.LoadGame = resume;
        GlobalSettings.SaveSlot = 1;
        GlobalSettings.CustomSavePath = slot ?? "";
        StudioSaveLibrary.ActivePath = slot;
        GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
        GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.EnableIndustryHeadless();
        game.Paused = true;
        if (!resume)
        {
            GD.Seed(seed);
            game.SetIndustryReplaySeed(seed);
            GD.Print($"REGION SEED {seed}");
            int year = OS.GetCmdlineUserArgs()[0] is "payments" or "payments-foreign" or "payments-local" ? 2000 : Year;
            game.SetCareerOpening(year, EconomicRegionCatalog.ForEconomy(country), "10000000", country);
            game.Founder.HasCreated = true;
            game.Founder.CompanyName = "Region Split QA";
        }
        var tree = GetTree();
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        tree.Root.AddChild(game);
        tree.CurrentScene = game;
        for (int i = 0; i < 300 && (game.Engines.Count == 0 || game.UiLayer?.FindChild("ToggleTime", true, false) == null); i++)
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        Require(game.Founder.HasCreated && game.HasStudioClock && game.HasIndustryCampaign && game.ReplayStreams?.Seed == seed &&
            game.Kernel.Month == game.GameMonth && game.Engines.Count > 0, "career initialization");
        game.SetProcess(false);
        return game;
    }

    private static void CheckHeadquarters(GameManager game, string country)
    {
        string region = EconomicRegionCatalog.ForEconomy(country);
        Require(game.HomeEconomy == country && game.HomeRegion == region, $"headquarters expected {region}/{country}; actual {game.HomeRegion}/{game.HomeEconomy}");
        GD.Print($"REGION HQ month={game.GameMonth} {game.HomeRegion}/{game.HomeEconomy} source={game.OpeningArea?.Id}");
    }

    private static void Step(GameManager game, bool checkRegions = true)
    {
        int month = game.GameMonth + 1;
        var timer = Stopwatch.StartNew();
        Require(game.StepIndustryMonth() && game.GameMonth == month && game.Kernel.Month == month, $"ordinary month close {month}");
        timer.Stop();
        if (checkRegions) game.RegionQaCheckClose(month, Regions);
        GD.Print(FormattableString.Invariant($"REGION MONTH {month} {game.IndustryWorldHash()} ms={timer.Elapsed.TotalMilliseconds:F3}"));
    }

    private static void SaveAndInspect(GameManager game, string slot)
    {
        Require(game.RegionQaSave(slot), "save operation");
        string hash = FileHash(slot);
        Require(SaveFileIO.Inspect(slot, out _, out bool draft) && !draft && FileHash(slot) == hash, "save list inspection modified or rejected the save");
        GD.Print($"REGION SAVE month={game.GameMonth} world={game.IndustryWorldHash()}");
    }

    private static string FileHash(string slot)
    {
        using var stream = File.OpenRead(ProjectSettings.GlobalizePath(slot));
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void Close(double expected, double actual, string label) =>
        Require(double.IsFinite(actual) && Math.Abs(expected - actual) <= Math.Max(1, Math.Abs(expected)) * 1e-10,
            $"{label}: expected {expected}, got {actual}");

    private async Task Legacy()
    {
        LegacySimulationRegionsProbe.VerifySyntheticFixture();
        Require(Path.IsPathFullyQualified(LegacySlot) && Path.GetFileName(LegacySlot) == "checkpoint.json", "explicit isolated QA checkpoint required");
        string hash = FileHash(LegacySlot);
        bool listed = SaveFileIO.Inspect(LegacySlot, out string summary, out bool draft);
        using var document = SaveFileIO.Read(LegacySlot);
        var original = document.RootElement;
        Require(!original.TryGetProperty("simulationRegionsVersion", out _), "expected a genuine legacy schema");
        var migrated = SaveFileIO.LoadRoot(original, out var clock, out var industry);
        Require(listed && !draft, $"legacy save list preflight: {summary}");
        var again = SaveFileIO.LoadRoot(migrated, out _, out _);
        Require(JsonElement.DeepEquals(migrated, again), "legacy migration repeated on already migrated data");
        Require(FileHash(LegacySlot) == hash, "legacy preflight changed file bytes");
        CheckLegacyConservation(original, industry);
        var fixture = JsonObject.Create(original);
        var opening = fixture["opening"].AsObject();
        opening["Region"] = "EM";
        opening["HeadquartersRegion"] = "EM";
        opening["Standard"] = WorldOpening.For(clock.Calendar.StartYear).Area("EM").StandardCash;
        opening["Economy"] = "KAZ";
        opening["HeadquartersEconomy"] = "UZB";
        var anchored = CareerOpening.Read(JsonSerializer.SerializeToElement(fixture), clock, out _);
        Require(anchored.Region == "CAS" && anchored.Economy == "KAZ" && anchored.HeadquartersRegion == "CAS" &&
            anchored.HeadquartersEconomy == "UZB", "legacy country-based founding/HQ migration");
        opening.Remove("Economy");
        opening.Remove("HeadquartersEconomy");
        var unanchored = CareerOpening.Read(JsonSerializer.SerializeToElement(fixture), clock, out _);
        Require(unanchored.Region == "SAS" && unanchored.Economy == "IND" && unanchored.HeadquartersRegion == "SAS" &&
            unanchored.HeadquartersEconomy == "IND", "legacy unanchored founding/HQ fallback");
        GD.Print("REGION LEGACY ANCHORS EM/KAZ-UZB -> CAS/KAZ-UZB; EM/no-country -> SAS/IND");
        var game = await Open("USA", LegacySlot);
        game.RegionQaCheckMigratedStock(original.GetProperty("industryCampaign").GetProperty("Empire").GetProperty("Markets"));
        CheckHeadquarters(game, "USA");
        Require(game.GameMonth == clock.Month, "legacy load advanced the clock");
        SaveAndInspect(game, Slot);
        Require(FileHash(LegacySlot) == hash, "re-save modified the legacy source");
        Step(game);
    }

    private static void CheckLegacyConservation(JsonElement root, IndustryCampaignData industry)
    {
        var campaign = root.GetProperty("industryCampaign");
        var population = campaign.GetProperty("Population");
        var oldPools = population.GetProperty("Regions").EnumerateArray().ToArray();
        Require(industry.Population.Regions.Select(x => x.Region).ToHashSet().SetEquals(Regions), "migrated industry regions");
        foreach (var oldPool in oldPools)
        {
            string legacy = oldPool.GetProperty("Region").GetString();
            var rows = industry.Population.Regions.Where(x => EconomicRegionCatalog.LegacyId(x.Region) == legacy).ToArray();
            Close(oldPool.GetProperty("Developers").GetDouble(), rows.Sum(x => x.Developers), $"legacy {legacy} developer pool");
        }
        Require(population.GetProperty("Active").EnumerateArray().Select(x => x.GetProperty("Id").GetInt32()).Order().SequenceEqual(
            industry.Population.Active.Select(x => x.Id).Order()), "legacy company ids and count");
        if (campaign.TryGetProperty("ConsumerClose", out var demand))
        {
            var old = demand.GetProperty("Regions");
            var current = industry.ConsumerClose.Regions;
            foreach (var item in old.EnumerateObject())
            {
                var parts = current.Where(x => EconomicRegionCatalog.LegacyId(x.Key) == item.Name).Select(x => x.Value).ToArray();
                Require(parts.Length == (item.Name == "EM" && !current.ContainsKey("EM") ? 12 : 1), $"legacy consumer close region count {item.Name}");
                for (int band = 0; band < 3; band++)
                    Require(item.Value.GetProperty("IncomeCents")[band].GetInt64() == parts.Sum(x => x.IncomeCents[band]), $"legacy consumer budget {item.Name}/{band}");
                Require(item.Value.GetProperty("BudgetCents").GetInt64() == parts.Sum(x => x.BudgetCents) &&
                    item.Value.GetProperty("GrossCents").GetInt64() == parts.Sum(x => x.GrossCents), $"legacy consumer use {item.Name}");
            }
            GD.Print($"REGION LEGACY BUDGET rows={current.Count} emCents={current.Where(x => EconomicRegionCatalog.LegacyId(x.Key) == "EM").Sum(x => x.Value.HouseholdBudgetCents)}");
        }
    }
}

public partial class GameManager
{
    internal string RegionQaFoundingCountry => _opening?.Economy;
    internal bool RegionQaSave(string slot) => SaveGame(slot);

    internal void RegionQaPrintEstate(string stage)
    {
        var titles = Estate.Construction?.Titles.OrderBy(t => t.Id).Select(t => new { t.Id, t.Region, t.Location, t.HostLeaseEnds, t.HostLeaseRent, t.Rentals }).ToArray();
        var offices = Industry.OfficeNetwork?.Offices.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray();
        GD.Print($"REGION ESTATE {stage} " + JsonSerializer.Serialize(new { titles, offices }));
    }

    internal void RegionQaRelocate(string country)
    {
        if (country == HomeEconomy) return;
        string origin = HomeEconomy;
        float quote = HeadquartersRelocationQuote(country);
        float before = ResMgr.Money;
        RegionSplitProbe.Require(quote > 0 && RelocateHeadquarters(country, quote) &&
            Math.Abs(before - ResMgr.Money - quote) < 2, $"paid relocation to {country}, quote={quote}");
        GD.Print(FormattableString.Invariant($"REGION MOVE COST {origin}->{country} quote={quote:R} debit={before - ResMgr.Money:R}"));
    }

    internal void RegionQaCheckIndiaAndWages()
    {
        var india = EcoOfficeOptions().Single(x => x.Area == "IND");
        RegionSplitProbe.Require(india.Region == "SAS" && india.Monthly > 0 && india.WageSource == EcoWageSource("IND") &&
            india.WageIndex == EcoWageIndex("IND"), "Indian branch distinct office and wage identity");
        double kaz = EcoWageIndex("KAZ"), uzb = EcoWageIndex("UZB");
        RegionSplitProbe.Require(kaz > 0 && uzb > 0 && kaz != uzb, $"KAZ/UZB country wage bases {kaz}/{uzb}");
        GD.Print(FormattableString.Invariant($"REGION WAGES IND={india.WageIndex:R}/{india.WageSource} KAZ={kaz:R} UZB={uzb:R}"));
    }

    internal void RegionQaCompareRecruitment(bool requireCandidates)
    {
        var regional = EcoHireQuotes("CAS", TalentMarketDomain.Games);
        var national = EcoHireQuotes(HomeEconomy, TalentMarketDomain.Games);
        var other = EcoHireQuotes("SAS", TalentMarketDomain.Games);
        RegionSplitProbe.Require(regional.Select(x => x.ApplicantId).SequenceEqual(national.Select(x => x.ApplicantId)) &&
            regional.All(x => x.PoolRegion == "CAS") && other.All(x => x.PoolRegion == "SAS") &&
            !regional.Select(x => x.ApplicantId).Intersect(other.Select(x => x.ApplicantId)).Any(), "Central and South Asia recruit pools overlap or use wrong HQ");
        if (requireCandidates)
        {
            var candidate = Enum.GetValues<TalentMarketDomain>().SelectMany(domain => EcoHireQuotes(HomeEconomy, domain)).FirstOrDefault();
            RegionSplitProbe.Require(candidate != null && candidate.PoolRegion == "CAS" && TryEcoHire(candidate) &&
                EcoHireLive(candidate.ApplicantId) && !TryEcoHire(candidate), "local recruiting bid and duplicate protection");
            GD.Print($"REGION HIRE {HomeRegion}/{HomeEconomy} applicant={candidate.ApplicantId} salary={candidate.Salary}");
        }
    }

    internal void RegionQaCheckMigratedStock(JsonElement legacy)
    {
        foreach (var area in legacy.EnumerateObject())
        {
            var current = Empire.Markets.Where(x => EconomicRegionCatalog.LegacyId(x.Key) == area.Name).Select(x => x.Value).ToArray();
            RegionSplitProbe.Require(current.Length == (area.Name == "EM" ? 12 : 1), $"legacy installed regions {area.Name}");
            for (int form = 0; form < 3; form++)
                foreach (var key in new[] { "Installed", "Eligible" })
                {
                    double expected = area.Value.GetProperty(key)[form].GetDouble();
                    double actual = current.Sum(m => (key == "Installed" ? m.Installed : m.Eligible)[form]);
                    RegionSplitProbe.Require(Math.Abs(expected - actual) <= Math.Max(1, expected) * 1e-10, $"legacy {key} {area.Name}/{form}");
                }
        }
        GD.Print("REGION LEGACY STOCK Installed and Eligible conserved");
    }

    internal CompetitorLegalCompany[] RegionQaCheckOperatingCompanies(int month)
    {
        var companies = Population.Active.Where(c => c.Id > 0).ToArray();
        RegionSplitProbe.Require(companies.Length > 0 && companies.Select(c => c.Id).Distinct().Count() == companies.Length &&
            companies.All(c => EconomicRegionCatalog.IsActive(c.RegisteredOffice?.Region)), $"active company register and office {month}");
        var actual = _competitor.OperatingStudios.Where(s => PopulationCompany(s.Name) != null).ToArray();
        RegionSplitProbe.Require(actual.All(s => StudioOfficeRegion(s) == PopulationCompany(s.Name).RegisteredOffice.Region), $"runtime operating office {month}");
        if (month == 0 || month == 1 || month == 12)
            GD.Print($"REGION COMPANY month={month} registered={companies.Length} staffedOperators={actual.Length} offices={string.Join(",", companies.GroupBy(c => c.RegisteredOffice.Region).OrderBy(g => g.Key).Select(g => g.Key + "=" + g.Count()))}");
        return companies;
    }

    internal void RegionQaCheckClose(int month, string[] regions)
    {
        var offices = RegionQaCheckOperatingCompanies(month);
        var pending = Population.VentureOrders.SelectMany(x => new[] { x.HardwareRegion, x.GameRegion, x.StartupRegion }).Where(r => r != null).ToArray();
        RegionSplitProbe.Require(pending.All(EconomicRegionCatalog.IsActive), $"invalid sector venture order region {month}");
        if (month == 1 || month == 12)
        {
            var hardware = ReadHardwareEntryAnalysis();
            RegionSplitProbe.Require(hardware.All(x => EconomicRegionCatalog.IsActive(x.Region)) &&
                ReadHardwareEntryAnalysis("CAS").All(x => x.Region == "CAS"), $"hardware startup region {month}");
            GD.Print($"REGION VENTURE month={month} orders={pending.Length} regions={string.Join(",", pending.Distinct())} hardwareQuotes={string.Join(",", hardware.Select(x => x.Region).Distinct())}");
        }

        RegionSplitProbe.Require(Population.Regions.Select(r => r.Region).ToHashSet().SetEquals(regions) &&
            Population.Regions.Length == regions.Length, $"industry pool close {month}");
        var net = InternetMarketForSales(month);
        var central = net?.FindRegion("CAS");
        var actual = net?.Regions.Select(r => r.RegionId).ToArray() ?? [];
        var missing = regions.Except(actual).ToArray();
        var extra = actual.Except(regions).ToArray();
        var duplicates = actual.GroupBy(r => r).Where(g => g.Count() > 1).Select(g => g.Key).ToArray();
        bool ordinalOrder = actual.SequenceEqual(regions.Order(StringComparer.Ordinal));
        GD.Print(FormattableString.Invariant($"REGION NETWORK CLOSE salesMonth={month} snapshotMonth={net?.Month} keys=[{string.Join(",", actual)}] missing=[{string.Join(",", missing)}] extra=[{string.Join(",", extra)}] duplicates=[{string.Join(",", duplicates)}] ordinal={ordinalOrder} casAccounts={central?.InternetAccounts} casDevices={central?.InstalledDevices:R}"));
        RegionSplitProbe.Require(net?.Month == month - 1 && missing.Length == 0 && extra.Length == 0 && duplicates.Length == 0 && ordinalOrder &&
            central != null && central.InternetAccounts <= central.InstalledDevices &&
            (CampaignStartYear >= 1990 || central.InternetAccounts == 0), $"closed network isolation {month}");
        var inputs = InternetRegionInputs(net.Month).ToDictionary(x => x.RegionId);
        var evidence = GameConsumers?.Settlement?.Read(month);
        foreach (string region in regions)
        {
            var row = ClosedConsumerDemand(region, month);
            RegionSplitProbe.Require(row != null && row.Potential > 0 && row.HouseholdBudgetCents > 0 &&
                row.HouseholdBudgetCents == row.Parts.Sum(p => p.BudgetCents) &&
                row.Parts.All(p => p.GrossCents - p.ImmediateRefundCents <= p.BudgetCents), $"household close {month}/{region}");
            var access = net.FindRegion(region);
            var providers = net.Providers.Where(p => p.RegionId == region).ToArray();
            var internetProviders = providers.Where(p => p.Kind == InternetAccessKind.Internet).ToArray();
            long ispCents = checked((long)(providers.Sum(p => p.Revenue) * 100m));
            RegionSplitProbe.Require(access.ConnectedAccounts == providers.Sum(p => p.Subscribers) &&
                access.InternetAccounts == internetProviders.Sum(p => p.Subscribers) && access.ConnectedAccounts <= access.AccountsWithDevice &&
                access.AccountsWithDevice <= access.InstalledDevices && providers.All(p => p.Subscribers <= p.EffectiveCapacity &&
                    p.EffectiveCapacity <= p.AccessLines && p.Revenue == (decimal)p.Subscribers * p.MonthlyPrice) &&
                ispCents <= row.Parts[(int)HouseholdUse.Services].GrossCents, $"network capacity and settled payment {month}/{region}");
            if (EconomicRegionCatalog.IsEmerging(region))
            {
                var census = EmpireRegionalEconomyData.Annual(region, CampaignStartYear);
                double share = (double)census.Internet / census.Population;
                RegionSplitProbe.Require(Math.Abs(inputs[region].OpeningSubscriptionShare - share) < 1e-12, $"independent country census {region}");
                if (region is "CAS" or "SAS") GD.Print(FormattableString.Invariant($"REGION NETWORK ACCOUNTS month={month} {region} census={census.Internet}/{census.Population} providers={providers.Length} connected={access.ConnectedAccounts} retailCents={ispCents}"));
            }
            long paid = evidence?.Pools.Where(p => p.Pool.BusinessMonth == month && p.Pool.Region == region).
                Sum(p => p.OpeningCents - p.AvailableCents - p.HeldCents) ?? 0;
            RegionSplitProbe.Require(paid == row.SpentCents, $"actual consumer settlement {month}/{region}");
            GD.Print(FormattableString.Invariant($"REGION LEDGER {month} {region} {row.Potential:R} {row.HouseholdBudgetCents} {row.BudgetCents} {paid} {offices.Count(c => c.RegisteredOffice.Region == region)}"));
        }
        RegionSplitProbe.Require(Industry.ConsumerClose.Regions.Count == regions.Length &&
            (evidence == null || evidence.Pools.Where(p => p.Pool.BusinessMonth == month).All(p => EconomicRegionCatalog.IsActive(p.Pool.Region))),
            $"duplicate/inactive consumer settlement {month}");
    }
}
#endif
