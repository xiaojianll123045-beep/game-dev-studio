using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    // Called only by new-career boot, after the opening world and technology are installed.
    internal void InitializeDmOpeningHouseholds()
    {
        if (!HasIndustryCampaign || GameMonth != 0 || DynamicMarket.Cohorts.OpeningHouseholdsVersion != 0) return;
        ulong seed = ReplayStreams?.DomainSeed("dynamic-market") ?? (ulong)CalendarYearAt(0);
        var groups = RegionalMarket.Regions.SelectMany(region => DmCohortSeedRegion(region, CalendarYearAt(0)));
        DmCohortService.SeedOpeningAssets(DynamicMarket.Cohorts, groups, DmCohortGroupRegion, DmCohortOpeningSources(0), seed);
        DmCountryUnits.ExpandOpeningPopulation(DynamicMarket.Cohorts, CalendarYearAt(0));
        foreach (string region in RegionalMarket.Regions)
            DynamicMarket.Cohorts.OpeningDeviceCoverage[region] = DmCohortOpeningDevices(region, 0);
    }

    private IEnumerable<DmCohortOpeningSource> DmCohortOpeningSources(int month) =>
        RegionalMarket.Regions.SelectMany(region => DmCohortOpeningSources(region, month));

    private IEnumerable<DmCohortOpeningSource> DmCohortOpeningSources(string region, int month)
    {
        if (AnnualHistory != null)
        {
            foreach (var source in AnnualHandoffHouseholdSources(region, month)) yield return source;
            yield break;
        }

        foreach (var form in new[] { Platform.PC, Platform.Console, Platform.Mobile })
        {
            // The versioned opening inventory excludes tracked shipments and includes historical age bins.
            var rows = B04OpeningGameDevices(region, form, month, b04SplitVintages: true, historyAudit: true)
                .GroupBy(device => (System: device.System ?? "", Hardware: device.Hardware ?? "", device.Major,
                    Purchase: device.B04PurchaseMonth ?? 0, device.BallyBasicReady));
            foreach (var row in rows)
            {
                double unconverted = HistoricalHardwareShare(region, form, -row.Key.Purchase);
                long units = checked((long)Math.Floor(row.Sum(device => device.Units) * unconverted));
                if (units > 0) yield return new(region, form.ToString(), row.Key.System, row.Key.Hardware,
                    row.Key.Major, row.Key.Purchase, row.Key.BallyBasicReady, units);
            }
        }
    }
}
