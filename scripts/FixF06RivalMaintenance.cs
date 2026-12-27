using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private void AdvanceRivalSoftwareMaintenance(Dictionary<string, AIStudio> studios)
    {
        int day = BusinessDay;
        int days = _calendar.Start(GameMonth) - _calendar.Start(Math.Max(0, GameMonth - 1));
        if (days <= 0) return;
        var rules = F06Development.Rules;
        foreach (var group in _rivalProductResearch.SoftwareLibrary.GroupBy(product => product.CompanyId))
        {
            if (!studios.TryGetValue(group.Key, out var studio) || !studio.IsOperating || CourtFrozen(studio.Name) ||
                _rivalProductResearch.Active.Any(p => p.CompanyId == group.Key && p.Kind == RivalProductKind.Software)) continue;
            var staff = RivalResearchRoster(studio, TalentMarketDomain.Software).Where(p => F19Work(p).Course == null).ToArray();
            if (staff.Length == 0) continue;
            var contracted = Industry.F05SoftwarePorts.Where(port => port.Vendor == group.Key)
                .Select(port => port.Work).ToHashSet(StringComparer.Ordinal);
            var releases = group.Select(product => product.Release).Where(release => !contracted.Contains(release.Plan.DesktopId)).ToList();
            bool tester = staff.Any(e => e.Rank >= 6);
            B03AdvanceRivalMaintenancePortfolio(releases, day, days, staff.Length, tester,
                SoftwareKnows("multithread"), rules.RivalSoftwareAutoRepairThreshold,
                release => B03FinishRivalSoftwareUpdate(release, studio, day, tester));
        }
    }

    internal static void AdvanceRivalMaintenancePortfolio(List<SoftwareRelease> releases, int day, int days,
        int staff, bool tester, bool multithread, int threshold) =>
        B03AdvanceRivalMaintenancePortfolio(releases, day, days, staff, tester, multithread, threshold,
            release => SoftwareProductLine.CompleteUpdate(release, day, tester));

    private static void B03AdvanceRivalMaintenancePortfolio(List<SoftwareRelease> releases, int day, int days,
        int staff, bool tester, bool multithread, int threshold, Action<SoftwareRelease> finish)
    {
        if (staff <= 0 || days <= 0) return;
        double pool = (double)staff * days;
        foreach (var release in releases.OrderByDescending(r => r.F06MaintenancePriority).ThenBy(r => r.MaintenanceDue))
        {
            if (release.ProductLine?.Retired == true || release.MaintenanceDue <= 0) continue;
            pool -= WorkSoftwareMaintenance(release, 0, pool, days);
            if (SoftwareMaintenanceReady(release, day)) finish(release);
        }

        var portfolio = new SoftwareState { Library = releases };
        foreach (var release in releases.Where(r => SoftwareAutoRepairDue(r, threshold)).OrderByDescending(r => r.Bugs))
        {
            int duration = SoftwareMaintenanceDays(SoftwareUpdate.Stability, tester, multithread);
            if (SoftwareProductLine.TrySchedule(portfolio, release, SoftwareUpdate.Stability, day, duration, null, false))
                ReserveSoftwareMaintenanceWork(release, duration);
        }
    }
}
