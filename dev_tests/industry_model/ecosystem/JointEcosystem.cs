#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

public partial class JointCareer
{
    private async Task Probeecosystem()
    {
        await Open("ecosystem");
        var result = game.RunJointEcosystemCase();
        Log("ecosystem", result);
    }
}

public partial class GameManager
{
    internal object RunJointEcosystemCase()
    {
        static void Require(bool condition, string failure)
        {
            if (!condition) throw new InvalidOperationException("ecosystem: " + failure);
        }

        const string id = "qa-ecosystem", hidden = "qa-ecosystem-oem";
        int month = GameMonth;
        int year = CalendarYearAt(month);
        string region = HomeRegion;
        var model = new IndustryHardwareProduct { Id = 61990, Name = "QA Desktop", Blueprint = new() { Form = IndustryDevice.Desktop } };
        Hardware.Products.Add(model);
        string hw = RivalHardwareId(model);
        var board = OsTargetFromBlueprint(hw, model.Blueprint);
        Require(board?.Valid == true, "desktop fixture hardware is invalid");
        var hardware = board with { RequiresCertifiedDriver = true };
        var quality = new OsQuality(88, 88, 88, 88, 88);
        var retail = new FixF12OsOffer(false, null, 20, 20, null);
        var first = new OsVersion { Major = 1, ReleasedMonth = month, Quality = quality, Hardware = new() { hardware }, CommercialOffer = retail };
        var product = new OsProduct { Id = id, Name = "QA Ecosystem", CompanyId = ProductResearchCompany,
            License = new(OsLicensePolicy.Retail, 20), Versions = new() { first } };
        OsProjects.Products.Add(product);
        Require(TechAvailability.PublishSystem(ProductResearchCompany, id) && TechAvailability.RecordSystemDeployment(ProductResearchCompany, id),
            "failed to register fixture's published and deployed system");
        var market = new PressureMarketKey(region, MarketDeviceForm.Computer.ToString(), "system");
        bool Available(int major) => CanDistributeOs(id, major, hw, ProductResearchCompany, OsDistributionChannel.Retail, market, model.Blueprint);
        Require(!Available(1), "board requiring a driver accepted a licence before driver delivery");
        Require(OsProjects.TryStartDriver(ProductResearchCompany, id, 1, "qa-ecosystem-driver", hw,
            ProductResearchCompany, OsDriverSource.SystemAuthor, 88, .25, 1000), "driver project rejected");
        var charges = new List<double>();
        Require(AdvanceOsCompanyMonth(ProductResearchCompany, month, request => request.RequestedPersonYears, (request, work) =>
        {
            double cost = work * request.CostPerPersonYear;
            if (!_res.PostExactCorporateCash(-(decimal)cost, "software", "QA driver fixture")) return false;
            if (request.Kind == OsWorkKind.Driver) charges.Add(cost);
            return true;
        }) && charges.Count == 1 && first.Drivers.Single().HardwareId == hw && Available(1),
            "paid driver work did not unlock the retail hardware route");

        OsVersion Version(int major, int? abi, bool onSale = true) => new()
        {
            Major = major, ReleasedMonth = month, Quality = quality, Hardware = new() { hardware },
            Drivers = first.Drivers.ToList(), CommercialOffer = retail, AbiParent = abi, AcceptsNewLicenses = onSale
        };
        product.Versions.Add(Version(2, 1));
        product.Versions.Add(Version(3, null));
        product.Versions.Add(Version(4, null, false));
        var opaque = new OsProduct { Id = hidden, Name = "QA OEM", CompanyId = "qa-private-owner",
            License = new(OsLicensePolicy.OemLicense, 25), Versions = new() { new OsVersion {
                Major = 1, ReleasedMonth = month, Quality = quality, Hardware = new() { hardware },
                Drivers = first.Drivers.ToList(), CommercialOffer = new(false, 25, null, null, null) } } };
        OsProjects.Products.Add(opaque);
        Require(B06CanOsRunApplicationOnHardware(id, 2, id, 1, hw) && !B06CanOsRunApplicationOnHardware(id, 3, id, 1, hw) &&
            !B06CanOsRunApplicationOnHardware(id, 1, id, 2, hw), "ABI inheritance must be directional");

