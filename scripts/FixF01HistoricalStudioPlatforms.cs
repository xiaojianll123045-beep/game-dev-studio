using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private int HistoricalCalendarMonth(int yearMonth) => (yearMonth / 100 - CampaignStartYear) * 12 + yearMonth % 100 - 1;

    private int HistoricalConsoleLaunch(TechHistorySystem system) =>
        ((system.HistoricalYear ?? system.FirstYear) - CampaignStartYear) * 12 + system.FirstMonth - 1;

    internal bool HistoricalConsoleInOpening(string id) => HistoricalConsoleSdk(TechHistoryCatalog.Current.FindSystem(id)) &&
        TechAvailability.IsOpeningSystemAvailable(id) && FixF01SdkBalance.Settings.HistoricalModels.ContainsKey(id);

    private bool HistoricalMicrocomputerInOpening(FixF04MarketRules.HistoricalMicrocomputer model) =>
        HistoricalCalendarMonth(model.First) <= 0;

    private bool HistoricalMicrocomputerOnSale(FixF04MarketRules.HistoricalMicrocomputer model, int month) =>
        HistoricalMicrocomputerInOpening(model) && month <= 0 && HistoricalCalendarMonth(model.First) <= month &&
        HistoricalCalendarMonth(model.Last) >= 0;

    private static string HistoricalConsoleHardwareName(TechHistorySystem system) =>
        system.Id == "BALLY" ? "Bally Professional Arcade / Astrocade" : Loc.Tr(system.NameKey);

    private IndustryPlatformTarget HistoricalStudioTarget(string id, int month, int? systemMajor = null)
    {
        if (!HistoricalConsoleInOpening(id)) return null;
        var system = TechHistoryCatalog.Current.FindSystem(id);
        if (HistoricalConsoleLaunch(system) > month) return null;
        var model = FixF01SdkBalance.Settings.HistoricalModels.GetValueOrDefault(id);
        if (model == null) return null;
        int launch = HistoricalConsoleLaunch(system);
        return new(0, model.Maker, 0, HistoricalConsoleHardwareName(system), Platform.Console, null, launch, launch,
            model.Tools, model.Compute, 1, 1, 30, 1, 0, SystemId: id, SystemMajor: SystemSdkTarget(id, systemMajor).Version);
    }

    private IEnumerable<StudioPlatformOffer> HistoricalStudioOffers(int month)
    {
        foreach (var system in TechHistoryCatalog.Current.Systems)
        {
            var target = HistoricalStudioTarget(system.Id, month);
            if (target == null) continue;
            long installed = InstalledPlayers(target, month);
            if (installed <= 0) continue;
            var model = FixF01SdkBalance.Settings.HistoricalModels[system.Id];
            yield return new(0, target.Maker, 0, target.Name, target.Sdk, IndustryTech.PortingCostFor(target.Sdk),
                model.Compute, PublishedGameRoyalty(target), installed, Math.Log10(1d + installed), Math.Log2(1d + model.Compute / RivalBenchmark(month / 3)),
                false, false, SystemId: system.Id, SystemMajor: target.SystemMajor);
        }
    }

    // Archived shipment dates describe the opening census only. No new units are minted here.

    private int B02HistoricalRegionalLaunch(TechHistorySystem system, string region)
    {
        if (!FixF04MarketRules.B02HistoricalConsoleRegion(system.Id, region)) return int.MaxValue;
        return Math.Max(HistoricalConsoleLaunch(system),
            (FixF04MarketRules.SystemLaunch(system.Id, region, system.FirstYear) - CampaignStartYear) * 12 +
            FixF04MarketRules.B02SystemLaunchMonth(system.Id, region, system.FirstMonth) - 1);
    }

    private int B02HistoricalRegionalLastSale(TechHistorySystem system, string region, int launch) =>
        FixF04MarketRules.B02HistoricalConsoleLastSale(system.Id, region) is int last && HistoricalCalendarMonth(last) <= 0
            ? HistoricalCalendarMonth(last) : Math.Min(0, launch + FixF01SdkBalance.Settings.HistoricalLaunchRampMonths +
                MarketDeviceLife.Lifetime(MarketDeviceForm.Console));

    // Old hardware has no simulated production contract. Keep legacy SDK access while
    // the region still has a viable opening audience, without listing any new retail shipments.
    internal bool HistoricalConsoleOnSale(string id, string region, int month)
    {
        if (month < 0 || !HistoricalConsoleInOpening(id)) return false;
        var system = TechHistoryCatalog.Current.FindSystem(id);
        int launch = B02HistoricalRegionalLaunch(system, region);
        return launch <= 0 && B02HistoricalRegionalLastSale(system, region, launch) >= 0 &&
            HistoricalStudioDevices(id, region, month) >= 1;
    }

    private bool HistoricalConsoleRetailAtOpening(string id, string region, int month) =>
        month == 0 && HistoricalConsoleOnSale(id, region, month);

    private double HistoricalStudioDevices(string id, string region, int month) =>
        B02HistoricalConsoleCohort(id, region, month).Units;

    // The small observed user community is not the total console audience. Count neither foreign
    // installs nor all consoles as BASIC-ready; decay the last observed cohort after the last anchor.
    internal double HistoricalBallyBasicDevices(string region, int month, bool historyAudit = false)
    {
        var (market, anchors) = FixF04MarketRules.B02BallyBasicAudience;
        if (region != market) return 0;
        double installed = B02HistoricalConsoleCohort("BALLY", region, month, historyAudit: true).Units;
        var last = anchors.LastOrDefault(anchor => HistoricalCalendarMonth(anchor.Month) <= Math.Min(0, month));
        if (installed <= 0 || last.Month == 0) return 0;
        double equipped = Math.Min(installed,
            last.Users * OpeningGameRetention(MarketDeviceForm.Console, 0, month - HistoricalCalendarMonth(last.Month)));
        if (historyAudit) return equipped;
        return equipped * HistoricalHardwareShare(region, Platform.Console,
            _openingConsoleCohorts[(TechAvailability, CampaignStartYear, region)]["BALLY"].Age);
    }

    private readonly Dictionary<(TechAvailabilityState State, int Year, string Region), Dictionary<string, (double Units, int Age)>> _openingConsoleCohorts = new();

    private (double Units, double OpeningStock) B02HistoricalConsoleCohort(string id, string region, int month, bool historyAudit = false)
    {
        if (month < 0 || !HistoricalConsoleInOpening(id)) return default;
        var balance = FixF01SdkBalance.Settings;
        if (month >= 2 * MarketDeviceLife.Lifetime(MarketDeviceForm.Console)) return default;
        var key = (TechAvailability, CampaignStartYear, region);
        if (!_openingConsoleCohorts.TryGetValue(key, out var cohorts))
        {
            if (_openingConsoleCohorts.Keys.Any(entry => entry.State != key.Item1 || entry.Year != key.Item2)) _openingConsoleCohorts.Clear();
            _openingConsoleCohorts[key] = cohorts = B02BuildOpeningConsoleCohorts(region, balance);
        }
        if (!cohorts.TryGetValue(id, out var cohort)) return default;
        double share = historyAudit ? 1 : HistoricalHardwareShare(region, Platform.Console, cohort.Age);
        return (cohort.Units * OpeningGameRetention(MarketDeviceForm.Console, cohort.Age, month) * share, cohort.Units);
    }

    private Dictionary<string, (double Units, int Age)> B02BuildOpeningConsoleCohorts(string region, FixF01SdkBalance balance)
    {
        int ramp = balance.HistoricalLaunchRampMonths;
        (double Weight, int Age) OpeningCohort(string key, FixF01HistoricalModel terms)
        {
            if (!HistoricalConsoleInOpening(key)) return default;
            var entry = TechHistoryCatalog.Current.FindSystem(key);
            int first = B02HistoricalRegionalLaunch(entry, region);
            if (first > 0) return default;
            int last = B02HistoricalRegionalLastSale(entry, region, first);
            if (last < first) return default;
            int age = Math.Max(-last, -first - ramp);
            return (terms.AudienceWeight * Math.Min(1, (last - first + 1) / (double)ramp) *
                OpeningGameRetention(MarketDeviceForm.Console, 0, age), age);
        }
        var weights = balance.HistoricalModels.Select(pair => (pair.Key, Census: OpeningCohort(pair.Key, pair.Value)))
            .Where(row => row.Census.Weight > 0).ToArray();
        double weight = weights.Sum(row => row.Census.Weight);
        double stock = FixF04MarketRules.OpeningDevices(region, 1, CampaignStartYear) * balance.HistoricalConsoleAudienceShare / Math.Max(1, weight);
        return weights.ToDictionary(row => row.Key, row => (stock * row.Census.Weight, row.Census.Age), StringComparer.Ordinal);
    }

    private bool HistoricalStudioLanguageAllowed(string company, string language, string system, int year) =>
        TechAvailability.IsLanguageAvailable(language) && F11LanguageAllowed(company, language) &&
            LanguageResearch.Supplement.QueryLanguageSystem(language, system, year,
            LanguageResearchSupplement.SystemProfile(language)) == TechSupportStatus.Supported;

    private string HistoricalStudioLanguage(string company, string system, int year) => TechAvailability.AvailableLanguageIds
        .Where(language => F11LanguageEntitled(company, language) && HistoricalStudioLanguageAllowed(company, language, system, year))
        .OrderByDescending(language => ReadLanguageFit(language, year).Score(SoftwareCategory.Media)).ThenBy(language => language, StringComparer.Ordinal).FirstOrDefault();

    internal void PlanHistoricalStudioLanguage(AIStudio studio, int month)
    {
        if (!HasIndustryCampaign || studio.EmployeeCount <= 0 || CourtFrozen(studio.Name)) return;
        string company = RivalTechCompany(studio.Name);
        int year = CalendarYearAt(month);
        var candidates = TechHistoryCatalog.Current.Systems.Where(system => HistoricalConsoleInOpening(system.Id) &&
            HistoricalConsoleLaunch(system) <= month).ToArray();
        // Train only for a model the studio could afford and has no current language for.
        foreach (var system in candidates.OrderByDescending(system => system.FirstYear).ThenBy(system => system.Id, StringComparer.Ordinal))
        {
            var quote = QuotePlatformSdk(company, SystemSdkTarget(system.Id), studio);
            if (!(quote.HasAccess || quote.CanBuy) || HistoricalStudioLanguage(company, system.Id, year) != null) continue;
            var languages = TechAvailability.AvailableLanguageIds.Where(language => HistoricalStudioLanguageAllowed(company, language, system.Id, year)).ToArray();
            if (languages.Any(language => TechAvailability.GetLanguageReadyMonth(company, language) > TechAvailability.Month)) continue;
            string language = languages.OrderByDescending(id => ReadLanguageFit(id, year).Score(SoftwareCategory.Media)).ThenBy(id => id, StringComparer.Ordinal).FirstOrDefault();
            if (language == null) continue;
            if (TechAvailability.GetLanguagePublisher(language) != null && F11LanguageLicense(language, TechAvailability.GetLanguagePublisher(language)) == FixF11License.Paid)
            {
                var training = F11PreviewDeployment(company, language);
                if (training.Allowed && RivalResearchAvailableCash(studio) >= training.Cost + quote.Due && F11Deploy(company, language)) return;
                continue;
            }
            decimal payroll = (decimal)Math.Max(0, studio.MonthlyStaffCost);
            if (RivalResearchAvailableCash(studio) < payroll / 2 + quote.Due) continue;
            var quality = LanguageResearch.Supplement.FindPublishedLanguage(language)?.Plan?.Quality;
            if (TechAvailability.DeployLanguage(company, language, new(quality?.EaseOfUse ?? 50, payroll, 0),
                fee => TrySpendRivalResearch(studio, fee, "language-deployment/" + language))) return;
        }
    }
}