        int calendarMonth = month % 12 + 1;
        var languagePlan = new LanguageResearchPlan { Name = "QA Ecosystem Language", Tier = LanguageResearchTier.Lightweight,
            Primary = LanguageOrientation.System, InitialSystemId = id };
        Require(LanguageResearch.TryStartLanguage(languagePlan, ProductResearchCompany, year, calendarMonth, out var backend),
            "system compiler unavailable");
        var funded = LanguageResearch.AdvanceMonth(backend.Id, year, calendarMonth, new LanguageResearchMonth
        { EffectivePersonMonths = backend.RequiredPersonMonths * 4 + 10, TeamSize = 1, WeightedMonthlyWage = 100 },
            (_, cost) => _res.PostExactCorporateCash(-cost, "software", "QA compiler fixture"));
        Require(funded.Code == LanguageResearchResultCode.Completed && funded.Project is { State: LanguageResearchState.Completed },
            "system compiler did not complete: " + funded.Code);
        string language = funded.Project.LanguageId;
        Require(TechAvailability.GetLanguagePublisher(language) == ProductResearchCompany && F11LanguageEntitled(ProductResearchCompany, language) &&
            LanguageResearch.Supplement.FindPublishedLanguage(language)?.Id == backend.Id &&
            LanguageResearch.Supplement.QueryLanguageSystem(language, id, year) == TechSupportStatus.Supported,
            "completed fixture compiler was not published, deployed, and bound to its own OS");
        var oldRoute = new SoftwareSystemSupport(id, 1);
        var app = new SoftwareProject { Name = "QA Ecosystem Editor", DesktopId = "43cee73a04b84cc2ad02294def3222bd",
            Year = year, Genre = (int)SoftwareCategory.Office, Platform = 0, Price = 10,
            ProductLine = new() { LanguageId = language, ChannelChoice = SoftwareChannelChoice.Boxed, Targets = new() { oldRoute } } };
        var technology = new WizardTechnology(this);
        var choices = VersionedSoftwareSystems(technology, app.ProductLine).Where(option => option.Target.SystemId == id).ToArray();
        Require(choices.Any(choice => choice.Target.MajorVersion == 1 && choice.Option.Enabled) &&
            choices.Any(choice => choice.Target.MajorVersion == 3 && choice.Option.Enabled), "player picker did not expose both supported majors");
        var route = FixF10Route(oldRoute, true);
        var quote = PreviewSoftwareLaunchRoutes(app, new[] { route });
        Require(quote.BlockReason == null && TryStartSoftwareLaunchRoutes(app, new[] { route }) &&
            ReferenceEquals(ModSoftware.Current, app) && app.ProductLine.Targets.SequenceEqual(new[] { oldRoute }),
            "player old-version selection was rejected or silently replaced: " + quote.BlockReason);
        app.Progress = 100;
        app.Metrics = new double[] { 90, 90, 90, 90 };
        Require(SoftwareSubmit(app), "official boxed application release failed: " + SoftwareSubmitBlock(app));
        var matches = ModSoftware.Library.Where(row => row.Plan.DesktopId == app.DesktopId).ToArray();
        Require(matches.Length == 1, $"official software submit posted {matches.Length} releases for {app.DesktopId}, expected one");
        var release = matches[0];
        Require(SoftwareSystemApplications(id, 2).Contains(release) && !SoftwareSystemApplications(id, 3).Contains(release), "released application ignored ABI inheritance");

        // Settle the next shelf opening: a launch on business day 1 was not on the opening shelf of month 0.
        // This adapter test controls the market month directly; the Joint logic mode covers the complete clock.
        month++;
        GameMonth = month;
        // Only input cohorts are seeded. Licences, cash, installs, demand and receipts come from production settlement.
        const long fresh = 300_000, incumbent = 500_000, confidential = 12_345;
        var sales = HardwareDevelopment.HardwareSystemSales;
        sales.Add(new(month, null, 0, hw, IndustryDevice.Desktop, region, fresh, 1));
        sales.Add(new(month, id, 1, hw, IndustryDevice.Desktop, region, incumbent, 1));
        sales.Add(new(month, hidden, 1, hw, IndustryDevice.Desktop, region, confidential, 1));
        OpenRegionalHardwareMonth();
        double before = _res.Money;
        SettleRegionalOsMarket(new() { [(region, 1)] = fresh });
        var adoption = OsProjects.RegionalMarketMonths.Values.Where(row => row.Month == month && row.Region == region)
            .SelectMany(row => row.Adoptions).Where(row => row.SystemId == id).ToArray();
        double Units(int major) => adoption.Where(row => row.MajorVersion == major).Sum(row => row.Units);
        Require(Units(1) > 0 && Units(2) > Units(3) && Units(3) > 0 && Units(4) == 0 && adoption.Sum(row => row.Units) <= fresh && _res.Money > before,
            $"funded version purchases expected: old={Units(1)} compatible={Units(2)} broken={Units(3)} off={Units(4)}");
        Require(sales.Where(row => row.Region == region && row.HardwareId == hw).Sum(row => row.Units) == fresh + incumbent + confidential,
            "licence settlement duplicated physical devices");
        int posted = sales.Count;
        double booked = _res.Money;
        SettleRegionalOsMarket(new() { [(region, 1)] = fresh });
        Require(sales.Count == posted && _res.Money == booked, "same-month replay duplicated installs or cash");
        SettleRegionalSoftwareMarket();
        long paid = release.ProductLine.Regions.GetValueOrDefault(region)?.Sales ?? 0;
        Require(paid > 0, "released old-version application had no real local software orders");

        var visible = ReadPlatformEcosystems().Where(row => row.RegionId == region).ToArray();
        PlatformEcosystemRow Public(string system, int major) => visible.Single(row => row.SystemId == system && row.MajorVersion == major);
        var secret = ReadPlatformEcosystemFacts().Single(row => row.RegionId == region && row.SystemId == hidden && row.MajorVersion == 1);
        Require(Public(id, 1) is { OnSale: true, InstalledDevices: > 0, DriverCoverage: 1 } && Public(id, 4).OnSale == false &&
            Public(hidden, 1) is { OnSale: null, InstalledDevices: null } && secret.InstalledDevices == confidential,
            "public snapshot conflated known retail, known withdrawal or a rival's unobserved OEM numbers");
        Require(Public(id, 2).CompatibleApplications > Public(id, 3).CompatibleApplications, "public catalogue hid compatibility loss");
        var reach = new RivalResearchInstalledMarket(this, month);
        double oldReach = reach.Read(region, oldRoute).Active, brokenReach = reach.Read(region, new(id, 3)).Active;
        Require(oldReach > brokenReach && oldReach > Public(id, 1).InstalledDevices.Value, "developer ROI audience failed to count compatible installed devices");
        var restored = JsonSerializer.Deserialize<OsProjectState>(JsonSerializer.Serialize(OsProjects));
        Require(restored.FindProduct(id).FindVersion(2).AbiParent == 1 && restored.FindProduct(id).FindVersion(1).Drivers.Single().HardwareId == hw &&
            restored.RegionalMarketMonths.Values.SelectMany(row => row.Adoptions).Count(row => row.SystemId == id) == adoption.Length,
            "serialized state lost ABI, driver or posted adoption");
        return new { region, month, old = Units(1), preservesAbi = Units(2), breaksAbi = Units(3), off = Units(4), paid,
            oldReach, brokenReach, driverCash = charges.Single(), installed = Public(id, 1).InstalledDevices, hiddenInstalled = Public(hidden, 1).InstalledDevices,
            hiddenOnSale = Public(hidden, 1).OnSale, selectedMajor = app.ProductLine.Targets.Single().MajorVersion };
    }
}
#endif
